'use strict';
(function(root){
  const corners=[[0,-36],[32,-18],[32,18],[0,36],[-32,18],[-32,-18]];
  function drawFlag(render,draw,faction,x,y,scale,time){
    if(faction?.flag)render.sprite('buildings',faction.flag+Ew4Battlefield.flagFrame(time)+'.png',x-13*scale,y-8*scale,scale,draw);
  }
  class Picker{
    constructor(canvas,api){
      this.canvas=canvas;this.api=api;
      const picker=this,render=Object.create(api.render);
      Object.defineProperty(render,'cameraActive',{get:()=>picker.cameraActive});
      render.requestFrame=()=>{picker.sceneRevision=(picker.sceneRevision||0)+1;picker.api.requestFrame();};
      this.renderer=new Ew4Battlefield.Renderer(render);
      this.pointers=new Map();this.markers=[];this.generation=0;this.enabled=false;this.inputUntil=0;
      this.emptyMotion=new Map();this.stats={sceneBuilds:0,frames:0,retainedFrames:0,skippedFrames:0};
      canvas.addEventListener('pointerdown',e=>{
        if(!this.enabled||this.api.blocked?.()||e.button!==0)return;e.preventDefault();canvas.setPointerCapture(e.pointerId);
        this.zoomTarget=null;const p=this.local(e);this.pointers.set(e.pointerId,p);this.dragged=this.pointers.size>1;
        this.gesture();
      });
      canvas.addEventListener('pointermove',e=>{
        if(!this.enabled||!this.pointers.has(e.pointerId))return;e.preventDefault();
        this.pointers.set(e.pointerId,this.local(e));
        const points=[...this.pointers.values()],a=points[0],b=points[1];
        const mid=b?{x:(a.x+b.x)/2,y:(a.y+b.y)/2}:a;
        const distance=b?Math.hypot(a.x-b.x,a.y-b.y):0;
        if(Math.hypot(mid.x-this.origin.x,mid.y-this.origin.y)>6||b)this.dragged=true;
        const zoom=this.limitZoom(b?this.startView.zoom*distance/Math.max(1,this.startDistance):this.startView.zoom);
        this.view={x:this.anchor.x-(mid.x-this.width/2)/zoom,y:this.anchor.y-(mid.y-this.height/2)/zoom,zoom};
        this.clamp();this.api.requestFrame();
      });
      const finish=e=>{
        if(!this.pointers.has(e.pointerId))return;
        const click=this.pointers.size===1&&!this.dragged&&e.type==='pointerup',p=this.local(e);
        this.pointers.delete(e.pointerId);
        if(click)this.pick(p);
        this.dragged=true;this.gesture();this.cameraChanged();
      };
      for(const type of ['pointerup','pointercancel','lostpointercapture'])canvas.addEventListener(type,finish);
      canvas.addEventListener('wheel',e=>{if(!this.enabled||this.api.blocked?.())return;e.preventDefault();this.zoom(Math.exp(-Math.max(-100,Math.min(100,e.deltaY))*.002),this.local(e),true);},{passive:false});
    }
    local(e){const r=this.canvas.getBoundingClientRect();return {x:(e.clientX-r.left)*this.canvas.clientWidth/r.width,y:(e.clientY-r.top)*this.canvas.clientHeight/r.height};}
    world(p){return {x:this.view.x+(p.x-this.width/2)/this.view.zoom,y:this.view.y+(p.y-this.height/2)/this.view.zoom};}
    get cameraActive(){return this.pointers.size>0||!!this.zoomTarget||performance.now()<this.inputUntil;}
    cameraChanged(){
      this.inputUntil=performance.now()+280;clearTimeout(this.settleTimer);
      this.settleTimer=setTimeout(()=>{this.settleTimer=0;this.api.requestFrame();},300);
      this.api.requestFrame();
    }
    gesture(){
      if(!this.pointers.size)return;const [a,b]=this.pointers.values();
      this.origin=b?{x:(a.x+b.x)/2,y:(a.y+b.y)/2}:a;
      this.anchor=this.world(this.origin);this.startView={...this.view};this.startDistance=b?Math.hypot(a.x-b.x,a.y-b.y):0;
    }
    limitZoom(value){
      // The whole viewport must stay inside the painted map, at every aspect ratio.
      const min=Math.max(this.width/this.bounds.width,this.height/this.bounds.height);
      return Math.max(min,Math.min(Math.max(1.5,min*12),value));
    }
    clamp(){
      const bounds=this.bounds;
      const zoom=this.limitZoom(this.view.zoom);
      const axis=(value,start,size,screen)=>screen/zoom>=size?start+size/2:Math.max(start+screen/zoom/2,Math.min(start+size-screen/zoom/2,value));
      this.view={x:axis(this.view.x,bounds.left,bounds.width,this.width),y:axis(this.view.y,bounds.top,bounds.height,this.height),zoom};
    }
    zoom(factor,p={x:this.width/2,y:this.height/2},smooth=false){
      if(!this.enabled)return;
      const shown=this.view;if(smooth)this.view={...(this.zoomTarget||shown)};
      const anchor=this.world(p);this.view.zoom*=factor;this.clamp();
      this.view.x=anchor.x-(p.x-this.width/2)/this.view.zoom;this.view.y=anchor.y-(p.y-this.height/2)/this.view.zoom;
      this.clamp();
      if(smooth){if(!this.zoomTarget)this.zoomTime=performance.now();this.zoomTarget=this.view;this.view=shown;}else this.zoomTarget=null;
      this.cameraChanged();
    }
    advanceCamera(){
      if(!this.zoomTarget)return;
      const now=performance.now(),dt=Math.min(32,Math.max(1,now-(this.zoomTime??now-16))),a=1-Math.exp(-dt/55),target=this.zoomTarget;
      this.zoomTime=now;
      this.view={x:this.view.x+(target.x-this.view.x)*a,y:this.view.y+(target.y-this.view.y)*a,
        zoom:this.view.zoom*Math.exp(Math.log(target.zoom/this.view.zoom)*a)};
      if(Math.abs(Math.log(target.zoom/this.view.zoom))<.0002&&Math.hypot(target.x-this.view.x,target.y-this.view.y)*target.zoom<.05){this.view=target;this.zoomTarget=null;}
      this.clamp();this.api.requestFrame();
    }
    fit(){if(!this.enabled)return;const fit=this.fitBounds||this.bounds;this.view={x:fit.left+fit.width/2,y:fit.top+fit.height/2,zoom:Math.min(this.width/fit.width,this.height/fit.height)*.90};this.clamp();this.api.requestFrame();}
    async open(state){
      this.close();const generation=this.generation;this.state=state;this.map=this.api.render.manifest.maps[state.map];
      this.bounds=Ew4Battlefield.cameraBounds(state,this.map);this.width=this.canvas.clientWidth;this.height=this.canvas.clientHeight;
      const eligible=new Set(state.factions.filter(f=>f.playable).map(f=>f.id));
      const land=state.cells.flatMap((c,i)=>eligible.has(c.owner)&&c.active&&!c.sea?[Ew4Battlefield.point(i,state.width)]:[]);
      this.fitBounds=land.length?{left:Math.min(...land.map(p=>p.x))-32,top:Math.min(...land.map(p=>p.y))-36,
        width:Math.max(...land.map(p=>p.x))-Math.min(...land.map(p=>p.x))+64,height:Math.max(...land.map(p=>p.y))-Math.min(...land.map(p=>p.y))+72}:this.bounds;
      const fit=this.fitBounds||this.bounds;
      this.view={x:fit.left+fit.width/2,y:fit.top+fit.height/2,zoom:Math.min(this.width/fit.width,this.height/fit.height)*.90};this.clamp();
      const a=this.world({x:-128,y:-128}),b=this.world({x:this.width+128,y:this.height+128});
      const tiles=this.map.tiles.filter(t=>t.x<b.x&&t.y<b.y&&t.x+t.width>a.x&&t.y+t.height>a.y);
      const files=[...tiles.map(t=>t.file),'images/map_pt@2x.png',this.api.render.manifest.mapDrawing?.borderTexture,
        'images/tiles.png','images/tiles_hd.png','images/buildings.png','images/buildings_hd.png'].filter(Boolean);
      await Promise.all(files.map(this.api.loadImage));
      if(generation!==this.generation)return;
      // Only the displayed terrain needs masks. The battlefield renderer builds
      // them lazily; a full-map prewarm blocked entry for every distant coast.
      this.flags=new Map(state.factions.map(f=>[f.id,f]));
      this.enabled=true;this.fit();
    }
    close(){this.generation++;this.enabled=false;this.pointers.clear();clearTimeout(this.settleTimer);this.settleTimer=0;this.zoomTarget=null;this.renderer.releaseScene();this.state=null;this.markers=[];this.selected=null;this.selectionEdges=null;this.selectionOwner=null;this.scene=null;this.overview=null;this.sceneCanvas=null;this.frameKey=null;}
    select(id){this.selected=id;this.frameKey=null;this.api.requestFrame();}
    pick(p){
      if(this.api.blocked?.())return;
      const marker=this.markers.filter(m=>Math.abs(m.x-p.x)<=20&&Math.abs(m.y-p.y)<=18)
        .sort((a,b)=>(a.x-p.x)**2+(a.y-p.y)**2-((b.x-p.x)**2+(b.y-p.y)**2))[0];
      if(marker){this.selected=marker.id;this.api.requestFrame();this.api.choose(marker.id);return;}
      const q=this.world(p),row=Math.round((q.y+18)/54);let best=-1,distance=Infinity;
      for(let r=row-1;r<=row+1;r++)for(let c=Math.round((q.x-(r%2)*32)/64)-1;c<=Math.round((q.x-(r%2)*32)/64)+1;c++){
        if(r<0||c<0||r>=this.state.height||c>=this.state.width)continue;
        const cell=r*this.state.width+c,a=Ew4Battlefield.point(cell,this.state.width),d=(a.x-q.x)**2+(a.y-q.y)**2;
        if(d<distance){best=cell;distance=d;}
      }
      const site=this.state.cells[best];if(distance<=36*36&&site?.active&&!site.sea&&this.state.factions.some(f=>f.id===site.owner&&f.playable)){this.selected=site.owner;this.api.requestFrame();this.api.choose(site.owner);}
    }
    drawSelection(draw,rect){
      if(!this.selected)return;
      if(this.selectionOwner!==this.selected){
        this.selectionOwner=this.selected;this.selectionEdges=[];
        const edges=[[1,2],[2,3],[3,4],[4,5],[5,0],[0,1]];
        this.state.cells.forEach((site,cell)=>{
          if(!site.active||site.owner!==this.selected||site.sea)return;
          const p=Ew4Battlefield.point(cell,this.state.width);
          for(let d=0;d<6;d++){
            const n=Ew4Battlefield.neighbor(cell,d,this.state.width,this.state.height);
            if(this.state.cells[n]?.owner===site.owner)continue;
            const [u,v]=edges[d].map(i=>corners[i]);
            this.selectionEdges.push([p.x+u[0],p.y+u[1],p.x+v[0],p.y+v[1]]);
          }
        });
      }
      draw.strokeStyle='#ffe39c';draw.lineWidth=2/this.view.zoom;draw.beginPath();
      for(const [x1,y1,x2,y2] of this.selectionEdges){
        if(Math.max(x1,x2)<rect.left||Math.min(x1,x2)>rect.left+rect.width||Math.max(y1,y2)<rect.top||Math.min(y1,y2)>rect.top+rect.height)continue;
        draw.moveTo(x1,y1);draw.lineTo(x2,y2);
      }
      draw.stroke();
    }
    sceneContentKey(){return [this.api.render.imageRevision||0,root.Ew4OriginalUI?.revision||0,this.api.render.geographicLanguage].join(':');}
    retainedScene(w,h,ratio,time){
      const content=this.sceneContentKey(),old=this.scene,view=this.view,active=this.renderer.api.cameraActive;
      // Input must never trigger the expensive map renderer. The first scene
      // retains the whole map so zooming out or crossing an old viewport can
      // fall back to it; asset/label changes are applied after input settles.
      for(const cached of active?[old,this.overview]:[old]){
        if(!cached||(!active&&(cached.content!==content||cached.w!==w||cached.h!==h||cached.ratio!==ratio)))continue;
        const scale=view.zoom/cached.zoom;
        const x=w/2+(cached.x-view.x)*view.zoom-(cached.w/2+cached.marginX)*scale;
        const y=h/2+(cached.y-view.y)*view.zoom-(cached.h/2+cached.marginY)*scale;
        if(x<=.001&&y<=.001&&x+cached.width*scale>=w-.001&&y+cached.height*scale>=h-.001&&
          (active||(!cached.active&&cached.zoom===view.zoom&&cached.x===view.x&&cached.y===view.y))){
          this.stats.retainedFrames++;return {canvas:cached.canvas,x,y,width:cached.width*scale,height:cached.height*scale};
        }
      }
      // Retain a margin around the viewport just as the in-game ground cache
      // does. Flags remain a separate live layer, so idle animation never
      // traverses terrain, buildings, borders or city-label layout again.
      const maxPixels=8*1024*1024,marginPixels=Math.floor(ratio*Math.max(0,Math.min(192,Math.min(w,h)*.25,
        (Math.sqrt((w-h)**2+4*maxPixels/(ratio*ratio))-w-h)/4))),margin=marginPixels/ratio;
      const full=!this.overview,bounds=this.bounds;
      const marginX=full?Math.max(margin,Math.ceil((Math.max(view.x-bounds.left,bounds.left+bounds.width-view.x)*view.zoom-w/2)*ratio+2)/ratio):margin;
      const marginY=full?Math.max(margin,Math.ceil((Math.max(view.y-bounds.top,bounds.top+bounds.height-view.y)*view.zoom-h/2)*ratio+2)/ratio):margin;
      const pw=Math.round(w*ratio)+Math.round(marginX*ratio)*2,ph=Math.round(h*ratio)+Math.round(marginY*ratio)*2;
      const width=pw/ratio,height=ph/ratio,canvas=this.sceneCanvas&&this.sceneCanvas!==this.overview?.canvas?this.sceneCanvas:document.createElement('canvas');this.sceneCanvas=canvas;
      if(canvas.width!==pw||canvas.height!==ph){canvas.width=pw;canvas.height=ph;}
      const draw=canvas.getContext('2d');draw.setTransform(ratio,0,0,ratio,0,0);draw.fillStyle='#688e91';draw.fillRect(0,0,width,height);
      draw.save();draw.translate(w/2+marginX,h/2+marginY);draw.scale(view.zoom,view.zoom);draw.translate(-view.x,-view.y);
      const a=this.world({x:-marginX,y:-marginY}),b=this.world({x:w+marginX,y:h+marginY});
      this.renderer.frame({draw,state:this.state,map:this.map,previewOnly:true,showCityLabels:false,visibleRect:{left:a.x,top:a.y,width:b.x-a.x,height:b.y-a.y},
        zoom:view.zoom,detailScale:1,showGrid:false,motions:this.emptyMotion,facings:this.emptyMotion,arrivals:this.emptyMotion,deaths:this.emptyMotion,combatMotions:this.emptyMotion},time);
      draw.restore();this.stats.sceneBuilds++;
      this.scene={content:this.sceneContentKey(),canvas,w,h,ratio,width,height,marginX,marginY,active,...view};
      if(full)this.overview=this.scene;
      return {canvas,x:-marginX,y:-marginY,width,height};
    }
    frame(time){
      if(!this.enabled)return;const w=this.canvas.clientWidth,h=this.canvas.clientHeight;
      if(!(w>0&&h>0))return;
      if(w!==this.width||h!==this.height){this.width=w;this.height=h;this.clamp();this.gesture();}
      this.advanceCamera();
      // Menu coordinates are logical pixels and the whole menu can be enlarged
      // by CSS. Rasterize at displayed device density, not that smaller layout.
      const rect=this.canvas.getBoundingClientRect(),ratio=(devicePixelRatio||1)*Math.max(rect.width/w,rect.height/h),draw=this.canvas.getContext('2d');
      const key=[w,h,ratio,this.view.x,this.view.y,this.view.zoom,this.sceneContentKey(),this.selected,this.sceneRevision||0,this.renderer.cityLabels.size,this.api.render.cityLanguage,this.renderer.api.cameraActive,Ew4Battlefield.flagFrame(time)].join(':');
      if(this.frameKey===key){this.stats.skippedFrames++;return;}this.frameKey=key;this.stats.frames++;
      if(this.canvas.width!==Math.round(w*ratio)||this.canvas.height!==Math.round(h*ratio)){this.canvas.width=Math.round(w*ratio);this.canvas.height=Math.round(h*ratio);}
      draw.setTransform(ratio,0,0,ratio,0,0);draw.fillStyle='#688e91';draw.fillRect(0,0,w,h);
      const scene=this.retainedScene(w,h,ratio,time);
      // Copy the settled bitmap one device pixel to one device pixel. A
      // fractional margin or a second scale pass softens every map label.
      draw.setTransform(1,0,0,1,0,0);
      draw.drawImage(scene.canvas,Math.round(scene.x*ratio),Math.round(scene.y*ratio),Math.round(scene.width*ratio),Math.round(scene.height*ratio));
      draw.setTransform(ratio,0,0,ratio,0,0);
      draw.save();draw.translate(w/2,h/2);draw.scale(this.view.zoom,this.view.zoom);draw.translate(-this.view.x,-this.view.y);
      const a=this.world({x:0,y:0}),b=this.world({x:w,y:h});
      const visibleRect={left:a.x,top:a.y,width:b.x-a.x,height:b.y-a.y};
      this.drawSelection(draw,visibleRect);
      this.renderer.cityLabelLayer({draw,zoom:this.view.zoom,detailScale:1,visibleRect});
      draw.restore();this.markers=[];
      for(const f of this.state.factions){if(!f.playable||f.center==null)continue;
        const p=Ew4Battlefield.point(f.center,this.state.width),x=(p.x-this.view.x)*this.view.zoom+w/2,y=(p.y-this.view.y)*this.view.zoom+h/2;
        if(x<-40||y<-40||x>w+40||y>h+40)continue;
        this.markers.push({id:f.id,x,y});const flag=this.flags.get(f.id),selected=f.id===this.selected;
        if(selected){draw.strokeStyle='#ffe39c';draw.lineWidth=2;draw.strokeRect(x-18,y-13,36,26);}
        drawFlag(this.api.render,draw,flag,x,y,.90,time);
      }
    }
  }
  root.Ew4ConquestPicker={Picker,drawFlag};
})(globalThis);
