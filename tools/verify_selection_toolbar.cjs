'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const {chromium}=require('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/playwright');
const root=path.resolve(process.argv[2]||path.join(__dirname,'..')),baseline=process.argv.includes('--expect-bug');
const compat=process.argv.includes('--compat');
const web=path.join(root,'rewrite/Ew4.Web/wwwroot',compat?'compat':''),app=fs.readFileSync(path.join(web,'app.js'),'utf8');
const queued=app.includes('async function latestSelection(');
let selection=app.slice(app.indexOf(queued?'async function latestSelection(':'async function selectCell('),app.indexOf('async function findNextUnit('));
if(baseline)selection=selection.replace(/actions\.scrollLeft\s*=\s*restore[^;]+;/,'');
assert(selection.includes('async function selectCell('));
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
 const rows=[];let checks=0;
 try{
  for(const [width,height] of [[390,844],[844,390],[1136,640]]){
   const page=await browser.newPage({viewport:{width,height}});
   await page.setContent('<!doctype html><div id="selection"><div id="terrain-info"></div><div id="actions"></div></div><button id="undo-move"></button>');
   for(const name of ['style.css','original-ui.css','screen-layout.css'])await page.addStyleTag({path:path.join(web,name)});
   await page.addStyleTag({content:':root{--battle-scale:1;--battle-compact-scale:1;--screen-width:'+width+'px;--screen-action-width:240px;--corner-inset:4px}[hidden]{display:none!important}'});
   await page.addScriptTag({content:`
    const $=id=>document.getElementById(id);
    let selectionRequest=0,selectionFlight=null,pendingSelection=null,selection,selected,selectedAt;
    let busy=false,aiControl={mode:false},tutorial=null,movementDiagnostics=null,aiRunning=false;
    const state={revision:1,playerFaction:'player',activeFaction:'player',cells:[{active:true,buildingKind:'city'},{active:true,buildingKind:'city'}],
      units:Array.from({length:1200},(_,id)=>({id:String(id),cell:id%2,owner:'player'}))};
    const effects=null,mapViews={close(){}},skillTargeting={},Ew4SkillUI={icon(){return document.createElement('span');}};
    function closeSingleAction(){} function refreshTerrainInfo(){} function refreshSelectionControls(){} function requestRender(){}
    let gate=null,skillCount=16;
    async function rpc(route,args){if(gate)await gate;return {cell:args.cell,range:[],targets:[],deploy:false,items:false,disband:null,
      actionQuotes:{upgrade:{affordable:true,cost:{money:1}}},offers:[{id:'recruit'}],skills:Array.from({length:skillCount},(_,id)=>({available:true,skill:{id:String(id),name:'skill '+id}}))};}
    function button(text,action,parent){const b=document.createElement('button');b.textContent=text;b.onclick=action;parent.append(b);return b;}
    function toolButton(icon,title,action){const b=button('',action,$('actions'));b.title=title;b.dataset.icon=icon;return b;}
    function singleActionButton(icon,title,op,quote,extra){const b=toolButton(icon,title,()=>{});b.dataset.action=op;}
    function uiImage(){return document.createElement('img');} function openRecruitment(){} function openUnitInfo(){}
   `+selection});
   const result=await page.evaluate(async()=>{
    const host=$('actions'),samples=[];
    function snapshot(){const box=host.getBoundingClientRect();return {scroll:host.scrollLeft,hidden:host.hidden,
      first:[...host.children].slice(0,2).map(b=>{const r=b.getBoundingClientRect();return {visible:r.left>=box.left-.1&&r.right<=box.right+.1,icon:b.dataset.icon};})};}
    await selectCell(0,true,true);
    const originalBounds=host.getBoundingClientRect();
    host.scrollLeft=host.scrollWidth;const retained=host.scrollLeft;
    if(typeof resetSelectionActions==='function')resetSelectionActions();
    await selectCell(0,true,true);
    const sameSelectionPreserved=host.scrollLeft===retained;
    skillCount++;await selectCell(0,true,true);
    const changedActions=snapshot();
    const newBounds=host.getBoundingClientRect();
    const geometryUnchanged=['x','y','width','height'].every(key=>Math.abs(originalBounds[key]-newBounds[key])<.1);
    for(let i=0;i<30;i++){
      host.scrollLeft=host.scrollWidth;
      const overflow=host.scrollLeft>0;
      // A restored selection after combat follows the same path as a new tap.
      await selectCell((i+1)%2,i%3===0,true);samples.push({overflow,...snapshot()});
    }
    host.scrollLeft=host.scrollWidth;let release;gate=new Promise(resolve=>release=resolve);
    const old=selectCell(0,false,true),latest=selectCell(1,false,true);
    const pending=host.hidden&&host.childElementCount===0&&host.getAttribute('aria-busy')==='true';
    release();await Promise.all([old,latest]);gate=null;
    const completed={...snapshot(),cell:selection.cell,busy:host.getAttribute('aria-busy')};
    host.scrollLeft=host.scrollWidth;
    const end=host.lastElementChild.getBoundingClientRect(),box=host.getBoundingClientRect();
    return {samples,pending,completed,sameSelectionPreserved,changedActions,geometryUnchanged,skillsReachable:host.scrollLeft>0&&end.right<=box.right+1};
   });
   for(const sample of result.samples){assert(sample.overflow);assert.equal(sample.hidden,false);checks+=2;
    assert.equal(sample.first.every(b=>b.visible),!baseline);checks++;}
   assert(result.pending===queued&&result.completed.cell===1&&result.completed.busy===null);checks++;
   assert.equal(result.completed.first.every(b=>b.visible),!baseline);checks++;
   assert(result.skillsReachable);checks++;
   assert(result.sameSelectionPreserved&&result.geometryUnchanged);checks+=2;
   assert.equal(result.changedActions.first.every(b=>b.visible),!baseline);checks++;
   rows.push({width,height,refreshes:result.samples.length,firstActions:result.completed.first,finalScroll:result.completed.scroll});
   await page.close();
  }
  console.log(JSON.stringify({checks,errors:0,baseline,compat,units:1200,rows,scope:'Real selection functions and CSS; controlled selection responses, no device or late-game save reproduction.'}));
 }finally{await browser.close();}
})().catch(e=>{console.error(e.message);process.exitCode=1;});
