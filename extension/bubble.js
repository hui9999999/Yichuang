(() => {
  if(globalThis.yichuangBubble){globalThis.yichuangBubble.refresh();return;}
  if(!globalThis.yichuangOptions||!globalThis.yichuangReader)return;
  const reader=globalThis.yichuangReader,siteKey='hideBubble:'+location.hostname;
  const host=document.createElement('div');host.dataset.ycResult='bubble';host.translate=false;
  host.style.cssText='all:initial!important;position:fixed!important;z-index:2147483646!important;display:block!important;direction:ltr!important;pointer-events:none!important;';
  const root=host.attachShadow({mode:'closed'}),css=document.createElement('style');
  css.textContent=`
    *{box-sizing:border-box} [hidden]{display:none!important}
    section{--ink:#20334f;--paper:#fff;--edge:#dce5f3;--hover:#eaf2ff;--blue:#1e60d5;position:relative;width:var(--size);height:var(--size);font:13px/1.5 'Segoe UI','Microsoft YaHei UI',sans-serif;color:var(--ink);user-select:none}
    button{border:0;margin:0;font:inherit;cursor:pointer;color:inherit;background:none;padding:6px 9px;white-space:nowrap;border-radius:8px;display:flex;align-items:center;justify-content:center;gap:6px}
    button:hover,button[aria-pressed=true]{color:var(--blue);background:var(--hover)}button:focus-visible{outline:2px solid var(--blue);outline-offset:2px}
    #orb,nav,aside{pointer-events:auto;background:var(--paper);border:1px solid var(--edge);box-shadow:0 4px 18px #0d2d6026,0 1px 4px #0e316313}
    #orb{width:100%;height:100%;touch-action:none;position:relative;border-radius:50%;padding:0;color:#205eda}
    #orb svg{width:68%;height:68%;display:block} #orb:active{cursor:grabbing}
    [data-mode=both] #orb{color:white;background:#215dda;border-color:#417de7}
    [data-mode=only] #orb{color:white;background:#087962;border-color:#19977d}
    [data-problem] #orb{color:#75859c}[data-problem] #orb:after{content:'';position:absolute;right:0;top:0;width:9px;height:9px;background:#e89222;border-radius:50%;border:2px solid var(--paper)}
    [aria-busy=true] #orb:before{content:'';position:absolute;inset:-4px;border-radius:50%;border:2px solid transparent;border-top-color:#559cff;border-right-color:#559cff;animation:spin .85s linear infinite}
    @keyframes spin{to{transform:rotate(360deg)}}
    section[data-idle]:not(:hover):not(:has(:focus-visible)) #orb{opacity:var(--fade);transform:translateX(48%)}
    section.left[data-idle]:not(:hover):not(:has(:focus-visible)) #orb{transform:translateX(-48%)}
    nav,aside{position:absolute;border-radius:14px;padding:5px;right:calc(100% + 7px);width:max-content;max-width:calc(100vw - var(--size) - 20px)}
    nav{display:flex;align-items:center;top:50%;transform:translateY(-50%)}.left nav,.left aside{left:calc(100% + 7px);right:auto}
    nav:before{content:'';position:absolute;top:0;bottom:0;left:100%;width:8px}.left nav:before{left:auto;right:100%}nav button{padding:6px 8px}nav svg{width:17px;height:17px}
    aside{display:grid;gap:2px;min-width:165px;max-height:calc(100vh - 12px);overflow:auto}aside button{justify-content:flex-start;padding:8px 10px}
    aside{width:min(300px,calc(100vw - var(--size) - 25px));min-width:0;padding:8px;overscroll-behavior:contain;color-scheme:light dark}
    aside label{display:flex;gap:6px;align-items:center;padding:5px 8px;min-width:0;white-space:nowrap}
    aside select{margin-left:auto;max-width:193px;min-width:0;color:var(--blue);font:inherit;font-weight:600;text-overflow:ellipsis;background:var(--paper);border:0;border-radius:6px;padding:5px 2px;cursor:pointer}
    aside select:hover,aside select:focus{background:var(--hover)}aside option{color:var(--ink);background:var(--paper)}
    aside input{margin-left:auto;width:16px;height:16px;accent-color:#215dda;cursor:pointer}
    aside #retryFailed{color:var(--blue);background:var(--hover);justify-content:center}aside #panel{border-top:1px solid var(--edge);border-radius:0;margin-top:4px;color:var(--blue)}
    #applyChoice,#modelHint{font-size:12px;background:var(--hover);padding:7px 9px;border-radius:8px;overflow-wrap:anywhere}
    #applyChoice button{display:inline-flex;color:var(--blue);padding:4px 6px;margin-top:4px;font-weight:600}
    #applyChoice #later{font-weight:400;color:var(--ink)}aside>*{min-width:0}aside{grid-template-columns:minmax(0,1fr)}
    output{font-size:12px;padding:6px 10px 9px;margin-bottom:3px;border-bottom:1px solid var(--edge);overflow-wrap:anywhere}
    small{position:absolute;right:0;top:calc(100% + 9px);color:#fff;background:#20334f;padding:5px 10px;border-radius:7px;white-space:nowrap;font-size:12px}.left small{left:0;right:auto}.above small{top:auto;bottom:calc(100% + 9px)}
    @media(prefers-color-scheme:dark){section{--paper:#242d3b;--edge:#435166;--ink:#edf4ff;--blue:#a4caff;--hover:#334766}#orb{color:#a4caff}}
    @media(prefers-reduced-motion:no-preference){#orb,button{transition:background .16s,color .16s,opacity .2s,transform .2s}nav,aside{animation:enter .14s ease-out}@keyframes enter{from{opacity:0}}}
    @media(prefers-reduced-motion:reduce){[aria-busy=true] #orb:before{animation:none}}
    @media(max-width:275px){nav button{padding:5px 3px}nav{font-size:12px}}
  `;
  // Static markup only. Model responses and error strings are always textContent.
  const ui=document.createElement('section');
  ui.innerHTML=`<button id="orb" aria-label="译窗：翻译网页" aria-expanded="false"><svg viewBox="0 0 32 32" fill="none" stroke="currentColor" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3 8h16M11 4l1 4M7 9c2 6 5 9 9 11M16 8C14 16 9 20 4 22M16 28l6-15h1l6 15M18 23h9"/></svg></button>
    <nav hidden aria-label="阅读模式"><button data-mode="both">双语</button><button data-mode="only">译文</button><button data-mode="off">原文</button><button id="settings" aria-label="网页翻译设置" title="网页翻译设置"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="m9 4 1-2h4l1 2 3 2 2 .2 2 4-2 2v2l1.5 2-2 3.5-3-.1-2 1-1 2h-4l-1-2-2-1-3 .1-2-3.5L4 14v-3L2 9l2-3.5 2.5.1Z"/><circle cx="12" cy="12" r="3.5"/></svg></button><button id="more" aria-label="气泡选项">•••</button><small role="status"></small></nav>
    <aside hidden><output></output><button id="retryFailed" hidden>重试失败段落并继续</button>
      <label>网页模型<select id="webModel" disabled><option value="">跟随桌面端</option></select></label>
      <label>目标语言<select id="lang"></select></label>
      <label>本站单独设置<input id="siteScope" type="checkbox"></label>
      <label>本站仅用本地<input id="localOnly" type="checkbox"></label>
      <div id="modelHint" hidden></div>
      <div id="applyChoice" hidden><div id="applyText"></div><button id="retranslate">重新翻译本页</button><button id="later">下次生效</button></div>
      <label>此网站自动双语<input id="always" type="checkbox" disabled></label>
      <button id="panel">更多设置</button><button id="once">隐藏至刷新</button><button id="site">在此网站隐藏</button><button id="disable">关闭所有网页气泡</button></aside>`;
  root.append(css,ui);
  const $=s=>root.querySelector(s),orb=$('#orb'),nav=$('nav'),menu=$('aside');
  let saved={},state=reader.status(),drag,dragged=false,temporary=false,idle,closeTimer,offline=false,lastCheck=0;
  const options=yichuangOptions(root,{state:()=>state,restart:mode=>{close();act(mode,true);},defer:setting=>reader({kind:'deferWeb',setting}),layout:()=>{if(!menu.hidden)place();},
    connected:r=>{offline=!r?.model;update(state);},problem:message=>{$('output').textContent=message;}});
  async function siteAuto(enabled){
    const box=$('#always');box.disabled=true;
    const r=await chrome.runtime.sendMessage({kind:'siteAuto',enabled}).catch(()=>null);
    if(typeof r?.enabled==='boolean'){
      box.checked=r.enabled;box.disabled=false;
      if(enabled===true&&state.mode==='off')await act('both');
    }else{if(enabled!==undefined)box.checked=!enabled;$('output').textContent=r?.error||'请在扩展面板设置此网站。';}
  }
  $('#always').onchange=e=>{if(e.isTrusted)siteAuto(e.target.checked);};
  const dim=()=>{clearTimeout(idle);ui.removeAttribute('data-idle');idle=setTimeout(()=>ui.setAttribute('data-idle',''),3000);};
  function place(){
    if(drag)return;
    const size=Number(saved.bubbleSize)||40,left=saved.bubbleSide==='left';
    const y=Math.max(6,Math.min(innerHeight-size-6,(saved.bubbleY??.65)*innerHeight-size/2));
    ui.style.setProperty('--size',size+'px');ui.style.setProperty('--fade',saved.bubbleFade||.58);
    ui.classList.toggle('left',left);ui.classList.toggle('above',y>innerHeight-100);
    host.style.setProperty('left',(left?6:Math.max(6,document.documentElement.clientWidth-size-6))+'px','important');
    host.style.setProperty('top',y+'px','important');
    if(!menu.hidden)menu.style.top=Math.max(-y+5,Math.min(0,innerHeight-y-menu.offsetHeight-5))+'px';
  }
  function update(next){
    state=next;
    if(state.busy)offline=false;
    ui.dataset.mode=state.mode;ui.setAttribute('aria-busy',state.busy);ui.toggleAttribute('data-problem',!!state.error||!!state.failed||offline);
    const hint=state.error?'翻译失败，点击重试':offline&&state.mode==='off'?'请打开译窗桌面端':state.mode==='off'?'点击翻译 · 拖动移位':yichuangProgress(state);
    $('#retryFailed').hidden=!state.failed;$('#retryFailed').disabled=state.busy;
    $('output').title=state.reason||'';
    $('small').textContent=hint;$('output').textContent=state.error||hint;
    orb.setAttribute('aria-label','译窗：'+(state.mode==='off'?hint:'恢复原文，'+hint));
    for(const b of nav.querySelectorAll('[data-mode]'))b.setAttribute('aria-pressed',b.dataset.mode===state.mode);
    if(!menu.hidden)options.draw();
  }
  function close(){nav.hidden=menu.hidden=true;orb.setAttribute('aria-expanded','false');clearTimeout(closeTimer);dim();}
  function expand(settings=false){
    if(drag)return;
    clearTimeout(closeTimer);dim();orb.setAttribute('aria-expanded','true');
    nav.hidden=settings;menu.hidden=!settings;place();
    if(settings){options.refresh();siteAuto();}
    else if(!state.busy&&Date.now()-lastCheck>15000){
      lastCheck=Date.now();
      chrome.runtime.sendMessage({kind:'modelStatus'}).then(r=>{offline=!r?.model;update(state);}).catch(()=>{});
    }
  }
  function reveal(){
    if(document.fullscreenElement||temporary||!saved.bubble||saved[siteKey]){close();host.remove();return;}
    if(!host.isConnected)document.documentElement.append(host);
    place();dim();
  }
  async function refresh(){saved=await chrome.storage.local.get(['bubble','bubbleY','bubbleSide','bubbleSize','bubbleFade',siteKey]);reveal();}
  async function act(mode,restart=false){
    const {lang='简体中文',style}=await chrome.storage.local.get(['lang','style']);
    reader({mode,lang,style,restart});
    if(!ui.matches(':hover'))close();
  }
  orb.onpointerdown=e=>{
    if(!e.isTrusted||e.button!==0||!e.isPrimary)return;
    dragged=false;drag={id:e.pointerId,x:e.clientX,y:e.clientY};orb.setPointerCapture(e.pointerId);
  };
  orb.onpointermove=e=>{
    if(!drag||drag.id!==e.pointerId)return;
    if(!dragged&&Math.hypot(e.clientX-drag.x,e.clientY-drag.y)<5)return;
    dragged=true;close();const r=ui.offsetWidth/2;
    host.style.setProperty('left',Math.max(0,Math.min(innerWidth-r*2,e.clientX-r))+'px','important');
    host.style.setProperty('top',Math.max(0,Math.min(innerHeight-r*2,e.clientY-r))+'px','important');
  };
  orb.onpointerup=e=>{
    if(!drag||drag.id!==e.pointerId)return;
    drag=null;if(!dragged)return;
    const pos={bubbleSide:e.clientX<innerWidth/2?'left':'right',bubbleY:Math.max(0,Math.min(1,e.clientY/innerHeight))};
    Object.assign(saved,pos);place();chrome.storage.local.set(pos);
  };
  orb.onlostpointercapture=()=>{if(drag){drag=null;place();}};
  orb.onclick=e=>{if(e.isTrusted&&(!dragged||!e.detail))act(state.mode!=='off'?'off':state.error?state.failedMode:'both');};
  orb.oncontextmenu=e=>{e.preventDefault();expand(true);};
  ui.onpointerenter=()=>{if(menu.hidden)expand();else clearTimeout(closeTimer);};
  ui.onpointerleave=()=>{clearTimeout(closeTimer);closeTimer=setTimeout(()=>{if(!menu.querySelector('select:focus')&&$('#applyChoice').hidden)close();},450);};
  document.addEventListener('pointerdown',e=>{if(!menu.hidden&&!e.composedPath().includes(host))close();},true);
  ui.onpointermove=()=>{if(!drag&&nav.hidden&&menu.hidden)expand();};
  ui.onfocusin=()=>{if(menu.hidden)expand();};
  ui.onfocusout=e=>{if(e.relatedTarget&&!ui.contains(e.relatedTarget))close();};
  ui.onkeydown=e=>{if(e.key==='Escape'){orb.focus();close();}if(e.key==='ArrowDown'&&e.target===orb){expand();nav.querySelector('button').focus();}};
  for(const b of nav.querySelectorAll('[data-mode]'))b.onclick=e=>{if(e.isTrusted)act(b.dataset.mode);};
  $('#settings').onclick=$('#more').onclick=()=>{expand(true);};
  $('#panel').onclick=async e=>{
    if(!e.isTrusted)return;
    const res=await chrome.runtime.sendMessage({kind:'openPanel'}).catch(()=>null);
    if(res?.ok)close();else{expand(true);$('output').textContent='请点击浏览器工具栏中的译窗图标打开面板。';place();}
  };
  $('#retryFailed').onclick=e=>{if(e.isTrusted){reader({kind:'retryFailed'});close();}};
  $('#once').onclick=()=>{temporary=true;reveal();};
  $('#site').onclick=()=>chrome.storage.local.set({[siteKey]:true});
  $('#disable').onclick=async()=>{const r=await chrome.runtime.sendMessage({kind:'disableBubble'});if(r?.error)$('output').textContent=r.error;};
  chrome.storage.onChanged.addListener((changes,area)=>{
    if(area==='local'&&!menu.hidden&&(changes.webModel||changes.lang||changes['siteRoute:'+location.hostname]||changes['localOnly:'+location.hostname]))options.refresh();
    if(area==='local'&&Object.keys(changes).some(k=>k===siteKey||k.startsWith('bubble'))){if(changes.bubble?.newValue)temporary=false;refresh();}
  });
  chrome.runtime.onMessage.addListener(q=>{if(q.kind==='showBubble'){temporary=false;refresh();}});
  document.addEventListener('fullscreenchange',reveal);addEventListener('resize',place);
  globalThis.yichuangBubble={update,refresh};update(state);refresh();
})();
