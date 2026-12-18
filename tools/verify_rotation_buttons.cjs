'use strict';
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2],out=path.resolve(process.argv[3]),source=path.resolve(process.argv[4]||'C:/Users/WIN11/.codex/worktrees/r-performance-20261126/o4mod');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
 const report={checks:0,errors:[],samples:[]};const check=(yes,label)=>{assert.ok(yes,label);report.checks++;};
 try{for(const modern of [true,false]){
  const page=await browser.newPage({viewport:{width:792,height:360},hasTouch:true,deviceScaleFactor:3});page.on('pageerror',e=>report.errors.push(e.message));
  if(modern)await page.route(/\/compat\/([^/]+\.(?:js|css))(?:\?|$)/,route=>route.fulfill({path:path.join(source,'rewrite/Ew4.Web/wwwroot',new URL(route.request().url()).pathname.split('/').pop())}));
  await page.goto(base);await page.waitForFunction(()=>startupReady);await page.evaluate(()=>start('conquest1','fra'));
  for(const config of [{w:792,h:360,left:40,right:0,top:0,bottom:0},{w:360,h:792,left:0,right:0,top:40,bottom:20},
    {w:792,h:360,left:0,right:40,top:0,bottom:0},{w:792,h:360,left:0,right:0,top:0,bottom:0},{w:792,h:360,left:40,right:0,top:0,bottom:0}]){
   await page.setViewportSize({width:config.w,height:config.h});
   const sample=await page.evaluate(config=>{
    for(const side of ['left','right','top','bottom'])document.documentElement.style.setProperty('--screen-safe-'+side,config[side]+'px');
    sizeUi();diplomacyUi.fit();
    const rect=id=>{const r=document.getElementById(id).getBoundingClientRect();return {left:r.left,right:r.right,top:r.top,bottom:r.bottom,width:r.width,height:r.height};};
    return {inset:screenLayout.cornerInset,undo:rect('undo-move'),dip:rect('open-diplomacy'),menu:rect('menu-button'),map:rect('map-view-controls'),next:rect('next-unit'),end:rect('end-turn')};
   },config);
   check(sample.undo.width>0&&sample.dip.width>0&&sample.menu.width>0&&sample.next.width>0,'measured buttons are visible');
   check(Math.abs(sample.undo.left-sample.inset)<.1,'undo at viewport edge');check(Math.abs(sample.dip.left-sample.undo.left)<.1,'left button column aligned');
   check(Math.abs(config.w-sample.menu.right-sample.inset)<.1&&Math.abs(sample.menu.top-sample.inset)<.1,'pause ignores cutout offsets');
   check(Math.abs(config.w-sample.next.right-sample.inset)<.1&&Math.abs(config.w-sample.end.right-sample.inset)<.1,'right button column aligned');
   check(Math.abs(sample.map.top-sample.menu.top)<.1&&sample.map.right<sample.menu.left,'map and pause retain their row');
   report.samples.push({modern,config,...sample});
  }
  await page.screenshot({path:path.join(path.dirname(out),modern?'rotation-modern.png':'rotation-compat.png')});
  await page.locator('#menu-button').click();
  const modal=await page.locator('.pause-dialog').evaluate(el=>{const r=el.getBoundingClientRect();return {left:r.left,right:r.right,top:r.top,bottom:r.bottom};});
  check(modal.left>=40&&modal.right<=792&&modal.top>=0&&modal.bottom<=360,'floating pause content still fits cutout safe area');
  await page.close();
 }check(!report.errors.length,'no script errors');fs.writeFileSync(out,JSON.stringify(report,null,2)+'\n');console.log(JSON.stringify({checks:report.checks,errors:report.errors}));
 }finally{await browser.close();}
})().catch(error=>{console.error(error.message);process.exitCode=1;});
