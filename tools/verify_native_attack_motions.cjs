'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2],oraclePath=path.resolve(process.argv[3]),out=path.resolve(process.argv[4]);
(async()=>{
  await fs.mkdir(out,{recursive:true});const oracle=JSON.parse(await fs.readFile(oraclePath,'utf8'));
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
  const report={checks:0,errors:[],views:[],scope:'Actual original profiles and native selection oracle; resolved-combat frontend playback and real clip pixels; no device execution'};
  const check=(pass,label)=>{assert.ok(pass,label);report.checks++;};
  try{
    for(const renderer of ['pixi','canvas']){
      const page=await browser.newPage({viewport:{width:1280,height:720}});page.on('pageerror',e=>report.errors.push(e.message));
      await page.goto(base+'/?renderer='+renderer);await page.waitForFunction(()=>typeof startupReady!=='undefined'&&startupReady&&!busy,null,{timeout:120000});
      await page.evaluate(()=>start('conquest1','fra'));
      const sample=await page.evaluate(async oracle=>{
        const result={profiles:0,cases:0,alternateCases:0,clips:[],playback:[],errors:[]};
        const indexes=new Map(oracle.cases.map(c=>[c.weapon+'/'+c.target,c.index]));
        const originals=Object.entries(manifest.profiles).filter(([id])=>id.startsWith('ew4.unit.'));
        await Promise.all([...new Set(originals.map(([id])=>effects.profile(id).library))].map(loadLibrary));
        for(const [id,source]of originals){
          const profile=effects.profile(id),definition=effects.data.motions[effects.data.bindings[id]],lib=libraries.get(profile.library);
          result.profiles++;
          for(const target of ['infantry','cavalry','artillery','naval','fort'])for(const side of [-1,1]){
            const index=indexes.get(source.stats.weapon+'/'+target),direction=side<0?'left':'right';
            const find=i=>definition.motions.find(m=>m.type==='attack'&&Number(m.index||0)===i&&(!m.dir||m.dir==='all'||m.dir===direction));
            const expected=find(index)||(index?find(0):undefined),plan=effects.attackPlan(profile,lib,source.stats.type,side,1,target);
            if(plan.segments[0]?.name!==expected?.name)result.errors.push(id+'/'+target+'/'+direction);
            result.cases++;if(index===1)result.alternateCases++;
          }
          if(source.stats.weapon==='guns'){
            const motion=definition.motions.find(m=>m.type==='attack'&&Number(m.index)===1),item=lib.byName.get(motion.name);
            const canvas=document.createElement('canvas');canvas.width=512;canvas.height=512;const draw=canvas.getContext('2d');
            draw.translate(256,256);draw.scale(.5,.5);animation(lib,item,item.duration/2,0,draw);
            const visible=draw.getImageData(0,0,512,512).data.some((v,i)=>i%4===3&&v>0);
            result.clips.push({id,clip:item.name,visible});
          }
        }
        const original={state,selected,selection},timeline=effects.timeline,attackPlan=effects.attackPlan;
        const actorBase=state.units.find(u=>u.owner===state.playerFaction),targetBase=state.units.find(u=>u.owner!==state.playerFaction);
        settings.speed=5;
        try{
          for(const kind of ['grenadier','guards','guards_cavalry'])for(const targetKind of ['line_infantry','small_fortress','frigate'])for(const side of [-1,1]){
            const attacker={...actorBase,id:'attack-probe',profile:'ew4.unit.fra.'+kind+'.0',cell:1000,category:kind==='guards_cavalry'?'cavalry':'infantry',commanderImage:null,commanderId:null,burning:0};
            const target={...targetBase,id:'target-probe',profile:'ew4.unit.pru.'+targetKind+'.0',cell:1000+side,
              category:targetKind==='frigate'?'naval':targetKind==='small_fortress'?'fort':'infantry',commanderImage:null,commanderId:null,burning:0};
            state={...original.state,units:[attacker,target],dialogue:null,story:null};selected=undefined;selection=undefined;
            const calls=[],plans=[];
            effects.timeline=function(name,...args){calls.push(name);return timeline.call(this,name,...args);};
            effects.attackPlan=function(...args){const plan=attackPlan.apply(this,args);plans.push({weapon:args[0].stats.weapon,clip:plan.segments[0]?.name,timeline:plan.timeline});return plan;};
            await playCombat({attacker:attacker.id,defender:target.id,damage:15,counterattack:false});
            result.playback.push({kind,targetKind,side,plans,calls});effects.clear();combatMotions.clear();facings.clear();
          }
        }finally{effects.timeline=timeline;effects.attackPlan=attackPlan;({state,selected,selection}=original);}
        return result;
      },oracle);
      check(sample.profiles===369&&sample.cases===3690,renderer+' all original profile/target/direction combinations');
      check(sample.alternateCases===288&&sample.errors.length===0,renderer+' matches original native selector');
      check(sample.clips.length===72&&sample.clips.every(c=>c.visible),renderer+' all actual throwing clips have visible pixels');
      for(const scene of sample.playback){
        const alternate=scene.targetKind!=='line_infantry',plan=scene.plans[0];
        check(plan?.weapon==='guns',renderer+' actual raw weapon type');
        check(plan.clip.includes(alternate?'投弹':'射击'),renderer+'/'+scene.kind+'/'+scene.targetKind+' correct body clip');
        check(alternate?!scene.calls.some(n=>/^(grenadier|guards|guards cavalry) [123] (left|right)$/.test(n)):
          scene.calls.some(n=>/^(grenadier|guards|guards cavalry) [123] (left|right)$/.test(n)),renderer+' firing cue matches chosen body clip');
      }
      report.views.push({renderer,...sample});await page.close();
    }
    check(report.errors.length===0,'no browser errors');
  }finally{await browser.close();await fs.writeFile(path.join(out,'report.json'),JSON.stringify(report,null,2));}
  console.log(JSON.stringify({checks:report.checks,views:report.views.length,playbacks:report.views.reduce((n,v)=>n+v.playback.length,0),errors:report.errors.length}));
})().catch(e=>{console.error(e.message);process.exitCode=1;});
