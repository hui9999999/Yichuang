(() => {
  if (globalThis.yichuangReader) return;
  const blocks='p,h1,h2,h3,h4,h5,h6,li,blockquote,figcaption,td,th,dd,dt,summary';
  const actions='a[href],button,[role=button],[role=link],[role=tab],[role=menuitem],[role=menuitemradio],[role=menuitemcheckbox],[aria-haspopup]';
  const regions='nav,aside,footer,menu,[role=navigation],[role=complementary],[role=contentinfo],[role=menu],[role=menubar],[role=toolbar],[role=tablist],[role=breadcrumb]';
  const labels='label,legend,form small,form [role=note]';
  const leaves=`:is(${regions},dialog,[role=dialog],[popover]) :is(span,div,small,strong)`;
  const selector=[blocks,actions,labels,leaves,'article>div,main>div'].join(',');
  const excluded='rt,rp,rtc,pre,script,style,input,textarea,select,option,datalist,output,svg,canvas,[inert],[contenteditable]:not([contenteditable=false]),[role=textbox],[role=searchbox],[role=combobox],[translate=no i],.notranslate,[hidden],[aria-hidden=true],[data-yc-result]';
  const ignore='code,kbd,samp,'+excluded;
  // Exact interface labels only: the same word in a sentence is still translated in context.
  const uiChinese=new Map(Object.entries({
    models:'模型',datasets:'数据集',spaces:'应用空间',buckets:'存储桶',docs:'文档',documentation:'文档',pricing:'价格',enterprise:'企业版',
    'log in':'登录',login:'登录','sign in':'登录','sign up':'注册',register:'注册','log out':'退出登录','sign out':'退出登录',
    home:'首页',overview:'概览',explore:'探索',search:'搜索',more:'更多',menu:'菜单',tasks:'任务',collections:'合集',
    community:'社区',blog:'博客',forum:'论坛',learn:'学习',resources:'资源',tutorials:'教程',reference:'参考',
    support:'支持',help:'帮助',about:'关于',contact:'联系我们','contact us':'联系我们','privacy policy':'隐私政策','terms of service':'服务条款',
    account:'账户',profile:'个人资料',settings:'设置',notifications:'通知',email:'电子邮箱','email address':'电子邮箱',password:'密码',
    save:'保存',submit:'提交',cancel:'取消',confirm:'确认',close:'关闭',open:'打开',edit:'编辑',delete:'删除',copy:'复制',paste:'粘贴',
    download:'下载',upload:'上传',share:'分享',back:'返回',next:'下一步',previous:'上一步',continue:'继续','learn more':'了解更多',
    'get started':'开始使用','view all':'查看全部','show more':'显示更多','show less':'收起',filter:'筛选',clear:'清除',reset:'重置'
  }));
  const brand=/^(?:Hugging ?Face|HuggingChat|PyTorch|TensorFlow|GitHub|GitLab|OpenAI|Google|Microsoft|Discord|YouTube|LinkedIn|Reddit|Twitter|X)$/i;
  const units=/(?<![\w.])(?:\d[\d,]*(?:\.\d+)?\s*(?:tps|(?:tok(?:ens?)?)\/s(?:\/w(?:att)?)?|[kmgt]i?b(?:\/s|\s+(?:[vd]?ram))?|[kmgt]hz|ms|k?w|[kmbt])\b|\d[\d,]*(?:\.\d+)?\s*%|(?:[vd]?ram)\b)/gi;
  const modelLabel=/^[a-z][\w.:-]*(?: +[\w.:-]+){0,2} +\d+(?:\.\d+)?[bm](?: +(?:vision|instruct|chat))?$/i;
  let appearance={}, epoch=0, mode='off', lang, observer, changes, pending=new Set(), records=new Map(), dialog;
  const siteKey='siteRoute:'+location.hostname,localKey='localOnly:'+location.hostname;
  let busy=false, error='',failedMode='both';
  const status=()=>({mode,lang,busy,count:records.size,failed:reading?.failed.size||0,paused:!!reading?.paused,reason:reading?.message,error,failedMode,profile:reading?.profile,webProfile:reading?.webProfile,model:reading?.model,deferred:reading?.deferred});
  function notify(){globalThis.yichuangBubble?.update(status());}
  // Ignore only our own characterData notifications, including writes during restoration.
  const writes=new WeakMap();
  function write(node,value){writes.set(node,value);node.data=value;}
  function reset(){
    stopReading();busy=false;error='';hideTools();++epoch;observer?.disconnect();changes?.disconnect();pending.clear();
    for(const [el,record] of records) restore(el,record);
    records.clear();dialog?.remove();mode='off';
  }
  function restore(el,record){
    record.result?.remove();
    if(record.tooltip&&el.getAttribute('title')===record.tooltip){
      if(record.previousTitle===null)el.removeAttribute('title');else el.setAttribute('title',record.previousTitle);
    }
    for(const node of record.inserts)node.remove();
    for(const [node,style] of record.hidden)clearStyle(node,style);
    for(const {node,raw,value} of record.edits)if(node.data===value)write(node,raw);
    clearStyle(el,record);
    record.listeners.abort();
    if(toolTarget?.record===record)hideTools();
  }
  function show(text,accept,label='确认替换'){
    dialog?.remove();dialog=document.createElement('div');dialog.dataset.ycResult='';
    dialog.style.cssText='all:initial;display:block;position:fixed;right:18px;bottom:20px;z-index:2147483647;max-width:min(385px,90vw)';
    const box=dialog.attachShadow({mode:'closed'});
    const body=document.createElement('div');body.style.cssText='font:16px/1.65 Segoe UI,Microsoft YaHei,sans-serif;background:#f8fbff;color:#1c3047;border:1px solid #c8daed;border-radius:12px;box-shadow:0 5px 26px #0a224433;padding:16px 20px;max-height:50vh;overflow:auto;white-space:pre-wrap;overflow-wrap:anywhere';
    body.textContent=text;box.append(body);body.append(document.createElement('br'));
    function button(label,fn){const b=document.createElement('button');b.style.cssText='margin:10px 10px 0 0;border:none;color:white;background:#0968bd;padding:6px 13px;border-radius:5px;cursor:pointer';b.textContent=label;b.onclick=fn;body.append(b);}
    if(accept)button(label,()=>{dialog.remove();accept();});
    button('关闭',()=>dialog.remove());document.documentElement.append(dialog);
  }
  async function request(text,action,target=lang,job){
    // The bridge caps individual messages, not the length of a DOM paragraph.
    if(text.length>16000){
      const combined=[],session=epoch;
      while(text.length){
        if(session!==epoch)throw Error('已取消');
        let end=Math.min(16000,text.length);
        if(end<text.length){
          const tail=text.slice(end-1800,end),boundary=Math.max(tail.lastIndexOf(' '),tail.lastIndexOf('。'),tail.lastIndexOf('！'),tail.lastIndexOf('？'));
          if(boundary>=0)end+=boundary+1-tail.length;
          if(/[\uD800-\uDBFF]/.test(text[end-1]))end--;
        }
        const chunk=text.slice(0,end);text=text.slice(end);
        combined.push(await request(chunk.trim(),action,target,job));
        if(text&&/\s$/.test(chunk))combined.push(' ');
      }
      return combined.join('');
    }
    if(job)checkJob(job);
    const route=action==='retry'||action==='refine'?{profile:reading?.profile,webProfile:reading?.webProfile,localOnly:reading?.localOnly}:null;
    const response=await chrome.runtime.sendMessage({kind:'translate',action,text,target,...route,...job?.meta});
    if(job)checkJob(job);
    if(!response?.text)throw Error(response?.error||'未收到译文，请检查桌面端。');return response.text;
  }
  async function quick(target){
    let f=document.activeElement;
    while(f?.shadowRoot?.activeElement)f=f.shadowRoot.activeElement;
    if(f instanceof HTMLInputElement&&f.type==='password')return show('不翻译密码框。');
    // Manual selection must not bypass input privacy checks or use the
    // general web (possibly cloud) profile for an editable draft.
    if(f instanceof HTMLTextAreaElement||f instanceof HTMLInputElement||f?.isContentEditable||f?.matches('[role=textbox],[role=searchbox]')){
      if(globalThis.yichuangInput)return globalThis.yichuangInput.open(f,true);
      return show('请使用「输入翻译」处理输入框内的选区。');
    }
    const text=window.getSelection().toString();
    if(!text.trim())return show('请先选择文字。');
    show('正在翻译…');
    try{show(await request(text,'quick',target));}catch(e){show(e.message);}
  }
  // A parent can own prose as well as independently translated children.
  // Do not walk into their controls, editors or nested lists a second time.
  function separate(el){
    return el.matches('div,li,blockquote,td,th,dd,dt')&&
      !!el.querySelector(blocks+','+labels+',input,textarea,select,[contenteditable]'+(el.matches('div')||el.closest(regions)?','+actions:''));
  }
  function candidate(el){
    // closest() stops at a shadow boundary. Respect opt-outs on all hosts.
    for(let node=el;node;node=node.getRootNode().host)if(node.closest(ignore))return false;
    if(el.closest('form')&&!el.matches(actions+','+labels+',p,h1,h2,h3,h4,h5,h6'))return false;
    // A menu list item can hold several independent links. Never translate its
    // aggregate text as well as the links. Prose retains its inline links.
    const region=el.closest(regions);
    if(el.matches(actions)){
      if(!region&&el.parentElement?.closest(blocks)&&!el.closest('form'))return false;
      return !el.querySelector(blocks+','+actions+',input,textarea,select,[contenteditable]');
    }
    if(!el.matches(blocks)&&el.parentElement?.closest(actions+','+labels))return false;
    if(el.matches(leaves)&&!el.matches(labels)){
      if(el.childElementCount||el.parentElement?.closest(blocks))return false;
      return true;
    }
    if(el.matches(labels))return !el.querySelector(blocks+','+actions);
    if(separate(el))return !el.closest(regions)||el.matches('li,blockquote,td,th,dd,dt');
    if(el.querySelector(blocks+',input,textarea,select,[contenteditable],'+labels))return false;
    return !((region||el.closest('form')||el.matches('div'))&&el.querySelector(actions));
  }
  function compact(el){
    if(separate(el))return false;
    return el.matches(actions+','+labels+','+leaves)||!!el.closest(regions)&&el.matches('li,summary');
  }
  const observeText={subtree:true,childList:true,characterData:true,attributes:true,
    attributeOldValue:true,attributeFilter:['hidden','inert','aria-hidden','open','class','style','translate','contenteditable']};
  function scanRoots(root){
    // Only open roots, never embedded documents, editors or extension UI.
    const visit=host=>{
      const shadow=host.shadowRoot;
      if(!shadow||host.closest(ignore)||!host.isConnected)return;
      changes.observe(shadow,observeText);scan(shadow);scanRoots(shadow);
    };
    if(root.nodeType===1)visit(root);
    for(const host of root.querySelectorAll('*'))if(host.shadowRoot)visit(host);
  }
  function scan(root){
    const list=root.matches?.(selector)?[root,...root.querySelectorAll(selector)]:root.querySelectorAll(selector);
    for(const el of list){
      if(records.has(el)||reading.done.has(el)||!candidate(el))continue;
      if(el.textContent.trim()){reading.hasCandidates=true;observer.observe(el);}
    }
  }
  const clean=text=>text.replace(/\s+/g,' ').trim();
  // checkVisibility alone still admits 1px white filler, and textContent loses <br>.
  function read(el){
    const parts=[];
    const split=separate(el);
    let line=0;
    const walker=document.createTreeWalker(el,NodeFilter.SHOW_TEXT|NodeFilter.SHOW_ELEMENT);
    for(let node;node=walker.nextNode();){
      if(split){
        const owner=(node.parentElement)?.closest(blocks+','+actions+','+labels+','+leaves);
        if(owner&&owner!==el&&el.contains(owner)&&(owner.matches(blocks)||candidate(owner)))continue;
      }
      const br=node.localName==='br';
      if(!br&&node.nodeType!==Node.TEXT_NODE)continue;
      const parent=br?node:node.parentElement;
      // Ruby readings and fallback parentheses are not part of the sentence.
      if(parent.closest(excluded+',.sr-only,.visually-hidden'))continue;
      const fixed=!!parent.closest('code,kbd,samp');
      if(!parent.checkVisibility({checkOpacity:true,checkVisibilityCSS:true}))continue;
      if(br){line++;continue;}
      const style=getComputedStyle(parent);
      if(parseFloat(style.fontSize)<=1||/^rgba\(.*?, 0\)$/.test(style.color))continue;
      // Some bilingual headings use a separate spacer span instead of a line break.
      if(lang==='简体中文'&&!fixed&&!node.data.trim()&&/[\u00a0\u3000]\s*[\u00a0\u3000]/u.test(node.data)){line++;continue;}
      parts.push({node,raw:node.data,fixed,line});
    }
    return parts;
  }
  function alreadyChinese(parts){
    if(lang!=='简体中文')return false;
    const text=clean(parts.filter(p=>!p.fixed).map(p=>p.raw).join(''));
    if(!/\p{Script=Han}/u.test(text)||/[\p{Script=Hiragana}\p{Script=Katakana}\p{Script=Hangul}]/u.test(text))return false;
    // A label can span multiple font tags; the Chinese gloss can contain Latin names.
    if(/^(?:翻译|译文|中文译文|中文翻译)\s*[:：]\s*.*\p{Script=Han}/u.test(text))return true;
    if(/(?!\p{Script=Han})\p{L}/u.test(text))return false;
    return !parts.some(p=>/^(?:ja|ko|zh-(?:Hant|TW|HK|MO))\b/i.test(p.node.parentElement.closest('[lang]')?.lang));
  }
  // A reader may split even a short sentence into dozens of dictionary links.
  // Join Japanese runs before translating; never try to align Chinese words to
  // the site's individual Japanese tokens. Keep ordinary controls independent.
  function joinReading(line){
    const annotated=line.some(p=>p.node.parentElement.closest('ruby'));
    if(!annotated&&(line.length<2||!line.some(p=>/[\p{Script=Hiragana}\p{Script=Katakana}]/u.test(p.raw))))return false;
    const links=new Set(line.map(p=>p.node.parentElement.closest(actions)).filter(Boolean));
    if(!links.size||[...links].every(a=>a.matches('a[data-href]')))return true;
    // Don't strip unrelated navigation links just because their labels are Japanese.
    return (annotated||links.size>=2)&&[...links].every(a=>a.matches('a')&&
      (a.hasAttribute('data-href')||clean(a.textContent).length<=12))&&line.some(p=>!p.node.parentElement.closest(actions)&&clean(p.raw));
  }
  function titleTranslation(el){
    if(lang!=='简体中文'||!el.matches('h1,h2,h3')||!el.querySelector('ruby'))return;
    const next=el.nextElementSibling;
    if(!next?.matches('p,span')||next.closest(ignore)||!next.checkVisibility({checkOpacity:true,checkVisibilityCSS:true}))return;
    if(!next.matches('[lang|="zh"]')&&!/(?:^|[ _-])title[-_]zh(?:$|[ _-])/i.test(next.className))return;
    if(next.childElementCount||!/^\p{Script=Han}[\p{Script=Han}\p{P}\p{N}\s]*$/u.test(clean(next.textContent)))return;
    return next;
  }
  async function translateLines(parts,session,action='page',job){
    const lines=[];
    for(let i=0;i<parts.length;){
      if(session!==epoch)return [];
      const start=i++;
      while(i<parts.length&&parts[i].line===parts[start].line)i++;
      let line=parts.slice(start,i);
      if(alreadyChinese(line))continue;
      if(mode==='both'||joinReading(line)){
        const runs=[];
        for(const part of line){
          const fixed=part.fixed||modelLabel.test(clean(part.raw))||/^\s*[①-⑳]\s*$/.test(part.raw);
          const last=runs.at(-1);
          if(last&&!last.fixed&&!fixed){last.raw+=part.raw;last.sources.push(part);}
          else runs.push({raw:part.raw,fixed,sources:[part]});
        }
        line=runs;
      }
      await translateParts(line,session,action,job);
      if(line.some(changed))lines.push(line);
    }
    return lines;
  }
  const changed=p=>!p.fixed&&p.value&&clean(p.value)!==clean(p.raw);
  // Translate around protected values in one pass. If the model drops, duplicates or
  // shuffles a marker, fall back to translating only the intervening text.
  async function translateParts(parts,session,action,job){
    const chunks=[];
    for(const part of parts){
      part.value='';
      const add=(text,fixed)=>{if(text)chunks.push({part,text,fixed});};
      if(part.fixed||modelLabel.test(clean(part.raw))){add(part.raw,true);continue;}
      let start=0;
      for(const match of part.raw.matchAll(units)){
        add(part.raw.slice(start,match.index),false);add(match[0],true);start=match.index+match[0].length;
      }
      add(part.raw.slice(start),false);
    }
    if(!chunks.some(c=>!c.fixed&&/\p{L}/u.test(c.text)))return;
    const wrap=(raw,value)=>raw.match(/^\s*/)[0]+value.trim()+raw.match(/\s*$/)[0];
    // Runs separated by protected content share a request via placeholders.
    let i=0;
    while(i<chunks.length){
      const first=chunks[i++];
      if(first.fixed||!clean(first.text)){first.part.value+=first.text;continue;}
      const group=[first];
      while(i+1<chunks.length&&chunks[i].fixed&&!chunks[i+1].fixed&&clean(chunks[i+1].text)){
        group.push(chunks[i++],chunks[i++]);
      }
      const text=clean(group.map((c,j)=>c.fixed?`[${(j-1)/2}]`:c.text).join(''));
      let values;
      if(/\p{L}/u.test(text)&&!group.some(c=>!c.fixed&&/\[\d+\]/.test(c.text))){
        if(session!==epoch)return;
        const result=await request(text,action,lang,job);
        const tokens=result.split(/(\[\d+\])/);
        if(tokens.length===group.length&&group.every((c,j)=>c.fixed?tokens[j]===`[${(j-1)/2}]`:tokens[j].trim()))values=tokens;
      }
      for(const [j,c] of group.entries()){
        if(session!==epoch)return;
        if(c.fixed||(!values&&!/\p{L}/u.test(c.text)))c.part.value+=c.text;
        else c.part.value+=wrap(c.text,values?values[j]:await request(clean(c.text),action,lang,job));
      }
    }
  }
  function clearStyle(el,record){
    for(const [key,old,priority,applied] of record.styles){
      if(el.style.getPropertyValue(key)===applied)el.style.setProperty(key,old,priority);
    }
    record.styles=[];
    if(record.noStyle&&el.getAttribute('style')==='')el.removeAttribute('style');
  }
  function applyStyle(el,record){
    if(record.ui)return;
    const node=record.result||el;
    if(record.result)node.style.cssText='display:block;white-space:pre-wrap;line-height:1.7;overflow-wrap:anywhere;font-size:inherit;color:inherit;margin:0.38em 0 0.72em';
    else clearStyle(el,record);
    function style(key,value){
      if(!value)return;
      const old=node.style.getPropertyValue(key),priority=node.style.getPropertyPriority(key);
      node.style.setProperty(key,value);
      if(!record.result)record.styles.push([key,old,priority,node.style.getPropertyValue(key)]);
    }
    if(appearance.size&&Number(appearance.size)!==100)style('font-size',parseFloat(getComputedStyle(el).fontSize)*Number(appearance.size)/100+'px');
    // Use lighter preset inks when the page's normal text is light on dark.
    let color=appearance.color;
    if(color){
      const lightInks={'#1564ae':'#8ac5ff','#107964':'#6ddabf','#9298a6':'#b4bfce'};
      const rgb=getComputedStyle(el).color.match(/\d+/g);
      if(rgb&&rgb[0]*.299+rgb[1]*.587+rgb[2]*.114>165)color=lightInks[color]||color;
    }
    style('color',color);style('font-family',appearance.font);
    if(!record.result)return;
    if(appearance.space)style('margin-block-start',appearance.space+'px');
    switch(appearance.theme){
      case 'line':style('border-inline-start','2px solid #77a6dc');style('padding-inline-start','.7em');break;
      case 'wash':style('background','rgba(80,146,240,.11)');style('padding','.45em .7em');style('border-radius','8px');break;
      case 'underline':style('text-decoration','underline #80a7d7');style('text-underline-offset','.25em');break;
      default:style('opacity','.88');
    }
  }
  // One floating toolbar for the document. Keep buttons out of links, page text,
  // the mutation observer and the source passed back to the translator.
  let tools,toolTarget,toolTimer;
  function hideTools(){clearTimeout(toolTimer);tools?.remove();toolTarget=null;}
  function leaveTools(){clearTimeout(toolTimer);toolTimer=setTimeout(hideTools,320);}
  function showTools(el,record){
    if(records.get(el)!==record)return;
    clearTimeout(toolTimer);
    if(!tools){
      tools=document.createElement('div');tools.dataset.ycResult='tools';
      tools.style.cssText='all:initial;position:fixed;z-index:2147483646;display:block';
      const root=tools.attachShadow({mode:'closed'}),css=document.createElement('style');
      css.textContent=`section{display:flex;padding:3px;border-radius:10px;background:#fff;border:1px solid #d8e1ef;box-shadow:0 3px 16px #10294826}button{font:13px/26px "Microsoft YaHei UI",sans-serif;cursor:pointer;color:#334664;border:0;background:none;border-radius:6px;padding:0 9px}button:hover{background:#eaf2ff;color:#1658cf}@media(prefers-color-scheme:dark){section{background:#252c36;border-color:#455062}button{color:#edf4ff}}`;
      const bar=document.createElement('section');root.append(css,bar);
      for(const [action,label] of [['copy','复制'],['retry','重译'],['refine','精译']]){
        const button=document.createElement('button');button.textContent=label;
        button.title=action==='refine'?'使用桌面端配置的精译模型，可能发送至云端':label+'此段';
        button.onclick=async e=>{
          if(!e.isTrusted||!toolTarget)return;
          const {el,record}=toolTarget,session=epoch;
          if(records.get(el)!==record||record.busy)return;
          record.busy=true;button.textContent=action==='copy'?'复制中':'翻译中';
          try{
            if(action==='copy')await navigator.clipboard.writeText(record.text);
            else{
              // A translated reading may have empty source tokens. Reuse the clean
              // input snapshot, not the injected translation or the ruby readings.
              const parts=record.parts.map(({node,raw,fixed,line})=>({node,raw,fixed,line}));
              const lines=await translateLines(parts,session,action);
              if(session!==epoch||!el.isConnected||records.get(el)!==record)return;
              if(!lines.length)throw Error('没有可替换的译文。');
              restore(el,record);records.delete(el);render(el,lines,parts,record.title);
            }
            if(action==='copy')button.textContent='已复制';
          }catch(error){if(session===epoch)show(error.message);}
          finally{record.busy=false;if(action==='copy')setTimeout(()=>button.textContent=label,900);else button.textContent=label;}
        };
        bar.append(button);
      }
      tools.onpointerenter=()=>clearTimeout(toolTimer);tools.onpointerleave=leaveTools;
      tools.onkeydown=e=>{if(e.key==='Escape')hideTools();};
    }
    toolTarget={el,record};
    const rect=(record.result||el).getBoundingClientRect();
    if(!tools.isConnected)document.documentElement.append(tools);
    tools.style.left=Math.max(4,Math.min(innerWidth-4,rect.right)-tools.offsetWidth)+'px';
    tools.style.top=Math.max(4,Math.min(innerHeight-tools.offsetHeight-4,rect.top>tools.offsetHeight+4?rect.top-tools.offsetHeight:rect.top))+'px';
  }
  function hideOriginal(record,node){
    if(record.hidden.has(node))return;
    // Author CSS can override the HTML hidden attribute on rt and flex items.
    const display=node.style.getPropertyValue('display'),priority=node.style.getPropertyPriority('display');
    record.hidden.set(node,{noStyle:!node.hasAttribute('style'),styles:[['display',display,priority,'none']]});
    node.style.setProperty('display','none','important');
  }
  function replaceRun(el,record,run){
    const sources=run.sources||[run];
    for(const source of sources){
      const ruby=source.node.parentElement.closest('ruby');
      if(ruby)for(const annotation of ruby.querySelectorAll('rt,rp,rtc'))hideOriginal(record,annotation);
    }
    if(!run.sources){record.edits.push(run);return;}
    // Write once outside ruby/word links, without removing or cloning the site's
    // elements. The original nodes, event listeners and word order survive reset.
    if(sources.length===1&&!sources[0].node.parentElement.closest('ruby')){
      record.edits.push({...sources[0],value:run.value});return;
    }
    const plain=sources.find(p=>p.node.parentElement===el);
    if(!plain){
      let anchor=sources[0].node;
      while(anchor.parentElement!==el&&!anchor.parentElement.querySelector('br,code,kbd,samp'))anchor=anchor.parentElement;
      const output=document.createElement('span');output.dataset.ycResult='reading';output.translate=false;
      output.textContent=run.value;anchor.before(output);record.inserts.push(output);
    }
    for(const source of sources)record.edits.push({node:source.node,raw:source.raw,value:source===plain?run.value:''});
  }
  function makeRecord(el,parts,title){
    const record={parts,title,inserts:[],hidden:new Map(),edits:[],styles:[],noStyle:!el.hasAttribute('style'),listeners:new AbortController()};
    records.set(el,record);return record;
  }
  function renderLabel(el,parts,text,value){
    if(value===text)return;
    const record=makeRecord(el,parts);record.source=text;record.ui=true;record.text=value;
    // Keep icons, counters, hotkeys, event listeners and the host's CSS intact.
    for(const {node,raw} of parts.filter(labelPart)){
      const next=record.edits.length?'':raw.match(/^\s*/)[0]+value+raw.match(/\s*$/)[0];
      record.edits.push({node,raw,value:next});write(node,next);
    }
    if(mode==='both'){
      const old=record.previousTitle=el.getAttribute('title');
      record.tooltip=old&&old!==text?text+' · '+old:text;
      el.setAttribute('title',record.tooltip);
    }
  }
  function render(el,lines,parts,title,silent=false){
    if(!lines.length)return;
    const record=makeRecord(el,parts,title);record.lines=lines;
    record.text=lines.map(line=>clean(line.map(p=>p.value||p.raw).join(''))).join('\n');
    if(mode==='only'){
      if(title)hideOriginal(record,title);
      for(const run of lines.flat().filter(changed))replaceRun(el,record,run);
      for(const {node,value} of record.edits)write(node,value);
    }else{
      const node=document.createElement('span');record.result=node;node.dataset.ycResult='';node.translate=false;
      node.textContent=record.text;
      if(separate(el))parts.at(-1).node.after(node);
      else if(el.matches('td,th,li,summary,'+actions))el.append(node);else el.after(node);
    }
    applyStyle(el,record);
    const target=record.result||el,options={signal:record.listeners.signal};
    target.addEventListener('pointerenter',()=>showTools(el,record),options);
    target.addEventListener('pointerleave',leaveTools,options);
    if(!silent)notify();
  }
  // A reading session owns its requests, previews and retry controls. A late
  // response is valid only for the same session AND the same source nodes.
  let reading,sequence=0;
  function cancelPage(r,task){
    if(!r.modern)return;
    try{chrome.runtime.sendMessage({kind:'cancelPage',session:r.id,task}).catch(()=>{});}catch{}
  }
  function stopReading(){
    const r=reading;if(!r)return;
    reading=null;clearTimeout(r.timer);clearTimeout(r.recheck);clearTimeout(r.audit);r.events.abort();
    if(r.tasks.size)cancelPage(r);
    for(const job of r.tasks.values())job.preview?.remove();
    for(const button of r.failed.values())button?.remove();
  }
  function sameSource(item){
    const {el,parts}=item;
    if(!el.isConnected||!candidate(el)||records.has(el))return false;
    const now=read(el);
    return now.length===parts.length&&now.every((p,i)=>p.node===parts[i].node&&p.raw===parts[i].raw&&p.fixed===parts[i].fixed&&p.line===parts[i].line);
  }
  function progress(q){
    const r=reading,job=r?.tasks.get(q.task);
    if(!job?.meta.preview||job.cancelled||q.session!==r.id||!sameSource(job.items[0]))return;
    if(!job.preview){
      const node=job.preview=document.createElement('span');node.dataset.ycResult='preview';node.translate=false;
      job.items[0].el.after(node);applyStyle(job.items[0].el,{result:node});
    }
    job.preview.textContent=q.value+' …';
  }
  function failed(r,item,message){
    const {el}=item;if(!sameSource(item))return;
    // A retry button inside a menu would break its layout and keyboard navigation.
    if(item.ui){r.failed.set(el,null);r.message=message;return;}
    const button=document.createElement('button');button.dataset.ycResult='retry';button.type='button';
    button.textContent='翻译失败 · 重试';button.title=message;
    button.style.cssText='all:initial;display:inline-block;cursor:pointer;font:13px/1.8 Microsoft YaHei,sans-serif;color:#2165bd;background:#edf5ff;border-radius:6px;padding:1px 8px;margin:4px';
    button.onclick=e=>{
      e.preventDefault();e.stopPropagation();if(!e.isTrusted||r!==reading)return;
      button.remove();r.failed.delete(el);r.paused=false;r.single.add(el);pending.add(el);drain(r);
    };
    r.failed.set(el,button);el.after(button);r.message=message;
  }
  function plain(el,parts){
    if(separate(el)||parts.length!==1||parts[0].fixed||alreadyChinese(parts)||el.firstChild!==parts[0].node||!el.matches('p,li,blockquote,dd,dt,a[href],button'))return '';
    const text=clean(parts[0].raw);
    if(!/\p{L}/u.test(text)||modelLabel.test(text)||text.match(units)||/[\[\]`]|https?:\/\//i.test(text))return '';
    return text;
  }
  function script(text){
    return /[\p{Script=Hiragana}\p{Script=Katakana}]/u.test(text)?'ja':/\p{Script=Hangul}/u.test(text)?'ko':/\p{Script=Han}/u.test(text)?'zh':/\p{Script=Latin}/u.test(text)?'latin':'';
  }
  const labelPart=p=>!p.fixed&&/\p{L}/u.test(p.raw);
  function take(el,background){
    const parts=read(el),title=titleTranslation(el),r=reading;
    if(!parts.length){r.unread.add(el);return null;}
    r.unread.delete(el);
    if(title&&mode==='both'){r.titles.add(el);return null;}
    if(compact(el)){
      const words=parts.filter(labelPart),text=clean(words.map(p=>p.raw).join(''));
      if(!text||brand.test(text)||modelLabel.test(text)||alreadyChinese(words))return null;
      if(text.length<=160&&!text.match(units)&&!el.querySelector('br,ruby')){
        const local=(lang==='简体中文'||lang==='自动互译')?
          uiChinese.get(text.toLowerCase())??uiChinese.get(words.map(p=>clean(p.raw)).join(' ').toLowerCase()):undefined;
        const value=local??(r.reuse?r.labels.get(text):undefined);
        if(value){renderLabel(el,parts,text,value);return null;}
        return {el,parts,title,text,background,ui:true};
      }
    }
    const text=plain(el,parts);
    return {el,parts,title,text,background};
  }
  function priority(r,el){
    const box=el.getBoundingClientRect(),above=box.bottom<=0;
    if(!above&&box.top<innerHeight)return Math.max(0,box.top);
    if(!r.screens)return Infinity;
    const distance=above?-box.bottom:box.top-innerHeight;
    const forward=above===r.up;
    if(distance>innerHeight*(forward?r.screens:Math.min(.5,r.screens)))return Infinity;
    return innerHeight+(forward?0:innerHeight*r.screens)+distance;
  }
  function nextJob(r){
    let first,best=Infinity;
    for(const el of pending){
      if(!el.isConnected||records.has(el)||r.done.has(el)||r.failed.has(el)){pending.delete(el);continue;}
      if(r.active.has(el))continue;
      const rank=priority(r,el);
      if(rank<best){best=rank;first=el;}
    }
    if(!first)return;
    pending.delete(first);
    if(!candidate(first))return null;
    const item=take(first,best>=innerHeight);
    if(!item)return null;
    if(r.reuse&&item.text&&r.shared.has(item.text)){
      const job=r.shared.get(item.text);job.items.push(item);r.active.add(first);return null;
    }
    const items=[item],texts=new Set([item.text]);
    if(r.batch&&r.started&&!item.ui&&!first.matches(actions)&&!r.single.has(first)&&item.text&&item.text.length<=200&&script(item.text)){
      let size=item.text.length;
      const cap=item.text.length>80?3:r.fast?8:5;
      for(let el=first.nextElementSibling;el&&items.length<cap;el=el.nextElementSibling){
        if(!pending.has(el)||el.tagName!==first.tagName||r.single.has(el)||r.active.has(el)||r.failed.has(el)||records.has(el)||r.done.has(el)||compact(el)||!candidate(el)||el.textContent.length>200)break;
        const rank=priority(r,el);
        if(!Number.isFinite(rank)||(rank>=innerHeight)!==item.background)break;
        const next=take(el,item.background);
        if(!next?.text||script(next.text)!==script(item.text)||r.shared.has(next.text)||size+next.text.length>420)break;
        if(next.text.length>80&&items.length>=3)break;
        if(texts.has(next.text)&&!r.reuse)break;
        size+=next.text.length;texts.add(next.text);items.push(next);pending.delete(el);
      }
    }
    const task=++sequence;
    const meta={session:r.id,task,background:item.background,profile:r.profile,webProfile:r.webProfile,localOnly:r.localOnly,fresh:!r.reuse,
      preview:r.modern&&mode==='both'&&item.text.length>180&&first.matches('p,blockquote')};
    const job={items,meta,texts};
    for(const i of items)r.active.add(i.el);
    if(r.reuse&&item.text)for(const text of texts)r.shared.set(text,job);
    if(!item.title&&item.parts.some(p=>!p.fixed&&!alreadyChinese([p])))r.started=true;
    r.tasks.set(task,job);return job;
  }
  function checkJob(job){if(job.cancelled||reading?.id!==job.meta.session)throw Error('已取消');}
  async function processJob(r,job){
    const {items,meta,texts}=job,first=items[0];
    try{
      let lines,values;
      if(texts.size>1){
        const batch=[...texts];
        const response=await chrome.runtime.sendMessage({kind:'translate',action:'page',lines:batch,target:lang,...meta});
        checkJob(job);
        if(response?.error)throw Error(response.error);
        if(!Array.isArray(response?.items)||response.items.length!==batch.length||response.items.some(v=>typeof v!=='string'||!v.trim())){
          if(++r.misses>=2)r.batch=false;
          for(const {el} of items){r.single.add(el);pending.add(el);}return;
        }
        values=new Map(batch.map((x,i)=>[x,response.items[i]]));
      }else if(first.text){
        values=new Map([[first.text,await request(first.text,'page',lang,job)]]);
      }else{
        lines=first.title?[[{sources:first.parts,raw:first.parts.map(p=>p.raw).join(''),value:clean(first.title.textContent)}]]:await translateLines(first.parts,epoch,'page',job);
      }
      checkJob(job);job.preview?.remove();
      for(const item of items){
        const {el,parts,title,text}=item;
        if(!sameSource(item)){if(el.isConnected&&r.near.has(el))pending.add(el);continue;}
        r.done.add(el);
        if(item.ui){
          const value=values.get(text).trim();
          if(r.reuse&&r.labels.size<512)r.labels.set(text,value);
          renderLabel(el,parts,text,value);continue;
        }
        if(values){
          const raw=parts[0].raw,value=values.get(text).trim();
          lines=value===text?[]:[[{sources:parts,raw,value:raw.match(/^\s*/)[0]+value+raw.match(/\s*$/)[0]}]];
        }
        render(el,lines,parts,title);
      }
    }catch(e){
      if(reading===r&&!job.cancelled){
        for(const item of items)failed(r,item,e.message);
        if(/未允许网页|模型已更改|网页模型已移除|请先打开译窗|请打开译窗|API 40[123]/.test(e.message))r.paused=true;
      }
    }finally{
      job.preview?.remove();r.tasks.delete(meta.task);
      for(const {el} of items){
        r.active.delete(el);
        if(job.cancelled&&r===reading&&r.near.has(el))pending.add(el);
      }
      for(const text of texts)if(r.shared.get(text)===job)r.shared.delete(text);
      if(reading===r)drain(r);
    }
  }
  function drain(r){
    if(reading!==r||!r.ready||r.scrolling)return;
    while(!r.paused&&!document.hidden&&r.tasks.size<r.width){
      const job=nextJob(r);if(job===undefined)break;
      if(job)processJob(r,job);
    }
    busy=r.tasks.size>0;
    if(!busy&&r.observed&&!r.audit&&!document.hidden){
      // One viewport pass after first paint. Never submit a completed or failed label twice.
      r.audit=setTimeout(()=>revisit(r,r.near),320);
    }
    if(!busy&&r.failed.size&&!records.size){
      const message=r.message;failedMode=mode;reset();error=message;notify();show(error);return;
    }
    notify();
  }
  function enqueue(r,el){
    if(r.active.has(el)||r.failed.has(el)||r.done.has(el)||records.has(el))return;
    // Known labels should not wait behind long paragraphs or consume a model slot.
    // Re-read unknown labels at dispatch time in case the site has changed them.
    if(compact(el)&&(!candidate(el)||!take(el,false)))return;
    pending.add(el);
  }
  function revisit(r,targets){
    if(reading!==r)return;
    for(const el of targets){
      if(el.isConnected&&r.near.has(el)&&priority(r,el)<innerHeight)enqueue(r,el);
    }
    drain(r);
  }
  function checkRevealed(r){
    if(!r.unread.size||r.recheck)return;
    r.recheck=setTimeout(()=>{r.recheck=0;revisit(r,r.unread);},100);
  }
  function watch(r){
    observer?.disconnect();pending.clear();r.near.clear();r.unread.clear();
    const margin=Math.ceil(innerHeight*r.screens);
    observer=new IntersectionObserver((entries,source)=>{
      if(reading!==r||source!==observer)return;
      r.observed=true;
      for(const entry of entries){
        const el=entry.target;
        if(entry.isIntersecting){r.near.add(el);enqueue(r,el);}
        else{r.near.delete(el);r.unread.delete(el);pending.delete(el);}
      }
      drain(r);
    },{rootMargin:`${margin}px 0px`});
    r.hasCandidates=false;scan(document);scanRoots(document.body);
    // No eligible nodes means the observer may never send a first callback.
    if(!r.hasCandidates&&!r.tasks.size){busy=false;notify();}
  }
  function configure(r,prefs){
    r.fast=prefs.speed==='fast';r.reuse=prefs.reuse!==false;
    r.screens=prefs.prefetch===false||prefs.speed==='eco'?0:r.fast?2:1;
    r.width=!r.modern||prefs.speed==='eco'?1:r.local?2:4;
    r.batch=r.modern&&r.local&&r.canBatch&&r.misses<2&&lang!=='自动互译';
    watch(r);
  }
  async function start(r){
    const [info,prefs]=await Promise.all([chrome.storage?chrome.runtime.sendMessage({kind:'modelStatus'}).catch(()=>null):null,
      chrome.storage?.local.get(['webPerformance','webModel',siteKey,localKey]).catch(()=>null)]);
    if(reading!==r)return;
    if(chrome.storage&&!prefs){
      failedMode=mode;reset();error='无法读取网页模型设置，请刷新页面后重试。';notify();show(error);return;
    }
    // Freeze the route for the whole page, including later scrolls and retries.
    const route=prefs?.[siteKey];
    r.webProfile=(route||prefs)?.webModel||'';r.localOnly=!!prefs?.[localKey];
    if(route?.lang)lang=route.lang;
    const selected=info?.models?.find(p=>p.id===r.webProfile);
    if((chrome.storage&&(!info||info.error))||(r.webProfile&&!selected)){
      failedMode=mode;reset();error=info?.error||(!info?.models?'请启动新版译窗桌面端，或改为跟随桌面端。':'网页模型已移除，请重新选择模型。');
      notify();show(error);return;
    }
    r.profile=selected?.id||info?.profile;r.model=selected?.name||info?.model;r.modern=info?.protocol===2;
    r.local=selected?.local??info?.local;r.canBatch=selected?.batch??info?.batch;r.ready=true;
    if(r.localOnly&&(!info?.sitePolicy||!r.local)){
      failedMode=mode;reset();error=!info?.sitePolicy?'本站仅用本地，请启动新版桌面端。':'本站仅允许本地翻译，请选择本地模型。';notify();show(error);return;
    }
    configure(r,prefs?.webPerformance||{});
  }
  function scrolled(){
    const r=reading;if(!r?.ready)return;
    if(scrollY!==r.y)r.up=scrollY<r.y;
    r.y=scrollY;r.scrolling=true;clearTimeout(r.timer);
    r.timer=setTimeout(()=>{
      if(r!==reading)return;
      r.scrolling=false;
      for(const job of r.tasks.values())if(!job.cancelled&&job.items.every(({el})=>!r.near.has(el)||priority(r,el)===Infinity)){
        job.cancelled=true;cancelPage(r,job.meta.task);job.preview?.remove();
        for(const text of job.texts)if(r.shared.get(text)===job)r.shared.delete(text);
        for(const {el} of job.items)if(r.near.has(el))pending.add(el);
      }
      drain(r);
    },95);
  }
  function retryFailed(r){
    if(!r?.ready||!r.failed.size)return;
    r.paused=false;r.message='';
    for(const [el,button] of r.failed){
      button?.remove();r.single.add(el);
      if(el.isConnected&&r.near.has(el))pending.add(el);
    }
    r.failed.clear();drain(r);
  }
  function switchView(r,next,style){
    // Change presentation without reading the new preference, cancelling work,
    // or asking the model to reproduce already translated paragraphs.
    mode=next;appearance=style||{};hideTools();
    for(const [el,rec] of [...records]){
      restore(el,rec);records.delete(el);
      if(!el.isConnected||!candidate(el))continue;
      if(rec.ui)renderLabel(el,rec.parts,rec.source,rec.text);
      else if(rec.title&&mode==='both'){r.titles.add(el);r.done.delete(el);}
      else if(mode==='only'&&rec.lines.some(line=>!joinReading(line.flatMap(x=>x.sources||[x]))&&line.some(x=>x.sources?.length>1&&x.sources.some(p=>p.node.parentElement.closest(actions))))){
        // Merged prose cannot be written over independent clickable anchors.
        r.done.delete(el);if(r.near.has(el))pending.add(el);
      }else render(el,rec.lines,rec.parts,rec.title,true);
    }
    if(mode==='only'){for(const el of r.titles)if(el.isConnected&&r.near.has(el))pending.add(el);r.titles.clear();}
    if(r.ready)drain(r);else notify();
  }
  function run(q){
    if(q.kind==='retryFailed'){retryFailed(reading);return;}
    if(q.kind==='deferWeb'){
      if(reading?.ready){reading.deferred=q.setting;notify();}
      return;
    }
    if(q.mode==='input'){globalThis.yichuangInput?.open();return;}
    if(q.mode==='selection'){quick(q.lang);return;}
    const next=q.mode==='toggle'?(mode==='off'?'both':'off'):q.mode;
    if(!q.restart&&reading&&next!=='off'){
      if(next===mode)restyle(q.style);else switchView(reading,next,q.style);return;
    }
    reset();if(next==='off'){notify();return;}
    busy=true;
    mode=next;lang=q.lang;appearance=q.style||{};const session=epoch;notify();
    const r=reading={id:session,tasks:new Map(),titles:new Set(),active:new Set(),failed:new Map(),shared:new Map(),near:new Set(),done:new WeakSet(),unread:new Set(),labels:new Map(),single:new WeakSet(),misses:0,up:false,y:scrollY,events:new AbortController()};
    document.addEventListener('visibilitychange',()=>{
      if(document.hidden){
        for(const job of r.tasks.values())if(job.meta.background){job.cancelled=true;cancelPage(r,job.meta.task);}
      }else drain(r);
    },{signal:r.events.signal});
    document.addEventListener('transitionend',()=>checkRevealed(r),{capture:true,signal:r.events.signal});
    document.addEventListener('animationend',()=>checkRevealed(r),{capture:true,signal:r.events.signal});
    start(r);
    changes=new MutationObserver(entries=>{
      if(session!==epoch)return;
      const before=records.size;
      let contentChanged=false;
      for(const change of entries){
        if(change.type==='attributes'){
          if(!r.ready)continue;
          const node=change.target;
          if(node.closest('[data-yc-result]'))continue;
          // Class/style mutations are frequent. Only revisit previously invisible
          // text, and let IntersectionObserver handle display:none -> visible.
          const optChanged=change.attributeName==='class'&&node.classList.contains('notranslate')!==/(?:^|\s)notranslate(?:$|\s)/.test(change.oldValue||'');
          if(!optChanged&&(change.attributeName==='class'||change.attributeName==='style')){
            checkRevealed(r);continue;
          }
          // Inline opt-outs affect the enclosing paragraph, not just descendants.
          if(optChanged||['translate','contenteditable','inert','hidden','aria-hidden'].includes(change.attributeName)){
            let owner=node.parentElement?.closest(selector);
            while(owner&&!records.has(owner)&&!r.done.has(owner)&&!r.failed.has(owner))owner=owner.parentElement?.closest(selector);
            if(owner){
              if(records.has(owner))restore(owner,records.get(owner));
              records.delete(owner);r.done.delete(owner);r.failed.get(owner)?.remove();r.failed.delete(owner);
              observer.unobserve(owner);if(candidate(owner))observer.observe(owner);
            }
          }
          if(node.closest(ignore)){
            for(const [el,button] of r.failed)if(node.contains(el)){button?.remove();r.failed.delete(el);}
            for(const [el,record] of records)if(node.contains(el)){
              restore(el,record);records.delete(el);r.done.delete(el);observer.unobserve(el);
            }
          }else{scan(node);scanRoots(node);checkRevealed(r);}
          continue;
        }
        if(change.type==='characterData'&&writes.get(change.target)===change.target.data)continue;
        if(change.type==='childList'&&[...change.addedNodes,...change.removedNodes].every(n=>n.nodeType===1&&n.hasAttribute('data-yc-result')))continue;
        const parent=change.target.nodeType===1?change.target:change.target.parentElement||change.target.host;
        if(!parent?.isConnected||parent.closest('[data-yc-result]'))continue;
        contentChanged=true;
        let el=parent.closest(selector);
        while(el&&!records.has(el)&&!r.active.has(el)&&!r.done.has(el)&&!candidate(el))el=el.parentElement?.closest(selector);
        if(el){
          r.done.delete(el);r.unread.delete(el);r.failed.get(el)?.remove();r.failed.delete(el);
          if(records.has(el))restore(el,records.get(el));records.delete(el);observer?.unobserve(el);
        }
        if(!r.ready)continue;
        if(el)scan(el);
        for(const n of change.addedNodes)if(n.nodeType===1&&n.isConnected&&!n.hasAttribute('data-yc-result')){scan(n);scanRoots(n);}
      }
      if(!contentChanged){if(records.size!==before)notify();return;}
      // A virtual list can remove an entire subtree while a request is pending.
      for(const el of r.titles)if(!el.isConnected)r.titles.delete(el);
      for(const el of r.near)if(!el.isConnected){r.near.delete(el);r.unread.delete(el);pending.delete(el);observer?.unobserve(el);}
      for(const [el,record] of records)if(!el.isConnected){restore(el,record);r.done.delete(el);records.delete(el);observer?.unobserve(el);}
      for(const [el,button] of r.failed)if(!el.isConnected){button?.remove();r.failed.delete(el);}
      if(records.size!==before)notify();
    });
    changes.observe(document.body,observeText);
  }
  function restyle(style){
    appearance=style||{};
    for(const [el,record] of records)applyStyle(el,record);
  }
  addEventListener('scroll',()=>{if(toolTarget)hideTools();scrolled();},true);
  addEventListener('resize',()=>{hideTools();if(reading?.ready)watch(reading);});
  addEventListener('pagehide',()=>{if(reading)reset();});
  chrome.storage?.onChanged?.addListener((changes,area)=>{
    if(area==='local'&&changes[localKey]?.newValue&&reading&&!reading.localOnly){
      // Drop queued jobs and previews before an existing cloud session can resume.
      reset();notify();return;
    }
    if(area==='local'&&changes.webPerformance&&reading?.ready)configure(reading,changes.webPerformance.newValue||{});
  });
  globalThis.yichuangReader=Object.assign(run,{status});
  chrome.runtime.onMessage.addListener((q,_,reply)=>{
    if(q.kind==='readerProgress'){progress(q);return;}
    if(q.kind==='readerStyle')restyle(q.style);
    else if(q.mode||q.kind==='deferWeb'||q.kind==='retryFailed')run(q);
    else if(q.kind!=='readerStatus')return;
    reply(status());
  });
})();
