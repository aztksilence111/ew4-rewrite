'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2],out=path.resolve(process.argv[3]);
(async()=>{
  await fs.mkdir(out,{recursive:true});
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
  const report={checks:0,errors:[],moves:[],combat:[],flags:[]};
  const check=(pass,label)=>{assert.ok(pass,label);report.checks++;};
  try{
    const page=await browser.newPage({viewport:{width:1280,height:720}});
    page.on('pageerror',e=>report.errors.push(e.message));
    await page.goto(base);await page.waitForFunction(()=>typeof startupReady!=='undefined'&&startupReady&&!busy,null,{timeout:120000});
    await page.evaluate(()=>start('conquest1','fra'));
    report.combat=await page.evaluate(async()=>{
      const original={state,effects,damageNumbers,visualProfile,presentationDelay,requestRender,aiRunning,skipAi},results=[];
      const calls=[],profile={library:'probe',kind:'Rocket',scale:.5,x:0,y:0,stats:{weapon:'gun'}};
      const oldLibrary=libraries.get('probe');libraries.set('probe',{});
      try{
        visualProfile=()=>profile;requestRender=()=>{};presentationDelay=async()=>{};aiRunning=false;skipAi=false;
        effects={parts:()=>[profile],attackProfile:p=>p,attackPlan:(_p,_l,_c,facing)=>{calls.push({type:'plan',facing});return {duration:1,firstShot:0,hitAt:0,segments:[],timeline:'rocket '+(facing<0?'left':'right')};},
          timeline:(name,x,y)=>calls.push({type:'timeline',name,x,y})};
        damageNumbers={add:(damage,_critical,x,y)=>calls.push({type:'damage',damage,x,y})};
        for(const [from,to,expected]of [[10,28,-1],[28,10,1],[9,10,1],[11,10,-1]]){
          state={width:9,cells:Array.from({length:45},()=>({sea:false})),units:[{id:'rocket',cell:from,category:'artillery'},{id:'target',cell:to,category:'infantry'},
            {id:'splash',cell:to+expected,category:'infantry'}]};calls.length=0;
          await playCombat({attacker:'rocket',defender:'target',damage:61,splashTarget:'splash',splashDamage:15});
          results.push({from,to,expected,calls:structuredClone(calls),facing:facings.get('rocket')});
        }
      }finally{
        ({state,effects,damageNumbers,visualProfile,presentationDelay,requestRender,aiRunning,skipAi}=original);
        if(oldLibrary)libraries.set('probe',oldLibrary);else libraries.delete('probe');
        combatMotions.delete('rocket');facings.delete('rocket');
      }
      return results;
    });
    for(const sample of report.combat){
      check(sample.facing===sample.expected,'combat body facing '+sample.from+'/'+sample.to);
      check(sample.calls.find(c=>c.type==='plan').facing===sample.expected,'attack timeline direction');
      check(sample.calls.filter(c=>c.type==='damage').map(c=>c.damage).join(',')==='61,15','primary/splash authoritative damage positions');
      check(sample.calls.filter(c=>c.name==='rocketstrike').length===2,'both targets receive impact timelines');
      const row=Math.floor(sample.to/9),x=(sample.to%9)*64+(row%2)*32;
      const impacts=sample.calls.filter(c=>c.name==='rocketstrike');
      check(impacts[0].x===x+30*sample.expected&&impacts[1].x===x+64*sample.expected+30*sample.expected,
        'rocket explosions follow the resolved left/right splash side');
    }
    report.moves=await page.evaluate(async()=>{
      settings.speed=5;const result=[];
      for(const id of state.units.filter(u=>u.owner===state.playerFaction&&u.remainingMovement>0&&u.category!=='fort').slice(0,12).map(u=>u.id)){
        const unit=state.units.find(u=>u.id===id);await selectCell(unit.cell,true,true,id);
        const dest=selection.range.find(c=>c!==unit.cell&&!state.units.some(u=>u.cell===c)&&!state.cells[c].objectiveMarker);
        if(dest==null)continue;const from=unit.cell;
        await act('move',{unit:id,cell:dest});
        const backend=await rpc('action',{op:'select',cell:dest,unit:id,revision:state.revision});
        const sample={id,from,to:dest,uiUndo:!!selection?.undo,buttonEnabled:!$('undo-move').disabled,backendUndo:backend.undo,selected:selected?.id,
          owner:state.cells[dest].owner,kind:state.cells[dest].buildingKind};result.push(sample);
        if(backend.undo){await selectCell(dest,true,true,id);await act('undo',{unit:id});sample.returned=state.units.find(u=>u.id===id).cell===from;}
      }
      return result;
    });
    check(report.moves.length>=3,'multiple actual client movement paths');
    for(const sample of report.moves){
      check(sample.uiUndo===sample.backendUndo,'UI undo matches authoritative availability: '+sample.id);
      if(sample.backendUndo){check(sample.buttonEnabled,'undo button enabled after move');check(sample.returned,'actual undo returns to origin');}
    }
    report.flags=await page.evaluate(async()=>{
      await Promise.all(['buildings','buildings_hd'].map(n=>image('images/'+n+'.png').decode()));
      const results=[];
      for(const country of ['fra','gbr','pru','rus']){
        const canvas=document.createElement('canvas');canvas.width=140;canvas.height=100;const draw=canvas.getContext('2d');
        const renderer=new Ew4Battlefield.Renderer({...battlefield.api,sprite:(a,n,x,y,s,d)=>sprite(a,n,x,y,s,d||draw)});renderer.draw=draw;
        const frames=[];for(let frame=0;frame<4;frame++){
          draw.clearRect(0,0,140,100);renderer.time=frame*100;renderer.flag(country,{x:65,y:70},true);
          const pixels=draw.getImageData(0,0,140,100).data;let opaque=0;for(let i=3;i<pixels.length;i+=4)if(pixels[i]>0)opaque++;
          frames.push({frame,opaque});
        }results.push({country,frames});
      }return results;
    });
    for(const sample of report.flags)for(const frame of sample.frames)check(frame.opaque>50,'flag remains visible '+sample.country+'/'+frame.frame);
    check(report.errors.length===0,'no page exceptions');
  }finally{await browser.close();await fs.writeFile(path.join(out,'report.json'),JSON.stringify(report,null,2));}
  console.log(JSON.stringify({checks:report.checks,moves:report.moves.length,combat:report.combat.length,flags:report.flags.length,errors:report.errors.length}));
})().catch(e=>{console.error(e.message);process.exitCode=1;});
