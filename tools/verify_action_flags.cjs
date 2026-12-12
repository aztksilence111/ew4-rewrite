'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2],out=path.resolve(process.argv[3]);
(async()=>{
  await fs.mkdir(out,{recursive:true});
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
  const report={checks:0,errors:[],cases:[],scope:'Actual facility and unit flag painting and idle scheduling; desktop Chromium, no physical Android execution'};
  const check=(pass,label)=>{assert.ok(pass,label);report.checks++;};
  try{
    for(const mode of ['pixi','canvas']){
      const page=await browser.newPage({viewport:{width:1280,height:720}});
      page.on('pageerror',e=>report.errors.push(e.message));
      await page.goto(base+(mode==='canvas'?'?renderer=canvas':''));
      await page.waitForFunction(()=>typeof startupReady!=='undefined'&&startupReady&&!busy,null,{timeout:120000});
      await page.evaluate(()=>start('conquest1','fra'));
      await page.evaluate(()=>Promise.all(['buildings','buildings_hd'].map(name=>image('images/'+name+'.png').decode())));
      const cases=await page.evaluate(()=>{
        const results=[],states=[['empty',null,false],['move',{remainingMovement:6,acted:false,canAttack:false},true],
          ['attack',{remainingMovement:0,acted:false,canAttack:true},true],['spent',{remainingMovement:0,acted:true,canAttack:false},false],
          ['no-target',{remainingMovement:0,acted:false,canAttack:false},false],['routed',{remainingMovement:6,acted:false,canAttack:false,morale:-3},false],
          ['enemy',{remainingMovement:6,acted:false,canAttack:true,owner:'enemy'},false]];
        for(const kind of ['port','city'])for(const [name,budget,animated]of states){
          const canvas=document.createElement('canvas');canvas.width=640;canvas.height=420;
          const draw=canvas.getContext('2d',{willReadFrequently:true}),calls=[];
          const cells=Array.from({length:64},()=>({active:true,sea:false,owner:null,buildingKind:null}));
          cells[27]={...cells[27],owner:'player',buildingKind:kind};
          const unit=budget?{...state.units[0],id:'flag-probe',owner:'player',cell:27,health:100,maxHealth:100,category:'infantry',
            morale:0,constructionTurns:0,burning:0,commanderImage:null,objective:false,objectiveMarker:0,canNavigateMove:false,...budget}:null;
          const fixture={...state,width:8,height:8,units:unit?[unit]:[],cells,playerFaction:'player',factions:[{id:'player',flag:'fra'},{id:'enemy',flag:'pru'}]};
          const api={...battlefield.api,effects:null,sprite:(atlas,n,x,y,s=1,ctx=draw)=>{calls.push(n);return sprite(atlas,n,x,y,s,ctx);}};
          const renderer=new Ew4Battlefield.Renderer(api);
          for(const method of ['staticGround','grid','objectives','labels','highlights','scheduleCityLabels','scheduleUnitMarkers','syncMotions','playerOrders'])renderer[method]=()=>{};
          renderer.units=function(){this.visibleUnitMarkers=this.visibleUnits.map(unit=>({unit,p:Ew4Battlefield.point(unit.cell,8)}));};
          const scene={draw,state:fixture,map:{overlays:[],tiles:[],labels:[]},visibleRect:{left:0,top:0,width:640,height:420},zoom:1,
            selection:null,motions:new Map(),deaths:new Map(),facings:new Map(),arrivals:new Map(),combatMotions:new Map()};
          const paint=time=>{draw.clearRect(0,0,640,420);calls.length=0;renderer.frame(scene,time);
            return {pixels:draw.getImageData(0,0,640,420).data,flags:calls.filter(n=>/^(fra|pru)[1-4]\.png$/.test(n)),scheduled:renderer.animated};};
          const first=paint(0),second=paint(100);let changed=0,opaque=0;
          for(let i=0;i<first.pixels.length;i+=4){if(first.pixels[i+3])opaque++;if([0,1,2,3].some(c=>first.pixels[i+c]!==second.pixels[i+c]))changed++;}
          results.push({kind,name,expected:animated,first:first.flags,second:second.flags,changed,opaque,scheduled:second.scheduled});
        }
        return results;
      });
      for(const sample of cases){
        report.cases.push({mode,...sample});const label=mode+'/'+sample.kind+'/'+sample.name;
        check(sample.first.length===1&&sample.second.length===1,label+' has one flag');
        check(sample.opaque>50,label+' remains visible');
        check((sample.changed>0)===sample.expected,label+' pixels reflect action availability');
        check(sample.scheduled===sample.expected,label+' idle scheduling matches flag animation');
      }
      await page.close();
    }
    check(report.errors.length===0,'no page exceptions');
  }finally{await browser.close();await fs.writeFile(path.join(out,'report.json'),JSON.stringify(report,null,2));}
  console.log(JSON.stringify({checks:report.checks,cases:report.cases.length,errors:report.errors.length}));
})().catch(e=>{console.error(e.message);process.exitCode=1;});
