'use strict';
const fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2],folder=path.resolve(process.argv[3]);
(async()=>{
  const fixture=JSON.parse(await fs.readFile(path.join(folder,'full-mod-verification.json'),'utf8'));
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
  const report={checks:0,errors:[],missing:[],views:[]},check=(v,s)=>{assert.ok(v,s);report.checks++;};
  try{
    const page=await browser.newPage();page.on('pageerror',e=>report.errors.push(e.message));page.on('response',r=>{if(r.status()>=400&&!r.url().endsWith('/favicon.ico'))report.missing.push(r.url());});
    const activate=await page.request.get(base+'/api/mods?q='+encodeURIComponent(JSON.stringify({op:'activate',key:fixture.key})));
    check((await activate.json()).active===fixture.key,'isolated QA host activates the complete Mod');
    await page.goto(base);await page.waitForFunction(()=>startupReady,null,{timeout:180000});
    await page.evaluate(f=>start(f.scenario,f.country),fixture);
    for(const [width,height] of [[1280,720],[844,390],[390,844]]){
      await page.setViewportSize({width,height});
      const result=await page.evaluate(async()=>{
        const unit=state.units.find(u=>u.owner===state.playerFaction)||state.units[0],p=unitPoint(unit);view.x=p.x;view.y=p.y;view.zoom=1.4;clampView();
        const profile=visualProfile(unit);await Promise.all(effects.profileLibraries(profile).map(loadLibrary));
        let bodies=0,old=battlefield.unitAnimation;
        battlefield.unitAnimation=function(...args){bodies++;return old.apply(this,args);};
        try{render(performance.now(),true);return {units:state.units.length,cells:state.cells.length,bodies,libraries:effects.profileLibraries(profile),
          active:catalog.activeMod?.key,scenario:state.scenario,noticeInterface:typeof effects.notices==='function',rawPlayer:typeof effects.animation==='function',
          story:!!state.story};}finally{battlefield.unitAnimation=old;}
      });
      check(result.units===fixture.units&&result.cells===fixture.cells,'complete Mod scale remains present');
      check(result.bodies>0&&result.noticeInterface&&result.rawPlayer,'shared renderer and animation interfaces render Mod units');
      report.views.push({width,height,...result});
    }
    check(!report.errors.length&&!report.missing.length,'complete Mod page has no script or asset failure');
  }finally{await fs.writeFile(path.join(folder,'full-mod-browser.json'),JSON.stringify(report,null,2)+'\n');await browser.close();}
  console.log(JSON.stringify(report));
})().catch(error=>{console.error(error.message);process.exitCode=1;});
