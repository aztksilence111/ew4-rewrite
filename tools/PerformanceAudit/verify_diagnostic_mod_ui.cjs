'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path');
const {createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const web=path.resolve(process.argv[2]),output=path.resolve(process.argv[3]);
const report={scope:'Offline layout and sampling controls with an empty simulated session',cases:[],regressionReproduced:false};
(async()=>{
  await fs.mkdir(output,{recursive:true});
  const html=await fs.readFile(path.join(web,'index.html'),'utf8');
  const styles=[...html.matchAll(/<link[^>]+href="([^"]+\.css)(?:\?[^"]*)?"[^>]*>/g)].map(match=>match[1]);
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  try{
    const page=await browser.newPage({viewport:{width:844,height:390},hasTouch:true});
    await page.route('**/*',route=>route.abort());
    await page.setContent(html.replace(/<meta[^>]+http-equiv="Content-Security-Policy"[^>]*>/g,'')
      .replace(/<script\b[^>]*>[\s\S]*?<\/script>/g,'').replace(/<link[^>]*>/g,''));
    for(const name of styles)await page.addStyleTag({content:await fs.readFile(path.join(web,name),'utf8')});
    for(const name of ['screen-layout.js','movement-diagnostics.js'])
      await page.addScriptTag({content:await fs.readFile(path.join(web,name),'utf8')});
    await page.evaluate(()=>{
      document.getElementById('startup-splash').hidden=true;
      document.getElementById('startup-status').hidden=true;
      document.getElementById('loading-screen').hidden=true;
      document.getElementById('menu').hidden=true;
      document.getElementById('play').hidden=false;
      window.layoutDiagnostic=new Ew4MovementDiagnostics({
        start:()=>JSON.stringify({version:'0.2.50-perf.3'}),
        stop:()=>JSON.stringify([]),
        save:json=>{window.controlExport=JSON.parse(json);}
      },{notice(){},inBattle:()=>true,build:()=>'layout-test',resume:()=>{document.getElementById('pause').hidden=true;}});
    });
    for(const config of [
      {width:844,height:390,right:48,left:0,top:0,screen:100},
      {width:844,height:390,right:0,left:48,top:0,screen:100},
      {width:915,height:412,right:40,left:0,top:0,screen:80},
      {width:673,height:740,right:32,left:0,top:24,screen:100},
      {width:390,height:844,right:0,left:0,top:34,screen:100}
    ]){
      await page.setViewportSize({width:config.width,height:config.height});
      const geometry=await page.evaluate(config=>{
        const root=document.documentElement;
        const layout=Ew4ScreenLayout.measure({width:config.width,height:config.height,touch:true,screen:config.screen,
          insets:{left:config.left,right:config.right,top:config.top}});
        for(const side of ['right','left','top'])root.style.setProperty('--screen-safe-'+side,config[side]+'px');
        for(const [name,value] of Object.entries({'battle-scale':layout.battleScale,'screen-corner-inset':layout.cornerInset+'px',
          'ui-scale':layout.uiScale,'pause-scale':layout.pauseScale,'settings-scale':layout.settingsScale}))root.style.setProperty('--'+name,value);
        const rect=id=>{const r=document.getElementById(id).getBoundingClientRect();return {left:r.left,top:r.top,right:r.right,bottom:r.bottom};};
        return {pause:rect('menu-button'),map:rect('map-mode')};
      },config);
      assert.ok(geometry.map.right+5.5<=geometry.pause.left,JSON.stringify(geometry));
      assert.ok(Math.abs(geometry.map.top-geometry.pause.top)<.6);
      assert.ok(geometry.pause.right<=config.width-config.right+.5);
      if(!report.regressionReproduced){
        const old=await page.addStyleTag({content:'#map-view-controls{right:calc(var(--corner-inset) + 20px * var(--battle-scale) + 6px);top:var(--corner-inset)}'});
        report.regressionReproduced=await page.evaluate(()=>{
          const a=document.getElementById('map-mode').getBoundingClientRect(),b=document.getElementById('menu-button').getBoundingClientRect();
          return a.left<b.right&&a.right>b.left&&a.top<b.bottom&&a.bottom>b.top;
        });
        await old.evaluate(element=>element.remove());
        assert.ok(report.regressionReproduced);
      }
      await page.evaluate(()=>{document.getElementById('pause').hidden=false;});
      await page.locator('#pause-movement-diagnostics').tap();
      assert.equal(await page.locator('#movement-diagnostics-start').isEnabled(),true);
      const panel=await page.locator('.movement-diagnostics-panel').boundingBox();
      assert.ok(panel.x>=0&&panel.y>=0&&panel.x+panel.width<=config.width+.5&&panel.y+panel.height<=config.height+.5);
      await page.locator('#movement-diagnostics-close').tap();
      await page.evaluate(()=>{document.getElementById('pause').hidden=true;});
      report.cases.push({config,geometry});
    }
    await page.evaluate(()=>{document.getElementById('pause').hidden=false;});
    await page.locator('#pause-movement-diagnostics').tap();
    await page.locator('#movement-diagnostics-start').tap();
    assert.equal(await page.locator('#pause').isVisible(),false);
    await page.evaluate(()=>{document.getElementById('pause').hidden=false;});
    await page.locator('#pause-movement-diagnostics').tap();
    await page.locator('#movement-diagnostics-export').tap();
    assert.deepEqual(await page.evaluate(()=>controlExport.actions),[]);
    report.samplingControlsVerified=true;
    await page.screenshot({path:path.join(output,'layout.png')});
  }finally{
    await browser.close();
    await fs.writeFile(path.join(output,'ui-verification.json'),JSON.stringify(report,null,2)+'\n');
  }
  console.log(JSON.stringify({cases:report.cases.length,regressionReproduced:report.regressionReproduced,samplingControlsVerified:report.samplingControlsVerified}));
})().catch(error=>{console.error(error.message);process.exitCode=1;});
