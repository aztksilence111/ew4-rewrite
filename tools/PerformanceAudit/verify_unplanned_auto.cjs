'use strict';
const fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const runtime=path.resolve(process.argv[2]);
(async()=>{
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  const page=await browser.newPage(),errors=[];page.on('pageerror',e=>errors.push(e.message));let checks=0;
  const check=(p,s)=>{assert.ok(p,s);checks++;};
  try{
    await page.setContent('<!doctype html><html><head><meta charset="utf-8"><style>[hidden]{display:none!important}</style></head><body><div id="play"><button id="auto-battle-button"></button></div></body></html>');
    await page.addScriptTag({path:path.join(runtime,'rewrite/Ew4.Web/wwwroot/auto-battle.js')});
    await page.addScriptTag({path:path.join(runtime,'rewrite/Ew4.Web/wwwroot/turn-ui.js')});
    await page.evaluate(()=>{
      window.calls=[];window.s={round:2,activeFaction:'player',playerFaction:'player',phase:'Active',battleId:'fixture',
        factions:[{id:'player',human:true,turnSummary:{round:2}}],playerAi:{enabled:false,autoBattle:false,endingTurn:false}};
      window.control=new Ew4AutoBattle.Controls({state:()=>s,busy:()=>false,transitioning:()=>false,clearSelection(){},suspend:async()=>{},resume(){},setup(){},notice:m=>{throw Error(m);},
        action:async(op,args)=>{calls.push({op,args});s.playerAi.autoBattle=op==='player_ai_auto_start';s.playerAi.autoBattleTurnsRemaining=args?.autoBattleTurns||null;}});
      control.sync();
    });
    for(const [width,height] of [[792,360],[1280,720],[390,844]]){
      await page.setViewportSize({width,height});
      await page.evaluate(()=>control.open());
      check(await page.locator('#auto-battle-confirm').isEnabled(),'unconfigured player can confirm automatic battle');
      check(await page.locator('.auto-battle-option:not(:disabled)').count()===5,'all five durations available without target');
      await page.locator('.auto-battle-option[data-turns="2"]').click();
      await page.locator('#auto-battle-confirm').click();
      check(await page.evaluate(()=>s.playerAi.autoBattle&&!s.playerAi.enabled&&calls.at(-1).args.autoBattleTurns===2),'confirm starts independently of mission enable flag');
      await page.evaluate(()=>{const turns=new Ew4TurnUI.Turns({});window.suppressIncome=turns.hasNewTurn(s)===false;});
      check(await page.evaluate(()=>suppressIncome),'standalone automatic suppresses intermediate income popup');
      await page.locator('#auto-battle-button').click();
      check(await page.evaluate(()=>!s.playerAi.autoBattle&&calls.at(-1).op==='player_ai_auto_stop'),'map button stops standalone auto');
    }
    const source=await fs.readFile(path.join(runtime,'rewrite/Ew4.Web/wwwroot/app.js'),'utf8');
    const start=source.indexOf('function aiCanContinue(next)'),end=source.indexOf('\nfunction ',start+1);
    check(start>=0&&end>start,'actual frontend scheduling predicate located');
    check(await page.evaluate(code=>{const aiControl={mode:false},autoBattle={opened:false},diplomacyUi={opened:false},stageIntroOpen=false,turnUi={hasNewTurn:()=>false};
      return eval('('+code+')')( {...s,playerAi:{enabled:false,autoBattle:true}} );},source.slice(start,end)),'actual AI loop continues without enabled task');
    check(!errors.length,'no browser errors');
    console.log(JSON.stringify({checks,errors:errors.length,viewports:3}));
  }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
