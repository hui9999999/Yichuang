(() => {
  if (globalThis.yichuangSelection) return;
  globalThis.yichuangSelection = true;
  const languages = ['简体中文','自动互译','英语','日语','韩语','繁体中文','法语','德语','西班牙语','俄语','意大利语','葡萄牙语'];
  const editable = 'input,textarea,select,[contenteditable]:not([contenteditable=false]),[role=textbox],[role=searchbox]';
  let active = false, language = '简体中文', panel, follow, timer, pointer, generation=0;
  const cards=new Map();
  const css = `
    * {box-sizing:border-box}
    section {display:flex;flex-direction:column;max-height:calc(100vh - 24px);overflow:hidden;
      color:var(--ink);background:var(--paper);border:1px solid var(--edge);border-radius:15px;
      box-shadow:0 10px 38px #0b203731,0 2px 6px #0b203714;color-scheme:light dark;
      font:14px/1.5 'Segoe UI','Microsoft YaHei UI',sans-serif;text-align:left}
    header,footer,button {display:flex;align-items:center}
    header {position:relative;margin:0 15px;gap:5px;min-height:56px;border-bottom:1px solid var(--edge);
      cursor:grab;touch-action:none;user-select:none}
    header:active {cursor:grabbing}
    header::before {content:'';position:absolute;top:5px;left:50%;transform:translateX(-50%);
      width:26px;height:3px;border-radius:2px;background:#cbd6e0}
    strong {font-size:16px;font-weight:600;margin-right:auto;white-space:nowrap}
    svg {flex:none;display:block;width:18px;height:18px;stroke:currentColor;stroke-linecap:round;stroke-linejoin:round;fill:none;stroke-width:1.8}
    header>svg {color:var(--accent);width:22px;height:22px;margin-right:2px}
    button,select {font:inherit;color:inherit;background:transparent;border:none;border-radius:7px;padding:0 7px;height:32px;cursor:pointer}
    button {justify-content:center;gap:6px;white-space:nowrap}
    select,footer button {background:var(--panel)}
    button:hover,select:hover,button[aria-pressed=true] {background:var(--selected);color:var(--accent)}
    button:focus-visible,select:focus-visible {outline:2px solid var(--accent);outline-offset:1px}
    article {overflow:auto;overscroll-behavior:contain;max-height:48vh;padding:14px 18px 12px;white-space:pre-wrap;
      overflow-wrap:anywhere;font-size:17px;line-height:1.7;user-select:text;cursor:text}
    article[aria-busy=true] {color:var(--muted)}
    footer {justify-content:flex-end;gap:10px;padding:7px 15px 13px;user-select:none}
    footer button {padding:0 11px;color:var(--accent)}
    small {font-size:12px;color:var(--muted);overflow:hidden;white-space:nowrap;text-overflow:ellipsis;margin-right:auto}
    aside {overflow:auto;white-space:pre-wrap;overflow-wrap:anywhere;padding:8px 18px;max-height:22vh;border-top:1px solid var(--edge)}
    footer {gap:5px;flex-shrink:0;flex-wrap:wrap} footer button {padding:0 6px} footer small{flex:1;min-width:0}
    footer select {width:88px;padding:0 3px;font-size:13px} footer button {font-size:13px}
    nav {position:absolute;right:13px;top:46px;background:var(--paper);padding:5px;box-shadow:0 3px 16px #0b20372b;
      border:1px solid var(--edge);border-radius:9px;z-index:1}
    nav button {width:100%;justify-content:flex-start}
    section.fixed {height:100%}
    section.fixed article {flex:1;max-height:none}
    section.fixed footer {padding-right:24px}

    section{--ink:#17253a;--paper:#fff;--muted:#5f7187;--edge:#e0e7f0;--accent:#235fe5;--selected:#eaf1ff;--panel:#f5f7fa;border-radius:16px}
    header{margin:0 14px;min-height:49px}strong{font-size:14px}header>svg{width:19px;height:19px}header button{padding:0 6px}header select{max-width:115px}
    footer button{color:var(--ink)}footer button[aria-pressed=true],footer button[aria-label="复制译文"]{background:var(--selected);color:var(--accent)}footer small{flex-basis:100%;font-size:12px}
    footer select{margin-right:auto;width:96px}select{border:1px solid var(--edge)}option{background:var(--paper);color:var(--ink)}
    @supports (appearance:base-select){select,::picker(select){appearance:base-select}::picker(select){padding:5px;border:1px solid var(--edge);border-radius:12px;background:var(--paper);color:var(--ink);box-shadow:0 7px 22px #10294825}option{padding:7px 10px;border-radius:7px}option:hover,option:checked{background:var(--selected);color:var(--accent)}}
    @media(prefers-color-scheme:dark){section{--ink:#e4edf9;--paper:#292f36;--muted:#b4c4da;--edge:#414e60;--panel:#202429;--accent:#91c5ff;--selected:#394c63}}
    @media(prefers-reduced-motion:no-preference){section,nav,aside:not([hidden]){animation:reveal .15s ease-out}button,select{transition:color .12s,background .12s,transform .12s}button:active{transform:scale(.95)}@keyframes reveal{from{opacity:.3;transform:translateY(3px)}to{opacity:1;transform:translateY(0)}}}
    [hidden] {display:none}
    @media(max-width:340px){header{margin:0 7px;gap:2px}header>svg{display:none}button,select{padding:0 4px}}
  `;
  const icons = {
    translate:'M3 5h12M9 2v3M12 5c-1 6-4 10-9 12M6 9c1 3 3 5 6 7M13 21l4.5-12L22 21M15 17h5',
    pin:'M15 3l6 6-3 1-5 5-1 5-8-8 5-1 5-5zM8 16l-5 5',
    close:'M5 5l14 14M5 19L19 5',
    copy:'M9 8h11v13H9zM15 5V3H4v13h2'
  };
  function add(parent,tag,text){
    const el=document.createElement(tag);
    if(text)el.textContent=text;
    parent.append(el);return el;
  }
  function icon(parent,name){
    const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
    svg.setAttribute('viewBox','0 0 24 24');svg.setAttribute('aria-hidden','true');
    const path=document.createElementNS(svg.namespaceURI,'path');path.setAttribute('d',icons[name]);
    svg.append(path);parent.append(svg);
  }
  function button(parent,name,label){
    const el=add(parent,'button');el.type='button';el.title=label;el.setAttribute('aria-label',label);
    icon(el,name);return el;
  }
  function close(state){
    if(!state)return;
    if(panel===state)panel=null;
    if(follow===state)follow=null;
    clearTimeout(state.copyTimer);++state.revision;cards.delete(state.host);state.host.remove();
  }
  function closeAll(){
    ++generation;clearTimeout(timer);pointer=null;
    for(const state of cards.values())close(state);
  }
  function move({host},x,y){
    host.style.left=Math.max(10,Math.min(x,innerWidth-host.offsetWidth-10))+'px';
    host.style.top=Math.max(10,Math.min(y,innerHeight-host.offsetHeight-10))+'px';
  }
  function place(state){
    const {host,anchor,manual}=state;
    if(manual)return move(state,host.offsetLeft,host.offsetTop);
    const above=anchor.top-10-host.offsetHeight, below=anchor.bottom+10;
    const useAbove=below+host.offsetHeight>innerHeight-10 && anchor.top>innerHeight-anchor.bottom;
    move(state,anchor.left-12,useAbove?above:below);
  }
  function resize(){for(const state of cards.values())place(state);}
  function setPin(state,mode){
    const {host,box,pin,heading,menu}=state;
    menu.hidden=true;
    if(follow===state)follow=null;
    if(panel===state)panel=null;
    if(mode==='follow'){
      if(follow)setPin(follow,'content');
      follow=state;
    }else if(!mode){close(panel);panel=state;}
    if(mode&&!state.mode){
      host.style.height=Math.max(165,host.offsetHeight)+'px';
      host.style.resize='both';host.style.overflow='hidden';
      host.style.minWidth='min(320px,calc(100vw - 20px))';host.style.minHeight='min(165px,calc(100vh - 24px))';
    }else if(!mode){
      for(const key of ['height','resize','overflow','minWidth','minHeight'])host.style[key]='';
    }
    state.mode=mode;state.manual=true;
    heading.textContent=mode==='content'?'固定内容':mode==='follow'?'连续翻译':'翻译';
    box.classList.toggle('fixed',!!mode);
    pin.setAttribute('aria-pressed',String(!!mode));
    pin.title=mode?'解除固定 · 右键切换模式':'固定内容 · 右键选择连续翻译';
    pin.setAttribute('aria-label',mode?'解除固定':'固定内容');
    place(state);
  }
  function create(){
    const host=document.createElement('div');host.dataset.ycResult='selection';host.translate=false;
    host.style.cssText='all:initial;position:fixed;z-index:2147483647;display:block;width:min(440px,calc(100vw - 20px));direction:ltr;max-width:calc(100vw - 20px);max-height:calc(100vh - 24px);';
    const root=host.attachShadow({mode:'closed'});add(root,'style',css);
    const box=add(root,'section');box.setAttribute('role','dialog');box.setAttribute('aria-label','划词翻译');box.lang='zh-CN';
    const bar=add(box,'header');icon(bar,'translate');const heading=add(bar,'strong','翻译');
    const target=add(bar,'select');target.setAttribute('aria-label','目标语言');
    for(const name of languages)target.add(new Option(name,name));
    target.value=language;
    const pin=button(bar,'pin','固定内容');pin.setAttribute('aria-pressed','false');
    pin.title='固定内容 · 右键选择连续翻译';
    const menu=add(box,'nav');menu.hidden=true;
    const keep=add(menu,'button','固定内容，保留这条译文');
    const next=add(menu,'button','固定位置，连续翻译');
    button(bar,'close','关闭').onclick=()=>close(state);
    const output=add(box,'article');output.setAttribute('aria-live','polite');output.dir='auto';
    const raw=add(box,'div');raw.hidden=true;raw.style.cssText='white-space:pre-wrap;max-height:18vh;overflow:auto;overflow-wrap:anywhere;font-size:13px;color:var(--muted);margin:0 18px 8px';
    const original=add(bar,'button','原文');bar.insertBefore(original,pin);
    original.onclick=()=>{raw.hidden=!raw.hidden;raw.textContent=raw.hidden?'':state.text;original.textContent=raw.hidden?'原文':'收起';place(state);};
    const other=add(box,'aside');other.hidden=true;
    const footer=add(box,'footer'),status=add(footer,'small');status.setAttribute('role','status');
    const style=add(footer,'select');style.setAttribute('aria-label','翻译风格');
    for(const name of ['自然流畅','忠实直译','文学润色','口语交流','专业技术','商务正式','自定义'])style.add(new Option(name,name));
    const polish=add(footer,'button','本地润色');
    const refine=add(footer,'button'),compare=add(footer,'button','对照');refine.hidden=compare.hidden=true;
    const copy=button(footer,'copy','复制译文');copy.append('复制');
    const state={host,box,pin,heading,menu,target,output,copy,status,raw,original,refine,compare,other,style,polish,manual:false,revision:0};
    cards.set(host,state);
    target.onchange=()=>translate(state);
    style.onchange=()=>translate(state,true);
    async function alternative(key){
      if(state[key]){state.last=key;state.current=state.current===key?'first':key;renderVersions(state);return;}
      const ticket=++state.revision,local=key==='polished';
      refine.disabled=polish.disabled=style.disabled=true;
      const trigger=local?polish:refine;trigger.textContent=local?'润色中…':'精译中…';
      try{
        const reply=await chrome.runtime.sendMessage({kind:'translate',action:local?'polish':'refine',text:state.text,target:target.value,style:style.value,draft:local?state.first.text:undefined});
        if(state.revision!==ticket)return;
        if(!reply?.text)throw Error(reply?.error||'翻译失败');
        state[key]=reply;state.last=state.current=key;renderVersions(state);
      }catch(e){if(state.revision===ticket){renderVersions(state);status.title=status.textContent=e.message;}}
      finally{if(state.revision===ticket)refine.disabled=polish.disabled=style.disabled=false;}
    }
    polish.onclick=()=>alternative('polished');refine.onclick=()=>alternative('second');
    compare.onclick=()=>{other.hidden=!other.hidden;renderVersions(state);};
    pin.onclick=()=>setPin(state,state.mode?null:'content');
    pin.oncontextmenu=e=>{e.preventDefault();e.stopPropagation();menu.hidden=!menu.hidden;};
    keep.onclick=()=>setPin(state,'content');next.onclick=()=>setPin(state,'follow');
    box.onpointerdown=e=>{if(!menu.contains(e.target)&&!pin.contains(e.target))menu.hidden=true;};
    copy.onclick=async()=>{
      try{await navigator.clipboard.writeText(output.textContent);copy.lastChild.textContent='已复制';clearTimeout(state.copyTimer);state.copyTimer=setTimeout(()=>{copy.lastChild.textContent='复制';},1450);}
      catch{status.textContent='请选中译文后手动复制';}
    };
    bar.onpointerdown=e=>{
      if(e.button!==0||e.target.closest('button,select'))return;
      const dx=e.clientX-host.offsetLeft,dy=e.clientY-host.offsetTop;
      bar.setPointerCapture(e.pointerId);state.manual=true;
      bar.onpointermove=ev=>move(state,ev.clientX-dx,ev.clientY-dy);
      bar.onlostpointercapture=()=>{bar.onpointermove=null;};
    };
    document.documentElement.append(host);return state;
  }
  function renderVersions(state){
    const {first,second,polished,output,other,status,compare,refine,polish}=state;
    const current=state[state.current],alternative=state.current==='first'?state[state.last]:first;
    polish.textContent=polished?(state.current==='polished'?'查看初译':'查看润色'):'本地润色';
    polish.hidden=state.style.hidden=false;polish.setAttribute('aria-pressed',String(state.current==='polished'));refine.setAttribute('aria-pressed',String(state.current==='second'));
    output.textContent=current.text;status.title=status.textContent=current.model||'';
    compare.hidden=!second&&!polished;compare.textContent=other.hidden?'对照':'收起';
    refine.hidden=!first.refiner;
    refine.title=second?'切换版本':'将原文交给 '+first.refiner;
    refine.textContent=second?(state.current==='second'?'查看初译':'查看精译'):(first.refiner?.startsWith('云端')?'云端精译':'本地精译');
    other.textContent=other.hidden?'':alternative.model+'\n'+alternative.text;
    place(state);
  }
  async function translate(state,restyle=false){
    const ticket=++state.revision;
    const {text,output,target,copy,status}=state;
    if(!restyle){state.raw.hidden=true;state.raw.textContent='';state.original.textContent='原文';}
    const old=restyle?{first:state.first,second:state.second,polished:state.polished,current:state.current,last:state.last,collapsed:state.other.hidden}:null;
    state.first=state.second=state.polished=null;state.current='first';state.last='second';
    state.refine.disabled=state.polish.disabled=state.style.disabled=false;state.polish.hidden=state.style.hidden=true;
    state.refine.hidden=state.compare.hidden=state.other.hidden=true;state.other.textContent='';
    status.textContent='';copy.hidden=true;output.setAttribute('aria-busy','true');
    output.textContent='正在翻译…';place(state);
    try{
      if(text.length>16000)throw Error('选区超过 16000 个字符，请分段选择。');
      const result=await chrome.runtime.sendMessage({kind:'translate',action:'quick',text,target:target.value,style:restyle?state.style.value:undefined});
      if(ticket!==state.revision)return;
      if(!result?.text)throw Error(result?.error||'请先打开译窗桌面端。');
      state.style.value=result.style||(restyle?state.style.value:'自然流畅');
      state.first=result;renderVersions(state);copy.hidden=false;
    }catch(error){
      if(ticket!==state.revision)return;
      if(old){Object.assign(state,old);state.other.hidden=old.collapsed;state.style.value=old.first.style||'自然流畅';renderVersions(state);copy.hidden=false;status.title=status.textContent=error.message;}
      else output.textContent=chrome.runtime.id?error.message:'扩展已更新，请刷新网页。';
    }
    output.scrollTop=0;output.setAttribute('aria-busy','false');place(state);
  }
  function blocked(node){
    const el=node?.nodeType===1?node:node?.parentElement;
    return !!el&&(el.isContentEditable||el.closest(editable)||el.matches('[data-yc-result="bubble"],[data-yc-result="tools"]')||el.closest('[data-yc-result=input]')||cards.has(el));
  }
  function down(e){
    if(!chrome.runtime.id){configure(false);return;}
    if(!e.isTrusted||!e.isPrimary||e.button!==0)return;
    ++generation;clearTimeout(timer);pointer=null;
    for(const state of cards.values())if(state.host!==e.target)state.menu.hidden=true;
    if(cards.has(e.target))return;
    close(panel);
    if(!e.composedPath().some(blocked))pointer=e.pointerId;
  }
  function up(e){
    if(!e.isTrusted||pointer!==e.pointerId||e.button!==0)return;
    pointer=null;
    if(e.composedPath().some(blocked))return;
    const released=Math.round(performance.timeOrigin+e.timeStamp),ticket=++generation;
    timer=setTimeout(async()=>{
      const selection=getSelection();
      if(!active||!selection?.rangeCount||selection.isCollapsed||blocked(document.activeElement)||
         blocked(selection.anchorNode)||blocked(selection.focusNode))return;
      const range=selection.getRangeAt(0),text=selection.toString().trim();
      if(!text||!range.getClientRects().length)return;
      const parent=range.commonAncestorContainer;
      if(parent.nodeType===1&&[...parent.querySelectorAll(editable)].some(n=>range.intersectsNode(n)))return;
      if(document.hidden||!document.hasFocus())return;
      const decision=await chrome.runtime.sendMessage({kind:'claimGesture',released}).catch(()=>null);
      if(!decision?.web||ticket!==generation||!active||document.hidden||!document.hasFocus()||
         selection.isCollapsed||!selection.rangeCount||selection.getRangeAt(0)!==range||selection.toString().trim()!==text)return;
      const state=follow??(panel??=create());
      state.anchor=range.getBoundingClientRect();state.text=text;translate(state);
    },15);
  }
  function key(e){
    if(e.key!=='Escape')return;
    ++generation;clearTimeout(timer);pointer=null;
    for(const state of cards.values())if(!state.menu.hidden){state.menu.hidden=true;return;}
    close(panel);
  }
  function scroll(e){if(!cards.has(e.target)){++generation;clearTimeout(timer);close(panel);}}
  function configure(enabled){
    if(active===enabled)return;
    active=enabled;
    if(!enabled)closeAll();
    for(const [type,fn] of Object.entries({pointerdown:down,pointerup:up,keydown:key,scroll,resize,pagehide:closeAll})){
      window[enabled?'addEventListener':'removeEventListener'](type,fn,true);
    }
  }
  chrome.storage.onChanged.addListener((changes,area)=>{
    if(area!=='local')return;
    if(changes.lang||changes[siteKey])readSettings();
    if(changes.selectionAuto)configure(!!changes.selectionAuto.newValue);
  });
  const siteKey='siteRoute:'+location.hostname;
  async function readSettings(){
    const settings=await chrome.storage.local.get(['selectionAuto','lang',siteKey]);
    language=settings[siteKey]?.lang||settings.lang||'简体中文';configure(!!settings.selectionAuto);
  }
  readSettings();
})();
