'use strict';
(function(root){
  // The existing BILE evaluator submits atlas quads through this small draw API.
  // Pixi owns the WebGL context and batches those quads in their original order.
  class Transform {
    constructor(){this.matrix=new DOMMatrix();this.stack=[];this.globalAlpha=1;this.globalCompositeOperation='source-over';this.tint=0xffffff;}
    save(){this.stack.push([this.matrix,this.globalAlpha,this.globalCompositeOperation,this.tint,this.fillStyle,this.strokeStyle,this.lineWidth]);this.matrix=DOMMatrix.fromMatrix(this.matrix);}
    restore(){[this.matrix,this.globalAlpha,this.globalCompositeOperation,this.tint,this.fillStyle,this.strokeStyle,this.lineWidth]=this.stack.pop();}
    setTransform(a,b,c,d,e,f){this.matrix=new DOMMatrix([a,b,c,d,e,f]);}
    resetTransform(){this.matrix=new DOMMatrix();}
    getTransform(){return this.matrix;}
    transform(a,b,c,d,e,f){this.matrix.multiplySelf(new DOMMatrix([a,b,c,d,e,f]));}
    translate(x,y){this.matrix.translateSelf(x,y);}
    scale(x,y=x){this.matrix.scaleSelf(x,y);}
    rotate(angle){this.matrix.rotateSelf(angle*180/Math.PI);}
  }
  class Pose extends Transform {
    constructor(){super();this.commands=[];}
    drawImage(...args){
      const [source,...rect]=args,width=source.naturalWidth||source.width,height=source.naturalHeight||source.height;
      let sx=0,sy=0,sw=width,sh=height,dx,dy,dw=width,dh=height;
      if(rect.length===8)[sx,sy,sw,sh,dx,dy,dw,dh]=rect;else if(rect.length===4)[dx,dy,dw,dh]=rect;else [dx,dy]=rect;
      if(!(sw>0&&sh>0&&dw&&dh))return;
      const m=this.matrix;
      this.commands.push({args,matrix:DOMMatrix.fromMatrix(m),alpha:this.globalAlpha,source,sx,sy,sw,sh,
        a:m.a*dw/sw,b:m.b*dw/sw,c:m.c*dh/sh,d:m.d*dh/sh,e:m.a*dx+m.c*dy+m.e,f:m.b*dx+m.d*dy+m.f});
    }
    replay(draw){
      if(draw.drawPose){draw.drawPose(this.commands);return;}
      for(const c of this.commands){draw.save();draw.matrix.multiplySelf(c.matrix);draw.globalAlpha*=c.alpha;draw.drawImage(...c.args);draw.restore();}
    }
  }
  class Context extends Transform {
    constructor(canvas,onRestore){
      super();this.canvas=canvas;this.gpu=true;this.stage=new PIXI.Container();this.pool=[];this.sources=new Map();this.retiredSources=[];this.sourcePixels=0;this.serial=0;this.quadMatrix=new PIXI.Matrix();
      this.renderer=new PIXI.Renderer({view:canvas,width:1,height:1,resolution:1,backgroundColor:0x688e91,antialias:false,powerPreference:'high-performance'});
      this.maxTextureSize=this.renderer.gl.getParameter(this.renderer.gl.MAX_TEXTURE_SIZE);
      this.stats={frames:0,quads:0,uploads:0,evictions:0,sourceAllocatedPixels:0,contextLosses:0,contextRestores:0};
      canvas.addEventListener('webglcontextlost',event=>{event.preventDefault();this.lost=true;this.stats.contextLosses++;});
      canvas.addEventListener('webglcontextrestored',()=>{this.lost=false;this.stats.contextRestores++;onRestore?.();});
    }
    begin(width,height){
      if(this.lost||this.renderer.gl.isContextLost())return false;
      if(this.renderer.width!==width||this.renderer.height!==height)this.renderer.resize(width,height);
      this.cursor=0;this.lastObject=null;this.serial++;this.frameOpen=true;this.stack.length=0;this.resetTransform();this.globalAlpha=1;this.tint=0xffffff;this.globalCompositeOperation='source-over';
      this.frameDiagnostics=this.diagnosticsEnabled?{uploads:0,evictions:0,sourceAllocationRgbaBytes:0,drawCalls:0,textureUploadCalls:0,
        beforeUploads:this.stats.uploads,beforeEvictions:this.stats.evictions,beforePixels:this.stats.sourceAllocatedPixels}:null;
      return true;
    }
    object(kind){
      let slot=this.pool[this.cursor];if(!slot){slot={};this.pool[this.cursor]=slot;}
      let object=slot[kind];
      if(!object){object=kind==='sprite'?new PIXI.Sprite():kind==='pattern'?new PIXI.TilingSprite(PIXI.Texture.EMPTY,1,1):kind==='layer'?new PIXI.Container():new PIXI.Graphics(kind==='terrainHex'?this.terrainHex.geometry:undefined);slot[kind]=object;}
      if(object.parent!==this.stage){
        if(slot.active?.parent===this.stage)this.stage.addChildAt(object,this.stage.getChildIndex(slot.active));else this.stage.addChild(object);
      }
      if(slot.active&&slot.active!==object)slot.active.visible=false;
      slot.active=object;this.lastObject=object;
      object.visible=true;this.cursor++;object.alpha=this.globalAlpha;object.blendMode=this.globalCompositeOperation==='lighter'?PIXI.BLEND_MODES.ADD:PIXI.BLEND_MODES.NORMAL;
      return object;
    }
    texture(source,x,y,w,h){
      let entry=this.sources.get(source);
      const options={scaleMode:PIXI.SCALE_MODES.LINEAR,mipmap:PIXI.MIPMAP_MODES.OFF};
      if(!entry){
        // A valid atlas frame does not make an oversized atlas a valid GL texture.
        // Keep such atlases on the CPU and upload only the requested native pixels.
        const oversized=(source.naturalWidth||source.width)>this.maxTextureSize||(source.naturalHeight||source.height)>this.maxTextureSize;
        const base=oversized?null:new PIXI.BaseTexture(source,options);
        entry={base,frames:new Map(),pixels:base?base.width*base.height:0};this.sources.set(source,entry);this.sourcePixels+=entry.pixels;this.stats.sourceAllocatedPixels+=entry.pixels;if(base)this.stats.uploads++;
      }
      this.captureSources?.set(source,entry);
      entry.used=this.serial;
      const key=[x,y,w,h].join(',');let texture=entry.frames.get(key);
      if(!texture){
        if(entry.base)texture=new PIXI.Texture(entry.base,new PIXI.Rectangle(x,y,w,h));
        else{
          // Preserve neighbouring texels for linear filtering, including split seams.
          const left=Math.max(0,Math.floor(x)-1),top=Math.max(0,Math.floor(y)-1);
          const right=Math.min(source.naturalWidth||source.width,Math.ceil(x+w)+1),bottom=Math.min(source.naturalHeight||source.height,Math.ceil(y+h)+1);
          const canvas=document.createElement('canvas');canvas.width=right-left;canvas.height=bottom-top;
          if(canvas.width>this.maxTextureSize||canvas.height>this.maxTextureSize)throw Error('Texture frame exceeds device limit; submit it through drawImage');
          canvas.getContext('2d').drawImage(source,left,top,canvas.width,canvas.height,0,0,canvas.width,canvas.height);
          const base=new PIXI.BaseTexture(canvas,options);texture=new PIXI.Texture(base,new PIXI.Rectangle(x-left,y-top,w,h));
          entry.pixels+=canvas.width*canvas.height;this.sourcePixels+=canvas.width*canvas.height;this.stats.sourceAllocatedPixels+=canvas.width*canvas.height;this.stats.uploads++;
        }
        entry.frames.set(key,texture);
      }
      return texture;
    }
    imageQuad(source,sx,sy,sw,sh,a,b,c,d,e,f){
      // Split the geometry too when a single requested frame exceeds the limit.
      // Each piece retains the original affine transform and pixel density.
      const size=this.maxTextureSize-3; // Two gutter texels plus fractional-frame rounding.
      if(sw>this.maxTextureSize||sh>this.maxTextureSize||((source.naturalWidth||source.width)>this.maxTextureSize||(source.naturalHeight||source.height)>this.maxTextureSize)&&(sw>size||sh>size)){
        for(let y=0;y<sh;y+=size)for(let x=0;x<sw;x+=size)this.imageQuad(source,sx+x,sy+y,Math.min(size,sw-x),Math.min(size,sh-y),a,b,c,d,e+a*x+c*y,f+b*x+d*y);
        return;
      }
      const s=this.object('sprite');s.texture=this.texture(source,sx,sy,sw,sh);s.tint=this.tint;
      if(b===0&&c===0){const transform=s.transform;transform.position.set(e,f);transform.scale.set(a,d);transform.skew.set(0,0);transform.rotation=0;}
      else s.transform.setFromMatrix(this.quadMatrix.set(a,b,c,d,e,f));
      if(this.captureQuads){
        const ax=a*sw,ay=b*sw,bx=c*sh,by=d*sh;
        this.captureQuads.push({sprite:s,
          left:e+Math.min(0,ax)+Math.min(0,bx),right:e+Math.max(0,ax)+Math.max(0,bx),
          top:f+Math.min(0,ay)+Math.min(0,by),bottom:f+Math.max(0,ay)+Math.max(0,by)});
      }
      this.stats.quads++;
    }
    drawImage(source,...args){
      const width=source.naturalWidth||source.width,height=source.naturalHeight||source.height;if(!width||!height)return;
      let sx=0,sy=0,sw=width,sh=height,dx,dy,dw=width,dh=height;
      if(args.length===8)[sx,sy,sw,sh,dx,dy,dw,dh]=args;else if(args.length===4)[dx,dy,dw,dh]=args;else [dx,dy]=args;
      if(!(sw>0&&sh>0&&dw&&dh))return;
      const m=this.matrix;
      this.imageQuad(source,sx,sy,sw,sh,m.a*dw/sw,m.b*dw/sw,m.c*dh/sh,m.d*dh/sh,m.a*dx+m.c*dy+m.e,m.b*dx+m.d*dy+m.f);
    }
    warmSource(source){
      const texture=this.texture(source,0,0,source.width,source.height);
      this.renderer.texture.bind(texture.baseTexture);
      this.sources.get(source).warmed=this.serial;
    }
    drawPattern(source,scale,rect){
      const width=source.naturalWidth||source.width,height=source.naturalHeight||source.height;
      if(width>this.maxTextureSize||height>this.maxTextureSize){
        const tw=width*scale,th=height*scale;
        if(!(tw>0&&th>0))return;
        for(let y=Math.floor(rect.top/th)*th;y<rect.top+rect.height;y+=th)for(let x=Math.floor(rect.left/tw)*tw;x<rect.left+rect.width;x+=tw){
          const left=Math.max(x,rect.left),top=Math.max(y,rect.top),right=Math.min(x+tw,rect.left+rect.width),bottom=Math.min(y+th,rect.top+rect.height);
          this.drawImage(source,(left-x)/scale,(top-y)/scale,(right-left)/scale,(bottom-top)/scale,left,top,right-left,bottom-top);
        }
        return;
      }
      const s=this.object('pattern'),m=this.matrix;
      s.texture=this.texture(source,0,0,width,height);
      s.width=rect.width;s.height=rect.height;s.tileScale.set(scale);s.tilePosition.set(-rect.left,-rect.top);
      s.transform.setFromMatrix(this.quadMatrix.set(m.a,m.b,m.c,m.d,m.a*rect.left+m.c*rect.top+m.e,m.b*rect.left+m.d*rect.top+m.f));
      this.stats.quads++;
    }
    cachedLayer(signature,rect,paint){
      const layer=this.object('layer'),m=this.matrix;
      layer.transform.setFromMatrix(this.quadMatrix.set(m.a,m.b,m.c,m.d,m.e,m.f));
      let missingSource=false;
      for(const [source,entry] of layer.sources||[])if(this.sources.get(source)!==entry){missingSource=true;break;}
      if(layer.signature!==signature||layer.rect!==rect||missingSource){
        const keys=['stage','pool','cursor','lastObject','matrix','stack','globalAlpha','globalCompositeOperation','tint','fillStyle','strokeStyle','lineWidth','captureSources','captureQuads','captureLayers'];
        const saved=keys.map(key=>this[key]);
        this.stage=layer;this.pool=layer.drawPool||(layer.drawPool=[]);this.cursor=0;this.lastObject=null;
        this.matrix=new DOMMatrix();this.stack=[];this.globalAlpha=1;this.globalCompositeOperation='source-over';this.tint=0xffffff;this.captureSources=new Map();
        this.captureQuads=[];this.captureLayers=[];
        try{
          paint();const end=this.lastObject?layer.getChildIndex(this.lastObject)+1:0;
          if(layer.children.length>end)layer.removeChildren(end);
          layer.sources=this.captureSources;layer.signature=signature;layer.rect=rect;
          layer.quads=this.captureQuads;layer.cachedChildren=this.captureLayers;layer.quadView=null;
        }finally{keys.forEach((key,i)=>{this[key]=saved[i];});}
      }
      if(this.captureLayers)this.captureLayers.push({layer,matrix:m.isIdentity?null:DOMMatrix.fromMatrix(m)});
      else this.cullLayerQuads(layer,m);
      // A source can be reuploaded under the same key while old pooled layers still reference its previous textures.
      for(const [source,entry] of layer.sources||[]){entry.used=this.serial;this.captureSources?.set(source,entry);}
    }
    cullLayerQuads(layer,m){
      const renderer=this.renderer;
      const axisAligned=renderer&&m.b===0&&m.c===0&&m.a>0&&m.d>0;
      // Use the framebuffer dimensions and keep one pixel for rounding at its edges.
      const left=axisAligned?(-1-m.e)/m.a:-Infinity,top=axisAligned?(-1-m.f)/m.d:-Infinity;
      const right=axisAligned?(renderer.width+1-m.e)/m.a:Infinity,bottom=axisAligned?(renderer.height+1-m.f)/m.d:Infinity;
      const previous=layer.quadView;
      if(previous&&previous.left===left&&previous.top===top&&previous.right===right&&previous.bottom===bottom)return;
      layer.quadView={left,top,right,bottom};
      // Hidden sprites stay in the same draw order and still retain their source entries.
      for(const quad of layer.quads){
        quad.sprite.visible=!(quad.right<left||quad.left>right||quad.bottom<top||quad.top>bottom);
      }
      // Children were painted in local coordinates. Apply the camera only
      // when the retained tree is submitted, including after a cache hit.
      for(const child of layer.cachedChildren)this.cullLayerQuads(child.layer,child.matrix?m.multiply(child.matrix):m);
    }
    drawPose(commands){
      const m=this.matrix,alpha=this.globalAlpha;
      try{for(const c of commands){
          this.globalAlpha=alpha*c.alpha;
          this.imageQuad(c.source,c.sx,c.sy,c.sw,c.sh,m.a*c.a+m.c*c.b,m.b*c.a+m.d*c.b,
            m.a*c.c+m.c*c.d,m.b*c.c+m.d*c.d,m.a*c.e+m.c*c.f+m.e,m.b*c.e+m.d*c.f+m.f);
        }}finally{this.globalAlpha=alpha;}
    }
    beginPath(){this.path=[];}
    moveTo(x,y){this.path.push(['moveTo',x,y]);}
    lineTo(x,y){this.path.push(['lineTo',x,y]);}
    closePath(){this.path.push(['closePath']);}
    arc(x,y,r,start,end,anticlockwise=false){this.path.push(['arc',x,y,r,start,end,anticlockwise]);}
    paint(stroke){
      const g=this.object('graphics'),m=this.matrix;g.transform.setFromMatrix(this.quadMatrix.set(m.a,m.b,m.c,m.d,m.e,m.f));
      const key=JSON.stringify([stroke,this.strokeStyle,this.fillStyle,this.lineWidth,this.path]);
      if(g.pathKey===key)return;g.pathKey=key;g.clear();
      const color=new PIXI.Color(stroke?this.strokeStyle:this.fillStyle);
      if(stroke)g.lineStyle(this.lineWidth||1,color.toNumber(),color.alpha);else g.beginFill(color.toNumber(),color.alpha);
      for(const [method,...args] of this.path)g[method](...args);
      if(!stroke)g.endFill();
    }
    fill(){this.paint(false);}
    fillTerrainHex(x,y,corners,color){
      if(!this.terrainHex)this.terrainHex=new PIXI.Graphics().beginFill(0xffffff).drawPolygon(corners.flat()).endFill();
      const graphic=this.object('terrainHex'),matrix=this.matrix;
      graphic.transform.setFromMatrix(this.quadMatrix.set(matrix.a,matrix.b,matrix.c,matrix.d,
        matrix.a*x+matrix.c*y+matrix.e,matrix.b*x+matrix.d*y+matrix.f));
      graphic.tint=(color[0]<<16)|(color[1]<<8)|color[2];
      graphic.alpha*=color[3]/255;
    }
    fillTerrainHexes(hexes,corners){
      if(hexes.length<8){
        for(const {x,y,color} of hexes)this.fillTerrainHex(x,y,corners,color);
        return;
      }
      this.terrainShader??=PIXI.Shader.from(`
        attribute vec2 aVertexPosition;
        attribute vec4 aColor;
        uniform mat3 projectionMatrix;
        uniform mat3 translationMatrix;
        varying vec4 vColor;
        void main(){
          gl_Position=vec4((projectionMatrix*translationMatrix*vec3(aVertexPosition,1.0)).xy,0.0,1.0);
          vColor=aColor;
        }`, `
        varying vec4 vColor;
        void main(){gl_FragColor=vColor;}`);
      const slot=this.pool[this.cursor]??(this.pool[this.cursor]={});
      if(!slot.terrainMesh){
        const geometry=new PIXI.Geometry().addAttribute('aVertexPosition',new Float32Array(0),2,false,PIXI.TYPES.FLOAT,24,0);
        geometry.addAttribute('aColor',geometry.getBuffer('aVertexPosition'),4,false,PIXI.TYPES.FLOAT,24,8);
        geometry.addIndex(new Uint16Array(0));
        slot.terrainMesh=new PIXI.Mesh(geometry,this.terrainShader);
      }
      const mesh=this.object('terrainMesh'),matrix=this.matrix;
      const vertexBuffer=mesh.geometry.getBuffer('aVertexPosition'),indexBuffer=mesh.geometry.getIndex();
      const oldCapacity=indexBuffer.data.length/12;
      if(oldCapacity<hexes.length){
        const capacity=2**Math.ceil(Math.log2(hexes.length));
        vertexBuffer.data=new Float32Array(capacity*36);
        const indices=new Uint16Array(capacity*12);
        for(let index=0;index<capacity;index++){
          const first=index*6,offset=index*12;
          for(let triangle=0;triangle<4;triangle++){
            indices[offset+triangle*3]=first;
            indices[offset+triangle*3+1]=first+triangle+1;
            indices[offset+triangle*3+2]=first+triangle+2;
          }
        }
        indexBuffer.update(indices);
      }
      const vertices=vertexBuffer.data;
      let offset=0;
      for(const {x,y,color} of hexes){
        const alpha=color[3]*this.globalAlpha/255, scale=alpha/255;
        for(const [dx,dy] of corners){
          vertices[offset++]=x+dx;vertices[offset++]=y+dy;
          vertices[offset++]=color[0]*scale;vertices[offset++]=color[1]*scale;
          vertices[offset++]=color[2]*scale;vertices[offset++]=alpha;
        }
      }
      vertexBuffer.update();
      mesh.size=hexes.length*12;
      mesh.transform.setFromMatrix(this.quadMatrix.set(matrix.a,matrix.b,matrix.c,matrix.d,matrix.e,matrix.f));
    }
    stroke(){this.paint(true);}
    fillRect(x,y,w,h){this.beginPath();this.moveTo(x,y);this.lineTo(x+w,y);this.lineTo(x+w,y+h);this.lineTo(x,y+h);this.closePath();this.fill();}
    end(){
      const end=this.lastObject?this.stage.getChildIndex(this.lastObject)+1:0;
      if(this.stage.children.length>end)this.stage.removeChildren(end);
      const frame=this.frameDiagnostics,gl=this.renderer.gl,originals=frame?{}:null;
      try{
        if(frame)for(const name of ['drawArrays','drawElements','texImage2D','texSubImage2D']){
          const original=gl[name];originals[name]=original;
          gl[name]=function(...args){if(name.startsWith('draw'))frame.drawCalls++;else frame.textureUploadCalls++;return original.apply(this,args);};
        }
        if(!this.lost)this.renderer.render(this.stage);
      }
      finally{
        if(originals)for(const name of Object.keys(originals))gl[name]=originals[name];
        this.frameOpen=false;for(const entry of this.retiredSources)this.destroySource(entry);this.retiredSources.length=0;
      }
      this.stats.frames++;
      // Evict only sources unused by this frame; atlas and text textures share a budget.
      if(this.sourcePixels>48*1024*1024){
        // Visible retained terrain can already exceed the soft cache budget.
        // Do not immediately evict small markers just uploaded during idle time:
        // reserve at most 3M pixels for 120 frames, instead of reuploading on zoom.
        const recent=new Set();let pixels=0;
        for(const [source,entry] of this.sources)if(entry.warmed!=null&&this.serial-entry.warmed<120&&entry.pixels<=256*256&&pixels+entry.pixels<=3*1024*1024){recent.add(source);pixels+=entry.pixels;}
        for(const [source,entry] of this.sources){if(entry.used===this.serial||recent.has(source))continue;this.release(source);this.stats.evictions++;if(this.sourcePixels<=40*1024*1024)break;}
      }
      if(frame){frame.uploads=this.stats.uploads-frame.beforeUploads;frame.evictions=this.stats.evictions-frame.beforeEvictions;
        frame.sourceAllocationRgbaBytes=(this.stats.sourceAllocatedPixels-frame.beforePixels)*4;
        delete frame.beforeUploads;delete frame.beforeEvictions;delete frame.beforePixels;}
      if(this.resetAfterFrame)this.resetScene();
    }
    destroySource(entry){for(const texture of entry.frames.values())texture.destroy(!entry.base);entry.base?.destroy();}
    resetScene(){
      if(this.frameOpen){this.resetAfterFrame=true;return;}
      const visited=new Set();
      const clearPool=pool=>{for(const slot of pool||[])for(const object of Object.values(slot)){
        if(!object||visited.has(object))continue;visited.add(object);
        if(object.drawPool)clearPool(object.drawPool);
        if(object.sources)object.sources.clear();
        object.quads=null;object.cachedChildren=null;
        if(!object.destroyed)object.destroy?.({children:true,texture:false,baseTexture:false});
      }};
      clearPool(this.pool);this.stage.removeChildren();this.pool=[];this.cursor=0;this.lastObject=null;
      for(const source of [...this.sources.keys()])this.release(source);
      this.resetAfterFrame=false;
    }
    release(source){
      const entry=this.sources.get(source);if(!entry)return;
      this.sources.delete(source);this.sourcePixels-=entry.pixels;
      // Canvas-style draws queue sprites until end(); their textures must survive that submission.
      if(this.frameOpen&&entry.used===this.serial)this.retiredSources.push(entry);else this.destroySource(entry);
    }
  }
  function canvasContext(canvas){
    const draw=canvas.getContext('2d');
    if(!draw)throw Error('Canvas 2D unavailable');
    draw.gpu=false;
    draw.begin=(width,height)=>{
      if(canvas.width!==width||canvas.height!==height){canvas.width=width;canvas.height=height;}
      draw.setTransform(1,0,0,1,0,0);draw.globalAlpha=1;draw.globalCompositeOperation='source-over';return true;
    };
    draw.end=()=>{};
    return draw;
  }
  root.Ew4Pixi={Context,Pose,createContext(canvas,onRestore){
    const forceCanvas=new URLSearchParams(location.search).get('renderer')==='canvas';
    if(!forceCanvas&&root.PIXI&&root.DOMMatrix){
      // Probe on a separate surface: a WebGL canvas cannot acquire a 2D context.
      const probe=document.createElement('canvas'),gl=probe.getContext('webgl2')||probe.getContext('webgl');
      if(gl){gl.getExtension('WEBGL_lose_context')?.loseContext();try{return new Context(canvas,onRestore);}catch(error){
        const fresh=canvas.cloneNode(false);canvas.replaceWith(fresh);canvas=fresh;
      }}
    }
    return canvasContext(canvas);
  }};
})(globalThis);
