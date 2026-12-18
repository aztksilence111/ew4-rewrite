'use strict';
(function(root) {
  const corners = [[0,-36],[32,-18],[32,18],[0,36],[-32,18],[-32,-18]];
  function spritePixelRatio(sprite, fallback=1) {
    const value=Number(sprite?.pixelRatio);
    return Number.isFinite(value)&&value>0?value:fallback;
  }
  const spriteLevels=new WeakMap();
  function spriteSample(texture,sprite,ratio,draw,scale=1) {
    const original=[texture,sprite.x,sprite.y,sprite.w,sprite.h];
    if(ratio<=2||typeof document==='undefined'||!draw.getTransform)return original;
    const m=draw.getTransform(),density=Math.max(Math.hypot(m.a,m.b),Math.hypot(m.c,m.d))*Math.abs(scale);
    if(!(density>0))return original;
    const level=Math.min(6,Math.max(0,Math.floor(Math.log2(ratio/density))));
    if(!level)return original;
    let entries=spriteLevels.get(texture);
    if(!entries){entries=new Map();spriteLevels.set(texture,entries);}
    const key=[sprite.x,sprite.y,sprite.w,sprite.h].join(',');
    let levels=entries.get(key);
    if(!levels){levels=[original];entries.set(key,levels);}
    // Crop before reducing so adjacent atlas entries cannot bleed into a mip.
    for(let i=levels.length;i<=level;i++){
      const prior=levels[i-1],canvas=document.createElement('canvas');
      canvas.width=Math.max(1,Math.ceil(prior[3]/2));canvas.height=Math.max(1,Math.ceil(prior[4]/2));
      const context=canvas.getContext('2d');context.imageSmoothingEnabled=true;context.imageSmoothingQuality='high';
      context.drawImage(...prior,0,0,canvas.width,canvas.height);
      levels.push([canvas,0,0,canvas.width,canvas.height]);
    }
    return levels[level];
  }
  function point(cell, width) {
    const row = Math.floor(cell / width);
    // Native cell rectangles start one row above the grid; their centre is at -18.
    return {x:(cell % width)*64+(row % 2)*32, y:row*54-18};
  }
  function neighbor(cell, direction, width, height) {
    const row=Math.floor(cell/width), col=cell%width, odd=row%2;
    const [x,y]=[[col+1,row],[col+odd,row+1],[col+odd-1,row+1],[col-1,row],[col+odd-1,row-1],[col+odd,row-1]][direction];
    return x>=0&&x<width&&y>=0&&y<height?y*width+x:-1;
  }
  function unitPoint(state,unit,position){
    const p=position||point(unit.cell,state.width);
    return state.unitLayers&&unit.layer==='air'?{...p,x:p.x+18,y:p.y-24}:p;
  }
  function attackFacing(state,unit,target){
    // Match SplashCombat.FacesRight, including the vertical tie; visual layer offsets do not change combat geometry.
    const from=point(unit.cell,state.width),to=point(target.cell,state.width);
    return from.x<to.x||from.x===to.x&&from.y>=to.y?1:-1;
  }
  function interactionPoint(state,unit,position){
    const p=unitPoint(state,unit,position);
    return state.unitLayers&&unit.layer==='air'?{...p,y:p.y-20}:p;
  }
  function movementPoint(state,unit,cell){return interactionPoint(state,{cell,layer:unit?.layer});}
  function hitAirUnit(state,p,markers){
    if(!state.unitLayers)return null;
    let hit=null,best=Infinity;
    for(const marker of markers||[]){const u=marker.unit;if(u.layer!=='air')continue;
      const q=interactionPoint(state,u),distance=((p.x-q.x)/32)**2+((p.y-q.y)/15)**2;
      if(distance<=1&&distance<best){best=distance;hit=u;}
    }
    return hit;
  }
  function cameraBounds(state, texture) {
    const scenario=state.cameraBounds||{left:0,top:0,width:texture.width,height:texture.height};
    if(!texture.cameraBounds)return {...scenario};
    const limit=texture.cameraBounds,left=Math.max(scenario.left,limit.left),top=Math.max(scenario.top,limit.top);
    return {left,top,width:Math.min(scenario.left+scenario.width,limit.left+limit.width)-left,
      height:Math.min(scenario.top+scenario.height,limit.top+limit.height)-top};
  }
  function hex(draw,x,y) {
    draw.beginPath();corners.forEach(([dx,dy],i)=>i?draw.lineTo(x+dx,y+dy):draw.moveTo(x+dx,y+dy));draw.closePath();
  }
  function textPath(points) {
    if(!Array.isArray(points)||points.length<3||points.length>65||points.length%2!==1||
      points.some(p=>!Array.isArray(p)||p.length!==2||!p.every(Number.isFinite)))return null;
    const samples=[{distance:0,x:points[0][0],y:points[0][1]}];
    for(let i=0;i<points.length-2;i+=2){const [a,b,c]=points.slice(i,i+3);
      for(let step=1;step<=64;step++){const t=step/64,x=(1-t)**2*a[0]+2*(1-t)*t*b[0]+t*t*c[0],y=(1-t)**2*a[1]+2*(1-t)*t*b[1]+t*t*c[1],last=samples[samples.length-1];
        samples.push({distance:last.distance+Math.hypot(x-last.x,y-last.y),x,y});
      }
    }
    const length=samples[samples.length-1].distance;if(!(length>0))return null;
    return {length,samples,at(distance){
      let low=1,high=samples.length-1;while(low<high){const mid=(low+high)>>1;if(samples[mid].distance<distance)low=mid+1;else high=mid;}
      const a=samples[low-1],b=samples[low],t=b.distance>a.distance?Math.max(0,Math.min(1,(distance-a.distance)/(b.distance-a.distance))):0;
      return {x:a.x+(b.x-a.x)*t,y:a.y+(b.y-a.y)*t,angle:Math.atan2(b.y-a.y,b.x-a.x)};
    }};
  }
  function pathLettering(lib,label,path) {
    const sea=!!label.sea,regional=label.geographicStyle==='regional',family=sea?'s_s_c':regional?'l_b':'l_s',height=Number(label.size);
    const base=height/Math.max(...[...'abcdefghijklmnopqrstuvwxyz'].map(c=>Number(lib.sprites.get(family+'_'+c+'.png').h)));
    const text=sea&&regional?label.text.toLowerCase().replace(/\b\w/g,c=>c.toUpperCase()).replace(/ Of /g,' of '):label.text;
    const letters=[];let cursor=0;
    for(const char of text){if(char===' '){cursor+=height*.48;continue;}
      let name=(sea&&regional&&char===char.toLowerCase()?'s_s_l':family)+'_'+char.toLowerCase(),scale=base;
      if(sea&&regional&&char==='o'){name='s_s_c_o';scale*=Number(lib.sprites.get('s_s_l_o.png').h)/Number(lib.sprites.get('s_s_c_o.png').h);}
      else if(sea&&regional&&char==='f')scale*=.5;
      const item=lib.byName.get(name),sprite=lib.sprites.get(name+'.png');if(!item||!sprite)return [];
      letters.push({item,cursor,scale,width:Number(sprite.w)*scale,height:Number(sprite.h)*scale});cursor+=Number(sprite.w)*scale;
    }
    const target=Number(label.pathChordLength)||path.length,fit=regional&&cursor>target?target/cursor:1,spacing=letters.length>1?Math.max(0,(target-cursor)/(letters.length-1)):0;
    return letters.map((letter,i)=>{const w=letter.width*fit,p=path.at(((letter.cursor+i*spacing)*fit+w/2)/Math.max(target,cursor*fit)*path.length);
      return {...letter,scale:letter.scale*fit,width:w,height:letter.height*fit,...p};});
  }
  function mapLabelBounds(label) {
    const path=textPath(label.textPath);
    if(path){const pad=Number(label.size)*.85+8,x=path.samples.map(p=>p.x+Number(label.tx)),y=path.samples.map(p=>p.y+Number(label.ty));
      const bounds={left:Math.min(...x)-pad,top:Math.min(...y)-pad,right:Math.max(...x)+pad,bottom:Math.max(...y)+pad};
      const radius=Number(label.characterSizeZh||label.size)*.85+8;
      for(const p of label.characterPositionsZh||[]){if(!Number.isFinite(p.x)||!Number.isFinite(p.y))continue;
        const px=Number(label.tx)+p.x,py=Number(label.ty)+p.y;
        bounds.left=Math.min(bounds.left,px-radius);bounds.top=Math.min(bounds.top,py-radius);
        bounds.right=Math.max(bounds.right,px+radius);bounds.bottom=Math.max(bounds.bottom,py+radius);}
      return bounds;}
    return paddedBounds(Number(label.tx),Number(label.ty),Math.max(Number(label.width),Number(label.height)));
  }
  function advanceMotions(motions,time){
    for(const motion of motions.values()){
      if(motion.pending){motion.started=time;motion.pending=false;}
      // Original JNI updates cap dt at 50 ms. Preserve the path through a
      // long frame instead of skipping its beginning or teleporting ahead.
      else if(motion.frameTime!=null)motion.started+=Math.max(0,time-motion.frameTime-50);
      motion.frameTime=time;
    }
  }
  const movementCurves=new WeakMap();
  function movementCurve(motion,width){
    let curve=movementCurves.get(motion);
    if(curve?.path===motion.path&&curve.width===width)return curve;
    const points=motion.path.map(cell=>point(cell,width)),samples=[];
    // Monotone tangents stay inside the neighboring cells' coordinate bounds.
    // Arc-length lookup keeps corners smooth without slowing at every hex centre.
    const slope=(a,b)=>a*b>0?2*a*b/(a+b):0;
    const tangents=points.map((p,i)=>({
      x:i===0?points[1].x-p.x:i===points.length-1?p.x-points[i-1].x:slope(p.x-points[i-1].x,points[i+1].x-p.x),
      y:i===0?points[1].y-p.y:i===points.length-1?p.y-points[i-1].y:slope(p.y-points[i-1].y,points[i+1].y-p.y)
    }));
    let distance=0;
    for(let i=0;i<points.length-1;i++)for(let j=i?1:0;j<=16;j++){
      const t=j/16,a=points[i],b=points[i+1],m=tangents[i],n=tangents[i+1];
      const h=t*t*(3-2*t),u=t*(1-t)*(1-t),v=t*t*(t-1);
      const x=a.x+(b.x-a.x)*h+m.x*u+n.x*v,y=a.y+(b.y-a.y)*h+m.y*u+n.y*v;
      const prior=samples[samples.length-1];if(prior)distance+=Math.hypot(x-prior.x,y-prior.y);
      samples.push({x,y,distance,progress:i+t});
    }
    const dx=points[points.length-1].x-points[0].x;
    const vertical=points.length>2&&points.every((p,i)=>!i||Math.sign(p.y-points[i-1].y)===Math.sign(points[points.length-1].y-points[0].y))
      &&Math.abs(dx)<=32&&points.every(p=>Math.abs(p.x-points[0].x)<=32);
    curve={path:motion.path,width,samples,distance,vertical,facing:dx?Math.sign(dx):points[1].x<points[0].x?-1:1};
    movementCurves.set(motion,curve);return curve;
  }
  function pose(motion,width,time) {
    const last=motion.path.length-1;
    if(last<1)return {...point(motion.path[0],width),facing:1,cell:motion.path[0],moving:false};
    const progress=motion.pending?0:Math.max(0,Math.min(last,(time-motion.started)/motion.stepMs));
    const curve=movementCurve(motion,width),distance=curve.distance*progress/last,samples=curve.samples;
    let low=1,high=samples.length-1;
    while(low<high){const mid=(low+high)>>1;if(samples[mid].distance<distance)low=mid+1;else high=mid;}
    const a=samples[low-1],b=samples[low],fraction=b.distance>a.distance?(distance-a.distance)/(b.distance-a.distance):0;
    const pathProgress=a.progress+(b.progress-a.progress)*fraction;
    return {x:a.x+(b.x-a.x)*fraction,y:a.y+(b.y-a.y)*fraction,
      facing:curve.vertical?curve.facing:b.x<a.x?-1:1,cell:motion.path[Math.round(pathProgress)],moving:progress<last};
  }
  function badgeAlpha(unit,state,time) {
    if(unit.owner!==state.playerFaction || state.activeFaction!==state.playerFaction || state.phase!=='Active'
      || !(unit.canMove || unit.canAttack))return 1;
    // Shared phase, independent of selection: only available friendly unit badges pulse.
    return .25+.75*(1+Math.cos(time*Math.PI*2/1200))/2;
  }
  function selectionHostile(state,cell,unitId){
    const owner=(unitId?state.units.find(u=>u.id===unitId&&u.cell===cell):state.units.find(u=>u.cell===cell))?.owner||state.cells[cell]?.owner;
    const player=state.factions.find(f=>f.id===state.playerFaction),target=state.factions.find(f=>f.id===owner);
    return !!(player&&target&&(target.relation?target.relation!=='allied':player.camp!==target.camp));
  }
  function badgeColor(state,owner){
    const player=state.factions.find(f=>f.id===state.playerFaction),target=state.factions.find(f=>f.id===owner);
    return target?.relation?({allied:'blue',neutral:'black',hostile:'red'}[target.relation]):target?.neutral?'black':target&&player&&target.camp===player.camp?'blue':'red';
  }
  // Native JNI advances 1.15 simulation seconds per wall second; only AI speeds 4/5 add a multiplier.
  function recruitSpeed(setting=1,ai=false){return 1.15*(ai&&setting>=4?(setting-1)*.5:1);}
  function recruitDuration(speed=1.15){return 60/320*1000/speed;}
  function flagFrame(time){return Math.floor(time/100)%4+1;}
  function flagAnimated(unit,state){
    // Original 50900 -> 4fb38: movement first, then the unspent attack/target flag.
    return unit.owner===state.playerFaction&&((unit.remainingMovement>0&&unit.morale!==-3)||
      !(unit.constructionTurns>0)&&!unit.acted&&!!unit.canAttack);
  }
  function healthColor(health,maximum){
    const hp=Math.max(0,Math.min(maximum,health));
    if(!(maximum>0))return '#ff0000';
    // Original 60958/60b68 use packed ABGR and truncate each integer division.
    const upper=hp*2>maximum;
    const red=upper?255-Math.trunc((hp*2-maximum)*255/maximum):255;
    const green=upper?255:255-Math.trunc((maximum-hp*2)*255/maximum);
    const blue=upper?128-(red>>1):0;
    return '#'+[red,green,blue].map(v=>v.toString(16).padStart(2,'0')).join('');
  }
  function flagPosition(p){return {x:p.x-27,y:p.y-45};}
  function moraleSprite(morale){return ({'-3':'morale_down3.png','-2':'morale_down2.png','-1':'morale_down1.png','1':'morale_up.png'})[morale]||null;}
  function objectiveMarker(site,unit){return site?.objectiveMarker||(site?.objective?1:0)||unit?.objectiveMarker||(unit?.objective?1:0);}
  function recruitOffset(elapsed,speed=1.15){const t=Math.max(0,Math.min(1,elapsed/recruitDuration(speed)));return t>=1?0:-60*(1-t);}
  function advanceTutorialArrow(motion,seconds){
    // Preserve native float32 rounding at the turning points.
    let offset=Math.fround(motion.offset+motion.speed*Math.fround(seconds)),speed=motion.speed;
    if(offset < -20){offset=-20;speed=-speed;}
    else if(offset > 0){offset=0;speed=-speed;}
    return {offset,speed};
  }
  function terrainRows(site) {
    if(site.geographyName)return [{icon:null,text:site.geographyName,geography:true}];
    const info=site.tileInfo;if(!info)return [];
    const rows=[];
    for(const [kind,value] of Object.entries(info.income||{}))if(value>0)rows.push({icon:'marker_'+kind+'.png',text:'+'+value});
    if(info.defense>0)rows.push({icon:'marker_dfs_all.png',text:'-'+info.defense+'%',defense:true});
    else for(const category of ['infantry','cavalry','artillery']){
      const value=info.penalties?.[category];if(value>0)rows.push({icon:'marker_dfs_'+category+'.png',text:'-'+value+'%',defense:true});
    }
    return rows;
  }
  function animationBounds(lib,item,tick=0,depth=0) {
    if(!item||depth>20)return null;
    if(item.kind){const s=lib.sprites.get(item.name+'.png');return s?{left:item.pivot[0],top:item.pivot[1],right:item.pivot[0]+Number(s.w),bottom:item.pivot[1]+Number(s.h)}:null;}
    const frame=Math.floor(tick)%item.duration,points=[];
    for(const layer of item.layers){let entry=layer[0];for(const candidate of layer){if(candidate.key<=frame)entry=candidate;else break;}
      for(const [elementId,childId] of entry.indices){const e=lib.elements[elementId],child=lib.items[childId];
        const local=e.playback_mode===2?e.start_frame:e.playback_mode===1?Math.min(e.start_frame+frame-entry.key,(child?.duration||1)-1):e.start_frame+frame-entry.key;
        const b=animationBounds(lib,child,local,depth+1);if(!b)continue;const [a,c,d,f,x,y]=e.transform;
        for(const [px,py] of [[b.left,b.top],[b.right,b.top],[b.right,b.bottom],[b.left,b.bottom]])points.push([a*px+d*py+x,c*px+f*py+y]);
      }
    }
    return points.length?{left:Math.min(...points.map(p=>p[0])),top:Math.min(...points.map(p=>p[1])),right:Math.max(...points.map(p=>p[0])),bottom:Math.max(...points.map(p=>p[1]))}:null;
  }
  class SpatialIndex {
    constructor(items,bounds){
      this.bins=new Map();this.large=[];
      items.forEach((item,order)=>{
        const b=bounds(item),entry={item,order};
        if((Math.floor(b.bottom/512)-Math.floor(b.top/512)+1)*(Math.floor(b.right/512)-Math.floor(b.left/512)+1)>256){this.large.push(entry);return;}
        for(let y=Math.floor(b.top/512);y<=Math.floor(b.bottom/512);y++)for(let x=Math.floor(b.left/512);x<=Math.floor(b.right/512);x++){
          const key=x+':'+y;if(!this.bins.has(key))this.bins.set(key,[]);this.bins.get(key).push(entry);
        }
      });
    }
    query(rect){
      const found=new Set(this.large);
      for(let y=Math.floor(rect.top/512);y<=Math.floor((rect.top+rect.height)/512);y++)for(let x=Math.floor(rect.left/512);x<=Math.floor((rect.left+rect.width)/512);x++)
        for(const entry of this.bins.get(x+':'+y)||[])found.add(entry);
      return [...found].sort((a,b)=>a.order-b.order).map(entry=>entry.item);
    }
  }
  function paddedBounds(x,y,padding){return {left:x-padding,top:y-padding,right:x+padding,bottom:y+padding};}
  class Renderer {
    constructor(api) {this.api=api;this.surface=new Ew4MapSurface.Surface();this.chunks=new Map();this.chunkPixels=0;this.cityLabels=new Map();this.mapLabels=new Map();this.healthArcs=new Map();this.unitFrames=new Map();this.unitFramePixels=0;this.unitLibraryIds=new WeakMap();this.nextLibraryId=1;this.resetMotions();}
    invalidateGround(){for(const c of this.chunks.values())this.gpuDraw?.release?.(c.canvas);this.chunks.clear();this.chunkPixels=0;this.staticKey=null;this.groundSignature=(this.groundSignature||0)+1;}
    invalidateTerritory(cells){
      const {width,height}=this.state;
      this.territoryRevisions??=new Map();
      this.territoryDirty??=new Set();
      const revision=this.territoryRevision=(this.territoryRevision||0)+1;
      const mark=cell=>{this.territoryDirty.add(cell);this.territoryRevisions.set(cell,revision);};
      for(const cell of cells){
        mark(cell);
        for(let direction=0;direction<6;direction++){
          const adjacent=neighbor(cell,direction,width,height);
          if(adjacent>=0)mark(adjacent);
        }
      }
    }
    indexMap(map){
      if(this.indexedMap===map)return;
      this.indexedMap=map;
      this.mapLabels.clear();
      this.overlayIndex=new SpatialIndex(map.overlays,o=>paddedBounds(o.x,o.y,120));
      this.tileIndex=new SpatialIndex(map.tiles,t=>paddedBounds(t.x+t.width/2,t.y+t.height/2,Math.max(t.width,t.height)));
      this.waterTileIndex=new SpatialIndex(map.detailTiles||[],t=>({left:t.x,top:t.y,right:t.x+t.width,bottom:t.y+t.height}));
      this.labelIndex=new SpatialIndex(map.labels||[],mapLabelBounds);
    }
    resetMotions(){this.unitMotions=new Map();this.motionSelection=null;this.moraleTransitions=new Map();}
    releaseLibrary(library){
      for(const [key,frame] of this.unitFrames)if(frame.lib===library){
        if(frame.canvas)this.gpuDraw?.release?.(frame.canvas);
        this.unitFramePixels-=frame.pixels||0;this.unitFrames.delete(key);
      }
    }
    releaseScene(){
      this.sceneGeneration=(this.sceneGeneration||0)+1;
      for(const timer of ['warmTimer','markerWarmTimer','groundDetailTimer']){clearTimeout(this[timer]);this[timer]=0;}
      this.markerWarmQueue=[];this.markerWarmState=null;
      this.libraryRequests?.clear();this.failedLibraries?.clear();
      this.invalidateGround();
      for(const key of ['cityLabels','mapLabels','healthArcs','unitFrames','districtCanvases','ownedTerrainSprites','farBadges','constructionLabels']){
        const cache=this[key];if(!cache)continue;
        for(const value of cache.values()){const source=value?.canvas??value;if(source)this.gpuDraw?.release?.(source);}
        cache.clear();
      }
      this.unitFramePixels=0;this.farBadgePixels=0;this.unitLibraryIds=new WeakMap();
      this.preparedState=this.groundState=this.state=this.preparedMap=this.map=this.surfaceMap=null;
      this.surface=new Ew4MapSurface.Surface();this.cityLayout=this.unitIndex=null;
      this.pendingCityLabels?.clear();this.pendingGroundImages?.clear();this.resetMotions();
      this.factions=this.stationed=this.unitById=this.unitIds=this.unitOrder=null;
      this.orderedUnits=[];this.visibleUnits=[];this.visibleCells=[];this.namedSites=[];
      this.selected=this.selection=this.pendingSelection=this.aiOverlay=null;
      this.indexedMap=this.tileIndex=this.overlayIndex=this.waterTileIndex=this.labelIndex=null;
      this.projection=null;this.territoryRevisions?.clear();this.territoryDirty?.clear();
    }
    observeMorale(previous,next,{animate=true,speed=1,time=performance.now()}={}){
      if(!animate||!previous){this.moraleTransitions.clear();return;}
      if(next.revision<=previous.revision)return;
      const prior=new Map(previous.units.map(unit=>[unit.id,unit])),ids=new Set(next.units.map(unit=>unit.id));
      for(const id of this.moraleTransitions.keys())if(!ids.has(id))this.moraleTransitions.delete(id);
      for(const unit of next.units){
        const old=prior.get(unit.id);
        if(!old||old.morale===unit.morale)continue;
        this.moraleTransitions.delete(unit.id);
        const from=moraleSprite(old.morale),to=moraleSprite(unit.morale);
        if((old.morale!==0&&!from)||(unit.morale!==0&&!to))continue;
        this.moraleTransitions.set(unit.id,{from,to,morale:unit.morale,direction:unit.morale>old.morale?-1:1,started:time,duration:650/Math.sqrt(Math.max(1,speed))});
      }
      if(this.moraleTransitions.size){this.animated=true;this.api.requestFrame?.();}
    }
    syncMorale(){
      for(const [id,transition] of this.moraleTransitions)if(this.unitById.get(id)?.morale!==transition.morale||this.time>=transition.started+transition.duration)this.moraleTransitions.delete(id);
    }
    syncMotions(){
      for(const [id,combat] of this.combatMotions||[])if(!this.stationedHasUnit(id)||this.time>=combat.started+(combat.delay||0)+(combat.segments.at(-1)?.end||0))this.combatMotions.delete(id);
      for(const id of this.unitMotions.keys())if(!this.stationedHasUnit(id))this.unitMotions.delete(id);
      const unit=this.selection&&this.selected,eligible=unit&&unit.owner===this.state.playerFaction&&this.state.activeFaction===this.state.playerFaction&&!unit.constructionTurns&&!this.combatMotions?.has(unit.id);
      const token=eligible?unit.id+':'+this.selectedAt:null;
      if(token===this.motionSelection?.token)return;
      const previous=this.motionSelection?.id;
      if(previous===unit?.id&&eligible){this.motionSelection={id:unit.id,token};return;}
      if(previous&&!this.combatMotions?.has(previous))this.changeSelectionMotion(previous,false);
      this.motionSelection=eligible?{id:unit.id,token}:null;
      if(eligible&&!(this.unitMotions.get(unit.id)?.until>this.time))this.changeSelectionMotion(unit.id,true);
    }
    changeSelectionMotion(id,forward){
      const unit=this.unitById.get(id);if(!unit)return;
      const whole=this.api.effects?.profile(unit.profile,this.factions.get(unit.owner))||this.api.manifest.profiles[unit.profile];
      if(!whole)return;
      const parts=this.api.effects?.parts?.(whole,!!this.state.cells[unit.cell]?.sea)||[whole];
      const facing=this.facings?.get(id)??(unit.facing===0?-1:1);
      const duration=Math.max(0,...parts.map(part=>{
        const motion=this.api.effects?.motion(part,'select',facing),lib=this.api.libraries.get(part.library);
        return (lib?.byName.get(motion?.name||part.motions.select)?.duration||0)/((lib?.fps||24)*Number(motion?.speed||1))*1000;
      }));
      const prior=this.unitMotions.get(id);let progress=prior?.action==='selected'?1:0;
      if(prior?.selectionDuration>0)progress=Math.max(0,Math.min(1,prior.selectionFrom+(this.time-prior.started)/prior.selectionDuration*(prior.selectionReverse?-1:1)));
      else if(prior?.playing&&duration>0){const elapsed=Math.max(0,(this.time-prior.started)/duration);progress=prior.action==='undoready'?1-Math.min(1,elapsed):Math.min(1,elapsed);}
      this.unitMotions.set(id,duration>0?{action:'select',playing:true,started:this.time,selectionFrom:progress,selectionReverse:!forward,selectionDuration:duration}:{action:forward?'ready':'undoready',playing:true,started:this.time});
    }
    stationedHasUnit(id){return this.unitIds.has(id);}
    motionPose(unit,profile,lib,facing,time,moving=false){
      let pose=this.unitMotions.get(unit.id)||{action:'ready',playing:false};
      if(pose.selectionDuration>0&&!moving&&!unit.constructionTurns){
        const progress=Math.max(0,Math.min(1,pose.selectionFrom+(time-pose.started)/pose.selectionDuration*(pose.selectionReverse?-1:1)));
        const native=this.api.effects?.motion(profile,'select',facing),item=lib.byName.get(native?.name||profile.motions.select||profile.motions.ready);
        if(pose.selectionReverse?progress>0:progress<1)return {native,item,tick:progress*Math.max(0,(item?.duration||1)-1)};
        pose={action:pose.selectionReverse?'ready':native?.rest||'selected',playing:false};this.unitMotions.set(unit.id,pose);
      }
      if(pose.until!=null&&time>=pose.until){pose={action:'ready',playing:false};this.unitMotions.set(unit.id,pose);}
      if(!moving&&pose.action==='move'||!unit.constructionTurns&&pose.action==='build'){pose={action:'ready',playing:false};this.unitMotions.set(unit.id,pose);}
      if(moving||unit.constructionTurns>0){const action=unit.constructionTurns>0?'build':profile.motions.move?'move':'ready';if(pose.action!==action||pose.started==null)pose={action,started:time,playing:false};this.unitMotions.set(unit.id,pose);}
      if(pose.action==='ready'&&pose.playing&&profile.motions.select)pose={...pose,action:'select'};
      let native=this.api.effects?.motion(profile,pose.action,facing),item=lib.byName.get(native?.name||profile.motions[pose.action]||profile.motions.ready);
      if(pose.action==='undoready'&&!native&&!profile.motions.undoready){pose={action:'ready',playing:false};this.unitMotions.set(unit.id,pose);native=this.api.effects?.motion(profile,'ready',facing);item=lib.byName.get(native?.name||profile.motions.ready);}
      if(native?.static===true){this.unitMotions.set(unit.id,{action:pose.action,playing:false});return {native,item,tick:0};}
      if(native?.loop===true&&item?.duration>0){
        const movement=moving&&this.motions?.get(unit.id);
        const elapsed=movement?Math.max(0,time-movement.started)*(this.arrivalSpeed||1):pose.action==='build'?Math.max(0,time-pose.started):time;
        return {native,item,tick:(elapsed/1000*lib.fps*Number(native.speed||1))%item.duration};
      }
      let tick=pose.playing?(time-pose.started)/1000*lib.fps*Number(native?.speed||1):0;
      if(pose.playing&&(!item||tick>=item.duration)){
        const action=pose.action,started=pose.started;
        pose={action:native?.rest|| (action==='ready'?'attack':'ready'),playing:false};
        // A composite shares its clock. A stationary airframe must not finish
        // the infantry's longer preparation before that part is drawn.
        const whole=this.api.effects?.profile(unit.profile,this.factions.get(unit.owner));
        const parts=this.api.effects?.parts?.(whole,!!this.state.cells[unit.cell]?.sea)||[profile];
        const duration=Math.max(0,...parts.map(part=>{
          const motion=this.api.effects?.motion(part,action,facing),library=this.api.libraries.get(part.library);
          return (library?.byName.get(motion?.name||part.motions[action])?.duration||0)/((library?.fps||24)*Number(motion?.speed||1));
        }));
        if(time-started>=duration*1000)this.unitMotions.set(unit.id,pose);
        native=this.api.effects?.motion(profile,pose.action,facing);item=lib.byName.get(native?.name||profile.motions[pose.action]||profile.motions.ready);tick=0;
      }
      return {native,item,tick};
    }
    frame(scene,time) {
      Object.assign(this,scene);this.time=time;
      const arrowActive=Number.isInteger(this.tutorialCell)&&!!this.state.cells[this.tutorialCell]?.active;
      const arrowElapsed=this.tutorialArrowTime===undefined?0:Math.max(0,(time-this.tutorialArrowTime)/1000);
      this.tutorialArrowMotion=advanceTutorialArrow(this.tutorialArrowMotion||{offset:0,speed:-100},arrowElapsed);
      this.tutorialArrowTime=time;
      const mapMode=this.api.mapMode||'normal';
      if(this.mapMode!==mapMode){this.mapMode=mapMode;this.invalidateGround();}
      if(this.preparedState!==this.state){
        const prior=this.groundState;
        const newMap=this.preparedMap!==this.map||this.preparedWidth!==this.state.width||this.preparedHeight!==this.state.height;
        if(newMap){this.territoryRevisions?.clear();this.territoryDirty?.clear();this.pendingGroundImages?.clear();}
        if(newMap){this.invalidateGround();this.gpuGroundRect=null;if(this.surfaceMap!==this.map)this.surface=new Ew4MapSurface.Surface();this.cityLabels.clear();this.pendingCityLabels?.clear();this.mapLabels.clear();this.unitFrames.clear();this.unitFramePixels=0;}
        this.preparedWidth=this.state.width;this.preparedHeight=this.state.height;
        this.preparedMap=this.map;this.preparedState=this.state;
        const cellDelta=prior&&this.state.baseRevision===prior.revision?this.state.changedCells:null;
        const labelsChanged=prior?.cells!==this.state.cells&&(!cellDelta||cellDelta.some(cell=>{
          const previous=prior.cells[cell],next=this.state.cells[cell];
          return (previous?.name||next?.name)&&(previous?.name!==next?.name||previous?.active!==next?.active||
            previous?.buildingKind!==next?.buildingKind||previous?.buildingLevel!==next?.buildingLevel);
        }));
        if(newMap||labelsChanged||!this.namedSites){
          this.namedSites=[];this.state.cells.forEach((site,cell)=>{if(site.active&&site.name)this.namedSites.push({cell,p:point(cell,this.state.width)});});
          this.cityLayout=null;
        }
        this.factions=new Map(this.state.factions.map(f=>[f.id,f]));
        if(root.Ew4MapViews){
          this.projection??=new root.Ew4MapViews.Projection();
          if(this.projection.sync(this.state,this.map,false))this.invalidateGround();
          else if(this.projection.changedDisplayCells.length)this.invalidateTerritory(this.projection.changedDisplayCells);
        }
        if(newMap||!this.unitIndex||prior?.units!==this.state.units||prior?.unitLayers!==this.state.unitLayers){
          this.stationed=new Map(this.state.units.filter(u=>!this.state.unitLayers||u.layer!=='air').map(u=>[u.cell,u]));
          this.unitById=new Map(this.state.units.map(u=>[u.id,u]));
          this.unitIds=new Set(this.unitById.keys());
          this.orderedUnits=[...this.state.units].sort((a,b)=>a.cell-b.cell);
          this.unitOrder=new Map(this.orderedUnits.map((u,i)=>[u.id,i]));
          this.unitIndex=new SpatialIndex(this.orderedUnits,u=>{const p=point(u.cell,this.state.width);return paddedBounds(p.x,p.y,120);});
        }
        if(!prior||prior.width!==this.state.width||prior.height!==this.state.height){
          this.siteObjectives=new Set();this.state.cells.forEach((site,cell)=>{if(site.objectiveMarker||site.objective)this.siteObjectives.add(cell);});
        }else if(prior.cells!==this.state.cells){
          const changed=this.state.baseRevision===prior.revision&&this.state.changedCells?this.state.changedCells:this.state.cells.map((_,i)=>i);
          for(const cell of changed){const site=this.state.cells[cell];if(site?.objectiveMarker||site?.objective)this.siteObjectives.add(cell);else this.siteObjectives.delete(cell);}
        }
        this.objectiveCells=[...new Set([...this.siteObjectives,...this.state.units.filter(u=>u.objectiveMarker||u.objective).map(u=>u.cell)])].sort((a,b)=>a-b);
        this.indexMap(this.map);
        if(prior&&prior.cells!==this.state.cells){
          const fields=['active','sea','geographyType','geographySprite','buildingKind','buildingLevel','buildingMaximumLevel','buildingImage','buildingStyle','buildingConstructionTurns','installationKind','facility','bridgeEdges','bridgeStyle0','bridgeStyle1','bridgeStyle2'];
          const candidates=this.state.baseRevision===prior.revision&&this.state.changedCells?this.state.changedCells:this.state.cells.map((_,i)=>i);
          const changed=candidates.filter(i=>fields.some(key=>this.state.cells[i]?.[key]!==prior.cells[i]?.[key]));
          if(changed.length)this.invalidateGround();
          else{
            const territory=candidates.filter(i=>this.state.cells[i]?.owner!==prior.cells[i]?.owner||
              (this.mapMode==='district'&&this.state.cells[i]?.jurisdictionCenter!==prior.cells[i]?.jurisdictionCenter));
            if(territory.length)this.invalidateTerritory(territory);
          }
        }
        if(!this.projection&&prior&&this.state.factions.some(f=>{const p=prior.factions.find(p=>p.id===f.id);return p?.color!==f.color||p?.camp!==f.camp;}))this.invalidateGround();
        this.groundState=this.state;
        this.visibleKey=null;
      }
      this.detailScale=this.detailScale||1;
      this.badgeOnly=this.badgeOnly?this.zoom<this.detailScale*.62:this.zoom<this.detailScale*.52;
      this.markerScale=this.detailScale/this.zoom;
      if(!this.badgeOnly)this.syncMotions();
      const r=this.visibleRect,visibleKey=[r.left,r.top,r.width,r.height].join(',');
      if(this.visibleKey!==visibleKey){
        this.visibleKey=visibleKey;this.visibleCells=this.cellsInRect(r);
        this.visibleUnits=this.unitIndex.query(r).filter(unit=>this.visible(point(unit.cell,this.state.width)));
      }
      if(this.badgeOnly&&this.visibleUnits.length>2000){
        const screenArea=Math.max(1,r.width*r.height*this.zoom*this.zoom),nativeSize=24*this.detailScale;
        const compactSize=Math.max(8,Math.min(nativeSize,Math.sqrt(screenArea*1.5/this.visibleUnits.length)));
        const blend=Math.min(1,(this.visibleUnits.length-2000)/2000);
        this.markerScale=(nativeSize+(compactSize-nativeSize)*blend)/24/this.zoom;
      }
      this.syncMorale();
      this.facilityAnimations=this.badgeOnly?[]:this.visibleCells.flatMap(({site,p})=>{
        if(!site.active||site.buildingConstructionTurns>0||!['industry','stable'].includes(site.buildingKind))return [];
        const name=(site.buildingKind==='industry'?'factory':'stable')+' '+((site.buildingStyle??1)===1?'west':'east')+' '+Math.max(1,site.buildingLevel);
        return this.api.effects?.data.elements?.[name]?[{name,p}]:[];
      });
      this.animated=arrowActive||!!this.selection||this.facilityAnimations.length>0||this.visibleUnits.some(u=>badgeAlpha(u,this.state,300)!==1||!this.badgeOnly&&(this.api.effects?.motion(this.api.effects.profile(u.profile,this.factions.get(u.owner)),'ready',1)?.loop===true||this.moraleTransitions.has(u.id)||this.unitMotions.get(u.id)?.playing||u.burning>0||u.category==='fort'&&u.health>0&&u.maxHealth-u.health>=80||flagAnimated(u,this.state)&&this.factions.get(u.owner)?.flag&&!this.factions.get(u.owner)?.flagImage))||
        this.visibleCells.some(({site,cell})=>site.active&&objectiveMarker(site,this.stationed.get(cell)));
      // Grid covers the ground/buildings, while units, flags and portraits stay above it.
      if(this.previewOnly){this.animated=false;this.staticGround();this.grid();if(scene.showCityLabels!==false){this.labels();this.scheduleCityLabels();}return;}
      this.staticGround();this.grid();this.facilityEffects();this.objectives();this.units();this.flags();this.unitMarkers();this.labels();this.highlights();this.playerOrders();this.tutorialArrow();this.scheduleCityLabels();this.scheduleUnitMarkers();
    }
    async prewarm(state,map,rect){
      const generation=this.sceneGeneration||0;
      const surface=new Ew4MapSurface.Surface(),factions=new Map(state.factions.map(f=>[f.id,f]));
      const rules=this.api.manifest.mapDrawing,texture=rules&&this.api.image(rules.borderTexture);
      let started=performance.now();
      const first=0,last=state.height-1;
      for(let row=first;row<=last;row++)for(let col=0;col<state.width;col++){
        const i=row*state.width+col;
        const site=state.cells[i],neighbors=Array.from({length:6},(_,d)=>{const c=state.cells[neighbor(i,d,state.width,state.height)];return c?{...c,color:factions.get(c.owner)?.color||0}:null;});
        if(!site.owner||site.sea){if(neighbors.some(n=>n?.active&&!n.sea&&n.color))surface.coast(neighbors);}
        if(rules&&site.active&&!site.sea&&site.owner){const mask=Ew4MapSurface.borderMask(site,neighbors);if(mask)surface.border(mask,rules,texture);}
        if(performance.now()-started>=4){await new Promise(resolve=>setTimeout(resolve,0));if(generation!==(this.sceneGeneration||0))return;started=performance.now();}
      }
      this.surface=surface;this.surfaceMap=map;
    }
    cellsInRect(r){
      const cells=[],width=this.state.width,height=this.state.height;
      const firstRow=Math.max(0,Math.floor((r.top-120+18)/54)),lastRow=Math.min(height-1,Math.ceil((r.top+r.height+120+18)/54));
      for(let row=firstRow;row<=lastRow;row++){
        const offset=row%2*32,firstCol=Math.max(0,Math.floor((r.left-120-offset)/64)),lastCol=Math.min(width-1,Math.ceil((r.left+r.width+120-offset)/64));
        for(let col=firstCol;col<=lastCol;col++){const cell=row*width+col;cells.push({cell,p:point(cell,width),site:this.state.cells[cell]});}
      }
      return cells;
    }
    staticGround(){
      for(const bitmap of this.pendingGroundImages||[]){
        if(!bitmap.complete||!bitmap.naturalWidth)continue;
        this.pendingGroundImages.clear();
        this.groundImageRevision=(this.groundImageRevision||0)+1;
        break;
      }
      const imageRevision=this.api.capturePendingGroundImages?this.groundImageRevision||0:this.api.imageRevision||0;
      const paint=callback=>{
        if(this.api.capturePendingGroundImages){
          this.pendingGroundImages??=new Set();
          for(const image of this.api.capturePendingGroundImages(callback))this.pendingGroundImages.add(image);
        }else callback();
      };
      if(this.draw.gpu){
        const terrainDetail=this.zoom>=(this.map.terrainDetailZoom??0);
        const waterDetail=!!this.map.waterDetailZoom&&this.zoom>=this.map.waterDetailZoom;
        if(!this.api.cameraActive||this.groundDetailMap!==this.map){
          this.groundTerrainDetail=terrainDetail;
          this.groundWaterDetail=waterDetail;
          this.groundDetailMap=this.map;
        }else if(this.groundTerrainDetail!==terrainDetail||this.groundWaterDetail!==waterDetail){
          this.scheduleGroundDetail();
        }
        const key=[this.groundSignature,imageRevision,this.api.geographicLanguage||'en',Ew4OriginalUI.revision,this.groundTerrainDetail,this.groundWaterDetail].join(':');
        const r=this.visibleRect;
        const prior=this.gpuGroundRect;
        if(!prior||r.left<prior.left||r.top<prior.top||r.left+r.width>prior.left+prior.width||r.top+r.height>prior.top+prior.height){
          const far=Ew4Camera.constrain({x:r.left+r.width/2,y:r.top+r.height/2,zoom:this.groundWaterDetail?this.zoom*.85:Math.min(this.zoom,this.detailScale*.28)},
            {w:r.width*this.zoom,h:r.height*this.zoom},cameraBounds(this.state,this.map)),ratio=this.zoom/far.zoom;
          const left=Math.floor(Math.min(r.left,far.x-r.width*ratio/2)/512)*512-512;
          const top=Math.floor(Math.min(r.top,far.y-r.height*ratio/2)/512)*512-512;
          const right=Math.ceil(Math.max(r.left+r.width,far.x+r.width*ratio/2)/512)*512+512;
          const bottom=Math.ceil(Math.max(r.top+r.height,far.y+r.height*ratio/2)/512)*512+512;
          this.gpuGroundRect={left,top,width:right-left,height:bottom-top};
        }
        this.draw.cachedLayer(key+':'+(this.territoryRevision||0),this.gpuGroundRect,()=>{
          const cells=this.visibleCells;this.visibleRect=this.gpuGroundRect;this.visibleCells=this.cellsInRect(this.visibleRect);
          try{paint(()=>this.groundLayers((pass,draw,revision=0)=>{
            this.draw.cachedLayer(key+':'+pass+':'+revision,this.visibleRect,draw);
          }));}finally{this.visibleRect=r;this.visibleCells=cells;}
          this.territoryDirty?.clear();
        });return;
      }
      const target=this.draw,matrix=target.getTransform(),size=target.canvas;
      const key=[matrix.a,matrix.b,matrix.c,matrix.d,size.width,size.height,imageRevision,this.api.geographicLanguage||'en',Ew4OriginalUI.revision].join(',');
      const contentKey=[imageRevision,this.api.geographicLanguage||'en',Ew4OriginalUI.revision].join(',');
      const prior=this.staticMatrix,axisAligned=matrix.b===0&&matrix.c===0&&matrix.a>0&&matrix.d>0;
      // A gesture changes the camera, not the terrain. Resample the retained
      // bitmap while it covers the view, then restore exact density when idle.
      if(this.api.cameraActive&&axisAligned&&prior&&this.staticContentKey===contentKey&&this.staticMap===this.map&&this.staticSignature===this.groundSignature&&!this.territoryDirty?.size){
        const sx=-matrix.e/matrix.a*prior.a+this.staticX,sy=-matrix.f/matrix.d*prior.d+this.staticY;
        const sw=size.width/matrix.a*prior.a,sh=size.height/matrix.d*prior.d;
        if(sx>=0&&sy>=0&&sx+sw<=this.staticCanvas.width&&sy+sh<=this.staticCanvas.height){
          target.save();target.resetTransform();target.drawImage(this.staticCanvas,sx,sy,sw,sh,0,0,size.width,size.height);target.restore();
          if(this.staticKey!==key)this.scheduleGroundDetail();return;
        }
      }
      const dx=matrix.e-this.staticX,dy=matrix.f-this.staticY;
      if(this.staticKey!==key||this.staticSignature!==this.groundSignature||this.staticMap!==this.map||
        !(dx<=0&&dy<=0&&dx+this.staticCanvas.width>=size.width&&dy+this.staticCanvas.height>=size.height)){
        const canvas=this.staticCanvas||(this.staticCanvas=document.createElement('canvas'));
        // Retain terrain beyond the viewport so camera motion can crop the existing bitmap.
        const margin=Math.max(0,Math.min(Math.ceil(Math.min(size.width,size.height)*.35),
          Math.floor((Math.sqrt((size.width-size.height)**2+4*10*1024*1024)-size.width-size.height)/4)));
        canvas.width=size.width+margin*2;canvas.height=size.height+margin*2;
        this.staticX=Math.round(matrix.e)+margin;this.staticY=Math.round(matrix.f)+margin;
        const rect=this.visibleRect,cells=this.visibleCells;
        this.visibleRect={left:-this.staticX/matrix.a,top:-this.staticY/matrix.d,width:canvas.width/matrix.a,height:canvas.height/matrix.d};
        this.visibleCells=this.cellsInRect(this.visibleRect);
        this.draw=canvas.getContext('2d');this.draw.setTransform(matrix.a,matrix.b,matrix.c,matrix.d,this.staticX,this.staticY);
        try{
          paint(()=>this.groundLayers());
        }finally{this.draw=target;this.visibleRect=rect;this.visibleCells=cells;}
        this.staticKey=key;this.staticSignature=this.groundSignature;this.staticMap=this.map;this.staticContentKey=contentKey;this.staticMatrix={a:matrix.a,d:matrix.d};
        this.staticBuilds=(this.staticBuilds||0)+1;
      }else if(this.territoryDirty?.size){
        paint(()=>this.patchStaticTerritory(matrix));
      }
      this.territoryDirty?.clear();
      this.staticState=this.state;
      target.save();target.resetTransform();
      target.drawImage(this.staticCanvas,this.staticX-matrix.e,this.staticY-matrix.f,size.width,size.height,0,0,size.width,size.height);target.restore();
    }
    scheduleGroundDetail(){
      if(this.groundDetailTimer)return;
      this.groundDetailTimer=setTimeout(()=>{
        this.groundDetailTimer=0;
        if(this.api.cameraActive)this.scheduleGroundDetail();
        else this.api.requestFrame?.();
      },120);
    }
    patchStaticTerritory(matrix){
      const {width,height}=this.staticCanvas,target=this.draw,rect=this.visibleRect,cells=this.visibleCells;
      const {width:columns,height:rows}=this.state;
      const extend=this.map.territoryEdgeExtension?.includes(this.state.scenario);
      // Include the neighboring shore and border tiles. Include the retained
      // extent along map edges, where territory polygons can extend beyond a hex.
      let left=width,top=height,right=0,bottom=0;
      for(const cell of this.territoryDirty){
        const p=point(cell,columns),x=p.x*matrix.a+this.staticX,y=p.y*matrix.d+this.staticY;
        const padX=160*matrix.a,padY=160*matrix.d;
        left=Math.min(left,extend&&cell%columns===0?0:Math.floor(x-padX));
        right=Math.max(right,extend&&cell%columns===columns-1?width:Math.ceil(x+padX));
        top=Math.min(top,extend&&cell<columns?0:Math.floor(y-padY));
        bottom=Math.max(bottom,extend&&cell>=columns*(rows-1)?height:Math.ceil(y+padY));
      }
      left=Math.max(0,left);top=Math.max(0,top);right=Math.min(width,right);bottom=Math.min(height,bottom);
      if(left>=right||top>=bottom)return;
      const draw=this.staticCanvas.getContext('2d');
      draw.save();draw.resetTransform();draw.beginPath();draw.rect(left,top,right-left,bottom-top);draw.clip();
      draw.setTransform(matrix.a,0,0,matrix.d,this.staticX,this.staticY);
      this.visibleRect={left:(left-this.staticX)/matrix.a,top:(top-this.staticY)/matrix.d,width:(right-left)/matrix.a,height:(bottom-top)/matrix.d};
      this.visibleCells=this.cellsInRect(this.visibleRect);this.draw=draw;
      try{this.groundLayers();}
      finally{draw.restore();this.draw=target;this.visibleRect=rect;this.visibleCells=cells;}
    }
    groundLayers(cache=(_pass,draw)=>draw()){
      const cells=this.visibleCells;
      const territory=(pass,draw)=>this.groundBatches(cache,pass,cells,batch=>{
        this.visibleCells=batch;
        try{draw();}finally{this.visibleCells=cells;}
      });
      cache('base',()=>{
        const r=this.visibleRect;this.draw.fillStyle='#688e91';this.draw.fillRect(r.left,r.top,r.width,r.height);
        this.ground();this.facilities(true);this.terrain(false);
      });
      if(this.draw.gpu)territory('ownership',()=>this.ownership());else this.ownership();
      cache('map',()=>this.mapTiles());
      if(this.draw.gpu&&this.map.terrainOwnershipTint){
        const relief=this.overlayIndex.query(this.visibleRect).filter(overlay=>overlay.relief&&overlay.relief!=='hill'&&!overlay.seaForeground);
        this.groundBatches(cache,'relief',relief,batch=>this.terrain(false,true,batch));
      }else cache('relief',()=>this.terrain(false,true));
      cache('geography',()=>{this.geography();this.mapText();});
      if(this.draw.gpu)territory('borders',()=>this.borders());else this.borders();
      if(this.mapMode==='district'){
        if(this.draw.gpu)territory('districts',()=>this.districtBorders());else this.districtBorders();
      }
      cache('facilities',()=>{this.terrain(true);this.facilities(false);this.bridges();});
    }
    groundBatches(cache,pass,items,draw){
      // Preserve cell order for overlapping shoreline and border pixels.
      for(let start=0;start<items.length;start+=64){
        const batch=items.slice(start,start+64);
        let revision=0;
        for(const {cell} of batch)revision=Math.max(revision,this.territoryRevisions?.get(cell)||0);
        cache(pass+':'+start,()=>draw(batch),revision);
      }
    }
    scheduleCityLabels(){
      if(this.warmTimer||!this.pendingCityLabels?.size||!this.draw||this.api.warmingPaused||this.draw.lost||document.hidden||this.api.visible===false)return;
      const run=()=>{
        this.warmTimer=0;
        if(!this.draw||this.api.warmingPaused||this.draw.lost||document.hidden||this.api.visible===false)return;
        if(this.api.cameraActive){this.scheduleCityLabels();return;}
        if(!this.pendingCityLabels?.size)return;
        const [key,label]=this.pendingCityLabels.entries().next().value;this.pendingCityLabels.delete(key);
        if(!this.cityLabels.has(key))this.cacheCityLabel(key,label.name,label.cell,label.density);
        const canvas=this.cityLabels.get(key);
        if(canvas&&this.draw.gpu&&this.draw.renderer&&!this.draw.lost){const texture=this.draw.texture(canvas,0,0,canvas.width,canvas.height);this.draw.renderer.texture.bind(texture.baseTexture);}
        this.api.requestFrame?.();this.scheduleCityLabels();
      };
      this.warmTimer=setTimeout(run,32);
    }
    scheduleUnitMarkers(){
      if(this.markerWarmTimer||!this.draw?.gpu||this.draw.lost||this.api.warmingPaused||this.api.cameraActive||this.motions?.size||document.hidden||this.api.visible===false)return;
      if(this.markerWarmState!==this.state||this.markerWarmRevision!==(this.api.imageRevision||0)){
        this.markerWarmState=this.state;this.markerWarmRevision=this.api.imageRevision||0;
        const r=this.visibleRect,cx=r.left+r.width/2,cy=r.top+r.height/2;
        this.markerWarmQueue=[...this.orderedUnits].sort((a,b)=>{const p=point(a.cell,this.state.width),q=point(b.cell,this.state.width);return Math.hypot(p.x-cx,p.y-cy)-Math.hypot(q.x-cx,q.y-cy);});
      }
      if(!this.markerWarmQueue?.length)return;
      this.markerWarmTimer=setTimeout(()=>{
        this.markerWarmTimer=0;
        if(this.api.cameraActive||this.api.warmingPaused||this.motions?.size||this.draw.lost||document.hidden||this.api.visible===false)return;
        const unit=this.markerWarmQueue.shift();if(!unit)return;
        const canvases=[this.healthArc(unit.health,unit.maxHealth)];
        if(unit.commanderImage){
          // Compose without submitting an offscreen GPU draw, then upload in idle slices.
          const target=this.draw,canvas=document.createElement('canvas');canvas.width=canvas.height=1;
          this.draw=canvas.getContext('2d');
          try{this.commanderMarker(unit.commanderImage+'.png',0,0);}finally{this.draw=target;}
          canvases.push(this.commanderMarkers?.get(unit.commanderImage+'.png'));
        }
        for(const canvas of canvases)if(canvas&&!this.draw.sources.has(canvas)){
          this.draw.warmSource(canvas);
        }
        this.scheduleUnitMarkers();
      },0);
    }
    bridges() {
      for(const {site,p} of this.visibleCells){
        if(!site.active)continue;
        // Native 506c4 draws only the first three edges at the cell's atlas anchor.
        for(let style=0;style<3;style++){
          const edges=site['bridgeStyle'+style]&site.bridgeEdges&7;
          for(let direction=0;direction<3;direction++)if(edges&(1<<direction))
            this.api.sprite('buildings',`bridge_${style+1}_${direction+1}.png`,p.x,p.y,1,this.draw);
        }
      }
    }
    ground() {
      const {draw,visibleRect:r}=this, pattern=this.api.image('images/map_pt@2x.png');
      if(draw.drawPattern&&pattern.complete&&pattern.naturalWidth){draw.drawPattern(pattern,.5,r);return;}
      if(pattern.complete&&pattern.naturalWidth){const fill=draw.createPattern(pattern,'repeat');fill.setTransform(new DOMMatrix().scale(.5));draw.fillStyle=fill;draw.fillRect(r.left,r.top,r.width,r.height);}
    }
    ownership(preview=false) {
      const {draw}=this;
      const hexes=draw.fillTerrainHexes?[]:null;
      const flush=()=>{if(hexes?.length){draw.fillTerrainHexes(hexes,corners);hexes.length=0;}};
      const extendEdges=this.map.territoryEdgeExtension?.includes(this.state.scenario);
      // Land in the original texture is transparent. Ownership belongs BELOW coast/river tiles.
      for(const {site,cell:i,p} of this.visibleCells){
        const c=this.projection?.display(site,i)??site;
        if(c.owner&&!c.sea){const color=Ew4MapSurface.rgba(this.projection?.color(c,this.mapMode)??this.factions.get(c.owner)?.color??0);
          if(hexes){hexes.push({x:p.x,y:p.y,color});if(hexes.length===2048)flush();}
          else if(draw.fillTerrainHex)draw.fillTerrainHex(p.x,p.y,corners,color);
          else{hex(draw,p.x,p.y);draw.fillStyle=`rgba(${color[0]},${color[1]},${color[2]},${color[3]/255})`;draw.fill();}
          if(extendEdges){
            const edges=Ew4MapSurface.edgeFill(i,this.state.width,this.map.cameraBounds||{left:0,top:0,width:this.map.width,height:this.map.height},this.state.height);
            if(edges.length){flush();draw.fillStyle=`rgba(${color[0]},${color[1]},${color[2]},${color[3]/255})`;}
            for(const edge of edges){draw.beginPath();edge.forEach(([x,y],index)=>index?draw.lineTo(x,y):draw.moveTo(x,y));draw.closePath();draw.fill();}
          }
        }
        else if(!preview){const neighbors=this.neighbors(i);if(neighbors.some(n=>n?.active&&!n.sea&&n.color)){flush();draw.drawImage(this.surface.coast(neighbors),p.x-32,p.y-36,64,72);}}
        // A smooth custom shoreline can expose land in the outside half of a
        // border water hex. Extend its nearest land colour beneath the opaque
        // water tile too, so a clipped coast never reveals the neutral ground.
        if(!preview&&c.sea&&extendEdges){
          const row=Math.floor(i/this.state.width),col=i%this.state.width;
          if(col!==0&&col!==this.state.width-1&&row!==0&&row!==this.state.height-1)continue;
          const nearby=this.neighbors(i).find(n=>n?.active&&!n.sea&&n.color);
          if(!nearby)continue;
          flush();
          const color=Ew4MapSurface.rgba(nearby.color??this.factions.get(nearby.owner)?.color??0),bounds=this.map.cameraBounds||{left:0,top:0,width:this.map.width,height:this.map.height};
          draw.fillStyle=`rgba(${color[0]},${color[1]},${color[2]},${color[3]/255})`;
          const left=col===0?bounds.left:p.x-32,right=col===this.state.width-1?bounds.left+bounds.width:p.x+32;
          const top=row===0?bounds.top:p.y-27,bottom=row===this.state.height-1?bounds.top+bounds.height:p.y+27;
          draw.fillRect(left,top,right-left,bottom-top);
        }
      }
      flush();
    }
    neighbors(index){return Array.from({length:6},(_,d)=>{const i=neighbor(index,d,this.state.width,this.state.height),site=this.state.cells[i],cell=this.projection?.display(site,i)??site;
      return cell?{active:cell.active,sea:cell.sea,owner:this.projection?.borderOwner(cell,this.mapMode)??cell.owner,color:this.projection?.color(cell,this.mapMode)??this.factions.get(cell.owner)?.color??0}:null;});}
    mapTiles() {
      if(this.draw.gpu?this.groundWaterDetail:this.map.waterDetailZoom&&this.zoom>=this.map.waterDetailZoom){
        for(const tile of this.waterTileIndex.query(this.visibleRect)){
          const r=this.visibleRect;if(tile.x>r.left+r.width||tile.y>r.top+r.height||tile.x+tile.width<r.left||tile.y+tile.height<r.top)continue;
          const image=this.api.image(tile.file);
          if(image.complete&&image.naturalWidth){this.draw.drawImage(image,tile.x,tile.y,tile.width,tile.height);continue;}
          // Replace each loaded patch, including its transparent land, to avoid coarse river ghosts.
          for(const low of this.tileIndex.query({left:tile.x,top:tile.y,width:tile.width,height:tile.height})){
            const x=Math.max(tile.x,low.x),y=Math.max(tile.y,low.y),right=Math.min(tile.x+tile.width,low.x+low.width),bottom=Math.min(tile.y+tile.height,low.y+low.height);
            if(x>=right||y>=bottom)continue;
            const fallback=this.api.image(low.file);if(!fallback.complete||!fallback.naturalWidth)continue;
            const sx=fallback.naturalWidth/low.width,sy=fallback.naturalHeight/low.height;
            const sourceX=(x-low.x)*sx,sourceY=(y-low.y)*sy;
            // Pixi rejects even a subpixel rounding excess at the source texture edge.
            const sourceWidth=Math.min((right-x)*sx,fallback.naturalWidth-sourceX-1e-6),sourceHeight=Math.min((bottom-y)*sy,fallback.naturalHeight-sourceY-1e-6);
            if(sourceWidth>0&&sourceHeight>0)this.draw.drawImage(fallback,sourceX,sourceY,sourceWidth,sourceHeight,x,y,right-x,bottom-y);
          }
        }
        return;
      }
      for(const tile of this.tileIndex.query(this.visibleRect)){if(!this.visible({x:tile.x+tile.width/2,y:tile.y+tile.height/2},Math.max(tile.width,tile.height)))continue;
        const image=this.api.image(tile.file);if(image.complete&&image.naturalWidth)this.draw.drawImage(image,tile.x,tile.y,tile.width,tile.height);
      }
    }
    borders() {
      const {draw,state}=this,rules=this.api.manifest.mapDrawing;if(!rules)return;
      const texture=this.api.image(rules.borderTexture),{width,height,cells}=state,projection=this.projection,mode=this.mapMode;
      for(const {site,cell,p} of this.visibleCells){
        const current=projection?.display(site,cell)??site;
        if(!current.active||current.sea||!current.owner)continue;
        const owner=projection?.borderOwner(current,mode)??current.owner;
        let mask=0;
        for(let direction=0;direction<6;direction++){
          const index=neighbor(cell,direction,width,height),raw=cells[index],adjacent=projection?.display(raw,index)??raw;
          if(adjacent?.active&&!adjacent.sea&&(projection?.borderOwner(adjacent,mode)??adjacent.owner)!==owner)mask|=1<<direction;
        }
        if(!mask)continue;
        const bitmap=this.surface.border(mask,rules,texture);if(bitmap)draw.drawImage(bitmap,p.x-32,p.y-36,64,72);
      }
    }
    districtBorders(){
      if(this.mapMode!=='district')return;
      this.districtCanvases??=new Map();
      const edges=[[1,2],[2,3],[3,4],[4,5],[5,0],[0,1]];
      for(const {site:actual,cell,p} of this.visibleCells){
        const site=this.projection?.display(actual,cell)??actual;
        if(!site.active||site.sea||!Number.isInteger(site.jurisdictionCenter))continue;
        let mask=0;
        for(let d=0;d<6;d++){
          const other=neighbor(cell,d,this.state.width,this.state.height),raw=this.state.cells[other],next=this.projection?.display(raw,other)??raw;
          if(next?.active&&!next.sea&&next.owner===site.owner&&next.jurisdictionCenter!==site.jurisdictionCenter&&(!Number.isInteger(next.jurisdictionCenter)||cell<other))mask|=1<<d;
        }
        if(!mask)continue;
        if(!this.districtCanvases.has(mask)){
          const canvas=document.createElement('canvas');canvas.width=144;canvas.height=160;
          const draw=canvas.getContext('2d');draw.scale(2,2);draw.translate(36,40);draw.beginPath();
          edges.forEach(([a,b],d)=>{if(mask&(1<<d)){draw.moveTo(...corners[a]);draw.lineTo(...corners[b]);}});
          draw.strokeStyle='rgba(60,72,70,.65)';draw.lineWidth=2.6;draw.lineCap='round';draw.lineJoin='round';draw.setLineDash([5,5]);draw.stroke();
          this.districtCanvases.set(mask,canvas);
        }
        this.draw.drawImage(this.districtCanvases.get(mask),p.x-36,p.y-40,72,80);
      }
    }
    terrain(seaForeground,reliefForeground=false,overlays=this.overlayIndex.query(this.visibleRect)) {
      // Relief mountains share the snow ridge's natural sprite alpha above rivers.
      for(const overlay of overlays){
        if(!!overlay.seaForeground!==seaForeground||!!(overlay.relief&&overlay.relief!=='hill'&&!overlay.seaForeground)!==reliefForeground||!this.state.cells[overlay.cell]?.active||this.state.cells[overlay.cell]?.geographySprite||!this.visible(overlay))continue;
        const detail=this.draw.gpu?this.groundTerrainDetail:this.zoom>=(this.map.terrainDetailZoom??0);
        if(overlay.overview===false&&!detail)continue;
        const scale=detail?1:(overlay.overviewScale??1);
        this.draw.save();this.draw.translate(overlay.x,overlay.y);
        this.draw.scale((overlay.scaleX??1)*scale,(overlay.scaleY??1)*scale);
        this.draw.globalAlpha=overlay.opacity??1;
        if(this.map.terrainOwnershipTint&&reliefForeground)this.ownedTerrainSprite(overlay);
        else this.api.sprite('tiles',overlay.image,0,0,1,this.draw);
        this.draw.restore();
      }
    }
    ownedTerrainSprite(overlay){
      const site=this.state.cells[overlay.cell],cell=this.projection?.display(site,overlay.cell)??site;
      const color=this.projection?.color(cell,this.mapMode)??this.factions.get(cell.owner)?.color??0;
      let atlas='tiles',ratio=1;
      if(this.api.manifest.atlases.tiles_hd?.[overlay.image]){atlas='tiles_hd';ratio=2;}
      const s=this.api.manifest.atlases[atlas]?.[overlay.image],texture=this.api.image('images/'+atlas+'.png');
      if(!s||!texture.complete||!texture.naturalWidth)return;
      ratio=spritePixelRatio(s,ratio);
      this.ownedTerrainSprites??=new Map();
      const key=[atlas,overlay.image,color].join(':');
      if(!this.ownedTerrainSprites.has(key)){
        const canvas=document.createElement('canvas');canvas.width=s.w;canvas.height=s.h;
        const draw=canvas.getContext('2d');draw.drawImage(texture,s.x,s.y,s.w,s.h,0,0,s.w,s.h);
        const rgba=Ew4MapSurface.rgba(color);
        draw.globalCompositeOperation='source-atop';draw.fillStyle=`rgba(${rgba[0]},${rgba[1]},${rgba[2]},${rgba[3]/255})`;draw.fillRect(0,0,s.w,s.h);
        if(this.ownedTerrainSprites.size>=256)this.ownedTerrainSprites.clear();
        this.ownedTerrainSprites.set(key,canvas);
      }
      this.draw.drawImage(this.ownedTerrainSprites.get(key),-s.refx/ratio,-s.refy/ratio,s.w/ratio,s.h/ratio);
    }
    geography(){
      for(const {site,p,cell} of this.visibleCells)if(site.active&&site.geographySprite){
        let sx=1,sy=1,dx=0,dy=0;
        if(site.geographyType==='mountain_pass'&&/^mountain_[1-6]\.png$/.test(site.geographySprite))sy=.85;
        else if(site.geographyType==='impassable_mountain'&&site.geographySprite.startsWith('impassable_mountain_')){
          for(let d=0;d<6;d++){
            const other=neighbor(cell,d,this.state.width,this.state.height);
            if(this.state.cells[other]?.geographyType!=='mountain_pass')continue;
            const q=point(other,this.state.width);dx+=p.x-q.x;dy+=p.y-q.y;sx=.9;
          }
          const length=Math.hypot(dx,dy);if(length){dx=dx/length*6;dy=dy/length*6;}
        }
        this.draw.save();this.draw.translate(p.x+dx,p.y+dy);this.draw.scale(sx,sy);
        this.api.sprite('tiles',site.geographySprite,0,0,1,this.draw);this.draw.restore();
      }
    }
    mapText() {
      const lib=this.api.libraries.get('maptext');if(!lib)return;
      if(this.mapLabelSource!==lib.texture||this.mapFontRevision!==Ew4OriginalUI.revision){this.mapLabelSource=lib.texture;this.mapFontRevision=Ew4OriginalUI.revision;this.mapLabels.clear();}
      const density=1;
      for(const label of this.labelIndex.query(this.visibleRect)){const p={x:Number(label.tx),y:Number(label.ty)};if(!label.textPath&&!this.visible(p,Math.max(Number(label.width),Number(label.height))))continue;
        const chinese=this.api.geographicLanguage==='zh'&&label.textZh;
        if(chinese&&Ew4OriginalUI.displayText(label.textZh)===label.textZh.normalize('NFC')&&Ew4OriginalUI.availableText(label.textZh)!==label.textZh.normalize('NFC')){
          // Font completion invalidates this layer; never cache pending glyphs as replacement characters.
          void Ew4OriginalUI.prepareMapText(label.textZh,!label.sea);continue;
        }
        const opacity=Number.isFinite(label.opacity)?Math.max(0,Math.min(1,label.opacity)):60/255;
        const key=label.libName+':'+density+':'+opacity+':'+(chinese?'zh':'en');
        if(!this.mapLabels.has(key)){
          const item=lib.byName.get(label.libName),path=textPath(label.textPath);let bounds=animationBounds(lib,item);if(!bounds&&!path)continue;
          if(path){const b=mapLabelBounds(label);bounds={left:b.left-p.x,top:b.top-p.y,right:b.right-p.x,bottom:b.bottom-p.y};}
          else if(chinese){
            const angle=Number(label.angle||0)*Math.PI/180,w=Number(label.letteringLength)/2+Number(label.size)*.2+5,h=Number(label.size)*.7+5;
            const x=Math.abs(Math.cos(angle))*w+Math.abs(Math.sin(angle))*h,y=Math.abs(Math.sin(angle))*w+Math.abs(Math.cos(angle))*h;
            bounds={left:-x,top:-y,right:x,bottom:y};
          }
          const ratio=path?1:lib.pixelRatio||1,left=Math.floor(bounds.left/ratio)-3,top=Math.floor(bounds.top/ratio)-3;
          const width=Math.ceil(bounds.right/ratio)-left+3,height=Math.ceil(bounds.bottom/ratio)-top+3;
          const canvas=document.createElement('canvas');canvas.width=width*density;canvas.height=height*density;
          const draw=canvas.getContext('2d');draw.scale(density,density);draw.translate(-left,-top);draw.globalAlpha=opacity;
          if(chinese){
            void Ew4OriginalUI.prepareMapText(label.textZh,!label.sea);
            const text=[...Ew4OriginalUI.availableText(label.textZh)],positions=label.characterPositionsZh;
            const positioned=Array.isArray(positions)&&positions.length===text.length&&positions.every(p=>[p.x,p.y,p.angle].every(Number.isFinite));
            const height=Number(positioned?label.characterSizeZh||label.size:label.size),length=path?path.length:Number(label.letteringLength);
            if(!path)draw.rotate(Number(label.angle||0)*Math.PI/180);
            draw.font=(label.sea?'italic ':'')+height+'px '+(label.sea?'':'"EW4 Serif",')+Ew4OriginalUI.mapFontFamily;
            draw.fontKerning='none';draw.textBaseline='alphabetic';
            const widths=text.map(char=>draw.measureText(char).width),natural=widths.reduce((a,b)=>a+b,0);
            const scale=Math.min(1,length/natural),spacing=text.length>1?Math.max(0,(length-natural*scale)/(text.length-1)):0;
            if(!path)draw.scale(scale,1);draw.fillStyle=label.sea?'#ffffff':'#303333';
            let x=path?0:-Math.max(length,natural*scale)/2/scale;
            const metrics=draw.measureText(text.join('')),baseline=(metrics.actualBoundingBoxAscent-metrics.actualBoundingBoxDescent)/2;
            for(let i=0;i<text.length;i++){
              if(positioned){const p=positions[i];draw.save();draw.translate(p.x,p.y);draw.rotate(p.angle*Math.PI/180);draw.fillText(text[i],-widths[i]/2,baseline);draw.restore();}
              else if(path){const p=path.at(x+widths[i]*scale/2);draw.save();draw.translate(p.x,p.y);draw.rotate(p.angle);draw.scale(scale,1);draw.fillText(text[i],-widths[i]/2,baseline);draw.restore();x+=widths[i]*scale+spacing;}
              else{draw.fillText(text[i],x,baseline);x+=widths[i]+spacing/scale;}
            }
          }else if(path){
            for(const glyph of pathLettering(lib,label,path)){
              draw.save();draw.translate(glyph.x,glyph.y);draw.rotate(glyph.angle);
              draw.translate(-glyph.width/2,Number(label.size)/2-glyph.height);draw.scale(glyph.scale,glyph.scale);
              draw.translate(-glyph.item.pivot[0],-glyph.item.pivot[1]);
              draw.scale(lib.pixelRatio||1,lib.pixelRatio||1);this.api.animation(lib,glyph.item,0,0,draw);draw.restore();
            }
          }else this.api.animation(lib,item,0,0,draw);
          // Bound zoom-level caches while retaining labels at their actual render density.
          if(this.mapLabels.size>=96)this.mapLabels.delete(this.mapLabels.keys().next().value);
          this.mapLabels.set(key,{canvas,left,top,width,height});
        }
        const cached=this.mapLabels.get(key);this.draw.drawImage(cached.canvas,p.x+cached.left,p.y+cached.top,cached.width,cached.height);
      }
    }
    facilities(farms) {
      for(const {site:c,p} of this.visibleCells){
        if(!c.active||(c.buildingKind==='farmland')!==farms)continue;
        if(c.buildingKind){
          const level=Math.max(1,c.buildingLevel),style=c.buildingStyle??1,region=style===1?'west':'east';
          const art=({city:`city_${region}_lv${level}.png`,industry:`factory_${region}_lv${level}.png`,stable:`stable_${region}_lv${level}.png`,port:`port_${style}.png`,farmland:`farm_${style}_lv${level}.png`})[c.buildingKind];
          this.draw.save();this.draw.globalAlpha=c.buildingConstructionTurns>0&&c.buildingKind!=='airfield'?.45:.85;this.api.sprite('buildings',art||c.buildingImage,p.x,p.y,1,this.draw);
          if(c.buildingImage?.startsWith('capital_')){this.api.sprite('buildings',c.buildingImage,p.x,p.y,1,this.draw);this.api.sprite('buildings',`city_${region}_lv${level}_up.png`,p.x,p.y,1,this.draw);}
          this.draw.restore();
          if(c.buildingConstructionTurns>0&&c.buildingKind!=='airfield'){
            this.constructionLabels??=new Map();
            const turns=c.buildingConstructionTurns;
            if(!this.constructionLabels.has(turns)){
              const canvas=document.createElement('canvas');canvas.width=128;canvas.height=36;
              const ctx=canvas.getContext('2d');ctx.scale(2,2);ctx.font='bold 11px sans-serif';ctx.textAlign='center';ctx.lineWidth=3;ctx.strokeStyle='#242015';ctx.fillStyle='#ffe6a0';
              ctx.strokeText(`施工 ${turns}`,32,13);ctx.fillText(`施工 ${turns}`,32,13);
              this.constructionLabels.set(turns,canvas);
            }
            this.draw.drawImage(this.constructionLabels.get(turns),p.x-32,p.y-41,64,18);
          }
          if(!farms){const levels=this.api.manifest.buildings[c.buildingKind];
            const maximum=c.buildingMaximumLevel??this.api.manifest.buildingUpgradeLimits?.[c.buildingKind]??levels?.length;
            if(maximum&&level>=maximum)this.api.sprite('buildings','buildinglevel_max.png',p.x,p.y+25,1,this.draw);
            this.api.sprite('buildings','buildinglevel_'+level+'.png',p.x,p.y+25,1,this.draw);
          }
          if(!farms&&c.facility)this.api.sprite('buildings','marker_'+c.facility+'.png',p.x+17,p.y+25,1,this.draw);
        }
        if(!farms&&c.installationKind)this.api.sprite('buildings',({trench:'defense_moat.png',fence:'defense_fences.png',bunker:'defense_bunker.png'})[c.installationKind],p.x,p.y,1,this.draw);
      }
    }
    facilityEffects(){
      for(const {name,p} of this.facilityAnimations||[])this.api.effects?.element?.(name,p.x,p.y,this.time,this.draw);
    }
    objectives(){
      const lib=this.api.libraries.get('anim_smoke');if(!lib)return;
      if(this.objectiveSource!==lib.texture){this.objectiveSource=lib.texture;this.objectiveLibraries=new Map();}
      for(const cell of this.objectiveCells){
        const site=this.state.cells[cell],unit=this.stationed.get(cell),marker=objectiveMarker(site,unit);
        if(!site.active||!(marker===1||marker===2))continue;
        const motion=!site.objectiveMarker&&!site.objective&&unit?this.motions.get(unit.id):null;
        const p=motion?pose(motion,this.state.width,this.time):point(cell,this.state.width);
        if(!this.visible(p))continue;
        if(!this.objectiveLibraries.has(marker)){
          const texture=document.createElement('canvas');texture.width=lib.texture.naturalWidth;texture.height=lib.texture.naturalHeight;
          const draw=texture.getContext('2d');draw.drawImage(lib.texture,0,0);draw.globalCompositeOperation='multiply';draw.fillStyle=marker===1?'#ff0000':'#ffff00';draw.fillRect(0,0,texture.width,texture.height);draw.globalCompositeOperation='destination-in';draw.drawImage(lib.texture,0,0);
          this.objectiveLibraries.set(marker,{...lib,texture});
        }
        const tinted=this.objectiveLibraries.get(marker);this.draw.save();this.draw.translate(p.x,p.y);this.draw.scale(.5,.5);
        this.api.animation(tinted,tinted.byName.get('circle'),this.time/1000*tinted.fps,0,this.draw);this.draw.restore();
      }
    }
    flag(flag,p,animated=true,imagePath=null){
      if(!flag&&!imagePath)return;
      const anchor=flagPosition(p);this.draw.save();this.draw.globalAlpha*=.5;this.api.sprite('buildings','flagpole.png',anchor.x,anchor.y,1,this.draw);this.draw.restore();
      if(imagePath){
        const image=this.api.image('extensions/'+imagePath.slice('rewrite/'.length));
        if(image.complete&&image.naturalWidth)this.draw.drawImage(image,anchor.x,anchor.y,26,15);
        return;
      }
      this.api.sprite('buildings',flag+(animated?flagFrame(this.time):1)+'.png',anchor.x,anchor.y,1,this.draw);
    }
    flags(){
      if(this.badgeOnly)return;
      for(const {site,cell,p} of this.visibleCells){
        if(!site.active||!site.owner||!site.buildingKind||site.buildingKind==='farmland'||this.stationed.has(cell))continue;
        const faction=this.factions.get(site.owner);this.flag(faction?.flag,p,false,faction?.flagImage);
      }
    }
    units() {
      const {draw,state,time}=this;
      this.visibleUnitMarkers=[];
      this.batchFarBadges=this.badgeOnly&&this.visibleUnits.length>=128;
      if(this.batchFarBadges){
        this.farBadgeUses=new Map();this.farBadgeBuilds=0;this.farBadgeBuildPixels=0;
        this.buildFarBadges=!this.api.cameraActive;
      }
      // Native movement emitters render behind the unit bodies, using HD-to-map scale.
      const activeTrails=new Set();
      if(!this.badgeOnly)for(const [id,motion] of this.motions){const unit=this.unitById.get(id);if(!unit)continue;
        const p=pose(motion,state.width,time),profile=this.api.effects?.profile(unit.profile,this.factions.get(unit.owner))||this.api.manifest.profiles[unit.profile];
        if(p.moving){
          const sea=state.cells[p.cell??unit.cell]?.sea,air=state.unitLayers&&unit.layer==='air';
          if(air){
            const surface=profile?.compositeParts?.some(part=>part.layer==='surface');
            if(surface&&!sea){activeTrails.add(id);this.api.effects?.trail(id,p.x,p.y,0,false,time,this.visible(p),this.arrivalSpeed||1);}
            if(profile?.airTrail?.effect){const q=unitPoint(state,unit,p),idAir=id+':air',trail=profile.airTrail;
              activeTrails.add(idAir);this.api.effects?.trail(idAir,q.x+p.facing*Number(trail.x||0),q.y+Number(trail.y||0),0,false,time,this.visible(q),this.arrivalSpeed||1,{...trail,facing:p.facing,layer:'air'});}
          }else{activeTrails.add(id);this.api.effects?.trail(id,p.x,p.y,Number(profile?.grade||0),sea,time,this.visible(p),this.arrivalSpeed||1);}
        }
      }
      this.api.effects?.finishTrails?.(activeTrails,time,this.badgeOnly);
      this.api.effects?.frame(draw,time,'ground',this.visibleRect);
      let units=this.visibleUnits;
      if(this.motions.size){const activeUnits=new Set(units);
        for(const id of this.motions.keys()){const unit=this.unitById.get(id);if(unit)activeUnits.add(unit);}
        units=[...activeUnits].sort((a,b)=>this.unitOrder.get(a.id)-this.unitOrder.get(b.id));}
      if(state.unitLayers)units=[...units].sort((a,b)=>Number(a.layer==='air')-Number(b.layer==='air'));
      if(!this.badgeOnly)for(const unit of units){
        const profile=this.api.manifest.profiles[unit.profile];if(!profile?.groundShadow)continue;
        const motion=this.motions.get(unit.id),p=motion?pose(motion,state.width,time):point(unit.cell,state.width);
        const facing=motion?p.facing:this.facings.get(unit.id)??(unit.facing===0?-1:1);
        if(profile.groundShadowDirectional&&facing<0){draw.save();draw.translate(p.x,p.y+3);draw.scale(-1,1);this.api.sprite('buildings',profile.groundShadow,0,0,1,draw);draw.restore();continue;}
        this.api.sprite('buildings',profile.groundShadow,p.x,p.y+3,1,draw);
      }
      for(const unit of units){
        const motion=this.motions.get(unit.id),p=unitPoint(state,unit,motion?pose(motion,state.width,time):null);
        if(!this.visible(p))continue;
        const profile=(!this.badgeOnly&&this.api.effects?.profile(unit.profile,this.factions.get(unit.owner)))||this.api.manifest.profiles[unit.profile];if(!profile)continue;
        const death=this.deaths?.get(unit.id),deathProgress=death?Math.max(0,Math.min(1,(time-death.started)/death.duration)):0;
        if(deathProgress>=1)continue;
        // Far view exits before body libraries, poses, flames, damage effects or flags are evaluated.
        if(this.badgeOnly){
          this.unitBadge(unit,p,profile,!!death,this.markerScale);
          if(!death)this.visibleUnitMarkers.push({unit,p});
          continue;
        }
        draw.save();
        const facing=motion?p.facing:this.facings.get(unit.id)??(unit.facing===0?-1:1),sea=state.cells[p.cell??unit.cell]?.sea;
        draw.save();if(death)draw.globalAlpha*=1-deathProgress;
        const arrival=this.arrivals.get(unit.id);if(arrival!=null)draw.translate(0,recruitOffset(time-arrival,this.recruitSpeed||1.15));
        if(!this.badgeOnly&&sea&&unit.category!=='naval'&&!(state.unitLayers&&unit.layer==='air'))this.api.sprite('buildings',facing>0?'transportship1.png':'transportship2.png',p.x,p.y);
        else if(!this.badgeOnly)for(const part of this.api.effects?.parts?.(profile,sea)||[profile]){
          const combat=this.combatMotions?.get(unit.id),elapsed=combat?time-combat.started-(combat.delay||0):0;
          const active=combat&&combat.part===part.part,body=active&&combat.profile?combat.profile:part;
          const lib=this.api.libraries.get(body.library);if(!lib){this.requestLibrary(body.library);continue;}
          const segment=active&&elapsed>=0?(combat?.segments.find(s=>elapsed<s.end)||combat?.segments.at(-1)):null;
          if(combat)this.unitMotions.set(unit.id,{action:'ready',playing:false});
          const idle=this.motionPose(unit,body,lib,facing,time,motion&&p.moving),dying=death&&body.motions.die?this.api.effects?.motion(body,'die',facing):null;
          const native=dying||idle.native,item=dying?lib.byName.get(dying.name||body.motions.die):segment?lib.byName.get(segment.name):idle.item;
          const tick=dying?deathProgress*Math.max(0,(item?.duration||1)-1):segment?Math.min((elapsed-segment.start)*segment.speed/1000*lib.fps,Math.max(0,(item?.duration||1)-1)):idle.tick;
          const directional=!dying&&segment?segment.directional:native?.dir==='left'||native?.dir==='right';
          draw.save();draw.translate(p.x+(part.partX||0)+facing*body.x,p.y+(part.partY||0)+body.y);draw.scale((directional?1:facing)*body.scale*.5,.5);
          this.unitAnimation(lib,item,tick);draw.restore();
        }
        draw.restore();
        this.unitBadge(unit,{x:p.x-13,y:p.y+15},profile,!!death);
        if(unit.transport&&unit.category!=='naval'&&unit.category!=='fort')this.api.sprite('buildings','ship_mark.png',p.x+19,p.y+17);
        const seaFire=state.cells[unit.cell]?.sea&&(unit.category==='naval'||unit.transport);
        if(seaFire&&unit.burning>0){const fire=this.api.libraries.get('anim_fire'),item=fire?.byName.get(['1','3','2'][unit.burning-1]);if(item){draw.save();draw.globalAlpha=.5;draw.translate(p.x,p.y);this.api.animation(fire,item,time/1000*fire.fps);draw.restore();}}
        if(!death&&unit.category==='fort'&&unit.health>0){const damaged=Math.max(0,Math.min(3,Math.floor((unit.maxHealth-unit.health)/80)));if(damaged)this.api.effects?.element?.('damaged '+damaged,p.x,p.y,time,draw);}
        const rank=Number(unit.veterancy);if(rank>0)this.api.sprite('buildings','rank_'+rank+'.png',p.x+8,p.y-8);
        if(!death)this.visibleUnitMarkers.push({unit,p});
        draw.restore();
      }
      this.api.effects?.frame(draw,time,'air',this.visibleRect);
    }
    requestLibrary(name){
      if(!this.api.loadLibrary)return;
      this.libraryRequests??=new Set();this.failedLibraries??=new Set();
      if(this.libraryRequests.has(name)||this.failedLibraries.has(name))return;
      this.libraryRequests.add(name);
      const generation=this.sceneGeneration||0;
      this.api.loadLibrary(name).then(()=>{if(generation!==(this.sceneGeneration||0))return;this.libraryRequests.delete(name);this.api.requestFrame?.();},()=>{if(generation!==(this.sceneGeneration||0))return;this.libraryRequests.delete(name);this.failedLibraries.add(name);});
    }
    unitBadge(unit,p,profile,death,scale=1){
      const {draw,state,time}=this,color=badgeColor(state,unit.owner);
      if(this.batchFarBadges&&!death&&!unit.aiControlled&&draw.globalAlpha===1){
        const badge=this.farBadge(unit,profile,color,badgeAlpha(unit,state,time));
        if(badge){draw.drawImage(badge.canvas,p.x+badge.left*scale,p.y+badge.top*scale,badge.width*scale,badge.height*scale);return;}
      }
      draw.save();
      if(scale!==1){draw.translate(p.x,p.y);draw.scale(scale,scale);p={x:0,y:0};}
      draw.globalAlpha*=death?1:badgeAlpha(unit,state,time);
      this.api.sprite('buildings','hpbar_'+color+'.png',p.x,p.y);
      const arc=!death&&this.healthArc(unit.health,unit.maxHealth);
      if(arc)draw.drawImage(arc,p.x-12,p.y-12,24,24);
      this.api.sprite(profile.mapMarkerAtlas||'buildings',profile.mapMarker||'mark_unit_'+profile.unitIndex+'.png',p.x,p.y);
      const camp=!this.badgeOnly&&this.campMark(unit.owner);
      if(camp){const height=10,width=Math.min(12,camp.width/camp.height*height);draw.drawImage(camp,p.x+9-width,p.y,width,height);}
      if(unit.aiControlled&&!death){
        const config=this.state.aiPresentation||{},badge=config.badgeImage?this.api.image(config.badgeImage.replace(/^client\//,'')):this.aiBadge();
        if(badge instanceof HTMLCanvasElement||badge.complete&&badge.naturalWidth)draw.drawImage(badge,p.x+(config.badgeX??-10),p.y+(config.badgeY??-27),config.badgeWidth||20,config.badgeHeight||12);
      }
      draw.restore();
    }
    farBadge(unit,profile,color,alpha=1){
      const revision=this.api.imageRevision||0;
      if(this.farBadgeRevision!==revision||this.farBadgeManifest!==this.api.manifest){for(const badge of this.farBadges?.values()||[])this.draw.release?.(badge.canvas);this.farBadges=new Map();this.farBadgePixels=0;this.farBadgeRevision=revision;this.farBadgeManifest=this.api.manifest;}
      const key=[color,profile.mapMarkerAtlas||'buildings',profile.mapMarker||profile.unitIndex,unit.health,unit.maxHealth,alpha].join(':');
      if(this.farBadges.has(key))return this.farBadges.get(key);
      if(!this.buildFarBadges)return null;
      const uses=(this.farBadgeUses?.get(key)||0)+1;this.farBadgeUses?.set(key,uses);
      if(uses<2||this.farBadgeBuilds>=8)return null;
      const layers=[{atlas:'buildings',name:'hpbar_'+color+'.png'},{atlas:profile.mapMarkerAtlas||'buildings',name:profile.mapMarker||'mark_unit_'+profile.unitIndex+'.png'}];
      let left=-12,top=-12,right=12,bottom=12;
      for(const layer of layers){const {name}=layer,hd=this.api.manifest.atlases[layer.atlas+'_hd']?.[name],atlas=hd?layer.atlas+'_hd':layer.atlas,sprite=hd||this.api.manifest.atlases[layer.atlas]?.[name],ratio=spritePixelRatio(sprite,hd?2:1);
        const texture=this.api.image('images/'+atlas+'.png');if(!sprite||!texture?.complete||!texture.naturalWidth)return null;
        left=Math.min(left,-sprite.refx/ratio);top=Math.min(top,-sprite.refy/ratio);right=Math.max(right,(sprite.w-sprite.refx)/ratio);bottom=Math.max(bottom,(sprite.h-sprite.refy)/ratio);
      }
      left=Math.floor(left)-1;top=Math.floor(top)-1;right=Math.ceil(right)+1;bottom=Math.ceil(bottom)+1;
      const width=right-left,height=bottom-top;if(width*height>16384)return null;
      if(this.farBadgeBuildPixels+width*height*16>256*1024)return null;
      this.farBadgeBuilds++;this.farBadgeBuildPixels+=width*height*16;
      const canvas=document.createElement('canvas');canvas.width=width*4;canvas.height=height*4;
      const draw=canvas.getContext('2d');draw.scale(4,4);draw.translate(-left,-top);draw.globalAlpha=alpha;
      this.api.sprite(layers[0].atlas,layers[0].name,0,0,1,draw);
      const arc=this.healthArc(unit.health,unit.maxHealth);if(arc)draw.drawImage(arc,-12,-12,24,24);
      this.api.sprite(layers[1].atlas,layers[1].name,0,0,1,draw);
      // One texture per complete badge prevents thousands of atlas/ring batch switches.
      while(this.farBadges.size&&(this.farBadges.size>=128||this.farBadgePixels+canvas.width*canvas.height>2*1024*1024)){
        const oldest=this.farBadges.keys().next().value,entry=this.farBadges.get(oldest);this.draw.release?.(entry.canvas);this.farBadgePixels-=entry.canvas.width*entry.canvas.height;this.farBadges.delete(oldest);}
      this.farBadgePixels+=canvas.width*canvas.height;
      const badge={canvas,left,top,width,height};this.farBadges.set(key,badge);return badge;
    }
    aiBadge(){
      const p=this.state.aiPresentation||{},key=JSON.stringify([p.badgeText,p.badgeColor,p.badgeTextColor,p.badgeBorderColor]);
      if(!this.aiBadgeCanvas||this.aiBadgeKey!==key){this.draw.release?.(this.aiBadgeCanvas);const canvas=document.createElement('canvas');canvas.width=80;canvas.height=48;const draw=canvas.getContext('2d');
        draw.fillStyle=p.badgeColor||'#343e38';draw.fillRect(0,0,80,48);draw.strokeStyle=p.badgeBorderColor||'#d8d0a2';draw.lineWidth=4;draw.strokeRect(2,2,76,44);
        const text=p.badgeText||'AI';draw.font='bold 36px sans-serif';const size=Math.min(36,36*72/Math.max(1,draw.measureText(text).width));draw.font='bold '+size+'px sans-serif';
        draw.textAlign='center';draw.textBaseline='middle';draw.fillStyle=p.badgeTextColor||'#fff4c5';draw.fillText(text,40,25);this.aiBadgeCanvas=canvas;this.aiBadgeKey=key;}
      return this.aiBadgeCanvas;
    }
    playerOrders(){
      const overlay=this.aiOverlay,config=this.state.aiPresentation||{};
      if(overlay?.skillTargets){
        const {cells,selected}=overlay.skillTargets,draw=this.draw;
        draw.save();
        for(const {cell,p} of this.visibleCells){
          const chosen=selected.has(cell);
          if(!chosen&&!cells.has(cell))continue;
          hex(draw,p.x,p.y);
          draw.fillStyle=chosen?'#25a8ff77':'#34d3ff50';
          draw.strokeStyle=chosen?'#ddf7ff':'#57ddff';
          draw.lineWidth=(chosen?3:2)/this.zoom;
          draw.fill();
          draw.stroke();
        }
        draw.restore();
        return;
      }
      if(overlay?.tasks){for(const task of overlay.tasks)this.playerTask(task,config);return;}
      this.playerTask({units:overlay?.units||[],goals:overlay?(overlay.goals||[overlay.goal]):this.selected?.aiControlled?(this.selected.aiGoals||[this.selected.aiGoal]):[],current:true},config);
    }
    playerTask(task,config){
      const draw=this.draw,selected=new Set(task.units||[]),color=task.color||config.selectionColor||'#ffe995';
      let targets=task.goals||[];
      targets=targets.filter(target=>Number.isInteger(target)&&this.state.cells[target]?.active);
      draw.save();
      draw.globalAlpha=task.current===false?.32:1;
      const distance=(a,b)=>{const r=Math.floor(a/this.state.width),s=Math.floor(b/this.state.width),q=a%this.state.width-(r-r%2)/2,t=b%this.state.width-(s-s%2)/2;return Math.max(Math.abs(q-t),Math.abs(r-s),Math.abs(q-t+r-s));};
      const line=[];for(const end of task.line||[]){if(!line.length)line.push(end);while(line[line.length-1]!==end&&line.length<513){const origin=line[line.length-1];const next=Array.from({length:6},(_,d)=>neighbor(origin,d,this.state.width,this.state.height)).filter(c=>c>=0).sort((a,b)=>distance(a,end)-distance(b,end)||a-b)[0];line.push(next);}}
      const centers=task.kind==='defend'?targets.slice(0,1):line;
      for(const {cell,p,site} of this.visibleCells){if(!site.active||!centers.length)continue;const d=Math.min(...centers.map(c=>distance(cell,c)));if(d>(task.radius??1))continue;hex(draw,p.x,p.y);draw.fillStyle=color+(d===0?'44':'18');draw.fill();if(d===0){draw.strokeStyle=color;draw.lineWidth=2/this.zoom;draw.stroke();}}
      for(const unit of this.visibleUnits)if(selected.has(unit.id)){const p=point(unit.cell,this.state.width);hex(draw,p.x,p.y);draw.fillStyle=color+'33';draw.fill();draw.strokeStyle=color;draw.lineWidth=2/this.zoom;draw.stroke();if(task.taskId)draw.drawImage(this.aiGoalNumber(task.taskId,{badgeColor:color,badgeTextColor:'#18231f'}),p.x-29,p.y-32,15/this.zoom,15/this.zoom);}
      for(const cell of Object.values(task.stations||{})){const p=point(cell,this.state.width);if(!this.visible(p))continue;draw.strokeStyle=color;draw.lineWidth=2/this.zoom;draw.beginPath();draw.moveTo(p.x-9,p.y-9);draw.lineTo(p.x+9,p.y-9);draw.lineTo(p.x+9,p.y+9);draw.lineTo(p.x-9,p.y+9);draw.closePath();draw.stroke();}
      for(let index=0;index<targets.length;index++){
        const target=targets[index];
        const end=point(target,this.state.width),units=task.units?.length?this.state.units.filter(u=>selected.has(u.id)):this.selected?[this.selected]:[];
        draw.strokeStyle=task.color||config.lineColor||'#ffdb65';draw.lineWidth=(config.lineWidth||2)/this.zoom;
        hex(draw,end.x,end.y);draw.stroke();
        // Draw separate segments: the Pixi adapter does not implement Canvas line dashes.
        const dash=(config.dashLength||8)/this.zoom;
        const starts=index?[point(targets[index-1],this.state.width)]:units.map(unit=>point(unit.cell,this.state.width));
        for(const start of starts){const dx=end.x-start.x,dy=end.y-start.y,length=Math.hypot(dx,dy);if(length<1)continue;
          draw.beginPath();for(let d=0;d<length;d+=dash*2){const until=Math.min(length,d+dash);draw.moveTo(start.x+dx*d/length,start.y+dy*d/length);draw.lineTo(start.x+dx*until/length,start.y+dy*until/length);}draw.stroke();}
        const offset=Math.sin(this.time/220)*5;
        this.api.sprite('buildings','arrow_shadow.png',end.x,end.y+5,.7,draw);
        this.api.sprite('buildings',config.arrowImage||'arrow_red.png',end.x,end.y+offset,1,draw);
        if(targets.length>1||task.taskId)draw.drawImage(this.aiGoalNumber(targets.length>1?index+1:task.taskId,{...config,badgeColor:task.color||config.badgeColor}),end.x+10,end.y-28,18,18);
        this.animated=true;
      }
      draw.restore();
    }
    aiGoalNumber(number,config){
      this.aiGoalNumbers??=new Map();
      const key=JSON.stringify([number,config.badgeColor,config.badgeTextColor]);
      if(!this.aiGoalNumbers.has(key)){
        const canvas=document.createElement('canvas');canvas.width=48;canvas.height=48;const draw=canvas.getContext('2d');
        draw.fillStyle=config.badgeColor||'#343e38';draw.fillRect(0,0,48,48);draw.fillStyle=config.badgeTextColor||'#fff4c5';draw.font='bold 32px sans-serif';draw.textAlign='center';draw.textBaseline='middle';draw.fillText(String(number),24,25);
        this.aiGoalNumbers.set(key,canvas);
      }
      return this.aiGoalNumbers.get(key);
    }
    campMark(owner){
      const text=this.projection?.abbreviation(owner);if(!text)return null;
      this.campMarks??=new Map();
      if(this.campMarkRevision!==Ew4OriginalUI.revision){for(const marker of this.campMarks.values())this.draw.release?.(marker);this.campMarks.clear();this.campMarkRevision=Ew4OriginalUI.revision;}
      if(!this.campMarks.has(text)){
        const canvas=document.createElement('canvas'),draw=canvas.getContext('2d'),font='bold 11px '+Ew4OriginalUI.fontFamily;
        draw.font=font;canvas.width=Math.ceil(draw.measureText(text).width+5)*3;canvas.height=45;
        draw.scale(3,3);draw.font=font;draw.textBaseline='alphabetic';draw.lineJoin='round';
        draw.strokeStyle='#273239';draw.lineWidth=1.6;draw.strokeText(text,2,12);
        const silver=draw.createLinearGradient(0,2,0,14);
        for(const [offset,color] of [[0,'#fcfcf4'],[.24,'#d9dfdf'],[.45,'#89989f'],[.52,'#eff4f4'],[1,'#9ca6aa']])silver.addColorStop(offset,color);
        draw.fillStyle=silver;draw.fillText(text,2,12);
        this.campMarks.set(text,canvas);
      }
      return this.campMarks.get(text);
    }
    healthArc(health,maximum){
      if(!(health>0&&maximum>0))return null;
      const hp=Math.min(health,maximum),key=hp+':'+maximum;
      if(!this.healthArcs.has(key)){
        // Supersampled transparent edges keep GPU line aliasing out of the small health ring.
        const canvas=document.createElement('canvas');canvas.width=canvas.height=96;
        const draw=canvas.getContext('2d');draw.scale(4,4);draw.beginPath();
        draw.arc(12,12,9,Math.PI,Math.PI+Math.PI*hp/maximum);draw.strokeStyle=healthColor(hp,maximum);draw.lineWidth=2.5;draw.stroke();
        if(this.healthArcs.size>=256){const oldest=this.healthArcs.keys().next().value;this.draw.release?.(this.healthArcs.get(oldest));this.healthArcs.delete(oldest);}
        this.healthArcs.set(key,canvas);
      }
      return this.healthArcs.get(key);
    }
    unitMarkers(){
      // Draw every flag after all bodies so nearby ships cannot cover them.
      const {state}=this;
      if(this.badgeOnly){
        for(const {unit,p} of this.visibleUnitMarkers||[]){
          if(!unit.commanderImage)continue;
          this.draw.save();this.draw.translate(p.x,p.y);this.draw.scale(this.markerScale,this.markerScale);
          if(unit.commanderImage){
            this.commanderMarker(unit.commanderImage+'.png',0,-13);
          }
          this.draw.restore();
        }
        return;
      }
      for(const {unit,p} of this.visibleUnitMarkers||[]){
        // Native 5335c -> 60b50 draws the effective state, including after reload.
        const morale=moraleSprite(unit.morale);
        const transition=this.moraleTransitions.get(unit.id);
        const progress=transition?Math.max(0,Math.min(1,(this.time-transition.started)/transition.duration)):1;
        if(progress<1){
          const eased=1-Math.pow(1-progress,3),draw=this.draw;
          // Keep both sprites attached to the presented unit, including during movement.
          const paint=(name,alpha,offset)=>{if(!name||alpha<=0)return;draw.save();draw.globalAlpha*=alpha;this.api.sprite('buildings',name,p.x+15,p.y-25+offset,1,draw);draw.restore();};
          paint(transition.from,1-eased,transition.direction*18*eased);
          paint(transition.to,eased,-transition.direction*24*(1-eased));
        }else if(morale)this.api.sprite('buildings',morale,p.x+15,p.y-25);
      }
      for(const {unit,p} of this.visibleUnitMarkers||[]){
        const faction=this.factions.get(unit.owner);this.flag(faction?.flag,p,flagAnimated(unit,state),faction?.flagImage);
      }
      for(const {unit,p} of this.visibleUnitMarkers||[]){
        if(unit.commanderImage){
          this.commanderMarker(unit.commanderImage+'.png',p.x,p.y-13);
        }
      }
    }
    commanderMarker(name,x,y){
      const atlas=this.api.manifest.atlases.commandermark_hd?.['board_smallgenerals.png']?'commandermark_hd':'commandermark';
      const rect=this.api.manifest.atlases[atlas]?.['board_smallgenerals.png'];if(!rect)return;
      const ratio=spritePixelRatio(rect,atlas.endsWith('_hd')?2:1),board=this.api.image('images/'+atlas+'.png');
      if(!board?.complete||!board.naturalWidth)return;
      this.prepareCommanderPortraits();
      if(!this.commanderMarkers.has(name)){
        const canvas=document.createElement('canvas'),density=6,width=rect.w/ratio,height=rect.h/ratio;
        canvas.width=Math.ceil(width*density);canvas.height=Math.ceil(height*density);
        const draw=canvas.getContext('2d');draw.scale(density,density);
        draw.drawImage(board,rect.x,rect.y,rect.w,rect.h,0,0,width,height);
        // The original white disk is centred at (14.5,13.25), not at the
        // pointer's reference point. HD's refx differs by half a logical pixel.
        // Compose the pointer first and the full 22px portrait over it once.
        this.commanderPortrait(name,width/2,13.25,draw);
        this.commanderMarkers.set(name,canvas);
      }
      const canvas=this.commanderMarkers.get(name);
      this.draw.drawImage(canvas,0,0,canvas.width,canvas.height,x-rect.refx/ratio,y-rect.refy/ratio,rect.w/ratio,rect.h/ratio);
    }
    prepareCommanderPortraits(){
      const revision=this.api.imageRevision||0;
      if(this.portraitRevision!==revision||this.portraitManifest!==this.api.manifest){
        for(const canvas of this.portraits?.values()||[])this.draw.release?.(canvas);
        for(const canvas of this.commanderMarkers?.values()||[])this.draw.release?.(canvas);
        this.commanderMarkers=new Map();
        this.portraits=new Map();this.portraitRevision=revision;this.portraitManifest=this.api.manifest;
      }
    }
    commanderPortrait(name,x,y,target=this.draw){
      this.prepareCommanderPortraits();
      const custom=this.api.portrait?.(name);
      if(custom){target.save();target.beginPath();target.arc(x,y,11,0,Math.PI*2);target.clip();target.drawImage(custom,x-11,y-11,22,22);target.restore();return;}
      // Native 641bc draws the dedicated commandermark sprite, not the
      // square dialogue/academy bust from commanders2_hd. Keep its head crop.
      const atlas=this.api.manifest.atlases.commandermark_hd?.[name]?'commandermark_hd':'commandermark';
      const rect=this.api.manifest.atlases[atlas]?.[name],texture=rect?this.api.image('images/'+atlas+'.png'):null;
      const sharp=texture?.complete&&texture.naturalWidth,key=name+(sharp?'@hd':'@small');
      if(!this.portraits.has(key)){
        const canvas=document.createElement('canvas');canvas.width=132;canvas.height=132;
        const draw=canvas.getContext('2d');draw.scale(6,6);draw.beginPath();draw.arc(11,11,11,0,Math.PI*2);draw.clip();
        if(sharp)draw.drawImage(texture,rect.x,rect.y,rect.w,rect.h,0,0,22,22);
        else this.api.sprite('commandermark',name,11,11,1,draw);
        this.portraits.set(key,canvas);
      }
      target.drawImage(this.portraits.get(key),x-11,y-11,22,22);
    }
    unitAnimation(lib,item,tick){
      if(!item)return;
      if(!this.unitLibraryIds.has(lib))this.unitLibraryIds.set(lib,this.nextLibraryId++);
      const frame=Math.floor(tick)%item.duration,key=this.unitLibraryIds.get(lib)+':'+item.name+':'+frame;
      let cached=this.unitFrames.get(key);
      if(this.draw.gpu){
        if(!cached?.pose){const pose=new Ew4Pixi.Pose();this.api.animation(lib,item,tick,0,pose);cached={lib,pose,pixels:0};this.unitFrames.set(key,cached);while(this.unitFrames.size>1024)this.unitFrames.delete(this.unitFrames.keys().next().value);}
        cached.pose.replay(this.draw);return;
      }
      if(cached?.lib!==lib){
        const bounds=animationBounds(lib,item,tick);if(!bounds)return;
        const ratio=lib.pixelRatio||1,density=2,left=Math.floor(bounds.left/ratio)-1,top=Math.floor(bounds.top/ratio)-1;
        const width=Math.ceil(bounds.right/ratio)-left+1,height=Math.ceil(bounds.bottom/ratio)-top+1;
        const canvas=document.createElement('canvas');canvas.width=width*density;canvas.height=height*density;
        if(canvas.width>2048||canvas.height>2048){this.api.animation(lib,item,tick);return;}
        const draw=canvas.getContext('2d');draw.scale(density,density);draw.translate(-left,-top);this.api.animation(lib,item,tick,0,draw);
        const pixels=canvas.width*canvas.height;
        while(this.unitFramePixels+pixels>8*1024*1024&&this.unitFrames.size){const oldest=this.unitFrames.keys().next().value;this.unitFramePixels-=this.unitFrames.get(oldest).pixels;this.unitFrames.delete(oldest);}
        cached={lib,canvas,left,top,width,height,pixels};this.unitFrames.set(key,cached);this.unitFramePixels+=pixels;
      }
      this.draw.drawImage(cached.canvas,cached.left,cached.top,cached.width,cached.height);
    }
    cityLabelLayout() {
      const zoom=Math.pow(1.1,Math.floor(Math.log(this.zoom)/Math.log(1.1))),scale=Math.max(1,this.detailScale/zoom);
      const metricsKey=[this.api.cityLanguage||'en',Ew4OriginalUI.revision].join(':');
      if(this.cityMetricsKey!==metricsKey||this.cityMetricsMap!==this.map){this.cityMetrics=new Map();this.cityMetricsKey=metricsKey;this.cityMetricsMap=this.map;this.cityLayout=null;}
      const key=[zoom,this.detailScale,this.selection?.cell??''].join(':');
      if(this.cityLayout?.key===key)return this.cityLayout;
      if(this.api.cameraActive&&this.cityLayout?.selection===this.selection?.cell&&this.cityLayout?.detailScale===this.detailScale){
        this.scheduleGroundDetail();
        return this.cityLayout;
      }
      const bounds=cameraBounds(this.state,this.map),bins=new Map(),rows=[],step=128*scale;
      const priority=cell=>{const c=this.state.cells[cell];return (this.selection?.cell===cell?10000:0)+(c.buildingKind==='city'?100+Number(c.buildingLevel||1)*10:0);};
      const ordered=[...this.namedSites].sort((a,b)=>priority(b.cell)-priority(a.cell)||a.cell-b.cell);
      for(const {cell,p} of ordered){
        const site=this.state.cells[cell],metricKey=cell+':'+site.name;
        if(!this.cityMetrics.has(metricKey))this.cityMetrics.set(metricKey,this.api.cityLabelSize(site.name,cell));
        const size=this.cityMetrics.get(metricKey),width=size.width*scale,height=size.height*scale;
        const x=Math.max(bounds.left,Math.min(bounds.left+bounds.width-width,p.x-width/2));
        const y=p.y+29+height<=bounds.top+bounds.height?p.y+29:Math.max(bounds.top,p.y-29-height);
        const box={left:x-4*scale,top:y-3*scale,right:x+width+4*scale,bottom:y+height+3*scale};
        const keys=[];let blocked=false;
        for(let by=Math.floor(box.top/step);by<=Math.floor(box.bottom/step);by++)for(let bx=Math.floor(box.left/step);bx<=Math.floor(box.right/step);bx++){
          const k=bx+':'+by;keys.push(k);
          if((bins.get(k)||[]).some(b=>box.left<b.right&&box.right>b.left&&box.top<b.bottom&&box.bottom>b.top))blocked=true;
        }
        if(blocked)continue;
        rows.push({cell,p,box});
        for(const k of keys){if(!bins.has(k))bins.set(k,[]);bins.get(k).push(box);}
      }
      this.cityLayout={key,rows,index:new SpatialIndex(rows,row=>row.box),selection:this.selection?.cell,detailScale:this.detailScale};
      return this.cityLayout;
    }
    cityLabelLayer({draw,visibleRect,zoom,detailScale=1}) {
      // A retained map can redraw city labels with the same layout, density
      // and per-frame scale used in battle, without rebuilding its terrain.
      Object.assign(this,{draw,visibleRect,zoom,detailScale,markerScale:detailScale/zoom});
      this.labels();this.scheduleCityLabels();
    }
    labels() {
      const {draw,state}=this;
      const scale=Math.max(1,this.markerScale),density=Math.max(1,Math.min(4,Math.ceil(draw.getTransform().a*scale/2)));
      const bounds=cameraBounds(state,this.map);
      const wanted=new Set();this.pendingCityLabels??=new Map();
      for(const {cell:i,p} of this.cityLabelLayout().index.query(this.visibleRect)){
        const c=state.cells[i];
        const key=i+':'+c.name+':'+density;
        wanted.add(key);
        if(!this.cityLabels.has(key)){
          if(this.api.cameraActive||this.pendingCityLabels.has(key)){this.pendingCityLabels.set(key,{name:c.name,cell:i,density});continue;}
          this.cacheCityLabel(key,c.name,i,density);
        }
        const label=this.cityLabels.get(key);
        if(draw.gpu&&this.api.cameraActive&&draw.sources&&!draw.sources.has(label)){this.pendingCityLabels.set(key,{name:c.name,cell:i,density});continue;}
        const width=label.width/density/2*scale,height=label.height/density/2*scale;
        // Text stays legible at distance, but its anchor stays on the building.
        const x=Math.max(bounds.left,Math.min(bounds.left+bounds.width-width,p.x-width/2));
        const y=p.y+29+height<=bounds.top+bounds.height?p.y+29:Math.max(bounds.top,p.y-29-height);
        draw.drawImage(label,x,y,width,height);}
      for(const key of this.pendingCityLabels.keys())if(!wanted.has(key))this.pendingCityLabels.delete(key);
    }
    cacheCityLabel(key,name,cell,density){
      if(this.cityLabels.size>=1024){const oldest=this.cityLabels.keys().next().value;this.draw.release?.(this.cityLabels.get(oldest));this.cityLabels.delete(oldest);}
      this.cityLabels.set(key,this.api.cityLabel(name,cell,density).firstElementChild);
    }
    grid() {
      if(!this.showGrid)return;
      this.draw.strokeStyle='#33333360';this.draw.lineWidth=.7/this.zoom;
      for(const {site,p} of this.visibleCells){if(!site.active)continue;
        hex(this.draw,p.x,p.y);this.draw.stroke();
      }
    }
    highlights() {
      const range=new Set(this.selection?.range),targets=new Set(this.selection?.targets);
      for(const {site:c,cell:i,p} of this.visibleCells){if(!c.active)continue;
        if(range.has(i)&&i!==this.selection.cell&&(this.state.unitLayers||!this.stationed.has(i))){
          const q=movementPoint(this.state,this.selected,i);
          if(this.state.unitLayers&&this.selected?.layer==='air'){
            const d=this.draw;d.save();d.lineCap='round';d.lineJoin='round';
            // Both endpoints describe one destination: elevated aircraft cue
            // and the centre of the actual logical ground hex.
            d.beginPath();d.moveTo(q.x,q.y+5);d.lineTo(p.x,p.y-5);
            d.strokeStyle='rgba(29,43,40,.75)';d.lineWidth=3/this.zoom;d.stroke();
            d.strokeStyle='rgba(246,246,224,.9)';d.lineWidth=1.3/this.zoom;d.stroke();
            d.beginPath();d.moveTo(p.x,p.y-5);d.lineTo(p.x+7,p.y);d.lineTo(p.x,p.y+5);d.lineTo(p.x-7,p.y);d.closePath();
            d.fillStyle='rgba(29,43,40,.12)';d.fill();d.strokeStyle='rgba(244,243,215,.45)';d.lineWidth=1.5/this.zoom;d.stroke();d.restore();
          }
          this.api.sprite('buildings','move.png',q.x,q.y);
        }
        if(targets.has(i)&&!this.state.unitLayers)this.api.sprite('buildings','attack.png',p.x,p.y);
      }
      if(this.state.unitLayers)for(const id of this.selection?.targetUnits||[]){const unit=this.unitById.get(id);if(unit){const p=interactionPoint(this.state,unit);this.api.sprite('buildings','attack.png',p.x,p.y);}}
      const preview=this.pendingSelection;
      const highlight=preview||this.selection,unit=preview?preview.unit:this.selected;
      if(highlight){const p=this.state.unitLayers&&unit?interactionPoint(this.state,unit):point(highlight.cell,this.state.width);let lib=this.api.libraries.get('choose');
        if(lib&&selectionHostile(this.state,highlight.cell,this.state.unitLayers?unit?.id:null)){
          if(this.redChoose?.source!==lib.texture){
            const texture=document.createElement('canvas');texture.width=lib.texture.naturalWidth;texture.height=lib.texture.naturalHeight;
            const d=texture.getContext('2d');d.drawImage(lib.texture,0,0);d.globalCompositeOperation='multiply';d.fillStyle='#ff0000';d.fillRect(0,0,texture.width,texture.height);d.globalCompositeOperation='destination-in';d.drawImage(lib.texture,0,0);
            this.redChoose={...lib,texture,source:lib.texture};
          }lib=this.redChoose;
        }
        const item=lib?.byName.get('choose'),tick=this.time/1000*(lib?.fps||24);
        const b=lib?animationBounds(lib,item,tick):null,ratio=lib?.pixelRatio||1;
        this.draw.save();this.draw.translate(p.x-(b?(b.left+b.right)/(2*ratio):0),p.y-(b?(b.top+b.bottom)/(2*ratio):0));this.api.animation(lib,item,tick);this.draw.restore();}
    }
    tutorialArrow() {
      const cell=this.tutorialCell;
      if(!Number.isInteger(cell)||!this.state.cells[cell]?.active)return;
      const p=point(cell,this.state.width);if(!this.visible(p))return;
      // Native 184e30 draws a separate map arrow for the pending wait-area target.
      const owner=this.state.cells[cell].owner;
      const color=owner&&owner!==this.state.playerFaction?'red':'blue';
      const offset=this.tutorialArrowMotion?.offset||0;
      this.api.sprite('buildings','arrow_shadow.png',p.x-offset*.5,p.y+offset*.5,.7,this.draw);
      this.api.sprite('buildings','arrow_'+color+'.png',p.x,p.y+offset,1,this.draw);
    }
    visible(p,padding=120) {const r=this.visibleRect;return p.x>=r.left-padding&&p.x<=r.left+r.width+padding&&p.y>=r.top-padding&&p.y<=r.top+r.height+padding;}
  }
  root.Ew4Battlefield=Object.freeze({point,unitPoint,attackFacing,interactionPoint,movementPoint,hitAirUnit,spritePixelRatio,spriteSample,neighbor,cameraBounds,hex,textPath,pathLettering,mapLabelBounds,advanceMotions,pose,badgeAlpha,badgeColor,selectionHostile,recruitSpeed,recruitDuration,recruitOffset,advanceTutorialArrow,flagFrame,flagAnimated,healthColor,flagPosition,moraleSprite,objectiveMarker,terrainRows,animationBounds,SpatialIndex,Renderer});
})(globalThis);
