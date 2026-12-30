importScripts('access.js');
const host = 'app.yichuang.translate';
// Negotiate before pipelining. An older desktop has no correlation IDs and
// must never receive more than one outstanding request on the shared port.
let port,modern=false,sitePolicy=false,inputVersion=0,negotiated=false,negotiating=null;
const waiting=[],running=new Map(),pendingInputs=new Set(),localOnlyHosts=new Map();
const unavailable='请打开译窗并在「网页翻译」中启用通信。';
function hostOf(url){try{return url?new URL(url).hostname:'';}catch{return '';}}
if(chrome.storage?.local?.get){
  chrome.storage.local.get(null).then(all=>{
    if(!all)return;
    for(const [k,v] of Object.entries(all))if(k.startsWith('localOnly:'))localOnlyHosts.set(k.slice(10),!!v);
  },()=>{});
}
chrome.storage?.onChanged?.addListener((changes,area)=>{
  if(area!=='local')return;
  for(const [k,v] of Object.entries(changes)){
    if(!k.startsWith('localOnly:'))continue;
    const host=k.slice(10),on=!!v.newValue;
    localOnlyHosts.set(host,on);
    if(on)cancel(o=>o&&o.host===host&&!o.localOnly);
  }
});
function ensureStatus(){
  if(negotiated)return Promise.resolve();
  if(!negotiating)negotiating=native({action:'status'}).finally(()=>{negotiating=null;});
  return negotiating;
}
function finish(job,data){
  running.delete(job.id);clearTimeout(job.timer);job.resolve(data);
}
function lost(channel,message){
  if(channel!==port)return;
  port=null;modern=false;sitePolicy=false;inputVersion=0;negotiated=false;negotiating=null;
  for(const job of [...running.values(),...waiting.splice(0)])finish(job,{error:message||unavailable});
}
function pump(){
  while(waiting.length){
    if(!port){
      try{
        const channel=port=chrome.runtime.connectNative(host);
        channel.onDisconnect.addListener(()=>lost(channel,unavailable+(chrome.runtime.lastError?.message||'')));
        channel.onMessage.addListener(packet=>{
          if(port!==channel)return;
          const job=packet.id?running.get(packet.id):!modern&&running.size===1?running.values().next().value:null;
          if(!job)return;
          const data=packet.id?packet.data:packet;
          if(data?.progress!=null){job.progress?.(data.progress);return;}
          if(job.request.action==='status'){
            negotiated=true;
            if(packet.id&&data?.protocol===2){modern=true;sitePolicy=data.sitePolicy===true;inputVersion=data.inputVersion||0;}
          }
          finish(job,data);pump();
        });
      }catch(e){lost(port,e.message);return;}
    }
    waiting.sort((a,b)=>a.rank-b.rank);
    const job=waiting[0];
    if(job.request.action!=='cancel'&&running.size>=(modern?(job.rank===0?10:job.rank===1?7:5):1))return;
    waiting.shift();running.set(job.id,job);
    const channel=port;
    job.timer=setTimeout(()=>{
      if(!modern){lost(channel,'连接超时，请重试。');channel.disconnect();return;}
      finish(job,{error:'翻译超时，请重试。'});pump();
    },125000);
    if(['input','inputRead'].includes(job.request.action)&&!inputVersion){finish(job,{error:'请启动新版译窗桌面端，再重试输入翻译。'});continue;}
    if(job.request.localOnly&&!sitePolicy){finish(job,{error:'本站仅用本地，请重新连接新版桌面端。'});continue;}
    try{channel.postMessage({...job.request,requestId:job.id});}catch(e){lost(channel,e.message);return;}
  }
}
function native(request,owner,progress){
  return new Promise(resolve=>{
    const rank=['status','cancel','claimGesture'].includes(request.action)?0:request.action!=='page'?1:request.background?3:2;
    waiting.push({id:crypto.randomUUID(),request,owner,progress,rank,resolve});pump();
  });
}
function cancel(matches){
  for(const owner of pendingInputs)if(matches(owner))pendingInputs.delete(owner);
  for(let i=waiting.length-1;i>=0;i--){
    if(matches(waiting[i].owner))finish(waiting.splice(i,1)[0],{error:'已取消'});
  }
  for(const job of running.values())if(matches(job.owner)&&!job.stopping){
    job.stopping=true;
    if(modern)native({action:'cancel',cancelId:job.id});
  }
}
chrome.tabs.onRemoved.addListener(id=>cancel(owner=>owner?.tab===id));
chrome.runtime.onMessage.addListener((q, sender, reply) => {
  if(sender.id!==chrome.runtime.id)return;
  if(q?.kind==='openPanel'&&sender.tab){
    (async()=>chrome.action.openPopup({windowId:sender.tab.windowId}))().then(()=>reply({ok:true}),()=>reply({ok:false}));return true;
  }
  if(q?.kind==='disableBubble'){
    disableGlobal('bubble').then(()=>reply({ok:true}),e=>reply({error:e.message}));return true;
  }
  if(q?.kind==='panelTranslate'&&!sender.tab){
    if(typeof q.text!=='string'||!q.text.trim()||q.text.length>16000){reply({error:'请输入 1 至 16000 个字符。'});return;}
    native({action:'quick',text:q.text,target:q.target,webProfile:q.webProfile||undefined},null).then(reply);return true;
  }
  if(q?.kind==='manageModels'&&!sender.tab){
    native({action:'manageModels'}).then(reply);return true;
  }
  if(q?.kind==='siteAuto'&&sender.tab&&sender.frameId===0){
    siteAuto(sender.url,q.enabled).then(reply,e=>reply({error:e.message}));return true;
  }
  if(q?.kind==='modelStatus'){
    native({action:'status'}).then(reply);return true;
  }
  if(!sender.tab)return;
  if(q?.kind==='claimGesture'){
    // Only a real foreground document can reserve a release. Do not forward
    // the URL, selection or field content, even for input selections.
    if(sender.frameId!==0||!sender.tab.active||!Number.isSafeInteger(q.released)||Math.abs(Date.now()-q.released)>1200){reply({web:false});return;}
    (async()=>{
      const [win,tab]=await Promise.all([chrome.windows.get(sender.tab.windowId),chrome.tabs.get(sender.tab.id)]);
      if(!win.focused||!tab.active||tab.windowId!==win.id)return {web:false};
      const result=await native({action:'claimGesture',released:q.released,editing:q.editing===true});
      // Older desktops don't implement this action. Retain compatibility.
      return {web:result?.web??!!result?.error?.includes('段落为空')};
    })().then(reply,()=>reply({web:false}));return true;
  }
  const owner={tab:sender.tab.id,doc:sender.documentId,session:q?.session,task:q?.task,host:hostOf(sender.tab.url||sender.url)};
  if(q?.kind==='cancelPage'){
    cancel(o=>o&&o.tab===owner.tab&&o.doc===owner.doc&&o.session===owner.session&&(!owner.task||o.task===owner.task));
    reply({ok:true});return;
  }
  if(q?.kind==='inputRead'){
    if(typeof q.text!=='string'||q.text.length>16000||typeof q.session!=='string'){reply({error:'朗读文本无效或过长。'});return;}
    (async()=>{if(!negotiated)await ensureStatus();return native({action:'inputRead',text:q.text,target:q.target,session:q.session},owner);})().then(reply);return true;
  }
  if(q?.kind!=='translate')return;
  const {text,target,action,lines}=q;
  if(lines!=null?(!Array.isArray(lines)||lines.length<2||lines.length>8||lines.some(x=>typeof x!=='string'||!x.trim()||x.length>200)):
      (typeof text!=='string'||!text.trim()||text.length>16000)){
    reply({error:'请选择不超过 16000 字符的正文。'});return;
  }
  if(action==='input'){
    const host=hostOf(sender.url||sender.tab.url);
    const block='inputBlocked:'+host,only='localOnly:'+host;
    pendingInputs.add(owner);
    chrome.storage.local.get(['inputModel',block,only]).then(async prefs=>{
      if(!pendingInputs.delete(owner))return reply({error:'已取消'});
      if(prefs[block])return reply({error:'此网站已禁用输入翻译。'});
      if(!q.profile||prefs.inputModel&&prefs.inputModel!==q.profile)return reply({error:'模型已变更，请重试。'});
      if(!negotiated)await ensureStatus();
      const inputLocal=!prefs.inputModel||!!prefs[only]||!!q.localOnly;
      native({action:'input',text,target,style:q.style,profile:q.profile,webProfile:q.profile,fresh:!!q.fresh,
        localOnly:inputLocal,preview:true},{...owner,localOnly:inputLocal},
        value=>chrome.tabs.sendMessage(owner.tab,{kind:'inputProgress',session:q.session,value},owner.doc?{documentId:owner.doc}:{}).catch(()=>{})).then(reply);
    },()=>{pendingInputs.delete(owner);reply({error:'无法读取输入翻译设置。'});});return true;
  }
  const progress=q.preview?value=>chrome.tabs.sendMessage(owner.tab,{kind:'readerProgress',session:owner.session,task:owner.task,value},
    owner.doc?{documentId:owner.doc}:{}).catch(()=>{}):null;
  // Standalone selection actions use the saved web preference. Page
  // jobs already carry the route captured when their reading session started.
  const submit=(webProfile,localOnly)=>{
    const enforcedLocal=!!localOnly||(owner.host&&localOnlyHosts.get(owner.host)===true);
    const jobOwner=q.session?{...owner,localOnly:enforcedLocal}:null;
    const send=()=>native({text,lines,target,style:q.style,profile:q.profile||webProfile||undefined,webProfile,localOnly:enforcedLocal,
      preview:!!progress,background:!!q.background,fresh:!!q.fresh,draft:action==='polish'?q.draft:undefined,
      action:['quick','refine','polish','retry'].includes(action)?action:'page'},jobOwner,progress);
    if(enforcedLocal&&!sitePolicy){
      native({action:'status'}).then(status=>{
        if(!status?.sitePolicy)return reply({error:'本站仅用本地，请启动新版桌面端。'});
        send().then(reply);
      });
      return;
    }
    if(!negotiated){ensureStatus().then(()=>send().then(reply));return;}
    send().then(reply);
  };
  if(q.webProfile===undefined&&!q.session&&chrome.storage&&['quick','refine','polish'].includes(action)){
    const hostname=hostOf(sender.tab.url||sender.url),siteKey='siteRoute:'+hostname,localKey='localOnly:'+hostname;
    chrome.storage.local.get(['webModel',siteKey,localKey]).then(s=>submit((s[siteKey]||s).webModel||'',s[localKey]),()=>reply({error:'无法读取网页模型设置。'}));
  }else submit(q.webProfile,q.localOnly);
  return true;
});
chrome.commands.onCommand.addListener(async (name, tab) => {
  if (name!=='toggle'||!tab?.id) return;
  try {
    await chrome.scripting.executeScript({target:{tabId:tab.id},files:['reader.js']});
    const {lang='简体中文',style}=await chrome.storage.local.get(['lang','style']);
    await chrome.tabs.sendMessage(tab.id,{mode:'toggle',lang,style});
  } catch (e) { console.warn(e.message); }
});
// Existing registered content scripts survive an extension update. Refresh the
// file list without asking again or re-enabling an explicitly disabled bubble.
chrome.runtime.onInstalled?.addListener(async()=>{
  const {id,js}=features.bubble;
  const [previous]=await chrome.scripting.getRegisteredContentScripts({ids:[id]});
  if(previous&&JSON.stringify(previous.js)!==JSON.stringify(js)&&await chrome.permissions.contains({origins})){
    if(chrome.scripting.updateContentScripts)await chrome.scripting.updateContentScripts([{id,js}]);
    else{
      await chrome.scripting.unregisterContentScripts({ids:[id]});
      await chrome.scripting.registerContentScripts([{id,js,matches:origins,runAt:'document_idle'}]);
    }
  }
  await defaultFeatures();
});
chrome.runtime.onStartup?.addListener(defaultFeatures);
chrome.permissions?.onAdded?.addListener(defaultFeatures);
