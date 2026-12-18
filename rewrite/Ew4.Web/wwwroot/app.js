'use strict';
const $ = id => document.getElementById(id);
let canvas = $('map');
let ctx;
let catalog, manifest, cityNames={}, state, selected, selection, busy = false, mode = 2;
let conquestPages, conquestPage=0, conquestEntering=false, conquestRender=0;
let originalTextRenderer, menuArt, imageRevision=0, pendingGroundImages;
const resourceHud=['money','industry','food'].map((key,index)=>{
  const row=document.querySelector('#resources [data-resource="'+key+'"]');
  return {key,label:['金钱','工业','粮食'][index],row,value:row.querySelector('.resource-value')};
});
let startupReady=false,startupRunning=false,startupError='';
let effects,damageNumbers,music;
const uiAudio=new Ew4UiAudio.Feedback(file=>effects?.sound(file),()=>effects?.unlockAudio());
let selectionRequest=0,selectionFlight=null,pendingSelection=null,dialoguePresentationKey=null,dialoguePresentationTask=null;
let originalTextQueued=false;
const originalTextChanges=new MutationObserver(()=>{
  if(!originalTextRenderer||originalTextQueued)return;originalTextQueued=true;
  requestAnimationFrame(()=>{originalTextQueued=false;originalTextRenderer.paintTree(document.body);});
});
originalTextChanges.observe(document.body,{childList:true,characterData:true,attributes:true,attributeFilter:['hidden'],subtree:true});
let view = {x: 0, y: 0, zoom: 1}, viewport = {w: 0, h: 0, dpr: 1};
const images = new Map(), libraries = new Map();
const imageLoads=new Map(),waterImages=new Map(),libraryLoads=new Map(),performanceLog=new Ew4Performance();
const sceneResources=new Ew4ResourceLifetime.SceneResources({images,libraries,
  release:source=>ctx?.release?.(source),releaseLibrary:library=>battlefield.releaseLibrary(library)});
const getLibrary=libraries.get.bind(libraries);
libraries.get=name=>{sceneResources.touch(name);return getLibrary(name);};
window.ew4Performance=performanceLog;
const movementDiagnostics=window.Ew4PerformanceReport?new Ew4MovementDiagnostics(window.Ew4PerformanceReport,{
  notice,inBattle:()=>!!state&&!$('play').hidden,build:()=>performanceLog.build,
  turns:()=>[...performanceLog.records.filter(record=>record.kind==='turn'),...(performanceLog.turn?[{...performanceLog.turn,
    elapsedMs:performance.now()-performanceLog.turn.started,status:'in-progress',at:new Date().toISOString()}]:[])],
  experience:()=>performanceLog.records,
  context:()=>({screen:$('play').hidden?'menu':!$('pause').hidden?'pause':diplomacyUi.opened?'diplomacy':'battle',
    scenario:state?.scenario,round:state?.round,playerFaction:state?.playerFaction,activeFaction:state?.activeFaction,processingFaction:state?.processingFaction,
    revision:state?.revision,fast:fastSkipping(),busy,aiRunning,zoom:view.zoom,
    playerAiEnabled:state?.playerAi?.enabled??false,autoBattle:state?.playerAi?.autoBattle??false,
    autoBattleTurnsRemaining:state?.playerAi?.autoBattleTurnsRemaining??null,endingTurn:state?.playerAi?.endingTurn??false,
    modal:document.querySelector('.modal:not([hidden])')?.id??null}),
  resume:()=>{$('settings').hidden=true;if(!$('play').hidden)$('resume').click();}
}):null;
function movementTestContext(){
  const revision=/\/r-([a-f0-9]{64})\/$/.exec('/content/');
  return {scenario:state.scenario,map:state.map,round:state.round,playerFaction:state.playerFaction,
    activeFaction:state.activeFaction,revision:state.revision,contentRevision:revision?.[1]??null,
    speed:settings.speed,hd:settings.hd,zoom:view.zoom};
}
let preloadVersion=0;
function cancelBattlePreload(){preloadVersion++;}
async function preloadBattleResources(){
  const version=++preloadVersion;
  const tasks=[...['choose','maptext','anim_fire','anim_upgrade','anim_smoke'].map(name=>()=>loadLibrary(name)),
    ...['images/tiles_hd.png','images/buildings_hd.png'].map(path=>()=>loadImage(path))];
  for(const task of tasks){
    await new Promise(resolve=>typeof requestIdleCallback==='function'?requestIdleCallback(resolve,{timeout:1000}):setTimeout(resolve,80));
    if(version!==preloadVersion||busy||$('countries').hidden||document.hidden)return;
    try{await task();}catch(_){return;}
  }
}
let errorTimer, aiRunning = false;
const unitNavigation=new Ew4UnitNavigation.Cycle();
let movementNavigationFlight;
let navigationInputUntil=0;
for(const event of ['pointerdown','pointerup','wheel','keydown'])document.addEventListener(event,()=>{navigationInputUntil=performance.now()+200;},{capture:true,passive:true});
let findingUnit=false;
let sessionTransition = false, aiTask = null, aiStopRequested = false;
let skipAi = false, aiFocus = null, mapBounds, finishPresentation;
const battleDialogues = [];
const presentationWaiters = new Set();
const motions = new Map(), facings = new Map(), arrivals = new Map(), combatMotions = new Map();
const deaths = new Map();
let renderRequest=0,renderDirty=true,lastRenderTime=-Infinity,appVisible=true,cameraInputUntil=0,battlefieldNeedsFrame=true;
function requestRender(){
  renderDirty=true;
  if(document.hidden||!appVisible)return;
  if(!renderRequest)renderRequest=requestAnimationFrame(render);
}
function suspendRendering(){cancelAnimationFrame(renderRequest);renderRequest=0;}
window.ew4SetAppVisible=visible=>{appVisible=visible;music?.setVisible(visible);effects?.setVisible(visible&&!document.hidden);storyPlayer.setVisible(visible);if(visible){battlefieldNeedsFrame=true;requestRender();}else{movementDiagnostics?.stop('background');suspendRendering();}};
document.addEventListener('visibilitychange',()=>{effects?.setVisible(appVisible&&!document.hidden);if(document.hidden)suspendRendering();else{battlefieldNeedsFrame=true;requestRender();}});
new MutationObserver(()=>{if(mapInputBlocked())resetMapGesture();requestRender();}).observe(document.body,{subtree:true,childList:true,attributes:true,attributeFilter:['hidden']});
for(const event of ['pointerdown','pointerup','wheel','input','change','click'])document.addEventListener(event,requestRender,{passive:true});
const mapViews=new Ew4MapViews.Controls($('map-view-controls'),requestRender);
const skillTargeting=new Ew4SkillTargeting.SkillTargeting({host:$('play'),state:()=>state,render:requestRender,action:act,notice,
  blocked:()=>busy||aiRunning||sessionTransition||stageIntroOpen||turnUi.open||aiControl.mode||diplomacyUi.opened||state?.phase!=='Active'||
    !!state.dialogue||!!state.orderReaction||!!state.scenarioPopup||!!state.story||['pause','detail-modal','loading-screen'].some(id=>!$(id).hidden)||$('play').hidden,
  interactionPoint:Ew4Battlefield.interactionPoint});
const aiControl=new Ew4AiControl.Panel({state:()=>state,busy:()=>busy,transitioning:()=>sessionTransition,notice,action:act,
  mapOverlay:()=>skillTargeting.overlay(),
  selectedTask:()=>selected?.aiTask,
  stop:async()=>{await stopAi();while(busy&&!sessionTransition)await new Promise(resolve=>setTimeout(resolve,25));if(!sessionTransition)await act('player_ai_stop');},render:requestRender,
  beginPick:()=>{mapViews.close();closeSingleAction();selectionRequest++;pendingSelection=null;resetSelectionActions();selected=undefined;selection=undefined;$('selection').hidden=true;},endPick:()=>{},
  pauseSync:()=>pauseObjectives.sync(),fitObjectives:()=>pauseObjectives.fit(),cellAt,unitScreen:unit=>{const p=point(unit.cell);return {x:(p.x-view.x)*view.zoom+viewport.w/2,y:(p.y-view.y)*view.zoom+viewport.h/2};},
  pan:(dx,dy)=>{view.x-=dx/view.zoom;view.y-=dy/view.zoom;clampView();},zoom:(factor,x,y)=>zoom(factor,x,y)});
const autoBattle=new Ew4AutoBattle.Controls({state:()=>state,busy:()=>busy,transitioning:()=>sessionTransition,notice,action:act,
  suspend:async()=>{await stopAi();while(busy&&!sessionTransition)await new Promise(resolve=>setTimeout(resolve,25));},
  resume:()=>runAi().catch(e=>notice(e.message)),setup:()=>{aiControl.openPause();$('pause').classList.add('ai-sidebar-expanded');aiControl.fit();pauseObjectives.fit();},
  clearSelection:()=>{resetMapGesture();skillTargeting.close();mapViews.close();closeSingleAction();selectionRequest++;pendingSelection=null;selected=undefined;selection=undefined;resetSelectionActions();$('selection').hidden=true;}});
const pauseObjectives=new Ew4PauseObjectives.Panel({rpc,state:()=>state,notice,presentation:()=>manifest?.campaignPresentation?.[state?.scenario],
  ready:snapshot=>aiControl.revealPause(snapshot),
  label:value=>manifest?.strings[value]||value,image:name=>uiImage(name,16,16),
  imagePath:name=>Ew4NativeUI.resource(manifest,name)?.file||'',
  repaintMenu:()=>{for(const element of document.querySelectorAll('#pause [data-label]'))element.replaceChildren(originalTextRenderer.forElement(element,element.getAttribute('aria-label')));
    $('turn').replaceChildren(originalTextRenderer.element('回合  '+state.round,'font_text_2_cn_hd','#404040',undefined,'center',{size:20}));}});
const diplomacyUi=new Ew4Diplomacy.Panel({rpc,state:()=>state,presentation:()=>catalog?.diplomacyPresentation,notice,action:act,flag:flagSource,
  busy:()=>busy,aiRunning:()=>aiRunning,blocked:()=>stageIntroOpen||sessionTransition||!!aiControl.mode||fastSkipping(),
  prepare:text=>Ew4OriginalUI.prepareText(text),pause:stopAi,resume:()=>runAi().catch(e=>notice(e.message))});
const battlefield = new Ew4Battlefield.Renderer({portrait:name=>window.ew4Portraits?.marker(name),image,capturePendingGroundImages,sprite,animation,libraries,loadLibrary,requestFrame:requestRender,get mapMode(){return mapViews.mode;},get cameraActive(){return pointers.size>0||performance.now()<cameraInputUntil;},get warmingPaused(){return aiRunning||motions.size>0||combatMotions.size>0;},get visible(){return appVisible;},get imageRevision(){return imageRevision;},get effects(){return effects;},get manifest(){return manifest;},get cityLanguage(){return settings.cityLanguage;},get geographicLanguage(){return settings.geographicLanguage;},cityLabelSize:(name,cell)=>{
  const layout=originalTextRenderer.layout(cityLabelText(name,cell,state.map,settings.cityLanguage),'font_city_labels_hd');
  return {width:(layout.width+8)/2,height:(layout.height+10)/2};
},cityLabel:(name,cell,rasterScale=1)=>{
  return originalTextRenderer.element(cityLabelText(name,cell,state.map,settings.cityLanguage),'font_city_labels_hd','#ffffff',undefined,'left',{rasterScale});
}});
function cityLabelText(name,cell,map,language){
  const translated=manifest.maps[map].cityNames?.[cell];
  return translated?.name===name?translated[language]:Ew4MenuArt.cityName(name,language,cityNames);
}
const conquestPicker=new Ew4ConquestPicker.Picker($('strategic-map'),{
  requestFrame:requestRender,loadImage,
  blocked:()=>busy||!$('map-faction-confirm').hidden||$('countries').hidden||$('menu').hidden,
  choose:id=>openMapFactionConfirm(id),
  render:{image,capturePendingGroundImages,sprite,animation,libraries,loadLibrary,requestFrame:requestRender,
    get manifest(){return manifest;},get imageRevision(){return imageRevision;},get visible(){return !$('countries').hidden;},
    get cityLanguage(){return settings.cityLanguage;},get geographicLanguage(){return settings.geographicLanguage;},
    cityLabelSize:name=>{const layout=originalTextRenderer.layout(name,'font_city_labels_hd');return {width:(layout.width+8)/2,height:(layout.height+10)/2};},
    cityLabel:(name,cell,rasterScale=1)=>originalTextRenderer.element(name,'font_city_labels_hd','#ffffff',undefined,'left',{rasterScale})}
});
function openMapFactionConfirm(id){
  const country=countryChoices.find(item=>item.id===id);if(!country)return;
  chosenCountry=id;conquestPicker.select(id);
  $('map-faction-name').replaceChildren(originalTextRenderer.element(country.name,'font_text_2_cn_hd','#404040',160,'center',{size:19,singleLine:true}));
  $('map-faction-title').replaceChildren(originalTextRenderer.element(manifest.strings.country_label||'选择国家','font_text_4_cn_hd','#ebe6e1',210,'center',{size:16,singleLine:true}));
  const canvas=$('map-faction-flag'),draw=canvas.getContext('2d'),flag=conquestPicker.flags.get(id);
  draw.clearRect(0,0,canvas.width,canvas.height);
  if(flag?.flag)conquestPicker.api.render.sprite('buildings',flag.flag+Ew4Battlefield.flagFrame(performance.now())+'.png',25,16,5,draw);
  $('map-faction-confirm').hidden=false;requestAnimationFrame(()=>$('map-faction-accept').focus());
}
function closeMapFactionConfirm(){ $('map-faction-confirm').hidden=true;if(!$('countries').hidden)$('strategic-map').focus({preventScroll:true}); }
$('map-faction-close').onclick=closeMapFactionConfirm;
$('map-faction-confirm').addEventListener('click',event=>{if(event.target===$('map-faction-confirm'))closeMapFactionConfirm();});
document.addEventListener('keydown',event=>{if(event.key==='Escape'&&!$('map-faction-confirm').hidden){closeMapFactionConfirm();event.preventDefault();}});
 $('map-faction-accept').onclick=()=>{if(chosenScenario&&chosenCountry&&!busy)start(chosenScenario,chosenCountry).then(()=>{if(!$('play').hidden){closeMapFactionConfirm();conquestPicker.close();}}).catch(e=>notice(e.message));};
async function prepareMapFonts(next,preferences=settings){
  const names=next.cells.flatMap((cell,index)=>cell.name?[cityLabelText(cell.name,index,next.map,preferences.cityLanguage)]:[]);
  const geography=preferences.geographicLanguage==='zh'?(manifest.maps[next.map].labels||[]):[];
  await Promise.all([Ew4OriginalUI.prepareText(names.join('')),
    ...geography.map(label=>Ew4OriginalUI.prepareMapText(label.textZh||'',!label.sea))]);
}
const menus = new Ew4Menus.Menus({rpc,button,uiImage,countryImage,labels:labelImage,text:(value,font,color,width,align,options)=>originalTextRenderer?.element(value,font,color,width,align,options)||document.createTextNode(value),prose:(...args)=>originalTextRenderer.prose(...args),detail:detailWindow,start,loadLibrary,image,animation,libraries,notice,main:showMain,
  sound:file=>effects?.sound(file),
  get portraits(){return window.ew4Portraits;},get manifest(){return manifest;},get catalog(){return catalog;},state:()=>state,refreshCatalog:async()=>{catalog=await rpc('catalog');},tutorialUi,popup:popupOpen,load:(slot,mode)=>load(slot,mode),deploy:(unit,commander)=>act('deploy',{unit,commander}),act,
  updateResources:resources=>{const player=state?.factions.find(f=>f.id===state.playerFaction);if(player){player.resources=resources;refreshResources();}},
  refresh:async()=>{if(state&&!$('play').hidden){await installState(await rpc('action',{op:'state',revision:state.revision}));}},get menuArt(){return menuArt;},closeDetail,acquisitionEffect,particleEffect});
window.ew4Portraits=new Ew4PortraitGallery.Library({notice,gallery:()=>manifest?.portraitGallery,changed:()=>{imageRevision++;requestRender();},panelChanged:()=>menus.refreshCommanderSkinPanel?.(),countryName:id=>catalog?.countries?.[id]?.name||manifest?.strings['name_'+id]||id,original:name=>{const atlas=['princesses_hd','commanders1_hd','commanders2_hd'].find(a=>manifest?.atlases[a]?.[name]);return '/content/ui/'+(atlas?atlas+'/'+name:'image_ui_hd/button_add_generals.png');},updated:()=>{if(menus.data&&!$('hq-screen').hidden)menus.drawRoster();}});
window.ew4ItemTextures=new Ew4ItemGallery.Library({notice,original:name=>'/content/ui/image_item_hd/'+encodeURIComponent(name)});
let chosenScenario, chosenCountry, countryChoices = [], conquestSelectionGeneration=0, showGrid = false, selectedAt = 0;
let conquestPreviewCache;
async function loadConquestPreview(scenario){
  const cached=conquestPreviewCache;
  if(cached?.scenario===scenario&&cached.manifest===manifest)return cached.value;
  const content=manifest,value=await rpc('conquest-preview',{scenario});
  // A preview is immutable for this content set. Keep just the most recent
  // scenario; reopening selection does not import and transfer the map again.
  if(manifest===content)conquestPreviewCache={scenario,manifest:content,value};return value;
}
const turnUi=new Ew4TurnUI.Turns({
  state:()=>state,get manifest(){return manifest;},rpc,button,detail:detailWindow,close:closeDetail,notice,
  text:(...args)=>originalTextRenderer.element(...args),uiImage,portrait:name=>menus.portrait(name),
  campaign:id=>catalog.scenarios.find(s=>s.id===id)?.mode===1,
  ready:()=>!busy&&!aiRunning&&!sessionTransition&&!stageIntroOpen&&!$('play').hidden&&['detail-modal','pause','settings','loading-screen','diplomacy-modal'].every(id=>$(id).hidden),
  end:()=>act('end'),resume:()=>{refreshHud();requestRender();void runAi();}
});
const victoryUi = new Ew4VictoryUI.Results({
  ready:next=>!busy&&!skipAi&&!sessionTransition&&$('pause').hidden&&$('loading-screen').hidden&&state===next&&battlefield.state===next&&[...images.values()].every(img=>img.complete),
  get manifest(){return manifest;},detail:detailWindow,button,uiImage,notice,tutorialUi,
  text:(...args)=>originalTextRenderer.element(...args),portrait:name=>menus.portrait(name),close:closeDetail,
  title:key=>$('detail-title').replaceChildren(labelImage(key,manifest.strings[key]||key,$('detail-title'))),
  failureDialogue:result=>{
    battleDialogues.push({...result.failureSpeaker,text:result.failureDescription,left:true});
    presentBattleDialogue();refreshHud();requestRender();
  },
  restart:()=>start(state.scenario,catalog.scenarios.find(s=>s.id===state.scenario)?.mode===2?(state.startCountry??state.factions.find(f=>f.id===state.playerFaction).country):null,null),
  continue:async result=>{if(result.nextScenario)await start(result.nextScenario,null,null);else await showMain();},exit:showMain
});
const localMultiplayerUi = new Ew4LocalMultiplayer.LocalMultiplayer({rpc,detail:detailWindow,button,close:closeDetail,main:showMain,
  text:(...args)=>originalTextRenderer.element(...args),ready:()=>!busy&&!aiRunning&&!skipAi&&!sessionTransition&&$('pause').hidden&&$('loading-screen').hidden
    && battlefield.state===state&&[...images.values()].every(img=>img.complete),
  restart:next=>start(next.scenario,next.startCountry,next.localMultiplayer.humanFactions)});
