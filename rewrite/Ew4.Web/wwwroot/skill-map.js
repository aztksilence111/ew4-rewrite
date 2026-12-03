(function(root){
  class SkillTargeting {
    constructor(api){
      this.api=api;
      this.panel=document.createElement('section');
      this.panel.className='skill-map';
      this.panel.setAttribute('aria-label','主动技能地图选取');
      this.panel.hidden=true;
      this.title=document.createElement('strong');
      this.hint=document.createElement('span');
      this.hint.setAttribute('aria-live','polite');
      const controls=document.createElement('div');
      controls.className='skill-map-controls';
      this.back=this.button(controls,'撤回',()=>this.rewind());
      this.skip=this.button(controls,'跳过',()=>this.skipTarget());
      this.confirm=this.button(controls,'施放',()=>this.advance());
      this.cancel=this.button(controls,'取消',()=>this.close(true));
      this.panel.append(this.title,this.hint,controls);
      api.host.append(this.panel);
    }

    button(parent,label,action){
      const button=document.createElement('button');
      button.type='button';
      button.textContent=label;
      button.onclick=action;
      parent.append(button);
      return button;
    }

    start(unit,entry,trigger){
      if(!unit||!entry.available||this.api.blocked())return;
      const source=this.api.state();
      if(!source)return;
      this.pick={source,unit,entry,trigger,stage:'targets',ids:[],enemy:null,secondary:null,
        units:new Map(source.units.map(target=>[target.id,target]))};
      if(!entry.multiple&&entry.skill.target==='self'&&entry.targets?.includes(unit.id))this.pick.ids=[unit.id];
      const cost=entry.skill.cost||{};
      const prices=[['金钱',cost.money],['工业',cost.industry],['粮食',cost.food]]
        .filter(([,value])=>value>0).map(([label,value])=>label+' '+value);
      this.title.textContent=[entry.skill.name,...prices].join(' · ');
      this.panel.title=entry.skill.description||'';
      this.panel.hidden=false;
      this.api.host.classList.add('skill-map-picking');
      this.update();
    }

    close(restoreFocus=false){
      if(!this.pick)return false;
      const {trigger}=this.pick;
      this.pick=null;
      this.panel.hidden=true;
      this.api.host.classList.remove('skill-map-picking');
      this.api.render();
      if(restoreFocus&&trigger?.isConnected)trigger.focus({preventScroll:true});
      return true;
    }

    current(){
      if(this.pick&&(this.api.state()!==this.pick.source||this.api.blocked()))this.close();
      return this.pick;
    }

    matches(ids,complete,enemy=undefined){
      const {entry}=this.pick;
      return !entry.legalSelections||entry.legalSelections.some(selection=>
        (enemy===undefined||(selection.enemy??null)===enemy)&&
        (!complete||selection.targets.length===ids.length)&&ids.every((id,index)=>selection.targets[index]===id));
    }

    cellOf(id){
      const {unit,units}=this.pick;
      if(Number.isInteger(id))return id;
      if(id==='stay')return unit.cell;
      if(id.startsWith('cell.'))return Number(id.slice(5));
      return units.get(id)?.cell;
    }

    enemies(){
      const {entry,ids}=this.pick;
      return (entry.enemyTargets||[]).filter(id=>this.matches(ids,true,id));
    }

    secondaries(){
      const {entry,enemy}=this.pick;
      return entry.secondaryByEnemy?.[enemy]??entry.secondaryEnemies??[];
    }

    update(){
      const pick=this.pick;
      const {entry,stage,ids,enemy,secondary,source}=pick;
      const cellSkill=entry.skill.target==='cell';
      const maximum=entry.multiple?entry.maximumTargets:1;
      const minimum=entry.multiple?entry.minimumTargets:1;
      let candidates,chosen,canAdvance,canSkip,hasNext,hint;
      if(stage==='targets'){
        const targetIds=cellSkill?entry.cells||[]:entry.targets||[];
        candidates=targetIds.filter(id=>!ids.includes(id)&&(!entry.multiple||ids.length<maximum&&this.matches([...ids,id],false)));
        chosen=ids;
        const chooseEnemy=entry.requiresEnemy&&this.enemies().length>0;
        const canOmitEnemy=(!entry.requiresEnemy||entry.enemyOptional)&&this.matches(ids,true,null);
        canAdvance=ids.length>=minimum&&(chooseEnemy||canOmitEnemy);
        canSkip=candidates.includes('stay');
        hasNext=chooseEnemy||this.secondaries().length>0;
        hint=cellSkill?'点选亮蓝色地块':maximum>1?'按顺序点选亮蓝目标 · '+ids.length+'/'+maximum:'点选亮蓝目标';
        if(entry.includesSelf)hint=candidates.length?'本部参与 · '+hint:'本部参与';
        if(!entry.multiple&&entry.skill.target==='self'&&ids.length)hint='目标为本部';
      }else if(stage==='enemy'){
        candidates=this.enemies().filter(id=>id!==enemy);
        chosen=enemy==null?[]:[enemy];
        canAdvance=enemy!=null;
        canSkip=entry.enemyOptional&&this.matches(ids,true,null);
        hasNext=this.secondaries().length>0;
        hint=entry.siteTarget?'点选亮蓝色设施':'点选亮蓝色的敌方目标';
      }else{
        candidates=this.secondaries().filter(id=>id!==secondary);
        chosen=secondary==null?[]:[secondary];
        canAdvance=true;
        hasNext=false;
        hint=entry.secondaryOwn?'点选执行部队，也可自动选择':'可点选后续目标';
      }
      const cells=new Map();
      for(const id of [...candidates,...chosen]){
        if(id==='stay')continue;
        const cell=this.cellOf(id);
        if(!source.cells[cell]?.active)continue;
        if(!cells.has(cell))cells.set(cell,[]);
        cells.get(cell).push(id);
      }
      pick.cells=cells;
      const selected=new Set([...ids,enemy,secondary].filter(id=>id!=null&&id!=='stay').map(id=>this.cellOf(id)));
      pick.overlay={skillTargets:{cells,selected}};
      this.hint.textContent=hint;
      this.back.hidden=stage==='targets'&&!ids.length;
      this.skip.hidden=!canSkip;
      this.skip.textContent=stage==='targets'?'留在原位':'不指定敌军';
      this.confirm.disabled=!canAdvance;
      this.confirm.textContent=hasNext?'下一步':stage==='secondary'&&!secondary&&entry.secondaryOwn?'自动选择并施放':'施放';
      this.api.render();
    }

    overlay(){return this.current()?.overlay||null;}

    tap(cell,worldPoint){
      const pick=this.current();
      if(!pick)return false;
      const ids=pick.cells.get(cell)||[];
      let id=ids.find(id=>pick.units.get(id)?.layer!=='air')??ids[0];
      if(pick.source.unitLayers){
        let best=18;
        for(const candidates of pick.cells.values())for(const candidate of candidates){
          const unit=pick.units.get(candidate);
          if(unit?.layer!=='air')continue;
          const marker=this.api.interactionPoint(pick.source,unit);
          const distance=Math.hypot(worldPoint.x-marker.x,worldPoint.y-marker.y);
          if(distance<best){best=distance;id=candidate;}
        }
      }
      if(id!==undefined)this.choose(id);
      return true;
    }

    choose(id){
      const {stage,ids,entry}=this.pick;
      if(stage==='enemy')this.pick.enemy=this.pick.enemy===id?null:id;
      else if(stage==='secondary')this.pick.secondary=this.pick.secondary===id?null:id;
      else if(!entry.multiple)this.pick.ids=ids[0]===id?[]:[id];
      else if(ids.at(-1)===id)ids.pop();
      else if(!ids.includes(id))ids.push(id);
      this.update();
    }

    rewind(){
      const pick=this.current();
      if(!pick)return;
      if(pick.stage==='secondary'){
        if(pick.secondary!=null)pick.secondary=null;
        else pick.stage=pick.entry.requiresEnemy&&this.enemies().length?'enemy':'targets';
      }else if(pick.stage==='enemy'){
        if(pick.enemy!=null)pick.enemy=null;
        else pick.stage='targets';
      }else pick.ids.pop();
      this.update();
    }

    skipTarget(){
      const pick=this.current();
      if(!pick||this.skip.hidden)return;
      if(pick.stage==='targets')this.choose('stay');
      else{pick.enemy=null;this.advance(true);}
    }

    advance(skipEnemy=false){
      const pick=this.current();
      if(!pick||(!skipEnemy&&this.confirm.disabled))return;
      const {entry,stage,ids,enemy,secondary,unit}=pick;
      if(stage==='targets'&&entry.requiresEnemy&&this.enemies().length){
        pick.stage='enemy';this.update();return;
      }
      if(stage!=='secondary'&&this.secondaries().length){pick.stage='secondary';this.update();return;}
      const payload={unit:unit.id,offer:entry.skill.instanceId};
      if(entry.multiple){
        payload.units=[...ids];
        if(enemy!=null)payload.target=enemy;
        if(secondary!=null)payload.secondaryTarget=secondary;
      }else if(entry.skill.target==='cell')payload.cell=ids[0];
      else payload.target=ids[0];
      this.close();
      Promise.resolve(this.api.action('skill',payload)).catch(error=>this.api.notice(error.message));
    }
  }

  root.Ew4SkillTargeting={SkillTargeting};
})(globalThis);
