'use strict';
(function(root){
  const corners=[[0,-36],[32,-18],[32,18],[0,36],[-32,18],[-32,-18]];
  function drawFlag(render,draw,faction,x,y,scale,time){
    if(faction?.flag)render.sprite('buildings',faction.flag+Ew4Battlefield.flagFrame(time)+'.png',x-13*scale,y-8*scale,scale,draw);
  }
  class Picker{
    constructor(canvas,api){
      this.canvas=canvas;this.api=api;this.renderer=new Ew4Battlefield.Renderer(api.render);
      this.pointers=new Map();this.markers=[];this.generation=0;this.enabled=false;
      canvas.addEventListener('pointerdown',e=>{
        if(!this.enabled||this.api.blocked?.()||e.button!==0)return;e.preventDefault();canvas.setPointerCapture(e.pointerId);
        const p=this.local(e);this.pointers.set(e.pointerId,p);this.dragged=this.pointers.size>1;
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
        this.dragged=true;this.gesture();
      };
      for(const type of ['pointerup','pointercancel','lostpointercapture'])canvas.addEventListener(type,finish);
      canvas.addEventListener('wheel',e=>{if(!this.enabled||this.api.blocked?.())return;e.preventDefault();this.zoom(Math.exp(-Math.max(-100,Math.min(100,e.deltaY))*.002),this.local(e));},{passive:false});
    }
    local(e){const r=this.canvas.getBoundingClientRect();return {x:(e.clientX-r.left)*this.canvas.clientWidth/r.width,y:(e.clientY-r.top)*this.canvas.clientHeight/r.height};}
    world(p){return {x:this.view.x+(p.x-this.width/2)/this.view.zoom,y:this.view.y+(p.y-this.height/2)/this.view.zoom};}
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
    zoom(factor,p={x:this.width/2,y:this.height/2}){
      if(!this.enabled)return;const anchor=this.world(p);this.view.zoom*=factor;this.clamp();
      this.view.x=anchor.x-(p.x-this.width/2)/this.view.zoom;this.view.y=anchor.y-(p.y-this.height/2)/this.view.zoom;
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
      const files=[...this.map.tiles.map(t=>t.file),'images/map_pt@2x.png',this.api.render.manifest.mapDrawing?.borderTexture,
        'images/tiles.png','images/tiles_hd.png','images/buildings.png','images/buildings_hd.png'].filter(Boolean);
      await Promise.all(files.map(this.api.loadImage));
      if(generation!==this.generation)return;
      await this.renderer.prewarm(state,this.map,this.bounds);if(generation!==this.generation)return;
      this.flags=new Map(state.factions.map(f=>[f.id,f]));
      this.enabled=true;this.fit();
    }
    close(){this.generation++;this.enabled=false;this.pointers.clear();this.renderer.releaseScene();this.state=null;this.markers=[];this.selected=null;}
    select(id){this.selected=id;this.api.requestFrame();}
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
    frame(time){
      if(!this.enabled)return;const w=this.canvas.clientWidth,h=this.canvas.clientHeight;
      if(!(w>0&&h>0))return;
      if(w!==this.width||h!==this.height){this.width=w;this.height=h;this.clamp();this.gesture();}
      const ratio=Math.min(devicePixelRatio||1,2),draw=this.canvas.getContext('2d');
      if(this.canvas.width!==Math.round(w*ratio)||this.canvas.height!==Math.round(h*ratio)){this.canvas.width=Math.round(w*ratio);this.canvas.height=Math.round(h*ratio);}
      draw.setTransform(ratio,0,0,ratio,0,0);draw.fillStyle='#688e91';draw.fillRect(0,0,w,h);
      draw.save();draw.translate(w/2,h/2);draw.scale(this.view.zoom,this.view.zoom);draw.translate(-this.view.x,-this.view.y);
      const a=this.world({x:0,y:0}),b=this.world({x:w,y:h});
      this.renderer.frame({draw,state:this.state,map:this.map,previewOnly:true,visibleRect:{left:a.x,top:a.y,width:b.x-a.x,height:b.y-a.y},
        zoom:this.view.zoom,detailScale:1,showGrid:false,motions:new Map(),facings:new Map(),arrivals:new Map(),deaths:new Map(),combatMotions:new Map()},time);
      if(this.selected){
        draw.strokeStyle='#ffe39c';draw.lineWidth=2/this.view.zoom;draw.beginPath();
        for(const {site,cell,p} of this.renderer.visibleCells){if(site.owner!==this.selected||site.sea)continue;
          for(let d=0;d<6;d++){const n=Ew4Battlefield.neighbor(cell,d,this.state.width,this.state.height);
            if(this.state.cells[n]?.owner===site.owner)continue;
            const indices=[[1,2],[2,3],[3,4],[4,5],[5,0],[0,1]][d],u=corners[indices[0]],v=corners[indices[1]];
            draw.moveTo(p.x+u[0],p.y+u[1]);draw.lineTo(p.x+v[0],p.y+v[1]);}}
        draw.stroke();
      }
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
