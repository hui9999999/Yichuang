// Shared by the browser panel and the bubble's closed shadow root. The only
// model data persisted in the browser is an ID; '' means follow the desktop.
(() => {
  if(globalThis.yichuangOptions)return;
  globalThis.yichuangProgress=s=>s.failed?`${s.count} 段成功 · ${s.failed} 段失败${s.paused?'，已暂停':''}`:
    s.busy?'翻译中 · '+s.count+' 段':s.count?'已翻译 · '+s.count+' 段':'未发现可翻译内容';
  const languages=['简体中文','自动互译','英语','日语','韩语','繁体中文','法语','德语','西班牙语','俄语','意大利语','葡萄牙语'];
  globalThis.yichuangOptions=(root,{hostname=location.hostname,state,restart,defer,layout,connected,problem})=>{
    const find=id=>root.querySelector('#'+id);
    const model=find('webModel'),lang=find('lang'),hint=find('modelHint'),prompt=find('applyChoice');
    const scope=find('siteScope'),local=find('localOnly'),siteKey='siteRoute:'+hostname,localKey='localOnly:'+hostname;
    scope.parentElement.title=`单独记住 ${hostname} 的模型与语言，关闭后恢复通用设置`;
    local.parentElement.title=`阻止译窗扩展将 ${hostname} 的文字发送至云端，包括精译`;
    if(!lang.options.length)for(const language of languages)lang.add(new Option(language,language));
    let info,loading=0,signature='',deferred='';
    const setting=()=>JSON.stringify([model.value,model.value||info?.profile,lang.value]);
    function draw(){
      const page=state(),choice=model.value;
      const selected=info?.models?.find(m=>m.id===choice);
      const missing=choice&&!selected;
      const cloud=choice?selected?.local===false:info?.local===false||info?.model?.startsWith('云端');
      const different=page.mode!=='off'&&page.webProfile!==undefined&&
        (page.lang!==lang.value||page.webProfile!==choice||!choice&&info?.profile&&page.profile!==info.profile);
      if(page.mode==='off')deferred='';
      hint.textContent=missing?(!info?.models?'请连接新版桌面端，或改为跟随桌面端。':'原模型不可用，请重新选择。'):cloud?'云端翻译会发送网页文字，可能产生费用。':'';
      if(local.checked&&!missing)hint.textContent=!info?.sitePolicy?'本站仅用本地，请启动新版桌面端。':cloud?'本站仅允许本地翻译，请选择本地模型。':'';
      hint.hidden=!hint.textContent;
      prompt.hidden=!!missing||!different||deferred===setting()||page.deferred===setting();
      find('applyText').textContent='本页仍用：'+(page.model||'原模型').replace(/^(本地|云端) · /,'')+' · '+(page.lang||'原语言');
      find('retranslate').disabled=!info?.model;
      layout?.();
    }
    async function refresh(){
      const ticket=++loading;
      const [response,prefs]=await Promise.all([chrome.runtime.sendMessage({kind:'modelStatus'}).catch(()=>null),chrome.storage.local.get(['webModel','lang',siteKey,localKey]).catch(()=>null)]);
      if(ticket!==loading)return;
      if(!prefs){problem('无法读取网页设置，请刷新后重试。');return;}
      const route=prefs[siteKey]||prefs;
      scope.checked=!!prefs[siteKey];local.checked=!!prefs[localKey];
      info=response;lang.value=route.lang||'简体中文';
      const choice=route.webModel||'',models=info?.models||[];
      const hash=JSON.stringify([info?.model,models,choice]);
      if(hash!==signature){
        signature=hash;
        const current=(info?.model||'').replace(/^(本地|云端) · /,'');
        model.replaceChildren(new Option('跟随桌面端'+(current?' · '+current:''),''));
        for(const local of [true,false]){
          const group=document.createElement('optgroup');group.label=local?'本地模型':'云端模型';
          for(const item of models)if(item.local===local)group.append(new Option(item.name,item.id));
          if(group.children.length)model.append(group);
        }
        if(choice&&!models.some(m=>m.id===choice)){
          const old=new Option('原模型不可用',choice);old.disabled=true;model.add(old);
        }
      }
      model.value=choice;model.disabled=!models.length&&!choice;
      model.title=!models.length?'请启动支持网页选模的新版译窗桌面端':model.selectedOptions[0]?.textContent||'';
      connected?.(info);draw();
    }
    async function change(e){
      ++loading;deferred='';model.title=model.selectedOptions[0]?.textContent||'';
      try{
        if(e.target===local||e.target===scope&&!scope.checked){
          const key=e.target===local?localKey:siteKey;
          if(e.target.checked)await chrome.storage.local.set({[key]:true});else await chrome.storage.local.remove(key);
          await refresh();return;
        }
        await chrome.storage.local.set(scope.checked?{[siteKey]:{webModel:model.value,lang:lang.value}}:{[e.target.id]:e.target.value});draw();
      }
      catch(e){problem(e.message);refresh();}
    }
    scope.onchange=local.onchange=model.onchange=lang.onchange=change;
    find('later').onclick=()=>{deferred=setting();defer(deferred);draw();};
    find('retranslate').onclick=()=>{const page=state();if(page.mode!=='off')restart(page.mode);};
    return {refresh,draw};
  };
})();
