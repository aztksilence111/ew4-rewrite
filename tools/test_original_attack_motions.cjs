'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
require('../rewrite/Ew4.Web/wwwroot/effects.js');
const root=path.resolve(__dirname,'..'),client=path.join(root,'rewrite/data/client');
const oracle=JSON.parse(fs.readFileSync(process.argv[2],'utf8'));
const output=path.resolve(process.argv[3]),manifest=JSON.parse(fs.readFileSync(path.join(client,'manifest.json'),'utf8'));
const data=JSON.parse(fs.readFileSync(path.join(client,'effects.json'),'utf8'));
const libraries=new Map();
for(const file of fs.readdirSync(path.join(client,'animations')).filter(n=>n.endsWith('.json'))){
  const lib=JSON.parse(fs.readFileSync(path.join(client,'animations',file),'utf8'));
  lib.byName=new Map(lib.items.map(i=>[i.name,i]));libraries.set(file.slice(0,-5),lib);
}
const effects=new Ew4Effects.Effects({manifest,libraries,volume:()=>0},data);
const report={checks:0,profiles:0,cases:0,alternateCases:0,kinds:{},errors:[],impacts:0};
function check(pass,label){report.checks++;if(!pass)report.errors.push(label);}
const nativeIndex=new Map(oracle.cases.map(c=>[c.weapon+'/'+c.target,c.index]));
for(const [id,source]of Object.entries(manifest.profiles)){
  const profile=effects.profile(id),definition=data.motions[data.bindings[id]],lib=libraries.get(profile.library);
  check(!!definition&&!!lib,id+' native motion/library bound');report.profiles++;
  for(const target of ['infantry','cavalry','artillery','naval','fort'])for(const facing of [-1,1]){
    const index=nativeIndex.get(source.stats.weapon+'/'+target),side=facing<0?'left':'right';
    assert.notEqual(index,undefined,'native selector covers actual weapon');
    const find=i=>definition.motions.find(m=>m.type==='attack'&&Number(m.index||0)===i&&(!m.dir||m.dir==='all'||m.dir===side));
    const expected=find(index)||(index?find(0):undefined);
    const plan=effects.attackPlan(profile,lib,source.stats.type,facing,1,target);
    check(!!expected,id+' source attack exists');
    check(plan.segments[0]?.name===expected?.name,id+'/'+target+'/'+side+' native attack clip');
    check(plan.timeline===(expected.effect||'')+' '+side,id+'/'+target+'/'+side+' effect follows selected clip');
    for(const segment of plan.segments)check(lib.byName.has(segment.name)&&segment.end>segment.start,id+' valid visual segment');
    if(index===1){report.alternateCases++;report.kinds[source.kind]=(report.kinds[source.kind]||0)+1;
      check(expected.name.includes('投弹'),id+' actual native alternate is throwing');
      check(!data.timelines[plan.timeline]?.some(e=>/gunfire|mgunfire/.test(e.name||'')),id+' throwing has no gunfire cue');}
    report.cases++;
  }
}
const contracts=JSON.parse(fs.readFileSync(path.join(root,'reverse/reports/frontend_service_contracts.json'),'utf8'));
for(const vector of contracts.impacts){check(Ew4Effects.impact(vector.weapon,vector.category,vector.damage,vector.sea,vector.facing)===vector.name,
  'native impact '+JSON.stringify(vector));report.impacts++;}
effects.dispose();fs.mkdirSync(path.dirname(output),{recursive:true});fs.writeFileSync(output,JSON.stringify(report,null,2));
console.log(JSON.stringify({...report,errors:report.errors.length,firstErrors:report.errors.slice(0,3)}));
if(report.errors.length)process.exitCode=1;
