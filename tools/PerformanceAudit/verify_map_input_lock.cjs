'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path');
const {createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const web=path.resolve(process.argv[2]),output=path.resolve(process.argv[3]);
(async()=>{
  await fs.mkdir(output,{recursive:true});
  const app=await fs.readFile(path.join(web,'app.js'),'utf8');
  const start=app.indexOf('let pointers=new Map()'),end=app.indexOf('\ndocument.querySelectorAll(\'[data-mode]\')',start);
  assert.ok(start>0&&end>start);
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  const result={scope:'Actual map handlers, touch input, mouse capture, wheel and modal transitions',cases:[]};
  try{
    const page=await browser.newPage({viewport:{width:844,height:390},hasTouch:true});
    const errors=[];page.on('pageerror',e=>errors.push(e.message));
    await page.setContent('<style>[hidden]{display:none!important}body{margin:0}canvas{width:844px;height:390px;touch-action:none}.modal{position:fixed;inset:0;background:#aaa8}button{position:fixed;top:4px;height:40px;width:100px;z-index:4}#diplomacy-entry{left:10px}#menu-button{left:120px}#skip-ai{left:230px}.modal button{top:100px}</style><div id="play"><canvas></canvas><button id="diplomacy-entry">外交</button><button id="menu-button">暂停</button><button id="skip-ai">快进</button></div><div id="pause" class="modal" hidden><button id="resume">返回</button></div><div id="settings" class="modal" hidden></div><div id="diplomacy-modal" class="modal" hidden><button id="close-diplomacy">返回</button></div><div id="movement-diagnostics-modal" class="modal" hidden><button id="export">停止并导出</button></div>');
    await page.evaluate(()=>{
      window.$=id=>document.getElementById(id);window.canvas=document.querySelector('canvas');
      Object.assign(window,{sessionTransition:false,stageIntroOpen:false,turnUi:{open:false},fast:false,following:false,
        view:{x:300,y:200,zoom:1},viewport:{w:844,h:390},cameraInputUntil:0,selectedCalls:0,exports:0,diplomacyCalls:0});
      window.fastSkipping=()=>fast;window.followingAi=()=>following;
      const box=document.createElement('div');box.hidden=true;document.body.append(box);
      window.gestureResets=0;
      window.aiControl={mode:false,pointers:new Map(),gesture:null,box,input:()=>false,
        resetGesture(){gestureResets++;this.pointers.clear();this.gesture=null;this.box.hidden=true;}};
      window.skillTargeting={current:()=>null};window.movementDiagnostics=null;
      window.clampView=()=>{};window.screenToWorld=(x,y)=>({x:view.x+(x-422)/view.zoom,y:view.y+(y-195)/view.zoom});
      window.mapPick=()=>({cell:0});window.selectCell=async()=>{selectedCalls++;};window.notice=()=>{};
      $('menu-button').onclick=()=>{$('pause').hidden=false;};
      $('diplomacy-entry').onclick=()=>{diplomacyCalls++;$('diplomacy-modal').hidden=false;};
      $('resume').onclick=()=>{$('pause').hidden=true;};
      $('export').onclick=()=>{exports++;};
    });
    await page.addScriptTag({content:app.slice(start,end)});
    await page.addScriptTag({content:'new MutationObserver(()=>{if(mapInputBlocked())resetMapGesture();}).observe(document.body,{subtree:true,childList:true,attributes:true,attributeFilter:["hidden"]});'});
    const view=()=>page.evaluate(()=>({...window.view}));
    const reset=()=>page.evaluate(()=>{for(const m of document.querySelectorAll('.modal'))m.hidden=true;fast=false;following=false;resetMapGesture();view={x:300,y:200,zoom:1};selectedCalls=0;});
    await reset();
    await page.touchscreen.tap(420,210);assert.equal(await page.evaluate(()=>selectedCalls),1);
    await page.mouse.move(420,220);await page.mouse.down();await page.mouse.move(480,250);await page.mouse.up();
    assert.notDeepEqual(await view(),{x:300,y:200,zoom:1});result.cases.push('ordinary selection and drag');
    for(const flag of ['fast','following','sessionTransition','stageIntroOpen']){
      await reset();await page.evaluate(flag=>window[flag]=true,flag);const before=await view();
      await page.touchscreen.tap(420,210);await page.mouse.move(420,220);await page.mouse.down();await page.mouse.move(490,270);await page.mouse.up();await page.mouse.wheel(0,150);
      assert.deepEqual(await view(),before,flag);assert.equal(await page.evaluate(()=>selectedCalls),0,flag);
      await page.evaluate(flag=>window[flag]=false,flag);result.cases.push(flag+' blocks map');
    }
    await reset();await page.evaluate(()=>fast=true);await page.locator('#diplomacy-entry').click();
    assert.equal(await page.evaluate(()=>diplomacyCalls),0);await page.locator('#menu-button').click();
    assert.equal(await page.locator('#pause').isVisible(),true);result.cases.push('fast turn blocks diplomacy and allows pause');
    await page.evaluate(()=>{aiControl.pointers.set(2,{});aiControl.gesture={};aiControl.box.hidden=false;});
    await page.waitForFunction(()=>aiControl.pointers.size===0&&aiControl.box.hidden);
    assert.ok(await page.evaluate(()=>gestureResets)<5);result.cases.push('gesture reset settles without mutation loop');
    for(const id of ['pause','settings','diplomacy-modal','movement-diagnostics-modal']){
      await reset();await page.mouse.move(400,200);await page.mouse.down();await page.mouse.move(430,220);
      await page.evaluate(id=>{$(id).hidden=false;},id);const before=await view();
      await page.mouse.move(600,300);await page.mouse.up();
      assert.deepEqual(await view(),before,id);assert.equal(await page.evaluate(()=>pointers.size),0);
      await page.evaluate(id=>{$(id).hidden=true;},id);await page.mouse.move(650,320);assert.deepEqual(await view(),before);
      result.cases.push(id+' clears captured gesture');
    }
    await reset();await page.evaluate(()=>{fast=true;$('movement-diagnostics-modal').hidden=false;});
    const before=await view();await page.locator('#export').click();assert.equal(await page.evaluate(()=>exports),1);assert.deepEqual(await view(),before);
    await page.evaluate(()=>{$('movement-diagnostics-modal').hidden=true;fast=false;canvas.dispatchEvent(new PointerEvent('pointerup',{bubbles:true,pointerId:999,clientX:500,clientY:220}));});
    assert.equal(await page.evaluate(()=>selectedCalls),0);result.cases.push('export and orphan release preserve map');
    assert.deepEqual(errors,[]);result.errors=0;
  }finally{await browser.close();await fs.writeFile(path.join(output,'input-verification.json'),JSON.stringify(result,null,2)+'\n');}
  console.log(JSON.stringify(result));
})().catch(e=>{console.error(e.stack);process.exitCode=1;});
