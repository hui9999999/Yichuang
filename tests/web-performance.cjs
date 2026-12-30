const {chromium}=require('playwright');
const path=require('node:path'),assert=require('node:assert/strict');
const vm=require('node:vm'),fs=require('node:fs');
async function messages(){
 let receive,reply;const sent=[];
 const channel={onMessage:{addListener:f=>reply=f},onDisconnect:{addListener(){}},postMessage:q=>sent.push(q)};
 const chrome={tabs:{onRemoved:{addListener(){}}},commands:{onCommand:{addListener(){}}},runtime:{id:'test',connectNative:()=>channel,onMessage:{addListener:f=>receive=f}}};
 vm.runInNewContext(fs.readFileSync('extension/background.js','utf8'),{chrome,URL,importScripts(){},crypto,setTimeout,clearTimeout});
 const call=q=>new Promise(resolve=>receive(q,{id:'test',tab:{id:1,url:'https://example.org/read'},documentId:'a'},resolve));
 const respond=(q,data)=>reply({id:q.requestId,data});
 const ping=call({kind:'modelStatus'});respond(sent.shift(),{protocol:2});await ping;
 let focus=true;chrome.windows={get:async id=>({id,focused:focus})};chrome.tabs.get=async()=>({active:true,windowId:2});
 const claim=(released,editing=false)=>new Promise(r=>receive({kind:'claimGesture',released,editing,text:'must not forward'},
   {id:'test',frameId:0,tab:{id:1,windowId:2,active:true,url:'https://example.org/read'}},r));
 const handshake=claim(Date.now());await new Promise(setImmediate);
 const packet=sent.shift();assert.deepEqual(Object.keys(packet).sort(),['action','editing','released','requestId']);assert.equal(packet.action,'claimGesture');
 respond(packet,{web:false});assert.equal((await handshake).web,false);
 const inputClaim=claim(Date.now(),true);await new Promise(setImmediate);assert.ok(sent[0].editing);respond(sent.shift(),{web:true});assert.equal((await inputClaim).web,true);
 focus=false;assert.equal((await claim(Date.now())).web,false);focus=true;assert.equal((await claim(Date.now()-5000)).web,false);assert.equal(sent.length,0);
 const pages=Array.from({length:8},(_,i)=>call({kind:'translate',action:'page',text:'page'+i,session:42,task:i+1}));
 assert.equal(sent.length,5);
 const quick=call({kind:'translate',action:'quick',text:'manual'});
 assert.equal(sent.length,6);respond(sent.pop(),{text:'manual'});assert.equal((await quick).text,'manual');
 while(sent.length){const q=sent.pop();respond(q,{text:q.text});}
 assert.deepEqual((await Promise.all(pages)).map(x=>x.text),pages.map((_,i)=>'page'+i));
 chrome.storage={local:{get:async()=>({webModel:'independent'})}};
 const selection=call({kind:'translate',action:'quick',text:'Selected words'});
 await new Promise(setImmediate);
 const selected=sent.shift();assert.equal(selected.profile,'independent');assert.equal(selected.webProfile,'independent');
 respond(selected,{text:'选中文字'});assert.equal((await selection).text,'选中文字');
 chrome.storage.local.get=async()=>({'siteRoute:example.org':{webModel:'private'},'localOnly:example.org':true,webModel:'global'});
 const old=call({kind:'translate',action:'quick',text:'Never upload'});await new Promise(setImmediate);
 assert.equal(sent[0].action,'status');respond(sent.shift(),{protocol:2});assert.match((await old).error,/新版/);assert.equal(sent.length,0);
 const scoped=call({kind:'translate',action:'quick',text:'Local'});await new Promise(setImmediate);
 respond(sent.shift(),{protocol:2,sitePolicy:true});await new Promise(setImmediate);
 const job=sent.shift();assert.ok(job.localOnly&&job.profile==='private');respond(job,{text:'本地'});await scoped;
 const input={kind:'translate',action:'input',profile:'local',text:'draft',session:'draft-1'};
 assert.match((await call(input)).error,/新版/);assert.equal(sent.length,0);
 const latest=call({kind:'modelStatus'});respond(sent.shift(),{protocol:2,sitePolicy:true,inputVersion:1});await latest;
 const writing=call(input);await new Promise(setImmediate);const edit=sent.shift();assert.ok(edit.localOnly&&edit.action==='input'&&edit.webProfile==='local'&&edit.preview);
 respond(edit,{text:'草稿'});assert.equal((await writing).text,'草稿');
 chrome.storage.local.get=async()=>({'inputBlocked:example.org':true});assert.match((await call(input)).error,/禁用/);assert.equal(sent.length,0);
 let release;chrome.storage.local.get=()=>new Promise(r=>release=r);const pending=call(input);await call({kind:'cancelPage',session:input.session});release({});assert.match((await pending).error,/取消/);assert.equal(sent.length,0);
 chrome.storage.local.get=async()=>{throw Error('unavailable');};
 assert.match((await call({kind:'translate',action:'quick',text:'Private'})).error,/无法读取/);assert.equal(sent.length,0);
 const stop=call({kind:'translate',action:'page',text:'old',session:43,task:1});
 await call({kind:'cancelPage',session:43});assert.equal(sent[1].cancelId,sent[0].requestId);
 respond(sent[1],{});respond(sent[0],{error:'已取消'});assert.ok((await stop).error);
 console.log('Multiplexed responses, queue bounds, quick priority and cancellation routing OK');
}
async function test(){
 await messages();
 const browser=await chromium.launch({executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',headless:true});
 try{
  const p=await browser.newPage({viewport:{width:950,height:780}}),errors=[];
  p.setDefaultTimeout(4500);p.on('pageerror',e=>errors.push(e.message));
  await p.setContent('<style>p{margin:0;font:16px/25px sans-serif}</style><main></main>');
  await p.evaluate(()=>{
   window.config={};window.send=[];window.fail=true;window.active=window.peak=0;
   window.chrome={storage:{local:{get:async()=>{if(config.unreadable)throw Error('storage');return {webPerformance:config,webModel:config.webModel};}}},runtime:{onMessage:{addListener:f=>window.onReader=f},sendMessage:async q=>{
    if(q.kind==='modelStatus')return {protocol:2,profile:'fake',models:[{id:'chosen',name:'Test',local:true,batch:false}],local:!!config.local,batch:!!config.batch};
    send.push(q);if(q.kind==='cancelPage')return {};
    peak=Math.max(peak,++active);
    if(q.preview)setTimeout(()=>onReader({...q,kind:'readerProgress',value:'部分。'},null,()=>{}),20);
    await new Promise(r=>setTimeout(r,q.preview?350:q.text==='Alpha'?140:40));active--;
    if(fail&&q.text==='Broken')return {error:'单段异常'};
    if(q.lines)return {items:config.malformed?null:q.lines.map(t=>'译'+t)};
    return {text:'译'+q.text};
   }}};
  });
  await p.addScriptTag({path:path.resolve('extension/reader.js')});
  const start=(texts,config={})=>p.evaluate(({texts,config})=>{
   yichuangReader({mode:'off'});window.send=[];window.peak=0;window.config=config;
   document.querySelector('main').innerHTML=texts.map(t=>`<p>${t}</p>`).join('');
   if(config.spacing){
    const [,next,far]=document.querySelectorAll('p');
    next.style.cssText='position:absolute;top:1400px';far.style.cssText='position:absolute;top:1900px';
   }
   yichuangReader({mode:'both',lang:'简体中文'});
  },{texts,config});
  const done=n=>p.waitForFunction(n=>yichuangReader.status().count===n&&!yichuangReader.status().busy,n);
  const rows=()=>p.locator('main [data-yc-result=""]').allTextContents();
  const texts=['Alpha','Beta','Alpha','Broken','Delta','Final'];
  await start(texts);await done(5);
  assert.equal(await p.evaluate(()=>peak),4);assert.equal(await p.evaluate(()=>send.filter(q=>q.text==='Alpha').length),1);
  assert.deepEqual(await rows(),texts.filter(t=>t!=='Broken').map(t=>'译'+t));
  await p.evaluate(()=>window.fail=false);await p.locator('[data-yc-result=retry]').click();await done(6);
  assert.deepEqual(await rows(),texts.map(t=>'译'+t));
  for(const malformed of [true,false]){
   await start(texts,{local:true,batch:true,malformed});await done(6);
   assert.ok(await p.evaluate(()=>send.some(q=>q.lines)));assert.deepEqual(await rows(),texts.map(t=>'译'+t));
  }
  await start(texts,{local:true,batch:false});await done(6);assert.ok(!await p.evaluate(()=>send.some(q=>q.lines)));
  await start(texts,{speed:'eco',reuse:false});await done(6);assert.equal(await p.evaluate(()=>peak),1);assert.ok(await p.evaluate(()=>send.every(q=>q.fresh)));
  await start(['A long paragraph with sentences. '.repeat(12)]);await p.waitForSelector('[data-yc-result=preview]');
  await p.evaluate(()=>yichuangReader({mode:'off'}));await p.waitForTimeout(400);
  assert.equal(await p.locator('[data-yc-result]').count(),0);assert.ok(await p.evaluate(()=>send.some(q=>q.kind==='cancelPage')));
  // Before the first scroll the forward direction must already be down.
  await start(['Top','Next screen','Far away'],{spacing:true});
  await p.waitForFunction(()=>send.some(q=>q.text==='Next screen'&&q.background));
  assert.ok(!await p.evaluate(()=>send.some(q=>q.text==='Far away')));
  for(const config of [{webModel:'removed'},{unreadable:true}]){
   await start(['No fallback'],config);await p.waitForFunction(()=>yichuangReader.status().error);
   assert.ok(await p.evaluate(()=>!send.some(q=>q.kind==='translate')));
  }
  await start(Array.from({length:100},(_,i)=>'Line '+i),{speed:'eco',webModel:'chosen'});
  await p.waitForFunction(()=>send.length>0);const landing=await p.evaluate(()=>{
    config.webModel='';scrollTo(0,document.body.scrollHeight);
    return [...document.querySelectorAll('p')].find(el=>el.getBoundingClientRect().top>=0).textContent;
  });
  // Bilingual insertions push the last row out of the viewport in eco mode.
  assert.ok(Number(landing.split(' ')[1])>60);await p.waitForFunction(t=>send.some(q=>q.text===t),landing);assert.ok(!await p.evaluate(()=>send.some(q=>q.text==='Line 45')));
  assert.ok(await p.evaluate(()=>send.filter(q=>q.kind==='translate').every(q=>q.profile==='chosen'&&q.webProfile==='chosen')));
  await p.evaluate(()=>{
   yichuangReader({mode:'off'});scrollTo(0,0);window.send=[];window.config={};
   document.querySelector('main').innerHTML='<div id="widget"></div><article translate="no"><div id="ignore"></div></article>';
   window.shadow=document.querySelector('#widget').attachShadow({mode:'open'});shadow.innerHTML='<p>First widget</p>';
   document.querySelector('#ignore').attachShadow({mode:'open'}).innerHTML='<p>Do not send</p>';
   yichuangReader({mode:'both',lang:'简体中文'});
  });
  await done(1);await p.evaluate(()=>{shadow.querySelector('p').firstChild.data='Updated';shadow.appendChild(document.createElement('p')).textContent='Extra';});
  await done(2);assert.deepEqual(await p.evaluate(()=>[...shadow.querySelectorAll('[data-yc-result]')].map(n=>n.textContent)),['译Updated','译Extra']);
  assert.ok(!await p.evaluate(()=>send.some(q=>q.text==='Do not send')));
  await p.evaluate(()=>yichuangReader({mode:'off'}));assert.equal(await p.evaluate(()=>shadow.innerHTML),'<p>Updated</p><p>Extra</p>');
  assert.deepEqual(errors,[]);console.log('Reader: concurrent order, coalescing, retry, local batching/fallback, FLM, eco, progress, reset and jump OK');
 }finally{await browser.close();}
}
test().catch(e=>{console.error(e);process.exitCode=1;});
