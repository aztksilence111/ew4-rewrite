'use strict';
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
let checks=0;
const check=(yes,label)=>{assert.ok(yes,label);checks++;};
const pixi={};vm.createContext(pixi);
vm.runInContext(fs.readFileSync('rewrite/Ew4.Web/wwwroot/pixi-battle.js','utf8'),pixi);
function frame(enabled,fail=false){
  const calls=[],gl={isContextLost:()=>false};
  for(const name of ['drawArrays','drawElements','texImage2D','texSubImage2D'])gl[name]=function(...args){
    assert.equal(this,gl);calls.push([name,...args]);return 71;
  };
  const original={...gl},ctx=Object.create(pixi.Ew4Pixi.Context.prototype);
  Object.assign(ctx,{renderer:{gl,width:10,height:10,render(){
    assert.equal(gl.texImage2D('image'),71);gl.drawArrays('triangles',0,3);gl.drawElements('triangles',6,'ushort',0);
    if(fail)throw Error('draw failed');
  }},stage:{children:[]},retiredSources:[],sources:new Map(),sourcePixels:0,serial:0,stack:[],
    stats:{uploads:0,evictions:0,sourceAllocatedPixels:0,frames:0},diagnosticsEnabled:enabled,resetTransform(){}});
  check(ctx.begin(10,10),'frame begins');
  ctx.stats.uploads=2;ctx.stats.sourceAllocatedPixels=8;
  if(fail)assert.throws(()=>ctx.end(),/draw failed/);else ctx.end();
  for(const name of Object.keys(original))check(gl[name]===original[name],'GL function restored '+name);
  check(!ctx.frameOpen,'frame closed after rendering or exception');
  return {calls,ctx};
}
const off=frame(false),on=frame(true),failed=frame(true,true);
check(JSON.stringify(off.calls)===JSON.stringify(on.calls),'sampling preserves native call order/arguments/results');
check(off.ctx.frameDiagnostics===null,'disabled sampler creates no per-frame record');
check(on.ctx.frameDiagnostics.drawCalls===2&&on.ctx.frameDiagnostics.textureUploadCalls===1,'actual GL calls counted');
check(on.ctx.frameDiagnostics.uploads===2&&on.ctx.frameDiagnostics.sourceAllocationRgbaBytes===32,'source allocation estimate has explicit RGBA units');

const browser={window:{},performance:{now:()=>100}};vm.createContext(browser);
vm.runInContext(fs.readFileSync('rewrite/Ew4.Web/wwwroot/movement-diagnostics.js','utf8'),browser);
const diagnostic=Object.create(browser.window.Ew4MovementDiagnostics.prototype);
diagnostic.session={started:0,device:{graphics:{}},rendering:{frames:0,totalCpuMs:0,maxCpuMs:0,maxQuads:0,maxTexturePixels:0,uploads:0,evictions:0,longest:[]}};
diagnostic.context=()=>({zoom:.2});
diagnostic.renderFrame(100,31,on.ctx,{visibleCells:[]},{width:10,height:10});
check(diagnostic.session.rendering.resourceFrames[0].offsetMs===100,'resource frame retains time/context');
check(diagnostic.session.rendering.longest[0].drawCalls===2,'long frame keeps GL counts');

const app=fs.readFileSync('rewrite/Ew4.Web/wwwroot/app.js','utf8');
const scheduler=app.slice(app.indexOf('function scheduleMovementNavigation('),app.indexOf('async function findNextUnit('));
const tasks=[],sent=[],source={revision:3,navigationPending:true,units:[{id:'u'}]};
let resolve;
const env={window:{requestIdleCallback:fn=>tasks.push(fn)},setTimeout:fn=>tasks.push(fn),
  performance:{now:()=>100},navigationInputUntil:0,cameraInputUntil:0,appVisible:true,busy:false,pendingSelection:null,selectionFlight:null,
  pointers:new Map(),state:source,mapInputBlocked:()=>false,rpc:(_,args)=>{sent.push(args);return new Promise(r=>{resolve=r;});},
  refreshHud(){},notice(){},movementNavigationFlight:undefined};
env.requestIdleCallback=env.window.requestIdleCallback;
vm.createContext(env);vm.runInContext(scheduler,env);
(async()=>{
  env.scheduleMovementNavigation(source);env.pointers.set(1,{});tasks.shift()();
  check(sent.length===0&&tasks.length===1,'held input postpones background query');
  env.pointers.clear();env.selectionFlight={};tasks.shift()();
  check(sent.length===0,'in-flight selection has priority');
  env.selectionFlight=null;env.navigationInputUntil=200;tasks.shift()();
  check(sent.length===0,'recent input has priority');
  env.navigationInputUntil=0;env.mapInputBlocked=()=>true;tasks.shift()();
  check(sent.length===0,'modal/map block postpones background query');
  env.mapInputBlocked=()=>false;tasks.shift()();
  check(sent.length===1,'idle query eventually starts');
  const flight=env.refreshMovementNavigation(source);
  check(sent.length===1,'foreground navigation joins existing flight');
  env.state={revision:4};resolve({revision:3,units:['u']});await flight;
  check(source.navigationPending&&!source.units[0].canNavigateMove,'stale response is discarded');
  env.state=source;const forced=env.refreshMovementNavigation(source);resolve({revision:3,units:['u']});await forced;
  check(!source.navigationPending&&source.units[0].canNavigateMove,'current precise result is applied');
  console.log(JSON.stringify({navigationFrontendChecks:checks,errors:0}));
})().catch(error=>{console.error(error.message);process.exitCode=1;});
