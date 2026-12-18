'use strict';
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2],out=path.resolve(process.argv[3]),before=process.argv[4];
(async()=>{
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
  const report={errors:[],runs:[],scope:'Edge desktop touch emulation, no Android acoustic or frame-time claim'};
  try{
    for(const variant of ['pixi','canvas']){
      const page=await browser.newPage({viewport:{width:1188,height:540},hasTouch:true,deviceScaleFactor:2});
      page.on('pageerror',error=>report.errors.push(error.message));
      if(before)await page.route(/\/(?:compat\/)?(?:battlefield|effects|ui-audio|app|pixi-battle)\.js(?:\?|$)/,route=>route.fulfill({contentType:'text/javascript',path:path.join(before,new URL(route.request().url()).pathname.split('/').pop())}));
      await page.goto(base+(variant==='canvas'?'/?renderer=canvas':''));await page.waitForFunction(()=>startupReady);
      await page.evaluate(()=>start('conquest1','fra'));
      await page.waitForTimeout(Number(process.env.EW4_IDLE_MS||300));
      const data=await page.evaluate(async()=>{
        const warmed={queue:battlefield.markerWarmQueue?.length,timer:!!battlefield.markerWarmTimer,paused:battlefield.api.warmingPaused,camera:battlefield.api.cameraActive,
          markerCount:battlefield.commanderMarkers?.size,healthCount:battlefield.healthArcs.size,sourceCount:ctx.sources?.size,newCode:!!battlefield.scheduleUnitMarkers};
        suspendRendering();const methods=['staticGround','units','labels','highlights','grid'];window.parts={};
        for(const name of methods){const original=battlefield[name];battlefield[name]=function(...args){const at=performance.now();try{return original.apply(this,args);}finally{parts[name]=(parts[name]||0)+performance.now()-at;}};}
        const origin={...view},scale=battlefield.detailScale,samples=[];
        for(let cycle=0;cycle<2;cycle++)for(const relative of [1,.9,.8,.7,.6,.5,.4,.3,.25,.3,.4,.5,.6,.7,.8,.9,1]){
          cameraInputUntil=performance.now()+150;Object.assign(view,origin,{zoom:scale*relative});clampView();parts={};
          const newSources=[],texture=ctx.texture;
          if(texture)ctx.texture=function(source,...args){if(!this.sources.has(source))newSources.push({src:source.src?.split('/').pop(),w:source.naturalWidth||source.width,h:source.naturalHeight||source.height});return texture.call(this,source,...args);};
          const builds=battlefield.staticBuilds||0,uploads=ctx.stats?.uploads||0,evictions=ctx.stats?.evictions||0,at=performance.now();render(at);suspendRendering();
          if(texture)ctx.texture=texture;
          samples.push({cycle,relative,ms:performance.now()-at,...parts,builds:(battlefield.staticBuilds||0)-builds,uploads:(ctx.stats?.uploads||0)-uploads,evictions:(ctx.stats?.evictions||0)-evictions,newSources});
          await new Promise(resolve=>setTimeout(resolve,16));
        }
        cameraInputUntil=0;
        const hidden=['grid','objectives','units','flags','unitMarkers','labels','highlights','playerOrders','tutorialArrow'];
        const originals=hidden.map(name=>battlefield[name]);hidden.forEach(name=>battlefield[name]=()=>{});
        render(performance.now(),true);suspendRendering();
        const groundPixels=canvas.toDataURL();
        battlefield.invalidateGround();render(performance.now(),true);suspendRendering();
        const freshGroundPixels=canvas.toDataURL();hidden.forEach((name,index)=>battlefield[name]=originals[index]);
        const groundHash=Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',new TextEncoder().encode(groundPixels))),b=>b.toString(16).padStart(2,'0')).join('');
        settings.speed=1;let result;
        for(const unit of state.units.filter(u=>u.owner===state.playerFaction&&u.canNavigateMove)){
          const selection=await rpc('action',{op:'select',cell:unit.cell,revision:state.revision});
          const target=selection.range.filter(c=>c!==unit.cell).sort((a,b)=>Math.hypot(point(b).x-point(unit.cell).x,point(b).y-point(unit.cell).y)-Math.hypot(point(a).x-point(unit.cell).x,point(a).y-point(unit.cell).y))[0];
          if(target==null)continue;
          const next=await rpc('action',{op:'move',unit:unit.id,cell:target,revision:state.revision}),movement=next.movements.find(m=>m.unit===unit.id);
          const positions=movement.path.map(point),motions=new Map([['probe',{path:movement.path,started:0,stepMs:255}]]),frames=[];
          const motion=motions.get('probe');
          for(let t=0;t<=(movement.path.length-1)*255;t+=1000/90){const p=Ew4Battlefield.pose(motion,state.width,t);frames.push({t,x:p.x,y:p.y,facing:p.facing});}
          result={path:movement.path,positions,frames};break;
        }
        return {gpu:!!ctx.gpu,warmed,samples,groundHash,groundPixels,freshGroundPixels,settledMatchesFresh:groundPixels===freshGroundPixels,movement:result,sourcePixels:ctx.sourcePixels||0};
      });
      if(!data.settledMatchesFresh)for(const key of ['groundPixels','freshGroundPixels'])fs.writeFileSync(path.join(path.dirname(out),variant+'-'+key+'.png'),Buffer.from(data[key].split(',')[1],'base64'));
      delete data.groundPixels;delete data.freshGroundPixels;
      assert(data.movement,'movement found');assert(data.settledMatchesFresh,variant+' settled ground matches a fresh render');report.runs.push({variant,...data});await page.close();
    }
    assert.equal(report.errors.length,0);fs.writeFileSync(out,JSON.stringify(report,null,2)+'\n');
    console.log(JSON.stringify(report.runs.map(run=>({variant:run.variant,gpu:run.gpu,maxMs:Math.max(...run.samples.map(s=>s.ms)),medianMs:run.samples.map(s=>s.ms).sort((a,b)=>a-b)[Math.floor(run.samples.length/2)],worst:[...run.samples].sort((a,b)=>b.ms-a.ms).slice(0,3),path:run.movement.path,positions:run.movement.positions}))));
  }finally{await browser.close();}
})().catch(error=>{console.error(error.message);process.exitCode=1;});