const storyPlayer=new Ew4StoryUI.Player({act,notice,prepare:text=>Ew4OriginalUI.prepareText(text)});
let tutorial, tutorialRect, pendingStoryTutorial;
let settings={music:50,sound:50,speed:2,hd:true,screen:100,eventSize:100,cityLanguage:'en',geographicLanguage:'en',localMultiplayer:false,autoTurnFast:true,followAi:false};
try { settings={...settings,...JSON.parse(localStorage.getItem('ew4.settings')||'{}')}; } catch (_) {}
// Local Web previews start silent even when a previous test saved audible volumes.
if(['localhost','127.0.0.1','[::1]'].includes(location.hostname)){
  settings.music=0;settings.sound=0;
}
settings.eventSize=Number.isFinite(settings.eventSize)?Math.max(60,Math.min(180,settings.eventSize)):100;
// The old switch only configured manual skipping; automatic skipping has its own default.
delete settings.skipTurnFast;
settings.autoTurnFast=settings.autoTurnFast!==false;
settings.followAi=settings.followAi===true;
try { showGrid = localStorage.getItem('ew4.showGrid') === 'true'; } catch (_) { /* Storage can be unavailable in restricted WebViews. */ }
let screenLayout;
function fitDetailWindow(){
  if(!screenLayout)return;
  const dialog=$('detail-modal').firstElementChild;
  const width=parseFloat(dialog.style.width)||250,height=parseFloat(dialog.style.height)||200;
  dialog.style.setProperty('--detail-fit-scale',Ew4ScreenLayout.fit(width+2,height+2,screenLayout.uiScale,screenLayout.safeWidth,screenLayout.safeHeight));
  dialog.style.setProperty('--effective-detail-scale',Math.min(screenLayout.uiScale,Number(dialog.style.getPropertyValue('--detail-fit-scale'))));
}
function sizeUi() {
  const reserve=startupReady&&!$('startup-status').hidden?Math.ceil($('startup-status').getBoundingClientRect().height)+24:0;
  const root=document.documentElement,style=getComputedStyle(root);
  const insets=Object.fromEntries(['left','right','top','bottom'].map(side=>[side,parseFloat(style.getPropertyValue('--screen-safe-'+side))||0]));
  screenLayout=Ew4ScreenLayout.measure({width:innerWidth,height:innerHeight,screen:settings.screen,reserve,insets,
    sizes:window.Ew4ModImport?{}:Ew4UiSizes.normalize(settings.uiSizes),
    touch:matchMedia('(pointer:coarse)').matches||navigator.maxTouchPoints>0});
  const {uiScale:scale,width,height,safeWidth,safeHeight}=screenLayout;
  root.dataset.screenProfile=screenLayout.profile;root.dataset.screenOrientation=screenLayout.orientation;
  root.style.setProperty('--startup-reserve',reserve+'px');
  for(const [name,value] of Object.entries({'ui-scale':scale,'menu-scale':screenLayout.menuScale,'battle-scale':screenLayout.battleScale,
    'battle-compact-scale':screenLayout.compactScale,'battle-hud-scale':screenLayout.hudScale,'ai-country-scale':screenLayout.aiCountryScale,
    'pause-scale':screenLayout.pauseScale,'talk-scale':screenLayout.talkScale}))root.style.setProperty('--'+name,value);
  for(const [name,value] of Object.entries({'screen-width':width,'screen-height':height,'screen-safe-width':safeWidth,'screen-safe-height':safeHeight,
    'screen-corner-inset':screenLayout.cornerInset,'screen-action-width':screenLayout.actionWidth,
    'menu-width':screenLayout.menuWidth,'menu-height':screenLayout.menuHeight,
    'menu-safe-left':screenLayout.menuSafeLeft,'menu-safe-right':screenLayout.menuSafeRight,
    'menu-safe-top':screenLayout.menuSafeTop,'menu-safe-bottom':screenLayout.menuSafeBottom}))root.style.setProperty('--'+name,value+'px');
  fitDetailWindow();
  window.dispatchEvent(new Event('ew4uiscale'));
  const baseEventScale = Math.min(1.5, safeWidth*.84/360, safeHeight*.74/264)*settings.screen/100;
  const eventHeight=height>=width?Math.min(400,safeHeight*.74/baseEventScale):264;
  // Bound the slider itself so each step still enlarges the popup on small screens.
  const maxEventSize=Math.min(180,Math.floor(Math.min(safeWidth*.96/360,safeHeight*.92/eventHeight)/baseEventScale*100));
  const eventSize=Math.min(settings.eventSize,maxEventSize);
  const eventScale=baseEventScale*eventSize/100;
  document.documentElement.style.setProperty('--event-scale', eventScale);
  document.documentElement.style.setProperty('--event-available-height', eventHeight+'px');
  document.documentElement.style.setProperty('--settings-scale',Math.min(screenLayout.settingsScale,(safeWidth-32)/362,(safeHeight-32)/340));
  $('event-size').max=maxEventSize;$('event-size').value=eventSize;
  $('event-size-value').textContent=eventSize+'%';
  clampView();
  placeArmyCapacityHud();
}
function placeArmyCapacityHud(){
  const host=$('army-capacity');
  if(!host||$('play').hidden)return;
  const resourceBar=document.querySelector('.battle-resources'),menu=$('menu-button').getBoundingClientRect(),center=innerWidth/2;
  // Fit the top row horizontally as resource values grow, keeping the round bar pinned to the top.
  const scale=Math.max(.1,Math.min(screenLayout.hudScale,
    (center-resourceBar.getBoundingClientRect().left-8)/(resourceBar.offsetWidth+host.offsetWidth/2),
    (menu.left-center-8)/(host.offsetWidth/2)));
  resourceBar.style.transform='scale('+scale+')';
  host.style.transform='translateX(-50%) scale('+scale+')';
  host.style.top='env(safe-area-inset-top,0px)';
  const info=$('terrain-info');
  info.style.top='';
  if(!$('selection').hidden){
    const box=host.getBoundingClientRect(),terrain=info.getBoundingClientRect();
    if(box.left<terrain.right&&box.right>terrain.left&&box.top<terrain.bottom&&box.bottom>terrain.top)info.style.top=box.bottom+4+'px';
  }
}
function labelImage(key, text, host) {
  if(!host&&key.startsWith('country_'))return originalTextRenderer.element(text,'font_text_2_cn_hd','#373737',84,'left',{size:11.5,singleLine:true});
  return host?originalTextRenderer.forElement(host,text):originalTextRenderer.element(text,'font_text_4_cn_hd','#ffffff');
}
function originalLabels() {
  for (const element of document.querySelectorAll('[data-label]')) {
    const text = element.textContent; element.setAttribute('aria-label', text);
    element.replaceChildren(labelImage(element.dataset.label, text, element));
  }
}
async function showMain(immediate=false) {
  if(immediate!==true&&startupReady)return menus.transitionPage(()=>showMain(true));
  mapViews.close();
  diplomacyUi.reset();
  if(sessionTransition)return;
  sessionTransition=true;
  cancelBattlePreload();
  const wasBusy=busy&&!aiRunning;
  try {
    await stopAi();
    busy=true;
    if(state)await rpc('leave',{revision:state.revision});
    state=undefined;selected=undefined;selection=undefined;selectionRequest++;resetSelectionActions();tutorial=null;tutorialRect=null;
    refreshDialogue();
    storyPlayer.sync(null);pendingStoryTutorial=null;
    music?.menu();
    battleDialogues.length=0;
    detailReturn=null;victoryUi.reset();localMultiplayerUi.sync(null);
    closeSingleAction();menus.dismissSkillTip();menus.deployment=null;
    motions.clear();facings.clear();arrivals.clear();deaths.clear();combatMotions.clear();
    effects?.clear();damageNumbers?.clear();finishPresentation?.();
    battlefield.releaseScene();sceneResources.reset();ctx?.resetScene?.();
    for(const [path,bitmap] of waterImages){images.delete(path);ctx?.release?.(bitmap);}waterImages.clear();
    $('detail-modal').hidden=true;$('pause').hidden=true;$('selection').hidden=true;
    $('play').hidden = true; $('menu').hidden = false; $('main-menu').hidden = false;
    $('scenario-menu').hidden = true; $('countries').hidden = true;
    $('campaign-screen').hidden=true;$('hq-screen').hidden=true;
    $('tutorial-talk').hidden=true;$('tutorial-focus').hidden=true;
  } catch(error) { notice(error.message); }
  finally { busy=wasBusy;sessionTransition=false; }
}
function notice(text) { $('notice').textContent = text; $('notice').hidden = false; clearTimeout(errorTimer); errorTimer = setTimeout(() => $('notice').hidden = true, 5500); }
async function rpc(route, args = {}, measurement = null) {
  if(!measurement&&movementDiagnostics?.session)
    measurement=movementDiagnostics.beginRequest(route,args,state?movementTestContext():{});
  if(route==='action'&&args.op!=='select')args={...args,delta:true,viewToken:state?.viewToken};
  if(measurement)movementDiagnostics.mark(measurement,'requestSent');
  const response = await fetch('/api/' + route + '?q=' + encodeURIComponent(JSON.stringify(args))+(measurement?'&perf=1':''), {method: 'POST', cache: 'no-store'});
  if(measurement){
    movementDiagnostics.mark(measurement,'responseHeaders');
    const dispatch=response.headers.get('X-Ew4-Dispatch-Ms');
    if(dispatch!==null&&Number.isFinite(Number(dispatch)))measurement.dispatchMs=Number(dispatch);
    const phases=response.headers.get('X-Ew4-Phases');
    if(phases){
      try{
        const values=JSON.parse(phases);
        if(values&&typeof values==='object'&&!Array.isArray(values)&&Object.values(values).every(v=>Number.isFinite(v)&&v>=0))
          measurement.backendMs=values;
      }catch(_){}
    }
    for(const [header,field] of [['X-Ew4-Counts','backendCounts'],['X-Ew4-Runtime','backendRuntime']]){
      const raw=response.headers.get(header);
      if(raw)try{
        const values=JSON.parse(raw);
        if(values&&typeof values==='object'&&!Array.isArray(values)&&Object.values(values).every(v=>v===null||Number.isFinite(v)&&v>=0))
          measurement[field]=values;
      }catch(_){}
    }
  }
  if (!response.ok) throw Error('连接失败 (' + response.status + ')');
  const result = await response.json();
  if(measurement)movementDiagnostics.mark(measurement,'responseParsed');
  if(measurement?.requestRecord){
    measurement.steps=result.data?.steps;
    measurement.progressOnly=!!result.data?.progressOnly;
    const progress=result.data?.state??result.data;
    if(progress&&typeof progress==='object')measurement.progressAfter={revision:progress.revision,activeFaction:progress.activeFaction,processingFaction:progress.processingFaction,
      playerFaction:progress.playerFaction,round:progress.round,planning:!!result.data?.planning};
    movementDiagnostics.finish(measurement,result.ok?'complete':'error');
  }
  if (!result.ok) throw Error(failure(result.code, result.message || result.error) || '游戏数据载入失败');
  const data=result.data,next=route==='action'?(args.op==='ai_batch'?data.state:data):null;
  if(result.viewToken){const delivered=next??data;if(delivered&&typeof delivered==='object')delivered.viewToken=result.viewToken;}
  if(next?.presentationOnly){
    if(!state||next.baseRevision!==state.revision)return rpc('action',{op:'state'});
    return {...state,...next,notices:[]};
  }
  if(next&&(next.baseRevision!=null||!next.cells&&next.cellUpdates)){
    if(!state||(next.baseViewToken!=null?next.baseViewToken!==state.viewToken:next.baseRevision!=null&&next.baseRevision!==state.revision)){
      const full=await rpc('action',{op:'state'});
      if(args.op==='ai_batch'){data.state=full;data.baseRevision=state?.revision;return data;}
      return full;
    }
    next.changedCells=(next.cellUpdates||[]).map(u=>u.cell);
    if(!next.cells){
      next.cells=next.changedCells.length?state.cells.slice():state.cells;
      for(const update of next.cellUpdates||[])next.cells[update.cell]=update.value;
    }
    if(!next.units){
      const unchanged=!(next.removedUnits?.length||next.unitUpdates?.length)
        &&(!next.unitOrder||next.unitOrder.length===state.units.length&&next.unitOrder.every((id,i)=>id===state.units[i].id));
      if(unchanged)next.units=state.units;
      else{const units=new Map(state.units.map(u=>[u.id,u]));for(const id of next.removedUnits||[])units.delete(id);for(const unit of next.unitUpdates||[])units.set(unit.id,unit);next.units=next.unitOrder?next.unitOrder.map(id=>units.get(id)):[...units.values()];}
    }
    delete next.cellUpdates;delete next.unitUpdates;delete next.removedUnits;delete next.unitOrder;
  }
  if(route==='commander'||route==='objectives'||route==='action'&&args.op!=='select'&&!data.progressOnly)window.ew4Portraits?.schedule();
  if(measurement)movementDiagnostics.mark(measurement,'responseApplied');
  return data;
}
function failure(code, message) {
  const labels = {'client.player_turn':'请等待己方回合','client.stale':'状态已更新，请重新选择','client.ai_turn':'当前并非电脑回合',
    'action.dialogue_pending':'请先确认当前对白','action.phase':'回合尚未就绪','turn.finished':'本局已经结束',
    'training.unit':'请先选择已任职将领的己方部队','client.no_session':'请先开始游戏',
    'training.resources':'培训所需金币或粮食不足','training.unavailable':'该部队当前无法培训','training.limit':'已达到培训上限',
    'recruit.capacity':'总部队数已达到势力上限，请先占领或升级建筑，或减少现有部队',
    'upgrade.resources':'建筑升级所需资源不足','upgrade.used':'该建筑本回合已升级','upgrade.limit':'建筑已达到升级上限',
    'purchase.resources':'改装所需资源不足','transport.unavailable':'该部队无法改装运输船',
    'client.undo_move':'该部队目前没有可以撤回的移动：已攻击、原位被占用或相关地块已发生变化'};
  return labels[code] || message;
}
function capturePendingGroundImages(paint) {
  const prior = pendingGroundImages, pending = new Set();
  pendingGroundImages = pending;
  try { paint(); } finally { pendingGroundImages = prior; }
  return pending;
}
function image(path) {
  if (!images.has(path)) { const img = new Image(); img.addEventListener('load',()=>{imageRevision++;requestRender();});img.src = '/content/' + path; images.set(path, img); }
  if(path.includes('/water-detail/')){
    waterImages.delete(path);waterImages.set(path,images.get(path));
    while(waterImages.size>64){const [old,bitmap]=waterImages.entries().next().value;waterImages.delete(old);images.delete(old);ctx?.release?.(bitmap);}
  }
  const bitmap = images.get(path);
  if (pendingGroundImages && (!bitmap.complete || !bitmap.naturalWidth)) pendingGroundImages.add(bitmap);
  return bitmap;
}
async function loadImage(path) {
  if(imageLoads.has(path))return imageLoads.get(path);
  const task=loadImageCore(path);
  imageLoads.set(path,task);
  try{return await task;}catch(error){images.delete(path);throw error;}
  finally{if(imageLoads.get(path)===task)imageLoads.delete(path);}
}
async function loadImageCore(path) {
  const img = image(path);
  if (img.complete && img.naturalWidth) return img;
  try{await img.decode();}catch(error){
    // Early WebViews can reject decode() after the image has successfully loaded.
    if(!img.complete||!img.naturalWidth)throw Error('图像载入失败：'+path+' ('+error.message+')');
  }return img;
}
function button(text, action, parent) {
  const result = document.createElement('button'); result.textContent = text;
  result.onclick = async () => {if(result.disabled)return;result.disabled=true;try{await action();await tutorialUi(result.dataset.tutorialId,Number(result.dataset.tutorialRow??-1));}catch(error){notice(error.message);}finally{result.disabled=false;}};
  parent.append(result); return result;
}
function countryImage(id,width,height,definition){
  const country=definition||(catalog?.countries&&Object.prototype.hasOwnProperty.call(catalog.countries,id)?catalog.countries[id]:null),flag=document.createElement('img');flag.alt='';flag.width=width;flag.height=height;
  flag.src=country?.flagImage?'/content/extensions/'+country.flagImage.slice('rewrite/'.length).split('/').map(encodeURIComponent).join('/'):'/content/ui/image_flag_hd/'+encodeURIComponent(country?.flag||id)+'1.png';return flag;
}
function scenarioList() {
  const list=$('scenarios'),render=++conquestRender;list.replaceChildren();list.className='scenario-list';
  $('conquest-pagination').hidden=mode!==2;
  if(mode!==2){
    for(const scenario of catalog.scenarios.filter(s=>s.mode===mode)){
      const row=button(scenario.name,()=>chooseScenario(scenario),list);row.className='scenario-entry';
    }
    return;
  }
  conquestPage=Math.min(conquestPage,conquestPages.pages.length-1);
  const slots=conquestPages.pages[conquestPage].slots;
  const modeVictories = settings.localMultiplayer ? catalog.localMultiplayerConquestVictories : catalog.conquestVictories;
  for(let index=0;index<6;index++){
    const slot=slots[index],scenario=slot&&catalog.scenarios.find(s=>s.mode===2&&s.id===slot.scenario);
    const row=scenario?button('',()=>chooseScenario(scenario),list):document.createElement('div');
    row.className='scenario-entry';
    row.style.setProperty('--entry-offset',index%2?'568px':'-568px');
    row.style.setProperty('--entry-delay',Math.floor(index/2)*60+'ms');
    if(!scenario){row.classList.add('scenario-placeholder');row.setAttribute('aria-hidden','true');list.append(row);continue;}
    row.setAttribute('aria-label',scenario.name);row.dataset.scenario=scenario.id;
    if(slot.art){const art=document.createElement('img');art.alt='';art.className='scenario-art';art.src='/content/'+slot.art;row.append(art);}
    else row.classList.add('scenario-fallback');
    const label = document.createElement('span'); label.className = 'conquest-caption';
    for (const name of slot.labels||[]) {
      const s=manifest.atlases.image_menu_hd['conquest_text_'+name+'.png'];if(!s)continue;
      const text = document.createElement('img'); text.alt = ''; text.src = '/content/ui/image_menu_hd/conquest_text_' + name + '.png';
      text.width=s.w/2;text.height=s.h/2;label.append(text);
    }
    if(!label.childElementCount)label.append(originalTextRenderer.element(scenario.name,'font_text_2_cn_hd','#ebe6e1'));
    const line = document.createElement('span'); line.className = 'conquest-line'; row.append(label,line);
    const victories = modeVictories?.[scenario.id] || [];
    if(victories.length){
      const flags=document.createElement('span');flags.className='conquest-victories';flags.setAttribute('aria-label','已通关国家');
      for(const id of victories){
        const flag=countryImage(id,26,16),name=catalog.countries[id]?.name||id;
        flag.alt=name+' 已通关';flag.title=flag.alt;flag.dataset.country=id;flags.append(flag);
      }
      row.append(flags);
    }
  }
  const animations=list.getAnimations?.({subtree:true})||[];conquestEntering=animations.length>0;updateConquestPagination();
  Promise.all(animations.map(a=>a.finished.catch(()=>{}))).then(()=>{
    if(render!==conquestRender)return;conquestEntering=false;updateConquestPagination();
  });
}
function updateConquestPagination(){
  const count=conquestPages.pages.length;
  $('conquest-page-number').replaceChildren(originalTextRenderer.element((conquestPage+1)+' / '+count,'font_char_2_hd','#ebe6e1',42,'center'));
  $('conquest-page-number').setAttribute('aria-label','第'+(conquestPage+1)+'页，共'+count+'页');
  $('conquest-prev').disabled=conquestEntering||conquestPage===0;
  $('conquest-next').disabled=conquestEntering||conquestPage===count-1;
}
function turnConquestPage(offset){
  const next=conquestPage+offset;
  if(mode!==2||conquestEntering||next<0||next>=conquestPages.pages.length)return;
  conquestPage=next;scenarioList();
}
async function chooseScenario(scenario) {
  if (busy) return;
  if (scenario.mode !== 2) return start(scenario.id, null);
  const mapSelection=manifest.strategic[scenario.id]?.selection==='map';
  const generation=++conquestSelectionGeneration;
  busy = true;
  try {
    conquestPicker.close();$('countries').classList.remove('map-selection');
    closeMapFactionConfirm();
    const [countries,previewState] = await Promise.all([rpc('countries', {scenario:scenario.id}),
      mapSelection?loadConquestPreview(scenario.id):Promise.resolve(null)]);
    if(generation!==conquestSelectionGeneration)return;
    countryChoices = countries;
    await loadLibrary('strategicmap');
    chosenScenario = scenario.id; chosenCountry = undefined; $('confirm-country').disabled = true;
    $('country-list').replaceChildren(); $('country-list').scrollTop = 0;
    if(mapSelection){
      $('country-list').hidden=true;$('confirm-country').hidden=true;
      await menus.transitionPage(()=>{menus.camera=null;$('countries').hidden=false;$('countries').classList.add('map-selection');});
      const preview=previewState;
      if(generation!==conquestSelectionGeneration)return;
      await Promise.all([Ew4OriginalUI.prepareText(preview.factions.map(f=>f.name).join('')),prepareMapFonts(preview)]);
      if(generation!==conquestSelectionGeneration)return;
      await conquestPicker.open(preview);
    }else{
      $('country-list').hidden=false;$('confirm-country').hidden=false;
      for (const country of countries) {
        const row = button('', () => {
          chosenCountry = country.id;
          for (const entry of $('country-list').children) entry.setAttribute('aria-pressed', String(entry === row));
          $('confirm-country').disabled = false;
        }, $('country-list'));
        row.className = 'country-entry'; row.setAttribute('aria-label', country.name); row.setAttribute('aria-pressed', 'false');
        row.dataset.country=country.id;
        const flag = countryImage(country.id,51,30,country); flag.className = 'country-flag';
        row.append(flag, labelImage('country_' + country.id, country.name));
      }
      await menus.transitionPage(()=>{menus.camera=null;$('countries').hidden=false;$('country-list').firstElementChild?.click();menus.slideInSidebar($('country-list'));});
    }
  } finally { busy = false; }
  if(!mapSelection)preloadBattleResources();
}
async function loadLibrary(name) {
  if (libraries.has(name)){const data=libraries.get(name);sceneResources.claim(name,data,data.texturePath);return data;}
  if(libraryLoads.has(name))return libraryLoads.get(name);
  const task=loadLibraryCore(name,sceneResources.ticket());libraryLoads.set(name,task);
  try{return await task;}finally{if(libraryLoads.get(name)===task)libraryLoads.delete(name);}
}
async function loadLibraryCore(name,ticket){
  const response=await fetch('/content/animations/' + name + '.json');
  if(!response.ok)throw Error('图集载入失败：'+name+' ('+response.status+')');
  const data = await response.json();
  data.byName = new Map(data.items.map(item => [item.name, item]));
  data.sprites = new Map(data.atlas.sprites.map(sprite => [sprite.name, sprite]));
  data.texturePath='images/' + data.atlas.textures[0].name.replace(/\.(?:pkm|pvr)$/i, '.png');
  data.texture = await loadImage(data.texturePath);
  if(sceneResources.current(ticket)){images.set(data.texturePath,data.texture);libraries.set(name,data);sceneResources.claim(name,data,data.texturePath);}
  else sceneResources.discard(data,data.texturePath);
  return data;
}
function visualProfile(unit,world=state){return unit&&(effects?.profile(unit.profile,world?.factions.find(f=>f.id===unit.owner))||manifest.profiles[unit.profile]);}
function battleLibraries(next,center){
  const width=canvas.clientWidth||innerWidth,height=canvas.clientHeight||innerHeight;
  let camera=view;
  if(center){const cell=next.units.find(u=>u.owner===next.playerFaction)?.cell??next.cells.findIndex(c=>c.owner===next.playerFaction);
    camera={...Ew4Battlefield.point(Math.max(0,cell),next.width),zoom:Math.min(innerWidth/568,innerHeight/320)};}
  camera=Ew4Camera.constrain(camera,{w:width,h:height},Ew4Battlefield.cameraBounds(next,manifest.maps[next.map]));
  const involved=new Set([next.combat?.attacker,next.combat?.defender,next.combat?.splashTarget,selected?.id,...(next.recruited||[]),
    ...(next.movements||[]).map(m=>m.unit),...(next.combat?.movements||[]).map(m=>m.unit)]);
  const nearby=unit=>{const p=Ew4Battlefield.point(unit.cell,next.width);return involved.has(unit.id)||Math.abs(p.x-camera.x)<=width/camera.zoom/2+512&&Math.abs(p.y-camera.y)<=height/camera.zoom/2+512;};
  return [...new Set([...next.units,...(state?.units||[])].filter(nearby).flatMap(u=>{const p=visualProfile(u,next);return p?(effects?.profileLibraries(p)||[p.library]):[];}).filter(Boolean))];
}
async function installState(next, center = false, move = null, measurement = null) {
  if(center)storyPlayer.reset();
  if(center)diplomacyUi.reset();
  skillTargeting.close();
  closeSingleAction();
  const resetPause=center;
  if(resetPause)mapViews.reset();
  const previous=state;
  const nextUnitIds=new Set(next.units.map(u=>u.id));
  center=center||!!(state&&(state.map!==next.map||state.scenario!==next.scenario||state.width!==next.width||state.height!==next.height||state.playerFaction!==next.playerFaction));
  if(center){effects?.clear();damageNumbers?.clear();facings.clear();deaths.clear();combatMotions.clear();battlefield.releaseScene();sceneResources.begin();libraryLoads.clear();ctx?.resetScene?.();battlefield.resetMotions();battleDialogues.length=0;unitNavigation.reset();}
  const keepUnit=center?null:selected?.id,keepCell=center?null:selection?.cell;
  if(center){delete $('actions').ew4ActionKey;delete $('actions').ew4ActionScroll;}
  const simpleMove=move&&!center&&next.phase==='Active'&&next.activeFaction===state.activeFaction
    &&!next.combat&&!next.dialogue&&!next.story&&!next.scenarioPopup&&!next.orderReaction
    &&!next.suppliedUnit&&!next.recruited?.length&&next.movements?.length===1&&next.movements[0].unit===move.unit
    &&!next.movements[0].instant&&next.movements[0].path.length>1
    &&next.notices?.every(notice=>notice.kind==='unit.moved'||notice.kind==='cell.owner_changed');
  if(simpleMove){
    // The renderer loads newly visible libraries independently of the moving unit.
    const profile=visualProfile(next.units.find(u=>u.id===move.unit),next);
    const missing=(profile?(effects?.profileLibraries(profile)||[profile.library]):[]).filter(name=>name&&!libraries.has(name));
    if(missing.length)await Promise.all(missing.map(loadLibrary));
  }else{
    const used=battleLibraries(next,center);
    await performanceLog.stage('libraries',()=>Promise.all([...used, 'choose', 'maptext', 'anim_fire', 'anim_upgrade', 'anim_smoke'].map(loadLibrary)));
  }
  if(center)await performanceLog.stage('map-fonts',()=>prepareMapFonts(next));
  if(measurement)movementDiagnostics.mark(measurement,'presentationAssetsReady');
  if(!center)focusAiAction(next);
  if(!center&&next.combat&&!(aiRunning&&skipAi)){
    selection=undefined;$('selection').hidden=true;
    // A combined AI command must arrive at its firing position while both
    // combatants still exist in the presentation scene.
    const moves=next.combat.movements?.length?next.combat.movements:next.movements||[];
    if(moves.length){
      state={...state,units:state.units.map(u=>{const move=moves.find(m=>m.unit===u.id);return move?{...u,cell:move.path.at(-1)}:u;})};
      await playMovements(moves);
      playOccupationSound(next,moves);
    }
    await playCombat(next.combat,new Set(state.units.filter(u=>!nextUnitIds.has(u.id)).map(u=>u.id)),measurement);
  }
  if(!center&&!(aiRunning&&skipAi)){
    const destroyed=(next.notices||[]).filter(n=>n.kind==='unit.destroyed').map(n=>n.subject);
    const destroyedIds=new Set(destroyed);
    const victims=state.units.filter(u=>!nextUnitIds.has(u.id)&&(next.combat||destroyedIds.has(u.id)));
    if(victims.length){for(const unit of victims)beginDeath(unit.id);await presentationDelay(Math.max(0,...victims.map(u=>{const d=deaths.get(u.id);return d.started+d.duration-performance.now();})));}
  }
  deaths.clear();
  if(!center&&!(aiRunning&&skipAi)&&state&&next.revision>state.revision){
    const units=[...next.units,...state.units],handled=new Set();
    for(const notice of next.notices||[]){
      if(notice.kind==='battle.medal_dropped'){
        const unit=units.find(u=>u.id===notice.target);
        if(unit){const p=point(unit.cell);effects?.timeline('getmedal',p.x,p.y,{speed:Math.sqrt(settings.speed)});effects?.sound('sfx_lvup.wav');}
        continue;
      }
      if(notice.kind==='battle.kill_context'){
        const source=units.find(u=>u.id===notice.subject),victim=state.units.find(u=>u.id===notice.target);
        const speaker=source&&!next.units.some(u=>u.id===source.id)?{...source,health:0}:source;
        if(!speaker?.commanderImage||!victim)continue;
        const rule=catalog.commanderDialogues?.[speaker.commanderDefinitionId]?.killRules?.find(rule=>killDialogueMatches(rule,next,speaker,victim)
          && rule.chance>0&&(rule.chance===100||Math.random()*100<rule.chance));
        if(rule){
          queueBattleDialogue(speaker,rule.lines[rule.selection==='first'?0:Math.floor(Math.random()*rule.lines.length)]);
          handled.add(notice.target);
        }
        continue;
      }
      if(notice.kind!=='battle.kill_dialogue'||handled.has(notice.target))continue;
      const speaker=units.find(u=>u.commanderId===notice.subject&&u.commanderImage);
      if(!speaker)continue;
      const dedicated=catalog.commanderDialogues?.[speaker.commanderDefinitionId]?.kill;
      const choices=dedicated?.length?dedicated:Object.entries(manifest.strings).filter(([key,text])=>/^desc_destroy enemy [1-6]$/.test(key)&&text).map(([,text])=>text);
      if(!choices.length)continue;
      queueBattleDialogue(speaker,choices[Math.floor(Math.random()*choices.length)]);
    }
  }
  battlefield.observeMorale(previous,next,{animate:!center&&!skipAi,speed:settings.speed});
  state = next; selected = undefined; selection = undefined; pendingSelection=null; selectionRequest++;resetSelectionActions();$('selection').hidden = true;
  if(!center)diplomacyUi.showCapitalNotices(next);
  turnUi.observe(next,center);
  if(resetPause){pauseObjectives.reset();aiControl.reset();autoBattle.reset();}
  else if(!$('pause').hidden)pauseObjectives.sync();
  music?.sync(next,center);
  if(!simpleMove&&!center&&!skipAi&&previous&&next.revision>previous.revision)playAttachedEffects(previous,next);
  presentBattleDialogue();
  if (center || !mapBounds) mapBounds = Ew4Battlefield.cameraBounds(state, manifest.maps[state.map]);
  $('menu').hidden = true; $('play').hidden = false;
  if(resetPause)$('pause').hidden = true;
  if (center) centerPlayer(); else clampView();
  if(center){
    const map=manifest.maps[state.map],w=canvas.clientWidth/view.zoom,h=canvas.clientHeight/view.zoom;
    const rect={left:view.x-w/2,top:view.y-h/2,width:w,height:h};
    // Include the ground chunk margin used by both renderers on the first frame.
    const tiles=map.tiles;
    const files=[...tiles.map(t=>t.file),'images/map_pt@2x.png',manifest.mapDrawing?.borderTexture,'images/tiles.png','images/tiles_hd.png','images/buildings.png','images/buildings_hd.png'].filter(Boolean);
    await performanceLog.stage('images',()=>Promise.all(files.map(loadImage)));
    await performanceLog.stage('templates',()=>battlefield.prewarm(state,map,rect));
  }
  if(!simpleMove)refreshHud();
  motions.clear(); arrivals.clear();
  const navigationSource=next.navigationPending?state:null;
  const now=performance.now(), stepMs=movementStepMs(), recruitSpeed=Ew4Battlefield.recruitSpeed(settings.speed,aiRunning);
  if (!center && !fastSkipping()) {
    const moves=skipAi&&next.combat?.movements?.length?next.combat.movements:next.movements||[];
    if(!next.combat||skipAi)for(const move of moves)if(!move.instant&&move.path.length>1){combatMotions.delete(move.unit);motions.set(move.unit,{path:move.path,started:now,stepMs,pending:true});const a=point(move.path.at(-2)),b=point(move.path.at(-1));facings.set(move.unit,b.x<a.x?-1:1);if(!skipAi)playMovementSound(move);}
    if(move?.measurement&&motions.has(move.unit)){
      const record=move.measurement;
      record.steps=motions.get(move.unit).path.length-1;
      record.occupation=!!next.notices?.some(notice=>notice.kind==='cell.owner_changed');
      movementDiagnostics.mark(record,'motionQueued');
    }
    if(!skipAi)for(const id of next.recruited || []){const unit=state.units.find(u=>u.id===id);if(!unit||unit.category==='fort'||!next.notices?.some(n=>n.kind==='unit.recruited'&&n.subject===id))continue;arrivals.set(id,now);const p=point(unit.cell);effects?.sound('sfx_draft.wav');effects?.effect('effect_recruit.xml',p.x,p.y,{speed:recruitSpeed});}
    const duration=Math.max(...[...motions.values()].map(m=>(m.path.length-1)*stepMs),arrivals.size?Ew4Battlefield.recruitDuration(recruitSpeed):0);
    updateAiCamera(now);
    if(duration){
      const settled=presentationDelay(duration);
      const unit=keepUnit&&state.units.find(u=>u.id===keepUnit);
      const restoring=unit&&moves.some(move=>move.unit===keepUnit)&&state.activeFaction===state.playerFaction&&!state.dialogue&&!state.story;
      await Promise.all([settled,restoring?selectCell(unit.cell,true,false,unit.id,settled).catch(()=>{}):null]);
    }
    if(!next.combat&&!skipAi)playOccupationSound(next,moves);
  }
  motions.clear();arrivals.clear();
  if(move?.measurement)movementDiagnostics.mark(move.measurement,'arrived');
  requestRender();
  if(!center&&!selection&&state.activeFaction===state.playerFaction&&!state.dialogue){const unit=state.units.find(u=>u.id===keepUnit);const cell=unit?.cell??(keepUnit?null:keepCell);if(cell!=null)await selectCell(cell,true);}
  if(dialoguePresentationTask)await dialoguePresentationTask;
  if(navigationSource)scheduleMovementNavigation(navigationSource);
}
function playAttachedEffects(previous,next){
  const oldUnits=new Map(previous.units.map(u=>[u.id,u])),units=new Map(next.units.map(u=>[u.id,u])),upgraded=new Set(),healed=new Set(),commanders=new Set(),victories=new Set(),built=new Set(),items=new Set(),speed=Math.sqrt(settings.speed);
  for(const notice of next.notices||[]){
    effects?.notices(notice,previous,next,point,speed);
    if(notice.kind==='battle.kill'&&notice.target&&!victories.has(notice.target)){
      const unit=units.get(notice.target);
      if(unit&&next.factions.find(f=>f.id===unit.owner)?.human){const p=point(unit.cell);effects?.timeline('getrefresh',p.x,p.y,{speed});victories.add(unit.id);}
    }
    if(['building.constructed','installation.built','building.upgraded'].includes(notice.kind)||notice.kind==='unit.recruited'&&units.get(notice.subject)?.category==='fort'){
      const unit=units.get(notice.subject)||oldUnits.get(notice.subject),cell=notice.kind==='building.upgraded'?Number(notice.subject):unit?.cell??Number(notice.value);
      if(Number.isInteger(cell)&&next.cells[cell]&&!built.has(cell)){
        const p=point(cell);effects?.sound(notice.kind==='installation.built'||notice.kind==='unit.recruited'?'sfx_build1.wav':'sfx_build.wav');
        effects?.effect('effect_build.xml',p.x,p.y,{speed});built.add(cell);
      }
    }
    if(notice.kind==='building.constructed'){
      const unit=units.get(notice.subject),profile=unit&&visualProfile(unit);
      if(profile?.motions.build){const now=performance.now();battlefield.unitMotions.set(unit.id,{action:'build',started:now,playing:true,until:now+1000});}
    }
    if(notice.kind==='unit.item_used'&&units.has(notice.subject)&&!items.has(notice.subject)){
      items.add(notice.subject);effects?.sound('sfx_buff.wav');
    }
    if(['battle.experience','unit.trained','unit.item_used'].includes(notice.kind)){
      const unit=units.get(notice.subject),old=oldUnits.get(notice.subject);
      if(unit&&old&&unit.veterancy!==old.veterancy&&!upgraded.has(unit.id)){
        upgraded.add(unit.id);const p=point(unit.cell);effects?.effect('effect_upgrade.xml',p.x,p.y,{speed});
        if(notice.kind==='battle.experience')effects?.sound('sfx_lvup.wav');
      }
    }
    if(notice.kind==='unit.healed')healed.add(notice.subject);
    if(notice.kind==='commander.rank_advanced'||notice.kind==='commander.title_advanced'){
      const key=notice.kind+':'+notice.subject,unit=next.units.find(u=>u.commanderId===notice.subject);
      if(unit&&!commanders.has(key)){
        commanders.add(key);const p=point(unit.cell);effects?.timeline(notice.kind==='commander.rank_advanced'?'upgraderank':'upgradenobility',p.x,p.y,{speed});
      }
    }
  }
  if(next.suppliedUnit)healed.add(next.suppliedUnit);
  for(const id of healed){const unit=units.get(id),old=oldUnits.get(id);
    if(unit&&old&&unit.health>old.health&&!upgraded.has(id)){
      const p=point(unit.cell);if(!items.has(id))effects?.sound('sfx_supply.wav');effects?.effect('effect_recover.xml',p.x,p.y,{speed});
    }
  }
}
function killDialogueMatches(rule,next,speaker,victim){
  const when=rule.when;
  return (!when.victimCommanders.length||when.victimCommanders.includes(victim.commanderDefinitionId))
    &&(!when.victimCategories.length||when.victimCategories.some(type=>(victim.types||[victim.category]).includes(type)))
    &&(when.victimHasCommander==null||when.victimHasCommander===!!victim.commanderId)
    &&(!when.scenarios.length||when.scenarios.includes(next.scenario))
    &&next.round>=when.minRound&&next.round<=when.maxRound
    &&speaker.health*100<=speaker.maxHealth*when.killerHealthPercentAtMost;
}
function queueBattleDialogue(speaker,text){
  const name=speaker.commanderImage;
  battleDialogues.push({text,left:true,portrait:name+'.png',name:manifest.strings[name]||manifest.strings['name_'+name]||name});
}
function presentBattleDialogue(){
  // Shouts reuse the panel but have no pending dialogue in the backend.
  if(!state.dialogue&&battleDialogues.length){
    const talk=battleDialogues[0];
    state={...state,dialogue:talk.text,dialoguePresentation:talk,localBattleDialogue:true};
  }
}
function fastSkipping(){return aiRunning&&skipAi;}
function movementStepMs(){return aiRunning&&skipAi?65:255/Math.sqrt(settings.speed);}
function clearAiPresentation(){
  motions.clear();arrivals.clear();deaths.clear();combatMotions.clear();battlefield.resetMotions();effects?.clear();damageNumbers?.clear();finishPresentation?.();
}
function followingAi(){return aiRunning&&settings.followAi&&!fastSkipping()&&aiFocus&&!state?.factions.find(f=>f.id===state.activeFaction)?.human;}
function focusAiAction(next){
  if(!aiRunning||!settings.followAi||fastSkipping()||next.factions.find(f=>f.id===next.activeFaction)?.human){aiFocus=null;return;}
  const moves=next.combat?.movements?.length?next.combat.movements:next.movements||[];
  const move=moves.find(m=>!m.instant&&m.path.length>1),id=move?.unit||next.combat?.attacker||next.recruited?.[0];
  const unit=state.units.find(u=>u.id===id)||next.units.find(u=>u.id===id);
  if(unit){aiFocus={unit:id,cell:move?.path[0]??unit.cell};updateAiCamera(performance.now());}
}
function updateAiCamera(time){
  if(!followingAi())return;
  const motion=motions.get(aiFocus.unit),unit=state.units.find(u=>u.id===aiFocus.unit);
  const p=motion?Ew4Battlefield.pose(motion,state.width,time):point(unit?.cell??aiFocus.cell);
  view.x=p.x;view.y=p.y;clampView();
}
function presentationDelay(duration){
  requestRender();return new Promise(resolve=>{
    let timer=setTimeout(checkTime,duration);
    function checkTime(){
      const remaining=appVisible&&!document.hidden?Math.max(0,...[...motions.values()].map(m=>m.started+(m.path.length-1)*m.stepMs-performance.now())):0;
      if(remaining>1){timer=setTimeout(checkTime,remaining);return;}done();
    }
    function done(){clearTimeout(timer);presentationWaiters.delete(done);if(!presentationWaiters.size)finishPresentation=null;requestRender();resolve();}
    presentationWaiters.add(done);finishPresentation=()=>{for(const finish of [...presentationWaiters])finish();};
  });
}
function beginDeath(id){if(!deaths.has(id))deaths.set(id,{started:performance.now(),duration:500/Math.sqrt(settings.speed)});}
function playMovementSound(move){const unit=state.units.find(u=>u.id===move.unit);if(unit)effects?.moveSound(visualProfile(unit),unit.category,state.cells[move.path.at(-1)]?.sea);}
function playOccupationSound(next,moves){
  for(const move of moves)if(!move.instant&&move.path.length>1){const cell=move.path.at(-1),site=next.cells[cell];
    if(site.buildingKind&&site.buildingKind!=='farmland'&&next.notices?.some(n=>n.kind==='cell.owner_changed'&&Number(n.subject)===cell))effects?.sound('sfx_occupy.wav');}
}
async function playMovements(moves){
  const started=performance.now(),stepMs=movementStepMs();
  for(const move of moves)if(!move.instant&&move.path.length>1){combatMotions.delete(move.unit);motions.set(move.unit,{path:move.path,started,stepMs,pending:true});playMovementSound(move);}
  await presentationDelay(Math.max(0,...moves.filter(m=>!m.instant).map(m=>(m.path.length-1)*stepMs)));motions.clear();
}
async function playCombat(combat,destroyed=new Set(),measurement=null){
  selection=undefined;$('selection').hidden=true;requestRender();
  // The backend has already resolved both hits. Animation timing cannot change the outcome.
  const pairs=[[combat.attacker,combat.defender,combat.damage,combat.critical,combat.attackLayer]];
  if(combat.counterattack)pairs.push([combat.defender,combat.attacker,combat.counterDamage,combat.counterCritical,combat.counterLayer]);
  if(aiRunning&&skipAi)return;
  const speed=Math.sqrt(settings.speed),plans=[];
  for(const [id,targetId,damage,critical,layer] of pairs){
    const unit=state.units.find(u=>u.id===id),target=state.units.find(u=>u.id===targetId);
    if(!unit||!target)continue;
    const base=visualProfile(unit),parts=effects.parts(base,state.cells[unit.cell].sea);
    const part=parts.find(p=>p.partLayer===layer)||parts.find(p=>p.partLayer==null);if(!part)continue;
    const profile=effects.attackProfile(part,layer),lib=libraries.get(profile?.library);if(!lib)continue;
    const facing=Ew4Battlefield.attackFacing(state,unit,target);
    const plan=effects.attackPlan(profile,lib,unit.category,facing,speed,target.category);if(!plan.duration)continue;
    plans.push({id,targetId,damage,critical,unit,target,profile,facing,...plan});
  }
  // Source windups differ (artillery 1.7s, fortress 0s). Align the actual
  // salvo and hit timing. Body clips continue independently without extra input waits.
  const firstShot=Math.max(0,...plans.map(p=>p.firstShot));
  for(const plan of plans)plan.delay=firstShot-plan.firstShot;
  const impactAt=Math.max(0,...plans.map(p=>p.delay+p.hitAt));
  const started=performance.now();
  if(combat.offensiveProc){const unit=state.units.find(u=>u.id===combat.attacker);if(unit){const p=unitPoint(unit);effects?.timeline('assaultart',p.x,p.y,{speed,started});}}
  await Promise.all(plans.map(async plan=>{
    const {id,targetId,damage,critical,unit,target,profile,facing,timeline,segments,delay}=plan;
    facings.set(id,facing);
    const origin=unitPoint(unit),p={x:origin.x+(profile.partX||0),y:origin.y+(profile.partY||0)},q=unitPoint(target);
    effects?.timeline(timeline,p.x+facing*profile.x,p.y+profile.y,{speed,scale:profile.scale,started:started+delay});
    combatMotions.set(id,{started,delay,speed,segments,profile,part:profile.part});
    if(measurement&&id===combat.attacker){
      measurement.windupMs=plan.firstShot+delay;
      measurement.impactDelayMs=impactAt;
      measurement.counterattack=!!combat.counterattack;
      Object.defineProperty(measurement,'shotTime',{value:started+delay+plan.firstShot});
      movementDiagnostics.mark(measurement,'attackQueued');
    }
    if(profile.aircraftFire==='gun')effects?.effect('effect_gunfire.xml',origin.x+facing*28,origin.y-20,{speed,scale:.5,started:started+delay+100/speed});
    await presentationDelay(Math.max(0,started+impactAt-performance.now()));
    if(!(aiRunning&&skipAi)){
      damageNumbers?.add(damage,critical,q.x,q.y,speed);
      if(id===combat.attacker&&combat.defensiveProc)effects?.timeline('defenseart',q.x,q.y,{speed});
      if(measurement&&id===combat.attacker)movementDiagnostics.mark(measurement,'damageQueued');
      if(destroyed.has(targetId))beginDeath(targetId);
      playImpact(profile,target,damage,facing,speed);
      if(id===combat.attacker&&combat.splashTarget){const splash=state.units.find(u=>u.id===combat.splashTarget);if(splash){const hit=unitPoint(splash);damageNumbers?.add(combat.splashDamage,false,hit.x,hit.y,speed);playImpact(profile,splash,combat.splashDamage,facing,speed);if(destroyed.has(splash.id))beginDeath(splash.id);}}
    }
    // Commit the resolved hit now; reload/finish clips retire in the renderer
    // while the player can command the next unit.
  }));
}
function playImpact(profile,target,damage,facing,speed){
  if(damage<=0)return;
  const p=unitPoint(target),rocket=profile.kind==='Rocket';
  effects?.timeline(profile.aircraftFire==='bomb'?'strike2':rocket?'rocketstrike':Ew4Effects.impact(profile.stats.weapon,target.category,damage,state.cells[target.cell].sea&&!(state.unitLayers&&target.layer==='air'),facing),p.x+(rocket?30*facing:0),p.y,{speed});
}
async function start(scenario, country, localPlayers) {
  if(busy)return;
  cancelBattlePreload();
  busy = true; $('countries').querySelectorAll('button').forEach(b => b.disabled = true);
  try {
    const scenarioMode=catalog.scenarios.find(s=>s.id===scenario)?.mode;
    if(localPlayers===undefined&&settings.localMultiplayer&&[1,2].includes(scenarioMode)){
      localPlayers=await localMultiplayerUi.choose(scenario,country);
      if(localPlayers===null)return;
    }else if(Array.isArray(localPlayers)&&[1,2].includes(scenarioMode)){
      const available=new Set((await rpc('local-players',{scenario,country})).map(f=>f.id));
      localPlayers=localPlayers.filter(id=>available.has(id));
    }
    performanceLog.beginEntry(scenario);
    try{
      await withLoading(async()=>{
        tutorial=null;stageIntroOpen=false;stageIntroPending=false;
        const next=await performanceLog.stage('backend',()=>rpc('start', {scenario, country,localPlayers}));
        await installState(next, true);
        showStageIntro();await beginTutorial();
      });
      performanceLog.endEntry('ready');
    }catch(error){performanceLog.endEntry('error');throw error;}
  }
  finally { busy = false; $('countries').querySelectorAll('button').forEach(b => b.disabled = false); if(state)refreshHud(); }
}
async function withLoading(action){
  const started=performance.now(),tips=Object.entries(manifest.strings).filter(([key])=>/^text_tips_\d+$/.test(key));
  const tip=tips[Math.floor(Math.random()*tips.length)]?.[1]||'';
  $('loading-tip').replaceChildren(originalTextRenderer.element(tip,'font_text_2_cn_hd','#ebe6e1',527));
  $('loading-word').replaceChildren(originalTextRenderer.element('LOADING...','font_char_3_hd','#ebe6e1'));
  $('loading-screen').hidden=false;
  try{
    await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)));await action();
    await new Promise(resolve=>setTimeout(resolve,Math.max(0,700-(performance.now()-started))));
    // Finish the loaded battlefield before an immediately opened modal can freeze it.
    if(state&&!$('play').hidden)await performanceLog.stage('firstFrame',async()=>{suspendRendering();render(performance.now(),true);});
  }
  finally{$('loading-screen').hidden=true;}
}
function flagSource(faction){
  return faction.flagImage?'/content/extensions/'+faction.flagImage.slice('rewrite/'.length).split('/').map(encodeURIComponent).join('/')
    :'/content/ui/image_flag_hd/'+faction.flag+'1.png';
}
function refreshAiProgress(){
  const active=state.factions.find(f=>f.id===(state.processingFaction||state.activeFaction));
  $('ai-action').hidden=active.human||state.phase==='Finished'||!!state.dialogue;
  const flag=$('ai-flag'),source=flagSource(active);
  if(flag.getAttribute('src')!==source)flag.src=source;
  flag.alt=flag.title=active.name;
}
async function presentAiProgress(){
  if(document.hidden||!appVisible)return;
  // Give short AI turns a paint opportunity without waiting for battlefield animation.
  await new Promise(resolve=>{
    const timeout=setTimeout(resolve,100);
    const paint=()=>requestAnimationFrame(()=>requestAnimationFrame(()=>{clearTimeout(timeout);resolve();}));
    const flag=$('ai-flag');
    if(flag.complete)paint();else flag.decode().catch(()=>{}).then(paint);
  });
}
function updateHudText(host,value,font,color,size) {
  const text=String(value);
  if(host.ew4HudText===text&&host.ew4HudRenderer===originalTextRenderer&&host.ew4HudSize===size)return false;
  host.replaceChildren(originalTextRenderer.element(text,font,color,undefined,undefined,size?{size}:undefined));
  host.ew4HudText=text;host.ew4HudRenderer=originalTextRenderer;host.ew4HudSize=size;
  return true;
}
function refreshDialogue(){
  const host=$('dialogue'),talk=state?.dialoguePresentation;
  if(!state?.dialogue||state.scenarioPopup||state.story||stageIntroOpen){
    host.hidden=true;dialoguePresentationKey=null;dialoguePresentationTask=null;return;
  }
  const key=JSON.stringify([state.dialogue,talk?.name,talk?.portrait,talk?.left]);
  if(dialoguePresentationKey===key)return;
  dialoguePresentationKey=key;host.hidden=true;
  const text=state.dialogue,name=talk?.name||'',portrait=talk?.portrait?menus.portrait(talk.portrait):document.createElement('img');
  portrait.id='dialogue-portrait';portrait.alt=name;portrait.hidden=!talk?.portrait;
  // Keep a cold portrait and newly requested font subsets out of the visible panel.
  const ready=Promise.all([Ew4OriginalUI.prepareText(text+name),talk?.portrait?portrait.decode().catch(()=>{portrait.hidden=true;}):null]);
  const task=ready.then(()=>{
    if(dialoguePresentationTask!==task||dialoguePresentationKey!==key)return;
    $('dialogue-ok').classList.toggle('speaker-right',talk?.left===false);
    $('dialogue-text').replaceChildren(originalTextRenderer.element(text,'font_text_1_cn_hd','#404040',216));
    $('dialogue-speaker').replaceChildren(originalTextRenderer.element(name,'font_text_2_cn_hd','#646464',216,'center'));
    $('dialogue-portrait').replaceWith(portrait);$('dialogue-text').scrollTop=0;
    host.hidden=false;requestRender();
  });
  dialoguePresentationTask=task;
}
function refreshResources() {
  const player=state.factions.find(f=>f.id===state.playerFaction);
  for (const {key,label,row,value} of resourceHud) {
    if(updateHudText(value,player.resources[key],'font_char_2_hd','#ffffff'))row.setAttribute('aria-label',label+' '+player.resources[key]);
  }
  const food=resourceHud.find(r=>r.key==='food').row,enabled=!!state.foodEconomy;
  food.classList.toggle('food-economy-enabled',enabled);
  food.onclick=enabled?openFoodEconomy:null;
  if(enabled){food.setAttribute('role','button');food.tabIndex=0;food.title='粮食收支';food.onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();openFoodEconomy();}};}
  else{food.removeAttribute('role');food.removeAttribute('tabindex');food.removeAttribute('title');food.onkeydown=null;}
}
function openFoodEconomy(){
  const info=state?.foodEconomy;if(!info||busy)return;
  const host=detailWindow('粮食收支',320,330),table=document.createElement('table');table.className='food-economy-table';
  for(const [label,value] of [['势力基础',info.base],['城镇征粮',info.settlements],['农田产出',info.farmland],
    ...(info.other?[['其他产出',info.other]]:[]),...(info.reduction?[['超限减产',-info.reduction]]:[]),
    ['每回合收入',info.total],['军队消耗',-info.consumption],['净结余',info.net]]){
    const row=table.insertRow();row.insertCell().textContent=label;row.insertCell().textContent=String(value);
  }
  host.append(table);
}
function refreshHud() {
  aiControl.sync();
  autoBattle.sync();
  if(!$('pause').hidden||state?.dialogue||state?.scenarioPopup)mapViews.close();
  const active = state.factions.find(f => f.id === state.activeFaction);
  const player = state.factions.find(f => f.id === state.playerFaction);
  updateHudText($('turn'),'回合  ' + state.round,'font_text_2_cn_hd','#404040',$('pause').classList.contains('pause-objectives-active')?20:undefined);
  const flag=$('player-flag'),source=flagSource(player);
  if(flag.getAttribute('src')!==source)flag.src=source;
  if(flag.alt!==player.name)flag.alt=flag.title=player.name;
  refreshResources();
  const capacity=$('army-capacity'),count=player.unitCount??state.units.filter(u=>u.owner===player.id).length,limit=player.unitLimit;
  const capacityStatus=limit==null?'normal':count>limit?'over':count===limit?'full':'normal';
  const capacityText=count+'/'+(limit??'--'),capacityValue=$('army-capacity-value');
  if(capacity.dataset.status!==capacityStatus){capacity.dataset.status=capacityStatus;capacityValue.ew4HudText=null;}
  updateHudText(capacityValue,capacityText,'font_char_2_hd',capacityStatus==='over'?'#ff5b50':capacityStatus==='full'?'#f5cf70':'#ffffff');
  const roundValue=$('army-capacity-round');
  updateHudText(roundValue,state.round,'font_char_2_hd','#ffffff');
  for(const value of [capacityValue,roundValue]){
    const glyphs=value.firstElementChild;
    if(glyphs){glyphs.style.transform='';const width=glyphs.getBoundingClientRect().width,available=value.getBoundingClientRect().width;
      if(width>available)glyphs.style.transform='scale('+available/width+')';}
  }
  capacity.title=capacity.ariaLabel=player.name+'部队 '+capacityText+(capacityStatus==='over'?'，超过上限，资源产出减半，粮食消耗翻倍':capacityStatus==='full'?'，已达上限':'')+'，回合 '+state.round;
  placeArmyCapacityHud();
  $('end-turn').hidden = !active.human;
  $('end-turn').disabled = busy || !!state.playerAi?.endingTurn || !active.human || state.phase !== 'Active' || !!state.dialogue;
  $('undo-move').hidden = !active.human;
  refreshSelectionControls();
  $('next-unit').hidden = !active.human;
  const unitCount=$('next-unit-count');
  const remainingUnits=state.navigationPending?Number(unitCount.dataset.count||0):Ew4UnitNavigation.groups(state).reduce((sum,units)=>sum+units.length,0);
  $('next-unit').disabled = busy || findingUnit || (!state.navigationPending&&!remainingUnits);
  unitCount.hidden=!!state.navigationPending&&!busy;
  if(unitCount.dataset.count!==String(remainingUnits)){
    unitCount.dataset.count=String(remainingUnits);
    unitCount.replaceChildren(originalTextRenderer.element(remainingUnits,'font_char_2_hd','#ffffff',14,'right',{size:remainingUnits<100?8:remainingUnits<1000?6:4.5,singleLine:true}));
  }
  const navigationLabel=unitCount.hidden?'寻找可行动部队':'寻找可行动部队（剩余 '+remainingUnits+'）';
  if($('next-unit').title!==navigationLabel)$('next-unit').title=$('next-unit').ariaLabel=navigationLabel;
  $('skip-ai').hidden = active.human || state.phase === 'Finished' || !!state.dialogue || !!state.scenarioPopup || settings.autoTurnFast;
  $('skip-ai').disabled = skipAi;
  diplomacyUi.sync();
  refreshAiProgress();
  refreshDialogue();
  refreshOrderReaction();
  if(stageIntroPending&&!state.story)showStageIntro();
  storyPlayer.sync(state.story,stageIntroOpen,busy).catch(error=>notice(error.message));
  $('scenario-event').hidden = !state.scenarioPopup || stageIntroOpen;
  if(state.scenarioPopup){
    const popup=state.scenarioPopup;
    const content=$('scenario-event-content'), choices=$('scenario-event-choices'), event=$('scenario-event');
    const sameEvent=event.dataset.event===popup.id;
    const contentScroll=sameEvent?content.scrollTop:0, choicesScroll=sameEvent?choices.scrollTop:0;
    event.dataset.event=popup.id;
    content.classList.toggle('image-only',!!popup.image&&!popup.text);
    $('scenario-event-title').textContent=popup.title;
    const picture=$('scenario-event-image');
    picture.hidden=!popup.image;
    if(popup.image){
      const source='/content/extensions/'+popup.image.slice('rewrite/'.length).split('/').map(encodeURIComponent).join('/');
      if(picture.getAttribute('src')!==source)picture.src=source;
      picture.alt=popup.imageAlt||popup.title;
    }else picture.removeAttribute('src');
    const eventText=$('scenario-event-text');
    const proseWidth=Math.max(40,eventText.clientWidth||300);
    if(eventText.ew4Text!==popup.text||eventText.ew4Width!==proseWidth){
      eventText.replaceChildren(originalTextRenderer.prose(popup.text,'font_text_1_cn_hd','#404040',proseWidth));
      eventText.ew4Text=popup.text;eventText.ew4Width=proseWidth;
    }
    $('scenario-event-text').hidden=!popup.text;
    choices.replaceChildren();
    for(const choice of popup.choices){
      const b=button(choice.text,()=>act('event_choice',{offer:popup.id,target:choice.id}),$('scenario-event-choices'));
      b.dataset.choice=choice.id;b.disabled=busy||!choice.available;
    }
    content.scrollTop=contentScroll;choices.scrollTop=choicesScroll;
  }else delete $('scenario-event').dataset.event;
  $('status').textContent = state.phase === 'Finished' ? (state.outcome === 'Victory' ? '胜利' : '本局结束') : '';
  victoryUi.sync(state.localMultiplayer?null:state);
  localMultiplayerUi.sync(state);
}
function refreshSelectionControls(){
  $('undo-move').disabled=busy||!!pendingSelection||$('actions').getAttribute('aria-busy')==='true'||!selected||!selection?.undo;
}
let orderReactionRevision=-1;
function refreshOrderReaction(){
  if(busy||!state?.orderReaction||orderReactionRevision===state.revision)return;
  orderReactionRevision=state.revision;const reaction=state.orderReaction;
  const body=detailWindow('info_label',300,220,()=>act('order_response',{mode:1}));
  body.append(originalTextRenderer.element(reaction.name,'font_text_2_cn_hd','#404040'),originalTextRenderer.element(reaction.description,'font_text_2_cn_hd','#404040',270));
  button('保留此次机会',()=>act('order_response',{mode:0}),body);
}
async function act(op, extra = {}, touchStarted = null) {
  if (busy || !state || stageIntroOpen || turnUi.open) return;
  const timedTurn=op==='end';
  const turnMeasurement=timedTurn?performanceLog.beginTurn(state,settings):null;
  const measurement=(op==='move'||op==='attack')&&touchStarted!==null?movementDiagnostics.begin(op,touchStarted,movementTestContext()):null;
  try{
  if(state.localBattleDialogue){
    if(op!=='dialogue')return;
    battleDialogues.shift();
    state={...state,dialogue:null,dialoguePresentation:null,localBattleDialogue:false};
    presentBattleDialogue();refreshHud();requestRender();
    await runAi();return;
  }
  closeSingleAction();
  const storyCommand=op.startsWith('story_');let presentationOnly=false;
  if(pendingSelection){pendingSelection=null;selectionRequest++;}
  busy=true;
  const move=op==='move'?{unit:extra.unit??selected?.id,measurement}:null;
  if(measurement){
    const unit=extra.unit??selected?.id;
    Object.defineProperty(measurement,'unit',{value:unit});
    if(op==='attack'){
      measurement.attackerCategory=state.units.find(u=>u.id===unit)?.category;
      measurement.targetCategory=state.units.find(u=>u.id===extra.target)?.category;
    }
  }
  if(move){
    $('end-turn').disabled=true;
    $('next-unit').disabled=true;
    refreshSelectionControls();
    requestRender();
  }else if(storyCommand)storyPlayer.sync(state.story,stageIntroOpen,true);
  else refreshHud();
  try {
    const next = await rpc('action', {op, revision:state.revision, unit:selected?.id, ...extra,
      ...(op==='move'?{deferMoveNavigation:true}:{})},measurement);
    if(op==='recruit'||op==='building'||op==='installation')closeDetail();
    presentationOnly=!!next.presentationOnly;
    if(presentationOnly){state=next;await storyPlayer.sync(state.story,stageIntroOpen,true);}
    else await installState(next,false,move,measurement);
  } finally {
    busy=false;
    if(storyCommand&&presentationOnly)storyPlayer.sync(state.story,stageIntroOpen,false);
    else refreshHud();
    if(measurement)movementDiagnostics.mark(measurement,'commandFinished');
    if(move||measurement){
      requestRender();
    }
  }
  if(presentationOnly)return;
  if(!state?.story&&pendingStoryTutorial){const saved=pendingStoryTutorial;pendingStoryTutorial=null;await beginTutorial(saved.checkpoint);}
  if (op === 'end' || op === 'dialogue' || op === 'order_response' || op === 'event_choice' || op.startsWith('story_') || op === 'player_ai_start'&&state?.playerAi?.autoBattle) await runAi();
  }catch(error){if(turnMeasurement)turnMeasurement.failed=true;if(measurement)movementDiagnostics.finish(measurement,'error');throw error;}
  finally{
    if(timedTurn){
      requestRender();
      if(!document.hidden)await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)));
      const status=turnMeasurement.failed?'error':document.hidden||turnMeasurement.interrupted?'interrupted':state?.phase==='Finished'?'finished':state&&!busy&&$('pause').hidden&&!state.dialogue&&!state.scenarioPopup&&state.factions.find(f=>f.id===state.activeFaction)?.human?'returned':'interrupted';
      turnMeasurement.endContext={round:state?.round,activeFaction:state?.activeFaction,playerFaction:state?.playerFaction,phase:state?.phase,
        dialogue:!!state?.dialogue,event:state?.scenarioPopup?.id,story:state?.story?.id,storyNode:state?.story?.node,
        pause:!$('pause').hidden,turnSummary:turnUi.open,background:document.hidden,busy,aiRunning};
      performanceLog.endTurn(status,turnMeasurement);
    }
  }
}
function runAi() {
  if(aiTask)return aiTask;
  if(sessionTransition||aiControl.mode||autoBattle.opened||diplomacyUi.opened||turnUi.open||!$('pause').hidden)return Promise.resolve();
  aiTask=runAiLoop().finally(()=>{aiTask=null;});
  return aiTask;
}
async function stopAi(){
  if(!aiTask)return;
  aiStopRequested=true;skipAi=true;clearAiPresentation();
  // Join the in-flight command before replacing its session or using its revision to leave.
  await aiTask;
}
async function runAiLoop() {
  if (aiRunning) return;
  aiStopRequested=false;
  aiRunning = true; skipAi = settings.autoTurnFast;
  if(skipAi){clearAiPresentation();aiFocus=null;}
  let progressOnly=false;
  try {
    busy=true;refreshHud();
    while (aiCanContinue(state)&&$('pause').hidden&&!diplomacyUi.opened&&!aiStopRequested) {
      if(fastSkipping()){
        const batch=await rpc('action',{op:'ai_batch',revision:state.revision,compact:true});
        if(batch.baseRevision!==state.revision)throw Error('回合状态不同步');
        if(batch.progressOnly){
          const processingFaction=batch.processingFaction||batch.activeFaction;
          const handoff=processingFaction!==(state.processingFaction||state.activeFaction);
          state={...state,revision:batch.revision,activeFaction:batch.activeFaction,processingFaction};progressOnly=true;
          if(handoff)refreshAiProgress();
          if(batch.pollAfterMs)await new Promise(resolve=>setTimeout(resolve,batch.pollAfterMs));
          continue;
        }
        const next=batch.state;
        if(!next.cells){next.cells=state.cells.slice();for(const update of next.cellUpdates)next.cells[update.cell]=update.value;}
        delete next.cellUpdates;
        progressOnly=false;
        if(batch.error||!aiCanContinue(next))await installState(next);
        else {
          const handoff=next.activeFaction!==state.activeFaction;
          state=next;refreshAiProgress();
          if(handoff)await presentAiProgress();
        }
        if(batch.error)throw Error(failure(batch.error.code,batch.error.message));
      }else {
        if(progressOnly){await installState(await rpc('action',{op:'state'}));progressOnly=false;}
        await installState(await rpc('action', {op:'ai', revision:state.revision}));
      }
      if(!skipAi&&$('pause').hidden)await new Promise(resolve => setTimeout(resolve, 180/settings.speed));
    }
  } catch (error) {
    if(performanceLog.turn)performanceLog.turn.failed=true;
    try{await installState(await rpc('action',{op:'state'}));progressOnly=false;}catch(_){}
    notice(error.message);
  }
  finally {
    try{if(progressOnly)await installState(await rpc('action',{op:'state'}));}
    finally{busy = false; aiRunning = false; skipAi = false; aiStopRequested=false; aiFocus=null; if(state)refreshHud();requestRender();}
  }
}
function aiCanContinue(next){return !aiControl.mode&&!autoBattle.opened&&!diplomacyUi.opened&&!stageIntroOpen&&next&&!turnUi.hasNewTurn(next)&&!next.dialogue&&!next.orderReaction&&!next.scenarioPopup&&next.phase!=='Finished'&&
  (!next.factions.find(f=>f.id===next.activeFaction).human||next.activeFaction===next.playerFaction&&
    (next.playerAi?.autoBattle||next.playerAi?.enabled&&next.playerAi.endingTurn));}
