'use strict';
(function(root){
  class Menus {
    constructor(api){this.api=api;this.chapter=null;this.rating=null;this.rosterRating=null;this.recruiting=false;this.tagDraft=null;this.tagSaving=false;
      addEventListener('resize',()=>requestAnimationFrame(()=>{this.fitStageIntro();this.fitCampaignDescription();this.fitRecruitmentPurchases();}));
      addEventListener('ew4uiscale',()=>{this.fitCampaignDescription();this.fitRecruitmentPurchases();});
      const stage=document.getElementById('menu-stage');
      // Focus must scroll the sidebar, never the fixed menu artwork or header.
      stage.addEventListener('scroll',()=>{stage.scrollTop=0;stage.scrollLeft=0;});
      const campaignList=document.getElementById('campaign-battles');
      campaignList.addEventListener('scroll',()=>{if(campaignList.scrollLeft)campaignList.scrollLeft=0;},{passive:true});
      const countryList=document.getElementById('country-list');
      countryList.addEventListener('scroll',()=>{if(countryList.scrollLeft)countryList.scrollLeft=0;},{passive:true});
      this.bindCampaignDrag(campaignList);
      document.getElementById('campaign-back').onclick=()=>this.transitionPage(()=>{document.getElementById('campaign-screen').hidden=true;});
      document.getElementById('hq-back').onclick=()=>{
        if(this.closeHeadquartersFilter?.())return;
        if(this.tagSaving)return;
        if(this.tagDraft){this.tagDraft=null;this.syncCommanderTagMode();return;}
        if(this.deployment){this.closeRoster();this.api.tutorialUi('winbtn_back');return;}
        if(this.recruiting)return this.transitionHeadquarters(()=>{
          this.recruiting=false;
        });
        if(this.hqPage){this.hqPage=null;this.drawRoster();return;}
        this.api.main();
      };
      document.getElementById('hq-recruit').onclick=()=>this.openRecruitment();
      this.bindHorizontalDrag(document.getElementById('hq-roster'),()=>!this.recruiting);
    }
    bindHorizontalDrag(roster,enabled=()=>true){
      let drag=null,dragged=false;
      roster.onpointerdown=e=>{if(!enabled()||e.button!==0)return;dragged=false;drag={id:e.pointerId,x:e.clientX,scroll:roster.scrollLeft};};
      roster.onpointermove=e=>{
        if(!drag||e.pointerId!==drag.id)return;
        const scale=roster.getBoundingClientRect().width/roster.offsetWidth,dx=(e.clientX-drag.x)/scale;
        if(!dragged&&Math.abs(e.clientX-drag.x)>6){dragged=true;roster.setPointerCapture(e.pointerId);roster.classList.add('dragging');}
        if(dragged){e.preventDefault();roster.scrollLeft=drag.scroll-dx;}
      };
      const endDrag=()=>{const id=drag?.id;drag=null;roster.classList.remove('dragging');if(id!==undefined&&roster.hasPointerCapture(id))roster.releasePointerCapture(id);};
      roster.onpointerup=endDrag;roster.onpointercancel=endDrag;
      roster.onpointerleave=()=>{if(drag&&!dragged)endDrag();};
      // Touch capture transfers from the card to the roster; ignore the child's loss.
      roster.onlostpointercapture=e=>{if(e.target===roster)endDrag();};
      roster.addEventListener('click',e=>{if(dragged){e.preventDefault();e.stopImmediatePropagation();dragged=false;}},true);
      roster.ondragstart=e=>e.preventDefault();
    }
    get manifest(){return this.api.manifest;}
    get catalog(){return this.api.catalog;}
    countryFlag(id,width,height){return this.api.countryImage?.(id,width,height)||this.api.uiImage(id+'1.png',width,height);}
    text(key){return this.manifest.strings[key]||key;}
    presentedCommander(definition){
      const name=this.manifest.commanderPresentation?.[definition.id]?.name;
      return typeof name==='string'&&name.trim()?{...definition,name}:definition;
    }
    lettering(text,font='font_text_2_cn_hd',color='#404040',width,align,options){return this.api.text(text,font,color,width,align,options);}
    async transitionPage(change){
      if(this.pageTransition)return;
      this.pageTransition=true;
      const focus=document.activeElement,curtain=document.createElement('div');curtain.className='menu-transition-curtain';curtain.tabIndex=-1;
      curtain.onkeydown=e=>{e.preventDefault();e.stopPropagation();};
      const reduced=matchMedia('(prefers-reduced-motion: reduce)').matches;
      document.body.append(curtain);
      curtain.focus({preventScroll:true});
      try{
        if(!reduced)await curtain.animate([{opacity:0},{opacity:1}],{duration:160,fill:'forwards'}).finished;
        await change();
        this.api.sound?.('sfx_flip.wav');
        if(!reduced)await curtain.animate([{opacity:1},{opacity:0}],{duration:180,fill:'forwards'}).finished;
      }finally{curtain.remove();this.pageTransition=false;if(focus?.isConnected&&!focus.closest('[hidden]')&&!focus.disabled)focus.focus({preventScroll:true});}
    }
    // Retarget from the currently displayed camera when clicks arrive during a pan.
    strategicPose(key,target,time){
      const old=this.camera;
      if(!old||old.key!==key){this.camera={key,from:old?.value||target,value:old?.value||target,target,started:time};}
      const current=this.camera;
      if(current.target.x!==target.x||current.target.y!==target.y||current.target.scale!==target.scale)current.target=target;
      const t=matchMedia('(prefers-reduced-motion: reduce)').matches?1:Math.min(1,Math.max(0,(time-current.started)/180));
      const p=1-(1-t)**3;
      current.value=Object.fromEntries(['x','y','scale'].map(k=>[k,current.from[k]+(current.target[k]-current.from[k])*p]));
      return current.value;
    }
    strategicTick(lib,time){return time*(Number(lib.fps)||10)/1000;}
    bindCampaignDrag(list){
      let drag=null,suppressClick=false;
      let inputUntil=0,sounded=false,scrollTop=list.scrollTop,scrollPointer=null;
      const input=event=>{
        if(!event.isTrusted)return;
        const now=performance.now();
        if(now>inputUntil)sounded=false;
        inputUntil=now+600;
      };
      list.addEventListener('wheel',e=>input(e),{passive:true});
      list.addEventListener('keydown',e=>{if(['ArrowUp','ArrowDown','PageUp','PageDown','Home','End',' '].includes(e.key))input(e);});
      list.addEventListener('scroll',()=>{
        const changed=list.scrollTop!==scrollTop;scrollTop=list.scrollTop;
        if(changed&&!sounded&&performance.now()<=inputUntil){sounded=true;this.api.sound?.('sfx_slide.wav');}
      },{passive:true});
      list.addEventListener('pointerdown',e=>{
        if(e.button!==0)return;
        sounded=false;inputUntil=0;
        scrollPointer={id:e.pointerId,y:e.clientY};
        suppressClick=false;
        if(e.pointerType!=='mouse')return;
        drag={id:e.pointerId,y:e.clientY,scroll:list.scrollTop,moved:false};
      });
      list.addEventListener('pointermove',e=>{
        if(scrollPointer?.id===e.pointerId&&Math.abs(e.clientY-scrollPointer.y)>6)input(e);
        if(!drag||e.pointerId!==drag.id)return;
        const dy=e.clientY-drag.y;
        if(!drag.moved&&Math.abs(dy)>6){drag.moved=true;suppressClick=true;list.setPointerCapture(e.pointerId);list.classList.add('dragging');}
        if(drag.moved){
          e.preventDefault();
          const scale=list.getBoundingClientRect().height/list.offsetHeight;
          list.scrollTop=drag.scroll-dy/scale;
        }
      });
      const end=e=>{
        if(scrollPointer?.id===e.pointerId)scrollPointer=null;
        if(!drag||e.pointerId!==drag.id)return;
        drag=null;list.classList.remove('dragging');
        if(list.hasPointerCapture(e.pointerId))list.releasePointerCapture(e.pointerId);
      };
      list.addEventListener('pointerup',end);list.addEventListener('pointercancel',end);
      list.addEventListener('lostpointercapture',e=>{if(e.target===list)end(e);});
      list.addEventListener('pointerleave',e=>{if(drag&&!drag.moved)end(e);});
      list.addEventListener('click',e=>{
        if(suppressClick&&e.detail){e.preventDefault();e.stopImmediatePropagation();suppressClick=false;}
      },true);
      list.addEventListener('dragstart',e=>e.preventDefault());
    }
    slideInSidebar(list){
      const rows=[...list.children];
      for(const node of [list,...rows])for(const animation of node.getAnimations?.()||[])animation.cancel();
      if(matchMedia('(prefers-reduced-motion: reduce)').matches)return;
      const easing='cubic-bezier(.2,.7,.25,1)';
      // Separate translate from the selected row's transform so both offsets compose.
      list.animate([{translate:'180px 0'},{translate:'0 0'}],{duration:220,easing});
      rows.forEach((row,index)=>row.animate([{translate:'160px 0'},{translate:'0 0'}],
        {duration:300,delay:Math.min(index,5)*60,easing,fill:'backwards'}));
    }
    async open(mode){
      if(mode===4)return this.tutorialMenu();
      if(mode!==1)return false;
      const list=document.getElementById('scenarios');list.replaceChildren();list.className='chapter-list';
      const layout=this.manifest.layouts.form_selcampaign;
      const selection=this.manifest.campaignSelection;
      if(Array.isArray(selection?.chapters)&&selection.chapters.length){
        await Ew4OriginalUI.prepareText(selection.title+selection.subtitle+selection.chapters.map(c=>c.name+c.start+c.end+(c.location||'')).join('')+'亮徽可进入淡徽筹备中规划关已开放');
        list.classList.add('atlas-chapters');
        const markerWidth=Math.max(32,Math.min(54,Number(selection.markerWidth)||54)),markerHeight=markerWidth*62/54;
        for(const entry of selection.chapters){
          const catalogChapter=this.catalog.chapters.find(c=>c.id===entry.catalogId);
          const playable=!!catalogChapter&&Object.values(this.catalog.presentations).some(p=>p.chapter===catalogChapter.id&&this.catalog.scenarios.some(s=>s.id===p.id));
          const chapter={...entry,...catalogChapter,countries:catalogChapter?.countries||entry.countries||['c15by'],plannedCount:entry.plannedCount,playable};
          const b=this.api.button('',()=>this.previewChapter(chapter,b),list);
          b.className='chapter-entry atlas-chapter'+(playable?' is-playable':' is-planned');b.setAttribute('aria-label',entry.name);b.setAttribute('aria-pressed','false');
          b.dataset.tipX=25/54*markerWidth;b.dataset.tipY=markerWidth;
          Object.assign(b.style,{left:'calc('+entry.x/568*100+'% - '+25/54*markerWidth+'px)',top:'calc('+entry.y/320*100+'% - '+markerWidth+'px)',width:markerWidth+'px',height:markerHeight+'px'});
          const image=playable?this.api.image(entry.image).cloneNode():this.api.uiImage('button_choosebattlezone_locked.png',markerWidth,markerHeight);image.alt='';image.width=markerWidth;image.height=markerHeight;b.append(image);
          b.title=entry.name+' · '+(entry.location||'')+' '+entry.start+'–'+entry.end+(playable?' · 可试玩':' · 筹备中');
        }
      }else{
      const custom=this.catalog.chapters.filter(chapter=>!layout.children.some(e=>e.attributes.id==='btn_selcamp_'+chapter.id));
      if(custom.length)list.classList.add('extended-chapters');
      for(const chapter of this.catalog.chapters){const placement=layout.children.find(e=>e.attributes.id==='btn_selcamp_'+chapter.id)?.attributes;
        const b=this.api.button('',()=>this.previewChapter(chapter,b),list);b.className='chapter-entry';b.setAttribute('aria-label',chapter.name);
        // Project the marker tip with the map; keep its artwork at the original size.
        if(placement){Object.assign(b.style,{left:'calc('+((Number(placement.x)+25)/568*100)+'% - 25px)',top:'calc('+((Number(placement.y)+54)/320*100)+'% - 54px)',width:placement.w+'px',height:placement.h+'px'});b.append(this.api.uiImage(placement.frm1,Number(placement.w),Number(placement.h)));}
        else{const index=custom.indexOf(chapter);b.classList.add('custom-chapter');Object.assign(b.style,{left:(28+index%5*106)+'px',top:(190+Math.floor(index/5)*88)+'px',width:'54px',height:'62px'});b.append(this.api.uiImage('button_choosebattlezone_locked.png',54,62));}
        b.title=chapter.name+' '+chapter.start+'–'+chapter.end;
      }
      }
      document.getElementById('scenario-menu').onclick=e=>{if(!e.target.closest('.chapter-entry,.chapter-preview'))document.querySelector('.chapter-preview')?.remove();};
      return true;
    }
    previewChapter(chapter,anchor){
      document.querySelector('.chapter-preview')?.remove();
      const popup=document.createElement('section');popup.className='chapter-preview';popup.setAttribute('aria-label',chapter.name+' '+chapter.start+'-'+chapter.end);
      const title=document.createElement('div');title.className='chapter-preview-title';title.append(this.lettering(chapter.name,'font_text_2_cn_hd','#ebe6e1',139,'center',{singleLine:true}));
      const years=document.createElement('div');years.className='chapter-preview-years';years.append(this.lettering(chapter.start+'-'+chapter.end,'font_char_2_hd','#404040'));
      const flags=document.createElement('div');flags.className='chapter-preview-flags';
      if(chapter.flagImages?.length){for(const file of chapter.flagImages){const flag=this.api.image(file).cloneNode();flag.alt='';flag.width=26;flag.height=15;flags.append(flag);}}
      else for(const country of chapter.countries)flags.append(this.countryFlag(country,26,15));
      popup.append(title,years,flags);const confirm=this.api.button('',()=>{popup.remove();return this.openChapter(chapter);},popup);confirm.className='chapter-preview-confirm';confirm.setAttribute('aria-label','进入 '+chapter.name);confirm.title='进入 '+chapter.name;confirm.append(this.api.uiImage('button_confrim.png',31,31.5));
      if(chapter.playable===false){confirm.disabled=true;confirm.title='筹备中';confirm.setAttribute('aria-label',chapter.name+' 筹备中');}
      popup.title=(chapter.location||'')+(chapter.plannedCount?' · 规划'+chapter.plannedCount+'关':'')+(chapter.playable===false?' · 筹备中':'');
      // The visible marker tip is (25, 54); its texture includes transparent shadow margins.
      const targetX=anchor.offsetLeft+Number(anchor.dataset.tipX||25),targetY=anchor.offsetTop+Number(anchor.dataset.tipY||54);
      const left=Math.max(4,Math.min(document.getElementById('scenarios').clientWidth-143,targetX-69.5));
      popup.style.left=left+'px';popup.style.top=Math.max(24,targetY-69.5)+'px';popup.style.setProperty('--chapter-arrow-left',(targetX-left-16.5)+'px');
      document.getElementById('scenarios').append(popup);confirm.focus({preventScroll:true});
      popup.tabIndex=-1;if(confirm.disabled)popup.focus({preventScroll:true});
      popup.onkeydown=e=>{if(e.key==='Escape'){popup.remove();anchor.focus({preventScroll:true});}};
    }
    async openChapter(chapter){
      await this.api.refreshCatalog();
      await this.api.loadLibrary('strategicmap');this.chapter=chapter;
      document.getElementById('campaign-title').replaceChildren(this.lettering(this.text('title_selbattle'),'font_text_2_cn_hd','#ebe6e1',300,'center',{size:16,singleLine:true,maxHeight:21,inkCenter:true}));
      const list=document.getElementById('campaign-battles');list.replaceChildren();
      const chapterArt=['france','coalition','holyroman','east','usa','uk'][chapter.id-1]||'france';
      list.style.setProperty('--chapter-entry-image','url("/content/ui/image_menu_hd/button_choosestage_'+chapterArt+'.png")');
      const entryArt=this.manifest.atlases.image_menu_hd?.['button_choosestage_'+chapterArt+'.png'];
      const chapterStyles=this.manifest.campaignSelection?.chapters;
      const sidebar=chapter.key?chapterStyles?.find(c=>c.key===chapter.key):chapterStyles?.find(c=>c.catalogId===chapter.id);
      if(sidebar?.sidebarImage){const image=this.api.image(sidebar.sidebarImage);await image.decode();list.style.setProperty('--chapter-entry-image','url("'+image.src+'")');}
      const rowWidth=sidebar?.sidebarImage?Number(sidebar.sidebarWidth)||164:entryArt?.w/2||164;
      const rowHeight=sidebar?.sidebarImage?Number(sidebar.sidebarHeight)||45:entryArt?.h/2||45;
      list.style.setProperty('--campaign-row-width',rowWidth+'px');
      document.getElementById('campaign-screen').style.setProperty('--campaign-row-width',rowWidth+'px');
      list.style.setProperty('--campaign-row-height',rowHeight+'px');
      const commanders=new Map(),ready=[],text=[];
      for(const presentation of Object.values(this.catalog.presentations).filter(s=>s.chapter===chapter.id)){
        if(presentation.hidden&&!this.catalog.unlockedCampaigns?.includes(presentation.id))continue;
        const scenario=this.catalog.scenarios.find(s=>s.id===presentation.id);if(!scenario)continue;
        text.push(presentation.description,this.text('name_'+presentation.commander));
        if(presentation.commander&&!commanders.has(presentation.commander)){
          const portrait=this.portrait(presentation.commander+'.png'),name=document.createElement('span');
          commanders.set(presentation.commander,[portrait,name]);
          ready.push(portrait.decode().catch(()=>{}));
        }
        const b=document.createElement('button');b.onclick=()=>this.chooseBattle(presentation,b);list.append(b);
        b.className='country-entry';b.dataset.campaign=presentation.id;b.setAttribute('aria-label',scenario.name);b.setAttribute('aria-pressed','false');b.append(this.lettering(scenario.name,'font_text_2_cn_hd','#404040',132,'center',{singleLine:true}));
        const stars=Math.max(0,Math.min(5,this.catalog.campaignStars?.[presentation.id]||0));
        if(stars){const strip=document.createElement('span');strip.className='campaign-stars';strip.setAttribute('aria-label',stars+'星');
          // Native 440a4 uses HD points (8,8), (12,22), (16,36), (12,50), (8,64).
          for(let i=0;i<stars;i++){const image=this.api.uiImage('star_campaign.png',7.5,7);image.style.left=[4,6,8,6,4][i]+'px';image.style.top=[4,11,18,25,32][i]+'px';strip.append(image);}b.append(strip);}
      }
      // Decode portraits and prepare prose before the page can expose a blank replacement.
      await Promise.all([...ready,Ew4OriginalUI.prepareText(text.join(''))]);
      for(const [id,[,name]] of commanders)name.append(this.lettering(this.text('name_'+id),'font_text_2_cn_hd','#ebe6e1',70,'center'));
      this.campaignCommanders=commanders;
      await this.transitionPage(()=>{
        this.battle=null;this.camera=null;document.getElementById('campaign-screen').hidden=false;list.scrollTop=0;list.firstElementChild?.click();
        this.slideInSidebar(list);
      });
    }
    chooseBattle(presentation,button){
      const changed=this.battle?.id!==presentation.id;
      if(!changed)return;
      this.battle=presentation;
      for(const b of document.getElementById('campaign-battles').children)b.setAttribute('aria-pressed',String(b===button));
      this.fitCampaignDescription();
      document.getElementById('campaign-description').scrollTop=0;
      const commander=document.getElementById('campaign-commander'),visual=this.campaignCommanders.get(presentation.commander)||[];
      if(commander.firstElementChild!==visual[0])commander.replaceChildren(...visual);
      if(changed){
        const definition=this.manifest.strategic[presentation.id]||{};
        this.year=definition.age?this.lettering(definition.age,'font_char_4_hd','#ebe6e1',undefined,'center',{size:16}):null;
      }
      document.getElementById('campaign-confirm').onclick=()=>this.confirmBattle(presentation).catch(e=>this.api.notice(e.message));
    }
    fitCampaignDescription(){
      if(!this.battle||document.getElementById('campaign-screen').hidden)return;
      const description=document.getElementById('campaign-description'),style=getComputedStyle(description),width=Math.floor(description.clientWidth-parseFloat(style.paddingLeft)-parseFloat(style.paddingRight));
      if(!width)return;
      const text=this.battle.description.startsWith('desc_')?'':this.battle.description,key=JSON.stringify([text,width]);
      if(this.descriptionKey===key)return;
      this.descriptionKey=key;
      description.replaceChildren(this.lettering(text,'font_text_1_cn_hd','#404040',width,undefined,{size:10.5}));
    }
    async confirmBattle(presentation){
      if(presentation.alternate&&presentation.countries.length){
        let chosen=0;const layout=new Ew4NativeUI.Layout({...this.api,detail:(title,width,height,_confirm,onClose)=>
          this.api.detail(title,width,height,()=>this.api.start(chosen?presentation.alternate:presentation.id,null),onClose)},'form_selcountry');
        layout.body.parentElement.classList.add('country-selection-dialog');
        layout.body.parentElement.parentElement.classList.add('country-selection-modal');
        for(const side of ['btn_left','btn_right']){
          const frame=layout.get(side+'/image_frame');
          frame.replaceChildren();frame.classList.add('country-selection-frame');
          frame.style.borderImageSource='url("'+Ew4NativeUI.resource(this.manifest,'common_lineframe_bold.png').file+'")';
        }
        const select=index=>{
          chosen=index;const selected=layout.get(index?'btn_right':'btn_left'),marker=layout.get('group_select');
          Object.assign(marker.style,{left:selected.style.left,top:selected.style.top,width:selected.style.width,height:selected.style.height,pointerEvents:'none'});
          layout.text('group_select/text_nation',this.api.catalog.countries[presentation.countries[index]]?.name||this.text('name_'+presentation.countries[index]),{color:'235,230,225,255'});
          for(const [i,id] of ['btn_left','btn_right'].entries())layout.get(id).setAttribute('aria-pressed',String(i===index));
        };
        presentation.countries.slice(0,2).forEach((country,index)=>{
          const side=index?'btn_right':'btn_left',name=this.api.catalog.countries[country]?.name||this.text('name_'+country);
          const image=layout.get(side+'/image_nation_'+(index+1));
          Object.assign(image.style,{width:'25.5px',height:'15px'});image.replaceChildren(this.countryFlag(country,25.5,15));
          layout.text(side+'/text_nation_'+(index+1),name,{color:'235,230,225,255'});layout.action(side,name,()=>select(index));
        });
        select(0);
      }else await this.api.start(presentation.id,null);
    }
    stageIntro(intro,onClose){
      const screen=intro.presentation||{},bindings=screen.bindings||{description:'text_desc',commander:'tcmder',minimumRatingRound:'text_victory',highestRatingRound:'text_bestvic'};
      const api=screen.layout?{...this.api,manifest:{...this.manifest,layouts:{...this.manifest.layouts,form_mod_stageintro:screen.layout}}}:this.api;
      const l=this.introLayout=new Ew4NativeUI.Layout(api,screen.layout?'form_mod_stageintro':'form_stageintro',onClose);
      l.body.classList.add('stage-intro');this.fitStageIntro();
      document.getElementById('detail-title').replaceChildren(this.lettering(intro.title,'font_text_4_cn_hd','#ebe6e1',300,'center',{singleLine:true}));
      if(bindings.commander){
        if(intro.commander){const portrait=document.createElement('div');portrait.className='commander-card';
          const name=document.createElement('span');name.className='commander-name';name.append(this.lettering(this.text('name_'+intro.commander),'font_text_2_cn_hd','#ebe6e1',78,'center',{singleLine:true}));portrait.append(this.portrait(intro.commander+'.png'),name);l.fill(bindings.commander,portrait);
        }else l.hide(bindings.commander);
      }
      const prose=(key,value)=>{if(bindings[key]){const target=l.get(bindings[key]),a=target.nativeAttributes,width=parseFloat(target.style.width)-10;
        target.classList.add('stage-intro-scroll');target.tabIndex=0;target.setAttribute('aria-label',key==='description'?'战役说明':'任务目标');
        const font=(a.font||'font_text_1').replace(/^(font_text_\d)$/, '$1_cn_hd'),color='rgba('+(a.color||a.textcolor||'64,64,64,255').split(',').map((v,i)=>i===3?Number(v)/255:Number(v)).join(',')+')';
        const text=value=>this.api.prose(this.text(value||''),font,color,width);
        target.replaceChildren(text(value));
        if(key==='description')for(const block of screen.content||[]){const node=document.createElement('figure');node.className='stage-intro-block';node.dataset.contentType=block.type;
          if(block.type==='text')node.append(text(block.text));
          else{const image=block.type==='commander'?this.portrait(block.commander+'.png'):block.image.startsWith('rewrite/')?Object.assign(document.createElement('img'),{src:'/content/extensions/'+block.image.slice(8).split('/').map(encodeURIComponent).join('/')}):this.api.uiImage(block.image);
            image.removeAttribute('width');image.removeAttribute('height');image.classList.add('stage-intro-image');image.style.width=Math.min(width,block.width||(block.type==='commander'?78:width))+'px';image.alt=this.text(block.text||(block.type==='commander'?'name_'+block.commander:''));image.draggable=false;node.append(image);
            const caption=block.text||(block.type==='commander'?'name_'+block.commander:'');if(caption)node.append(text(caption));}
          target.append(node);}
        if(key==='description'&&intro.objectives&&!bindings.objectives){const goal=document.createElement('div');goal.className='stage-intro-objectives';goal.append(text(intro.objectives));target.append(goal);}
      }};
      prose('description',intro.description);prose('objectives',intro.objectives);
      for(const [group,key,binding,override,value] of [['group_condwin','text_victory','minimumRatingRound',screen.victoryText,intro.minimumRatingRound],['group_condlost','text_bestvic','highestRatingRound',screen.bestVictoryText,intro.highestRatingRound]]){
        if(!screen.layout){const heading=document.createElement('div');heading.className='stage-condition-title';heading.append(this.lettering(this.text(key),'font_text_2_cn_hd','#ebe6e1',176,'center',{singleLine:true}));l.get(group).append(heading);
          if(bindings[binding])l.get(bindings[binding]).style.height='32px';
          if(override!=null)l.hide(group+'/text_round');}
        if(bindings[binding])l.text(bindings[binding],override==null?value:this.text(override),
          override!=null&&!screen.layout?{font:'font_text_1_cn_hd',size:12,align:'center',breakwords:'true'}:undefined);
      }
      if(bindings.victoryLabel)l.text(bindings.victoryLabel,this.text('text_victory'));
      if(bindings.bestVictoryLabel)l.text(bindings.bestVictoryLabel,this.text('text_bestvic'));
      if(bindings.close)l.action(bindings.close,'关闭',()=>this.api.closeDetail());
    }
    fitStageIntro(){
      const l=this.introLayout;if(!l?.current())return;
      const base=Number(getComputedStyle(document.documentElement).getPropertyValue('--ui-scale'))||1;
      l.body.parentElement.style.setProperty('--ui-scale',Math.min(base,(innerWidth-24)/l.width,(innerHeight-24)/l.height));
    }
    draw(time){
      if(document.getElementById('campaign-screen').hidden||!this.battle)return;
      const surface=document.getElementById('campaign-map'),draw=surface.getContext('2d'),lib=this.api.libraries.get('strategicmap');if(!lib)return;
      const rect=surface.getBoundingClientRect(),ratio=Math.min(devicePixelRatio||1,3),w=Math.round(rect.width*ratio),h=Math.round(rect.height*ratio);
      if(surface.width!==w||surface.height!==h){surface.width=w;surface.height=h;}
      const logicalWidth=surface.clientWidth,logicalHeight=surface.clientHeight;
      draw.setTransform(w/logicalWidth,0,0,h/logicalHeight,0,0);draw.clearRect(0,0,logicalWidth,logicalHeight);
      const definition=this.manifest.strategic[this.battle.id]||{},textureScale=this.manifest.uiOverrides?.strategic||definition.background?1:.8,texture=this.api.menuArt.strategicTexture(definition);
      const scale=Math.max(Number(definition.scale||1),(logicalWidth-130)/(texture.image.naturalWidth/texture.ratio*textureScale),definition.fitHeight===false?0:logicalHeight/((texture.height||texture.image.naturalHeight/texture.ratio)*textureScale));
      const target=this.api.menuArt.strategicCamera(definition,scale,textureScale,logicalWidth-130,logicalHeight);
      const camera=this.strategicPose(this.battle.id,{x:target.x-Number(definition.centerx||410)*scale,y:definition.fitHeight===false&&definition.verticalAlign!=='center'?0:target.y-Number(definition.centery||288)*scale,scale},time);
      if(definition.fitHeight===false&&definition.paperMargin>0){
        if(!texture.paperTile){const tile=document.createElement('canvas');tile.width=texture.image.naturalWidth/texture.ratio;tile.height=definition.paperMargin/texture.ratio;
          tile.getContext('2d').drawImage(texture.image,0,0,texture.image.naturalWidth,definition.paperMargin,0,0,tile.width,tile.height);texture.paperTile=tile;}
        draw.fillStyle=draw.createPattern(texture.paperTile,'repeat');draw.fillRect(0,0,logicalWidth,logicalHeight);
      }
      draw.save();
      const projected={...definition,centerx:0,centery:0};
      this.api.menuArt.drawStrategic(draw,projected,camera.scale,camera.x,camera.y,textureScale);
      draw.translate(camera.x,camera.y);draw.scale(camera.scale,camera.scale);
      draw.save();draw.translate(Number(definition.centerx||410),Number(definition.centery||288));
      if(lib.byName.has(definition.name))this.api.animation(lib,lib.byName.get(definition.name),this.strategicTick(lib,time),0,draw);
      draw.restore();
      const year=this.year?.querySelector('canvas');
      if(year){const w=parseFloat(year.style.width),h=parseFloat(year.style.height);draw.drawImage(year,Number(definition.agex||0)-w/2,Number(definition.agey||0)-h/2,w,h);}
      draw.restore();
    }
    tutorialMenu(){
      const body=this.api.detail('tutorial_label',250,200);body.className='tutorial-menu';
      for(const [title,action] of [['btn_basic',()=>this.beginTutorial('tutorials1')],['btn_classic',()=>this.beginTutorial('tutorials2')],['btn_notice',()=>this.playNotice()]]){
        const b=this.api.button(this.text(title),action,body);b.className='native-command';
      }
      return true;
    }
    async beginTutorial(id){document.getElementById('detail-modal').hidden=true;await this.api.start(id,null);}
    playNotice(){const body=this.api.detail('tutorial_label',400,225);body.className='play-notice';const p=document.createElement('p');
      // The source uses a small markup vocabulary; show its text without executing markup.
      p.textContent=this.text('html_notice').replace(/<[^>]*>/g,'').replace(/\\n/g,'\n');body.append(p);
    }
    portrait(name){
      const img=document.createElement('img');img.alt='';img.width=78;img.height=78;
      const atlas=['princesses_hd','commanders1_hd','commanders2_hd'].find(a=>this.manifest.atlases[a]?.[name]);
      const original=atlas?'/content/ui/'+atlas+'/'+name:'/content/ui/image_ui_hd/button_add_generals.png';
      img.dataset.commanderPortrait=name;img.dataset.originalPortrait=original;img.src=this.api.portraits?.url(name)||original;
      if(!atlas)img.title=name;
      return img;
    }
    async headquarters(deployment=null){
      this.closeHeadquartersFilter?.(true);
      this.hqPage=null;
      if(this.catalog.headquartersPresentation)this.rosterRating=this.catalog.headquartersPresentation.screens.roster?.initialSection??null;
      this.data=await this.api.rpc('headquarters');this.deployment=deployment;this.recruiting=false;this.tagDraft=null;
      if(deployment)this.data.roster=this.data.roster.map(c=>({...c,locked:!this.deploymentQuota.commanders.includes(c.id)}));
      await this.transitionPage(async()=>{
        if(deployment)document.getElementById('play').hidden=true;
        for(const id of ['main-menu','scenario-menu','countries','campaign-screen'])document.getElementById(id).hidden=true;
        document.getElementById('hq-screen').hidden=false;document.getElementById('menu').hidden=false;
        if(deployment)document.getElementById('hq-roster').scrollLeft=0;
        this.drawRoster();
        await this.prepareHeadquartersImages([document.getElementById('hq-screen')]);
      });
    }
    async deployGeneral(unit,revision){
      const available=await this.api.rpc('deployment',{unit,revision});
      this.deploymentQuota=available;
      await this.headquarters(unit);
    }
    closeRoster(){this.cancelRecruitmentReveal();document.getElementById('hq-screen').hidden=true;if(this.deployment){document.getElementById('menu').hidden=true;document.getElementById('play').hidden=false;}this.deployment=null;}
    card(definition,held,action){
      definition=this.presentedCommander(definition);
      const card=document.createElement('div');card.className='commander-card';card.setAttribute('role','group');card.setAttribute('aria-label',definition.name);card.append(this.portrait(definition.image));
      const name=document.createElement('span');name.className='commander-name';name.append(this.lettering(definition.name,'font_text_2_cn_hd','#ebe6e1',74,'center',{singleLine:true}));card.append(name);
      const rank=held?.learning.rank.level??definition.rank,title=held?.learning.title.level??definition.title;
      if(rank>0){const img=this.api.uiImage('rank_'+Math.min(rank,14)+'.png',21,24);img.className='commander-rank';card.append(img);}
      if(title>0){const img=this.api.uiImage('class_'+Math.min(title,9)+'.png',21,24);img.className='commander-title';card.append(img);}
      const open=document.createElement('button');open.className='commander-open';open.setAttribute('aria-label',definition.name);open.onclick=action;card.append(open);
      const info=document.createElement('button');info.className='commander-info';info.setAttribute('aria-label',definition.name+'信息');info.title='将领信息';info.onclick=e=>{e.stopPropagation();this.commanderInfo(definition,held);};info.append(this.api.uiImage('button_generalinfo_blue.png',20,20));card.append(info);
      if(held?.locked)card.dataset.locked='true';
      if(held)this.syncCommanderCardTag(card,!!held.tag,held.locked);
      return card;
    }
    rosterDefinitions(byId,owned){
      const section=definition=>Math.max(0,Math.min(2,Math.floor((definition.rating-1)/3)));
      return this.data.roster.map(held=>byId.get(held.definitionId))
        .filter(definition=>definition&&(this.deployment||this.rosterRating===null||section(definition)===this.rosterRating))
        .sort((first,second)=>Number(!!owned.get(second.id)?.tag)-Number(!!owned.get(first.id)?.tag)||section(second)-section(first));
    }
    drawRoster(){
      this.clearHeadquartersPresentation?.();
      this.cancelRecruitmentReveal();this.headquartersView=(this.headquartersView||0)+1;
      const data=this.data,screen=document.getElementById('hq-screen');screen.classList.toggle('recruiting',this.recruiting);screen.classList.toggle('tag-editing',!!this.tagDraft);screen.classList.toggle('deploying',!!this.deployment);
      const heading=screen.querySelector('h1'),headingKey=this.deployment?'title_deploygeneral':this.recruiting?'title_buygeneral':'title_headquarters';heading.dataset.label=headingKey;heading.setAttribute('aria-label',this.text(headingKey));heading.replaceChildren(this.api.labels(headingKey,this.text(headingKey),heading));
      this.updateHeadquartersBalance();
      const recruit=document.getElementById('hq-recruit');recruit.replaceChildren(this.lettering(this.text('btn_college'),'font_text_3_cn_hd','#ebe6e1'));recruit.setAttribute('aria-label',this.text('btn_college'));recruit.hidden=!!this.deployment;
      recruit.disabled=!!this.tagDraft;
      document.getElementById('hq-back').disabled=this.tagSaving;
      const definitions=data.definitions,byId=new Map(definitions.map(d=>[d.id,d])),owned=new Map(data.roster.map(c=>[c.definitionId,c]));
      const entries=this.recruiting?(data.offers[this.rating]||[]).map(id=>byId.get(id)).filter(Boolean):this.rosterDefinitions(byId,owned);
      if(this.recruiting&&this.offer&&!entries.some(d=>d.id===this.offer.id))this.offer=null;
      const filters=document.getElementById('hq-filters');
      if(this.recruiting||this.deployment){this.closeHeadquartersFilter?.(true);filters.replaceChildren();filters.removeAttribute('style');filters.setAttribute('role','tablist');}
      if(this.recruiting)for(const [rating,count] of [6,4,2].entries()){
        const b=this.api.button('',()=>this.changeRecruitmentSection(rating),filters);b.setAttribute('role','tab');b.setAttribute('aria-label',['一星招募区','二星招募区','三星招募区'][rating]);b.setAttribute('aria-selected',String(rating===this.rating));b.append(this.api.uiImage('button_general_'+count+'.png',152,55));
      }
      else if(!this.deployment)this.renderHeadquartersFilters();
      const roster=document.getElementById('hq-roster'),scroll=roster.scrollLeft;roster.replaceChildren();
      roster.dataset.count=this.recruiting?[6,4,2][this.rating]:entries.length;
      for(const definition of entries){
        const held=owned.get(definition.id),b=this.card(definition,held,()=>{
          if(this.tagDraft){
            if(!this.tagSaving){
              const tagged=!this.tagDraft.has(held.id);
              if(tagged)this.tagDraft.add(held.id);else this.tagDraft.delete(held.id);
              this.syncCommanderCardTag(b,tagged,held.locked,true);
            }
            return;
          }
          if(this.recruiting)this.selectRecruitmentOffer(definition);
          else {this.rosterSelected=definition.id;for(const c of roster.children)c.setAttribute('aria-pressed',String(c===b));this.syncHeadquartersPresentation?.();if(!this.deployment)this.commanderInfo(definition,held);}
        });roster.append(b);if(held)b.dataset.commander=held.id;
        if(this.recruiting){b.dataset.offer=definition.id;b.ew4OfferKey=JSON.stringify(definition);}
        if(this.deployment){
          b.querySelector('.commander-info').onclick=e=>{e.stopPropagation();this.commanderInfo(definition,held);};
          const deploy=this.api.button('',async()=>{await this.api.deploy(this.deployment,held.id);this.closeRoster();},b);deploy.className='deploy-card-confirm';deploy.setAttribute('aria-label','任命 '+definition.name);deploy.disabled=held.locked;deploy.append(this.lettering(this.text('btn_deploy'),'font_text_3_cn_hd','#ebe6e1'));
        }
        if(this.tagDraft)this.syncCommanderCardTag(b,this.tagDraft.has(held.id),held.locked,true);
        if(!this.recruiting&&!this.deployment)this.promotionShortcut(b,held,()=>this.drawRoster());
        b.setAttribute('aria-pressed',String(definition.id===(this.recruiting?this.offer?.id:this.rosterSelected)));
      }
      const capacities=data.sectionCapacities??Array(3).fill(data.sectionCapacity??20),capacity=this.rosterRating===null?capacities.reduce((sum,value)=>sum+value,0):capacities[this.rosterRating];
      const slots=this.recruiting?[6,4,2][this.rating]:Math.max(this.deployment?capacities.reduce((sum,value)=>sum+value,0):capacity,entries.length);
      for(let i=entries.length;i<slots;i++){const b=this.api.button('',()=>this.openRecruitment(this.rosterRating??0),roster);b.className='commander-card empty-commander';b.setAttribute('aria-label','空将领位');b.append(this.api.uiImage('button_add_generals.png',78,78));const name=document.createElement('span');name.className='commander-name';b.append(name);b.disabled=this.recruiting||!!this.deployment||!!this.tagDraft;}
      if(!this.recruiting)for(const [i,card] of [...roster.children].entries()){card.style.gridRow=i%2+1;card.style.gridColumn=Math.floor(i/2)+1;}
      for(const id of ['hq-recruit-band','hq-refresh','hq-buy-buttons','hq-candidate-ornaments'])document.getElementById(id)?.remove();
      if(this.recruiting){const band=document.createElement('div');band.id='hq-recruit-band';screen.insertBefore(band,roster);
        const ornaments=this.recruitmentOrnaments(this.rating);
        if(ornaments)screen.insertBefore(ornaments,roster);
        const refresh=this.api.button('',()=>this.transact({op:'refresh',group:this.rating}),screen);refresh.id='hq-refresh';refresh.className='native-command blue';refresh.setAttribute('aria-label','刷新将领');for(let i=0;i<3;i++)refresh.append(this.api.uiImage('button_refresh.png',13,16));
        for(const side of ['left','right']){const ornament=this.api.uiImage('pattern_getgeneral_2_1.png',36,26);ornament.className='hq-refresh-ornament '+side;ornament.setAttribute('aria-hidden','true');refresh.append(ornament);}
        const counter=document.createElement('span');counter.className='hq-refresh-count';refresh.append(counter);this.updateRefreshCount();this.focusRecruitmentCards();this.drawPurchases();this.syncRecruitmentBusy();}
      roster.scrollLeft=scroll;this.headquartersControls();
      const count=document.getElementById('hq-count');
      count.hidden=this.recruiting;count.replaceChildren(this.lettering(entries.length+' / '+(this.deployment?slots:capacity),'font_char_2_hd','#404040'));
      document.getElementById('hq-deployment-quota')?.remove();
      if(this.deployment){
        const quota=document.createElement('div'),icon=this.manifest.layouts.form_deploygeneral.children.find(e=>e.attributes.id==='image_depnums')?.attributes;
        quota.id='hq-deployment-quota';
        quota.append(this.api.uiImage(icon?.name||'generalnumber.png',Number(icon?.w)||26,Number(icon?.h)||19),this.lettering((this.deploymentQuota?.used??0)+' / '+(this.deploymentQuota?.limit??'∞'),'font_char_4_hd','#404040'));
        screen.append(quota);
      }
      this.renderHeadquartersPresentation?.();
    }
    updateHeadquartersBalance(){
      const balance=document.getElementById('hq-medals');
      if(!balance.children.length)balance.append(this.api.uiImage('medals.png',13,17),document.createElement('span'),this.api.uiImage('badges.png',13,17),document.createElement('span'));
      for(const [index,value] of [[1,this.data.medals],[3,this.data.badges]]){
        const label=balance.children[index];
        if(label.dataset.balance!==String(value)){
          const next=this.lettering(value,'font_char_2_hd','#ebe6e1');next.dataset.balance=String(value);label.replaceWith(next);
        }
      }
    }
    recruitmentOrnaments(rating){
      if(rating===0)return null;
      const ornaments=document.createElement('div');
      ornaments.id='hq-candidate-ornaments';ornaments.dataset.count=[6,4,2][rating];ornaments.setAttribute('aria-hidden','true');
      for(const side of rating===2?['outer-left','inner-left','inner-right','outer-right']:['outer-left','outer-right']){
        const image=this.api.uiImage('pattern_getgeneral_2_1.png',57.6,41.6);image.className=side;ornaments.append(image);
      }
      return ornaments;
    }
    prepareHeadquartersImages(nodes){
      return Promise.all(nodes.flatMap(node=>Array.from(node.querySelectorAll('img[src]'),image=>image.decode().catch(()=>{}))));
    }
    transitionHeadquarters(change){
      return this.transitionPage(async()=>{
        change();
        this.drawRoster();
        await this.prepareHeadquartersImages([document.getElementById('hq-screen')]);
      });
    }
    openRecruitment(rating=0){
      if(this.recruiting)return this.changeRecruitmentSection(rating);
      if(this.deployment||this.tagDraft)return;
      return this.transitionHeadquarters(()=>{
        this.closeHeadquartersFilter?.(true);
        this.hqPage=null;this.recruiting=true;this.rating=rating;this.offer=null;
      });
    }
    changeRecruitmentSection(rating){
      if(this.refreshPending||this.recruitPending)return;
      this.requestedRecruitmentSection=rating;
      if(rating!==this.rating)return this.updateRecruitmentOffers(rating);
    }
    selectRecruitmentOffer(definition){
      if(this.refreshPending||this.recruitPending||!this.recruiting)return;
      this.offer=definition;this.focusRecruitmentCards();this.drawPurchases();
    }
    focusRecruitmentCards(){
      const cards=[...document.getElementById('hq-roster').children],first=cards.find(card=>card.dataset.offer);
      for(const card of cards){card.setAttribute('aria-pressed',String(!!this.offer&&card.dataset.offer===this.offer.id));
        card.dataset.defaultFocus=String(!this.offer&&card===first);}
    }
    syncRecruitmentBusy(){
      const screen=document.getElementById('hq-screen');if(!this.recruiting)return;
      const busy=!!(this.refreshPending||this.recruitPending),refresh=document.getElementById('hq-refresh');
      if(refresh){refresh.disabled=busy;refresh.setAttribute('aria-busy',String(!!this.refreshPending));}
      for(const button of screen.querySelectorAll('#hq-roster .commander-open,#hq-roster .commander-info'))button.disabled=busy;
      this.syncHeadquartersPresentation?.();
    }
    fitRecruitmentPurchases(){
      const row=document.getElementById('hq-buy-buttons'),screen=document.getElementById('hq-screen');if(!row||screen.hidden)return;
      const card=[...document.getElementById('hq-roster').children].find(card=>card.dataset.offer===this.offer?.id);if(!card)return;
      const frame=screen.getBoundingClientRect(),bounds=card.getBoundingClientRect(),scale=frame.width/screen.offsetWidth;
      const center=(bounds.left+bounds.width/2-frame.left)/scale,left=Math.max(4,Math.min(center-row.offsetWidth/2,screen.clientWidth-row.offsetWidth-4));
      row.style.left=left+'px';row.style.top=((bounds.bottom-frame.top)/scale+2)+'px';row.style.transformOrigin=(center-left)+'px 0';
    }
    drawPurchases(){
      this.syncHeadquartersPresentation?.();
      document.getElementById('hq-buy-buttons')?.remove();if(!this.offer||!this.recruiting||this.refreshPending)return;
      const definition=this.offer,group=this.rating;
      const row=document.createElement('div');row.id='hq-buy-buttons';document.getElementById('hq-screen').append(row);
      for(const [currency,op,price,balance] of [['medals','recruit',definition.price,this.data.medals],['badges','recruit_badge',definition.badgePrice,this.data.badges]]){
        if(price<=0)continue;const b=this.api.button('',async()=>{
          if(this.recruitPending||this.refreshPending)return;
          this.recruitPending=true;this.syncRecruitmentBusy();for(const button of row.querySelectorAll('button'))button.disabled=true;
          try{await this.transact({op,commander:definition.id,group});if(this.offer===definition)this.offer=null;}
          finally{this.recruitPending=false;this.syncRecruitmentBusy();this.drawPurchases();}
        },row);b.className='native-command'+(currency==='badges'?' red':'');b.setAttribute('aria-label',(currency==='badges'?'徽章':'勋章')+'招募 '+price);b.disabled=!!this.recruitPending||balance<price;b.append(this.api.uiImage(currency+'.png',13,17),this.lettering(price,'font_text_3_cn_hd','#ebe6e1',32,'center',{singleLine:true,shrinkWidth:true,maxHeight:24}));
      }
      this.fitRecruitmentPurchases();this.api.popup(row);
    }
    updateRefreshCount(){
      const refresh=document.getElementById('hq-refresh');if(!refresh)return;
      const remaining=this.data.refresh?.[this.rating]?.remaining,counter=refresh.querySelector('.hq-refresh-count');
      counter.hidden=remaining==null;
      if(counter.dataset.value!==String(remaining)){
        counter.replaceChildren(...(remaining==null?[]:[this.lettering(remaining,'font_char_2_hd','#ebe6e1')]));counter.dataset.value=String(remaining);
      }
      refresh.title=remaining==null?'刷新将领':'剩余 '+remaining+' 次';
    }
    cancelRecruitmentReveal(){this.recruitmentReveal?.cancel();}
    async updateRecruitmentOffers(rating=this.rating){
      const switching=rating!==this.rating,data=this.data,view=this.headquartersView;
      const roster=document.getElementById('hq-roster'),definitions=new Map(data.definitions.map(d=>[d.id,d]));
      const existing=new Map([...roster.children].map(card=>[card.dataset.offer,card]));
      const entries=(data.offers[rating]||[]).map(id=>definitions.get(id)).filter(Boolean);
      const cards=entries.map(definition=>{
        const key=JSON.stringify(definition),old=existing.get(String(definition.id));
        const card=old?.ew4OfferKey===key?old:this.card(definition,null,()=>this.selectRecruitmentOffer(definition));
        card.dataset.offer=definition.id;card.ew4OfferKey=key;return card;
      });
      for(let i=cards.length;i<[6,4,2][rating];i++){
        const card=document.createElement('button');card.className='commander-card empty-commander';card.disabled=true;card.setAttribute('aria-label','空将领位');
        const name=document.createElement('span');name.className='commander-name';card.append(this.api.uiImage('button_add_generals.png',78,78),name);cards.push(card);
      }
      const ornaments=switching?this.recruitmentOrnaments(rating):null;
      await Promise.all([root.Ew4OriginalUI.prepareText(entries.map(d=>this.presentedCommander(d).name).join('')),
        this.prepareHeadquartersImages(ornaments?[...cards,ornaments]:cards)]);
      const screen=document.getElementById('hq-screen');
      if(this.data!==data||!this.recruiting||this.headquartersView!==view||screen.hidden)return;
      if(switching){
        if(this.requestedRecruitmentSection!==rating||this.rating===rating||this.refreshPending||this.recruitPending)return;
        this.rating=rating;
        roster.dataset.count=[6,4,2][rating];
        for(const [section,tab] of [...document.querySelectorAll('#hq-filters [role=tab]')].entries())
          tab.setAttribute('aria-selected',String(section===rating));
        document.getElementById('hq-candidate-ornaments')?.remove();
        if(ornaments)screen.insertBefore(ornaments,document.getElementById('hq-recruit-band'));
      }else if(this.rating!==rating)return;
      this.offer=null;for(const card of cards)card.setAttribute('aria-pressed','false');
      const animated=!switching&&!matchMedia('(prefers-reduced-motion: reduce)').matches&&entries.length>0;
      if(animated)for(const card of cards)if(card.dataset.offer)card.classList.add('academy-queued');
      // Keep the surrounding frame mounted; each portrait reveals inside a fixed slot.
      for(let i=0;i<cards.length;i++)if(roster.children[i]!==cards[i])roster.insertBefore(cards[i],roster.children[i]||null);
      while(roster.children.length>cards.length)roster.lastElementChild.remove();
      this.updateHeadquartersBalance();
      this.updateRefreshCount();this.focusRecruitmentCards();this.drawPurchases();this.syncRecruitmentBusy();
      if(!animated)return;
      const reveal={cancelled:false,timer:null,wake:null,cancel(){this.cancelled=true;clearTimeout(this.timer);this.wake?.();}};
      this.recruitmentReveal=reveal;
      const wait=ms=>new Promise(resolve=>{reveal.wake=resolve;reveal.timer=setTimeout(resolve,ms);});
      try{
        await wait(35);
        for(const card of cards){
          if(reveal.cancelled||this.headquartersView!==view||!this.recruiting)break;
          if(!card.dataset.offer)continue;
          card.classList.remove('academy-queued');card.classList.add('academy-revealing');
          await wait(140);card.classList.remove('academy-revealing');
        }
      }finally{
        for(const card of cards)card.classList.remove('academy-queued','academy-revealing');
        if(this.recruitmentReveal===reveal)this.recruitmentReveal=null;
      }
    }
    async transact(args){
      if(args.op==='refresh'){
        if(this.refreshPending||this.recruitPending)return;
        const view=this.headquartersView;this.refreshPending=true;this.offer=null;this.focusRecruitmentCards();this.drawPurchases();this.syncRecruitmentBusy();
        try{
          this.data=await this.api.rpc('commander',{revision:this.data.revision,...args});
          if(document.getElementById('hq-screen').hidden)return;
          if(this.recruiting&&this.rating===args.group&&this.headquartersView===view)await this.updateRecruitmentOffers();else this.drawRoster();
        }finally{this.refreshPending=false;this.syncRecruitmentBusy();}
        return;
      }
      const previous=this.data.roster;
      this.data=await this.api.rpc('commander',{revision:this.data.revision,...args});
      if(!document.getElementById('hq-screen').hidden)this.drawRoster();
      if(args.op==='recruit'||args.op==='recruit_badge')this.acquiredCommanders(previous);
    }
    async saveMenu(saving,mode,tutorial){
      const slots=await this.api.rpc('saves',{mode}),layout=this.manifest.layouts.form_save;
      const body=this.api.detail(saving?'title_savegame':'title_loadgame',352,235);body.className='save-slots';
      const auto=document.createElement('div');auto.className='autosave-band';
      auto.append(this.lettering(this.text('text_autosave'),'font_text_2_cn_hd','#646464',100,'center'),this.api.uiImage('pattern_stage_intro.png',36,12));body.append(auto);
      for(const slot of slots){
        const attrs=layout.children.find(e=>e.attributes.id==='group_save_'+slot.slot).attributes;
        const panel=document.createElement('section');panel.className='save-slot';
        Object.assign(panel.style,{left:attrs.x+'px',top:(Number(attrs.y)-27)+'px',width:attrs.w+'px',height:attrs.h+'px'});
        const title=document.createElement('div');title.className='save-name';title.append(this.lettering(slot.corrupt?'存档损坏':slot.exists?slot.name:this.text('text_empty'),'font_text_2_cn_hd','#ebe6e1',110,'center'));panel.append(title);
        if(slot.exists||slot.corrupt){const mod=document.createElement('div');mod.className='save-mod-name';mod.textContent=slot.modName||'原版';mod.title=mod.textContent;mod.setAttribute('aria-label','所属Mod或存档标注：'+mod.textContent);panel.append(mod);}
        const date=document.createElement('div');date.className='save-date';
        if(slot.savedAt){const d=new Date(slot.savedAt),pad=n=>String(n).padStart(2,'0');date.append(this.lettering(d.getFullYear()+'/'+pad(d.getMonth()+1)+'/'+pad(d.getDate())+' '+pad(d.getHours())+':'+pad(d.getMinutes()),'font_char_1_hd','#404040',110,'center'));}panel.append(date);
        if(slot.country){const flag=this.countryFlag(slot.country,25.5,15);flag.className='save-country';panel.append(flag);}
        const titleText=(saving?'保存到':'载入')+(slot.slot===0?'自动存档':'存档 '+slot.slot)+(slot.exists?' '+slot.name+' 回合 '+slot.round:' 空');
        const command=this.api.button('',async()=>{
          if(saving){await this.api.rpc('save',{slot:slot.slot,mode,tutorial});document.getElementById('detail-modal').hidden=true;this.api.notice('已保存');}
          else await this.api.load(slot.slot,mode);
        },panel);
        command.className='save-slot-confirm';command.setAttribute('aria-label',titleText);command.title=titleText;
        command.disabled=saving?slot.slot===0:!slot.exists||slot.corrupt||slot.compatible===false;
        command.append(this.api.uiImage('button_ok_gray_noshadow.png',30));body.append(panel);
      }
    }
    abilityDefinitions(){
      const definitions=[['infantry','步兵','upgrade_tag_infantry'],['cavalry','骑兵','upgrade_tag_cavalry'],['artillery','炮兵','upgrade_tag_artillery'],['naval','海军','upgrade_tag_ship'],['fort','要塞','upgrade_tag_fortress'],['commerce','商业','generalsinfo_trade'],['movement','移动','generalsinfo_move'],['training','训练','generalsinfo_training']]
        .map(([id,name,icon])=>({id,name,icon:icon+'.png'})).concat(this.data.commanderAbilities||[]);
      const order=this.data.commanderAbilityOrder||[],byId=new Map(definitions.map(ability=>{
        const override=this.data.commanderAbilityPresentation?.[ability.id];return [ability.id,{...ability,name:override?.name??ability.name,icon:override?.icon??ability.icon}];
      }));
      return order.concat(definitions.map(a=>a.id).filter(id=>!order.includes(id))).map(id=>byId.get(id)).filter(Boolean);
    }
    abilityIcon(ability,width=22,height=21.5){
      if(!ability.icon.startsWith('rewrite/'))return this.api.uiImage(ability.icon,width,height);
      const image=document.createElement('img');image.src='/content/extensions/'+ability.icon.slice(8).split('/').map(encodeURIComponent).join('/');image.width=width;image.height=height;image.alt='';return image;
    }
    abilityStarOutline(color){
      const id='ability-star-outline-'+color.slice(1).toLowerCase();
      if(!document.getElementById(id)){
        const ns='http://www.w3.org/2000/svg';
        const node=(name,attrs)=>{const el=document.createElementNS(ns,name);for(const [key,value] of Object.entries(attrs))el.setAttribute(key,String(value));return el;};
        let bank=document.getElementById('ability-star-outline-filters');
        if(!bank){bank=node('svg',{id:'ability-star-outline-filters',width:0,height:0,'aria-hidden':'true'});bank.style.position='absolute';bank.style.pointerEvents='none';document.body.append(bank);}
        const filter=node('filter',{id,x:'-30%',y:'-30%',width:'160%',height:'160%','color-interpolation-filters':'sRGB'});
        for(const [radius,tint,result] of [[1.15,color,'outer'],[.5,'#ffffff','core']]){
          filter.append(node('feMorphology',{in:'SourceAlpha',operator:'dilate',radius,result:result+'Alpha'}),node('feFlood',{'flood-color':tint,result:result+'Tint'}),node('feComposite',{in:result+'Tint',in2:result+'Alpha',operator:'in',result}));
        }
        const merge=node('feMerge',{});for(const name of ['outer','core','SourceGraphic'])merge.append(node('feMergeNode',{in:name}));
        filter.append(merge);bank.append(filter);
      }
      return 'url(#'+id+')';
    }
    commanderInfo(definition,held,onClose){
      definition=this.presentedCommander(definition);
      this.commanderReturn=onClose;
      const hasSkins=this.api.portraits?.hasSkins(definition.id);
      const abilityDefinitions=this.abilityDefinitions(),abilityRows=Math.ceil(abilityDefinitions.length/2);
      const body=this.api.detail('title_unitinfo',440,217+(abilityRows-4)*27+(hasSkins?32:0),null,onClose);body.className='commander-detail';
      const card=document.createElement('div');card.className='commander-detail-card';const portrait=this.card(definition,held,()=>{});portrait.querySelector('.commander-info').remove();portrait.querySelector('.commander-tag')?.remove();delete portrait.dataset.locked;card.append(portrait);body.append(card);
      const equipment=document.createElement('div');equipment.className='commander-equipment'+(held?.battle?' battle-equipment':'');const title=document.createElement('div');title.className='commander-equipment-title';title.append(this.lettering(this.text('text_equipitem')));equipment.append(title);
      const items=document.createElement('div');items.className='commander-equipment-slots';for(let i=0;i<(this.data.equipmentCapacity??2);i++){const marker=this.data.items.find(m=>m.id===held?.items[i]);items.append(this.api.uiImage(marker?.image||'item_blank.png',45));}equipment.append(items);body.append(equipment);
      const skills=document.createElement('div');
      body.append(skills);
      const ranks=document.createElement('div');ranks.className='commander-ranks';
      for(const [track,effect,value] of [['rank','hp',held?.healthBonus??definition.healthBonus],['title','recover',held?.healing??definition.healing]]){const row=document.createElement('div');row.append(this.progressionBadge(track,held?.learning[track]??{level:definition[track],experience:0}));const icon=this.api.uiImage('marker_'+effect+'_dark.png',17);icon.className='rank-effect';row.append(icon,this.lettering(value,'font_char_2_hd'));ranks.append(row);}body.append(ranks);
      const abilities=document.createElement('div');abilities.className='commander-abilities';
      abilities.style.height=(abilityRows*27+1)+'px';
      body.append(abilities);
      if(held&&!this.deployment&&!held.battle){const regroup=this.api.button('',()=>this.regroup(held.id),equipment);regroup.className='native-command orange regroup';regroup.disabled=held.locked;regroup.setAttribute('aria-label',this.text('btn_regroup'));regroup.append(this.lettering(this.text('btn_regroup'),'font_text_3_cn_hd','#ebe6e1'));}
      const item=this.api.button('',()=>held?.battle?this.battleEquipment(held,()=>this.commanderInfo(definition,held,onClose)):this.equipment(held.id),equipment);item.className='native-command blue equip';item.disabled=!held||!!this.deployment||!!held.locked&&!held.battle;item.setAttribute('aria-label',this.text('btn_item'));item.append(this.lettering(this.text('btn_item'),'font_text_3_cn_hd','#ebe6e1'));
      if(hasSkins){const skin=this.api.button('皮肤',()=>this.api.portraits.openSkins(definition.id).catch(e=>this.api.notice(e.message)),card);skin.className='commander-skin-button';skin.setAttribute('aria-label','更换'+definition.name+'皮肤');}
      let signature,displayName=definition.name;
      this.refreshCommanderSkinPanel=()=>{
        if(!portrait.isConnected||document.getElementById('detail-modal').hidden){
          this.refreshCommanderSkinPanel=null;
          return;
        }
        const panel=this.api.portraits?.commanderPanel?.(definition.id);
        const next=JSON.stringify(panel??null);
        if(next===signature)return;
        signature=next;
        this.dismissSkillTip();
        const name=panel?.displayName??definition.name;
        if(name!==displayName){
          displayName=name;
          portrait.setAttribute('aria-label',name);
          portrait.querySelector('.commander-open').setAttribute('aria-label',name);
          portrait.querySelector('.commander-name').replaceChildren(this.lettering(name,'font_text_2_cn_hd','#ebe6e1',74,'center',{singleLine:true}));
        }
        const slots=definition.skills.slice();
        for(const [index,replacement] of Object.entries(panel?.skillOverrides??{})){
          const old=slots[index];
          slots[index]=replacement&&old?{...replacement,order:old.order,x:old.x,y:old.y}:replacement;
        }
        this.drawCommanderPanelSkills(skills,panel?.skills??slots.filter(Boolean));
        this.drawCommanderPanelAbilities(abilities,abilityDefinitions,definition,held,panel);
      };
      this.refreshCommanderSkinPanel();
    }
    drawCommanderPanelSkills(skills,slots){
      skills.replaceChildren();skills.className='commander-skills';
      skills.removeAttribute('style');delete skills.dataset.layout;
      for(let index=0;index<Math.max(this.data.skillLayout?0:4,slots.length);index++){
        const row=document.createElement('div');row.className='skill-row';const skill=slots[index];
        if(skill){
          row.dataset.skill=skill.id;
          row.dataset.level=String(skill.level);
          row.append(Ew4SkillUI.icon(skill,19,this.api.uiImage),this.lettering(skill.name));
          const info=this.api.button('',()=>this.skillTip(row,skill,true),row);info.className='skill-info';info.setAttribute('aria-label',skill.name+'说明');info.append(this.api.uiImage('button_generalinfo_blue.png',18));
          row.onpointerenter=()=>this.skillTip(row,skill);row.onpointerleave=()=>{if(!this.skillPinned)this.dismissSkillTip();};
          info.onfocus=()=>this.skillTip(row,skill);info.onblur=()=>{if(!this.skillPinned)this.dismissSkillTip();};
        }skills.append(row);
      }
      Ew4SkillUI.layout(skills,this.data.skillLayout,slots);
    }
    drawCommanderPanelAbilities(abilities,abilityDefinitions,definition,held,panel){
      abilities.replaceChildren();
      const values=held?.learning.abilities||definition.abilities;
      for(const ability of abilityDefinitions){
        const key=ability.id,base=key==='training'?(held?.training??definition.training):values[key]??0;
        const count=panel?.abilities?.[key]??(panel?.replaceAbilities?0:base);
        const row=document.createElement('div');row.className='commander-ability';row.dataset.ability=key;row.title=ability.name+' '+count;row.setAttribute('aria-label',key+' '+count);row.append(this.abilityIcon(ability));
        const stars=document.createElement('div');stars.className='ability-stars';stars.dataset.value=String(count);
        // Color promotion is opt-in Mod presentation; unconfigured content keeps the default artwork/count.
        const starRule=this.data.commanderAbilityStars;
        const fiveSlots=starRule?.mode==='fiveSlots'&&count<=10;
        const color=fiveSlots?(starRule.commanders[definition.id]??starRule.countries[definition.country]??starRule.defaultColor):null;
        const promoted=fiveSlots?Math.max(0,count-5):0;
        const starCount=fiveSlots?Math.min(5,count):(count>5?1:count);
        if(fiveSlots){stars.dataset.mode='fiveSlots';stars.dataset.color=color;stars.dataset.promoted=String(promoted);const glow=starRule.glowColors?.[color]||'#ffffff';stars.style.setProperty('--ability-star-glow',glow);if(promoted)stars.style.setProperty('--ability-star-outline-filter',this.abilityStarOutline(glow));}
        for(let i=0;i<starCount;i++){
          const colored=fiveSlots&&i<promoted;
          const image=colored?this.abilityIcon({icon:starRule.palette[color]},13.5,12.5):this.api.uiImage('star_middle.png',13.5,12.5);
          if(colored)image.dataset.promoted='true';stars.append(image);
        }
        if(count>10||!fiveSlots&&count>5){stars.classList.add('ability-stars-count');stars.append(this.lettering('\u00d7'+count,'font_char_2_hd','#404040',106,'left',{size:12,singleLine:true,shrinkWidth:true,inkCenter:true,maxHeight:19}));}
        row.append(stars);abilities.append(row);
      }
    }
  }
  root.Ew4Menus={Menus};
})(globalThis);
