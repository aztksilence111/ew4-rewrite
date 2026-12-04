'use strict';
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict'),path=require('node:path');
const root=path.resolve(process.argv[2]||path.join(__dirname,'..'));
function Menus(){}
vm.runInNewContext(fs.readFileSync(path.join(root,'rewrite/Ew4.Web/wwwroot',process.argv[3]==='--compat'?'compat/commander-workflows.js':'commander-workflows.js'),'utf8'),{Ew4Menus:{Menus}});
const menu=new Menus(),held={id:'commander',definitionId:'definition',unit:'unit',items:['horse'],learning:{rank:{},title:{}}};
const horse={id:'horse',displayId:'horse',available:2,quantity:3,name:'Horse'},alias={...horse,id:'horse.alias'};
menu.data={roster:[held],definitions:[{id:'definition'}],items:[horse,alias],equipmentCapacity:2};
let checks=0;
function check(value,label){assert.ok(value,label);checks++;}
check(menu.canEquipItem(held,horse),'default permits second identical ID');
menu.data.equipmentPolicy={allowDuplicates:false};
check(!menu.canEquipItem(held,horse)&&!menu.canEquipItem(held,alias),'disabled covers identical ID and legacy alias');
menu.data.equipmentPolicy={allowDuplicates:true,maximumCopiesPerCommander:1};
check(!menu.canEquipItem(held,horse),'one-copy cap disables button');
menu.data.equipmentPolicy={allowDuplicates:true,maximumCopiesPerCommander:2};
check(menu.canEquipItem(held,horse),'two-copy cap enables second copy');
held.items.push('horse.alias');
check(!menu.canEquipItem(held,horse),'two-copy cap counts aliases');
menu.data.equipmentCapacity=5;
check(!menu.canEquipItem(held,horse),'duplicate cap independent from total capacity');
menu.data.equipmentPolicy={maximumCopiesPerCommander:8};
menu.data.equipmentCapacity=2;
check(!menu.canEquipItem(held,horse),'high duplicate limit respects smaller slot count');
menu.data.equipmentCapacity=10;
check(menu.canEquipItem(held,horse),'expanded slots allow higher duplicate limit');
menu.data.equipmentPolicy={};
check(menu.canEquipItem(held,horse),'null cap uses available capacity');
check(!menu.canEquipItem(held,{...horse,available:0}),'zero inventory disabled');
check(!menu.canEquipItem(held,{...horse,consumable:true}),'consumables cannot be equipped');
held.items=['horse'];menu.data.equipmentCapacity=2;
menu.data.items=[{...horse,available:0},alias];
check(menu.inventoryItems(menu.data.items,held.items)[0].id==='horse.alias','group chooses a spare actual ID');

// Exercise the actual headquarters and battle button callbacks without layout dependencies.
const empty={style:{height:'120px'},append(){},replaceChildren(){},querySelectorAll(){return [];}};
let buttons,actions;
menu.native=()=>{buttons=[];actions=[];return {body:empty,get:()=>empty,text(){},fill(){},hide(){},current:()=>true,
    action:(name,label,callback,enabled)=>actions.push({name,label,callback,enabled})};};
menu.itemButton=(item,quantity,select)=>{const button={item,quantity,select};buttons.push(button);return button;};
menu.card=()=>({dataset:{},querySelector:()=>({remove(){}})});
menu.progressionBadge=()=>({});menu.text=id=>id;
menu.api={rpc:async()=>({items:[]})};
async function exercise(battle,policy,expected){
  menu.data.equipmentPolicy=policy;
  if(battle){held.editableEquipment=true;await menu.battleEquipment(held,()=>{});}else menu.equipment(held.id);
  buttons.find(b=>b.item?.id==='horse.alias'&&b.quantity>0).select();
  check(actions.filter(a=>a.name==='btn_equip').at(-1).enabled===expected,`${battle?'battle':'headquarters'} button follows policy`);
  buttons.find(b=>b.item?.id==='horse'&&b.quantity===0).select();
  check(actions.filter(a=>a.name==='btn_equip').at(-1).enabled===true,'one equipped copy can always be removed');
}
(async()=>{
  for(const battle of [false,true]){
    await exercise(battle,{},true);
    await exercise(battle,{allowDuplicates:false},false);
    await exercise(battle,{maximumCopiesPerCommander:1},false);
  }
  console.log(JSON.stringify({duplicateEquipmentUiChecks:checks,errors:0}));
})().catch(error=>{console.error(error.message);process.exitCode=1;});
