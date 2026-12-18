'use strict';
const fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const [base,out,scenario='conquest1']=process.argv.slice(2);
const choices=require('./PerformanceAudit/NavigationRegression/fixtures/tyej0143-opening.json');
(async()=>{
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  const report={checks:0,errors:[],cases:[]};
  let activePage;
  const check=(value,label)=>{assert(value,label);report.checks++;};
  try{
    for(const compat of [false,true]){
      report.stage='startup '+compat;
      const page=await browser.newPage({viewport:{width:1280,height:720}});
      activePage=page;
      page.on('pageerror',e=>report.errors.push(e.message));
      if(compat)await page.route(base+'/',async route=>{const r=await route.fetch();await route.fulfill({response:r,body:(await r.text()).replace(/((?:src|href)=")(?!compat\/)([^"/]+\.(?:js|css)\?[^"\s]+")/g,'$1compat/$2')});});
      await page.goto(base);await page.waitForFunction(()=>startupReady,{},{timeout:60000});
      report.stage='fixture '+compat;
      const fixture=await page.evaluate(async()=>{
        let active;try{active=await rpc('action',{op:'state'});}catch{}
        if(active)await rpc('leave',{revision:active.revision});
        await menus.headquarters();
        while(menus.data.roster.length<2){const groups=Object.values(menus.data.offers),id=groups.flat().find(id=>!menus.data.roster.some(c=>c.definitionId===id));const d=menus.data.definitions.find(d=>d.id===id);if(!d)throw Error('No recruitable commander');await menus.updateAccount({op:d.price>0?'recruit':'recruit_badge',commander:id,group:groups.findIndex(g=>g.includes(id))});}
        let shop=await rpc('commerce',{cell:-1}),offer;
        for(let i=0;i<30;i++){
          offer=shop.offers.find(o=>o.available&&!shop.items.find(i=>i.id===o.itemId).consumable&&Number(o.itemId.split('.').pop())<41);
          if(offer)break;
          shop=await rpc('commerce',{cell:-1,op:'refresh',revision:shop.revision});
        }
        if(!offer)throw Error('No equipment offer');
        await rpc('commerce',{cell:-1,revision:shop.revision,op:'buy',offer:offer.id,item:offer.itemId});
        menus.data=await rpc('headquarters');
        const held=menus.data.roster[0];
        for(const item of [...held.items])await menus.updateAccount({op:'unequip',commander:held.id,item});
        menus.equipment(held.id);
        const spare=menus.inventoryItems(menus.data.items,[]).find(i=>i.available>0&&!i.consumable&&Number(i.id.split('.').pop())<41);
        return {id:held.id,next:menus.data.roster[1].id,item:spare.id};
      });
      report.stage='equip '+compat;
      await page.locator(`[data-native-id=grid_items] [data-item-id="${fixture.item}"]`).first().click();
      const before=await page.evaluate(()=>{window.feedbackLayout=document.getElementById('detail-content').nativeLayout;return {disabled:feedbackLayout.get('btn_equip').disabled,label:feedbackLayout.get('btn_equip').getAttribute('aria-label')};});
      check(!before.disabled,'selected spare equipment enables action');
      const start=Date.now();await page.keyboard.press('Space');
      await page.waitForFunction(f=>menus.held(f.id).items.includes(f.item),fixture);
      const latencyMs=Date.now()-start;
      check(await page.evaluate(()=>feedbackLayout===document.getElementById('detail-content').nativeLayout),'space equips without replacing equipment panel');
      report.stage='unequip '+compat;
      await page.locator(`[data-native-id=lbox_equipitem] [data-item-id="${fixture.item}"]`).first().click();await page.keyboard.press('Space');
      await page.waitForFunction(f=>!menus.held(f.id).items.includes(f.item),fixture);report.checks++;
      report.stage='navigate '+compat;
      await page.keyboard.press('ArrowRight');
      check(await page.evaluate(f=>document.querySelector('[data-native-id=tcmder] .commander-card').getAttribute('aria-label')===menus.definition(menus.held(f.next)).name,fixture),'right arrow switches equipment commander');
      await page.keyboard.press('a');
      check(await page.evaluate(f=>document.querySelector('[data-native-id=tcmder] .commander-card').getAttribute('aria-label')===menus.definition(menus.held(f.id)).name,fixture),'A switches back');
      await page.keyboard.press('Escape');
      check(await page.locator('.commander-detail').isVisible(),'escape returns one window');
      check(await page.evaluate(()=>!document.getElementById('detail-content').ew4EquipmentKey),'new modal clears equipment shortcuts');
      report.stage='battle '+compat;
      const battle=await page.evaluate(async({scenario,choices})=>{
        closeDetail();menus.closeRoster();
        const countries=await rpc('countries',{scenario});
        await start(scenario,countries.find(c=>c.name.includes('云南'))?.id||countries.find(c=>c.id==='fra')?.id||countries[0].id);
        for(let i=0;i<200&&(state.dialogue||state.story||state.scenarioPopup);i++){
          if(state.story){const s=state.story,choice=choices[s.scene+'/'+s.node];if(s.choices.length&&!choice)throw Error('Missing explicit story choice');await act(s.choices.length?'story_choice':'story_next',{offer:s.id,tag:s.node,...(choice?{target:choice}:{})});}
          else if(state.scenarioPopup){const choice=choices['event/'+state.scenarioPopup.id];if(!choice)throw Error('Missing explicit event choice');await act('scenario_choice',{offer:choice});}
          else await act('dialogue');
        }
        menus.data=await rpc('headquarters');
        const held=menus.data.roster.slice(0,2),units=[];
        for(const commander of held){
          for(const unit of state.units.filter(u=>u.owner===state.playerFaction&&!u.commanderId)){
            const available=await rpc('deployment',{unit:unit.id,revision:state.revision});
            if(!available.commanders.includes(commander.id))continue;
            units.push(unit.id);if(units.length===1){await openUnitInfo(unit);return {first:unit.id,secondCommander:held[1].id};}
          }
        }
        throw Error('No deployable empty commander slot');
      },{scenario,choices});
      report.stage='empty slot '+compat;
      check(await page.locator('[data-native-id=tcmder][role=button]').isVisible(),'empty commander slot is an interactive appointment entry');
      await page.locator('[data-native-id=tcmder][role=button]').click();await page.waitForFunction(()=>!!menus.deployment);
      await page.locator('#hq-screen').waitFor({state:'visible'});
      check(await page.locator('#hq-screen').isVisible(),'empty slot opens deployment roster');
      const deployed=await page.evaluate(async battle=>{
        menus.closeRoster();await act('deploy',{unit:battle.first,commander:menus.data.roster[0].id});
        for(const unit of state.units.filter(u=>u.owner===state.playerFaction&&!u.commanderId)){
          const d=await rpc('deployment',{unit:unit.id,revision:state.revision});
          if(!d.commanders.includes(battle.secondCommander))continue;
          await act('deploy',{unit:unit.id,commander:battle.secondCommander});
          menus.data=await rpc('headquarters');
          const info=await rpc('unit-info',{unit:battle.first,revision:state.revision});await menus.battleEquipment(info.commander,()=>{});
          return {second:unit.id,commander:battle.secondCommander};
        }
        throw Error('No second deployment unit');
      },battle);
      report.stage='battle navigation '+compat;
      await page.keyboard.press('d');
      await page.waitForFunction(f=>document.querySelector('[data-native-id=tcmder] .commander-card')?.getAttribute('aria-label')===menus.definition(menus.held(f.commander)).name,deployed);
      report.checks++;
      await page.keyboard.press('Escape');
      check(await page.locator('#detail-modal').isHidden(),'escape closes battle equipment');
      await page.evaluate(async()=>{await rpc('leave',{revision:state.revision});});
      report.cases.push({compat,latencyMs});await page.close();
    }
    check(!report.errors.length,JSON.stringify(report.errors));
  }catch(e){report.failure=e.message;process.exitCode=1;if(activePage)report.debug=await activePage.evaluate(()=>({notice:document.getElementById('notice')?.textContent,body:document.body.innerText.slice(-700),held:menus.data?.roster?.map(c=>({id:c.id,items:c.items})),layout:document.getElementById('detail-content').nativeLayout?.current(),key:!!document.getElementById('detail-content').ew4EquipmentKey,disabled:document.querySelector('[data-native-id=btn_equip]')?.disabled})).catch(()=>null);}
  finally{await browser.close();await fs.mkdir(out,{recursive:true});await fs.writeFile(path.join(out,'result.json'),JSON.stringify(report,null,2));}
  console.log(JSON.stringify(report));
})();
