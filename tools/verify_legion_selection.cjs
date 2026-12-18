'use strict';
const fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict');
const {createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const url=process.argv[2],output=path.resolve(process.argv[3]);
const report={checks:0,errors:[],missing:[],views:[]};
const check=(ok,message)=>{assert.ok(ok,message);report.checks++;};
(async()=>{
 await fs.mkdir(output,{recursive:true});
 const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
 try{
  const page=await browser.newPage({viewport:{width:1400,height:900}});
  page.on('pageerror',e=>report.errors.push(e.message));page.on('response',r=>{if(r.status()>=400)report.missing.push([r.status(),r.url()]);});
  await page.goto(url);await page.waitForFunction(()=>startupReady&&catalog&&manifest,null,{timeout:120000});
  check(await page.evaluate(()=>catalog.scenarios.some(s=>s.id==='conquest16')),'Imported candidate exposes conquest16');
  await page.locator('.main-entry[data-mode="2"]').click();
  await page.locator('[data-scenario="conquest16"]').click();
  await page.waitForFunction(()=>conquestPicker.enabled&&!busy,null,{timeout:120000});
  check(await page.locator('#country-list').isHidden(),'No right country sidebar');
  check(await page.locator('#confirm-country').isHidden(),'No separate fixed confirm button');
  check(await page.evaluate(()=>conquestPicker.state.factions.filter(f=>f.playable).length===45),'Actual page has all 45 selectable factions');
  await page.screenshot({path:path.join(output,'map.png')});
  for(const size of [{width:1400,height:900},{width:844,height:390},{width:390,height:844}]){
   await page.setViewportSize(size);await page.waitForTimeout(200);
   const factions=await page.evaluate(()=>conquestPicker.state.factions.filter(f=>f.playable).map(f=>({id:f.id,name:f.name,center:f.center})));
   for(const faction of factions){
    const point=await page.evaluate(f=>{
     const q=Ew4Battlefield.point(f.center,conquestPicker.state.width);conquestPicker.view.x=q.x;conquestPicker.view.y=q.y;conquestPicker.clamp();conquestPicker.frame(performance.now());
     const r=document.getElementById('strategic-map').getBoundingClientRect();
     return{x:r.left+((q.x-conquestPicker.view.x)*conquestPicker.view.zoom+conquestPicker.width/2)*r.width/conquestPicker.width,
      y:r.top+((q.y-conquestPicker.view.y)*conquestPicker.view.zoom+conquestPicker.height/2)*r.height/conquestPicker.height};
    },faction);
    await page.mouse.click(point.x,point.y);
    await page.locator('#map-faction-confirm').waitFor({state:'visible'});
    check(await page.evaluate(id=>chosenCountry===id,faction.id),'Mouse maps to correct BTL faction '+size.width+' '+faction.id);
    const fit=await page.locator('.map-faction-card').evaluate(el=>{const r=el.getBoundingClientRect();return r.left>=-1&&r.top>=-1&&r.right<=innerWidth+1&&r.bottom<=innerHeight+1;});
    check(fit,'Faction modal fits '+size.width+' '+faction.id);
    if(faction.id==='l16mn')await page.screenshot({path:path.join(output,'modal-'+size.width+'.png')});
    await page.locator('#map-faction-close').click();
   }
   report.views.push({size,selected:factions.length});
   await page.evaluate(()=>conquestPicker.fit());
  }
  await page.setViewportSize({width:1400,height:900});
  await page.evaluate(()=>conquestPicker.fit());await page.waitForTimeout(150);
  const r=await page.locator('#strategic-map').boundingBox();
  const zoom0=await page.evaluate(()=>conquestPicker.view.zoom);
  await page.mouse.move(r.x+r.width*.5,r.y+r.height*.5);await page.mouse.wheel(0,-400);await page.waitForTimeout(80);
  check(await page.evaluate(z=>conquestPicker.view.zoom>z,zoom0),'Wheel zoom changes real camera');
  await page.mouse.move(r.x+r.width*.4,r.y+r.height*.6);await page.mouse.down();await page.mouse.move(r.x+r.width*.6,r.y+r.height*.65,{steps:12});await page.mouse.up();
  check(await page.locator('#map-faction-confirm').isHidden(),'Drag does not select or open a modal');
  const touch=await page.context().newCDPSession(page),mid={x:r.x+r.width*.5,y:r.y+r.height*.5};
  const pinchZoom=await page.evaluate(()=>conquestPicker.view.zoom);
  await touch.send('Input.dispatchTouchEvent',{type:'touchStart',touchPoints:[{x:mid.x-45,y:mid.y,id:1},{x:mid.x+45,y:mid.y,id:2}]});
  await touch.send('Input.dispatchTouchEvent',{type:'touchMove',touchPoints:[{x:mid.x-85,y:mid.y,id:1},{x:mid.x+85,y:mid.y,id:2}]});
  await touch.send('Input.dispatchTouchEvent',{type:'touchEnd',touchPoints:[]});
  check(await page.evaluate(z=>conquestPicker.view.zoom>z,pinchZoom),'Two-finger pinch changes the real map scale');
  check(await page.locator('#map-faction-confirm').isHidden(),'Pinch does not accidentally select a country');
  await touch.detach();
  const landClick=await page.evaluate(()=>{
   const f=conquestPicker.state.factions.find(f=>f.id==='l16mn'),cell=conquestPicker.state.cells.findIndex((c,i)=>c.owner===f.id&&c.active&&!c.sea&&i!==f.center);
   const p=Ew4Battlefield.point(cell,conquestPicker.state.width);conquestPicker.view={x:p.x,y:p.y,zoom:.4};conquestPicker.clamp();conquestPicker.frame(performance.now());
   const r=document.getElementById('strategic-map').getBoundingClientRect();return{x:r.left+((p.x-conquestPicker.view.x)*conquestPicker.view.zoom+conquestPicker.width/2)*r.width/conquestPicker.width,y:r.top+((p.y-conquestPicker.view.y)*conquestPicker.view.zoom+conquestPicker.height/2)*r.height/conquestPicker.height};
  });
  await page.mouse.click(landClick.x,landClick.y);await page.locator('#map-faction-confirm').waitFor({state:'visible'});
  check(await page.evaluate(()=>chosenCountry==='l16mn'),'Land hex selection works away from the central flag');
  await page.evaluate(()=>window.ew4Back());
  check(await page.locator('#map-faction-confirm').isHidden()&&await page.locator('#countries').isVisible(),'Android back closes the selection modal before leaving the map');
  await page.mouse.click(landClick.x,landClick.y);await page.locator('#map-faction-confirm').waitFor({state:'visible'});
  await page.locator('#map-faction-accept').click();
  await page.waitForFunction(()=>state&&state.scenario==='conquest16'&&!busy&&!document.getElementById('play').hidden,null,{timeout:120000});
  check(await page.evaluate(()=>state.factions.find(f=>f.id===state.playerFaction).country==='l16mn'),'Confirm enters the real selected faction game');
  await page.screenshot({path:path.join(output,'started.png')});
  await page.evaluate(()=>showMain());
  await page.locator('.main-entry[data-mode="2"]').click();
  await page.locator('[data-scenario="conquest7"]').click();
  await page.locator('#country-list').waitFor({state:'visible'});
  check(await page.evaluate(()=>!conquestPicker.enabled&&countryChoices.length===2),'Existing 1915 scenario retains its normal two-country selection');
  check(report.errors.length===0,'No JavaScript page errors: '+report.errors.join(';'));
  check(report.missing.length===0,'No failed assets: '+JSON.stringify(report.missing));
 }finally{await browser.close();await fs.writeFile(path.join(output,'browser-validation.json'),JSON.stringify(report,null,2));}
 console.log(JSON.stringify(report));
})().catch(e=>{console.error(e.message);process.exitCode=1;});
