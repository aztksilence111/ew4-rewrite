'use strict';
(function(root){
  const $=id=>document.getElementById(id);
  const el=(tag,cls,text)=>{const node=document.createElement(tag);node.className=cls;if(text!==undefined)node.textContent=text;return node;};
  class Controls{
    constructor(api){
      this.api=api;this.pending=false;this.generation=0;this.selectedTurns=1;
      this.button=$('auto-battle-button');this.button.onclick=()=>this.api.state()?.playerAi?.autoBattle?this.stopFromMap():this.open();
      this.modal=el('div','modal auto-battle-modal');this.modal.id='auto-battle-modal';this.modal.hidden=true;
      const dialog=el('section','dialog auto-battle-dialog');dialog.setAttribute('role','dialog');dialog.setAttribute('aria-modal','true');dialog.setAttribute('aria-labelledby','auto-battle-title');
      const header=el('header','auto-battle-header'),title=el('h2','','自动战斗');title.id='auto-battle-title';
      this.closeButton=el('button','auto-battle-close');this.closeButton.type='button';this.closeButton.title=this.closeButton.ariaLabel='返回战场';this.closeButton.onclick=()=>this.close();header.append(title,this.closeButton);
      this.status=el('p','auto-battle-status');this.status.id='auto-battle-status';this.status.setAttribute('role','status');
      const help=el('p','auto-battle-help','自动招军和建设，有任务时执行任务，无任务时自动推进。');
      this.choices=el('div','auto-battle-choices');this.choices.setAttribute('role','radiogroup');this.choices.setAttribute('aria-label','自动回合数');this.options=[1,2,5,10,0].map(turns=>{
        const b=el('button','auto-battle-option',turns?turns+'回合自动':'永久自动');b.type='button';b.dataset.turns=turns;b.setAttribute('role','radio');b.onclick=()=>{this.selectedTurns=turns;this.sync();};this.choices.append(b);return b;
      });
      const footer=el('div','auto-battle-footer');
      this.setup=el('button','auto-battle-action','设置路线');this.setup.type='button';this.setup.id='auto-battle-setup';this.setup.onclick=()=>{if(this.pending)return;this.modal.hidden=true;this.api.setup();};
      this.stop=el('button','auto-battle-action','停止自动');this.stop.type='button';this.stop.id='auto-battle-stop';this.stop.onclick=()=>this.stopRun();footer.append(this.setup,this.stop);
      this.confirm=el('button','auto-battle-action auto-battle-confirm','确认');this.confirm.type='button';this.confirm.id='auto-battle-confirm';this.confirm.onclick=()=>this.start(this.selectedTurns);
      dialog.append(header,this.status,help,this.choices,this.confirm,footer);this.modal.append(dialog);$('play').append(this.modal);
      document.addEventListener('keydown',event=>{if(this.opened&&event.key==='Escape'){event.preventDefault();event.stopImmediatePropagation();this.close();}},true);
    }
    get opened(){return !this.modal.hidden;}
    sync(){
      const s=this.api.state(),c=s?.playerAi||{},active=!!c.autoBattle;
      this.button.hidden=!s||s.phase==='Finished';this.button.disabled=!!this.api.transitioning();
      this.button.setAttribute('aria-pressed',String(active));this.button.title=this.button.ariaLabel=active?'自动战斗：'+(c.autoBattleTurnsRemaining==null?'永久':'剩余'+c.autoBattleTurnsRemaining+'回合'):'自动战斗';
      const ready=!!s&&s.activeFaction===s.playerFaction&&s.phase==='Active'&&!s.dialogue&&!s.scenarioPopup&&!s.orderReaction&&!s.story;
      this.options.forEach(b=>{b.disabled=this.pending||this.api.busy()||!ready||!!c.endingTurn;b.setAttribute('aria-checked',String(Number(b.dataset.turns)===this.selectedTurns));});
      this.confirm.disabled=this.options[0].disabled;
      this.setup.disabled=this.pending||this.api.busy()||!ready||!!c.endingTurn;
      this.stop.disabled=this.pending||!active&&!c.endingTurn;
      this.closeButton.disabled=this.pending;
      const text=active?(c.autoBattleTurnsRemaining==null?'永久自动中':'剩余 '+c.autoBattleTurnsRemaining+' 回合'):
        c.autoBattleTurnsRemaining===0?'指定回合已完成，自动战斗已停止':'选择自动战斗回合数';
      if(this.status.textContent!==text)this.status.textContent=text;
    }
    async open(){
      if(this.opened||!this.api.state()||this.api.transitioning())return;
      const generation=++this.generation;this.selectedTurns=1;this.modal.hidden=false;this.pending=true;this.api.clearSelection();this.sync();
      try{await this.api.suspend();}catch(e){this.api.notice(e.message);}
      finally{if(generation===this.generation){this.pending=false;this.sync();this.closeButton.focus();}}
    }
    close(){if(this.pending)return;this.modal.hidden=true;this.button.focus();this.api.resume();}
    async start(turns){
      if(this.pending||this.options.find(b=>Number(b.dataset.turns)===turns)?.disabled)return;
      this.pending=true;this.sync();
      try{await this.api.action('player_ai_auto_start',{autoBattleTurns:turns});this.modal.hidden=true;}
      catch(e){this.api.notice(e.message);}
      finally{this.pending=false;this.sync();}
      if(!this.opened)this.api.resume();
    }
    async stopRun(){
      if(this.pending||this.stop.disabled)return false;
      let stopped=false;
      this.pending=true;this.sync();
      try{await this.api.action('player_ai_auto_stop');stopped=true;}
      catch(e){this.api.notice(e.message);}
      finally{this.pending=false;this.sync();}
      return stopped;
    }
    async stopFromMap(){
      await this.open();if(!this.opened)return;
      if(await this.stopRun()){this.modal.hidden=true;this.api.resume();}
    }
    reset(){this.generation++;this.pending=false;this.modal.hidden=true;}
  }
  root.Ew4AutoBattle={Controls};
})(globalThis);