function refreshTerrainInfo(site){
  const host=$('terrain-info'),rows=Ew4Battlefield.terrainRows(site),key=JSON.stringify(rows);
  host.hidden=!rows.length;
  if(host.ew4TerrainKey===key&&host.ew4TerrainRenderer===originalTextRenderer)return;
  const income=rows.filter(row=>!row.defense),defense=rows.filter(row=>row.defense),columns=[];
  host.classList.toggle('with-defense',defense.length>0&&income.length>0);
  for(const group of [income,defense]){
    if(!group.length)continue;
    const column=document.createElement('div');column.className='terrain-column';
    for(const row of group){
      const entry=document.createElement('div');entry.className='terrain-row';
      if(row.icon)entry.append(uiImage(row.icon,18));
      if(row.geography){const label=document.createElement('span');label.textContent=row.text;entry.append(label);}
      else entry.append(originalTextRenderer.element(row.text,'font_char_2_hd','#eeeeee'));
      column.append(entry);
    }
    columns.push(column);
  }
  host.replaceChildren(...columns);host.ew4TerrainKey=key;host.ew4TerrainRenderer=originalTextRenderer;
}
async function latestSelection(args,request,measurement=null){
  // Keep one query in flight. Stale taps must not queue behind the backend
  // lock and delay the newest location by several complete queries.
  while(selectionFlight){try{await selectionFlight;}catch(_){}if(request!==selectionRequest)return null;}
  if(request!==selectionRequest)return null;
  const flight=rpc('action',args,measurement);selectionFlight=flight;
  try{return await flight;}finally{if(selectionFlight===flight)selectionFlight=null;}
}
function resetSelectionActions(){
  const actions=$('actions');
  if(actions.childElementCount)actions.ew4ActionScroll=actions.scrollLeft;
  actions.removeAttribute('aria-busy');actions.replaceChildren();actions.hidden=true;
}
function pendingSelectionActions(cell,source){
  resetSelectionActions();
  $('selection').hidden=false;refreshTerrainInfo(source.cells[cell]);
  // Keep stale controls unavailable without exposing query/loading text in battle.
  const actions=$('actions');actions.setAttribute('aria-busy','true');
}
async function selectCell(cell,restore=false,selectOnly=false,unitId=null,publishAfter=null,touchStarted=null) {
  if(aiControl.mode||state?.playerAi?.endingTurn)return;
  if ((!restore&&busy) || !state || cell < 0 || cell >= state.cells.length || !state.cells[cell].active) return;
  closeSingleAction();
  if(!restore&&tutorial?.wait?.name==='wait area'&&Number(tutorial.wait.id)!==cell)return;
  const occupants=state.units.filter(u=>u.cell===cell).sort((a,b)=>Number(a.layer==='air')-Number(b.layer==='air'));
  const same=!restore&&!selectOnly&&!pendingSelection&&selection?.cell===cell;
  const nextIndex=occupants.findIndex(u=>u.id===selected?.id)+1;
  const buildingSlot=!!state.unitLayers&&!!(state.cells[cell].buildingKind||state.cells[cell].facility);
  const cycle=!!state.unitLayers&&same&&(!unitId||unitId===selected?.id);
  const groundOnly=restore&&!!selection?.groundOnly||cycle&&buildingSlot&&!!selected&&nextIndex===occupants.length;
  if(same&&(!state.unitLayers||cycle&&(selection.groundOnly||nextIndex>=occupants.length&&!groundOnly))){
    selectionRequest++;selected=undefined;selection=undefined;$('selection').hidden=true;
    resetSelectionActions();
    refreshSelectionControls();requestRender();await tutorial?.notify({type:'area',cell});return;
  }
  const preferred=unitId||(cycle?occupants[nextIndex]?.id:restore&&selected?.cell===cell?selected.id:null);
  const target = groundOnly?undefined:(cycle?occupants[nextIndex]:occupants.find(u=>u.id===preferred)||(state.unitLayers?occupants.find(u=>u.layer!=='air'):null)||occupants[0]);
  if (!restore && !selectOnly && !same && !pendingSelection && selected && selection && state.activeFaction === state.playerFaction && !state.dialogue) {
    const attackChoices=state.unitLayers?occupants.filter(u=>selection.targetUnits?.includes(u.id)&&(!unitId||u.id===unitId)):[];
    if(attackChoices.length>1){
      const body=detailWindow('选择目标',260,150);body.className='layer-targets';
      for(const u of attackChoices)button((u.layer==='air'?'空中 · ':'地表 · ')+(visualProfile(u)?.name||u.id),async()=>{
        const confirmed=movementDiagnostics?.session?performance.now():null;
        closeDetail();await act('attack',{target:u.id},confirmed);
      },body);
      return;
    }
    const attackTarget=state.unitLayers?attackChoices[0]:target;
    if (attackTarget && selection.targets?.includes(cell))
      return act('attack', {target:attackTarget.id},touchStarted).then(()=>tutorial?.notify({type:'area',cell}));
    if (!unitId&&(!target||state.unitLayers) && selection.range.includes(cell)) return act('move', {cell},touchStarted).then(()=>tutorial?.notify({type:'area',cell}));
  }
  const source=state,request=++selectionRequest;
  const previousActions={key:$('actions').ew4ActionKey,scroll:$('actions').childElementCount?$('actions').scrollLeft:$('actions').ew4ActionScroll||0};
  if(target&&!restore)effects?.sound('sfx_select.wav');
  const measurement=target&&touchStarted!==null?movementDiagnostics.begin('select',touchStarted,movementTestContext()):null;
  if(!restore){pendingSelection={cell,unit:target,state:source};requestRender();}
  pendingSelectionActions(cell,source);refreshSelectionControls();
  let next;
  try{
    next=await latestSelection({op:'select', cell, ...(state.unitLayers&&target?{unit:target.id}:{}), revision:source.revision},request,measurement);
    if(publishAfter)await publishAfter;
  }catch(error){
    if(measurement)movementDiagnostics.finish(measurement,'error');
    if(request===selectionRequest&&state===source){
      resetSelectionActions();selected=undefined;selection=undefined;$('selection').hidden=true;throw error;
    }
    return;
  }
  finally{if(request===selectionRequest&&pendingSelection){pendingSelection=null;requestRender();}}
  if(request!==selectionRequest||state!==source||aiControl.mode){
    if(request===selectionRequest&&state===source){resetSelectionActions();selected=undefined;selection=undefined;$('selection').hidden=true;}
    if(measurement)movementDiagnostics.finish(measurement,'superseded');return;
  }
  selection=groundOnly?{...next,groundOnly:true,range:[],targets:[],targetUnits:[],deploy:false,items:false,disband:null,skills:[],undo:false,installationOffers:[],buildingOffers:[],actionQuotes:{upgrade:next.actionQuotes?.upgrade}}:next;
  selected = target;if(!restore)selectedAt = performance.now(); const site = state.cells[cell];
  $('selection').hidden = false;
  const own = target?.owner === state.playerFaction;
  resetSelectionActions();
  refreshTerrainInfo(site);
  if(selection.deploy) toolButton('general','任命将领',()=>menus.deployGeneral(target.id,state.revision));
  if(selection.actionQuotes?.upgrade) singleActionButton('buildupgrade','升级建筑','upgrade',selection.actionQuotes.upgrade,{cell});
  if(selection.installationOffers?.length||selection.buildingOffers?.length) toolButton('builddefense','建造',()=>openDefense(cell));
  if(selection.actionQuotes?.train) singleActionButton('training','培训','train',selection.actionQuotes.train);
  if(selection.items) toolButton('items','使用物品',()=>menus.useItems(target.id));
  if(selection.offers.length) toolButton(({city:'city',industry:'factory',stable:'stable',port:'dock',airfield:'city'})[site.buildingKind]||'buildfortress',site.buildingKind==='airfield'?'招募空军':site.buildingKind?'雇佣':'建造要塞',()=>openRecruitment(cell));
  if(selection.actionQuotes?.transport) singleActionButton('buyship','改装运输船','transport',selection.actionQuotes.transport);
  if(selection.tavern)toolButton('bar','酒馆',()=>menus.tavern(cell));
  if(selection.shop)toolButton('shop','商店',()=>menus.shop(cell));
  if(selection.market)toolButton('trade','市场',()=>menus.exchange(cell));
  if(target)toolButton('info','部队信息',()=>openUnitInfo(target));
  if(own&&selection.disband){const b=toolButton('disband','解散部队',()=>confirmDisband(target,selection.disband,b));b.dataset.action='disband';}
  for(const entry of selection.skills||[]){
    const skill=entry.skill,b=button('',()=>{closeSingleAction();mapViews.close();skillTargeting.start(target,entry,b);},$('actions'));
    b.classList.add('active-skill-button');b.disabled=!entry.available;
    b.title=skill.name+(entry.remainingCooldown?' ('+entry.remainingCooldown+')':'');
    b.setAttribute('aria-label',b.title);
    b.append(Ew4SkillUI.icon(skill,23,uiImage,true));
  }
  $('actions').hidden=!$('actions').childElementCount;
  const actions=$('actions'),actionKey=JSON.stringify([state.scenario,state.map,state.playerFaction,groundOnly?'ground':target?'unit':'cell',target?.id??cell,
    [...actions.children].map(b=>[b.dataset.action,b.dataset.tutorialId,b.title])]);
  // Preserve an unchanged selection after combat; a different unit or action
  // list must not inherit its old horizontal scroll position.
  actions.scrollLeft=restore&&actionKey===previousActions.key?previousActions.scroll:0;
  actions.ew4ActionKey=actionKey;actions.ew4ActionScroll=actions.scrollLeft;
  refreshSelectionControls();
  if(measurement?.status==='pending')movementDiagnostics.selectionReady(measurement,selection);
  requestRender();
  if(!restore)await tutorial?.notify({type:'area',cell});
}
function scheduleMovementNavigation(source){
  // Leave the movement frames and the selection request to finish before scanning every unit.
  const refresh=()=>{
    if(state!==source||!source.navigationPending)return;
    if(busy||pendingSelection||selectionFlight||pointers.size||performance.now()<Math.max(navigationInputUntil,cameraInputUntil)||!appVisible||mapInputBlocked()){
      setTimeout(refresh,150);return;
    }
    void refreshMovementNavigation(source).catch(error=>notice(error.message));
  };
  if(window.requestIdleCallback)requestIdleCallback(refresh,{timeout:500});
  else setTimeout(refresh,100);
}
function refreshMovementNavigation(source){
  if(state!==source||!source.navigationPending)return Promise.resolve();
  if(movementNavigationFlight?.source===source)return movementNavigationFlight.promise;
  const promise=rpc('unit-navigation',{revision:source.revision}).then(result=>{
    if(state!==source||result.revision!==source.revision)return;
    const movable=new Set(result.units);
    source.units=source.units.map(unit=>{
      const canNavigateMove=movable.has(unit.id);
      return unit.canNavigateMove===canNavigateMove?unit:{...unit,canNavigateMove};
    });
    source.navigationPending=false;
  }).finally(()=>{
    if(movementNavigationFlight?.promise===promise)movementNavigationFlight=undefined;
    if(state===source)refreshHud();
  });
  movementNavigationFlight={source,promise};
  return promise;
}
async function findNextUnit(){
  if(busy||findingUnit||!state||$('play').hidden||['pause','settings','detail-modal','loading-screen'].some(id=>!$(id).hidden))return;
  const source=state;
  findingUnit=true;busy=true;refreshHud();
  try{
    if(source.navigationPending)await refreshMovementNavigation(source);
    if(state!==source||state.navigationPending)return;
    const unit=unitNavigation.next(state);
    if(!unit)return;
    // Selecting a different friendly cell must never execute the previous unit's move/attack.
    await selectCell(unit.cell,true,true,unit.id);
    selectedAt=performance.now();
    const p=point(unit.cell);view.x=p.x;view.y=p.y;clampView();requestRender();
  }catch(error){unitNavigation.reset();throw error;}
  finally{findingUnit=false;busy=false;refreshHud();}
}
function uiImage(name,width,height=width){
  const atlas=['image_recruit_hd','image_recruit_hd2','image_recruit_hd3','image_ui_hd','image_menu_hd','image_item_hd','image_newgame_hd','princesses_hd','princesses_sketch_hd','commanders1_hd','commanders2_hd','image_ui'].find(a=>manifest.atlases[a]?.[name]);
  const img=document.createElement('img');img.alt='';img.width=width;img.height=height;
  if(atlas){const original='/content/ui/'+atlas+'/'+name;if(atlas==='image_item_hd'){img.dataset.itemTexture=name;img.dataset.originalItemTexture=original;img.src=window.ew4ItemTextures?.url(name)||original;}else{img.dataset.commanderPortrait=name;img.dataset.originalPortrait=original;img.src=window.ew4Portraits?.url(name)||original;}}else console.warn('Missing original UI image',name);return img;
}
function toolButton(icon,title,action){const b=button('',action,$('actions'));b.title=title;b.setAttribute('aria-label',title);
  if(icon==='disband'){const img=new Image(33,33);img.alt='';img.src='/disband.png';b.append(img);}
  else b.append(uiImage('button_'+(icon==='general'?'generals':icon)+'.png',33));
  b.dataset.tutorialId=({general:'btn_general',items:'btn_item',city:'btn_city',factory:'btn_factory',stable:'btn_stable',dock:'btn_dock',buildfortress:'btn_fortress',builddefense:'btn_defense',buyship:'btn_ship',training:'btn_training',buildupgrade:'btn_upgrade',trade:'btn_trading'})[icon]||'';return b;}
