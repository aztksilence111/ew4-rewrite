'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
(async()=>{
  const base=process.argv[2]||'http://127.0.0.1:57947',home=path.resolve('颓垣饿鸠/art/airfield-v1'),site=2546;
  const source=process.argv[3]==='source';
  const plan=JSON.parse(await fs.readFile(path.join(home,'aircraft-recruitment.json'),'utf8')).profiles;
  const report={frontend:source?'source':'compat',shots:[],layouts:[],formations:[],errors:[],missing:[]};
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  try{
    const page=await browser.newPage({viewport:{width:1280,height:720}});page.setDefaultTimeout(90000);
    page.on('pageerror',e=>report.errors.push(e.message));page.on('response',r=>{if(r.status()>=400&&!r.url().endsWith('/favicon.ico'))report.missing.push(r.url());});
    if(source)await page.route(base+'/**',async route=>{
      if(route.request().resourceType()!=='document')return route.continue();
      const response=await route.fetch();await route.fulfill({response,body:(await response.text()).replace(/((?:src|href)=")compat\//g,'$1')});
    });
    await page.goto(base+'/?renderer=canvas');await page.waitForFunction(()=>startupReady);
    assert.equal(await page.evaluate(()=>window.Ew4FrontendTarget===70),!source);
    await page.evaluate(async site=>{
      await start('conquest8','fra');stageIntroOpen=false;closeDetail();settings.speed=5;
      const p=point(site);view.x=p.x;view.y=p.y;view.zoom=1.5;clampView();requestRender();
    },site);
    async function turn(){
      await page.evaluate(async()=>{if(turnUi.open)closeDetail();turnUi.pending=null;await act('end');stageIntroOpen=false;});
      await page.waitForFunction(()=>!busy&&state.activeFaction===state.playerFaction);
      await page.evaluate(()=>{if(turnUi.open)closeDetail();turnUi.pending=null;});
    }
    await turn();
    await page.evaluate(async site=>{
      await selectCell(site,true,true,'tyej.exercise.engineer');await act('building',{offer:'airfield'});
      await selectCell(site,true,true,'tyej.exercise.engineer');
      const ground=selection.range.find(c=>!state.units.some(u=>u.cell===c&&u.layer!=='air'));assertDeparture(ground);
      await act('move',{cell:ground});
      await selectCell(site,true,true,'tyej.exercise.fighter');
      const air=selection.range.find(c=>!state.units.some(u=>u.cell===c&&u.layer==='air'));assertDeparture(air);
      await act('move',{cell:air});
      function assertDeparture(cell){if(cell===undefined)throw Error('No departure cell');}
    },site);
    await turn();await turn();
    async function shot(level,name,profile){
      await page.evaluate(async({site,profile,plan})=>{
        await selectCell(site,true,true);openRecruitment(site);
        for(const b of document.querySelectorAll('.recruit-cards>button')){
          const group=selection.offers.filter(o=>manifest.profiles[o.profile].kind===b.dataset.recruitKind).sort((a,b)=>manifest.profiles[a.profile].grade-manifest.profiles[b.profile].grade);
          if(group.length!==plan[b.dataset.recruitKind].maximumFormations[state.cells[site].buildingLevel-1])throw Error('Wrong per-aircraft formation cap');
          for(const offer of group){
            if(b.getAttribute('aria-pressed')!=='true'||Number(document.querySelector('.recruit-description .formation-count').dataset.count)!==Number(manifest.profiles[offer.profile].grade)+1){b.click();await new Promise(resolve=>setTimeout(resolve,350));}
            const count=Number(document.querySelector('.recruit-description .formation-count').dataset.count);
            if(count!==Number(manifest.profiles[offer.profile].grade)+1)throw Error('Wrong selected formation');
            if(!b.querySelector('.unit-card>img').src.endsWith('/'+manifest.profiles[offer.profile].card))throw Error('Aircraft changed when cycling formation');
          }
          b.click();await new Promise(resolve=>setTimeout(resolve,350));
        }
        const b=[...document.querySelectorAll('.recruit-cards>button')].find(b=>b.getAttribute('aria-label')===profile);
        if(!b)throw Error('Recruitment profile unavailable: '+profile);
        if(b.getAttribute('aria-pressed')!=='true'){b.click();await new Promise(resolve=>setTimeout(resolve,350));}
        const maximum=plan[b.dataset.recruitKind].maximumFormations[state.cells[site].buildingLevel-1];
        for(let i=0;i<maximum&&Number(document.querySelector('.recruit-description .formation-count').dataset.count)!==maximum;i++){b.click();await new Promise(resolve=>setTimeout(resolve,350));}
        await Promise.all(document.getAnimations().map(a=>a.finished.catch(()=>{})));
        requestRender();
      },{site,profile,plan});
      await page.waitForFunction(()=>[...document.querySelectorAll('#detail-modal img')].every(img=>img.complete&&img.naturalWidth>0));
      const data=await page.evaluate(({site,profile,plan})=>{
        const offer=selection.offers.find(o=>manifest.profiles[o.profile].name===profile&&manifest.profiles[o.profile].grade===plan[manifest.profiles[o.profile].kind].maximumFormations[state.cells[site].buildingLevel-1]-1);
        const kinds=[...document.querySelectorAll('.recruit-cards>button')].map(b=>b.dataset.recruitKind);
        return {level:state.cells[site].buildingLevel,turns:state.cells[site].buildingConstructionTurns,offers:selection.offers.map(o=>o.id),kinds,caps:Object.fromEntries(kinds.map(kind=>[kind,selection.offers.filter(o=>manifest.profiles[o.profile].kind===kind).length])),formation:Number(document.querySelector('.recruit-description .formation-count').dataset.count),title:profile,description:manifest.profiles[offer.profile].description,card:document.querySelector('.recruit-cards>button[aria-pressed=true] .unit-card>img')?.src,expectedCard:manifest.profiles[offer.profile].card,disabled:$('detail-confirm').disabled};
      },{site,profile,plan});
      assert.equal(data.level,level);assert.equal(data.turns,0);assert.equal(data.disabled,false);assert.equal(data.formation,1);assert.equal(data.kinds.length,[3,6,7][level-1]);assert.equal(new Set(data.kinds).size,data.kinds.length);assert.ok(data.card.endsWith('/'+data.expectedCard),JSON.stringify(data));
      assert.equal(data.offers.length,[3,7,12][level-1]);
      assert.ok(!/动画|实现|网格|本演练|未接入/.test(data.description));
      if(!source)await page.screenshot({path:path.join(home,'demo',name)});report.shots.push({file:name,...data});
      if(level===3){
        for(const viewport of [{width:390,height:844},{width:844,height:390},{width:1280,height:720}]){
          await page.setViewportSize(viewport);await page.waitForTimeout(350);
          const layout=await page.evaluate(()=>{
            const cards=[...document.querySelectorAll('.recruit-cards>button')].map(b=>{const r=b.getBoundingClientRect();return {left:r.left,right:r.right,top:r.top,bottom:r.bottom};});
            return {width:innerWidth,height:innerHeight,cards};
          });
          for(let i=0;i<layout.cards.length;i++){const c=layout.cards[i];assert.ok(c.left>=0&&c.right<=viewport.width+1&&c.top>=0&&c.bottom<=viewport.height);if(i)assert.ok(c.left>=layout.cards[i-1].right-1);}
          report.layouts.push(layout);
          if(viewport.width===844&&!source)await page.screenshot({path:path.join(home,'demo','airport-recruitment-mobile.png')});
        }
        await page.locator('.recruit-cards>button[data-recruit-kind="fuel_transport_air"]').click();await page.waitForTimeout(350);
        assert.equal(await page.locator('.recruit-description .formation-count').getAttribute('data-count'),'1');
        if(!source)await page.screenshot({path:path.join(home,'demo','airport-recruitment-fuel.png')});
        await page.locator('.recruit-cards>button[data-recruit-kind="bomber"]').click();await page.waitForTimeout(350);
        const expected=await page.evaluate(()=>{const o=selection.offers.find(o=>o.profile==='tyej.unit.bomber');return {profile:o.profile,health:Number(manifest.profiles[o.profile].stats.strength)};});
        await page.locator('#detail-confirm').click();
        await page.waitForFunction(profile=>!busy&&state.units.some(u=>u.profile===profile),expected.profile);
        const recruited=await page.evaluate(profile=>state.units.find(u=>u.profile===profile),expected.profile);
        assert.equal(recruited.health,expected.health);report.formations.push({profile:recruited.profile,health:recruited.health,layer:recruited.layer});
      }
      await page.evaluate(()=>closeDetail());
    }
    await shot(1,'airport-recruitment-level1.png','校射侦察机');
    await page.evaluate(async cell=>act('upgrade',{cell}),site);await turn();
    await shot(2,'airport-recruitment-level2.png','歼击机');
    await page.evaluate(async cell=>act('upgrade',{cell}),site);await turn();await turn();
    await shot(3,'airport-recruitment-level3.png','轰炸机');
    assert.equal(report.errors.length,0);assert.equal(report.missing.length,0);
  }finally{await browser.close();await fs.writeFile(path.join(home,source?'recruitment-preview-source.json':'recruitment-preview.json'),JSON.stringify(report,null,2)+'\n');}
  console.log(JSON.stringify(report));
})().catch(e=>{console.error(e);process.exitCode=1;});
