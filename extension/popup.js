'use strict';
const $=id=>document.getElementById(id);
const all=selector=>[...document.querySelectorAll(selector)];
const defaults={theme:'natural',size:'100',font:'',space:'6',color:''};
let tab,siteKey,canRead=false,style,options,pageState={mode:'off'},acting=false,poll,noticeTimer;
function notice(text,sticky=false){
  clearTimeout(noticeTimer);$('info').textContent=text;$('info').hidden=!text;
  if(!sticky)noticeTimer=setTimeout(()=>$('info').hidden=true,4500);
}
function go(page){
  for(const section of all('section'))section.hidden=section.id!==page;
  window.scrollTo(0,0);$(page).querySelector('button').focus({preventScroll:true});
}
function segment(id,key,value){
  [...$(id).children].forEach((button,i)=>{
    const active=button.dataset[key]===value;
    button.setAttribute('aria-pressed',active);
    if(active)$(id).style.setProperty('--pos',i);
  });
}
let inputInfo,updateInputModels;
function connected(r){
  inputInfo=r;updateInputModels?.();
  const button=$('model');
  button.classList.toggle('connected',!!r?.model);
  button.querySelector('span').textContent=r?.model?'桌面端已连接':'未连接 · 重新检测';
  button.title=r?.model?`桌面端：${r.model} · 刷新模型列表`:'请打开译窗并启用本机通信，点击重试';
  $('manage').disabled=!r?.models;
  if(!r?.model)notice('请打开译窗，在「网页翻译」中启用本机通信。',true);
  else if(!r.models)notice('请重新启动新版桌面端以选择网页模型。',true);
  else if(/本机通信|新版桌面端/.test($('info').textContent))notice('');
}
function draw(state){
  if(!state)return;
  pageState=state;
  segment('modes','mode',state.mode);
  const active=state.mode!=='off';options?.draw();
  $('progress').textContent=state.error?'翻译失败':active?yichuangProgress(state):'查看原文';
  $('retryFailed').hidden=!state.failed;$('retryFailed').disabled=!!state.busy;$('retryFailed').title=state.reason||'';
  $('main').classList.toggle('busy',!!state.busy);
  $('main').querySelector('b').textContent=state.error?'重试翻译':state.busy?'停止并恢复原文':active?'恢复原文':'翻译当前网页';
  $('main').querySelector('kbd').hidden=!!state.error;
}
const send=q=>canRead?chrome.tabs.sendMessage(tab.id,q):Promise.resolve(null);
async function sync(){
  if(acting)return;
  const r=await send({kind:'readerStatus'}).catch(()=>null);
  if(!acting&&r)draw(r);
}
async function act(mode,restart=false){
  if(acting)return;
  acting=true;
  try{
    if(mode==='input'){
      await chrome.scripting.executeScript({target:{tabId:tab.id},files:['input.js']});
      const r=await send({kind:'openInput'});if(r?.error)notice(r.error);else window.close();return;
    }
    await chrome.scripting.executeScript({target:{tabId:tab.id},files:mode==='selection'?['input.js','reader.js']:['reader.js']});
    draw(await send({mode,lang:$('lang').value,style,restart}));
    if(mode==='selection'||mode==='input')window.close();
  }catch{notice('此页无法使用扩展，请在普通网页尝试，或使用桌面截图翻译。',true);}
  finally{acting=false;}
}
function preview(){
  for(const key of ['size','font','space'])$(key).value=style[key];
  segment('themes','theme',style.theme);
  $('themeName').textContent=$('themes').querySelector('[aria-pressed=true]').textContent;
  const node=$('preview');node.dataset.theme=style.theme;
  const lightInks={'#1564ae':'#8ac5ff','#107964':'#6ddabf','#9298a6':'#b4bfce'};
  const color=matchMedia('(prefers-color-scheme: dark)').matches&&lightInks[style.color]||style.color;
  Object.assign(node.style,{fontFamily:style.font,fontSize:style.size+'%',marginTop:style.space+'px',color});
  const colors=all('[data-color]');
  for(const button of colors){button.style.backgroundColor=button.dataset.color;button.setAttribute('aria-pressed',button.dataset.color===style.color);}
  $('color').value=style.color||'#215dda';
  $('color').setAttribute('aria-pressed',!colors.some(b=>b.dataset.color===style.color));
}
function restyle(change){
  Object.assign(style,change);preview();
  chrome.storage.local.set({style});send({kind:'readerStyle',style}).catch(()=>{});
}
async function globals(){
  const keys=Object.keys(features),saved=await chrome.storage.local.get([...keys,siteKey]);
  const allowed=await chrome.permissions.contains({origins});
  for(const key of keys)$(key).checked=!!saved[key]&&allowed&&await registered(features[key].id);
  $('inputState').textContent=$('inputAuto').checked?'已开启':'未开启';
  const defaults=['bubble','inputAuto'].filter(key=>saved[key]===undefined);
  $('bubbleGuide').hidden=!defaults.length||allowed;
  $('grantHint').textContent='授权后在普通网页显示'+defaults.map(key=>key==='bubble'?'悬浮气泡':'输入翻译按钮').join('和')+'，不会自动翻译。';
  $('enableBubble').onclick=()=>{const key=defaults[0];$(key).checked=true;toggleGlobal(key);};
  $('skipBubble').onclick=async()=>{await chrome.storage.local.set(Object.fromEntries(defaults.map(k=>[k,false])));await globals();};
  $('hideSite').checked=!!saved[siteKey];$('reveal').disabled=!canRead||!$('bubble').checked;
}
async function toggleGlobal(key){
  const checkbox=$(key);
  for(const feature of Object.keys(features))$(feature).disabled=true;
  try{
    if(checkbox.checked){
      await enableGlobal(key);
      if(!canRead){notice('已开启，在普通网页上生效。');return;}
      if(key==='bubble')await chrome.storage.local.remove(siteKey);
      try{
        const prefs=await chrome.storage.local.get(Object.keys(features));
        await injectFeatures(Object.keys(features).filter(k=>prefs[k]));
        notice('已开启，其他已打开的网页请刷新后使用。');
      }catch{notice('已开启，当前页面可能受限。请在普通网页上试用。');}
    }else await disableGlobal(key);
  }catch(e){notice(e.message);}
  finally{await globals();for(const feature of Object.keys(features))$(feature).disabled=false;}
}
async function toggleSite(){
  const box=$('always');box.disabled=true;
  try{
    const {site}=siteAccess(tab.url);
    if(box.checked&&!$('bubble').checked&&!$('selectionAuto').checked&&!$('inputAuto').checked&&!await chrome.permissions.request({origins:[site]}))throw Error('未授权此网站。');
    await siteAuto(tab.url,box.checked);
    if(box.checked&&pageState.mode==='off')await act('both');
  }catch(e){notice(e.message);}
  finally{box.checked=(await siteAuto(tab.url)).enabled;box.disabled=false;}
}
async function injectFeatures(keys){
  if(!canRead||!keys.length)return;
  const files=[...new Set(keys.flatMap(k=>features[k].js))];
  await chrome.scripting.executeScript({target:{tabId:tab.id},files});
}
const injectBubble=()=>injectFeatures(['bubble']);
async function inputPrefs(host){
  const key='inputTarget:'+host,blocked='inputBlocked:'+host;
  const fields={inputSite:key,inputBlocked:blocked,inputTarget:'inputTarget',inputStyle:'inputStyle',inputDirect:'inputDirect',inputModel:'inputModel'};
  const prefs=await chrome.storage.local.get(Object.values(fields));
  let info=inputInfo;
  $('inputHost').textContent=host;
  $('inputSite').add(new Option('跟随默认',''));
  for(const option of $('lang').options){$('inputSite').add(option.cloneNode(true));$('inputTarget').add(option.cloneNode(true));}
  for(const value of ['自然流畅','口语交流','礼貌表达','商务正式','简洁直接','专业技术','忠实直译'])$('inputStyle').add(new Option(value,value));
  const model=$('inputModel');let signature;
  updateInputModels=()=>{
    info=inputInfo;
    const hash=JSON.stringify([info?.inputVersion,info?.models]);if(signature===hash)return;
    const chosen=signature===undefined?prefs.inputModel:model.value;signature=hash;
    model.replaceChildren(new Option('自动选择本地',''));
    for(const item of info?.models||[])model.add(new Option((item.local?'本地 · ':'云端 · ')+item.name,item.id));
    if(chosen&&![...model.options].some(x=>x.value===chosen))model.add(new Option('原模型不可用',chosen));
    model.value=chosen||'';hint();
  };
  updateInputModels();
  function hint(){const entry=info?.models?.find(x=>x.id===model.value);
    $('inputNote').textContent=!info?.inputVersion?'请启动配套的新版译窗桌面端。':model.value&&!entry?'模型不可用，请重新选择。':entry&&!entry.local?'云端会收到待译内容，可能收费。遵循「本站仅用本地」。':'默认使用本地模型，中文译成英语，其他语言译成中文。';}
  for(const [id,name] of Object.entries(fields)){
    const control=$(id),flag=control.type==='checkbox';
    if(flag)control.checked=!!prefs[name];else control.value=prefs[name]||(id==='inputTarget'?'自动互译':id==='inputStyle'?'自然流畅':'');
    control.onchange=async()=>{try{await chrome.storage.local.set({[name]:flag?control.checked:control.value});hint();}catch(e){notice(e.message);}};
  }
  hint();
}
async function init(){
  [tab]=await chrome.tabs.query({active:true,currentWindow:true});
  canRead=/^https?:/.test(tab?.url||'')&&!/^https?:\/\/(chromewebstore\.google\.com|microsoftedge\.microsoft\.com\/addons)\//i.test(tab.url);
  const hostname=canRead?new URL(tab.url).hostname:'';
  siteKey='hideBubble:'+hostname;
  $('standalone').hidden=canRead;$('pageTools').hidden=!canRead;
  if(!canRead){
    document.querySelector('.siteScope').hidden=true;
    for(const key of ['always','hideSite','inputSite','inputBlocked'])$(key).closest('label').hidden=true;
    $('reveal').hidden=true;$('inputHost').parentElement.hidden=true;$('inputSite').closest('.rows').hidden=true;
    $('quickRun').onclick=async()=>{
      const text=$('quickText').value.trim();if(!text){$('quickText').focus();return;}
      const out=$('quickResult');out.hidden=false;out.textContent='正在翻译…';$('quickRun').disabled=true;
      try{
        const r=await chrome.runtime.sendMessage({kind:'panelTranslate',text,target:$('lang').value,webProfile:$('webModel').value});
        out.textContent=r?.text||r?.error||'请检查桌面连接。';
      }catch{out.textContent='请检查桌面连接。';}finally{$('quickRun').disabled=false;}
    };
  }
  options=yichuangOptions(document,{hostname,state:()=>pageState,restart:mode=>act(mode,true),defer:setting=>send({kind:'deferWeb',setting}).catch(()=>{}),connected,problem:notice});
  $('model').onclick=options.refresh;
  $('manage').onclick=async()=>{
    const r=await chrome.runtime.sendMessage({kind:'manageModels'}).catch(()=>null);
    if(r?.ok)window.close();else notice(r?.error||'请打开桌面端的模型管理。');
  };
  options.refresh().catch(()=>connected(null));
  await inputPrefs(hostname);
  const saved=await chrome.storage.local.get(['lang','style','bubbleSize','bubbleFade','webPerformance']);
  const perf={speed:'auto',prefetch:true,reuse:true,...saved.webPerformance};
  function hint(){
    const eco=perf.speed==='eco';
    $('prefetch').disabled=eco;$('prefetch').checked=!eco&&perf.prefetch;
    $('speedHint').textContent=eco?'只翻译可见内容，一次处理一组。':
      (perf.prefetch?(perf.speed==='fast'?'沿阅读方向预翻译两屏。':'沿阅读方向预翻译一屏。'):'仅处理可见内容。')+'本地提前备好下一段，云端最多 4 路并发。云端预翻译会增加用量。';
  }
  $('speed').value=perf.speed;$('reuse').checked=perf.reuse;hint();
  for(const key of ['speed','prefetch','reuse'])$(key).onchange=()=>{
    perf[key]=key==='speed'?$('speed').value:$(key).checked;hint();chrome.storage.local.set({webPerformance:perf});
  };
  style={...defaults,...saved.style};preview();
  matchMedia('(prefers-color-scheme: dark)').addEventListener('change',preview);
  for(const b of all('[data-page]'))b.onclick=()=>go(b.dataset.page);
  for(const b of all('[data-mode]'))b.onclick=()=>act(b.dataset.mode);
  $('retryFailed').onclick=()=>send({kind:'retryFailed'}).then(draw,()=>notice('请刷新网页后重试。'));
  $('main').onclick=()=>act(pageState.error?pageState.failedMode:pageState.mode==='off'?'both':'off');
  for(const b of all('button[data-theme]'))b.onclick=()=>restyle({theme:b.dataset.theme});
  for(const b of all('[data-color]'))b.onclick=()=>restyle({color:b.dataset.color});
  for(const key of ['size','font','space','color'])$(key).onchange=()=>restyle({[key]:$(key).value});
  $('color').oninput=()=>{$('preview').style.color=$('color').value;};
  $('reset').onclick=()=>restyle(defaults);
  for(const key of Object.keys(features))$(key).onchange=()=>toggleGlobal(key);
  for(const key of ['bubbleSize','bubbleFade']){
    $(key).value=saved[key]??(key==='bubbleSize'?'40':'0.58');
    $(key).onchange=()=>chrome.storage.local.set({[key]:$(key).value});
  }
  $('hideSite').onchange=()=>chrome.storage.local.set({[siteKey]:$('hideSite').checked});
  $('reveal').onclick=async()=>{
    try{
      await chrome.storage.local.remove(siteKey);$('hideSite').checked=false;
      await injectBubble();
      await send({kind:'showBubble'}).catch(()=>{});notice('已在此网页显示气泡。');
    }catch{notice('此页面无法显示气泡，请刷新或换一个网页。');}
  };
  $('always').onchange=toggleSite;
  if(canRead)$('always').checked=(await siteAuto(tab.url)).enabled;
  const added=await defaultFeatures();
  await injectFeatures(added).catch(()=>{});
  await globals();
  if(canRead){await sync();poll=setInterval(sync,500);}
  const models=setInterval(()=>{if(!document.hidden&&!$('webModel').matches(':focus'))options.refresh();},4500);
  addEventListener('pagehide',()=>{clearInterval(poll);clearInterval(models);});
}
init().catch(e=>{notice(e.message||'无法读取设置，请重新打开扩展。',true);});

