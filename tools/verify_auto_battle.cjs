'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2]||'http://127.0.0.1:56293',output=path.resolve(process.argv[3]||'build/r-auto-battle-20261203/qa/browser');
(async()=>{
  await fs.mkdir(output,{recursive:true});
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--use-gl=angle','--use-angle=swiftshader','--enable-unsafe-swiftshader']});
  const page=await browser.newPage({viewport:{width:1280,height:720}}),report={checks:0,errors:[],missing:[],views:[]};
  const check=(v,label)=>{assert.ok(v,label);report.checks++;};
  page.on('pageerror',e=>report.errors.push(e.message));page.on('response',r=>{if(r.status()>=400)report.missing.push([r.status(),r.url()]);});
  const idle=()=>page.waitForFunction(()=>!busy&&!aiRunning&&!sessionTransition,null,{timeout:240000});
  const open=async()=>{await page.locator('#auto-battle-button').click();await page.waitForFunction(()=>autoBattle.opened&&!autoBattle.pending);};
  try{
    await page.goto(base);await page.waitForFunction(()=>startupReady,null,{timeout:90000});
    await page.evaluate(()=>start('conquest1','fra'));await idle();
    await open();check(await page.locator('#auto-battle-confirm').isEnabled(),'automatic battle is available before tasks are configured');
    check(await page.locator('.auto-battle-choices [role=radio]').count()===5,'five duration options');
    await page.locator('#auto-battle-setup').click();await page.waitForFunction(()=>!document.getElementById('pause').hidden);
    await page.locator('#ai-control').waitFor({state:'visible'});
    check(await page.locator('#ai-control').isVisible(),'route shortcut opens existing AI settings');
    await page.evaluate(async()=>{
      const u=state.units.find(u=>u.owner===state.playerFaction&&u.canMove);
      await act('player_ai_config',{offer:'policy',policy:'hold'});
      await act('player_ai_config',{offer:'units',units:[u.id]});
      await act('player_ai_config',{offer:'goal',goals:[u.cell]});
      await act('player_ai_start');
    });
    await page.locator('#resume').click();await idle();
    for(const [width,height] of [[1280,720],[844,390],[568,320],[390,844]]){
      await page.setViewportSize({width,height});await open();
      const layout=await page.evaluate(()=>{
        const a=document.getElementById('auto-battle-button').getBoundingClientRect(),p=document.getElementById('menu-button').getBoundingClientRect(),d=document.querySelector('.auto-battle-dialog').getBoundingClientRect();
        const controls=[...document.querySelectorAll('.auto-battle-dialog button')].map(b=>b.getBoundingClientRect());
        return {a:{x:a.x,y:a.y,w:a.width,h:a.height},p:{x:p.x,y:p.y,w:p.width,h:p.height},d:{x:d.x,y:d.y,right:d.right,bottom:d.bottom},scroll:controls.every(b=>b.left>=d.left&&b.right<=d.right+1&&b.top>=d.top&&b.bottom<=d.bottom+1)};
      });
      check(Math.abs(layout.a.x-layout.p.x)<1&&layout.a.y>=layout.p.y+layout.p.h,'auto button below pause at '+width);
      check(layout.d.x>=0&&layout.d.y>=0&&layout.d.right<=width+1&&layout.d.bottom<=height+1&&layout.scroll,'dialog fits '+width);
      check(await page.locator('.auto-battle-choices [data-turns="1"]').getAttribute('aria-checked')==='true','one turn default');
      await page.screenshot({path:path.join(output,width+'x'+height+'.png')});report.views.push(layout);
      await page.keyboard.press('Escape');check(await page.locator('#auto-battle-modal').isHidden(),'escape closes dialog');
    }
    await page.setViewportSize({width:1280,height:720});await open();
    const initial=await page.evaluate(()=>({round:state.round,revision:state.revision}));
    await page.locator('.auto-battle-choices [data-turns="2"]').click();
    check(await page.evaluate(revision=>state.revision===revision,initial.revision),'selecting duration does not start or commit');
    await page.locator('#auto-battle-confirm').click();await idle();
    const completed=await page.evaluate(()=>({round:state.round,active:state.activeFaction===state.playerFaction,c:state.playerAi}));
    check(completed.round===initial.round+2&&completed.active,'two automatic full rotations reach player');
    check(!completed.c.autoBattle&&completed.c.autoBattleTurnsRemaining===0&&completed.c.tasks[0].enabled,'exact expiry preserves routes');
    await page.evaluate(()=>{closeDetail();turnUi.pending=null;turnUi.open=false;});
    await open();await page.locator('.auto-battle-choices [data-turns="0"]').click();await page.locator('#auto-battle-confirm').click();
    await page.waitForFunction(()=>state.playerAi.autoBattle&&document.getElementById('auto-battle-modal').hidden);
    await page.locator('#auto-battle-button').click();await idle();
    check(await page.evaluate(()=>!state.playerAi.autoBattle&&!state.playerAi.endingTurn&&state.playerAi.tasks[0].enabled),'running button stops after in-flight commit and preserves task');
    check(report.errors.length===0&&report.missing.length===0,'no browser errors or missing resources');
    report.errors=report.errors.slice(0,10);console.log(JSON.stringify(report));await fs.writeFile(path.join(output,'result.json'),JSON.stringify(report,null,2));
  }catch(e){await page.screenshot({path:path.join(output,'failure.png')});throw e;}finally{await browser.close();}
})().catch(e=>{console.error(e.message);process.exitCode=1;});
