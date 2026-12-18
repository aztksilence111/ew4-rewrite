// Check Mod-only gallery filtering without altering gameplay definitions or portrait overrides.
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict'),path=require('node:path');
const [source,configFile]=process.argv.slice(2),config=JSON.parse(fs.readFileSync(configFile,'utf8')).portraitGallery;
const values=Object.fromEntries(['portrait-search','portrait-country','portrait-rating','portrait-filter','portrait-sort'].map(id=>[id,{value:''}]));
const context={document:{getElementById:id=>values[id],querySelectorAll:()=>[]},globalThis:null};context.globalThis=context;vm.createContext(context);vm.runInContext(fs.readFileSync(source,'utf8'),context);
const lib=Object.create(context.Ew4PortraitGallery.Library.prototype);let active=config;let checks=0;
lib.api={gallery:()=>active,countryName:id=>id,changed(){},panelChanged(){}};lib.byImage=new Map();lib.bitmaps=new Map();
const rows=Object.entries(config.commanders).map(([id,r])=>({id,name:r.name,country:'portrait-preview',legacyId:Number(id.split('.').pop()),rating:2,skins:[],image:id+'.png',owned:false}));
rows.push({id:'ew4.commander.1',name:'拿破仑',country:'fra',legacyId:1,rating:8,skins:[],image:'Napoleon.png',portrait:'portraits/existing.png',owned:true});
rows.push({id:'ew4.commander.28133',name:'曹锟',country:'portrait-preview',legacyId:28133,rating:2,skins:[],image:'MG28133.png',owned:false});
lib.request=async()=>({entries:rows});
function check(value,text){assert.ok(value,text);checks++;}
(async()=>{
 await lib.refresh();
 check(lib.galleryRows().length===407,'407 canonical Mod identities');
 check(lib.filtered().length===407,'unfiltered Mod gallery');
 check(!lib.galleryRows().some(r=>r.name==='拿破仑'),'hide original commander');
 check(!lib.galleryRows().some(r=>r.legacyId===28133),'hide scenario duplicate');
 check(lib.url('Napoleon.png')==='/content/portraits/existing.png','hidden custom portrait remains available to rendering');
 check(lib.entries.length===rows.length,'preserve all backend rows for rendering and single-commander skins');
 values['portrait-search'].value='拿破仑';check(lib.filtered().length===0,'search cannot reveal originals');
 values['portrait-search'].value='中共';check(lib.filtered().length>30&&lib.filtered().every(r=>r.country==='J19'),'search resolved faction names');
 values['portrait-search'].value='';values['portrait-country'].value='J18';check(lib.filtered().some(r=>r.name==='戴笠')&&lib.filtered().some(r=>r.name==='郑介民'),'correct additions faction');
 values['portrait-country'].value='J08';check(lib.filtered().some(r=>r.name==='蔡锷'),'retain existing Mod faction');
 values['portrait-country'].value='';values['portrait-filter'].value='owned';check(lib.filtered().length===0,'owned filter cannot reveal original rows');
 values['portrait-filter'].value='';active=undefined;await lib.refresh();check(lib.galleryRows().length===rows.length,'unconfigured/base game keeps full gallery');
 active={commanders:{},factions:{}};check(lib.galleryRows().length===0,'explicit empty list stays empty');
 const groups=new Set(Object.values(config.commanders).map(r=>r.faction));check([...groups].every(id=>config.factions[id]&&!['portrait-preview','fra','rus'].includes(id)),'no placeholder or inherited original factions');
 console.log(JSON.stringify({checks,visible:Object.keys(config.commanders).length,factions:groups.size,errors:0}));
})().catch(e=>{console.error(e.message);process.exitCode=1;});
