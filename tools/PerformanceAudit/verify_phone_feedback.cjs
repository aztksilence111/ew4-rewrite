'use strict';
// Browser regression using the actual installed Mod artwork and bundled fonts.
const fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const [runtime,mod,out]=process.argv.slice(2,5).map(x=>path.resolve(x));
const baseline=process.argv[5]?path.resolve(process.argv[5]):null;
let checks=0;const check=(p,label)=>{assert.ok(p,label);checks++;};
(async()=>{
  await fs.mkdir(out,{recursive:true});
  const catalog=JSON.parse(await fs.readFile(path.join(mod,'rewrite/rc01/story-catalog.json'),'utf8'));
  const opening=JSON.parse(await fs.readFile(path.join(mod,'rewrite/story/c15-political/h_front.json'),'utf8'));
  const line=opening.steps.find(s=>s.name==='参谋');assert.ok(line);
  const actorStep=opening.steps.slice(0,opening.steps.indexOf(line)+1).reverse().find(s=>s.actors?.some(a=>a.character==='staff'));
  const config=actorStep.actors.find(a=>a.character==='staff'),pose=catalog.characters.staff.poses.standing;
  const actor={...config,width:pose.width,height:pose.height,layers:Object.entries(pose.layers).map(([id,l])=>({...l,id,image:'/mod/'+l.parts[l.default]}))};
  const story={id:'phone-feedback',node:'actual',kind:'opening',text:line.text,name:line.name,speaker:config.id,
    background:'/mod/'+catalog.backgrounds[actorStep.background],actors:[actor],choices:[],animations:[],history:[],theme:catalog.theme};
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  const context=await browser.newContext({viewport:{width:792,height:360},deviceScaleFactor:3,hasTouch:true});
  const page=await context.newPage(),errors=[];page.on('pageerror',e=>errors.push(e.message));
  await page.route('http://feedback.test/**',async route=>{
    const url=new URL(route.request().url()),rel=decodeURIComponent(url.pathname).replace(/^\//,'');
    if(!rel)return route.fulfill({contentType:'text/html; charset=utf-8',body:'<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>[hidden]{display:none!important}body{margin:0}button{font:inherit;color:inherit}</style><link rel="stylesheet" href="/story-player.css"></head><body><script src="/original-ui.js"></script><script src="/story-player.js"></script></body></html>'});
    const filename=rel.startsWith('mod/')?path.join(mod,rel.slice(4)):rel.startsWith('content/')?path.join(runtime,'rewrite/data/client',rel.slice(8)):
      baseline&&['story-player.js','story-player.css'].includes(rel)?path.join(baseline,rel):path.join(runtime,'rewrite/Ew4.Web/wwwroot',rel);
    return route.fulfill({path:filename});
  });
  try{
    await page.goto('http://feedback.test/');
    await page.evaluate(async()=>{await new Ew4OriginalUI.TextRenderer({fonts:{}}).prepare();document.documentElement.style.setProperty('--ew4-font-family',Ew4OriginalUI.fontFamily);
      window.calls=[];window.player=new Ew4StoryUI.Player({prepare:Ew4OriginalUI.prepareText,notice:m=>{throw Error(m);},act:async(op,args)=>calls.push({op,args})});});
    await page.evaluate(async s=>{await Ew4OriginalUI.prepareText('自动×1248');await player.sync(s);},story);
    if(baseline){
      const before=await page.evaluate(()=>({pages:player.pages,metrics:player.metrics,font:getComputedStyle(player.text).fontSize,text:player.story.text}));
      await fs.writeFile(path.join(out,'baseline-ui-result.json'),JSON.stringify(before,null,2));
      console.log(JSON.stringify({baseline:true,pages:before.pages.length,font:before.font,metrics:before.metrics}));return;
    }
    const sample=await page.evaluate(()=>({pages:player.pages,metrics:player.metrics,text:player.story.text,
      stage:{x:player.stage.offsetLeft,y:player.stage.offsetTop,w:player.stage.clientWidth,h:player.stage.clientHeight},font:getComputedStyle(player.text).fontSize,
      fits:player.text.scrollHeight<=player.copy.clientHeight+1}));
    check(sample.stage.w===640&&sample.stage.h===360&&sample.stage.x===76,'phone uses reference 16:9 stage');
    check(sample.fits&&parseFloat(sample.font)===14,'phone real text fits at proportional font size');
    await page.screenshot({path:path.join(out,'phone-layout.png')});
    const records=[];
    const normalize=s=>s.replace(/\n/g,'');
    for(const [width,height] of [[792,360],[1280,720],[390,844],[320,568],[2560,1080]]){
      await page.setViewportSize({width,height});
      for(const font of ['small','medium','large'])for(const name of ['参谋','','一个较长的发言人姓名']){
        const text='长段落检查：不能只报先头到了，不管后队还能不能跟上。😀“粮饷、军械与行军路线”须逐项核对。\n第二段保留换行。'.repeat(5);
        const data=await page.evaluate(async({story,text,font,name})=>{player.preferences.font=font;await player.sync({...story,node:Math.random().toString(),text,name,choices:[{id:'go',text:'继续',available:true}]});
          const pages=player.pages.slice(),start=calls.length;let fit=true,early=false;
          for(let i=0;i<pages.length;i++){player.page=i;player.display();fit&&=player.text.scrollHeight<=player.copy.clientHeight+1;early||=i<pages.length-1&&!player.choices.hidden;}
          player.page=0;player.display();for(let i=1;i<pages.length;i++)player.advance();
          return {pages,fit,early,commands:calls.length-start,finalVisible:!player.choices.hidden,metrics:player.metrics};
        },{story,text,font,name});
        check(normalize(data.pages.join(''))===normalize(text),'all CJK/emoji text preserved');
        check(data.fit&&!data.early&&data.finalVisible&&data.commands===0,'pages fit; choices only final; paging does not send commands');
        records.push({width,height,font,name,pages:data.pages.length,lines:data.metrics.lines});
      }
    }
    await page.setViewportSize({width:792,height:360});
    await page.evaluate(async s=>{player.preferences.font='medium';player.preferences.typewriter=true;await player.sync({...s,node:'typing'});player.advance();},story);
    check(await page.evaluate(()=>!player.typing&&player.text.textContent===player.currentText),'typewriter finish preserves current page');
    await page.evaluate(()=>player.settings());check(await page.locator('.story-sheet').isVisible(),'settings retained');
    await page.evaluate(()=>player.closeOverlay());
    await page.evaluate(async s=>{player.preferences.typewriter=false;player.preferences.auto=true;player.preferences.speed=8;
      const text='自动分页检查。'.repeat(50);window.autoCalls=calls.length;
      await player.sync({...s,node:'automatic',text,history:[{name:'参谋',text,choice:'继续'}],choices:[{id:'go',text:'继续',available:true}]});},story);
    await page.waitForFunction(()=>player.page===player.pages.length-1);
    check(await page.evaluate(()=>calls.length===autoCalls&&!player.choices.hidden),'automatic playback pauses at final-page choices');
    await page.evaluate(()=>player.history());
    check(await page.locator('.story-history-prose').textContent()==='自动分页检查。'.repeat(50),'history keeps complete original text');
    await page.evaluate(()=>{player.closeOverlay();player.preferences.auto=false;player.confirmSkip();});
    check(await page.getByRole('dialog',{name:'确认跳过剧情'}).isVisible(),'skip confirmation retained');
    await page.getByRole('button',{name:'继续阅读',exact:true}).click();
    check(await page.evaluate(()=>calls.length===autoCalls&&!player.overlay),'cancel skip does not send a story command');
    check(!errors.length,'no browser errors');
    await fs.writeFile(path.join(out,'ui-result.json'),JSON.stringify({checks,errors,sample,records},null,2));
    console.log(JSON.stringify({checks,errors:errors.length,sample}));
  }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