let detailReturn,detailRevision=0,stageIntroOpen=false,stageIntroPending=false;
function showStageIntro(){
  if(!state?.stageIntro||state.phase==='Finished')return;
  // A Mod can use the native in-battle dialogue after its opening story.
  // Keep the mission sheet available without automatically covering the speaker.
  if(manifest.campaignPresentation?.[state.scenario]?.autoStageIntro===false){stageIntroPending=false;return;}
  if(state.story){stageIntroPending=true;return;}
  stageIntroPending=false;
  stageIntroOpen=true;
  menus.stageIntro(state.stageIntro,()=>{stageIntroOpen=false;refreshHud();void runAi();});
  refreshHud();
}
function confirmDisband(unit,refund,anchor){openSingleAction('disband','解散部队',{cost:refund,affordable:true,warning:selection.disbandWarning},anchor,{unit:unit.id},true);}
function popupOpen(element,sound='sfx_pop.wav'){if(sound)effects?.sound(sound);element.classList.remove('popup-opening');void element.offsetWidth;element.classList.add('popup-opening');}
function closeDetail(){const back=detailReturn;detailReturn=null;menus.dismissSkillTip();$('detail-modal').hidden=true;if(back)back();}
function acquisitionEffect(body,current){
  if(!effects)return;
  const canvas=document.createElement('canvas');canvas.width=152*2;canvas.height=184*2;
  Object.assign(canvas.style,{position:'absolute',left:'0',top:'-27px',width:'152px',height:'184px',pointerEvents:'none',zIndex:'3'});body.append(canvas);
  const particles=new Ew4Effects.Effects(effects.api,effects.data),draw=canvas.getContext('2d');
  const hd=settings.hd&&effects.data.definitions['effect_getgeneral_hd.xml'];
  particles.effect(hd?'effect_getgeneral_hd.xml':'effect_getgeneral.xml',76,92,{scale:hd ? .5 : 1});
  const frame=time=>{
    if(!current()){particles.dispose();canvas.remove();return;}
    draw.setTransform(2,0,0,2,0,0);draw.clearRect(0,0,152,184);particles.frame(draw,time);
    if(particles.instances.length)requestAnimationFrame(frame);else{particles.dispose();canvas.remove();}
  };
  requestAnimationFrame(frame);
}
function particleEffect(host,current,name){
  if(!effects||!host)return;
  const canvas=document.createElement('canvas'),size=180,ratio=2;
  canvas.className='original-particle-effect';
  canvas.width=canvas.height=size*ratio;
  Object.assign(canvas.style,{position:'absolute',left:'50%',top:'50%',width:size+'px',height:size+'px',transform:'translate(-50%,-50%)',pointerEvents:'none',zIndex:'5'});
  host.append(canvas);
  const particles=new Ew4Effects.Effects(effects.api,effects.data),draw=canvas.getContext('2d');
  const hd=settings.hd&&particles.data.definitions[name.replace('.xml','_hd.xml')],file=hd?name.replace('.xml','_hd.xml'):name;
  particles.effect(file,size/2,size/2,{scale:hd ? .5 : 1});
  const frame=time=>{
    if(!current()||!host.isConnected){particles.dispose();canvas.remove();return;}
    draw.setTransform(ratio,0,0,ratio,0,0);draw.clearRect(0,0,size,size);particles.frame(draw,time);
    if(particles.instances.length)requestAnimationFrame(frame);else{particles.dispose();canvas.remove();}
  };
  requestAnimationFrame(frame);
}
function detailWindow(title,width,height,confirm,onClose,sound='sfx_pop.wav'){
  menus.closeHeadquartersFilter?.(true);
  closeSingleAction();
  const generation=++detailRevision;
  menus.dismissSkillTip();detailReturn=onClose;
  delete $('detail-content').ew4EquipmentKey;
  const dialog=$('detail-modal').firstElementChild;dialog.style.width=width+'px';dialog.style.height=height+'px';
  dialog.classList.remove('native-dialog','country-selection-dialog');
  $('detail-modal').classList.remove('country-selection-modal');
  dialog.style.removeProperty('--ui-scale');
  const titleText=({headquarters_label:'指挥部',tutorial_label:'教程',country_label:'选择国家',recruit_label:'招募',info_label:'信息',defense_label:'防御'})[title]||manifest.strings[title]||title;
  $('detail-title').replaceChildren(labelImage(title,titleText,$('detail-title')));$('detail-content').replaceChildren();$('detail-content').nativeLayout=null;$('detail-content').className='';$('detail-modal').hidden=false;
  $('detail-confirm').dataset.tutorialId='winbtn_ok';$('detail-confirm').hidden=!confirm;$('detail-confirm').onclick=async()=>{try{await confirm();if(generation===detailRevision)$('detail-modal').hidden=true;await tutorialUi($('detail-confirm').dataset.tutorialId);}catch(e){notice(e.message);}};
  $('detail-confirm').disabled=false;
  fitDetailWindow();
  popupOpen(dialog,sound);return $('detail-content');
}
const formationColors=['#646464','#326478','#40803b'];
function tintedUi(name,color,width,height){
  const source=uiImage(name,width,height),result=document.createElement('canvas');result.width=width*2;result.height=height*2;result.style.width=width+'px';result.style.height=height+'px';
  function paint(){const draw=result.getContext('2d');draw.clearRect(0,0,result.width,result.height);draw.globalCompositeOperation='source-over';draw.drawImage(source,0,0,result.width,result.height);draw.globalCompositeOperation='multiply';draw.fillStyle=color;draw.fillRect(0,0,result.width,result.height);draw.globalCompositeOperation='destination-in';draw.drawImage(source,0,0,result.width,result.height);draw.globalCompositeOperation='source-over';}
  if(source.complete&&source.naturalWidth)paint();else source.onload=paint;return result;
}
function unitCard(profile,cost,owner=state?.playerFaction){
  const p=visualProfile({profile,owner})||manifest.profiles[profile];const card=document.createElement('div');card.className='unit-card';
  card.style.setProperty('--formation-color',formationColors[p.grade]||formationColors[0]);
  card.append(uiImage(p.card,72,54));const marker=uiImage(p.cardMarker,19,19);marker.className='card-marker';card.append(marker);
  const strip=document.createElement('span');strip.className='cost-strip';
  const balance=state?.factions.find(f=>f.id===state.playerFaction)?.resources;
  for(const [kind,icon] of [['money','money'],['industry','industry']]){strip.append(uiImage('marker_'+icon+'.png',10));const value=document.createElement('span');value.textContent=cost?.[kind]??0;if(balance&&balance[kind]<(cost?.[kind]??0))value.style.color='#ff3200';strip.append(value);}
  card.append(strip);const frame=tintedUi('build_frame.png',formationColors[p.grade]||formationColors[0],72,65);frame.className='recruit-frame';card.append(frame);return card;
}
function abilityGrid(profile,unit){
  const p=manifest.profiles[profile],s=p.stats,grid=document.createElement('div');grid.className='ability-grid';
  const health=Number(s.strength)===-999?'一次性':unit?.health??s.strength;
  const attack=unit?.attack,attackText=(attack?.minimum??s.minatk)+'-'+(attack?.maximum??s.maxatk);
  for(const [icon,value] of [['attack',attackText],['soldiernumber',catalog.formationCounts?.[profile]??Number(p.grade)+1],['hp',health],['food',s.consumption],['range',s.maxatkrange],['move',unit?.movement??s.movement]]){
    const marker=document.createElement('span');marker.className='ability-icon';marker.append(uiImage('infomarker_'+icon+'.png',21));const number=document.createElement('span');number.textContent=value;number.dataset.ability=icon;if(icon==='move')number.setAttribute('aria-label','行动力 '+value);grid.append(marker,number);
    if(icon==='soldiernumber'){
      number.replaceChildren();number.className='formation-count';number.dataset.count=String(value);number.setAttribute('aria-label',value+'编');
      if(value>3){number.append(tintedUi('infomarker_soldiernumber.png','#404040',14,18),originalTextRenderer.element('\u00d7'+value,'font_char_2_hd','#404040',32,'center',{size:13,singleLine:true,maxHeight:22}));}
      else for(let i=0;i<3;i++){const marker=tintedUi('infomarker_soldiernumber.png','#404040',14,18);marker.dataset.filled=String(i<value);marker.style.opacity=i<value?'1':'.2';number.append(marker);}
    }
  }return grid;
}
function descriptionBox(parent,name,text){const desc=document.createElement('section');desc.className='unit-description';const h=document.createElement('h3');h.textContent=name;const p=document.createElement('p');p.textContent=text;desc.append(h,p);parent.append(desc);}
function unitTypeEntries(unit){
  const typeNames={infantry:'步兵',cavalry:'骑兵',artillery:'炮兵',naval:'舰船',fort:'要塞'};
  return (unit.unitTypes||[]).map(type=>({id:'unit-type.'+type.id,name:(type.primary?'主兵种：':'副兵种：')+(typeNames[type.name]||type.name),description:(type.primary?'主兵种，保留适用的兵种加成。':'副兵种，追加适用的兵种效果。')}));
}
async function openUnitInfo(unit){
  const p=visualProfile(unit),entries=[...unitTypeEntries(unit),...(unit.traits||[]),...(unit.skills||[]),...(unit.statuses||[])];
  const l=menus.native('form_unitinfo');l.body.classList.add('unit-detail');
  // Keep the original 330 x 187 contents intact; reserve a separate band below.
  l.body.parentElement.style.height='255px';
  const card=unitCard(unit.profile,undefined,unit.owner);card.classList.add('info-unit-card');l.fill('group_unit',card);
  card.querySelector('.card-marker').remove();
  for(let i=0;i<=p.grade;i++){const marker=document.createElement('span');marker.className='info-formation-marker';marker.style.left=(i*4)+'px';marker.append(tintedUi('buildmaker.png',formationColors[p.grade]||formationColors[0],19,20),uiImage(p.cardMarker,19,19));card.append(marker);}
  const grid=abilityGrid(unit.profile,unit);grid.classList.add('info-abilities');l.fill('grid_ability',grid);
  l.text('intitle',p.name);l.text('text_desc',(state.unitLayers?'作战层：'+(unit.occupiedLayers?.length>1?'空中＋地表':unit.layer==='air'?'空中':'地表')+'\n':'')+p.description);l.hide('group_info');
  const tags=document.createElement('section');tags.className='unit-effect-region';tags.setAttribute('aria-label','技能与效果');
  const title=document.createElement('div');title.className='unit-effect-title';title.append(originalTextRenderer.element('技能 / 效果','font_text_1_cn_hd','#646464'));tags.append(title);l.body.append(tags);
  const list=document.createElement('div');list.className='unit-skill-list';tags.append(list);
  if(entries.length){
    for(const skill of entries){const row=button('',()=>openSkillDescription(skill,()=>openUnitInfo(state.units.find(u=>u.id===unit.id)||unit)),list);row.className='unit-skill-row';row.title=skill.description;
      row.append(Ew4SkillUI.icon(skill,19,uiImage),originalTextRenderer.element(skill.name,'font_text_2_cn_hd','#404040'));}
    Ew4SkillUI.layout(list,catalog.extensionLayouts?.unit,entries);
  }
  const revision=state.revision;
  const info=await rpc('unit-info',{unit:unit.id,revision});
  if(!l.current()||revision!==state.revision)return;
  card.querySelector('.cost-strip').replaceChildren(...['money','industry'].flatMap(key=>info.cost?[uiImage('marker_'+key+'.png',10),originalTextRenderer.element(info.cost[key],'font_char_2_hd','#ebe6e1')]:[]));
  if(!info.commander){
    const deployment=await rpc('deployment',{unit:unit.id,revision});
    if(!l.current()||revision!==state.revision)return;
    if(deployment.commanders.length){
      l.hide('group_info',false);
      l.action('btn_info','任命将领',async()=>{closeDetail();await menus.deployGeneral(unit.id,revision);});
      const empty=l.get('tcmder');empty.setAttribute('role','button');empty.tabIndex=0;empty.setAttribute('aria-label','任命将领');
      empty.onclick=()=>l.get('btn_info').click();
      empty.onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();empty.click();}};
    }
    return;
  }
  menus.data=await rpc('headquarters');
  if(!l.current()||revision!==state.revision)return;
  const definition=menus.data.definitions.find(d=>d.id===info.commander.definitionId);
  if(!definition)return;
  const portrait=menus.card(definition,info.commander,()=>{});portrait.querySelector('.commander-info').remove();delete portrait.dataset.locked;
  l.fill('tcmder',portrait);l.hide('group_info',false);
  l.action('btn_info','查看'+definition.name+'将领信息',()=>menus.commanderInfo(definition,info.commander,()=>openUnitInfo(state.units.find(u=>u.id===unit.id)||unit)));
}
function openSkillDescription(skill,onClose){
  const body=detailWindow('info_label',300,180);
  const box=document.createElement('div');box.className='skill-action-description';
  box.append(originalTextRenderer.element(skill.name,'font_text_2_cn_hd','#404040'),originalTextRenderer.element(skill.description,'font_text_2_cn_hd','#404040',270));body.append(box);
  detailReturn=onClose||(()=>{if(selected)openUnitInfo(selected);});
}
let pendingAction=null;
function closeSingleAction(){pendingAction=null;$('single-action').hidden=true;}
function singleActionButton(icon,title,op,quote,extra={}){
  const b=toolButton(icon,title,()=>confirmUnitAction(op,title,extra,b));
  b.dataset.action=op;b.dataset.affordable=String(quote.affordable);
}
function confirmUnitAction(op,title,extra={},anchor){
  const quote=selection?.actionQuotes?.[op];
  if(quote)openSingleAction(op,title,quote,anchor,extra);
}
function openSingleAction(op,title,quote,anchor,extra={},refund=false){
  if(busy||!anchor||!selection)return;
  pendingAction={op,title,quote,anchor,extra,refund,revision:state.revision,unit:selected?.id,cell:selection.cell};
  const host=$('single-action'),panel=$('single-action-cost'),confirm=$('single-action-confirm');
  host.dataset.action=op;panel.replaceChildren();
  const funds=state.factions.find(f=>f.id===state.playerFaction).resources;
  const keys=op==='train'?['money','food']:['money','industry'];
  for(const key of ['money','industry','food'])if(quote.cost[key]&&!keys.includes(key))keys.push(key);
  const labels={money:'金币',industry:'工业',food:'粮食'};
  panel.setAttribute('aria-label',(refund?'返还':'费用')+'：'+keys.map(k=>labels[k]+quote.cost[k]).join('，'));
  panel.style.height=(56+Math.max(0,keys.length-2)*21)+'px';
  for(const key of keys){
    const row=document.createElement('div');row.className='action-cost-row';row.dataset.resource=key;row.dataset.value=quote.cost[key];
    const color=refund?'#28733b':funds[key]<quote.cost[key]?'#ff3200':'#404040';
    row.append(uiImage('marker_'+key+'.png',19.5),originalTextRenderer.element((refund?'+':'')+quote.cost[key],'font_text_4',color,50,'center',{singleLine:true}));
    panel.append(row);
  }
  confirm.disabled=!quote.affordable;confirm.title='确认'+title;confirm.setAttribute('aria-label','确认'+title);
  host.hidden=false;positionSingleAction();
}
function positionSingleAction(){
  if(!pendingAction)return;
  const {anchor,revision,cell}=pendingAction;
  if(!anchor.isConnected||revision!==state?.revision||cell!==selection?.cell){closeSingleAction();return;}
  const host=$('single-action'),panel=$('single-action-cost'),parent=$('selection').getBoundingClientRect(),rect=anchor.getBoundingClientRect();
  if(!rect.width){closeSingleAction();return;}
  const scale=rect.width/33,left=Math.max(2,Math.min(rect.left-parent.left,parent.width-rect.width-2,innerWidth-parent.left-rect.width-2));
  host.style.transform='scale('+scale+')';
  host.style.left=left+'px';host.style.top=(rect.top-parent.top)+'px';
  const panelLeft=Math.max(2,Math.min(parent.width-84*scale-2,left-25.5*scale));
  panel.style.left=(panelLeft-left)/scale+'px';
}
async function submitSingleAction(pending){
  if(!pending||busy||!pending.quote.affordable)return;
  if(pending.revision!==state.revision||pending.cell!==selection?.cell||pending.unit!==selected?.id){closeSingleAction();notice('状态已更新，请重新选择');return;}
  try{await act(pending.op,{...pending.extra,unit:pending.unit,revision:pending.revision});await tutorialUi('btn_done');}
  catch(error){notice(error.message);}
}
$('single-action-confirm').onclick=async()=>{
  const pending=pendingAction;
  if(!pending||busy||!pending.quote.affordable)return;
  $('single-action-confirm').disabled=true;
  if(pending.quote.warning){
    const body=detailWindow('解散要塞',300,160,async()=>{
      if($('detail-confirm').disabled)return;
      $('detail-confirm').disabled=true;
      await submitSingleAction(pending);
    });
    body.className='fort-disband-warning';
    body.append(originalTextRenderer.element(pending.quote.warning,'font_text_2_cn_hd','#404040',260,'center'));
    return;
  }
  await submitSingleAction(pending);
};
document.addEventListener('pointerdown',event=>{if(pendingAction&&!$('single-action').contains(event.target))closeSingleAction();},{capture:true});
document.addEventListener('keydown',event=>{
  if(event.key!=='Escape')return;
  if(skillTargeting.close(true)){event.preventDefault();return;}
  if(pendingAction){closeSingleAction();event.preventDefault();}
});
function openRecruitment(cell){
  const offers=selection.offers;let chosen=offers[0];
  if(!chosen)return;
  const groups=new Map();for(const offer of offers){const p=manifest.profiles[offer.profile],key=p.recruitGroup??p.kind??p.unitIndex;if(!groups.has(key))groups.set(key,[]);groups.get(key).push(offer);}
  const body=detailWindow('recruit_label',Math.max(441,groups.size*73+3),185,()=>act('recruit',{cell,offer:chosen.id}));
  const row=document.createElement('div');row.className='recruit-cards';body.append(row);const details=document.createElement('div');details.className='recruit-description';body.append(details);
  function choose(offer,b){chosen=offer;const profile=visualProfile({profile:offer.profile,owner:state.playerFaction}),library=profile?.library;if(library)void loadLibrary(library).catch(()=>{});for(const c of row.children)c.setAttribute('aria-pressed',String(c===b));details.replaceChildren(abilityGrid(offer.profile));descriptionBox(details,profile.name,profile.description);const funds=state.factions.find(f=>f.id===state.playerFaction).resources;$('detail-confirm').disabled=['money','industry','food'].some(key=>(offer.cost[key]||0)>funds[key]);}
  [...groups.values()].forEach((group,index)=>{group.sort((a,b)=>manifest.profiles[a.profile].grade-manifest.profiles[b.profile].grade);let grade=0;
    function render(b,animate){
      const outgoing=animate?b.querySelector('.unit-card'):null;
      b.replaceChildren(unitCard(group[grade].profile,group[grade].cost));
      for(let layer=1;layer<group.length;layer++){const next=manifest.profiles[group[(grade+layer)%group.length].profile];const side=tintedUi('build_side.png',formationColors[next.grade],72-layer*2,3);side.className='formation-layer';side.style.left=layer*2+'px';side.style.top=-layer*3+'px';b.append(side);}
      if(outgoing){
        // Only the old portrait layer lifts off; costs and formation markers update in place.
        outgoing.querySelectorAll('.cost-strip,.card-marker').forEach(n=>n.remove());
        outgoing.classList.add('formation-outgoing');outgoing.setAttribute('aria-hidden','true');b.append(outgoing);
        outgoing.animate([{transform:'translateY(0)',opacity:1},{transform:'translateY(-39px)',opacity:0}],{duration:240,easing:'ease-out'}).finished.then(()=>outgoing.remove());
      }
    }
    const b=button('',()=>{const cycle=chosen===group[grade]&&group.length>1;if(cycle)grade=(grade+1)%group.length;chosen=group[grade];render(b,cycle);choose(chosen,b);},row);
    b.dataset.tutorialId='lbox_unit';b.dataset.tutorialRow=index;b.dataset.recruitKind=manifest.profiles[group[0].profile].kind??String(manifest.profiles[group[0].profile].unitIndex);b.setAttribute('aria-label',visualProfile({profile:group[0].profile,owner:state.playerFaction}).name);render(b,false);});
  while(row.children.length<6){const empty=document.createElement('div');empty.className='empty-recruit-card';row.append(empty);}
  choose(chosen,row.firstElementChild);
}
function openDefense(){
  const offers=[...(selection.installationOffers||[]),...(selection.buildingOffers||[]).map(o=>({...o,building:true}))];if(!offers.length)return;
  let chosen=offers[0];const unit=selected.id,revision=state.revision,cell=selection.cell;
  const body=detailWindow(selection.buildingOffers?.length?'建造':'defense_label',300,185,async()=>{
    if(!chosen.quote.affordable||chosen.available===false||busy)return;
    if(revision!==state.revision||cell!==selection?.cell||unit!==selected?.id)throw new Error('状态已更新，请重新选择');
    await act(chosen.building?'building':'installation',{offer:chosen.id,unit,revision});
  });
  const row=document.createElement('div');row.className='defense-cards'+(selection.buildingOffers?.length?' has-buildings':'');body.append(row);
  function choose(offer,b){
    chosen=offer;for(const c of row.children)c.setAttribute('aria-pressed',String(c===b));
    body.querySelector('.unit-description')?.remove();
    descriptionBox(body,manifest.strings['name_'+offer.name]||offer.name,offer.building&&offer.constructionTurns>0
      ? `施工${offer.constructionTurns}个所属方回合。工兵修筑一次后即可离开；施工完成前不能招募或升级。${offer.unavailableReason||''}`
      : manifest.strings['desc_'+offer.name]||'');
    $('detail-confirm').disabled=!offer.quote.affordable||offer.available===false;
  }
  const funds=state.factions.find(f=>f.id===state.playerFaction).resources;
  for(const [index,offer] of offers.entries()){
    const b=button('',()=>choose(offer,b),row);b.dataset.tutorialId='lbox_defense';b.dataset.tutorialRow=index;b.setAttribute('aria-label',manifest.strings['name_'+offer.name]||offer.name);
    if(offer.building){const preview=document.createElement('canvas');preview.width=188;preview.height=128;preview.style.width='94px';preview.style.height='64px';sprite('buildings',offer.image,94,64,1.5,preview.getContext('2d'));b.append(preview);}
    else b.append(uiImage('build_'+({trench:'moat',fence:'fences',bunker:'bunker'})[offer.kind]+'.png',94,64));
    const strip=document.createElement('span');strip.className='cost-strip';
    for(const key of ['money','industry','food']){
      const value=offer.quote.cost[key]||0;if(key==='food'&&!value)continue;
      const amount=document.createElement('span');amount.textContent=value;amount.dataset.resource=key;
      if(value>funds[key])amount.style.color='#ff3200';
      strip.append(uiImage('marker_'+key+'.png',10),amount);
    }
    b.append(strip);
  }
  choose(chosen,row.firstElementChild);
}
function centerPlayer() {
  const unit = state.units.find(u => u.owner === state.playerFaction);
  const cell = unit?.cell ?? state.cells.findIndex(c => c.owner === state.playerFaction);
  const p = point(Math.max(0, cell)); view.x = p.x; view.y = p.y; view.zoom = Math.min(innerWidth / 568, innerHeight / 320); clampView();
}
function clampView() {
  if (!state || !manifest) return;
  const bounds = mapBounds || manifest.maps[state.map];
  view = Ew4Camera.constrain(view, {w:canvas.clientWidth || innerWidth, h:canvas.clientHeight || innerHeight}, bounds);
}
function point(cell) { return Ew4Battlefield.point(cell,state.width); }
function unitPoint(unit) { return Ew4Battlefield.unitPoint(state,unit); }
function mapPick(x,y){
  if(state?.unitLayers){
    const p=screenToWorld(x,y);
    const grid=cellAt(x,y),center=grid>=0?point(grid):null;
    if(center&&Math.hypot(p.x-center.x,p.y-center.y)<=12)return {cell:grid};
    if(selection&&Math.hypot(p.x-point(selection.cell).x,p.y-point(selection.cell).y)<=12)return {cell:selection.cell};
    for(const id of selection?.targetUnits||[]){const unit=state.units.find(u=>u.id===id);if(!unit)continue;const q=Ew4Battlefield.interactionPoint(state,unit);if(Math.hypot(p.x-q.x,p.y-q.y)<=18)return {cell:unit.cell,unit:id};}
    const unit=Ew4Battlefield.hitAirUnit(state,p,battlefield.visibleUnitMarkers);
    if(unit)return {cell:unit.cell,unit:unit.id};
    if(selected?.layer==='air')for(const cell of selection?.range||[]){if(cell===selected.cell)continue;const q=Ew4Battlefield.movementPoint(state,selected,cell);if(Math.hypot(p.x-q.x,p.y-q.y)<=18)return {cell};}
  }
  return {cell:cellAt(x,y)};
}
function screenToWorld(x, y) { return {x:(x - viewport.w/2)/view.zoom + view.x, y:(y - viewport.h/2)/view.zoom + view.y}; }
function cellAt(x, y) {
  const p = screenToWorld(x, y); const approximateRow = Math.round((p.y+18) / 54); let best = -1, distance = Infinity;
  for (let r = approximateRow - 1; r <= approximateRow + 1; r++) {
    if (r < 0 || r >= state.height) continue;
    const approximateCol = Math.round((p.x - (r%2)*32)/64);
    for (let col = approximateCol - 1; col <= approximateCol + 1; col++) {
      if (col < 0 || col >= state.width) continue;
      const cell = r*state.width + col, q = point(cell), d = (q.x-p.x)**2+(q.y-p.y)**2;
      if (d < distance) { best=cell; distance=d; }
    }
  }
  return best;
}
function hex(x, y) { ctx.beginPath(); for(const [dx,dy] of [[0,-36],[32,-18],[32,18],[0,36],[-32,18],[-32,-18]]) { if(dx===0&&dy===-36)ctx.moveTo(x+dx,y+dy);else ctx.lineTo(x+dx,y+dy); } ctx.closePath(); }
function sprite(atlas, name, x, y, scale=1, draw=ctx) {
  let ratio=1;if(manifest.atlases[atlas+'_hd']?.[name]){atlas+='_hd';ratio=2;}
  const s=manifest.atlases[atlas]?.[name], texture=image('images/'+atlas+'.png');
  ratio=Ew4Battlefield.spritePixelRatio(s,ratio);
  if(s && texture.complete && texture.naturalWidth) draw.drawImage(...Ew4Battlefield.spriteSample(texture,s,ratio,draw,scale),x-s.refx*scale/ratio,y-s.refy*scale/ratio,s.w*scale/ratio,s.h*scale/ratio);
}
const unresolved = new Set();
function animation(lib, item, tick, depth=0, draw=ctx, frameFor=null) {
  if(!item || depth>20)return;
  draw.save();
  if(depth===0){const ratio=lib.pixelRatio||1;draw.scale(1/ratio,1/ratio);}
  if(item.kind) {
    const s=lib.sprites.get(item.name+'.png');
    if(s)draw.drawImage(lib.texture,+s.x,+s.y,+s.w,+s.h,item.pivot[0],item.pivot[1],+s.w,+s.h);
    else if(!unresolved.has(item.name)){unresolved.add(item.name);console.warn('Unresolved original sprite',item.name);}
  } else {
    const frame=frameFor?.(item) ?? Math.floor(tick)%item.duration;
    for(const layer of [...item.layers].reverse()) {
      let entry=layer[0];for(const candidate of layer){if(candidate.key<=frame)entry=candidate;else break;}
      for(const [elementId, childId] of entry.indices) {
        const e=lib.elements[elementId], child=lib.items[childId];if(!child)continue;
        const localTick=e.playback_mode===2?e.start_frame:e.playback_mode===1?Math.min(e.start_frame+frame-entry.key, child.duration-1):e.start_frame+frame-entry.key;
        draw.save();draw.transform(...e.transform);draw.globalAlpha*=e.alpha;animation(lib,child,localTick,depth+1,draw,frameFor);draw.restore();
      }
    }
  }
  draw.restore();
}
function drawStrategicMap(time=performance.now()) {
  if(conquestPicker.enabled){conquestPicker.frame(time);return;}
  const surface=$('strategic-map'), draw=surface.getContext('2d'), lib=libraries.get('strategicmap');
  if(!lib || !chosenScenario)return;
  const definition=manifest.strategic[chosenScenario]||{};
  if(definition.preview){
    const rect=surface.getBoundingClientRect(),ratio=settings.hd?Math.min(devicePixelRatio||1,3):1;
    surface.width=Math.max(1,Math.round(rect.width*ratio));surface.height=Math.max(1,Math.round(rect.height*ratio));
    draw.setTransform(ratio,0,0,ratio,0,0);draw.clearRect(0,0,rect.width,rect.height);
    const preview=image(definition.preview),width=rect.width-158;
    if(preview.complete&&preview.naturalWidth){const scale=Math.min(width/preview.naturalWidth,rect.height/preview.naturalHeight);
      const w=preview.naturalWidth*scale,h=preview.naturalHeight*scale;draw.drawImage(preview,(width-w)/2,(rect.height-h)/2,w,h);}
    return;
  }
  const textureScale=manifest.uiOverrides?.strategic||definition.background?1:.8;
  const logicalWidth=surface.clientWidth,logicalHeight=surface.clientHeight;
  const mapWidth=logicalWidth-158,texture=menuArt.strategicTexture(definition);
  const scale=Math.max(Number(definition.scale||1)*.92,
    manifest.uiOverrides?.strategic||definition.background?0:Math.max(mapWidth/(texture.image.naturalWidth/texture.ratio*textureScale),logicalHeight/((texture.height||texture.image.naturalHeight/texture.ratio)*textureScale)));
  const camera=menuArt.strategicCamera(definition,scale,textureScale,mapWidth,logicalHeight);
  const rect=surface.getBoundingClientRect(),ratio=settings.hd?Math.min(devicePixelRatio||1,3):1;
  const width=Math.max(1,Math.round(rect.width*ratio)),height=Math.max(1,Math.round(rect.height*ratio));
  if(surface.width!==width||surface.height!==height){surface.width=width;surface.height=height;}
  draw.setTransform(surface.width/logicalWidth,0,0,surface.height/logicalHeight,0,0);draw.clearRect(0,0,logicalWidth,logicalHeight);draw.save();
  // Conquest overlays use an 80% backdrop; scenario centers remain in overlay coordinates.
  menuArt.drawStrategic(draw,definition,scale,camera.x,camera.y,textureScale);
  draw.translate(camera.x,camera.y);draw.scale(scale,scale);
  const strategic=lib.byName.get(definition.name||('conquest '+chosenScenario.slice(8)));if(strategic)animation(lib,strategic,menus.strategicTick(lib,time),0,draw);draw.restore();
}
function render(time,forceBattlefield=false) {
  const diagnosticStarted=movementDiagnostics?.session?performance.now():null;
  renderRequest=0;
  if(document.hidden||!appVisible)return;
  if(state?.story&&!stageIntroOpen&&!forceBattlefield)return;
  // Idle flags and selection pulses need fewer redraws on touch devices.
  // Moving/combat scenes follow delivered display frames. A fixed 60 Hz cap on
  // 90 Hz displays alternates 11/22 ms steps for both units and their trails.
  // Animation clocks still use elapsed time, so this does not change speed.
  const touch=(navigator.maxTouchPoints||0)>0||matchMedia('(pointer: coarse)').matches;
  // Waiting for an AI plan does not animate the battlefield. Keep the existing
  // idle cadence until a delivered movement/combat or camera input needs frames.
  const active=pointers.size||time<cameraInputUntil||(conquestPicker.enabled&&conquestPicker.cameraActive)||motions.size||arrivals.size||deaths.size||combatMotions.size||effects?.instances.length||damageNumbers?.instances.length;
  const interval=touch&&!active?1000/30:0;
  if(!forceBattlefield&&!renderDirty&&time-lastRenderTime<interval-.75){renderRequest=requestAnimationFrame(render);return;}
  // Retain the fractional budget: resetting to each accepted RAF timestamp
  // turns 60 Hz into 45 Hz on 90 Hz screens (48 Hz on 144 Hz screens).
  lastRenderTime=interval>0&&Number.isFinite(lastRenderTime)&&!renderDirty&&!forceBattlefield
    ?lastRenderTime+Math.max(1,Math.floor((time-lastRenderTime+.75)/interval))*interval:time;
  renderDirty=false;
  const playVisible=state&&!$('play').hidden;
  const menuVisible=!$('menu').hidden;
  if(playVisible)turnUi.tick();
  const covered=['pause','settings','detail-modal','mod-manager','loading-screen','diplomacy-modal'].some(id=>!$(id).hidden);
  const animated=menuVisible&&(!$('campaign-screen').hidden||!$('countries').hidden)||playVisible&&!covered&&!fastSkipping()&&
    (battlefield.animated||motions.size||arrivals.size||deaths.size||combatMotions.size||effects?.instances.length||damageNumbers?.instances.length||selection);
  if(animated)renderRequest=requestAnimationFrame(render);
  if(manifest&&menuVisible)menus.draw(time);
  positionSingleAction();
  if(tutorial)positionTutorial();
  if(!aiControl.mode&&tutorial?.wait?.name==='wait action'&&!busy&&!aiRunning)tutorial.notify({type:'action'}).catch(e=>notice(e.message));
  if(!$('countries').hidden&&!$('menu').hidden)drawStrategicMap(time);
  if(!playVisible||fastSkipping())return;
  const w=canvas.clientWidth,h=canvas.clientHeight;
  const dpr=Ew4RenderBudget.ratio(w,h,settings.hd);
  // Covered battlefields still need a fresh frame after resize or surface restoration.
  const resized=canvas.width!==Math.round(w*dpr)||canvas.height!==Math.round(h*dpr)||viewport.w!==w||viewport.h!==h||viewport.dpr!==dpr;
  if(covered&&!stageIntroOpen&&!resized&&!forceBattlefield&&!battlefieldNeedsFrame)return;
  if(!ctx){try{ctx=Ew4Pixi.createContext(canvas,()=>{battlefield.invalidateGround();battlefieldNeedsFrame=true;requestRender();});if(canvas!==ctx.canvas){canvas=ctx.canvas;bindMapInput();}}catch(error){notice('绘图初始化失败：'+error.message);suspendRendering();return;}}
  const diagnosticQuads=ctx.stats?.quads??0;
  ctx.diagnosticsEnabled=!!movementDiagnostics?.session;
  if(!ctx.begin(Math.round(w*dpr),Math.round(h*dpr)))return;
  Ew4Battlefield.advanceMotions(motions,time);
  viewport={w,h,dpr};updateAiCamera(time);clampView();ctx.setTransform(dpr,0,0,dpr,0,0);ctx.fillStyle='#688e91';ctx.fillRect(0,0,w,h);
  ctx.translate(w/2,h/2);ctx.scale(view.zoom,view.zoom);ctx.translate(-view.x,-view.y);
  const min=screenToWorld(0,0),max=screenToWorld(w,h);
  const pending=pendingSelection?.state===state&&!aiControl.mode?pendingSelection:null;
  battlefield.frame({draw:ctx,state,map:manifest.maps[state.map],visibleRect:{left:min.x,top:min.y,width:max.x-min.x,height:max.y-min.y},
    zoom:view.zoom,detailScale:Math.max(1,Math.min(w/568,h/320,3)),showGrid,selection:pending?null:selection,pendingSelection:pending,selected,selectedAt,motions,facings,arrivals,arrivalSpeed:Math.sqrt(settings.speed),recruitSpeed:Ew4Battlefield.recruitSpeed(settings.speed,aiRunning),deaths,combatMotions,
    tutorialCell:!aiControl.mode&&tutorial?.wait?.name==='wait area'?Number(tutorial.wait.id):null,aiOverlay:aiControl.overlay()},time);
  effects?.frame(ctx,time,'foreground',battlefield.visibleRect);
  damageNumbers?.frame(ctx,time,battlefield.visibleRect);
  ctx.end();
  sceneResources.endFrame();
  if(diagnosticStarted!==null)movementDiagnostics.renderFrame(time,performance.now()-diagnosticStarted,ctx,battlefield,canvas,diagnosticQuads);
  if(movementDiagnostics?.session&&!covered)movementDiagnostics.frame(selection,motions,time,ctx,canvas,combatMotions);
  battlefieldNeedsFrame=false;
  if(!animated&&battlefield.animated)requestRender();
}
async function tutorialUi(id,row=-1){if(id)await tutorial?.notify({type:'ui',id,row});}
async function beginTutorial(checkpoint){
  if(state?.story){pendingStoryTutorial={checkpoint};return;}
  $('tutorial-talk').hidden=true;$('tutorial-focus').hidden=true;tutorialRect=null;
  const source=manifest.tutorials?.[state.scenario];if(!source){tutorial=null;return;}
  tutorial=new Ew4Tutorial.Runner(source,async command=>{
    const cell=Number(command.id);
    requestRender();
    switch(command.name){
      case 'rand seed':break;
      case 'show text':$('tutorial-text').replaceChildren(originalTextRenderer.element(manifest.strings['desc_tutorials_word_'+command.id]||'','font_text_1_cn_hd','#404040',216));$('tutorial-speaker').replaceChildren(originalTextRenderer.element(manifest.strings.name_Napoleon||'拿破仑','font_text_2_cn_hd','#646464'));$('tutorial-portrait').src=menus.portrait('Napoleon.png').src;$('tutorial-talk').hidden=false;break;
      case 'hide text':$('tutorial-talk').hidden=true;break;
      case 'moveto area':{const p=point(cell);view.x=p.x;view.y=p.y;clampView();break;}
      case 'sel area':await selectCell(cell);break;
      case 'unsel area':selected=undefined;selection=undefined;$('selection').hidden=true;break;
      case 'draw rect':case 'draw ui rect':tutorialRect=command;positionTutorial();break;
      case 'clear rect':tutorialRect=null;$('tutorial-focus').hidden=true;break;
      case 'exit':await showMain();break;
      default:throw Error('Unknown tutorial command '+command.name);
    }
  });
  await tutorial.begin(checkpoint);
}
function positionTutorial(){
  const focus=$('tutorial-focus');
  if(aiControl.mode||!tutorialRect||!state||!$('pause').hidden||!$('settings').hidden||!$('loading-screen').hidden){focus.hidden=true;return;}
  const command=tutorialRect;let rect,target,scale=Number(getComputedStyle(document.documentElement).getPropertyValue('--battle-scale'))||1;
  if(command.name==='draw rect'){
    if($('play').hidden||!$('detail-modal').hidden){focus.hidden=true;return;}
    const p=point(Number(command.id)),bounds=canvas.getBoundingClientRect();
    rect=Ew4Tutorial.frame({left:bounds.left+(p.x-view.x+Number(command.x||0))*view.zoom+viewport.w/2,
      top:bounds.top+(p.y-view.y+Number(command.y||0))*view.zoom+viewport.h/2,
      width:Number(command.w)*view.zoom,height:Number(command.h)*view.zoom},{},scale);
  }else{
    const controls={group_res:'#resources',group_incom:'#terrain-info',btn_next:'#end-turn',btn_undo:'#undo-move',winbtn_close:'#close-detail',winbtn_ok:'#detail-confirm',btn_done:pendingAction?'#single-action-confirm':'#detail-confirm',winbtn_back:'#hq-back',grid_general:'#hq-roster',lbox_unit:'.recruit-cards>button',lbox_defense:'.defense-cards>button'};
    const selector=controls[command.string]||'[data-tutorial-id="'+command.string+'"]';
    let candidates=[...document.querySelectorAll(selector)].filter(e=>e.getClientRects().length);
    const rowTarget=command.row===undefined?null:candidates.find(e=>e.dataset.tutorialRow===String(command.row));
    // Native lists expose their container ID; tutorial rows refer to its items.
    if(candidates.length===1&&command.row!==undefined&&(candidates[0].classList.contains('native-list')||command.string==='grid_general'))
      candidates=[...candidates[0].children];
    target=rowTarget||candidates[command.row===undefined?0:Number(command.row)];
    if(target&&target.getClientRects().length){
      const bounds=target.getBoundingClientRect();scale=target.offsetWidth?bounds.width/target.offsetWidth:scale;
      rect=Ew4Tutorial.frame(bounds,command,scale);
    }
  }
  focus.hidden=!rect;if(!rect)return;
  const hand=Ew4Tutorial.pointer(rect,scale,innerWidth,innerHeight);
  Object.assign(focus.style,{left:rect.left+'px',top:rect.top+'px',width:rect.width+'px',height:rect.height+'px'});
  for(const [name,value] of Object.entries({left:hand.left-rect.left,top:hand.top-rect.top,width:hand.width,height:hand.height,travel:hand.travel}))
    focus.style.setProperty('--tutorial-hand-'+name,value+'px');
  focus.style.setProperty('--tutorial-hand-flip',hand.flip);
  focus.style.setProperty('--tutorial-frame-width',Math.max(1,2*scale)+'px');
}
let tutorialTouchTime=-Infinity;
document.addEventListener('pointerup',event=>{
  if(aiControl.mode||!tutorial||$('play').hidden||!$('pause').hidden||tutorial.wait?.name!=='wait touch')return;
  tutorialTouchTime=performance.now();event.preventDefault();event.stopPropagation();tutorial.notify({type:'touch'}).catch(e=>notice(e.message));
  pointers.clear();dragged=true;
},true);
document.addEventListener('click',event=>{if(performance.now()-tutorialTouchTime<350){event.preventDefault();event.stopPropagation();}},true);
let pointers=new Map(),dragged=false,lastDistance=0;
function mapInputBlocked(){
  return sessionTransition||stageIntroOpen||turnUi.open||fastSkipping()||followingAi()||$('play').hidden||
    [...document.querySelectorAll('.modal')].some(modal=>!modal.hidden&&modal.getClientRects().length>0);
}
function resetMapGesture(){
  for(const id of pointers.keys())if(canvas.hasPointerCapture(id))canvas.releasePointerCapture(id);
  pointers.clear();dragged=true;lastDistance=0;
  if(aiControl.pointers?.size||aiControl.gesture||aiControl.box&&!aiControl.box.hidden)aiControl.resetGesture();
}
for(const event of ['pointerdown','pointerup','click','wheel'])document.addEventListener(event,e=>{
  if(event==='pointerdown'&&e.target!==canvas)resetMapGesture();
  if(fastSkipping()&&!e.target.closest('#menu-button,#auto-battle-button,#auto-battle-modal,#skip-ai,#pause,#settings,#movement-diagnostics-modal')){
    resetMapGesture();e.preventDefault();e.stopImmediatePropagation();
  }
},{capture:true,passive:false});
window.addEventListener('blur',resetMapGesture);
document.addEventListener('visibilitychange',()=>{if(document.hidden)resetMapGesture();});
function bindMapInput(){
canvas.addEventListener('pointerdown',e=>{if(mapInputBlocked()){resetMapGesture();return;}canvas.setPointerCapture(e.pointerId);if(aiControl.input('down',e))return;pointers.set(e.pointerId,{x:e.clientX,y:e.clientY,startX:e.clientX,startY:e.clientY});if(pointers.size===1)dragged=false;else{dragged=true;lastDistance=0;}});
canvas.addEventListener('pointermove',e=>{
  if(mapInputBlocked()){resetMapGesture();return;}
  if(aiControl.input('move',e))return;
  const last=pointers.get(e.pointerId);if(!last)return;
  cameraInputUntil=performance.now()+120;
  const dx=e.clientX-last.x,dy=e.clientY-last.y;pointers.set(e.pointerId,{...last,x:e.clientX,y:e.clientY});
  if(pointers.size===1){view.x-=dx/view.zoom;view.y-=dy/view.zoom;clampView();if(Math.hypot(e.clientX-last.startX,e.clientY-last.startY)>4)dragged=true;}
  else{const[a,b]=[...pointers.values()],distance=Math.hypot(a.x-b.x,a.y-b.y);if(lastDistance)zoom(distance/lastDistance,(a.x+b.x)/2,(a.y+b.y)/2);lastDistance=distance;}
  requestRender();
});
canvas.addEventListener('pointerup',e=>{
  if(mapInputBlocked()){resetMapGesture();return;}
  if(aiControl.input('up',e))return;
  const pressed=pointers.has(e.pointerId);
  pointers.delete(e.pointerId);
  if(!pressed||dragged||pointers.size)return;
  if(skillTargeting.current()&&skillTargeting.tap(cellAt(e.clientX,e.clientY),screenToWorld(e.clientX,e.clientY)))return;
  const touchStarted=movementDiagnostics?.session?performance.now():null;
  const hit=mapPick(e.clientX,e.clientY);
  selectCell(hit.cell,false,false,hit.unit,null,touchStarted).catch(error=>notice(error.message));
});
canvas.addEventListener('pointercancel',e=>{aiControl.input('cancel',e);pointers.delete(e.pointerId);dragged=true;});
canvas.addEventListener('lostpointercapture',e=>{pointers.delete(e.pointerId);dragged=true;lastDistance=0;});
canvas.addEventListener('contextmenu',e=>{if(aiControl.mode)e.preventDefault();});
canvas.addEventListener('wheel',e=>{e.preventDefault();if(!mapInputBlocked())zoom(Math.exp(-e.deltaY*.001),e.clientX,e.clientY);},{passive:false});
}
bindMapInput();
function zoom(factor,x=viewport.w/2,y=viewport.h/2){cameraInputUntil=performance.now()+120;const before=screenToWorld(x,y);view.zoom*=factor;clampView();const after=screenToWorld(x,y);view.x+=before.x-after.x;view.y+=before.y-after.y;clampView();}
document.querySelectorAll('[data-mode]').forEach(b=>b.onclick=async()=>{if(!startupReady)return;mode=Number(b.dataset.mode);if(mode===4){menus.tutorialMenu();return;}await menus.transitionPage(async()=>{if(mode===2)catalog=await rpc('catalog');$('main-menu').hidden=true;$('scenario-menu').hidden=false;$('countries').hidden=true;$('conquest-pagination').hidden=mode!==2;$('scenario-menu').classList.toggle('campaign-mode',mode===1);menuArt.apply(mode);$('mode-title').replaceChildren(labelImage(b.dataset.label,b.getAttribute('aria-label'),$('mode-title')));if(!await menus.open(mode))scenarioList();});});
$('conquest-prev').onclick=()=>turnConquestPage(-1);
$('conquest-next').onclick=()=>turnConquestPage(1);
$('cancel-country').onclick=()=>menus.transitionPage(()=>{conquestSelectionGeneration++;cancelBattlePreload();conquestPicker.close();closeMapFactionConfirm();$('countries').classList.remove('map-selection');$('countries').hidden=true;});
$('confirm-country').onclick=()=>{if(chosenScenario&&chosenCountry&&!busy)start(chosenScenario,chosenCountry).catch(e=>notice(e.message));};
$('menu-back').onclick=showMain;
$('headquarters').onclick=()=>{if(startupReady)menus.headquarters().catch(e=>notice(e.message));};
const languageControls=[['city-language','cityLanguage','城市名称'],['geographic-language','geographicLanguage','地理名称']];
for(const [id,key,title] of languageControls){
  const row=document.createElement('div');row.className='setting-row language-row '+id;
  const caption=document.createElement('span');caption.textContent=title;row.append(caption);
  const choice=button('',async()=>{
    choice.disabled=true;
    try{
      const language=settings[key]==='zh'?'en':'zh';
      if(state)await prepareMapFonts(state,{...settings,[key]:language});
      settings[key]=language;syncLanguages();
      if(key==='cityLanguage')battlefield.cityLabels.clear();else battlefield.mapLabels.clear();persistSettings();
    }finally{choice.disabled=false;}
  },row);
  choice.id=id;choice.title=title+'语言';$('settings-content').append(row);
}
function syncLanguages(){for(const [id,key,title] of languageControls){const choice=$(id),text=settings[key]==='zh'?'中文':'English';
  choice.setAttribute('aria-label',title+'：'+text);choice.dataset.language=settings[key];
  if(originalTextRenderer)choice.replaceChildren(originalTextRenderer.element(text,'font_text_2_cn_hd','#404040'));
  else choice.textContent=text;
}}
function openSettings(){for(const [id,key] of [['music-volume','music'],['sound-volume','sound'],['game-speed','speed'],['screen-size','screen']])$(id).value=settings[key];syncLanguages();$('hd-mode').checked=settings.hd;$('show-grid').checked=showGrid;
  $('skip-turn-fast').checked=settings.autoTurnFast;$('follow-ai').checked=settings.followAi;
  const local=$('local-multiplayer-mode'),inGame=!$('play').hidden;
  local.disabled=inGame;local.checked=inGame?!!state?.localMultiplayer:!!settings.localMultiplayer;
  const opening=$('settings').hidden;$('settings').hidden=false;if(opening)popupOpen($('settings').firstElementChild);}
