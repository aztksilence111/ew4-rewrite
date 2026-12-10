'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2],output=path.resolve(process.argv[3]);
(async()=>{
 await fs.mkdir(output,{recursive:true});
 const report={checks:0,errors:[],missing:[],views:[]},check=(ok,label)=>{assert.ok(ok,label);report.checks++;};
 const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
 try{
  for(const compat of [true,false]){
   const page=await browser.newPage({viewport:{width:1280,height:720}});
   if(!compat)await page.route(/\/compat\/[^/]+\.js(?:\?|$)/,route=>route.fulfill({path:path.resolve('rewrite/Ew4.Web/wwwroot',new URL(route.request().url()).pathname.split('/').pop())}));
   page.on('pageerror',e=>report.errors.push(e.message));page.on('response',r=>{if(r.status()>=400)report.missing.push(r.url());});
   await page.goto(base);await page.waitForFunction(()=>startupReady&&!busy,null,{timeout:120000});
   await page.locator('[data-mode="2"]').click();await page.locator('[data-scenario="conquest1"]').click();
   await page.locator('#country-list').waitFor({state:'visible'});
   check(await page.evaluate(()=>!conquestPicker.enabled&&countryChoices.length>1),'normal selection preserved');
   await page.locator('#cancel-country').click();
   await page.evaluate(()=>{manifest.strategic.conquest1={...manifest.strategic.conquest1,selection:'map'};});
   await page.locator('[data-scenario="conquest1"]').click();await page.waitForFunction(()=>conquestPicker.enabled&&!busy,null,{timeout:120000});
   check(await page.locator('#country-list').isHidden(),'map selection replaces country list');
   check(await page.evaluate(()=>conquestPicker.state.units.length===0&&conquestPicker.state.factions.some(f=>f.playable)),'preview has actual factions and no session armies');
   for(const viewport of [{width:1280,height:720},{width:844,height:390},{width:390,height:844}]){
    await page.setViewportSize(viewport);await page.waitForTimeout(150);
    const sample=await page.evaluate(()=>{
     conquestPicker.fit();const p=conquestPicker,zoom=p.view.zoom;
     p.zoom(1.2);const zoomed=p.view.zoom>=zoom;p.zoom(1/1.2);
     return {markers:p.markers.length,zoomed,canvas:p.canvas.width*p.canvas.height,finite:Object.values(p.view).every(Number.isFinite)};
    });
    check(sample.markers>0&&sample.canvas>0&&sample.finite&&sample.zoomed,'map rendered and zoomable '+JSON.stringify(viewport));
    report.views.push({compat,viewport,...sample});
   }
   await page.evaluate(()=>conquestPicker.pick(conquestPicker.markers[0]));
   await page.locator('#map-faction-confirm').waitFor({state:'visible'});
   check(await page.evaluate(()=>!!chosenCountry),'actual map country selected');
   await page.evaluate(()=>window.ew4Back());
   check(await page.locator('#countries').isVisible()&&await page.locator('#map-faction-confirm').isHidden(),'back closes only confirmation');
   await page.evaluate(()=>window.ew4Back());await page.locator('#countries').waitFor({state:'hidden'});
   check(await page.evaluate(()=>!conquestPicker.enabled&&conquestPicker.state===null),'back releases preview');
   let release;const waiting=new Promise(resolve=>{release=resolve;});
   await page.route('**/api/conquest-preview',async route=>{await waiting;await route.continue();});
   await page.locator('[data-scenario="conquest1"]').click();await page.locator('#countries').waitFor({state:'visible'});
   await page.locator('#cancel-country').click();release();await page.waitForFunction(()=>!busy,null,{timeout:120000});
   check(await page.evaluate(()=>document.getElementById('countries').hidden&&!conquestPicker.enabled),'late preview stays cancelled');
   await page.close();
  }
  check(!report.errors.length,'no browser exceptions');check(!report.missing.length,'no missing resources');
 }catch(error){report.failure=error.message;throw error;}
 finally{await browser.close();await fs.writeFile(path.join(output,'verification.json'),JSON.stringify(report,null,2));}
 console.log(JSON.stringify(report));
})().catch(e=>{console.error(e.message);process.exitCode=1;});
