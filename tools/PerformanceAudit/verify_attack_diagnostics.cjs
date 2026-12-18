'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path');
const {createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const web=path.resolve(process.argv[2]),output=path.resolve(process.argv[3]);
const report={scope:'Controlled attack responses through the actual touch, command, combat and diagnostic functions',cases:[]};
(async()=>{
  await fs.mkdir(output,{recursive:true});
  const html=await fs.readFile(path.join(web,'index.html'),'utf8'),app=await fs.readFile(path.join(web,'app.js'),'utf8');
  const section=(start,end)=>{
    const begin=app.indexOf(start),finish=app.indexOf(end,begin);
    assert.ok(begin>=0&&finish>begin,start);
    return app.slice(begin,finish);
  };
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  try{
    const page=await browser.newPage({viewport:{width:844,height:390},hasTouch:true});
    await page.route('**/*',route=>route.abort());
    await page.setContent(html.replace(/<meta[^>]+http-equiv="Content-Security-Policy"[^>]*>/g,'')
      .replace(/<script\b[^>]*>[\s\S]*?<\/script>/g,'').replace(/<link[^>]*>/g,''));
    await page.addStyleTag({content:'[hidden]{display:none!important}html,body,#play,#map{margin:0;width:100%;height:100%}#map{position:fixed;inset:0}#play>*:not(#map){display:none}'});
    await page.addScriptTag({content:await fs.readFile(path.join(web,'movement-diagnostics.js'),'utf8')});
    await page.evaluate(()=>{
      window.$=id=>document.getElementById(id);
      $('startup-splash').hidden=true;$('startup-status').hidden=true;$('loading-screen').hidden=true;$('menu').hidden=true;$('play').hidden=false;
      window.canvas=$('map');canvas.width=844;canvas.height=390;
      window.hits=[];window.combatMotions=new Map();window.facings=new Map();window.motions=new Map();
      window.busy=false;window.stageIntroOpen=false;window.turnUi={open:false};window.pendingSelection=null;
      window.aiRunning=false;window.skipAi=false;window.pendingStoryTutorial=null;window.tutorial=null;
      window.selectionRequest=0;window.pointers=new Map();window.dragged=false;
      window.mapInputBlocked=()=>false;window.resetMapGesture=()=>pointers.clear();
      canvas.addEventListener('pointerdown',e=>pointers.set(e.pointerId,{}));
      window.aiControl={mode:false,input:()=>false};window.skillTargeting={current:()=>null};
      window.closeSingleAction=()=>{};window.refreshHud=()=>{};window.refreshSelectionControls=()=>{};window.notice=()=>{};
      window.movementTestContext=()=>({scenario:'controlled-attack',speed:2});
      window.mapPick=()=>({cell:1});window.screenToWorld=()=>({x:0,y:0});
      window.unitPoint=unit=>({x:unit.cell*64,y:0});window.visualProfile=unit=>unit.profile;
      window.playImpact=()=>{};window.beginDeath=()=>{};window.presentationDelay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
      window.effects={
        parts:profile=>[profile],attackProfile:profile=>profile,
        attackPlan:()=>({duration:300,firstShot:60,hitAt:200,timeline:'shot',segments:[{start:0,end:300}]}),
        timeline(){},effect(){}
      };
      window.libraries=new Map([['attack',{}]]);
      window.damageNumbers={add:amount=>hits.push(amount)};
      window.failure=(code,message)=>message;
      window.performanceLog={};
      const profile={library:'attack',partLayer:0,part:0,partX:0,partY:0,x:0,y:0,scale:1};
      window.resetAttack=counterattack=>{
        const attacker={id:'a',owner:'friendly',cell:0,category:'artillery',profile,health:100};
        const defender={id:'b',owner:'enemy',cell:1,category:'infantry',profile,health:100};
        window.state={scenario:'controlled-attack',revision:1,activeFaction:'friendly',playerFaction:'friendly',
          cells:[{active:true,sea:false},{active:true,sea:false}],units:[attacker,defender]};
        window.selected=attacker;window.selection={cell:0,targets:[1],range:[]};
        window.settings={speed:2};window.counterattack=counterattack;
        window.fetchError=false;window.hits=[];combatMotions.clear();window.busy=false;
      };
      window.fetch=async()=>{
        const next={...state,revision:2,combat:{attacker:'a',defender:'b',damage:20,counterDamage:5,counterattack:window.counterattack,attackLayer:0,counterLayer:0}};
        return new Response(JSON.stringify(fetchError?{ok:false,message:'controlled rejection'}:{ok:true,data:next}),
          {headers:{'X-Ew4-Dispatch-Ms':'5.125','X-Ew4-Phases':JSON.stringify({storeQueue:.01,clientQueue:.01,command:4,attackPreview:1,execute:1.5,commit:1,view:.5,serialize:.4})}});
      };
      window.movementDiagnostics=new Ew4MovementDiagnostics({start:()=>JSON.stringify({version:'test'}),
        stop:()=>JSON.stringify([]),save(){}},{notice,inBattle:()=>true,build:()=>'test',resume(){}});
      let frame=0;
      window.requestRender=()=>{
        if(frame)return;
        frame=requestAnimationFrame(time=>{
          frame=0;
          movementDiagnostics.frame(selection,motions,time,{renderer:{}},canvas,combatMotions);
          if(movementDiagnostics.attack)requestRender();
        });
      };
    });
    for(const source of [
      section('async function rpc(', '\nfunction failure('),
      section('async function playCombat(', '\nfunction playImpact('),
      section('async function act(', '\nfunction runAi('),
      section('async function selectCell(', '\nfunction scheduleMovementNavigation(')
    ])await page.addScriptTag({content:source});
    await page.evaluate(()=>{
      window.installState=async(next,center,move,measurement)=>{
        if(measurement)movementDiagnostics.mark(measurement,'presentationAssetsReady');
        await playCombat(next.combat,new Set(),measurement);
        window.state=next;window.selected=undefined;window.selection=undefined;
      };
    });
    await page.addScriptTag({content:section("canvas.addEventListener('pointerup',e=>{","\ncanvas.addEventListener('pointercancel'")});
    for(const counterattack of [false,true]){
      await page.evaluate(counterattack=>{resetAttack(counterattack);movementDiagnostics.start();},counterattack);
      await page.touchscreen.tap(120,120);
      await page.waitForFunction(()=>movementDiagnostics.session.actions.some(a=>a.op==='attack'&&a.status==='complete'));
      const result=await page.evaluate(()=>{
        movementDiagnostics.stop();
        return {record:movementDiagnostics.report.actions[0],count:movementDiagnostics.report.actions.length,hits};
      });
      assert.equal(result.count,1);
      const a=result.record;
      assert.equal(a.op,'attack');assert.equal(a.status,'complete');assert.equal(a.counterattack,counterattack);
      assert.equal(a.dispatchMs,5.125);assert.equal(a.backendMs.attackPreview,1);
      for(const key of ['presentationAssetsReady','attackQueued','attackAnimationSubmitted','firstShotSubmitted','damageQueued','damageSubmitted','commandFinished','readySubmitted'])
        assert.ok(Number.isFinite(a.stages[key]),key);
      assert.ok(a.stages.attackAnimationSubmitted<=a.stages.firstShotSubmitted);
      assert.ok(a.stages.firstShotSubmitted<=a.stages.damageSubmitted);
      assert.ok(a.stages.damageQueued<=a.stages.damageSubmitted);
      assert.ok(a.stages.damageSubmitted<=a.stages.readySubmitted);
      assert.ok(a.frameIntervalsMs.length>0);
      assert.equal(result.hits.length,counterattack?2:1);
      report.cases.push({counterattack,status:a.status,frames:a.frameIntervalsMs.length,hits:result.hits.length});
    }
    await page.evaluate(()=>{resetAttack(false);movementDiagnostics.start();fetchError=true;});
    await page.touchscreen.tap(120,120);
    await page.waitForFunction(()=>movementDiagnostics.session.actions.some(a=>a.status==='error'));
    assert.equal(await page.evaluate(()=>movementDiagnostics.session.actions[0].op),'attack');
    await page.evaluate(()=>movementDiagnostics.stop());
    await page.evaluate(()=>{resetAttack(false);movementDiagnostics.start();});
    await page.touchscreen.tap(120,120);
    await page.waitForFunction(()=>movementDiagnostics.session.actions[0]?.stages.attackQueued!=null);
    await page.evaluate(()=>movementDiagnostics.stop());
    assert.equal(await page.evaluate(()=>movementDiagnostics.report.actions[0].status),'interrupted');
    report.rejectionAndInterruptionVerified=true;
    await page.evaluate(async()=>{
      resetAttack(false);movementDiagnostics.start();
      await rpc('action',{op:'end'});await rpc('action',{op:'ai_batch'});
      movementDiagnostics.stop();
    });
    const turnRequests=await page.evaluate(()=>movementDiagnostics.report.turnRequests);
    assert.equal(turnRequests.length,2);
    assert.deepEqual(turnRequests.map(r=>r.op),['end','ai_batch']);
    assert.ok(turnRequests.every(r=>r.status==='complete'&&r.dispatchMs===5.125&&r.backendMs.execute===1.5));
    report.turnRequestSamplingVerified=true;
    await page.evaluate(async()=>{
      resetAttack(false);movementDiagnostics.start();
      await rpc('diplomacy');await rpc('save',{slot:1});
      await new Promise(resolve=>requestAnimationFrame(resolve));
      const end=performance.now()+85;while(performance.now()<end){}
      await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)));
      $('menu-button').click();
      const ctx={stats:{quads:105,uploads:4,evictions:1},sourcePixels:1000};
      movementDiagnostics.renderFrame(performance.now(),22,ctx,{visibleUnits:[1,2],visibleCells:[1,2,3]},canvas,100);
      ctx.stats={quads:110,uploads:6,evictions:2};
      movementDiagnostics.renderFrame(performance.now(),18,ctx,{visibleUnits:[1],visibleCells:[1,2]},canvas,105);
      await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)));
      movementDiagnostics.stop();
    });
    const experience=await page.evaluate(()=>movementDiagnostics.report);
    assert.deepEqual(experience.requests.map(r=>r.route),['diplomacy','save']);
    assert.ok(experience.frameGaps.maxMs>=50&&experience.frameGaps.over50Ms>0);
    assert.ok(experience.interactions.some(r=>r.target==='menu-button'&&Number.isFinite(r.feedbackSubmittedMs)));
    assert.equal(experience.rendering.frames,2);assert.equal(experience.rendering.maxQuads,5);
    assert.equal(experience.rendering.uploads,2);assert.equal(experience.rendering.evictions,1);
    report.generalRequestsUiAndFrameGapsVerified=true;
  }finally{
    await browser.close();
    await fs.writeFile(path.join(output,'attack-verification.json'),JSON.stringify(report,null,2)+'\n');
  }
  console.log(JSON.stringify(report));
})().catch(error=>{console.error(error.stack);process.exitCode=1;});
