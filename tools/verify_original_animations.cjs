'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2]||'http://127.0.0.1:56365',out=path.resolve(process.argv[3]||'build/original-animations/browser');
const report={checks:0,errors:[],missing:[],combats:[],resources:{}},check=(pass,label)=>{assert.ok(pass,label);report.checks++;};
(async()=>{
  await fs.mkdir(out,{recursive:true});const fixtures=JSON.parse(await fs.readFile(path.join(out,'../fixtures.json'),'utf8')).fixtures;
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
  try{
    for(const [renderer,width,height] of [['pixi',1280,720],['canvas',1280,720],['pixi',844,390],['canvas',390,844]]){
      const context=await browser.newContext({viewport:{width,height},hasTouch:width<1000,isMobile:width<1000}),page=await context.newPage();
      page.on('pageerror',e=>report.errors.push(e.message));page.on('response',r=>{if(r.status()>=400&&!r.url().endsWith('/favicon.ico'))report.missing.push(r.url());});
      await page.goto(base+'/?renderer='+renderer);await page.waitForFunction(()=>startupReady,null,{timeout:120000});
      for(const fixture of fixtures){
        const result=await page.evaluate(async fixture=>{
          await load(fixture.slot,1);stageIntroOpen=false;$('detail-modal').hidden=true;settings.speed=3;
          const target=state.units.find(u=>u.id===fixture.defender),p=unitPoint(target);view.x=p.x;view.y=p.y;view.zoom=1.5;clampView();
          const calls=[],draws=[],timeline=effects.timeline,animate=effects.api.animation,send=rpc;let response;
          effects.timeline=function(name,x,y,options){calls.push({name,x,y});return timeline.call(this,name,x,y,options);};
          effects.api.animation=function(lib,item,tick,...args){if(lib===libraries.get('anim_upgrade')&&item)draws.push(item.name);return animate(lib,item,tick,...args);};
          rpc=async(...args)=>{const result=await send(...args);if(args[0]==='action'&&args[1]?.op==='attack')response=result;return result;};
          try{await act('attack',{unit:fixture.attacker,target:fixture.defender});requestRender();await new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r)));}
          finally{effects.timeline=timeline;effects.api.animation=animate;rpc=send;}
          return {calls,draws,combat:response?.combat,health:state.units.find(u=>u.id===fixture.defender)?.health??0};
        },fixture);
        check(result.combat?.offensiveProc===fixture.offensiveProc&&result.combat?.defensiveProc===fixture.defensiveProc,renderer+' '+fixture.kind+' actual response flags');
        for(const [name,expected] of [['assaultart',fixture.offensiveProc],['defenseart',fixture.defensiveProc],['getrefresh',fixture.kind==='kill']]){
          check(result.calls.filter(c=>c.name===name).length===(expected?1:0),renderer+' '+fixture.kind+' exact cue '+name);
          if(expected)check(result.draws.includes(name==='getrefresh'?'refresh':name),renderer+' '+fixture.kind+' actual animation frame '+name);
        }
        check(result.health===fixture.healthAfter,renderer+' '+fixture.kind+' health');
        report.combats.push({renderer,width,height,kind:fixture.kind,cues:result.calls.map(c=>c.name),draws:[...new Set(result.draws)]});
      }
      const smoke=await page.evaluate(async()=>{
        const unit=state.units.find(u=>u.owner===state.playerFaction),cell=unit.cell,p=point(cell),original=state;
        view.x=p.x;view.y=p.y;view.zoom=1.5;clampView();
        await installState({...state,revision:state.revision+1,notices:[],cells:state.cells.map((c,i)=>i===cell?{...c,active:true,buildingKind:'industry',buildingLevel:3,buildingStyle:1,buildingConstructionTurns:0}:c)},true);
        view.x=p.x;view.y=p.y;view.zoom=1.5;clampView();
        const animate=effects.api.animation,ticks=[];
        effects.api.animation=function(lib,item,tick,...args){if(lib===libraries.get('anim_smoke')&&item?.name==='smoke')ticks.push(tick);return animate(lib,item,tick,...args);};
        try{render(performance.now(),true);const first=ticks.length;render(performance.now()+250,true);return {first,second:ticks.length-first,changed:new Set(ticks).size>1,animated:battlefield.animated};}
        finally{effects.api.animation=animate;await installState(original,true);}
      });
      check(smoke.first>0&&smoke.second>0&&smoke.changed&&smoke.animated,renderer+' dynamic smoke survives cached ground');
      if(renderer==='pixi'&&width===1280){
        report.resources=await page.evaluate(async()=>{
          const libNames=['anim_fire','anim_smoke','anim_upgrade','army_armoredcar','army_artillery','army_fort','army_grenadier','army_guards','army_guardscavalry','army_heavycavalry','army_lightcavalry','army_lightinfantry','army_lineinfantry','army_militia','army_ship','choose','maptext','strategicmap'];
          await Promise.all(libNames.map(loadLibrary));
          const canvas=document.createElement('canvas');canvas.width=canvas.height=512;const draw=canvas.getContext('2d');
          const api={...effects.api,volume:()=>0},fx=effects.data,result={particleVisible:[],timelineVisible:[],blankParticles:[],blankTimelines:[],soundOnly:[],alternate:0,alternateErrors:[],unboundVisible:0,rawClips:0};
          const visible=cue=>{
            for(const age of [.05,.15,.3,.6,1]){
              const local=new Ew4Effects.Effects(api,fx);const now=performance.now();draw.clearRect(0,0,512,512);
              local.play(cue,256,256,{started:now-age*1000});local.frame(draw,now);
              const pixels=draw.getImageData(0,0,512,512).data;local.dispose();if(pixels.some((v,i)=>i%4===3&&v>0))return true;
            }return false;
          };
          for(const [name,defs] of Object.entries(fx.definitions)){
            if(defs.some(d=>!manifest.atlases.eff[d.parameters.image.file]))continue;
            (visible({effect:name})?result.particleVisible:result.blankParticles).push(name);
          }
          for(const [name,events] of Object.entries(fx.timelines)){
            if(events.some(e=>e.type==='effect'&&e.name&&!fx.definitions[e.name]))continue;
            // Some original firing cues start after a long artillery windup.
            const starts=events.map(e=>Number(e.at)||0),offset=Math.min(...starts),shifted={...fx,timelines:{[name]:events.map(e=>({...e,at:Number(e.at||0)-offset}))}};
            const local=new Ew4Effects.Effects(api,shifted);const now=performance.now();draw.clearRect(0,0,512,512);local.timeline(name,256,256,{started:now-300});local.frame(draw,now);
            const pixels=draw.getImageData(0,0,512,512).data,has=pixels.some((v,i)=>i%4===3&&v>0);local.dispose();
            if(has)result.timelineVisible.push(name);
            else if(events.every(e=>e.type==='effect'&&!e.name))result.soundOnly.push(name);
            else result.blankTimelines.push(name);
          }
          for(const [key,definition] of Object.entries(fx.motions)){
            if(!definition.motions.some(m=>Number(m.index||0)===1&&m.type==='attack'))continue;
            const base={kind:'Infantry',grade:0,stats:{weapon:'guns'}},profile=effects.visuals.fromDefinition(base,key),lib=libraries.get(profile.library);
            for(const side of [-1,1])for(const category of ['infantry','naval','fort']){
              const expected=effects.motion(profile,'attack',side,category==='infantry'?0:1)?.name;
              const plan=effects.attackPlan(profile,lib,'infantry',side,1,category);
              if(plan.segments[0]?.name!==expected)result.alternateErrors.push([key,side,category,expected,plan.segments[0]?.name]);
              result.alternate++;
            }
          }
          const lib=libraries.get('army_armoredcar');
          for(const item of lib.items.filter(i=>/^(15[0-8])(射击1?|准备)$/.test(i.name))){
            draw.clearRect(0,0,512,512);draw.save();draw.translate(256,256);animation(lib,item,item.duration/2,0,draw);draw.restore();
            if(draw.getImageData(0,0,512,512).data.some((v,i)=>i%4===3&&v>0))result.unboundVisible++;
          }
          for(const name of libNames){const library=libraries.get(name);for(const item of library.items.filter(i=>i.kind===0&&i.duration>1)){
            const local=new Ew4Effects.Effects(api,fx);if(local.animation(name,item.name,256,256)>0)result.rawClips++;local.dispose();
          }}
          return result;
        });
        check(report.resources.blankParticles.length===0,'all complete original particles visibly render '+JSON.stringify(report.resources.blankParticles));
        check(report.resources.blankTimelines.length===0&&report.resources.soundOnly.length===16,'complete visual timelines render; original sound-only cues stay sound-only');
        check(report.resources.alternateErrors.length===0&&report.resources.alternate>1000,'all alternate attack variants select by target');
        check(report.resources.unboundVisible===27,'all 27 unbound original clips visibly render');
        check(report.resources.rawClips>1000,'raw clip player accepts all imported animated symbols');
        report.lifecycle=await page.evaluate(async()=>{
          let resolve;const loaded=new Map(),api={...effects.api,libraries:loaded,loadLibrary:()=>new Promise(r=>resolve=r),volume:()=>0};
          const local=new Ew4Effects.Effects(api,effects.data);local.animation('delayed','clip',0,0);local.clear();
          loaded.set('delayed',{byName:new Map([['clip',{duration:10}]]),fps:24});resolve();await Promise.resolve();await Promise.resolve();
          const cancelled=local.instances.length===0;local.dispose();
          const base=state,unit=state.units[0],calls=[],effect=effects.effect,timeline=effects.timeline;
          effects.effect=(name)=>calls.push(name);effects.timeline=(name)=>calls.push(name);
          try{
            playAttachedEffects(base,{...base,notices:[{kind:'building.upgraded',subject:String(unit.cell)},{kind:'building.upgraded',subject:String(unit.cell)}]});
            const built=[...calls];calls.length=0;skipAi=true;
            try{await installState({...base,revision:base.revision+1,notices:[{kind:'building.upgraded',subject:String(unit.cell)}]});}finally{skipAi=false;}
            return {cancelled,built,skipped:[...calls]};
          }finally{effects.effect=effect;effects.timeline=timeline;await installState(base,true);}
        });
        check(report.lifecycle.cancelled,'scene clear cancels pending clip load');
        check(JSON.stringify(report.lifecycle.built)==='["effect_build.xml"]','construction cue deduplicates one site');
        check(report.lifecycle.skipped.length===0,'skip AI suppresses attached cues');
        report.technology=await page.evaluate(async()=>{
          await showMain();await menus.openChapter(catalog.chapters[0]);
          const rpc=menus.api.rpc,particle=menus.api.particleEffect,calls=[];let model=await rpc('technology',{group:0}),failed=false;
          model={...model,stars:1000,entries:model.entries.map(e=>({...e,level:e.slot===0?0:e.level,canUpgrade:e.slot===0}))};
          menus.api.rpc=async(route,command)=>{
            if(route!=='technology')return rpc(route,command);
            if(command?.op==='upgrade'){
              if(failed)throw Error('fixture rejected');
              model={...model,revision:model.revision+1,entries:model.entries.map(e=>e.slot===command.slot?{...e,level:e.level+1}:e)};
            }
            return model;
          };
          menus.api.particleEffect=(host,current,name)=>{calls.push({name,slot:host?.dataset.slot,level:host?.dataset.level,current:current()});return particle(host,current,name);};
          try{
            await menus.openTechnology();const upgrade=document.querySelector('[data-technology-upgrade]');await upgrade.onclick();
            const success=[...calls],canvasCount=document.querySelectorAll('.technology-cell canvas.original-particle-effect').length;calls.length=0;failed=true;await upgrade.onclick();
            return {success,canvasCount,rejected:[...calls]};
          }finally{menus.api.rpc=rpc;menus.api.particleEffect=particle;closeDetail();}
        });
        check(report.technology.success.length===1&&report.technology.success[0].name==='effect_unlocktech.xml'&&report.technology.success[0].slot==='0'&&report.technology.success[0].level==='1','technology success binds purchased level');
        check(report.technology.canvasCount===1&&report.technology.rejected.length===0,'technology overlay renders only after success');
      }
      await context.close();
    }
    check(report.errors.length===0&&report.missing.length===0,'browser scripts and assets');
  }finally{await fs.writeFile(path.join(out,'report.json'),JSON.stringify(report,null,2)+'\n');await browser.close();}
  console.log(JSON.stringify({checks:report.checks,combats:report.combats.length,particles:report.resources.particleVisible?.length,timelines:report.resources.timelineVisible?.length,blankTimelines:report.resources.blankTimelines,rawClips:report.resources.rawClips,errors:report.errors,missing:report.missing}));
})().catch(error=>{console.error(error.message);process.exitCode=1;});
