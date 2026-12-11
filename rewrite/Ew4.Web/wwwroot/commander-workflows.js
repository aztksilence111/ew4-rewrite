'use strict';
(function(){
  const proto=Ew4Menus.Menus.prototype;
  proto.native=function(id,onClose){return new Ew4NativeUI.Layout(this.api,id,onClose);};
  proto.held=function(id){return this.data.roster.find(c=>c.id===id);};
  proto.definition=function(held){return this.data.definitions.find(d=>d.id===held.definitionId);};
  proto.canEquipItem=function(held,item){
    const policy=this.data.equipmentPolicy||{},key=item.displayId||item.id;
    const copies=held.items.filter(id=>{const equipped=this.data.items.find(i=>i.id===id);return (equipped?.displayId||id)===key;}).length;
    const limit=policy.allowDuplicates===false?1:(policy.maximumCopiesPerCommander??Infinity);
    return !item.consumable&&item.available>0&&held.items.length<(this.data.equipmentCapacity??Infinity)&&copies<limit;
  };
  proto.inventoryItems=function(items,held=[]){
    const groups=new Map();
    for(const item of items){const key=item.displayId||item.id;if(!groups.has(key))groups.set(key,[]);groups.get(key).push(item);}
    return Array.from(groups.values(),copies=>{
      // Commands use an actual spare copy's legacy ID; grouping never rewrites the account.
      const item=copies.find(i=>i.available>0&&!held.includes(i.id))||copies.find(i=>i.available>0)||copies[0];
      return {...item,quantity:copies.reduce((n,i)=>n+i.quantity,0),available:copies.reduce((n,i)=>n+i.available,0)};
    });
  };
  proto.shopOffers=function(data){
    const items=new Map(data.items.map(i=>[i.id,i])),selected=new Map();
    for(const offer of data.offers){
      const item=items.get(offer.itemId);if(!item||item.consumable)continue;
      const key=item.displayId||item.id,old=selected.get(key);
      if(!old||!old.available&&offer.available)selected.set(key,offer);
    }
    return data.offers.filter(offer=>{const item=items.get(offer.itemId);return !item||item.consumable||selected.get(item.displayId||item.id)===offer;});
  };
  proto.progressionBadge=function(track,state){
    const threshold=this.data.progression?.[track]?.[state.level],capped=threshold===null,known=Number.isFinite(threshold)&&threshold>0;
    const ratio=capped?1:known?Math.max(0,Math.min(1,state.experience/threshold)):0;
    const badge=document.createElement('span');badge.className='rank-gauge';badge.dataset.track=track;badge.dataset.level=state.level;badge.dataset.experience=state.experience;
    badge.setAttribute('role','progressbar');badge.setAttribute('aria-label',track==='rank'?'军衔经验':'爵位经验');
    badge.setAttribute('aria-valuemin','0');if(capped||known){badge.setAttribute('aria-valuemax',capped?1:threshold);badge.setAttribute('aria-valuenow',capped?1:Math.min(threshold,state.experience));}
    badge.setAttribute('aria-valuetext',capped?'MAX':known?state.experience+' / '+threshold:String(state.experience));badge.title=badge.getAttribute('aria-label')+' '+badge.getAttribute('aria-valuetext');
    badge.dataset.sweep=ratio*180;
    const canvas=document.createElement('canvas');canvas.width=canvas.height=57;canvas.setAttribute('aria-hidden','true');badge.append(canvas);
    const board=this.api.uiImage(track==='rank'?'borad_rank.png':'borad_standing.png',57),bar=this.api.uiImage(track==='rank'?'bar_rank.png':'bar_standing.png',70,40);
    const icon=state.level>0?this.api.uiImage((track==='rank'?'rank_':'class_')+state.level+'.png',42,48):null;
    Promise.all([board,bar,icon].filter(Boolean).map(image=>image.decode())).then(()=>{
      const draw=canvas.getContext('2d');draw.drawImage(board,0,0,57,57);
      if(ratio>0){
        const overlay=document.createElement('canvas');overlay.width=overlay.height=57;const ink=overlay.getContext('2d');
        ink.beginPath();ink.moveTo(28,28);ink.arc(28,28,60,Math.PI,Math.PI+ratio*Math.PI);ink.closePath();ink.clip();ink.drawImage(bar,-7,-2,70,40);
        // Clip the paint to the original gray track before scaling the whole badge.
        const base=draw.getImageData(0,0,57,57).data,paint=ink.getImageData(0,0,57,57);
        for(let i=0;i<base.length;i+=4)paint.data[i+3]*=base[i]===base[i+1]&&base[i]===base[i+2]?Math.min(1,base[i]/64)*base[i+3]/255:0;
        ink.putImageData(paint,0,0);draw.drawImage(overlay,0,0);
      }
      if(icon){const scale=Math.min(42/icon.naturalWidth,48/icon.naturalHeight),w=icon.naturalWidth*scale,h=icon.naturalHeight*scale;draw.drawImage(icon,28-w/2,28-h/2,w,h);}
      badge.dataset.ready='true';
    }).catch(error=>this.api.notice(error.message));
    return badge;
  };
  proto.reopenCommander=function(id){const held=this.held(id);if(held)this.commanderInfo(this.definition(held),held,this.commanderReturn);};
  proto.updateAccount=async function(args,{refreshRoster=true}={}){this.data=await this.api.rpc('commander',{revision:this.data.revision,...args});if(refreshRoster)this.drawRoster();};
  proto.acquiredCommanders=function(previous,onClose){
    const known=new Set(previous.map(c=>c.id)),added=this.data.roster.filter(c=>!known.has(c.id));
    const show=index=>{
      const held=added[index];if(!held){onClose?.();return;}
      const next=()=>show(index+1),l=this.native('form_getgeneraltips',next);
      l.fill('tcmder',this.card(this.definition(held),held,()=>{}));
      this.api.acquisitionEffect?.(l.body,()=>l.current());
      const confirm=document.getElementById('detail-confirm');
      confirm.hidden=false;confirm.setAttribute('aria-label','确认获得将领');confirm.onclick=()=>this.api.closeDetail();
      // Keep the acquisition notice open when viewing its commander's details.
      l.get('tcmder').querySelector('.commander-info').onclick=e=>{e.stopPropagation();this.commanderInfo(this.definition(held),held,()=>show(index));};
    };
    show(0);
  };
  proto.editCommanderTags=async function(){
    if(this.tagSaving)return;
    if(!this.tagDraft){
      this.tagDraft=new Set(this.data.roster.filter(c=>c.tag).map(c=>c.id));
      this.syncCommanderTagMode();return;
    }
    this.tagSaving=true;this.syncCommanderTagMode();
    try{
      this.data=await this.api.rpc('commander',{op:'tags',revision:this.data.revision,taggedCommanders:[...this.tagDraft]});
      this.tagDraft=null;
      this.reorderTaggedRoster();
    }catch(error){this.api.notice(error.message);}
    finally{this.tagSaving=false;this.syncCommanderTagMode();}
  };
  proto.syncCommanderCardTag=function(card,tagged,locked,editing=false){
    const marker=card.querySelector('.commander-tag');
    if(tagged&&!marker){
      const tag=document.createElement('span');tag.className='commander-tag';tag.setAttribute('aria-label','已标记');card.append(tag);
    }else if(!tagged)marker?.remove();
    card.title=[tagged?'已标记':'',locked?'已派遣':''].filter(Boolean).join(' · ');
    const open=card.querySelector('.commander-open');
    if(editing)open.setAttribute('aria-pressed',String(tagged));else open.removeAttribute('aria-pressed');
  };
  proto.syncCommanderTagMode=function(){
    const editing=!!this.tagDraft,screen=document.getElementById('hq-screen'),roster=document.getElementById('hq-roster');
    screen.classList.toggle('tag-editing',editing);
    document.getElementById('hq-recruit').disabled=editing;
    document.getElementById('hq-back').disabled=this.tagSaving;
    const heldById=new Map(this.data.roster.map(held=>[held.id,held]));
    for(const card of roster.children){
      const held=heldById.get(card.dataset.commander);
      if(held)this.syncCommanderCardTag(card,editing?this.tagDraft.has(held.id):!!held.tag,held.locked,editing);
      else if(card.classList.contains('empty-commander'))card.disabled=editing;
    }
    this.updateCommanderTagControls();
    this.renderHeadquartersFilters();
    this.syncHeadquartersPresentation?.();
  };
  proto.reorderTaggedRoster=function(){
    const roster=document.getElementById('hq-roster'),scroll=roster.scrollLeft;
    const cards=new Map(Array.from(roster.querySelectorAll('[data-commander]'),card=>[card.dataset.commander,card]));
    const definitions=new Map(this.data.definitions.map(definition=>[definition.id,definition]));
    const owned=new Map(this.data.roster.map(held=>[held.definitionId,held]));
    let next=roster.firstElementChild,index=0;
    for(const definition of this.rosterDefinitions(definitions,owned)){
      const card=cards.get(owned.get(definition.id).id);
      if(!card)continue;
      if(card===next)next=next.nextElementSibling;else roster.insertBefore(card,next);
      card.style.gridRow=index%2+1;card.style.gridColumn=Math.floor(index/2)+1;index++;
    }
    roster.scrollLeft=scroll;
  };
  proto.updateCommanderTagControls=function(){
    const editing=!!this.tagDraft,tags=document.getElementById('hq-tags');
    for(const id of ['hq-princess','hq-shop'])document.getElementById(id).disabled=editing;
    if(tags.getAttribute('aria-pressed')!==String(editing)){
      tags.classList.toggle('orange',editing);tags.classList.toggle('blue',!editing);
      tags.setAttribute('aria-label',editing?'确认标签':'标签');tags.title=editing?'确认标签':'赋予标签';
      tags.setAttribute('aria-pressed',String(editing));
      tags.replaceChildren(this.lettering(editing?'确认':'标签','font_text_3_cn_hd','#ebe6e1'));
    }
    tags.disabled=this.tagSaving;
  };
  proto.headquartersControls=function(){
    for(const id of ['hq-princess','hq-shop','hq-tags'])document.getElementById(id)?.remove();
    if(this.recruiting||this.deployment)return;
    const layout=this.manifest.layouts.form_deploygeneral;
    for(const [native,id,title,action] of [['btn_princess','hq-princess',this.text('btn_princess'),()=>this.princesses()],['btn_shop','hq-shop',this.text('title_shop'),()=>this.shop()]]){
      const a=layout.children.find(e=>e.attributes.id===native).attributes,b=this.api.button('',action,document.getElementById('hq-screen'));
      b.id=id;b.className='native-command'+(native==='btn_shop'?' blue':'');b.setAttribute('aria-label',title);
      Object.assign(b.style,{position:'absolute',left:a.x+'px',top:a.y+'px',width:a.w+'px',height:a.h+'px'});
      b.append(native==='btn_shop'?this.api.uiImage('image_shop.png',20,16):this.lettering(title,'font_text_3_cn_hd','#ebe6e1'));
    }
    const tags=this.api.button('',()=>this.editCommanderTags(),document.getElementById('hq-screen'));
    tags.id='hq-tags';tags.className='native-command';this.updateCommanderTagControls();
  };
  proto.dismissSkillTip=function(){this.skillPopup?.remove();this.skillEvents?.();this.skillEvents=null;this.skillPopup=null;this.skillAnchor=null;this.skillPinned=false;};
  proto.skillTip=function(anchor,skill,pin=false){
    if(this.skillAnchor===anchor&&this.skillPopup){if(pin){if(this.skillPinned)this.dismissSkillTip();else this.skillPinned=true;}return;}
    this.dismissSkillTip();this.skillAnchor=anchor;this.skillPinned=pin;
    const tip=document.createElement('div');tip.id='commander-skill-tip';tip.className='skill-tooltip';tip.setAttribute('role','tooltip');
    const content=document.createElement('div');content.className='skill-tooltip-content';content.tabIndex=0;content.setAttribute('aria-label','技能完整说明');content.append(this.lettering(skill.description,'font_text_2_cn_hd','#ebe6e1',140));tip.append(content);this.skillPopup=tip;
    const dialog=document.getElementById('detail-modal').firstElementChild;dialog.append(tip);
    const a=anchor.getBoundingClientRect(),d=dialog.getBoundingClientRect(),scale=d.width/dialog.offsetWidth;
    const left=a.left-d.left>170*scale;
    tip.classList.toggle('tip-right',!left);tip.style.left=((left?a.left-d.left-165*scale:a.right-d.left+8*scale)/scale)+'px';
    tip.style.top=Math.max(27,Math.min(dialog.offsetHeight-tip.offsetHeight-4,(a.top-d.top)/scale+(anchor.offsetHeight-tip.offsetHeight)/2))+'px';
    tip.style.setProperty('--tip-arrow-top',Math.max(0,Math.min(tip.offsetHeight-19,(a.top+a.bottom-2*d.top)/2/scale-parseFloat(tip.style.top)-9.5))+'px');
    tip.onclick=()=>this.dismissSkillTip();
    const outside=e=>{if(!anchor.contains(e.target)&&!tip.contains(e.target))this.dismissSkillTip();};
    const escape=e=>{if(e.key==='Escape'){e.stopPropagation();this.dismissSkillTip();}};
    document.addEventListener('pointerdown',outside);
    document.addEventListener('keydown',escape,true);
    this.skillEvents=()=>{document.removeEventListener('pointerdown',outside);document.removeEventListener('keydown',escape,true);};
  };
  proto.promotionShortcut=function(card,held,onClose){
    if(!held||held.locked||held.learning.rank.level>=Math.max(...Object.keys(this.data.rankHealth).map(Number))&&held.learning.title.level>=Math.max(...Object.keys(this.data.titleHealing).map(Number)))return;
    const b=document.createElement('button');b.className='promote-commander';b.setAttribute('aria-label','晋升');b.title='晋升';b.append(this.api.uiImage('button_lvlup.png',22,25));
    b.onclick=e=>{e.stopPropagation();this.promotion(held.id,onClose);};card.append(b);
  };
  proto.princesses=function(){
    const l=this.native('form_princess');
    for(const [index,p] of this.data.princesses.entries()){
      const d=this.presentedCommander(this.data.definitions.find(d=>d.id===p.definitionId)),card=this.card({...d,image:p.image},null,()=>this.commanderInfo(d,this.data.roster.find(c=>c.definitionId===d.id),()=>this.princesses()));
      card.querySelector('.commander-info').onclick=e=>{e.stopPropagation();this.commanderInfo(d,this.data.roster.find(c=>c.definitionId===d.id),()=>this.princesses());};
      card.classList.toggle('reward-claimed',p.claimed);l.get(index<4?'lbox_princess_up':'lbox_princess_dn').append(card);
      l.action('btn_go_'+(index+1),p.claimed?'已领取':'领取 '+d.name,async()=>{const previous=this.data.roster;await this.updateAccount({op:'claim',offer:p.id});this.acquiredCommanders(previous,()=>this.princesses());},p.unlocked&&!p.claimed);
      if(!p.unlocked&&!p.claimed&&p.unlockDescription){const button=l.get('btn_go_'+(index+1));button.title=p.unlockDescription;button.setAttribute('aria-label',d.name+'：'+p.unlockDescription);}
      if(p.claimed)l.text('btn_go_'+(index+1),'已领取');
    }
  };
  proto.itemButton=function(item,quantity,select){
    const b=this.api.button('',select,document.createElement('div'));b.className='native-item';b.setAttribute('aria-label',item?.name||'空物品位');
    if(item)b.dataset.itemId=item.id;
    b.append(this.api.uiImage(item?.image||'item_blank.png',45));
    if(item&&Number.isFinite(quantity)&&(item.consumable||quantity>1)){const n=document.createElement('span');n.className='item-quantity';n.append(this.lettering(quantity,'font_char_2_hd','#ebe6e1'));b.append(n);}
    return b;
  };
  proto.equipment=function(id,layout=null){
    const held=this.held(id),definition=this.definition(held),l=layout||this.native('form_deployitem',()=>this.reopenCommander(id));
    const description=l.get('group_desc'),equip=l.get('btn_equip');
    description.append(equip);
    Object.assign(equip.style,{left:'50%',transform:'translateX(-50%)',top:'auto',bottom:'4px',width:'83px',height:'30px'});
    Object.assign(l.get('text_desc').style,{height:(parseFloat(description.style.height)-60)+'px',overflowY:'auto'});
    l.text('btn_equip',this.text('btn_equip'),{size:15});
    if(!layout){
      const portrait=this.card(definition,held,()=>{});
      portrait.querySelector('.commander-info').onclick=e=>{e.stopPropagation();this.reopenCommander(id);};
      l.fill('tcmder',portrait);
    }
    l.get('lbox_equipitem').replaceChildren();l.get('grid_items').replaceChildren();
    const list=this.data.roster,index=list.indexOf(held);
    for(const [name,offset] of [['btn_prev',-1],['btn_next',1]])l.action(name,offset<0?'上一位将领':'下一位将领',()=>this.equipment(list[index+offset].id),index+offset>=0&&index+offset<list.length);
    for(const [key,track] of [['rank_military','rank'],['rank_nobility','title']])l.fill(key,this.progressionBadge(track,held.learning[track]));
    l.text('text_life',held.healthBonus);l.text('text_apply',held.healing);
    let chosen=null,removing=false;
    const choose=(item,remove,b)=>{
      if(l.equipmentPending)return;
      chosen=item;removing=remove;
      for(const n of l.body.querySelectorAll('.native-item'))n.setAttribute('aria-pressed',String(n===b));
      l.text('intitle_desc',item.name);l.text('text_desc',item.description);l.text('btn_equip',this.text(remove?'text_unequip':'btn_equip').replace('text_unequip','卸下'));
      l.action('btn_equip',remove?'卸下 '+item.name:'装备 '+item.name,async()=>{
        if(l.equipmentPending)return;l.equipmentPending=true;
        try{await this.updateAccount({op:remove?'unequip':'equip',commander:id,item:item.id},{refreshRoster:false});if(l.current())this.equipment(id,l);}
        finally{l.equipmentPending=false;}
      },!held.locked&&(remove||this.canEquipItem(held,item)));
    };
    for(let i=0;i<(this.data.equipmentCapacity??2);i++){
      const item=this.data.items.find(d=>d.id===held.items[i]);let b=this.itemButton(item,0,()=>item&&choose(item,true,b));b.disabled=!item;l.get('lbox_equipitem').append(b);
    }
    for(const item of this.inventoryItems(this.data.items,held.items).filter(i=>i.available>0)){
      let b=this.itemButton(item,item.available,()=>choose(item,false,b));l.get('grid_items').append(b);
    }
    l.action('btn_equip',this.text('btn_equip'),()=>{},false);l.text('intitle_desc','');
    this.equipmentKeys(l);
  };
  proto.equipmentKeys=function(l){
    l.body.ew4EquipmentKey=e=>{
      if(!l.current())return false;
      const key=e.key.toLowerCase();
      const id=key==='arrowleft'||key==='a'?'btn_prev':key==='arrowright'||key==='d'?'btn_next':e.code==='Space'||key===' '?'btn_equip':null;
      if(!id)return false;
      const button=l.get(id);
      if(!button.disabled&&!button.hidden&&!l.equipmentPending)button.click();
      return true;
    };
  };
  proto.battleEquipment=async function(held,onClose,layout=null){
    const l=layout||this.native('form_deployitem',onClose),definition=this.definition(held);
    const editable=!!held.editableEquipment,consumables=editable?await this.api.rpc('items',{unit:held.unit}):null;
    if(!l.current())return;
    if(!layout){const portrait=this.card(definition,held,()=>{});delete portrait.dataset.locked;portrait.querySelector('.commander-info').remove();l.fill('tcmder',portrait);}
    l.get('lbox_equipitem').replaceChildren();l.get('grid_items').replaceChildren();
    for(const [key,track] of [['rank_military','rank'],['rank_nobility','title']])l.fill(key,this.progressionBadge(track,held.learning[track]));
    l.text('text_life',held.healthBonus);l.text('text_apply',held.healing);
    const candidates=this.api.state().units.filter(u=>u.owner===this.api.state().playerFaction&&u.commanderId&&this.data.roster.some(c=>c.id===u.commanderId));
    const index=candidates.findIndex(u=>u.id===held.unit);
    for(const [key,offset] of [['btn_prev',-1],['btn_next',1]])l.action(key,offset<0?'上一位将领':'下一位将领',async()=>{
      if(l.equipmentPending)return;l.equipmentPending=true;
      try{
        const unit=candidates[index+offset];
        const info=await this.api.rpc('unit-info',{unit:unit.id,revision:this.api.state().revision});
        if(l.current()&&info.commander)await this.battleEquipment(info.commander,onClose);
      }finally{l.equipmentPending=false;}
    },index>=0&&index+offset>=0&&index+offset<candidates.length);
    const description=l.get('group_desc'),equip=l.get('btn_equip');
    description.append(equip);
    Object.assign(equip.style,{left:'50%',transform:'translateX(-50%)',top:'auto',bottom:'4px',width:'83px',height:'30px'});
    Object.assign(l.get('text_desc').style,{height:(parseFloat(description.style.height)-(editable?60:30))+'px',overflowY:'auto'});
    l.hide('btn_equip',!editable);l.text('intitle_desc','');
    l.action('btn_equip',this.text('btn_equip'),()=>{},false);
    const choose=(item,remove,b)=>{
      if(l.equipmentPending)return;
      for(const n of l.body.querySelectorAll('.native-item'))n.setAttribute('aria-pressed',String(n===b));
      l.text('intitle_desc',item.name);l.text('text_desc',item.description);
      const consume=item.consumable&&!remove,verb=remove?'卸下':consume?'使用':this.text('btn_equip');
      const available=remove||consume?remove||item.available:this.canEquipItem(held,item);
      l.text('btn_equip',verb);
      l.action('btn_equip',verb+' '+item.name,async()=>{
        if(l.equipmentPending)return;l.equipmentPending=true;
        try{
        await this.api.act(remove?'unequip':consume?'use_item':'equip',{unit:held.unit,commander:held.id,item:item.id});
        this.data=await this.api.rpc('headquarters');
        const info=await this.api.rpc('unit-info',{unit:held.unit,revision:this.api.state().revision});
        if(!l.current())return;
        if(!info.commander)return onClose();
        Object.assign(held,info.commander);await this.battleEquipment(held,onClose,l);
        }finally{l.equipmentPending=false;}
      },editable&&available);
    };
    for(let i=0;i<Math.max(this.data.equipmentCapacity??2,held.items.length);i++){
      const item=this.data.items.find(d=>d.id===held.items[i]);let b=this.itemButton(item,0,()=>choose(item,true,b));b.disabled=!item;l.get('lbox_equipitem').append(b);
    }
    for(const item of this.inventoryItems(this.data.items,held.items).filter(i=>editable&&(i.consumable||i.available>0)).map(i=>i.consumable?{...i,...consumables.items.find(c=>c.id===i.id)}:i)){
      let b=this.itemButton(item,item.available,()=>choose(item,false,b));l.get('grid_items').append(b);
    }
    this.equipmentKeys(l);
  };
  proto.promotion=function(id,onClose){
    const held=this.held(id),definition=this.definition(held),l=this.native('form_generalupgrade',onClose||(()=>this.reopenCommander(id)));
    l.fill('tcmder',this.card(definition,held,()=>{}));
    for(const [path,el] of l.nodes){
      if(!/text_life(?:from|to)$|text_medal$/.test(path))continue;
      const cost=path.endsWith('text_medal');
      el.style.height='20px';el.style.top=cost?'5px':'22px';
      el.nativeAttributes={...el.nativeAttributes,size:15,align:'center'};
    }
    for(const [kind,track,price,effects] of [['military','rank',held.rankPrice,this.data.rankHealth],['nobility','title',held.titlePrice,this.data.titleHealing]]){
      const level=held.learning[track].level,next=price===null?level:level+1,path='group_'+kind+'/';
      l.fill(path+'rank_from',this.progressionBadge(track,held.learning[track]));l.fill(path+'rank_to',this.progressionBadge(track,{level:next,experience:price===null?held.learning[track].experience:0}));
      l.text(path+'text_lifefrom',effects[level]);l.text(path+'text_lifeto',effects[next]);l.text(path+'btn_'+kind+'full/text_medal',price??'MAX');
      l.action(path+'btn_'+kind+'full',track==='rank'?'晋升军衔':'晋升爵位',async()=>{await this.updateAccount({op:track,commander:id});this.promotion(id,onClose);},!held.locked&&price!==null&&price<=this.data.medals);
    }
    l.text('group_fullrank/btn_allfull/text_medal',held.fullPrice||'MAX');
    l.action('btn_allfull','军衔爵位升至满级',async()=>{await this.updateAccount({op:'full',commander:id});this.promotion(id,onClose);},!held.locked&&held.fullPrice>0&&held.fullPrice<=this.data.medals);
  };
  proto.regroup=async function(id,donorId,scroll=0){
    const receiver=this.held(id),definition=this.definition(receiver),l=this.native('form_regroup',()=>this.reopenCommander(id));
    l.fill('tcmder_source',this.card(definition,receiver,()=>{}));
    l.text('text_notice',this.text('text_regroupnotice'));
    for(const [group,key] of [['group_infos','text_preview'],['group_items','text_equipitem']])l.text(group+'/text_title',this.text(key),{color:'235,230,225,255'});
    // XML contains example values (200/500); always initialize from this receiver.
    for(const [key,track] of [['rank_military','rank'],['rank_nobility','title']])l.fill(key,this.progressionBadge(track,receiver.learning[track]));
    l.text('text_life',receiver.healthBonus);l.text('text_apply',receiver.healing);
    const donors=this.data.roster.filter(c=>c.id!==id&&!c.locked);donorId=donors.some(c=>c.id===donorId)?donorId:donors[0]?.id;
    const list=l.get('lbox_general');this.bindHorizontalDrag(list);
    list.tabIndex=0;list.setAttribute('aria-label','整编将领列表');
    for(const held of donors){const b=this.card(this.definition(held),held,()=>this.regroup(id,held.id,list.scrollLeft));b.setAttribute('aria-pressed',String(held.id===donorId));list.append(b);}
    list.scrollLeft=scroll;
    if(!donorId){
      l.text('text_notice','暂无可用于整编的将领（已派遣将领不可使用）',{size:12});
      l.get('tcmder_target').append(this.lettering('无可用将领','font_text_2_cn_hd','#404040',78,'center',{size:12}));
      l.action('btn_regroup',this.text('btn_regroup'),()=>{},false);return;
    }
    const donor=this.held(donorId);l.fill('tcmder_target',this.card(this.definition(donor),donor,()=>{}));
    for(let i=0;i<(this.data.equipmentCapacity??2);i++)l.get('lbox_equipitem').append(this.api.uiImage(this.data.items.find(d=>d.id===donor.items[i])?.image||'item_blank.png',45));
    const preview=await this.api.rpc('commander',{op:'preview_inherit',revision:this.data.revision,commander:id,target:donorId});
    if(!l.current())return;
    for(const [key,track] of [['rank_military','rank'],['rank_nobility','title']])l.fill(key,this.progressionBadge(track,preview.learning[track]));
    l.text('text_life',this.data.rankHealth[preview.learning.rank.level]);
    l.text('text_apply',this.data.titleHealing[preview.learning.title.level]);
    const grid=l.get('grid_preview');
    // The native grid's 28px cells cannot hold an ability icon and its star preview.
    for(const ability of this.abilityDefinitions().filter(a=>a.id!=='training')){
      const {id:key,name}=ability;
      const before=receiver.learning.abilities[key]??0,value=preview.learning.abilities[key];
      if(!(value>before))continue;
      const row=document.createElement('div');row.className='regroup-ability';row.dataset.ability=key;row.dataset.before=before;row.dataset.value=value;
      row.title=name+' '+before+'星 → '+value+'星（+'+(value-before)+'）';row.setAttribute('aria-label',row.title);
      row.append(this.abilityIcon(ability,18,18),this.lettering(name,'font_text_2_cn_hd','#404040',24,'left',{size:12,singleLine:true,shrinkWidth:true}),this.lettering(before+' →','font_text_2_cn_hd','#404040',28,'left',{size:12,singleLine:true,shrinkWidth:true}));
      const stars=document.createElement('span');stars.className='regroup-stars';stars.setAttribute('aria-label',value+'星');
      for(let i=0;i<(value>5?1:value);i++)stars.append(this.api.uiImage('star_middle.png',8.5,8));
      if(value>5)stars.append(this.lettering('×'+value,'font_text_2_cn_hd','#404040',45,'left',{size:12,singleLine:true,shrinkWidth:true}));
      row.append(stars);grid.append(row);
    }
    l.action('btn_regroup',this.text('btn_regroup'),()=>{
      const position=list.scrollLeft;
      const confirm=this.api.detail('title_notice',320,170,async()=>{await this.updateAccount({op:'inherit',commander:id,target:donorId});this.reopenCommander(id);},()=>this.regroup(id,donorId,position));confirm.className='regroup-confirm';
      confirm.append(this.lettering(this.text('text_regroup'),'font_text_2_cn_hd','#404040'),this.card(this.definition(donor),donor,()=>{}),this.lettering(this.text('text_regroupnotice'),'font_text_1_cn_hd','#a02320',270));
    },!receiver.locked&&preview.price<=this.data.medals);
  };
  proto.useItems=async function(unit){
    const data=await this.api.rpc('items',{unit}),l=this.native('form_useitem',()=>this.api.refresh());
    const confirm=document.getElementById('detail-confirm');
    let chosen=null,pending=false;
    confirm.hidden=false;confirm.disabled=true;confirm.setAttribute('aria-label','使用物品');confirm.title='使用物品';
    l.text('group_desc/intitle','');l.text('text_desc','');
    const choose=(item,b)=>{
      if(pending)return;chosen=item;
      for(const node of l.get('lbox_item').children)node.setAttribute('aria-pressed',String(node===b));
      l.text('group_desc/intitle',item.name);
      l.text('text_desc',item.description+(item.reason?'\n'+item.reason:''),{breakwords:'true'});
      confirm.disabled=!item.available;confirm.setAttribute('aria-label','使用 '+item.name);confirm.title='使用 '+item.name;
    };
    for(const item of data.items){
      const b=this.itemButton(item,item.quantity,()=>choose(item,b));
      b.dataset.tutorialId='lbox_item';b.dataset.tutorialRow=data.items.indexOf(item);
      b.setAttribute('aria-label',item.name+' × '+item.quantity);b.title=item.name+' × '+item.quantity;
      b.classList.toggle('unavailable-item',!item.available);
      if(item.quantity<=1){const n=document.createElement('span');n.className='item-quantity';n.append(this.lettering(item.quantity,'font_char_2_hd','#ebe6e1'));b.append(n);}
      l.get('lbox_item').append(b);
    }
    confirm.onclick=async()=>{
      if(pending||!l.current()||!chosen?.available)return;
      pending=true;confirm.disabled=true;
      try{
        await this.api.act('use_item',{unit,item:chosen.id,revision:data.revision});
        if(l.current())this.api.closeDetail();
      }catch(e){this.api.notice(e.message);if(l.current()){await this.api.refresh();if(l.current())await this.useItems(unit);}}
      finally{pending=false;}
    };
    const first=data.items.find(i=>i.available)||data.items[0];
    if(first)choose(first,l.get('lbox_item').children[data.items.indexOf(first)]);
  };
  proto.commerceStars=function(layout,level){
    const list=layout.get('lbox_stars');list.replaceChildren();list.setAttribute('aria-label','经商 '+level+(level<=5?' / 5':''));
    const count=level>5?1:5;
    for(let i=0;i<count;i++){const star=this.api.uiImage('star_middle.png',13.5,12.5);star.classList.toggle('commerce-star-empty',i>=level);list.append(star);}
    if(level>5)list.append(this.lettering('x'+level,'font_char_1_hd','#ebe6e1'));
  };
  proto.serviceCommander=function(layout,slot,data,onReturn){
    const held=data.commanderView||(data.commander?this.held(data.commander):null);
    if(!held)return;
    const definition=this.definition(held),open=()=>this.commanderInfo(definition,held,onReturn),card=this.card(definition,held,open);
    delete card.dataset.locked;card.title='';
    card.querySelector('.commander-info').onclick=e=>{e.stopPropagation();open();};
    layout.fill(slot,card);
  };
  proto.exchangeQuote=function(layout,key,resource,left,right){
    const quote=document.createElement('span');quote.className='exchange-quote';
    const icons=key.startsWith('buy')?['money',resource]:[resource,'money'];
    quote.append(this.api.uiImage('marker_'+icons[0]+'.png',12,16),this.lettering(left,'font_char_2_hd','#ebe6e1'),this.lettering('=','font_char_2_hd','#ebe6e1'),this.api.uiImage('marker_'+icons[1]+'.png',12,16),this.lettering(right,'font_char_2_hd','#ebe6e1'));
    layout.get('btn_'+key).replaceChildren(quote);
  };
  proto.shop=async function(cell=-1,snapshot){
    if(!this.data)this.data=await this.api.rpc('headquarters');
    let data=snapshot||await this.api.rpc('commerce',{cell}),inFlight,refresh;
    const l=this.native('form_shop',async()=>{
      if(inFlight)await inFlight.catch(()=>{});
      const previous=this.data,account=await this.api.rpc('headquarters');
      if(this.data===previous){
        this.data=account;
        if(!document.getElementById('hq-screen').hidden){
          this.updateHeadquartersBalance();
          this.syncHeadquartersPresentation?.();
        }
      }
      await this.api.refresh();
    });
    const refreshLabel=()=>{
      if(!refresh)return;
      if(!refresh.firstChild)refresh.append(this.api.uiImage('button_refresh.png',20,22),document.createElement('span'));
      const count=data.refresh?.remaining;
      const label=refresh.lastChild;
      if(label.dataset.count!==String(count)){
        label.replaceChildren(...(count==null?[]:[this.lettering(count,'font_char_2_hd','#ebe6e1')]));label.dataset.count=String(count);
      }
      refresh.title='刷新商品'+(count==null?'':'（剩余 '+count+' 次）');refresh.setAttribute('aria-label',refresh.title);
    };
    const transact=async op=>{
      if(inFlight||!l.current())return;
      if(refresh)refresh.disabled=true;
      const command=l.get('btn_buy'),wasDisabled=command.disabled;command.disabled=true;
      try{
        const next=await (inFlight=this.api.rpc('commerce',{cell,revision:data.revision,...op}));
        if(!l.current())return;
        data=next;
        if(op.op==='refresh'){
          await renderSeller();if(buying)clearSelection();
        }else{await Promise.all([renderSeller(),renderBuyer()]);if(l.current())clearSelection();}
        if(!l.current())return;
        refreshLabel();
      }finally{inFlight=null;if(refresh)refresh.disabled=false;command.disabled=wasDisabled;}
    };
    if(cell<0){
      refresh=this.api.button('',()=>transact({op:'refresh'}),l.body);
      refresh.className='shop-refresh native-command blue';refreshLabel();
    }
    let chosen,buying;
    const choose=(item,buy,b,offer)=>{
      if(inFlight)return;
      chosen={item,offer};buying=buy;for(const n of l.body.querySelectorAll('.native-item'))n.setAttribute('aria-pressed',String(n===b));
      l.hide('btn_buy',false);
      l.get('btn_buy').style.width=b.offsetWidth+'px';
      l.text('group_info/text_name',item.name);l.text('text_desc',item.description);l.text('text_price',buy?offer.price:data.sales.find(s=>s.id===item.id)?.price||0);l.text('btn_buy',this.text(buy?'text_buy':'text_sell'));
      const price=buy?offer.price:0;
      const command=l.action('btn_buy',this.text(buy?'text_buy':'text_sell')+' '+item.name,async()=>{
        await transact({op:buying?'buy':'sell',offer:chosen.offer?.id,item:chosen.item.id});
      },buy?offer.available&&data.medals>=price:item.available>0);
      const itemRect=b.getBoundingClientRect(),body=l.body.getBoundingClientRect(),scale=body.width/l.width;
      const itemTop=(itemRect.top-body.top)/scale,itemLeft=(itemRect.left-body.left)/scale;
      const above=b.offsetTop>=command.offsetHeight;
      Object.assign(command.style,{left:itemLeft+'px',top:(above?itemTop-command.offsetHeight:itemTop+b.offsetHeight)+'px'});
      this.api.popup(command);
    };
    const renderGrid=async(grid,entries)=>{
      const existing=new Map([...grid.children].map(b=>[b.ew4ShopKey,b]));
      const buttons=entries.map(entry=>{
        const key=entry.key+':'+(entry.item?.image||'item_blank.png');
        let b=existing.get(key);
        if(!b){
          b=this.itemButton(entry.item,entry.quantity,()=>{
            const current=b.ew4ShopEntry;
            if(current.item)choose(current.item,current.buy,b,current.offer);
          });
          b.ew4ShopKey=key;
        }
        return {b,entry};
      });
      // Decode replacements off screen while the previous stock stays painted.
      await this.prepareHeadquartersImages(buttons.filter(({b})=>b.parentElement!==grid).map(({b})=>b));
      if(!l.current())return;
      let next=grid.firstElementChild;
      for(const {b,entry} of buttons){
        const {item,quantity,offer,buy}=entry;b.ew4ShopEntry=entry;
        b.disabled=!item;b.classList.toggle('unavailable-item',!!offer&&!offer.available);
        b.setAttribute('aria-label',item?.name||'空物品位');
        if(item)b.dataset.itemId=item.id;
        const value=item&&Number.isFinite(quantity)&&(item.consumable||quantity>1)?String(quantity):'';
        if(b.dataset.quantity!==value){
          let label=b.querySelector('.item-quantity');
          if(value){if(!label){label=document.createElement('span');label.className='item-quantity';b.append(label);}label.replaceChildren(this.lettering(quantity,'font_char_2_hd','#ebe6e1'));}
          else label?.remove();
          b.dataset.quantity=value;
        }
        if(b===next)next=next.nextElementSibling;else grid.insertBefore(b,next);
      }
      while(next){const old=next;next=next.nextElementSibling;old.remove();}
    };
    const renderSeller=()=>{
      const offers=this.shopOffers(data);
      const entries=[];
      for(let slot=0;slot<14;slot++){
        const offer=offers.find(o=>o.slot===slot),item=offer&&data.items.find(i=>i.id===offer.itemId);
        entries.push({key:slot+':'+(item?.id||''),item,quantity:offer?.remaining,offer,buy:true});
      }
      return renderGrid(l.get('grid_seller'),entries);
    };
    const renderBuyer=()=>{
      const entries=this.inventoryItems(data.items).filter(i=>i.quantity>0).map(item=>({key:item.displayId||item.id,item,quantity:item.quantity,buy:false}));
      while(entries.length<14)entries.push({key:'empty:'+entries.length,item:null,quantity:0,buy:false});
      return renderGrid(l.get('grid_buyer'),entries);
    };
    const clearSelection=()=>{chosen=null;buying=false;for(const b of l.body.querySelectorAll('.native-item[aria-pressed="true"]'))b.setAttribute('aria-pressed','false');l.hide('btn_buy');l.text('group_info/text_name','');l.text('text_desc',this.text('text_sellersays'),{color:'235,230,225,255'});l.text('text_price','');};
    l.text('group_seller/text_name',this.text('name_Seller'),{color:'235,230,225,255'});
    clearSelection();l.text('text_discount',data.commerce?'-'+data.commerce*4+'%':'');
    const merchant=l.get('group_seller');merchant.setAttribute('aria-label',this.text('name_Seller'));
    this.serviceCommander(l,'tcmder_buyer',data,()=>this.shop(cell));
    this.commerceStars(l,data.commerce);
    await Promise.all([renderSeller(),renderBuyer()]);
  };
  proto.exchange=async function(cell,snapshot){
    if(!this.data)this.data=await this.api.rpc('headquarters');
    let data=snapshot||await this.api.rpc('exchange',{cell}),pending=false,inFlight;
    const l=this.native('form_exchange',async()=>{if(inFlight)await inFlight.catch(()=>{});await this.api.refresh();});
    const availability=()=>{
      for(const [index,offer] of data.offers.entries())for(const op of ['buy','sell'])
        l.get('btn_'+op+'_'+(index+1)).disabled=pending||!(op==='buy'?offer.canBuy:offer.canSell);
    };
    l.options.afterAction=availability;
    l.text('group_seller/text_name',this.text('name_Seller'),{color:'235,230,225,255'});
    l.text('text_rate','x'+data.rate.toFixed(1),{color:'235,230,225,255'});
    for(const [index,offer] of data.offers.entries())for(const [op,allowed] of [['buy',offer.canBuy],['sell',offer.canSell]]){
      const key=op+'_'+(index+1);l.text('text_'+key+'a',op==='buy'?offer.buyMoney:offer.sellAmount);l.text('text_'+key+'b',op==='buy'?offer.buyAmount:offer.sellMoney);
      this.exchangeQuote(l,key,offer.resource,op==='buy'?offer.buyMoney:offer.sellAmount,op==='buy'?offer.buyAmount:offer.sellMoney);
      l.action('btn_'+key,(op==='buy'?'购买':'出售')+(offer.resource==='industry'?'工业':'粮食')+' '+(op==='buy'?offer.buyAmount:offer.sellAmount),async()=>{
        if(pending||!l.current())return;
        pending=true;availability();
        try{
          const next=await (inFlight=this.api.rpc('exchange',{cell,revision:data.revision,op,offer:offer.id}));
          if(!l.current())return;
          data=next;this.api.updateResources(data.resources);
        }finally{pending=false;inFlight=null;if(l.current())availability();}
      },allowed);
    }
    this.serviceCommander(l,'tcmder_player',data,()=>this.exchange(cell));
    this.commerceStars(l,data.commerce);
    availability();
  };
  proto.tavern=async function(cell){
    this.data=await this.api.rpc('headquarters');const data=await this.api.rpc('commerce',{op:'tavern',cell}),l=this.native('form_recruitgeneral',()=>this.api.refresh());
    const groups=[...l.nodes].filter(([key])=>/^group_gen_\d+$/.test(key));
    l.rows(groups.slice(0,Math.max(1,data.candidates.length)).map(([key])=>key));
    groups.forEach(([key,el],index)=>{
      const candidate=data.candidates[index];if(!candidate){el.hidden=true;return;}
      const d=this.data.definitions.find(d=>d.id===candidate.definitionId),card=this.card(d,null,()=>this.commanderInfo(d,null,()=>this.tavern(cell)));card.querySelector('.commander-info').onclick=e=>{e.stopPropagation();this.commanderInfo(d,null,()=>this.tavern(cell));};l.fill(key+'/tcmder',card);
      card.classList.add('portrait-only');card.classList.toggle('unavailable-candidate',!candidate.available);
      l.text(key+'/text_name',d.name);l.text(key+'/group/text_medal',candidate.medals);l.text(key+'/group/text_money',candidate.cost.money);l.text(key+'/group/text_indus',candidate.cost.industry);
      for(const [name,kind,level] of [['rank_military','rank',d.rank],['rank_nobility','class',d.title]])l.fill(key+'/'+name,...(level?[this.api.uiImage(kind+'_'+level+'.png',21,24)]:[]));
      l.action(key+'/btn_rec_'+(index+1),this.text('btn_recruit')+' '+d.name,async()=>{const previous=this.data.roster;await this.api.act('hire',{unit:data.unit,offer:candidate.id});this.data=await this.api.rpc('headquarters');this.acquiredCommanders(previous,()=>this.tavern(cell));},candidate.available);
      if(data.round<candidate.availableRound)l.text(key+'/btn_rec_'+(index+1),this.text('btn_round_word')+' '+data.round+'/'+candidate.availableRound);
    });
  };
})();