$('main-settings').onclick=()=>{if(startupReady)openSettings();};$('pause-settings').onclick=openSettings;
$('close-settings').onclick=()=>$('settings').hidden=true;
$('confirm-settings').onclick=()=>$('settings').hidden=true;
for(const [id,key] of [['music-volume','music'],['sound-volume','sound'],['game-speed','speed'],['screen-size','screen'],['event-size','eventSize']])$(id).oninput=e=>{settings[key]=Number(e.target.value);if(key==='music')music?.activate(true);persistSettings();sizeUi();};
$('hd-mode').onchange=e=>{settings.hd=e.target.checked;persistSettings();};
for(const [id,key] of [['skip-turn-fast','autoTurnFast'],['follow-ai','followAi']])$(id).onchange=e=>{
  settings[key]=e.target.checked;persistSettings();
  if(key==='autoTurnFast'&&aiRunning)skipAi=settings.autoTurnFast;
  if(fastSkipping()){clearAiPresentation();aiFocus=null;}
  if(key==='followAi'){aiFocus=null;pointers.clear();}
  if(state)refreshHud();
  requestRender();
};
$('local-multiplayer-mode').onchange=e=>{if(!$('play').hidden){e.target.checked=!!state?.localMultiplayer;return;}settings.localMultiplayer=e.target.checked;persistSettings();};
function persistSettings(){try{localStorage.setItem('ew4.settings',JSON.stringify(settings));return true;}catch(_){return false;} }
Ew4UiSizes.mount({settings,apply:()=>{sizeUi();requestRender();},persist:persistSettings});
$('close-detail').onclick=async()=>{closeDetail();await tutorialUi('winbtn_close');};
$('show-grid').onchange=e=>{showGrid=e.target.checked;try{localStorage.setItem('ew4.showGrid',String(showGrid));}catch(_){notice('无法保存设定');}};
$('menu-button').onclick=()=>{resetMapGesture();skillTargeting.close();mapViews.close();aiControl.openPause();};
$('resume').onclick=()=>{$('pause').hidden=true;if(!busy)runAi().catch(e=>notice(e.message));};
$('end-turn').onclick=()=>turnUi.confirmEnd();
$('undo-move').onclick=()=>{if(!selected||!selection?.undo||$('undo-move').disabled)return;return act('undo',{unit:selected.id}).then(()=>tutorialUi('btn_undo')).catch(e=>notice(e.message));};
$('next-unit').onclick=()=>findNextUnit().catch(e=>notice(e.message));
$('skip-ai').onclick=()=>{
  if(!aiRunning||!aiCanContinue(state)||skipAi)return;
  skipAi=true;clearAiPresentation();aiFocus=null;refreshHud();requestRender();
};
$('dialogue').onclick=()=>{
  if($('dialogue').hidden||!$('pause').hidden||!$('settings').hidden||state?.scenarioPopup)return;
  act('dialogue').catch(e=>notice(e.message));
};
$('save').onclick=()=>{
  if(busy||aiRunning||sessionTransition){notice('请等待当前行动完成后再保存');return;}
  if(state)return menus.saveMenu(true,catalog.scenarios.find(s=>s.id===state.scenario).mode,tutorial?.checkpoint()).catch(e=>notice(e.message));
};
async function load(slot=0,saveMode=mode){if(busy)return;busy=true;try{await withLoading(async()=>{tutorial=null;stageIntroOpen=false;stageIntroPending=false;await installState(await rpc('load',{slot,mode:saveMode}),true);$('detail-modal').hidden=true;showStageIntro();await beginTutorial(state.tutorialCheckpoint);});}catch(e){notice(e.message);}finally{busy=false;if(state){refreshHud();await runAi();}}}
$('continue').onclick=()=>menus.saveMenu(false,mode).catch(e=>notice(e.message));
$('restart').onclick=async()=>{
  if(!state||sessionTransition)return;
  if(busy&&!aiRunning){notice('请等待当前行动完成');return;}
  sessionTransition=true;
  const scenario=state.scenario,country=catalog.scenarios.find(s=>s.id===scenario)?.mode===2?(state.startCountry??state.factions.find(f=>f.id===state.playerFaction).country):null;
  const players=state.localMultiplayer?.humanFactions??null;
  try{await stopAi();await start(scenario,country,players);}catch(e){notice(e.message);}
  finally{sessionTransition=false;}
};
$('return-menu').onclick=()=>{if(busy&&!aiRunning){notice('请等待当前行动完成');return;}return showMain();};
const commanderRecords = new Ew4CommanderRecords(rpc, name => menus.portrait(name));
window.ew4Back=()=>{
  if(movementDiagnostics&&!movementDiagnostics.modal.hidden){movementDiagnostics.close();return 'handled';}
  if(commanderRecords.close())return 'handled';
  if(window.ew4SaveManagerBack?.())return 'handled';
  if(skillTargeting.close(true))return 'handled';
  if(diplomacyUi.back())return 'handled';
  if(aiControl.closeMission(true))return 'handled';
  if(!storyPlayer.host.hidden){storyPlayer.back();return 'handled';}
  if(mapViews.close())return 'handled';
  if(pendingAction){closeSingleAction();return 'handled';}
  if(!$('portrait-gallery').hidden){window.ew4Portraits.close();return 'handled';}
  if(!$('item-gallery').hidden){window.ew4ItemTextures.close();return 'handled';}
  const visible=id=>!$(id).hidden;
  const modal=document.querySelector('dialog[open]');
  if(modal){modal.close();return 'handled';}
  for(const [panel,close] of [['settings','close-settings'],['detail-modal','close-detail'],['mod-manager','mod-close']]){
    if(visible(panel)){$(close).click();return 'handled';}
  }
  if(autoBattle.opened){autoBattle.close();return 'handled';}
  if(visible('loading-screen'))return 'handled';
  if(visible('hq-screen')){$('hq-back').click();return 'handled';}
  if(visible('play')){$(visible('pause')?'resume':'menu-button').click();return 'handled';}
  if(visible('campaign-screen')){$('campaign-back').click();return 'handled';}
  if(visible('map-faction-confirm')){closeMapFactionConfirm();return 'handled';}
  if(visible('countries')){$('cancel-country').click();return 'handled';}
  const preview=document.querySelector('.chapter-preview');
  if(preview){preview.remove();return 'handled';}
  if(visible('scenario-menu')){$('menu-back').click();return 'handled';}
  return visible('main-menu')?'exit':'handled';
};
document.addEventListener('keydown',event=>{
  if(event.defaultPrevented||event.isComposing||event.altKey||event.ctrlKey||event.metaKey)return;
  if(event.target instanceof Element&&event.target.closest('input,textarea,select,[contenteditable="true"]'))return;
  if(event.repeat){if(event.key==='Escape'||!$('detail-modal').hidden&&$('detail-content').ew4EquipmentKey)event.preventDefault();return;}
  if(event.key==='Escape'){
    if(menus.skillPopup)menus.dismissSkillTip();else window.ew4Back();
    event.preventDefault();return;
  }
  if(!$('detail-modal').hidden&&$('detail-content').ew4EquipmentKey?.(event))event.preventDefault();
});
window.addEventListener('resize',()=>{sizeUi();requestRender();});sizeUi();
function startupStatus(){
  if(Ew4Startup.failed)return;
  const failures=Ew4OriginalUI.fontStatus.failures;
  $('startup-status').hidden=startupRunning||!startupError&&!failures.length;
  $('startup-message').textContent=startupRunning?'正在载入…':startupError||
    (failures.length?'字体载入失败，已使用内置备用字体：\n'+failures.map(face=>face.file+'：'+face.message).join('\n'):'');
  $('startup-retry').hidden=startupRunning||!startupError&&!failures.length;
  sizeUi();
}
async function startupJson(url){
  const response=await fetch(url,{cache:'no-store'});
  if(!response.ok)throw Error('资源载入失败：'+url+' ('+response.status+')');
  return response.json();
}
async function initializeClient(){
  if(startupRunning)return;
  startupRunning=true;startupError='';startupStatus();
  document.querySelectorAll('.main-entry').forEach(button=>button.disabled=true);$('continue').disabled=true;
  try{
    Ew4Startup.pending('游戏目录与资源索引');
    const [c,m,names,fx,pages,visuals,presentation,musicConfiguration,audioConfiguration]=await Promise.all([rpc('catalog'),startupJson('/content/manifest.json'),startupJson('city-names.json'),startupJson('/content/effects.json'),startupJson('conquest-pages.json'),startupJson('/content/unit-visuals.json'),startupJson('/content/presentation.json'),startupJson('/content/music.json'),startupJson('/content/audio.json')]);
    music?.dispose();music=new Ew4Music.Player(musicConfiguration,()=>settings.music);music.setVisible(appVisible);
    Ew4Startup.pending('内置字库');
    const text=new Ew4OriginalUI.TextRenderer(m);await text.prepare();
    Ew4Startup.pending('菜单图像');
    window.ew4UiSkin?.dispose();
    const art=new Ew4MenuArt.MenuArt({manifest:m,image});await art.prepare();
    window.ew4UiSkin?.dispose();
    catalog=c;manifest=m;cityNames=names;conquestPages=pages;menuArt=art;
    await window.ew4Portraits.refresh().catch(error=>notice('头像图库暂不可用：'+error.message));
    await window.ew4ItemTextures.refresh().catch(error=>notice('物品图库暂不可用：'+error.message));
    window.ew4UiSkin=new Ew4UiPresentation.Skin(m);window.ew4UiSkin.apply();
    const buildInfo=await startupJson('/build-info.json');
    performanceLog.build=buildInfo.source.slice(0,12)+'/'+(c.build||'unknown').slice(0,8)+'/'+(c.buildVariant||'unknown');
    fx.elements??=presentation.elements;fx.sounds=[...new Set([...fx.sounds,...presentation.sounds])];
    effects?.dispose();effects=new Ew4Effects.Effects({image,sprite,animation,libraries,loadLibrary,requestFrame:requestRender,error:error=>notice(error.message),get manifest(){return manifest;},volume:()=>settings.sound,audio:audioConfiguration},fx,visuals);
    effects.setVisible(appVisible&&!document.hidden);
    await effects.preloadSounds(presentation.sounds);
    Ew4Startup.pending('战斗图像与界面');
    const fightFont='font_fight_num_hd';
    const [fightFonts,fightSheet]=await Promise.all([startupJson('/content/fight-font.json'),loadImage('images/'+fightFont+'.png'),
      Ew4OriginalUI.prepareText('-0123456789'),loadImage('images/eff.png'),
      ...resourceHud.map(({row})=>row.querySelector('img').decode())]);
    if(Ew4Startup.failed)return;
    // Publish only after awaits so the mutation painter cannot consume initial label text.
    originalTextRenderer=text;
    damageNumbers=new Ew4Effects.DamageNumbers(manifest.fonts[fightFont]||fightFonts[fightFont],fightSheet);originalLabels();showMain();
    startupReady=true;
    Ew4Startup.ready();
    document.querySelectorAll('.main-entry').forEach(button=>button.disabled=false);$('continue').disabled=false;
    // Read-only links let authors review a commander without changing academy offers or recruiting them.
    const commanderPreview=new URLSearchParams(location.search).get('commander');
    if(/^\d+$/.test(commanderPreview||'')){
      await menus.headquarters();
      const definition=menus.data.definitions.find(d=>d.legacyId===Number(commanderPreview)&&d.recruitable);
      if(definition)menus.commanderInfo(definition,menus.data.roster.find(c=>c.definitionId===definition.id));
    }
  }catch(error){startupError=error.message||String(error);Ew4Startup.fail(startupError,error.name);}
  finally{Ew4Startup.stop();startupRunning=false;startupStatus();}
}
$('startup-retry').onclick=async()=>{
  if(startupRunning)return;
  startupRunning=true;startupError='';startupStatus();
  try{await Ew4OriginalUI.retryFonts();}
  catch(error){startupError=error.message||String(error);}
  finally{startupRunning=false;startupStatus();}
  if(!startupReady&&!startupError){for(const [key,img] of images)if(img.complete&&!img.naturalWidth)images.delete(key);await initializeClient();}
};
window.addEventListener('ew4fontstatus',startupStatus);
window.addEventListener('ew4fontsloaded',()=>{battlefield.mapLabels.clear();battlefield.cityLabels.clear();requestRender();});
void initializeClient();
requestRender();
