'use strict';
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict'),vm=require('node:vm');
const runtime=path.resolve(process.argv[2]);
const source=fs.readFileSync(path.join(runtime,'rewrite/Ew4.Web/wwwroot/app.js'),'utf8');
const begin=source.indexOf('async function rpc('),end=source.indexOf('\nfunction failure(',begin);
assert(begin>=0&&end>begin);
const world={revision:4,viewToken:'prior',cells:[{owner:'first'}],units:[{id:'one',cell:1},{id:'two',cell:2}]};
const replies=[],requests=[];
const context=vm.createContext({state:world,movementDiagnostics:null,window:{},failure:(_,s)=>s,
  fetch:async url=>{requests.push(url);return {ok:true,json:async()=>replies.shift()};}});
vm.runInContext(source.slice(begin,end),context);
async function delta(data){replies.push({ok:true,viewToken:'next',data:{baseRevision:4,baseViewToken:'prior',cellUpdates:[],unitUpdates:[],removedUnits:[],unitOrder:['one','two'],...data}});return context.rpc('action',{op:'ai',revision:4});}
(async()=>{
  let checks=0;const check=(condition,message)=>{assert(condition,message);checks++;};
  const same=await delta({});check(same.units===world.units,'No unit changes rebuilt the unit list');check(same.cells===world.cells,'No cell changes rebuilt the cell list');
  const update={id:'one',cell:5},changed=await delta({unitUpdates:[update]});
  check(changed.units!==world.units&&changed.units[1]===world.units[1]&&changed.units[0]===update,'Unit delta lost unchanged identity or changed value');
  const reordered=await delta({unitOrder:['two','one']});check(reordered.units[0]===world.units[1],'Order-only change was lost');
  const removed=await delta({removedUnits:['one'],unitOrder:['two']});check(removed.units.length===1&&removed.units[0].id==='two','Unit removal was lost');
  const cell=await delta({cellUpdates:[{cell:0,value:{owner:'second'}}]});check(cell.cells!==world.cells&&world.cells[0].owner==='first'&&cell.cells[0].owner==='second','Cell delta changed the prior presentation');
  replies.push({ok:true,data:{baseRevision:4,baseViewToken:'stale',cellUpdates:[],unitUpdates:[]}});
  replies.push({ok:true,viewToken:'recovered',data:{revision:6,cells:[],units:[]}});
  const recovered=await context.rpc('action',{op:'ai',revision:4});check(recovered.revision===6,'Stale view token did not use the full-state recovery');
  check(requests.at(-1).includes('state'),'Recovery did not request the durable current state');
  console.log(JSON.stringify({checks,errors:0}));
})().catch(error=>{console.error(error.message);process.exitCode=1;});
