'use strict';
const path=require('node:path'),fs=require('node:fs'),{createRequire}=require('node:module'),assert=require('node:assert/strict');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
(async()=>{
  const root=path.resolve(process.argv[2]||'rewrite/Ew4.Web/wwwroot');
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  const errors=[];let checks=0;
  try{
    for(const folder of [root,path.join(root,'compat')].filter(p=>fs.existsSync(path.join(p,'pixi-battle.js')))){
      const page=await browser.newPage();page.on('pageerror',e=>errors.push(e.message));
      await page.setContent('<canvas id="battle" width="128" height="96"></canvas>');
      await page.addScriptTag({path:path.join(folder,'vendor/pixi-7.4.3.min.js')});
      await page.addScriptTag({path:path.join(folder,'vendor/pixi-csp-7.4.3.min.js')});
      await page.addScriptTag({path:path.join(folder,'pixi-battle.js')});
      const result=await page.evaluate(()=>{
        const canvas=document.getElementById('battle'),ctx=new Ew4Pixi.Context(canvas),gl=ctx.renderer.gl;
        const originals=['drawArrays','drawElements','texImage2D','texSubImage2D'].map(n=>gl[n]);
        const source=document.createElement('canvas');source.width=source.height=32;
        const d=source.getContext('2d');d.fillStyle='#0088ff';d.fillRect(0,0,32,32);d.fillStyle='#ffee44';d.fillRect(5,5,17,13);
        function render(enabled){
          ctx.diagnosticsEnabled=enabled;ctx.begin(128,96);ctx.fillStyle='#338855';ctx.fillRect(0,0,128,96);
          ctx.drawImage(source,7,11,58,58);ctx.drawImage(source,67,19,38,38);ctx.end();
          return canvas.toDataURL();
        }
        // Warm once so the pixel comparison measures identical retained resources.
        render(false);const off=render(false),on=render(true),frame={...ctx.frameDiagnostics};
        const restored=['drawArrays','drawElements','texImage2D','texSubImage2D'].every((n,i)=>gl[n]===originals[i]);
        render(false);const disabled=ctx.frameDiagnostics===null;
        ctx.renderer.destroy();return {samePixels:off===on,frame,restored,disabled};
      });
      for(const [label,value] of Object.entries({samePixels:result.samePixels,restored:result.restored,disabled:result.disabled,drawCalls:result.frame.drawCalls>0})){
        assert.ok(value,label+' '+folder);checks++;
      }
      await page.close();
    }
    assert.equal(errors.length,0,errors.join('\n'));
    console.log(JSON.stringify({renderSamplerChecks:checks,errors:0,browser:'Edge desktop WebGL; instrumentation equivalence only, not Android performance'}));
  }finally{await browser.close();}
})().catch(e=>{console.error(e.message);process.exitCode=1;});
