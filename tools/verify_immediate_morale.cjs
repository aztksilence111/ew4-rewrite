'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2],fixturePath=path.resolve(process.argv[3]),out=path.resolve(process.argv[4]);
(async()=>{
  await fs.mkdir(out,{recursive:true});const fixture=JSON.parse(await fs.readFile(fixturePath,'utf8'));
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
  const report={checks:0,errors:[],views:[]},check=(pass,label)=>{assert.ok(pass,label);report.checks++;};
  try{
    for(const renderer of ['pixi','canvas']){
      const page=await browser.newPage({viewport:{width:1280,height:720}});page.on('pageerror',e=>report.errors.push(e.message));
      await page.goto(base+'/?renderer='+renderer);await page.waitForFunction(()=>typeof startupReady!=='undefined'&&startupReady&&!busy,null,{timeout:120000});
      const result=await page.evaluate(async fixture=>{
        await load(fixture.slot,fixture.mode);stageIntroOpen=false;$('detail-modal').hidden=true;settings.speed=5;
        const previous=state.units.find(u=>u.id===fixture.target).morale,oldIds=new Set(state.units.map(u=>u.id));
        const originalRpc=rpc;let attacks=0;rpc=async(route,args,...rest)=>{if(route==='action'&&args.op==='attack')attacks++;return originalRpc(route,args,...rest);};
        try{
          await selectCell(fixture.cell,true,true);await act('recruit',{cell:fixture.cell,offer:fixture.offer});
          const target=state.units.find(u=>u.id===fixture.target),born=state.units.find(u=>!oldIds.has(u.id));
          const now=target.morale,draws=[],originalSprite=battlefield.api.sprite;
          const p=point(target.cell);view.x=p.x;view.y=p.y;view.zoom=1.5;clampView();
          battlefield.api.sprite=(...args)=>{draws.push(args[1]);return originalSprite(...args);};
          try{render(performance.now()+2000,true);}finally{battlefield.api.sprite=originalSprite;}
          await rpc('save',{mode:fixture.mode,slot:2});await load(2,fixture.mode);stageIntroOpen=false;$('detail-modal').hidden=true;
          const reloaded=state.units.find(u=>u.id===fixture.target).morale;
          await act('disband',{unit:born.id});
          return {previous,now,reloaded,released:state.units.find(u=>u.id===fixture.target).morale,
            markerVisible:draws.includes('morale_down1.png'),attacks};
        }finally{rpc=originalRpc;}
      },fixture);
      check(result.previous===0,renderer+' starts with no flank penalty');
      check(result.now===-1,renderer+' recruit immediately lowers target morale');
      check(result.markerVisible,renderer+' morale marker is drawn before attacking');
      check(result.reloaded===-1,renderer+' save/load preserves updated morale');
      check(result.released===0,renderer+' disband immediately releases flank');
      check(result.attacks===0,renderer+' no attack is needed for refresh');report.views.push({renderer,...result});await page.close();
    }
    check(report.errors.length===0,'no page exceptions');
  }finally{await browser.close();await fs.writeFile(path.join(out,'report.json'),JSON.stringify(report,null,2));}
  console.log(JSON.stringify(report));
})().catch(e=>{console.error(e.message);process.exitCode=1;});
