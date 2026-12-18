'use strict';
const fs=require('node:fs'),path=require('node:path'),vm=require('node:vm'),assert=require('node:assert/strict');
const source=path.resolve(process.argv[2]),dataRoot=path.resolve(process.argv[3]),compat=process.argv.includes('--compat');
const context={};vm.createContext(context);vm.runInContext(fs.readFileSync(path.join(source,'rewrite/Ew4.Web/wwwroot',compat?'compat/effects.js':'effects.js'),'utf8'),context);
const effectsFile=fs.existsSync(path.join(dataRoot,'rewrite/data/client/effects.json'))?path.join(dataRoot,'rewrite/data/client/effects.json'):path.join(dataRoot,'data/client/effects.json');
const {ParticleEmitter}=context.Ew4Effects,original=JSON.parse(fs.readFileSync(effectsFile,'utf8')).definitions['effect_moving1.xml'][0];
const definition={...original,parameters:{...original.parameters,life:{min:2,max:2}}};
let checks=0;const check=(value,label)=>{assert.ok(value,label);checks++;};
const snapshot=e=>JSON.stringify({seed:e.seed,emitted:e.emitted,time:e.time,credit:e.credit,particles:e.particles,positions:e.positions,peak:e.peak});
let rows=[];
for(const hz of [60,90,120,144])for(const speed of [1,Math.SQRT2]){
  const e=new ParticleEmitter(definition,{at:0},17,{continuous:true});let noNew=0,previous=0;
  for(let frame=1;frame<=Math.floor(hz*.2);frame++){
    const target=frame/hz*speed;e.move(target*100,0,target);e.advance(target);
    const before=snapshot(e),pending=e.previewBirths(target);
    check(snapshot(e)===before,'preview preserves committed simulation and random state');
    const count=e.emitted+pending.length;check(count===Math.floor(300*target+1e-7),'births reach display on their scheduled time at '+hz+'Hz');
    check(pending.every(p=>p.born<=target+1e-9&&p.born>e.time),'no future or duplicate births');
    const future=Object.assign(Object.create(ParticleEmitter.prototype),e,{particles:e.particles.map(p=>({...p})),positions:e.positions.map(p=>({...p}))});
    future.advance(e.time+1/60);
    const newborn=future.particles.filter(p=>p.born>e.time);
    check(pending.every((p,i)=>p.born===newborn[i].born&&p.life===newborn[i].life&&p.scale===newborn[i].scale&&JSON.stringify(p.color)===JSON.stringify(newborn[i].color)),'preview uses next committed random births');
    if(count===previous)noNew++;previous=count;
  }
  rows.push({hz,speed,framesWithoutBirth:noNew});check(noNew===0,'continuous high-rate trail has births on every delivered frame');
}
const e=new ParticleEmitter(definition,{at:0},29,{continuous:true});e.move(10,0,.011);e.advance(.011);
check(e.emitted===0&&e.previewBirths(.011).length===3,'90Hz first smoke frame no longer waits for the next simulation tick');
e.enabled=false;check(e.previewBirths(.011).length===0,'disabled trail does not preview births');e.enabled=true;e.stop(0);check(e.previewBirths(.011).length===0,'stopped trail does not preview births');
const fast={...definition,parameters:{...definition.parameters,timetrack:[{time:0,quantity:10000}]}};
const capped=new ParticleEmitter(fast,{at:0},9,{continuous:true});capped.advance(1/60);
check(capped.particles.length===100&&capped.previewBirths(.025).length===0,'100-particle cap preserved');
const burst=new ParticleEmitter(definition,{at:0},9);burst.advance(.011);check(burst.previewBirths(.011).length===0,'non-trail burst effects retain their original birth presentation');
console.log(JSON.stringify({smokePreviewChecks:checks,compatibility:compat,rows,errors:0}));
