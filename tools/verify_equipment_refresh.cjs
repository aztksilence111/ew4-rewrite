'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const [base,folder]=process.argv.slice(2),baseline=process.argv.includes('--baseline');
(async()=>{
  await fs.mkdir(folder,{recursive:true});
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  const report={checks:0,errors:[],views:[],baseline},check=(pass,message)=>{assert(pass,message);report.checks++;};
  try{
    for(const [width,height,compat] of (baseline?[[1280,720,false]]:[[1280,720,false],[844,390,true],[390,844,true]])){
      const page=await browser.newPage({viewport:{width,height},hasTouch:true});
      page.on('pageerror',e=>report.errors.push(e.message));
      if(compat)await page.route(base+'/',async route=>{
        const response=await route.fetch(),body=(await response.text()).replace(/((?:src|href)=")(?!compat\/)([^"/]+\.(?:js|css)\?[^"\s]+")/g,'$1compat/$2');
        await route.fulfill({response,body});
      });
      if(baseline)await page.route('**/commander-workflows.js*',route=>route.fulfill({path:'C:/Users/WIN11/.codex/worktrees/release-0-2-56/o4mod/rewrite/Ew4.Web/wwwroot/commander-workflows.js',contentType:'text/javascript'}));
      await page.goto(base);await page.waitForFunction(()=>startupReady);
      const fixture=await page.evaluate(async()=>{
        await menus.headquarters();
        if(!menus.data.roster.length){const id=menus.data.offers[0][0],d=menus.data.definitions.find(d=>d.id===id);await menus.updateAccount({op:d.price>0?'recruit':'recruit_badge',commander:id,group:0});}
        let shop=await rpc('commerce',{cell:-1});
        const offer=shop.offers.find(o=>o.available&&!shop.items.find(i=>i.id===o.itemId).consumable);
        if(!offer)throw Error('Test shop has no equipment');
        await rpc('commerce',{cell:-1,revision:shop.revision,op:'buy',offer:offer.id,item:offer.itemId});
        menus.data=await rpc('headquarters');
        const held=menus.data.roster.find(c=>!c.locked);if(!held)throw Error('No unlocked test commander');
        while(menus.held(held.id).items.includes(offer.itemId))await menus.updateAccount({op:'unequip',commander:held.id,item:offer.itemId});
        menus.equipment(held.id);return {id:held.id,item:offer.itemId};
      });
      await page.waitForTimeout(250);
      async function monitor(){await page.evaluate(()=>{
        const dialog=document.getElementById('detail-modal').firstElementChild;
        window.equipmentProbe={layout:document.getElementById('detail-content').nativeLayout,portrait:document.querySelector('[data-native-id=tcmder] .commander-card'),
          roster:[...document.querySelector('#hq-roster').children],animations:0,minimum:Infinity,width:dialog.getBoundingClientRect().width,running:true};
        const probe=equipmentProbe;dialog.addEventListener('animationstart',probe.listener=e=>{if(e.animationName==='native-popup-open')probe.animations++;});
        const frame=()=>{if(!probe.running)return;probe.minimum=Math.min(probe.minimum,dialog.getBoundingClientRect().width/probe.width);requestAnimationFrame(frame);};requestAnimationFrame(frame);
      });}
      async function finish(){await page.waitForTimeout(230);return page.evaluate(()=>{
        const p=equipmentProbe;p.running=false;document.getElementById('detail-modal').firstElementChild.removeEventListener('animationstart',p.listener);
        return {sameLayout:p.layout===document.getElementById('detail-content').nativeLayout,samePortrait:p.portrait===document.querySelector('[data-native-id=tcmder] .commander-card'),
          sameRoster:p.roster.every((card,i)=>card===document.getElementById('hq-roster').children[i]),animations:p.animations,minimum:p.minimum};
      });}
      const cycles=[];
      for(const remove of [false,true,false,true]){
        const item=page.locator(`[data-native-id=${remove?'lbox_equipitem':'grid_items'}] [data-item-id="${fixture.item}"]`).first();
        await item.click();await monitor();await page.locator('[data-native-id=btn_equip]').click();
        await page.waitForFunction(({id,item,remove})=>menus.held(id).items.includes(item)!==remove,{...fixture,remove});
        const result=await finish();cycles.push(result);
        if(!baseline){check(result.sameLayout&&result.samePortrait,'Equipment refresh replaced the panel or portrait');check(result.sameRoster,'Equipment refresh rebuilt headquarters');check(result.animations===0&&result.minimum>.98,'Equipment refresh replayed the opening animation');}
      }
      if(!baseline){
        // Keep the current form usable after a server failure.
        await page.locator(`[data-native-id=grid_items] [data-item-id="${fixture.item}"]`).first().click();
        await page.route('**/api/commander?*',route=>route.fulfill({json:{ok:false,code:'test.equipment',message:'装备测试失败'}}));
        await monitor();await page.locator('[data-native-id=btn_equip]').click();
        await page.waitForFunction(()=>document.getElementById('notice').textContent.includes('装备测试失败'));
        check(await page.locator('[data-native-id=btn_equip]').isEnabled(),'Failed equipment request left action disabled');
        const failed=await finish();check(failed.sameLayout&&failed.samePortrait&&failed.animations===0,'Failed request disturbed the equipment panel');
        await page.unroute('**/api/commander?*');
        // A response after closing may update account data, never reopen this form.
        let release;const gate=new Promise(resolve=>{release=resolve;});let received;
        const arrived=new Promise(resolve=>{received=resolve;});
        await page.route('**/api/commander?*',async route=>{const response=await route.fetch();received();await gate;await route.fulfill({response});});
        await page.locator('[data-native-id=btn_equip]').click();await arrived;
        await page.locator('#close-detail').click();await page.locator('#close-detail').click();release();
        await page.waitForTimeout(300);
        check(await page.locator('#detail-modal').isHidden(),'Late equipment response reopened a closed window');
        await page.unroute('**/api/commander?*');
      }
      report.views.push({width,height,compat,cycles});await page.close();
    }
    if(baseline)check(report.views[0].cycles.some(c=>c.animations>0&&!c.samePortrait),'Baseline did not reproduce equipment flash');
    check(report.errors.length===0,JSON.stringify(report.errors));
  }catch(e){report.failure=e.message;process.exitCode=1;}
  finally{await browser.close();await fs.writeFile(path.join(folder,'result.json'),JSON.stringify(report,null,2));}
  console.log(JSON.stringify(report));
})().catch(e=>{console.error(e.message);process.exitCode=1;});
