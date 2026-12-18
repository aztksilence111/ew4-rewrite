'use strict';
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const app=fs.readFileSync(process.argv[2]+'/rewrite/Ew4.Web/wwwroot/app.js','utf8');
const start=app.indexOf('function render(time,forceBattlefield=false) {'),end=app.indexOf('  const playVisible=',start);
assert.ok(start>=0&&end>start);
const prefix=app.slice(start,end)+'accepted++;}\n';
function frames(hz,options={}){
  const context={performance,Number,Math,document:{hidden:false},navigator:{maxTouchPoints:1},matchMedia:()=>({matches:true}),
    movementDiagnostics:null,renderRequest:0,appVisible:true,state:{},stageIntroOpen:false,pointers:new Set(),cameraInputUntil:0,
    aiRunning:true,motions:new Map(),arrivals:new Map(),deaths:new Map(),combatMotions:new Map(),effects:null,damageNumbers:null,
    renderDirty:true,lastRenderTime:-Infinity,accepted:0,requestAnimationFrame:()=>1,...options};
  vm.createContext(context);vm.runInContext(prefix,context);
  for(let i=0;i<hz*3;i++)context.render(i*1000/hz);
  return context.accepted;
}
const rows=[];let checks=0;
for(const hz of [60,90,144]){
  const idle=frames(hz),moving=frames(hz,{motions:new Map([['unit',{}]])}),camera=frames(hz,{cameraInputUntil:10000});
  assert.ok(idle>=89&&idle<=91);checks++;
  assert.equal(moving,hz*3);checks++;
  assert.equal(camera,hz*3);checks++;
  assert.equal(frames(hz,{state:{story:{}},renderDirty:false}),0);checks++;
  rows.push({hz,seconds:3,aiWaitFrames:idle,movementFrames:moving,cameraFrames:camera});
}
console.log(JSON.stringify({checks,errors:0,rows,scope:'Actual render scheduling prefix; no Android CPU, GPU or end-to-end performance claim.'}));
