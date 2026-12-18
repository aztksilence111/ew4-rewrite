'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path');
const {createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
 let checks=0;const errors=[];const check=(ok,m)=>{assert.ok(ok,m);checks++;};
 try{
  const page=await browser.newPage({viewport:{width:1280,height:720}});page.on('pageerror',e=>errors.push(e.message));
  await page.goto(process.argv[2]);await page.waitForFunction(()=>startupReady&&!busy,null,{timeout:120000});
  await page.locator('.main-entry[data-mode="2"]').click();
  let release;const wait=new Promise(resolve=>{release=resolve;});
  await page.route('**/api/conquest-preview',async route=>{await wait;await route.continue();});
  await page.locator('[data-scenario="conquest16"]').click();
  await page.locator('#countries').waitFor({state:'visible'});
  await page.locator('#cancel-country').click();
  release();await page.waitForFunction(()=>!busy,null,{timeout:120000});
  check(await page.evaluate(()=>document.getElementById('countries').hidden&&!conquestPicker.enabled),'Late preview response cannot reopen the map');
  await page.unroute('**/api/conquest-preview');
  await page.locator('[data-scenario="conquest16"]').click();await page.waitForFunction(()=>conquestPicker.enabled&&!busy,null,{timeout:120000});
  check(await page.evaluate(()=>conquestPicker.state.factions.filter(f=>f.playable).length===45),'Reentry after cancellation prepares the full map');
  await page.evaluate(()=>{const p=conquestPicker.markers.find(m=>m.id==='l16mn');conquestPicker.pick(p);});
  await page.locator('#map-faction-confirm').waitFor({state:'visible'});
  const locked=await page.evaluate(()=>{const before=chosenCountry;conquestPicker.pick({x:5,y:5});return chosenCountry===before;});
  check(locked,'Modal isolates underlying map input');
  await page.evaluate(()=>window.ew4Back());
  check(await page.locator('#countries').isVisible()&&await page.locator('#map-faction-confirm').isHidden(),'First back only dismisses modal');
  await page.evaluate(()=>window.ew4Back());await page.locator('#countries').waitFor({state:'hidden'});
  check(await page.evaluate(()=>!conquestPicker.enabled&&conquestPicker.state===null),'Second back releases preview scene');
  check(errors.length===0,'No page errors: '+errors.join(';'));
  const report={checks,errors};await fs.writeFile(path.resolve(process.argv[3]),JSON.stringify(report,null,2));console.log(JSON.stringify(report));
 }finally{await browser.close();}
})().catch(e=>{console.error(e.message);process.exitCode=1;});
