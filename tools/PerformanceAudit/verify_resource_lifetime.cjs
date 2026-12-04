'use strict';
const assert=require('node:assert/strict'),path=require('node:path'),{createRequire}=require('node:module');
const {chromium}=createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const runtime=path.resolve(process.argv[2]);
(async()=>{
  const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  try{
    const page=await browser.newPage(),errors=[];page.on('pageerror',error=>errors.push(error.message));
    await page.setContent('<!doctype html><canvas></canvas>');
    for(const name of ['vendor/pixi-7.4.3.min.js','pixi-battle.js','resource-lifetime.js'])await page.addScriptTag({path:path.join(runtime,'rewrite/Ew4.Web/wwwroot',name)});
    const result=await page.evaluate(()=>{
      let checks=0;const check=(pass,message)=>{checks++;if(!pass)throw Error(message);};
      const images=new Map(),libraries=new Map(),released=[],frames=[];
      const resources=new Ew4ResourceLifetime.SceneResources({images,libraries,budget:1024,
        release:image=>released.push(image),releaseLibrary:lib=>frames.push(lib)});
      function library(name,texture){const data={texture};libraries.set(name,data);images.set(name,texture);resources.claim(name,data,name);return data;}
      const texture={width:32,height:32};
      resources.begin();const ticket=resources.ticket();const shared=library('first',texture);library('second',texture);
      resources.drop('first');check(!released.includes(texture),'Shared atlas released while another library owns it');
      resources.drop('second');check(released.includes(texture),'Last atlas owner did not release GPU copy');
      const late={texture:{width:16,height:16}};images.set('late',late.texture);resources.reset();
      check(!resources.current(ticket),'A prior-scene load remained current');resources.discard(late,'late');check(!images.has('late'),'Late image repopulated scene cache');
      resources.begin();library('hidden',{width:32,height:32});library('visible',{width:32,height:32});
      for(let i=0;i<4;i++){resources.touch('visible');resources.endFrame();}
      check(!libraries.has('hidden')&&libraries.has('visible'),'Budget eviction removed visible atlas or retained old atlas');
      resources.reset();check(!resources.entries.size&&!libraries.size,'Scene reset retained a library');
      resources.budget=4096;resources.begin();
      const sharedAtlas={width:32,height:32};library('shared-first',sharedAtlas);library('shared-second',sharedAtlas);
      check(resources.bytes===4096&&resources.textures.size===1,'Shared atlas was charged more than once');
      for(let i=0;i<4;i++)resources.endFrame();
      check(libraries.has('shared-first')&&libraries.has('shared-second'),'Shared atlas caused unnecessary budget eviction');
      resources.drop('shared-first');check(resources.bytes===4096,'Dropping one owner undercounted the shared atlas');
      library('shared-second',{width:16,height:16});
      check(resources.bytes===1024&&resources.entries.size===1,'Replacing a library retained the previous atlas charge');
      resources.reset();check(resources.bytes===0&&resources.textures.size===0,'Scene reset retained atlas accounting');
      const canvas=document.createElement('canvas'),draw=new Ew4Pixi.Context(canvas),source=document.createElement('canvas');
      source.width=source.height=16;const cpu=source.getContext('2d');cpu.fillStyle='#f00000';cpu.fillRect(0,0,16,16);
      for(let cycle=0;cycle<25;cycle++){
        draw.begin(32,32);draw.cachedLayer('scene-'+cycle,{left:0,top:0,width:32,height:32},()=>draw.drawImage(source,0,0));
        if(cycle%2===0)draw.resetScene();
        draw.end();
        if(cycle%2)draw.resetScene();
        check(draw.sources.size===0&&draw.sourcePixels===0&&draw.pool.length===0,'Scene reset retained GPU sources or pooled scene commands');
        draw.begin(32,32);draw.drawImage(source,0,0);draw.end();
        const pixels=draw.renderer.extract.pixels();check(pixels[0]===240,'Scene reload lost the original drawing');
        draw.resetScene();
      }
      draw.renderer.destroy(true);
      return {checks,sceneCycles:25,finalLibraries:resources.entries.size};
    });
    assert.equal(errors.length,0,JSON.stringify(errors));console.log(JSON.stringify({...result,errors:0}));
  }finally{await browser.close();}
})().catch(error=>{console.error(error.message);process.exitCode=1;});
