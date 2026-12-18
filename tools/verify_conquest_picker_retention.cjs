'use strict';
// Focused renderer contract test. Uses the installed full-size preview, without starting a battle.
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const source=process.argv[2],before=process.argv[3],base=process.argv[4]||'http://127.0.0.1:56180';
const point=(cell,width)=>({x:cell%width*64+(Math.floor(cell/width)%2)*32,y:Math.floor(cell/width)*54-18});
function harness(file,state,map){
  let now=1000,requests=0,chosen=[],loads=[],prewarms=0;
  const timers=new Map();let nextTimer=1;
  const copies=[],strokes=[];
  const canvas=()=>{const c={clientWidth:1280,clientHeight:720,width:1280,height:720,events:{},addEventListener(name,handler){this.events[name]=handler;}};
    c.getBoundingClientRect=()=>({left:0,top:0,width:c.clientWidth*(c.cssScale||1),height:c.clientHeight*(c.cssScale||1)});
    let m=[1,0,0,1,0,0],path=[],stack=[];
    const ctx={canvas:c,drawImage:(...args)=>copies.push({target:c,args}),
      setTransform:(...value)=>{m=value;},save:()=>stack.push([...m]),restore:()=>{m=stack.pop()||m;},
      translate:(x,y)=>{m[4]+=x*m[0];m[5]+=y*m[3];},scale:(x,y)=>{m[0]*=x;m[3]*=y;},
      beginPath:()=>{path=[];},moveTo:(x,y)=>path.push([x*m[0]+m[4],y*m[3]+m[5]]),lineTo:(x,y)=>path.push([x*m[0]+m[4],y*m[3]+m[5]]),
      stroke:()=>strokes.push({target:c,m:[...m],points:path,color:ctx.strokeStyle,width:ctx.lineWidth*m[0]})};
    const context=new Proxy(ctx,{get:(o,k)=>k in o?o[k]:()=>{}});c.getContext=()=>context;return c;};
  class Renderer{constructor(api){this.api=api;this.cityLabels=new Map();this.visibleCells=[];this.calls=0;this.labelFrames=0;}
    frame(scene){this.calls++;assert.equal(scene.showCityLabels,false,'city names excluded from map bitmap');}
    cityLabelLayer(scene){this.labelFrames++;this.lastLabelScene=scene;}
    releaseScene(){this.cityLabels.clear();}async prewarm(){prewarms++;}}
  const context={console,performance:{now:()=>now},devicePixelRatio:2,document:{createElement:canvas},
    setTimeout:f=>{const id=nextTimer++;timers.set(id,f);return id;},clearTimeout:id=>timers.delete(id),
    Ew4OriginalUI:{revision:1},Ew4Battlefield:{Renderer,point,flagFrame:t=>1+Math.floor(t/150)%4,
      neighbor:()=>-1,cameraBounds:()=>({left:-32,top:-54,width:state.width*64+64,height:state.height*54+72})}};
  vm.createContext(context);vm.runInContext(fs.readFileSync(file,'utf8'),context);
  const api={render:{manifest:{maps:{[state.map]:map}},imageRevision:1,sprite(){}},
    requestFrame:()=>requests++,choose:id=>chosen.push(id),loadImage:async f=>loads.push(f)};
  const picker=new context.Ew4ConquestPicker.Picker(canvas(),api);
  return {picker,api,context,chosen,loads,timers,copies,strokes,setNow:v=>now=v,prewarms:()=>prewarms};
}
(async()=>{
  const response=await fetch(base+'/api/conquest-preview',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({scenario:'conquest16'})});
  const body=await response.json();assert.ok(body.ok,JSON.stringify(body).slice(0,180));const state=body.data;
  const manifest=await (await fetch(base+'/content/manifest.json')).json(),map=manifest.maps[state.map];
  assert.ok(state.cells.length>=20000);assert.ok(state.factions.filter(f=>f.playable).length>=50);
  const old=before&&fs.existsSync(before)?harness(before,state,map):null,h=harness(source,state,map),p=h.picker;
  if(old)await old.picker.open(state);await p.open(state);
  for(let i=0;i<60;i++){old?.picker.frame(i*16.67);p.frame(i*16.67);}
  if(old){assert.equal(old.picker.renderer.calls,60);assert.equal(old.prewarms(),1);}assert.equal(p.renderer.calls,1);
  assert.equal(h.prewarms(),0);
  const idleBuilds=p.renderer.calls;
  p.cameraChanged();p.view.x+=12/p.view.zoom;p.frame(1100);assert.equal(p.renderer.calls,idleBuilds,'active pan within margin');
  p.zoom(1.05);p.frame(1200);assert.equal(p.renderer.calls,idleBuilds,'zoom resamples retained scene');
  h.setNow(1400);p.frame(1400);assert.equal(p.renderer.calls,idleBuilds+1,'settled zoom restores density');
  const invalidate=(change,label)=>{const n=p.renderer.calls;change();p.frame(1500);assert.equal(p.renderer.calls,n+1,label);};
  invalidate(()=>h.api.render.imageRevision++,'async image arrival');
  invalidate(()=>h.context.Ew4OriginalUI.revision++,'font arrival');
  for(const update of [()=>p.renderer.cityLabels.set('new',{}),()=>p.renderer.api.requestFrame(),()=>h.api.render.cityLanguage='cn']){
    const terrain=p.renderer.calls,labels=p.renderer.labelFrames;update();p.frame(1500);
    assert.equal(p.renderer.calls,terrain,'city-label changes do not rebuild terrain');assert.ok(p.renderer.labelFrames>labels,'city-label changes redraw the text layer');
  }
  const beforeSelection=p.renderer.calls;p.select(state.factions.find(f=>f.playable).id);p.frame(1500);
  assert.equal(p.renderer.calls,beforeSelection,'selecting a faction does not rebuild terrain');
  assert.ok(h.strokes.every(s=>s.target===p.canvas),'yellow border never baked into retained maps');
  invalidate(()=>{p.canvas.clientWidth=1000;},'resize');
  p.view.zoom=.5;p.view.x=p.bounds.left+p.bounds.width/2;p.view.y=p.bounds.top+p.bounds.height/2;p.clamp();p.frame(1600);
  invalidate(()=>{p.view.x+=p.width/p.view.zoom;p.clamp();},'outside retained margin');
  // A scene first built during a gesture must be refreshed on release, even at the same zoom.
  p.cameraChanged();p.view.x-=p.width/p.view.zoom;p.clamp();p.frame(1700);
  const activeBuilds=p.renderer.calls;h.setNow(1900);p.frame(1900);
  assert.equal(p.renderer.calls,activeBuilds+1,'gesture-built scene settles');
  // Logical menu scaling and fractional DPR must not lower the final raster
  // density or resample the settled scene a second time.
  p.canvas.clientWidth=568;p.canvas.clientHeight=440;p.canvas.cssScale=1192/568;h.context.devicePixelRatio=1.25;
  p.frame(1950);const density=1.25*1192/568;
  assert.equal(p.canvas.width,Math.round(1192*1.25));assert.equal(p.canvas.height,Math.round(440*density));
  let copy=h.copies.filter(c=>c.target===p.canvas).at(-1).args;
  assert.equal(copy[3],copy[0].width,'native-width settled copy');assert.equal(copy[4],copy[0].height,'native-height settled copy');
  assert.ok(Number.isInteger(copy[1])&&Number.isInteger(copy[2]),'device-pixel aligned copy');
  const n=p.renderer.calls;p.cameraChanged();p.view.x+=.37/p.view.zoom;p.frame(1960);assert.equal(p.renderer.calls,n,'fractional pan reuses while active');
  h.setNow(2300);p.frame(1970);assert.equal(p.renderer.calls,n+1,'fractional pan rerasterizes on release');
  for(const [width,height,dpr,scale] of [[568,320,3,2],[2560,1440,2,1]]){
    p.canvas.clientWidth=width;p.canvas.clientHeight=height;p.canvas.cssScale=scale;h.context.devicePixelRatio=dpr;p.frame(1980);
    assert.equal(p.canvas.width,Math.round(width*scale*dpr));assert.equal(p.canvas.height,Math.round(height*scale*dpr));
    copy=h.copies.filter(c=>c.target===p.canvas).at(-1).args;assert.equal(copy[3],copy[0].width);assert.equal(copy[4],copy[0].height);
  }
  const playable=state.factions.filter(f=>f.playable&&f.center!=null);
  for(const f of playable){const q=point(f.center,state.width);p.view={x:q.x,y:q.y,zoom:.5};p.frame(2000);p.pick({x:p.width/2,y:p.height/2});assert.equal(h.chosen.at(-1),f.id);}
  // Test actual owned hex selection away from flags as well.
  for(const f of playable){const cell=state.cells.findIndex(c=>c.owner===f.id&&c.active&&!c.sea);if(cell<0)continue;
    const q=point(cell,state.width);p.markers=[];p.view={x:q.x,y:q.y,zoom:.5};p.pick({x:p.width/2,y:p.height/2});assert.equal(h.chosen.at(-1),f.id);}
  const cancel=harness(source,state,map);let resolve;
  // One shared promise keeps cancellation deterministic for every requested image.
  const waiting=new Promise(r=>resolve=r);cancel.api.loadImage=()=>waiting;
  const opening=cancel.picker.open(state);cancel.picker.close();resolve();await opening;assert.equal(cancel.picker.enabled,false);
  p.close();assert.equal(p.sceneCanvas,null);assert.equal(h.timers.size,0);
  const motion=harness(source,state,map),mp=motion.picker;await mp.open(state);mp.frame(1000);
  const chosen=state.factions.filter(f=>f.playable&&f.center!=null).sort((a,b)=>{
    const p=point(a.center,state.width),q=point(b.center,state.width);return Math.hypot(p.x-mp.view.x,p.y-mp.view.y)-Math.hypot(q.x-mp.view.x,q.y-mp.view.y);
  })[0];mp.select(chosen.id);mp.frame(1010);const selectionEdges=mp.selectionEdges;
  assert.ok(motion.strokes.at(-1).points.length>0,'selected border is visible immediately');
  const startCalls=mp.renderer.calls,startZoom=mp.view.zoom;let betweenNotches=0,lastZoom=startZoom;
  for(let i=0;i<180;i++){
    const now=1100+i*16;motion.setNow(now);
    if(i%10===0)mp.canvas.events.wheel({deltaY:i<90?-70:70,clientX:640,clientY:360,preventDefault(){}});
    // Async asset and label arrival must not force full redraws during input.
    if(i%13===0){motion.api.render.imageRevision++;mp.renderer.api.requestFrame();}
    const labels=mp.renderer.labelFrames;
    mp.frame(now);if(i%10!==0&&Math.abs(mp.view.zoom-lastZoom)>1e-6)betweenNotches++;lastZoom=mp.view.zoom;
    assert.ok(mp.renderer.labelFrames>labels,'city text follows every camera frame');
    assert.equal(mp.renderer.lastLabelScene.zoom,mp.view.zoom,'text uses current camera zoom');
    assert.equal(mp.renderer.calls,startCalls,'no full scene render during continuous wheel input');
    const border=motion.strokes.at(-1),ratio=motion.context.devicePixelRatio;
    assert.equal(border.target,mp.canvas,'border drawn directly on current screen');
    assert.ok(Math.abs(border.m[0]-ratio*mp.view.zoom)<1e-9&&Math.abs(border.m[4]-ratio*(mp.width/2-mp.view.x*mp.view.zoom))<1e-8&&Math.abs(border.m[5]-ratio*(mp.height/2-mp.view.y*mp.view.zoom))<1e-8,'border uses the current camera in the same frame');
    assert.ok(Math.abs(border.width-2*ratio)<1e-8,'border width stays constant');assert.equal(mp.selectionEdges,selectionEdges,'border geometry reused');
    const composite=motion.copies.filter(c=>c.target===mp.canvas).at(-1).args;
    assert.ok(composite[1]<=1&&composite[2]<=1&&composite[1]+composite[3]>=mp.canvas.width-1&&composite[2]+composite[4]>=mp.canvas.height-1,'gesture bitmap covers viewport');
  }
  assert.ok(betweenNotches>100,'zoom advances between wheel notches');
  for(let i=0;i<70;i++){const now=4000+i*16;motion.setNow(now);mp.frame(now);}
  assert.equal(mp.zoomTarget,null);assert.equal(mp.renderer.calls,startCalls+1,'one sharp redraw after wheel settles');
  // Zoom back out from a detailed scene, then pan to opposite map edges.
  mp.zoom(4);motion.setNow(6000);mp.frame(6000);const beforePan=mp.renderer.calls;
  mp.pointers.set(1,{});mp.view.x=mp.bounds.left;mp.view.y=mp.bounds.top;mp.clamp();mp.frame(6016);
  mp.view.x=mp.bounds.left+mp.bounds.width;mp.view.y=mp.bounds.top+mp.bounds.height;mp.clamp();mp.frame(6032);
  assert.equal(mp.renderer.calls,beforePan,'whole-map fallback avoids renders across map');
  mp.pointers.clear();mp.close();assert.equal(mp.overview,null);assert.equal(mp.selectionEdges,null);
  // Exercise the actual shared city-label implementation as well as the
  // picker integration above. Text must keep its battle screen size while
  // anchors move continuously, including the first frame after release.
  const actual=vm.createContext({Ew4OriginalUI:{revision:1},setTimeout(){return 1;},clearTimeout(){},document:{hidden:false}});
  vm.runInContext(fs.readFileSync(source.replace(/conquest-picker\.js$/,'battlefield.js'),'utf8'),actual);
  const proto=actual.Ew4Battlefield.Renderer.prototype,real=Object.create(proto);
  Object.assign(real,{state,map,cityLabels:new Map(),api:{cameraActive:false,cityLanguage:'cn',cityLabelSize:()=>({width:48,height:18}),
    cityLabel:(name,cell,density)=>({firstElementChild:{width:96*density,height:36*density}})}});
  real.namedSites=state.cells.flatMap((site,cell)=>site.active&&site.name?[{cell,p:actual.Ew4Battlefield.point(cell,state.width)}]:[]);
  const rect=actual.Ew4Battlefield.cameraBounds(state,map),widths=new Map();let glyphDraws=0,currentZoom=.08;
  const draw={getTransform:()=>({a:2*currentZoom}),drawImage:(label,x,y,w)=>{const pixels=w*currentZoom;
    if(widths.has(label))assert.ok(Math.abs(widths.get(label)-pixels)<1e-8,'battle city text size is continuous');else widths.set(label,pixels);glyphDraws++;}};
  for(let i=0;i<121;i++){currentZoom=.08+i*.004;real.api.cameraActive=i>0&&i<120;
    real.cityLabelLayer({draw,zoom:currentZoom,detailScale:1,visibleRect:rect});}
  assert.ok(glyphDraws>1000&&widths.size>20,'actual city-label rendering exercised');
  // The immutable preview cache must survive reopen and invalidate on content/scenario changes.
  const app=fs.readFileSync(source.replace(/conquest-picker\.js$/,'app.js'),'utf8');
  const helper=app.slice(app.indexOf('let conquestPreviewCache;'),app.indexOf('const turnUi='));let calls=0;
  const cache=vm.createContext({manifest:{},rpc:async()=>{calls++;return {calls};}});vm.runInContext(helper,cache);
  await vm.runInContext("loadConquestPreview('a')",cache);await vm.runInContext("loadConquestPreview('a')",cache);assert.equal(calls,1);
  cache.manifest={};await vm.runInContext("loadConquestPreview('a')",cache);assert.equal(calls,2);
  await vm.runInContext("loadConquestPreview('b')",cache);assert.equal(calls,3);
  console.log(JSON.stringify({cells:state.cells.length,factions:state.factions.length,playable:playable.length,
    idleFrames:60,beforeFullSceneCalls:old?.picker.renderer.calls??null,afterFullSceneCalls:idleBuilds,
    initialTiles:h.loads.filter(f=>map.tiles.some(t=>t.file===f)).length,totalTiles:map.tiles.length,
    gestureAndInvalidation:'passed',displayDensityAndPixelAlignedCopies:'passed',continuousWheel:{frames:180,fullSceneRenders:0,intermediateZoomFrames:betweenNotches,settledSceneRenders:1},selectionBorder:{currentCameraFrames:180,bakedIntoTerrain:false,constantWidth:true,geometryReused:true},cityText:{sharedBattleRenderer:true,zoomFrames:121,screenSizeContinuous:true,glyphDraws},selection:'all playable flags and owned hexes passed',cancellation:'passed',previewCache:'passed'}));
})().catch(e=>{console.error(e.message);process.exitCode=1;});
