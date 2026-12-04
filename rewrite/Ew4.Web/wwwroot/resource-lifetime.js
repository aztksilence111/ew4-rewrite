'use strict';
(function(root){
  // Shared ownership for scene libraries, their decoded atlas and GPU copies.
  // A completed load from an earlier scene cannot repopulate the current one.
  class SceneResources{
    constructor({images,libraries,release,releaseLibrary,budget=96*1024*1024}){
      Object.assign(this,{images,libraries,release,releaseLibrary,budget});
      this.generation=0;this.frame=0;this.active=false;this.entries=new Map();this.textures=new Map();this.bytes=0;
      this.retained=new Set(['choose','maptext','anim_fire','anim_upgrade','anim_smoke','strategicmap']);
    }
    ticket(){return this.generation;}
    current(ticket){return ticket===this.generation;}
    begin(){this.reset();this.active=true;}
    claim(name,data,path){
      if(!this.active||this.retained.has(name))return;
      let entry=this.entries.get(name);
      if(!entry||entry.data!==data){
        if(entry)this.drop(name);
        entry={data,path};this.entries.set(name,entry);
        let texture=this.textures.get(data.texture);
        if(!texture){texture={owners:0,bytes:(data.texture?.naturalWidth||data.texture?.width||0)*(data.texture?.naturalHeight||data.texture?.height||0)*4};this.textures.set(data.texture,texture);this.bytes+=texture.bytes;}
        texture.owners++;
      }
      entry.used=this.frame;
    }
    touch(name){const entry=this.entries.get(name);if(entry)entry.used=this.frame;}
    discard(data,path){
      if([...this.libraries.values()].some(lib=>lib.texture===data.texture))return;
      if(this.images.get(path)===data.texture)this.images.delete(path);
      this.release?.(data.texture);
    }
    drop(name){
      const entry=this.entries.get(name);if(!entry)return;
      this.entries.delete(name);
      const texture=this.textures.get(entry.data.texture);
      if(texture&&!--texture.owners){this.textures.delete(entry.data.texture);this.bytes-=texture.bytes;}
      if(this.libraries.get(name)===entry.data)this.libraries.delete(name);
      this.releaseLibrary?.(entry.data);
      // Atlas images may be shared by several animation libraries.
      this.discard(entry.data,entry.path);
    }
    endFrame(){
      this.frame++;
      // Count a shared atlas once and do no library scan on ordinary frames.
      if(this.bytes<=this.budget)return;
      const oldest=[...this.entries].sort((a,b)=>a[1].used-b[1].used);
      for(const [name,entry] of oldest){
        // Current and immediately previous frames stay pinned, including hidden
        // presentation/preload work that explicitly touched a library.
        if(this.frame-entry.used<=2)continue;
        this.drop(name);if(this.bytes<=this.budget*.8)break;
      }
    }
    reset(){this.generation++;this.active=false;for(const name of [...this.entries.keys()])this.drop(name);}
  }
  root.Ew4ResourceLifetime={SceneResources};
})(globalThis);
