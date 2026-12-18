'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path');
const {createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2],folder=path.resolve(process.argv[3]);
const result={scenarios:[],viewports:[],errors:[],nativeBridge:'simulated for desktop UI verification'};
async function activate(key){
  const status=await fetch(base+'/api/mods?q='+encodeURIComponent(JSON.stringify({op:'activate',key}))).then(r=>r.json());
  assert.equal(status.active,key);
}
async function initialize(page){
  await page.goto(base);
  await page.waitForFunction(()=>startupReady);
}
async function mockBridge(context){
  await context.addInitScript(()=>{
    window.Ew4PerformanceReport={
      start:()=>JSON.stringify({model:'Desktop UI verification',version:'0.2.50-perf.2'}),
      stop:()=>JSON.stringify([{elapsedMs:0,processCpuMs:10,processPssKiB:1000,thermalStatus:0}]),
      save:json=>{window.savedReport=JSON.parse(json);window.ew4PerformanceExportStatus('报告已保存');}
    };
    const original=window.fetch;
    window.fetch=async(url,options)=>{
      const response=await original(url,options);
      if(typeof url==='string'&&url.endsWith('&perf=1')){
        const headers=new Headers(response.headers);headers.set('X-Ew4-Dispatch-Ms','2.731');
        return new Response(response.body,{status:response.status,headers});
      }
      return response;
    };
  });
}
(async()=>{
  await fs.mkdir(folder,{recursive:true});
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
    args:['--mute-audio','--enable-webgl','--use-angle=swiftshader']});
  try{
    await activate(null);
    const normal=await browser.newPage({viewport:{width:960,height:480},hasTouch:true});
    normal.on('pageerror',e=>result.errors.push(e.message));
    await initialize(normal);
    await normal.locator('#main-settings').tap();
    assert.equal(await normal.locator('#movement-diagnostics-open').count(),0);
    for(const id of ['commander-records-open','portrait-gallery-open','item-gallery-open']){
      assert.equal(await normal.locator('#'+id).isVisible(),true,id+' remains available');
    }
    await normal.locator('#commander-records-open').tap();
    await normal.locator('#commander-records').waitFor({state:'visible'});
    await normal.locator('#commander-records-close').tap();
    await normal.locator('#portrait-gallery-open').tap();
    await normal.locator('#portrait-gallery').waitFor({state:'visible'});
    await normal.evaluate(()=>window.ew4Back());
    await normal.locator('#item-gallery-open').tap();
    await normal.locator('#item-gallery').waitFor({state:'visible'});
    await normal.evaluate(()=>window.ew4Back());
    await normal.close();

    const context=await browser.newContext({viewport:{width:960,height:480},hasTouch:true,deviceScaleFactor:2});
    await mockBridge(context);
    const page=await context.newPage();
    page.on('pageerror',e=>result.errors.push(e.message));
    await initialize(page);
    for(const viewport of [{width:844,height:390},{width:390,height:844},{width:960,height:480}]){
      await page.setViewportSize(viewport);
      await page.locator('#main-settings').tap();
      assert.equal(await page.locator('#movement-diagnostics-open').isVisible(),true);
      const entry=await page.locator('#movement-diagnostics-open').boundingBox();
      assert.ok(entry.y<viewport.height&&entry.x>=0);
      await page.locator('#movement-diagnostics-open').tap();
      const geometry=await page.locator('.movement-diagnostics-panel').boundingBox();
      assert.ok(geometry.x>=0&&geometry.y>=0&&geometry.x+geometry.width<=viewport.width+.5&&geometry.y+geometry.height<=viewport.height+.5);
      assert.equal(await page.locator('#movement-diagnostics-start').isEnabled(),true);
      assert.equal(await page.locator('#movement-diagnostics-export').isEnabled(),false);
      result.viewports.push({viewport,geometry});
      await page.locator('#movement-diagnostics-close').tap();
      await page.locator('#confirm-settings').tap();
    }

    async function sample(scenario,faction){
      await page.evaluate(([scenario,faction])=>start(scenario,faction),[scenario,faction]);
      await page.evaluate(async()=>{
        for(let i=0;i<60&&state.story;i++){
          const option=state.story.choices.find(c=>c.available);
          await act(option?'story_choice':'story_next',{offer:state.story.id,tag:state.story.node,target:option?.id});
        }
        if(state.story)throw Error('Opening story still active');
        if(state.dialogue)await act('dialogue');
      });
      const plan=await page.evaluate(async()=>{
        settings.speed=1;settings.hd=false;
        for(const unit of state.units.filter(u=>u.owner===state.playerFaction&&u.canNavigateMove&&u.layer!=='air')){
          const options=await rpc('action',{op:'select',cell:unit.cell,revision:state.revision,...(state.unitLayers?{unit:unit.id}:{})});
          const origin=point(unit.cell);
          const destination=options.range.filter(cell=>cell!==unit.cell&&!state.units.some(u=>u.cell===cell)&&state.cells[cell].owner===state.playerFaction)
            .sort((a,b)=>Math.hypot(point(b).x-origin.x,point(b).y-origin.y)-Math.hypot(point(a).x-origin.x,point(a).y-origin.y))[0];
          if(destination==null)continue;
          Object.assign(view,{x:origin.x,y:origin.y,zoom:1.2});clampView();requestRender();
          return {from:unit.cell,to:destination};
        }
        throw Error('No reachable destination');
      });
      await page.locator('#menu-button').tap();
      await page.locator('#pause-movement-diagnostics').tap();
      await page.locator('#movement-diagnostics-start').tap();
      assert.equal(await page.locator('#movement-diagnostics-modal').isVisible(),false);
      assert.equal(await page.locator('#pause').isVisible(),false);
      async function tapCell(cell){
        const position=await page.evaluate(cell=>{
          const p=point(cell),x=viewport.w/2+(p.x-view.x)*view.zoom,y=viewport.h/2+(p.y-view.y)*view.zoom;
          return {x,y,hit:mapPick(x,y).cell,element:document.elementFromPoint(x,y)?.id};
        },cell);
        assert.equal(position.hit,cell);
        assert.equal(position.element,'map');
        await page.touchscreen.tap(position.x,position.y);
      }
      await tapCell(plan.from);
      await page.waitForFunction(()=>movementDiagnostics.session.actions.some(a=>a.op==='select'&&a.status==='complete'));
      await tapCell(plan.to);
      await page.waitForFunction(()=>movementDiagnostics.session.actions.some(a=>a.op==='move'&&a.status==='complete'));
      await page.locator('#menu-button').tap();
      await page.locator('#pause-movement-diagnostics').tap();
      await page.locator('#movement-diagnostics-export').tap();
      const data=await page.evaluate(()=>savedReport);
      assert.equal(data.actions.length,2);
      const [selection,move]=data.actions;
      assert.equal(selection.status,'complete');
      assert.equal(move.status,'complete');
      assert.equal(move.context.scenario,scenario);
      assert.equal(move.dispatchMs,2.731);
      assert.ok(move.stages.requestSent<=move.stages.responseHeaders);
      assert.ok(move.stages.responseParsed<=move.stages.animationSubmitted);
      assert.ok(move.stages.animationSubmitted<=move.stages.firstDisplacementSubmitted);
      assert.ok(move.stages.firstDisplacementSubmitted<=move.stages.readySubmitted);
      assert.ok(move.frameIntervalsMs.length>0);
      assert.deepEqual(await page.evaluate(()=>JSON.parse(localStorage.getItem('ew4.movementReport'))),data);
      result.scenarios.push({scenario,faction,actions:data.actions.length,render:move.render,revision:move.context.contentRevision,frames:move.frameIntervalsMs.length});
      await page.locator('#movement-diagnostics-close').tap();
      await page.reload();await page.waitForFunction(()=>startupReady);
      await page.locator('#main-settings').tap();await page.locator('#movement-diagnostics-open').tap();
      await page.locator('#movement-diagnostics-export').tap();
      assert.deepEqual(await page.evaluate(()=>savedReport),data);
      await page.screenshot({path:path.join(folder,'sampling-panel.png')});
      await page.locator('#movement-diagnostics-close').tap();await page.locator('#confirm-settings').tap();
    }
    await sample('conquest1','fra');
    const status=await fetch(base+'/api/mods').then(r=>r.json());
    assert.equal(status.import.status,'complete');
    await activate(status.import.key);
    await page.reload();await page.waitForFunction(()=>startupReady);
    await sample('conquest7','c15yn');
    assert.deepEqual(result.errors,[]);
    await context.close();
  }finally{
    await browser.close();
    await fs.writeFile(path.join(folder,'browser-verification.json'),JSON.stringify(result,null,2)+'\n');
  }
  console.log(JSON.stringify(result));
})().catch(e=>{console.error(e.message);process.exitCode=1;});
