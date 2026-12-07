'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2],out=process.argv[3];
(async()=>{
  const report={checks:0,errors:[],missing:[],views:[]},check=(v,label)=>{assert.ok(v,label);report.checks++;};
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
  try{
    for(const viewport of [{width:1280,height:720},{width:844,height:390},{width:390,height:844}]){
      const touch=viewport.width<1000,context=await browser.newContext({viewport,hasTouch:touch,isMobile:touch}),page=await context.newPage();
      page.on('pageerror',e=>report.errors.push(e.message));page.on('response',r=>{if(r.status()>=400&&!r.url().endsWith('/favicon.ico'))report.missing.push(r.url());});
      await page.goto(base);await page.waitForFunction(()=>startupReady,null,{timeout:90000});
      await page.evaluate(async()=>{
        settings.sound=60;settings.music=0;
        await effects.preloadSounds(['sfx_buff.wav','sfx_build.wav','sfx_build1.wav','sfx_flip.wav','sfx_slide.wav']);
        window.contextAudio={calls:[],starts:[]};const sound=effects.sound.bind(effects);
        effects.sound=file=>{contextAudio.calls.push(file);sound(file);};
        const start=AudioBufferSourceNode.prototype.start;AudioBufferSourceNode.prototype.start=function(...args){contextAudio.starts.push(this.buffer);return start.apply(this,args);};
      });
      await page.locator('[data-mode="1"]')[touch?'tap':'click']();await page.waitForFunction(()=>!menus.pageTransition);
      check(await page.evaluate(()=>contextAudio.calls.filter(f=>f==='sfx_flip.wav').length===1),'one page flip '+viewport.width);
      const decoded=await page.evaluate(()=>['sfx_buff.wav','sfx_build.wav','sfx_build1.wav','sfx_flip.wav','sfx_slide.wav'].map(file=>({file,nonSilent:effects.audio.get(file).getChannelData(0).some(v=>Math.abs(v)>.01)})));
      check(decoded.every(s=>s.nonSilent),'five non-silent decoded sounds '+viewport.width);
      const chapter=await page.evaluate(()=>catalog.chapters.map(c=>({id:c.id,count:Object.values(catalog.presentations).filter(p=>p.chapter===c.id).length})).sort((a,b)=>b.count-a.count)[0].id);
      const chapterIndex=await page.evaluate(id=>catalog.chapters.findIndex(c=>c.id===id),chapter);
      await page.locator('.chapter-entry').nth(chapterIndex)[touch?'tap':'click']();
      await page.locator('.chapter-preview-confirm')[touch?'tap':'click']();await page.waitForFunction(()=>!menus.pageTransition&&!$('campaign-screen').hidden);
      // Keep the actual campaign sidebar and its real event handlers. A smaller
      // viewport height makes both directions scrollable on every test surface.
      await page.evaluate(()=>{const list=$('campaign-battles');list.style.height='100px';list.style.maxHeight='100px';list.scrollTop=0;contextAudio.calls=[];});
      await page.waitForTimeout(650);
      const r=await page.locator('#campaign-battles').boundingBox();
      if(touch){
        const cdp=await context.newCDPSession(page),x=r.x+r.width/2,y=r.y+r.height*.8;
        await cdp.send('Input.dispatchTouchEvent',{type:'touchStart',touchPoints:[{x,y}]});
        for(let i=1;i<=8;i++)await cdp.send('Input.dispatchTouchEvent',{type:'touchMove',touchPoints:[{x,y:y-i*r.height*.075}]});
        await cdp.send('Input.dispatchTouchEvent',{type:'touchEnd',touchPoints:[]});await cdp.detach();
      }else{
        await page.mouse.move(r.x+r.width/2,r.y+r.height/2);await page.mouse.wheel(0,180);
      }
      await page.waitForFunction(()=>$('campaign-battles').scrollTop>0);
      await page.waitForTimeout(150);
      check(await page.evaluate(()=>contextAudio.calls.filter(f=>f==='sfx_slide.wav').length===1),'actual scroll gesture sounds once '+viewport.width);
      await page.waitForTimeout(700);
      const automatic=await page.evaluate(async()=>{contextAudio.calls=[];$('campaign-battles').scrollTop=0;await new Promise(requestAnimationFrame);await new Promise(requestAnimationFrame);return contextAudio.calls;});
      check(!automatic.includes('sfx_slide.wav'),'automatic list reset silent '+viewport.width);
      if(!touch){
        await page.evaluate(()=>{contextAudio.calls=[];});
        await page.mouse.move(r.x+r.width/2,r.y+r.height*.8);await page.mouse.down();
        await page.mouse.move(r.x+r.width/2,r.y+r.height*.2,{steps:8});await page.mouse.up();
        await page.waitForTimeout(150);
        check(await page.evaluate(()=>contextAudio.calls.filter(f=>f==='sfx_slide.wav').length===1),'mouse list drag sounds once');
      }
      await page.evaluate(()=>start('conquest1','fra'));await page.waitForFunction(()=>!busy&&!sessionTransition);
      if(await page.evaluate(()=>stageIntroOpen))await page.locator('#detail-confirm')[touch?'tap':'click']();
      const cues=await page.evaluate(async()=>{
        const unit={...state.units.find(u=>u.owner===state.playerFaction),health:50,veterancy:'0'},previous={...state,units:[unit]},results={};
        const effect=effects.effect,timeline=effects.timeline;effects.effect=()=>{};effects.timeline=()=>{};
        const run=(name,patch,notices)=>{contextAudio.calls=[];playAttachedEffects(previous,{...previous,units:[{...unit,...patch}],notices});results[name]=[...contextAudio.calls];};
        try{
          run('healItem',{health:80},[{kind:'unit.item_used',subject:unit.id},{kind:'unit.healed',subject:unit.id},{kind:'unit.item_used',subject:unit.id}]);
          run('moraleItem',{},[{kind:'unit.item_used',subject:unit.id}]);
          run('supply',{health:80},[{kind:'unit.healed',subject:unit.id}]);
          run('building',{},[{kind:'building.constructed',subject:unit.id,value:unit.cell}]);
          run('upgrade',{},[{kind:'building.upgraded',subject:String(unit.cell),value:2}]);
          run('fort',{category:'fort'},[{kind:'unit.recruited',subject:unit.id}]);
          run('coastGun',{category:'fort'},[{kind:'unit.recruited',subject:unit.id},{kind:'unit.recruited',subject:unit.id}]);
          run('trench',{},[{kind:'installation.built',subject:unit.id,value:unit.cell}]);
          run('rejected',{},[]);
          contextAudio.calls=[];const next={...state,revision:state.revision+1,notices:[{kind:'unit.item_used',subject:unit.id}]};
          await installState(next,true);results.load=[...contextAudio.calls];
          contextAudio.calls=[];await installState(next);results.repeat=[...contextAudio.calls];
        }finally{effects.effect=effect;effects.timeline=timeline;}
        return results;
      });
      for(const [name,expected] of Object.entries({healItem:['sfx_buff.wav'],moraleItem:['sfx_buff.wav'],supply:['sfx_supply.wav'],building:['sfx_build.wav'],upgrade:['sfx_build.wav'],fort:['sfx_build1.wav'],coastGun:['sfx_build1.wav'],trench:['sfx_build1.wav'],rejected:[],load:[],repeat:[]}))
        check(JSON.stringify(cues[name])===JSON.stringify(expected),name+' sound '+viewport.width);
      check(await page.evaluate(()=>['sfx_buff.wav','sfx_build.wav','sfx_build1.wav','sfx_flip.wav','sfx_slide.wav'].every(file=>contextAudio.starts.includes(effects.audio.get(file)))),'all five sounds actually started '+viewport.width);
      report.views.push({viewport,cues});await context.close();
    }
    check(report.errors.length===0,'no page errors');check(report.missing.length===0,'no missing resources');
  }finally{await browser.close();await fs.mkdir(path.dirname(out),{recursive:true});await fs.writeFile(out,JSON.stringify(report,null,2)+'\n');}
  console.log(JSON.stringify({checks:report.checks,errors:report.errors.length,missing:report.missing.length}));
})().catch(e=>{console.error(e.stack);process.exitCode=1;});
