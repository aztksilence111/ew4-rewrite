'use strict';
const fs=require('node:fs/promises'),assert=require('node:assert/strict'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2],output=path.resolve(process.argv[3]);
(async()=>{
  await fs.mkdir(output,{recursive:true});
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  const report={checks:0,errors:[],cycles:[],source:'actual full Mod and frontend'};
  const check=(value,message)=>{assert(value,message);report.checks++;};
  try{
    for(const [width,height,renderer] of [[1280,720,'gpu'],[792,360,'gpu'],[390,844,'canvas']]){
      const page=await browser.newPage({viewport:{width,height}});
      page.on('pageerror',error=>report.errors.push(error.message));
      await page.goto(base+(renderer==='canvas'?'/?renderer=canvas':'/'));
      await page.waitForFunction(()=>startupReady,{timeout:120000});
      for(let cycle=0;cycle<2;cycle++){
        await page.evaluate(async()=>{
          const countries=await rpc('countries',{scenario:'conquest7'}),country=countries.find(c=>c.name.includes('云南')).id;
          await start('conquest7',country);
        });
        await page.waitForFunction(()=>state?.scenario==='conquest7'&&ctx&&ctx.stats?.frames>0||state?.scenario==='conquest7'&&ctx&&!ctx.gpu,{timeout:120000});
        const active=await page.evaluate(()=>({scenario:state.scenario,units:state.units.length,libraries:sceneResources.entries.size,
          gpu:!!ctx.gpu,frames:ctx.stats?.frames??0,sources:ctx.sources?.size??0}));
        check(active.scenario==='conquest7'&&active.units>20,'Real Mod did not reach a loaded world');
        check(active.libraries>0,'Battle atlas ownership was not registered');
        await page.evaluate(()=>showMain(true));
        const ended=await page.evaluate(()=>({entries:sceneResources.entries.size,unitFrames:battlefield.unitFrames.size,
          chunks:battlefield.chunks.size,pool:ctx.pool?.length??0,hasWorld:!!battlefield.state,hasUnits:!!battlefield.unitById,
          active:sceneResources.active,sources:ctx.sources?.size??0}));
        check(ended.entries===0&&ended.unitFrames===0&&ended.chunks===0&&!ended.hasWorld&&!ended.hasUnits&&!ended.active,'Scene exit retained resources or world indexes');
        check(ended.pool===0,'Scene exit retained GPU commands');
        report.cycles.push({width,height,renderer,cycle,active,ended});
      }
      await page.close();
    }
    check(report.errors.length===0,JSON.stringify(report.errors));
  }finally{
    await fs.writeFile(path.join(output,'result.json'),JSON.stringify(report,null,2));await browser.close();
  }
  console.log(JSON.stringify({checks:report.checks,errors:report.errors.length,viewports:3,cycles:report.cycles.length}));
})().catch(error=>{console.error(error.message);process.exitCode=1;});
