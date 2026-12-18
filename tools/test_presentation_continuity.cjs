'use strict';
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict'),path=require('node:path');
const root=path.resolve(process.argv[2]||'.'),web=path.join(root,'rewrite/Ew4.Web/wwwroot',process.argv.includes('--compat')?'compat':'');let checks=0;
const check=(value,label)=>{assert.ok(value,label);checks++;};
const context={};vm.createContext(context);
for(const file of ['map-surface.js','battlefield.js'])vm.runInContext(fs.readFileSync(path.join(web,file),'utf8'),context);
const {pose,point}=context.Ew4Battlefield;
for(const cells of [[0,1,2,3],[0,10,20,30,40],[10,21,31,42,52],[0,1,11,22],[22,21,11,0],[0,10],[0]]){
  const pathCopy=[...cells],motion={path:cells,started:100,stepMs:255},end=100+(cells.length-1)*255;
  const first=pose(motion,10,100),last=pose(motion,10,end),a=point(cells[0],10),b=point(cells.at(-1),10);
  check(Math.hypot(first.x-a.x,first.y-a.y)<1e-8&&Math.hypot(last.x-b.x,last.y-b.y)<1e-8,'exact endpoints '+cells);
  check(!last.moving,'exact duration '+cells);
  let speeds=[];
  for(let t=101;t<end-1;t+=1){const p=pose(motion,10,t),q=pose(motion,10,t+1);speeds.push(Math.hypot(q.x-p.x,q.y-p.y));}
  if(speeds.length){const max=Math.max(...speeds),min=Math.min(...speeds);check(max-min<max*.08,'arc-length speed does not pulse per hex '+cells);}
  check(cells.join(',')===pathCopy.join(','),'logical route untouched '+cells);
  for(let t=100;t<=end;t+=7){const p=pose(motion,10,t);check(cells.includes(p.cell)&&Number.isFinite(p.x)&&Number.isFinite(p.y),'valid logical cell and coordinates');}
}
const zigzag={path:[0,10,20,30,40],started:0,stepMs:255};
check(new Set(Array.from({length:1020},(_,t)=>pose(zigzag,10,t).facing)).size===1,'vertical hex zigzag never flips the unit every cell');
const queued={path:[0,1,2],started:10,stepMs:255,pending:true};check(pose(queued,10,999).x===0,'pending motion stays at origin');

// Delayed legacy MouseEvent click has no pointerId. Release plays once, click
// handlers retain their own timing; drag, cancel, keyboard and explicit silence remain distinct.
const listeners=new Map(),button={dataset:{},parentElement:null,contains:el=>el===button,matches:()=>false,
  closest:selector=>selector==='[data-ui-sound]'||selector==='[hidden],[inert]'?null:button};
const document={addEventListener:(name,fn)=>listeners.set(name,fn),removeEventListener:name=>listeners.delete(name),elementFromPoint:()=>button};
const ui={document};vm.createContext(ui);vm.runInContext(fs.readFileSync(path.join(web,'ui-audio.js'),'utf8'),ui);
const sounds=[],feedback=new ui.Ew4UiAudio.Feedback(file=>sounds.push(file));
const event=(values={})=>({target:button,pointerId:1,clientX:10,clientY:10,button:0,isTrusted:true,timeStamp:10,detail:1,...values});
feedback.down(event());feedback.up(event({timeStamp:20}));check(sounds.length===1,'release schedules sound without waiting for click');
feedback.click(event({pointerId:undefined,timeStamp:320}));check(sounds.length===1,'300ms legacy click does not duplicate release sound');
feedback.key(event({key:'Enter'}));feedback.click(event({pointerId:undefined,detail:0}));check(sounds.length===2,'keyboard activation remains audible');
feedback.down(event());feedback.move(event({clientX:30}));feedback.up(event());feedback.click(event());check(sounds.length===2,'drag does not sound');
feedback.down(event());feedback.cancel(event());feedback.up(event());check(sounds.length===2,'cancel does not sound');
feedback.down(event());document.elementFromPoint=()=>null;feedback.up(event());check(sounds.length===2,'release outside does not sound');document.elementFromPoint=()=>button;
button.nativeAttributes={sound:''};feedback.down(event());feedback.up(event());feedback.click(event());check(sounds.length===2,'native explicit silence preserved');
delete button.nativeAttributes;feedback.dispose();check(listeners.size===0,'listeners disposed');

let prepared;const native={Ew4ModImport:{prepareSounds:files=>{prepared=JSON.parse(files);return 1;},playSound:()=>true}};
vm.createContext(native);vm.runInContext(fs.readFileSync(path.join(web,'effects.js'),'utf8'),native);
new native.Ew4Effects.Effects({volume:()=>60,audio:{sounds:{'sfx_click.wav':'custom.ogg'}}},
  {sounds:['explosion.wav','sfx_cancel.wav','sfx_click.wav','sfx_pop.wav','sfx_select.wav'],motions:{}},null);
check(prepared.slice(0,4).join(',')==='custom.ogg,sfx_select.wav,sfx_cancel.wav,sfx_pop.wav','native decoder prioritizes UI including Mod overrides');
check(prepared.filter(file=>file==='custom.ogg').length===1,'UI priority never queues an alias twice');

const pixi={};vm.createContext(pixi);vm.runInContext(fs.readFileSync(path.join(web,'pixi-battle.js'),'utf8'),pixi);
const gpu=Object.create(pixi.Ew4Pixi.Context.prototype);
Object.assign(gpu,{serial:10,frameDiagnostics:null,lastObject:null,stage:{children:[]},retiredSources:[],stats:{frames:0,evictions:0},sources:new Map(),renderer:{gl:{},render(){}},stack:[]});
const big={},entry=(pixels,used,warmed)=>({pixels,used,warmed,frames:new Map(),base:null});
gpu.sources.set(big,entry(52*1024*1024,10));
for(let i=0;i<64;i++)gpu.sources.set({id:i},entry(256*256,9,10));
gpu.sourcePixels=56*1024*1024;gpu.end();
check(gpu.sources.has(big),'working terrain is never evicted');
check(gpu.sources.size===49&&gpu.sourcePixels===55*1024*1024,'small warm reserve is bounded to 3M pixels');
gpu.serial=131;gpu.sources.get(big).used=131;gpu.end();
check(gpu.sources.size===1,'warm reserve expires and unused markers are released');
console.log(JSON.stringify({presentationContinuityChecks:checks,errors:0}));
