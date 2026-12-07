'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base=process.argv[2],out=process.argv[3];
(async()=>{
  const report={checks:0,errors:[],views:[]},check=(v,label)=>{assert.ok(v,label);report.checks++;};
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--mute-audio']});
  try{
    for(const viewport of [{width:1280,height:720},{width:844,height:390},{width:390,height:844}]){
      const context=await browser.newContext({viewport,hasTouch:viewport.width<1000,isMobile:viewport.width<1000}),page=await context.newPage();
      page.on('pageerror',e=>report.errors.push(e.message));
      await page.goto(base);await page.waitForFunction(()=>startupReady,null,{timeout:90000});
      await page.evaluate(()=>start('conquest1','fra'));await page.waitForFunction(()=>!busy&&!sessionTransition,null,{timeout:90000});
      if(await page.evaluate(()=>stageIntroOpen)){await page.locator('#detail-confirm').click();}
      await page.waitForFunction(()=>!busy,null,{timeout:90000});
      await page.evaluate(async()=>{
        settings.sound=60;settings.music=0;
        await effects.preloadSounds(['sfx_select.wav']);
        window.selectionAudio={calls:[],starts:0,done:false,error:null};
        const sound=effects.sound.bind(effects);effects.sound=file=>{selectionAudio.calls.push(file);sound(file);};
        const start=AudioBufferSourceNode.prototype.start;AudioBufferSourceNode.prototype.start=function(...args){selectionAudio.starts++;return start.apply(this,args);};
        window.selectionAudioUnit=state.units.find(u=>u.owner===state.playerFaction);
        const button=document.createElement('button');button.id='selection-audio-test';button.dataset.uiSound='';
        button.style.cssText='position:fixed;top:0;left:0;width:100px;height:60px;z-index:30000';button.textContent='Select';
        button.onclick=async()=>{selectionAudio.done=false;try{await selectCell(selectionAudioUnit.cell,false,true,selectionAudioUnit.id);}catch(e){selectionAudio.error=e.message;}selectionAudio.done=true;};
        document.body.append(button);
      });
      await page.locator('#selection-audio-test')[viewport.width<1000?'tap':'click']();
      await page.waitForFunction(()=>selectionAudio.done,null,{timeout:90000});
      const selected=await page.evaluate(()=>({calls:selectionAudio.calls,starts:selectionAudio.starts,id:selected?.id,wanted:selectionAudioUnit.id,error:selectionAudio.error,
        pcm:effects.audio.get('sfx_select.wav')?.getChannelData(0).some(v=>Math.abs(v)>.01)}));
      check(selected.error===null,'selection completes');check(selected.id===selected.wanted,'selected real unit');
      check(selected.calls.filter(f=>f==='sfx_select.wav').length===1,'one sound for manual selection');
      check(selected.starts>=1&&selected.pcm,'decoded non-silent sound starts');
      const silent=await page.evaluate(async()=>{
        selectionAudio.calls=[];await selectCell(selectionAudioUnit.cell,true,true,selectionAudioUnit.id);
        return selectionAudio.calls.length;
      });
      check(silent===0,'automatic selection restoration is silent');
      const cancelled=await page.evaluate(async()=>{
        selectionAudio.calls=[];await selectCell(selectionAudioUnit.cell);
        return {sounds:selectionAudio.calls.length,cleared:!selected};
      });
      check(cancelled.sounds===0&&cancelled.cleared,'deselection is silent');
      report.views.push({viewport,selection:selected});await context.close();
    }
    check(report.errors.length===0,'no page errors');
  }finally{await browser.close();if(out){await fs.mkdir(path.dirname(out),{recursive:true});await fs.writeFile(out,JSON.stringify(report,null,2)+'\n');}}
  console.log(JSON.stringify({checks:report.checks,errors:report.errors.length}));
})().catch(e=>{console.error(e.message);process.exitCode=1;});
