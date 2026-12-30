// Runs in the extension's isolated world. Only an explicit action snapshots text.
(() => {
  if(globalThis.yichuangInput)return;
  const host=location.hostname,site='inputTarget:'+host,blocked='inputBlocked:'+host,only='localOnly:'+host;
  const keys=['inputAuto','inputDirect','inputTarget','inputModel','inputStyle',site,blocked,only];
  const languages=['自动互译','简体中文','英语','日语','韩语','繁体中文','法语','德语','西班牙语','俄语','意大利语','葡萄牙语'];
  const styles=['自然流畅','口语交流','礼貌表达','商务正式','简洁直接','专业技术','忠实直译'];
  let prefs={},field,snapshot,job,composing=false,idle,drag,moved,offset,revision=0,readId,anchor,observer,hiddenFor,typing;
  const root=document.createElement('div');root.dataset.ycResult='input';root.translate=false;
  root.style.cssText='all:initial!important;position:fixed!important;display:block!important;z-index:2147483647!important;width:max-content!important;height:auto!important;inset:auto!important;color-scheme:light dark!important';
  const shadow=root.attachShadow({mode:'closed'});
  shadow.innerHTML=`<style>
    *{box-sizing:border-box} [hidden]{display:none!important}section{--p:#fff;--ink:#172946;--sub:#607492;--edge:#dce5f1;--hover:#eff5ff;--blue:#215dd7;font:14px/1.55 'Segoe UI','Microsoft YaHei UI',sans-serif;color:var(--ink);letter-spacing:normal;direction:ltr}
    button,select,textarea{appearance:none;color:inherit;font:inherit;outline:none;border:0}button,select{border-radius:8px;background:transparent;padding:6px 9px;cursor:pointer;white-space:nowrap}button:hover,select:hover{background:var(--hover);color:var(--blue)}:focus-visible{box-shadow:0 0 0 2px #76a8ff}button:disabled,select:disabled{opacity:.48;cursor:default}
    #orb{height:32px;min-width:32px;padding:0 8px;border:1px solid var(--edge);border-radius:11px;box-shadow:0 3px 12px #132f5b22;background:var(--p);color:var(--blue);touch-action:none;font-weight:650}#orb.idle:not(:hover):not(:focus){opacity:.43}#orb:hover{background:var(--hover);border-color:var(--blue)}
    article{width:min(var(--width,280px),calc(100vw - 16px));max-height:calc(100vh - 16px);overflow:auto;overscroll-behavior:contain;padding:8px 10px 9px;border:1px solid var(--edge);border-radius:14px;background:var(--p);box-shadow:0 6px 22px #102b5521,0 2px 5px #102b550c}
    header,footer,aside{display:flex;align-items:center;gap:3px;font-size:13px}header{align-items:flex-start;margin-bottom:6px}header button,footer button{width:27px;height:28px;padding:0;display:grid;place-items:center;color:var(--sub)}svg{width:16px;height:16px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
    #close{margin-left:auto}#more[aria-expanded=true],#read[aria-pressed=true]{background:var(--hover);color:var(--blue)}select{appearance:auto;background:var(--hover);color:var(--blue);padding:3px 5px;min-width:0;max-width:110px;height:29px}option{background:var(--p);color:var(--ink)}
    textarea{resize:none;background:var(--p);flex:1;min-width:0;height:30px;max-height:min(208px,37vh);padding:3px 4px;line-height:24px;font-size:16px;border-radius:6px;display:block;overflow-y:auto;margin:0}
    aside,small{color:var(--sub);font-size:12px;overflow-wrap:anywhere}aside{border-top:1px solid var(--edge);margin-top:8px;padding-top:7px;flex-wrap:wrap}#info{width:100%;padding:1px 3px}small{display:block;padding:0 4px 6px}small:empty{display:none}#mute{margin-left:auto;padding:3px 5px}footer{flex-wrap:wrap}#apply,#undo{margin-left:auto;width:auto;background:#215dd7;color:#fff;font-weight:600;padding:0 12px}#apply:hover,#undo:hover{background:#174ec2}
    @media(prefers-reduced-motion:no-preference){button{transition:opacity .22s,background .15s}article{animation:in .13s ease-out}@keyframes in{from{opacity:0;transform:translateY(3px)}}}
    @media(prefers-color-scheme:dark){section{--p:#202a39;--ink:#edf4ff;--sub:#b2c1da;--edge:#3e506a;--hover:#2e405d;--blue:#96bdff}}
  </style><section><button id="orb" type="button" aria-label="输入翻译" title="拖动调整位置 · 右键隐藏">译</button>
  <article hidden role="dialog" aria-label="输入翻译">
  <header><textarea rows="1" id="draft" aria-label="可编辑译文" spellcheck="false" placeholder="正在翻译…"></textarea><button id="close"></button></header>
  <small id="notice"></small><small id="note" role="status"></small>
  <footer><select id="language" aria-label="本站目标语言"></select><button id="retry"></button><button id="read"></button><button id="copy"></button><button id="more" aria-controls="details" aria-expanded="false"></button><button id="apply">替换</button><button id="undo" hidden>撤销</button></footer>
  <aside id="details" hidden><select id="style" aria-label="表达风格"></select><button id="mute" title="可在扩展的输入翻译设置中恢复">本站停用</button><span id="info"></span></aside></article></section>`;
  const $=s=>shadow.querySelector(s),orb=$('#orb'),card=$('article'),draft=$('#draft'),note=$('#note'),language=$('#language'),style=$('#style');
  function icon(id,label,path){
    const b=$(id);b.title=label;b.setAttribute('aria-label',label);
    b.innerHTML=`<svg aria-hidden="true" viewBox="0 0 24 24"><path d="${path}"/></svg>`;
  }
  function paintRead(){
    icon('#read',readId?'停止朗读':'朗读译文',readId?'M6 6h12v12H6z':'M3 9h4l5-4v14l-5-4H3z M16 9q3 3 0 6 M19 6q6 6 0 12');
    $('#read').setAttribute('aria-pressed',String(!!readId));
  }
  icon('#close','关闭','M6 6l12 12 M6 18L18 6');icon('#copy','复制译文','M9 9h11v12H9z M15 6V3H4v12h2');
  icon('#retry','重译','M20 11a8 8 0 1 0-2 7 M20 5v6h-6');icon('#more','更多选项','M4 12h1 M11.5 12h1 M19 12h1');paintRead();
  function details(open){$('#details').hidden=!open;$('#more').setAttribute('aria-expanded',String(open));place();}
  $('#more').onclick=()=>details($('#details').hidden);
  function fit(){
    if(card.hidden||draft.hidden||!root.isConnected)return;
    const n=draft.value.slice(0,50).replace(/[^\x00-\xff]/g,'xx').length;
    card.style.setProperty('--width',Math.min(360,Math.max(280,64+n*8))+'px');
    const scroll=draft.scrollTop;draft.style.height='0px';draft.style.height=Math.max(30,draft.scrollHeight)+'px';draft.scrollTop=scroll;place();
  }
  for(const x of languages)language.add(new Option(x,x));for(const x of styles)style.add(new Option(x,x));
  // randomUUID is unavailable in non-secure HTTP documents.
  const requestId=()=>crypto.randomUUID?.()||'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g,c=>{
    const n=crypto.getRandomValues(new Uint8Array(1))[0]&15;return (c==='x'?n:(n&3)|8).toString(16);
  });
  const rich=f=>f?.isContentEditable;
  const current=()=>{let f=document.activeElement;while(f?.shadowRoot?.activeElement)f=f.shadowRoot.activeElement;while(rich(f?.parentElement))f=f.parentElement;return f;};
  function eligible(f){
    if(!f?.isConnected||f===root||f.closest('[inert],[aria-disabled=true],[aria-readonly=true],[contenteditable=false],[data-yc-result]'))return false;
    if(!(rich(f)||f instanceof HTMLTextAreaElement||f instanceof HTMLInputElement&&['text','search'].includes(f.type))||f.readOnly||f.matches(':disabled'))return false;
    const meta=['autocomplete','aria-label','placeholder','name','id','inputmode'].map(k=>f.getAttribute(k)||'').join(' ')
      +' '+Array.from(f.labels||[],l=>l.textContent.slice(0,160)).join(' ')
      +' '+(f.getAttribute('aria-labelledby')||'').split(/\s+/).map(k=>k&&f.getRootNode().getElementById(k)?.textContent.slice(0,160)).join(' ');
    return !/pass(?:word|code|wd)|secret|token|one.?time|otp|captcha|verif(?:ication|y).?code|cc-|credit.?card|card.?number|cv[cv]|cvc|pin.?code|(?:^|\s)pin\b|numeric|密钥|密码|验证码|校验码|动态码|卡号|银行卡|信用卡|支付|安全码/i.test(meta)&&!f.closest('[data-private],[data-sensitive]');
  }
  const shown=f=>eligible(f)&&f.getClientRects().length&&f.checkVisibility({checkOpacity:true,checkVisibilityCSS:true});
  const hasContent=f=>/[^\s\u200b-\u200d\ufeff\ufffc]/u.test(rich(f)?f.innerText:f.value);
  let clearWatcher,slide;
  function unmount(){clearInterval(clearWatcher);clearWatcher=null;slide?.cancel();slide=null;root.remove();}
  function watchClear(){
    // Some chat sites reset .value or replace the editor without an input event.
    if(clearWatcher||!card.hidden)return;
    clearWatcher=setInterval(()=>{
      if(!card.hidden||!root.isConnected){clearInterval(clearWatcher);clearWatcher=null;return;}
      if(field!==current()||!shown(field)||!hasContent(field)||document.hidden)close();
    },300);
  }
  // A plain input has no DOM Range. Use the same line layout in a temporary
  // mirror inside the closed shadow, never add draft text to the host page.
  function caret(f,a){
    if(rich(f)){
      const sel=f.getRootNode().getSelection?.()||getSelection();
      if(!sel?.rangeCount||!f.contains(sel.focusNode))return;
      const range=sel.getRangeAt(0).cloneRange();range.collapse(false);
      const r=range.getClientRects()[0]||[...sel.getRangeAt(0).getClientRects()].at(-1);
      if(r?.height)return {x:r.right,y:r.top,h:r.height,over:range.endOffset<range.endContainer.length};
      return;
    }
    const end=f.selectionEnd;if(end==null||f.value.length>16000||!f.offsetWidth)return;
    const css=getComputedStyle(f),single=f instanceof HTMLInputElement;
    const mirror=document.createElement('div'),marker=document.createElement('span');
    mirror.style.cssText='position:fixed;visibility:hidden;pointer-events:none;left:0;top:0;margin:0;border:0;box-sizing:border-box;';
    for(const prop of ['font','fontKerning','fontStretch','fontVariant','letterSpacing','wordSpacing','textIndent','textAlign','textTransform','direction','lineHeight','tabSize','padding','wordBreak','overflowWrap'])mirror.style[prop]=css[prop];
    // Edge search inputs may already include padding in clientLeft and
    // exclude it from clientWidth. Avoid counting that inset twice.
    if(single){
      mirror.style.paddingLeft=Math.max(0,parseFloat(css.paddingLeft)+parseFloat(css.borderLeftWidth)-f.clientLeft)+'px';
      mirror.style.paddingRight=Math.max(0,parseFloat(css.paddingRight)+parseFloat(css.borderRightWidth)-(f.offsetWidth-f.clientWidth-f.clientLeft))+'px';
    }
    mirror.style.width=f.clientWidth+'px';mirror.style.whiteSpace=single?'pre':css.whiteSpace;
    marker.textContent=f.value.slice(end)||'\u200b';mirror.append(f.value.slice(0,end),marker);shadow.append(mirror);
    try{
      const r=marker.getClientRects()[0];if(!r)return;
      const sx=a.width/f.offsetWidth,sy=a.height/f.offsetHeight;
      const x=a.left+(f.clientLeft+(css.direction==='rtl'?r.right:r.left)-f.scrollLeft)*sx;
      const y=single?a.top+(a.height-r.height*sy)/2:a.top+(f.clientTop+r.top-f.scrollTop)*sy;
      return {x,y,h:r.height*sy,over:end<f.value.length,rtl:css.direction==='rtl'};
    }finally{mirror.remove();}
  }
  function place(){
    if(!root.isConnected)return;
    const a=anchor?.isConnected?anchor.getBoundingClientRect():null;
    if(card.hidden&&(!a||a.bottom<0||a.top>innerHeight||a.right<0||a.left>innerWidth)){unmount();return;}
    if(card.hidden&&!drag&&orb.matches(':hover')&&Number.isFinite(parseFloat(root.style.left)))return;
    const w=root.offsetWidth,h=root.offsetHeight,pad=8;
    let x=a?a.right-w:innerWidth-w-16,y=a?a.top-h-pad:innerHeight-h-16;
    if(a&&y<pad)y=a.bottom+pad;
    if(!card.hidden&&a){
      const point=snapshot?.point;
      const tall=a.height>Math.min(150,innerHeight*.32);
      x=a.left+(point?Math.max(0,Math.min(a.width,point.x)-80):0);
      const byLine=point&&(tall||point.dragged);
      const top=byLine?a.top+point.y:a.top,bottom=byLine?top+point.h:a.bottom;
      if(point?.dragged)x=a.left+point.x-80;
      y=bottom+7;
      if(y+h>innerHeight-pad&&top>innerHeight-bottom)y=top-h-7;
    }
    if(card.hidden&&a){
      const c=!offset&&caret(anchor,a);
      if(offset){x=a.right+offset.x;y=a.bottom+offset.y;}
      else if(c&&c.y+c.h>=a.top&&c.y<=a.bottom){
        x=c.rtl?c.x-w-10:c.x+10;y=c.y+(c.h-h)/2;
        // Leave room for native clear/search controls, and never cover a suffix.
        if(c.over||x<Math.max(pad,a.left+8)||x+w>Math.min(innerWidth-pad,a.right-32)){
          x=c.x-w/2;y=Math.max(c.y+c.h,anchor instanceof HTMLInputElement?a.bottom:0)+6;
          if(y+h>innerHeight-pad)y=Math.min(c.y,a.bottom)-h-6;
        }
      }else if(a.right+w+pad*2<innerWidth){x=a.right+pad;y=a.bottom-h;}
    }
    const left=Math.round(Math.max(pad,Math.min(innerWidth-w-pad,x))),top=Math.round(Math.max(pad,Math.min(innerHeight-h-pad,y)));
    const dx=parseFloat(root.style.left)-left,dy=parseFloat(root.style.top)-top,distance=Math.hypot(dx,dy);
    root.style.setProperty('left',left+'px','important');root.style.setProperty('top',top+'px','important');
    if(!card.hidden||drag||distance>0)slide?.cancel();
    if(card.hidden&&!drag&&distance>=2&&distance<180&&!matchMedia('(prefers-reduced-motion: reduce)').matches)
      slide=orb.animate([{transform:`translate(${dx}px,${dy}px)`},{transform:'translate(0,0)'}],{duration:95,easing:'ease-out'});
  }
  new ResizeObserver(place).observe(root);
  function mount(){
    if(!root.isConnected)document.documentElement.append(root);
    place();if(root.isConnected)watchClear();
  }
  orb.onpointerleave=()=>{if(!drag&&card.hidden)place();};
  function abort(){if(job)chrome.runtime.sendMessage({kind:'cancelPage',session:job}).catch(()=>{});job=null;}
  function stopRead(){if(!readId)return;chrome.runtime.sendMessage({kind:'inputRead',session:readId,text:''}).catch(()=>{});readId=null;paintRead();}
  function close(){clearTimeout(typing);typing=null;revision++;drag=null;abort();stopRead();observer?.disconnect();unmount();root.style.removeProperty('left');root.style.removeProperty('top');clearTimeout(idle);snapshot=anchor=field=null;draft.value='';card.hidden=true;orb.hidden=false;details(false);$('#info').textContent=$('#notice').textContent=note.textContent='';card.style.removeProperty('--width');}
  function bubble(f){
    if(typing||!card.hidden||composing||document.hidden||!document.hasFocus()||!prefs.inputAuto||prefs[blocked]||f===hiddenFor||!shown(f)||!hasContent(f))return;
    anchor=field=f;orb.classList.remove('idle');orb.title=(prefs[site]||prefs.inputTarget||'自动互译')+' · 拖动调整位置 · 右键隐藏';
    mount();clearTimeout(idle);idle=setTimeout(()=>orb.classList.add('idle'),2300);
  }
  function refresh(){if(!card.hidden)return;const f=current();if(f!==field)offset=null;if(!prefs.inputAuto||prefs[blocked]||composing||!shown(f)||!hasContent(f)){unmount();offset=null;return;}bubble(f);}
  function afterTyping(){
    if(!card.hidden||!prefs.inputAuto)return;
    if(!orb.matches(':hover')||!field||field!==current()||!shown(field)||!hasContent(field))unmount();
    clearTimeout(typing);
    typing=setTimeout(()=>{typing=null;refresh();},300);
  }
  function capture(f){
    if(!shown(f))throw Error('请先点入可编辑区域。密码、验证码和支付字段不参与翻译。');
    if(!rich(f)){
      const value=f.value,a=f.selectionStart,b=f.selectionEnd,from=a===b?0:a,to=a===b?value.length:b;
      return {f,value,a,b,from,to,text:value.slice(from,to),selected:a!==b,writable:true};
    }
    if(f.querySelector('input,textarea,[data-private],[data-sensitive],[contenteditable=false]:not([data-mention]),[aria-hidden=true],script,style'))throw Error('此编辑器含嵌入控件或隐藏内容，请在普通输入框中使用。');
    const selection=f.getRootNode().getSelection?.()||getSelection();
    const range=selection?.rangeCount&&selection.getRangeAt(0).cloneRange();
    const selected=range&&!range.collapsed&&f.contains(range.commonAncestorContainer);
    if(selected&&[...f.querySelectorAll('*')].some(n=>range.intersectsNode(n)&&!n.checkVisibility({checkOpacity:true,checkVisibilityCSS:true})))throw Error('选区含隐藏内容，请缩小选择范围。');
    const text=selected?range.toString():f.innerText;
    const node=selected?range.startContainer:f.firstChild;
    const writable=node?.nodeType===3&&(selected?node===range.endContainer:f.childNodes.length===1)&&!node.parentElement.closest('[contenteditable=false],code,pre,a,[data-mention]');
    return {f,text,selected,writable,node,from:selected?range.startOffset:0,to:selected?range.endOffset:node?.length,value:writable?node.data:null,rich:true};
  }
  function valid(s){
    if(!s||s.stale||!shown(s.f)||rich(s.f)!==!!s.rich)return false;
    if(!s.rich)return s.f.value===s.value&&s.f.selectionStart===s.a&&s.f.selectionEnd===s.b;
    return s.f.contains(s.node)&&s.node.data===s.value&&!s.node.parentElement.closest('[contenteditable=false],code,pre,a,[data-mention]');
  }
  function movedRange(s){
    if(!s.rich)return !valid(s);
    if(current()!==s.f||!s.writable)return false;
    const sel=s.f.getRootNode().getSelection?.()||getSelection();
    if(!sel?.rangeCount)return true;
    const r=sel.getRangeAt(0);
    return s.selected? r.startContainer!==s.node||r.endContainer!==s.node||r.startOffset!==s.from||r.endOffset!==s.to:!r.collapsed;
  }
  function controls(ready){
    draft.readOnly=!ready;$('#read').disabled=$('#copy').disabled=!ready;$('#apply').hidden=!snapshot?.writable;
    $('#apply').disabled=!ready||!draft.value.trim()||!!snapshot?.stale;$('#retry').disabled=!snapshot||!!job||!!snapshot?.stale;
    $('#undo').hidden=true;language.disabled=style.disabled=!snapshot||!!snapshot.stale;
  }
  function stale(){if(!snapshot)return;snapshot.stale=true;
    if(snapshot.original!==undefined){draft.hidden=false;controls(true);place();}language.disabled=style.disabled=true;$('#undo').disabled=$('#apply').disabled=$('#retry').disabled=true;note.textContent='原内容已变更，不会覆盖。可复制译文。';}
  function watch(s){observer?.disconnect();if(!s.rich)return;observer=new MutationObserver(()=>{if(snapshot===s)stale();});observer.observe(s.f,{subtree:true,childList:true,characterData:true});}
  async function apply(undo=false){
    const s=snapshot;if(!s?.writable||!valid(s)||movedRange(s))return stale();
    const f=s.f,text=undo?s.original:draft.value;
    if(!text.trim()||!undo&&draft.readOnly)return;
    stopRead();
    const next=s.value.slice(0,s.from)+text+s.value.slice(s.to);
    if(!s.rich&&((f instanceof HTMLInputElement&&/[\r\n]/.test(text))||f.maxLength>=0&&next.length>f.maxLength)){note.textContent='超出输入框限制，请修改或复制。';return;}
    const opts={bubbles:true,composed:true,inputType:'insertReplacementText',data:text};
    const ticket=revision;
    f.focus({preventScroll:true});
    if(current()!==f||!valid(s)||!f.dispatchEvent(new InputEvent('beforeinput',{...opts,cancelable:true}))||current()!==f||!valid(s)||snapshot!==s){note.textContent='编辑器未允许替换，请复制译文。';return;}
    observer?.disconnect();snapshot=null;
    if(s.rich){s.node.replaceData(s.from,s.to-s.from,text);const range=document.createRange();range.setStart(s.node,s.from+text.length);range.collapse(true);const sel=f.getRootNode().getSelection?.()||getSelection();sel.removeAllRanges();sel.addRange(range);}
    else f.setRangeText(text,s.from,s.to,'end');
    f.dispatchEvent(new InputEvent('input',opts));
    if(revision!==ticket)return;
    if(current()!==f){close();return;}
    const end=s.from+text.length;
    const updated={...s,value:next,to:end,a:end,b:end,selected:false,original:s.value.slice(s.from,s.to)};
    snapshot=updated;watch(updated);controls(false);$('#retry').disabled=language.disabled=style.disabled=true;

    await new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r)));
    if(snapshot!==updated)return;
    if(!valid(updated)){draft.hidden=false;controls(true);stale();note.textContent='编辑器重写了内容，请核对，可复制译文。';return;}
    if(undo){close();return;}
    draft.hidden=true;$('#apply').hidden=true;$('#undo').hidden=false;$('#undo').disabled=false;note.textContent='已替换，未发送。';place();
  }
  async function run(fresh=false,direct=false){
    abort();stopRead();const s=snapshot;if(!s||s.stale)return;
    const id=job=requestId();draft.value='';draft.hidden=false;draft.placeholder='正在翻译…';controls(false);$('#notice').textContent=$('#info').textContent=note.textContent='';fit();
    try{
      const info=await chrome.runtime.sendMessage({kind:'modelStatus'});if(job!==id)return;
      if(!info?.inputVersion)throw Error(info?.error||'请启动新版译窗桌面端。');
      const profile=prefs.inputModel||info.inputLocal,model=info.models?.find(x=>x.id===profile);
      if(!model)throw Error('输入模型不可用，请在扩展设置中选择模型。');
      const localOnly=!!prefs[only]||!prefs.inputModel;
      if(localOnly&&!model.local)throw Error('此网站仅允许本地翻译，请选择本地模型。');
      if(s.stale||!shown(s.f)||!s.rich&&!valid(s))throw Error('输入内容已变更，请重新点击翻译。');
      $('#notice').textContent=[model.local?'':'云端 · '+model.name,s.writable?'':'复杂格式，仅复制'].filter(Boolean).join(' · ');
      $('#info').textContent=(model.local?'本地 · ':'云端 · ')+model.name;
      const r=await chrome.runtime.sendMessage({kind:'translate',action:'input',text:s.text,style:style.value,target:language.value,session:id,profile,localOnly,fresh});
      if(job!==id)return;if(!r?.text?.trim())throw Error(r?.error||'未收到译文。');
      job=null;s.target=r.target;draft.value=r.text;fit();controls(true);
      $('#info').textContent=(s.selected?'选区':'全文')+' → '+(r.target||language.value)+' · '+model.name;
      if(s.stale)stale();else if(direct&&document.hasFocus()&&!s.rich&&s.writable&&current()===s.f)await apply();
    }catch(e){if(job!==id)return;job=null;draft.value='';draft.placeholder='未完成翻译';fit();controls(false);note.textContent=e.message;}
    place();
  }
  async function open(f=current(),selectionOnly=false){
    if(composing)return;const dragged=field===f&&offset;close();const ticket=revision;
    try{
      prefs=await chrome.storage.local.get(keys);if(ticket!==revision||current()!==f)return;
      if(prefs[blocked])throw Error('本站已停用输入翻译，可在扩展设置中恢复。');
      snapshot=capture(f);
      if(selectionOnly&&!snapshot.selected)throw Error('请先选择要翻译的文字。');
      if(!snapshot.text.trim()||snapshot.text.length>16000)throw Error('请先输入或选中 1 至 16000 个字符。');
      const a=f.getBoundingClientRect(),c=caret(f,a);
      if(dragged)snapshot.point={x:a.width+dragged.x,y:a.height+dragged.y,h:32,dragged:true};
      else if(c)snapshot.point={x:c.x-a.left,y:c.y-a.top,h:c.h};
      anchor=field=f;watch(snapshot);language.value=prefs[site]||prefs.inputTarget||'自动互译';style.value=prefs.inputStyle||styles[0];
      card.hidden=false;orb.hidden=true;mount();run(false,!selectionOnly&&!!prefs.inputDirect);
    }catch(e){snapshot=null;orb.hidden=true;card.hidden=false;draft.hidden=true;controls(false);note.textContent=e.message;mount();}
  }
  $('#close').onclick=close;$('#retry').onclick=()=>run(true);$('#apply').onclick=()=>apply();$('#undo').onclick=()=>apply(true);
  draft.oninput=()=>{stopRead();fit();const empty=!draft.value.trim();$('#read').disabled=$('#copy').disabled=empty;$('#apply').disabled=empty||snapshot?.stale;};
  $('#mute').onclick=()=>chrome.storage.local.set({[blocked]:true}).then(close);
  $('#copy').onclick=async()=>{try{await navigator.clipboard.writeText(draft.value);note.textContent='译文已复制。';}catch{draft.focus();draft.select();note.textContent='已选中译文，请按 Ctrl+C。';}};
  $('#read').onclick=async()=>{
    if(readId)return stopRead();const id=readId=requestId();paintRead();
    try{const r=await chrome.runtime.sendMessage({kind:'inputRead',session:id,text:draft.value,target:snapshot?.target});if(readId===id&&r?.error)note.textContent=r.error;}
    catch{if(readId===id)note.textContent='请检查桌面端朗读设置。';}finally{if(readId===id){readId=null;paintRead();}}
  };
  for(const [el,key] of [[language,site],[style,'inputStyle']])el.onchange=()=>{
    if(!snapshot||snapshot.stale)return;
    prefs[key]=el.value;chrome.storage.local.set({[key]:el.value}).catch(()=>{note.textContent='偏好保存失败，仅本次生效。';});run();
  };
  orb.onpointerdown=e=>{if(!e.isTrusted||e.button!==0)return;e.preventDefault();moved=false;drag={x:e.clientX,y:e.clientY,box:root.getBoundingClientRect()};orb.setPointerCapture(e.pointerId);};
  orb.onpointermove=e=>{if(!drag||!field)return;const x=e.clientX-drag.x,y=e.clientY-drag.y;if(Math.hypot(x,y)<5&&!moved)return;moved=true;const a=field.getBoundingClientRect();offset={x:drag.box.left+x-a.right,y:drag.box.top+y-a.bottom};place();};
  orb.onpointerup=orb.onpointercancel=()=>drag=null;orb.onmousedown=e=>e.preventDefault();orb.onclick=e=>{if(e.isTrusted&&!moved&&field===current())open(field);moved=false;};
  orb.oncontextmenu=e=>{e.preventDefault();hiddenFor=field;close();};
  const inside=e=>e.composedPath().includes(root);
  shadow.addEventListener('mousedown',e=>{if(e.target.closest('button'))e.preventDefault();});
  document.addEventListener('selectionchange',()=>{
    if(card.hidden&&root.isConnected&&current()===field&&!drag)place();
    if(snapshot?.writable&&!snapshot.stale&&current()===field&&movedRange(snapshot))stale();
  },true);
  document.addEventListener('focusin',e=>{if(inside(e))return;const f=current();if(f!==field){hiddenFor=null;composing=false;close();}refresh();},true);
  document.addEventListener('focusout',()=>{
    const previous=field;
    setTimeout(()=>{if(previous&&field===previous&&card.hidden&&current()!==previous&&!drag)close();},0);
  },true);
  document.addEventListener('pointerdown',e=>{if(!inside(e)&&!card.hidden&&!e.composedPath().includes(field))close();},true);
  document.addEventListener('pointerup',e=>{
    if(!e.isTrusted||e.button!==0||inside(e)||!document.hasFocus()||document.hidden)return;
    const f=current();if(!e.composedPath().includes(f)||!eligible(f))return;
    const selected=rich(f)?!(f.getRootNode().getSelection?.()||getSelection())?.isCollapsed:f.selectionStart!==f.selectionEnd;
    if(selected&&prefs.inputAuto&&!prefs[blocked]&&chrome.runtime.id)chrome.runtime.sendMessage({kind:'claimGesture',editing:true,released:Math.round(performance.timeOrigin+e.timeStamp)}).catch(()=>{});
    if(card.hidden)refresh();
  },true);
  document.addEventListener('input',e=>{if(inside(e))return;if(snapshot&&e.composedPath().includes(field))stale();if(!e.isComposing)afterTyping();},true);
  document.addEventListener('compositionstart',e=>{if(!inside(e)){composing=true;close();}},true);
  document.addEventListener('compositionend',e=>{if(!inside(e)){composing=false;afterTyping();}},true);
  document.addEventListener('keydown',e=>{if(e.key==='Escape'&&root.isConnected){if(!$('#details').hidden){details(false);return;}if(card.hidden)hiddenFor=field;close();}},true);
  for(const type of ['keydown','keyup','keypress','input','pointerdown','pointerup'])shadow.addEventListener(type,e=>e.stopPropagation());
  addEventListener('blur',()=>{if(card.hidden)close();});
  addEventListener('focus',refresh);
  const reposition=()=>{if(!root.isConnected&&field&&field===current())bubble(field);else place();};
  addEventListener('scroll',reposition,true);addEventListener('resize',()=>{fit();reposition();});addEventListener('pagehide',close);
  chrome.runtime.onMessage.addListener((q,_,reply)=>{
    if(q.kind==='openInput'){open();reply({ok:true});}
    if(q.kind==='inputProgress'&&job&&job===q.session){draft.value=q.value;fit();}
  });
  chrome.storage.onChanged?.addListener((changes,area)=>{
    if(area!=='local')return;
    for(const k of keys)if(changes[k])prefs[k]=changes[k].newValue;
    if(changes[blocked]||changes.inputAuto||changes.inputModel||changes[only]){close();refresh();}
  });
  globalThis.yichuangInput={open};chrome.storage.local.get(keys).then(x=>{prefs=x;refresh();});
})();
