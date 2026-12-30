// Global scripts share one optional host grant; never revoke it while
// the other feature is in use. Per-site registrations have separate IDs.
const origins=['https://*/*','http://*/*'];
const features={inputAuto:{id:'yc-input',js:['input.js']},bubble:{id:'yc-bubble',js:['reader.js','web-options.js','bubble.js']},selectionAuto:{id:'yc-selection',js:['selection.js']}};
async function registered(id){return (await chrome.scripting.getRegisteredContentScripts({ids:[id]})).length>0;}
async function enableGlobal(key){
  if(!await chrome.permissions.request({origins}))throw Error('未授权访问普通网页，功能未开启。');
  await registerGlobal(key);
  await defaultFeatures();
}
async function disableGlobal(key){
  const {id}=features[key];
  await chrome.storage.local.set({[key]:false});
  if(await registered(id))await chrome.scripting.unregisterContentScripts({ids:[id]});
  const remaining=await chrome.scripting.getRegisteredContentScripts();
  if(remaining.length===0)await chrome.permissions.remove({origins});
}

async function registerGlobal(key){
  const feature=features[key];
  if(!await registered(feature.id)){
    try{await chrome.scripting.registerContentScripts([{...feature,matches:origins,runAt:'document_idle'}]);}
    catch(e){if(!await registered(feature.id))throw e;} // permission event and popup can race
  }
  await chrome.storage.local.set({[key]:true});
}
// Never request an optional permission outside a user gesture. An explicit
// false (including a previous dismissal) always wins over the initial default.
async function defaultFeatures(){
  if(!await chrome.permissions.contains({origins}))return [];
  const saved=await chrome.storage.local.get(Object.keys(features)),added=[];
  for(const key of Object.keys(features)){
    if(saved[key]===false||key==='selectionAuto'&&!saved[key])continue;
    if(saved[key]&&await registered(features[key].id))continue;
    await registerGlobal(key);added.push(key);
  }
  return added;
}
function siteAccess(url){
  const u=new URL(url);
  if(!/^https?:$/.test(u.protocol))throw Error('仅支持普通网页。');
  const site=u.protocol+'//'+u.hostname+'/*';
  const id='yc-'+Array.from(new TextEncoder().encode(site),x=>x.toString(16).padStart(2,'0')).join('');
  return {site,id};
}
async function siteAuto(url,enabled){
  const {site,id}=siteAccess(url);
  const allowed=await chrome.permissions.contains({origins:[site]});
  const active=await registered(id);
  if(enabled===true){
    if(!allowed)throw Error('请在扩展面板中授权此网站。');
    if(!active)await chrome.scripting.registerContentScripts([{id,matches:[site],js:['reader.js','auto.js'],runAt:'document_idle'}]);
  }else if(enabled===false&&active){
    await chrome.scripting.unregisterContentScripts({ids:[id]});
    if(await chrome.permissions.contains({origins})){
      const remaining=await chrome.scripting.getRegisteredContentScripts();
      if(remaining.length===0)await chrome.permissions.remove({origins});
    }else await chrome.permissions.remove({origins:[site]});
  }
  return {enabled:enabled===undefined?active&&allowed:enabled};
}
