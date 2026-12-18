'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
(async()=>{
  const base=process.argv[2]||'http://127.0.0.1:57947',source=process.argv[3]==='source',home=path.resolve('颓垣饿鸠/art/airfield-v1');
  const fixture=JSON.parse(await fs.readFile(path.join(home,'package.json'),'utf8'));
  const out=path.join(home,'motion-qa','browser');await fs.mkdir(out,{recursive:true});
  const report={source,errors:[],missing:[],views:[]};
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
  try{
    for(const renderer of ['pixi','canvas']){
      const context=await browser.newContext({viewport:{width:1280,height:720},recordVideo:!source&&renderer==='pixi'?{dir:out,size:{width:1280,height:720}}:undefined});
      const page=await context.newPage();page.setDefaultTimeout(90000);
      page.on('pageerror',e=>report.errors.push(renderer+': '+e.message));
      page.on('response',r=>{if(r.status()>=400&&!r.url().endsWith('/favicon.ico'))report.missing.push(r.url());});
      // Match the actual HTML attributes, without changing the game state.
      if(source)await page.route(base+'/**',async route=>{if(route.request().resourceType()!=='document')return route.continue();const response=await route.fetch();await route.fulfill({response,body:(await response.text()).replace(/((?:src|href)=")compat\//g,'$1')});});
      await page.goto(base+(renderer==='canvas'?'/?renderer=canvas':''));await page.waitForFunction(()=>startupReady);
      await page.evaluate(async fixture=>{
        await start('conquest8','fra');stageIntroOpen=false;$('detail-modal').hidden=true;settings.speed=1;
        const p=point(fixture.center);view.x=p.x+80;view.y=p.y-135;view.zoom=1.6;clampView();
        for(const u of state.units.filter(u=>u.id.startsWith('tyej.')))await loadLibrary(visualProfile(u).library);
        requestRender();
        window.actionFrames=[];
        const sample=()=>{for(const [id,m] of motions)if(id.startsWith('tyej.exercise.'))actionFrames.push({id,kind:'move',at:performance.now(),path:m.path,p:Ew4Battlefield.pose(m,state.width,performance.now())});
          for(const [id,m] of combatMotions)if(id.startsWith('tyej.exercise.'))actionFrames.push({id,kind:'attack',at:performance.now(),segments:m.segments.map(s=>s.name)});
          if(window.actionFrames)requestAnimationFrame(sample);};requestAnimationFrame(sample);
      },fixture);
      const result={renderer,actions:[]};
      assert.ok(await page.evaluate(()=>state.units.filter(u=>u.id.startsWith('tyej.exercise.')).every(u=>!u.acted&&u.remainingMovement>0)));
      const clickCell=async cell=>{const p=await page.evaluate(cell=>{const p=point(cell),r=canvas.getBoundingClientRect();return {x:r.left+(p.x-view.x)*view.zoom+viewport.w/2,y:r.top+(p.y-view.y)*view.zoom+viewport.h/2};},cell);assert.ok(p.x>0&&p.x<1280&&p.y>0&&p.y<720,JSON.stringify(p));await page.mouse.click(p.x,p.y);await page.waitForTimeout(400);};
      const shot=async name=>{if(!source&&renderer==='pixi')await page.screenshot({path:path.join(home,'demo',name)});};
      for(const [role,targetId] of [['fighter','tyej.target.air'],['bomber','tyej.target.ground']]){
        const id='tyej.exercise.'+role,cell=fixture.units.find(u=>u.id===id).cell;
        await page.evaluate(cell=>{const p=point(cell);view.x=p.x;view.y=p.y;clampView();requestRender();},cell);
        await clickCell(cell);
        if(await page.evaluate(()=>selected?.id)!==id)await clickCell(cell);
        assert.equal(await page.evaluate(()=>selected?.id),id);
        const move=await page.evaluate(({id,targetId})=>{
          const u=state.units.find(u=>u.id===id),target=state.units.find(u=>u.id===targetId);
          const distance=(a,b)=>{const row=c=>Math.floor(c/state.width),q=c=>c%state.width-(row(c)-(row(c)%2))/2;const dq=q(a)-q(b),dr=row(a)-row(b);return Math.max(Math.abs(dq),Math.abs(dr),Math.abs(dq+dr));};
          const choices=selection.range.filter(c=>c!==u.cell&&!state.units.some(v=>v.cell===c&&v.layer==='air')&&distance(c,target.cell)===1&&distance(c,u.cell)>=2);
          if(!choices.length)throw Error('No move-then-attack destination '+JSON.stringify({id,range:selection.range,target}));
          return {from:u.cell,to:choices.sort((a,b)=>distance(a,u.cell)-distance(b,u.cell))[0],target:target.cell,before:target.health};
        },{id,targetId});
        await shot('aircraft-'+role+'-range.png');
        await clickCell(move.to);
        await page.waitForFunction(()=>!busy);
        const afterMove=await page.evaluate(id=>({cell:state.units.find(u=>u.id===id).cell,targets:selection?.targetUnits,acted:state.units.find(u=>u.id===id).acted}),id);
        assert.equal(afterMove.cell,move.to);assert.ok(afterMove.targets.includes(targetId),JSON.stringify(afterMove));assert.equal(afterMove.acted,false);
        await shot('aircraft-'+role+'-moved.png');
        // The same map pointer input used by the player dispatches the attack.
        await clickCell(move.target);await page.waitForFunction(()=>!busy);await page.waitForTimeout(1400);
        const afterAttack=await page.evaluate(({id,targetId})=>({acted:state.units.find(u=>u.id===id)?.acted,target:state.units.find(u=>u.id===targetId),frames:actionFrames.filter(f=>f.id===id)}),{id,targetId});
        assert.ok(afterAttack.acted);assert.ok(afterAttack.frames.some(f=>f.kind==='attack'&&f.segments.includes('attack')));
        assert.ok((afterAttack.target?.health??0)<move.before,'real attack reduces target health');
        const motion=afterAttack.frames.filter(f=>f.kind==='move');assert.ok(motion.length>=2);assert.ok(new Set(motion.map(f=>Math.round(f.p.x)+','+Math.round(f.p.y))).size>1);
        await shot('aircraft-'+role+'-attacked.png');
        result.actions.push({id,...move,afterMove,afterHealth:afterAttack.target?.health??0,movementFrames:motion.length,attackFrames:afterAttack.frames.filter(f=>f.kind==='attack').length,path:motion[0].path});
      }
      await page.evaluate(async fixture=>{const p=point(fixture.center);view.x=p.x;view.y=p.y;clampView();await selectCell(fixture.center,true,true,'tyej.exercise.engineer');openDefense();},fixture);
      await page.locator('.defense-cards>button').last().click();assert.equal(await page.locator('#detail-confirm').isDisabled(),false);
      await page.locator('#detail-confirm').click();await page.waitForFunction(cell=>!busy&&state.cells[cell].buildingConstructionTurns===2,fixture.center);
      await page.waitForTimeout(500);await shot('aircraft-construction-pixi.png');
      result.construction=await page.evaluate(cell=>({turns:state.cells[cell].buildingConstructionTurns,movement:state.units.find(u=>u.id==='tyej.exercise.engineer').remainingMovement}),fixture.center);
      assert.ok(result.construction.movement>0);
      result.idle=await page.evaluate(()=>state.units.filter(u=>u.layer==='air').every(u=>{const p=visualProfile(u),l=libraries.get(p.library);return [0,113,457,2500].every(t=>{const s=battlefield.motionPose(u,p,l,1,t,false);return s.tick===0&&s.item?.name==='ready';});}));assert.ok(result.idle);
      report.views.push(result);
      const video=page.video();await context.close();if(video)report.video=await video.path();
    }
    assert.deepEqual(report.errors,[]);assert.deepEqual(report.missing,[]);
  }finally{await fs.writeFile(path.join(home,source?'motion-preview-source.json':'motion-preview.json'),JSON.stringify(report,null,2)+'\n');await browser.close();}
  console.log(JSON.stringify(report));
})().catch(e=>{console.error(e);process.exitCode=1;});
