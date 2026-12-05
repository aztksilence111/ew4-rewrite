'use strict';
const fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2]||'http://127.0.0.1:56367',out=path.resolve(process.argv[3]||'build/player-ai-production/browser');
(async()=>{
  await fs.mkdir(out,{recursive:true});const report={checks:0,errors:[],missing:[],cases:[]},check=(v,s)=>{assert.ok(v,s);report.checks++;};
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
  try{
    for(const [renderer,fast,width,height] of [['pixi',false,1280,720],['canvas',true,844,390]]){
      const page=await browser.newPage({viewport:{width,height}});page.on('pageerror',e=>report.errors.push(e.message));
      page.on('response',r=>{if(r.status()>=400&&!r.url().endsWith('/favicon.ico'))report.missing.push(r.url());});
      await page.goto(base+'/?renderer='+renderer);await page.waitForFunction(()=>startupReady,null,{timeout:120000});
      const before=await page.evaluate(async fast=>{
        settings.autoTurnFast=fast;settings.speed=5;await load(1,2);stageIntroOpen=false;document.getElementById('detail-modal').hidden=true;
        window.productionCalls=[];window.productionRecruitCues=[];window.productionSend=rpc;
        rpc=async(...args)=>{const next=await productionSend(...args);if(args[0]==='action'){
          productionCalls.push(args[1]?.op);for(const n of next.notices||next.state?.notices||[])if(n.kind==='unit.recruited')productionRecruitCues.push(n.subject);
        }return next;};
        return {units:state.units.filter(u=>u.owner===state.playerFaction).length,money:state.factions.find(f=>f.id===state.playerFaction).resources.money,round:state.round};
      },fast);
      check(before.units===0,'fixture has empty army before auto button '+renderer);
      await page.locator('#auto-battle-button').click();await page.waitForFunction(()=>autoBattle.opened&&!autoBattle.pending);
      check((await page.locator('.auto-battle-help').evaluate(e=>e.querySelector('.original-text')?.getAttribute('aria-label')||e.textContent)).includes('自动招军'),'auto dialog explains recruitment');
      await page.locator('.auto-battle-option[data-turns="1"]').click();await page.locator('#auto-battle-confirm').click();
      await page.waitForFunction(()=>state.units.some(u=>u.owner===state.playerFaction),null,{timeout:120000});
      if(await page.evaluate(()=>state.playerAi.autoBattle))await page.locator('#auto-battle-button').click();
      await page.waitForFunction(()=>!aiRunning&&!aiTask&&!autoBattle.pending,null,{timeout:120000});
      const after=await page.evaluate(()=>({units:state.units.filter(u=>u.owner===state.playerFaction).length,
        money:state.factions.find(f=>f.id===state.playerFaction).resources.money,round:state.round,
        automatic:state.playerAi.autoBattle,calls:productionCalls,cues:productionRecruitCues,
        profiles:state.units.filter(u=>u.owner===state.playerFaction).map(u=>u.profile)}));
      check(after.units>0&&after.money<before.money,'real UI automation recruits and spends treasury '+renderer);
      check(!after.automatic,'stop or one-turn completion returns manual control '+renderer);
      check(after.calls.includes(fast?'ai_batch':'ai'),'selected playback uses the corresponding live API '+renderer);
      if(!fast)check(after.cues.length>0,'ordinary playback receives real recruitment notice');
      report.cases.push({renderer,fast,width,height,before,after});await page.screenshot({path:path.join(out,renderer+'.png')});await page.close();
    }
    check(!report.errors.length&&!report.missing.length,'no browser script errors or missing assets');
  }finally{await fs.writeFile(path.join(out,'report.json'),JSON.stringify(report,null,2)+'\n');await browser.close();}
  console.log(JSON.stringify(report));
})().catch(error=>{console.error(error.message);process.exitCode=1;});
