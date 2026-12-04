'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const [base,folder,scenario='conquest1']=process.argv.slice(2);
(async()=>{
  await fs.mkdir(folder,{recursive:true});const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  const report={checks:0,errors:[],cycles:[]},check=(pass,message)=>{assert(pass,message);report.checks++;};
  try{
    const page=await browser.newPage({viewport:{width:844,height:390},hasTouch:true});page.on('pageerror',e=>report.errors.push(e.message));
    await page.goto(base);await page.waitForFunction(()=>startupReady);
    const choices=JSON.parse(await fs.readFile('tools/PerformanceAudit/NavigationRegression/fixtures/tyej0143-opening.json','utf8'));
    const fixture=await page.evaluate(async({scenario,choices})=>{
      try{const old=await rpc('action',{op:'state'});await rpc('leave',{revision:old.revision});}catch(e){if(!/No active|尚未|未开始|没有|请先开始游戏/.test(e.message))throw e;}
      menus.data=await rpc('headquarters');
      const held=menus.data.roster.find(c=>!c.locked);if(!held)throw Error('Run headquarters equipment fixture first');
      const item=menus.data.items.find(i=>i.available>0&&!i.consumable);if(!item)throw Error('No fixture equipment');
      while(menus.held(held.id).items.includes(item.id))await menus.updateAccount({op:'unequip',commander:held.id,item:item.id});
      const countries=await rpc('countries',{scenario});await start(scenario,countries.find(c=>c.name.includes('云南'))?.id||countries.find(c=>c.id==='fra')?.id||countries[0].id);
      for(let i=0;i<200&&(state.story||state.dialogue||state.scenarioPopup);i++){
        if(state.story){const s=state.story,choice=choices[s.scene+'/'+s.node];
          if(s.choices.length&&!choice)throw Error('Missing explicit story choice');
          await act(s.choices.length?'story_choice':'story_next',{offer:s.id,tag:s.node,...(choice?{target:choice}:{})});
        }else if(state.scenarioPopup){const p=state.scenarioPopup,choice=choices['event/'+p.id];if(!choice)throw Error('Missing explicit choice');await act('scenario_choice',{offer:choice});}
        else await act('dialogue');
      }
      const unit=state.units.find(u=>u.owner===state.playerFaction&&!u.commanderId);if(!unit)throw Error('No fixture deployment unit');
      await act('deploy',{unit:unit.id,commander:held.id});
      menus.data=await rpc('headquarters');let info=await rpc('unit-info',{unit:unit.id,revision:state.revision});
      await menus.battleEquipment(info.commander,()=>{});
      return {id:held.id,item:item.id,unit:unit.id,health:state.units.find(u=>u.id===unit.id).health,movement:state.units.find(u=>u.id===unit.id).remainingMovement};
    },{scenario,choices});
    await page.waitForTimeout(250);
    for(const remove of [false,true]){
      await page.locator(`[data-native-id=${remove?'lbox_equipitem':'grid_items'}] [data-item-id="${fixture.item}"]`).first().click();
      await page.evaluate(()=>{window.equipmentBattleProbe={layout:document.getElementById('detail-content').nativeLayout,portrait:document.querySelector('[data-native-id=tcmder] .commander-card'),animations:0};
        document.getElementById('detail-modal').addEventListener('animationstart',e=>{if(e.animationName==='native-popup-open')equipmentBattleProbe.animations++;},{once:true});});
      await page.locator('[data-native-id=btn_equip]').click();
      await page.waitForFunction(({id,item,remove})=>menus.held(id).items.includes(item)!==remove,{...fixture,remove});
      await page.waitForTimeout(250);
      const result=await page.evaluate(f=>{const p=equipmentBattleProbe,u=state.units.find(u=>u.id===f.unit);return {sameLayout:p.layout===document.getElementById('detail-content').nativeLayout,
        samePortrait:p.portrait===document.querySelector('[data-native-id=tcmder] .commander-card'),animations:p.animations,health:u.health,movement:u.remainingMovement};},fixture);
      check(result.sameLayout&&result.samePortrait&&result.animations===0,'Battle equipment replayed or replaced its panel');
      report.cycles.push(result);
      const server=await page.evaluate(async f=>(await rpc('unit-info',{unit:f.unit,revision:state.revision})).commander,fixture);
      check(server.items.includes(fixture.item)!==remove,'Battle equipment view differs from committed commander equipment');
    }
    check(report.errors.length===0,JSON.stringify(report.errors));
  }catch(e){report.failure=e.message;process.exitCode=1;}
  finally{await browser.close();await fs.writeFile(path.join(folder,'result.json'),JSON.stringify(report,null,2));}
  console.log(JSON.stringify(report));
})().catch(e=>{console.error(e.message);process.exitCode=1;});
