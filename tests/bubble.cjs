const {chromium}=require('playwright');
const path=require('node:path');
const assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
const extension=path.resolve(__dirname,'../extension');
const shot=filename=>path.resolve(__dirname,'../.tools/'+filename+'.png');
const script=name=>({path:path.join(extension,name)});
async function permissions(){
 const vm=require('node:vm'),fs=require('node:fs');
 const saved={},scripts=new Map();let allowed=false,denied=false,requests=0,upgrade;
 const chrome={storage:{local:{get:async()=>({...saved}),set:async data=>Object.assign(saved,data)}},
  permissions:{contains:async()=>allowed,request:async()=>{requests++;return allowed=!denied;},remove:async()=>{allowed=false;}},
  scripting:{getRegisteredContentScripts:async q=>[...scripts.values()].filter(r=>!q||q.ids.includes(r.id)),
    registerContentScripts:async records=>records.forEach(r=>{assert.ok(!scripts.has(r.id));scripts.set(r.id,r);}),
    unregisterContentScripts:async q=>q.ids.forEach(id=>scripts.delete(id)),
    updateContentScripts:async records=>records.forEach(r=>Object.assign(scripts.get(r.id),r))},
  runtime:{onInstalled:{addListener:f=>upgrade=f},onMessage:{addListener(){}}},tabs:{onRemoved:{addListener(){}}},commands:{onCommand:{addListener(){}}}};
 const ctx=vm.createContext({chrome,importScripts(){},URL,TextEncoder});
 for(const file of ['access.js','background.js'])vm.runInContext(fs.readFileSync(path.join(extension,file),'utf8'),ctx);
 await upgrade();assert.equal(requests,0);assert.equal(scripts.size,0);
 denied=true;await assert.rejects(ctx.enableGlobal('bubble'),/未授权/);assert.equal(saved.bubble,undefined);
 denied=false;await ctx.enableGlobal('selectionAuto');assert.equal(saved.bubble,true);assert.equal(saved.inputAuto,true);assert.equal(scripts.size,3);
 assert.deepEqual([...scripts.get('yc-bubble').js],['reader.js','web-options.js','bubble.js']);
 assert.equal((await ctx.siteAuto('https://example.org')).enabled,false);
 await ctx.disableGlobal('bubble');await upgrade();assert.equal(saved.bubble,false);assert.equal(scripts.size,2);
 delete saved.bubble;await upgrade();assert.equal(saved.bubble,true);assert.equal(requests,2);
 scripts.set('yc-bubble',{id:'yc-bubble',js:['reader.js','bubble.js']});await upgrade();
 assert.ok(scripts.get('yc-bubble').js.includes('web-options.js'));
 await ctx.disableGlobal('inputAuto');await ctx.disableGlobal('selectionAuto');await ctx.disableGlobal('bubble');assert.equal(allowed,false);
 await ctx.enableGlobal('selectionAuto');assert.equal(saved.bubble,false);assert.equal(scripts.has('yc-bubble'),false);assert.equal(scripts.has('yc-input'),false);
 console.log('Bubble: fresh install, denied access, first grant, upgrade, shared permission and explicit opt-out OK');
}
async function run(){
 await permissions();
 const browser=await chromium.launch({executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',headless:true});
 const errors=[];
 try{
  const page=await browser.newPage({viewport:{width:940,height:540},reducedMotion:'reduce'});
  page.setDefaultTimeout(3200);page.on('pageerror',e=>errors.push(e.message));
  await page.setContent(`<style>body{margin:68px 108px;font:20px/1.55 Segoe UI;color:#253653}p{margin:28px 0}h1{font-size:26px}</style><main><h1>Morning light</h1><p>Sunlight fills the room.</p><p>Birds sing outside the window.</p></main>`);
  await page.evaluate(()=>{
   const attach=Element.prototype.attachShadow;
   Element.prototype.attachShadow=function(init){return attach.call(this,{...init,mode:'open'});};
   window.saved={bubble:true};window.sent=[];window.storageListeners=[];window.listeners=[];
   window.dispatch=q=>{let result;for(const fn of listeners)fn(q,{},r=>result=r);return result;};
   Object.defineProperty(navigator,'clipboard',{value:{writeText:async t=>window.copied=t}});
   window.chrome={storage:{local:{get:async()=>({...saved}),set:async data=>{
    Object.assign(saved,data);for(const fn of storageListeners)fn(Object.fromEntries(Object.entries(data).map(([key,newValue])=>[key,{newValue}])),'local');
   }},onChanged:{addListener:f=>storageListeners.push(f)}},runtime:{onMessage:{addListener:f=>listeners.push(f)},sendMessage:async q=>{
    if(q.kind==='modelStatus')return {model:'本地 · HY-MT3 Flash 1.8B',profile:'flm',local:true,models:[{id:'flm',local:true,name:'HY-MT3 Flash 1.8B'},{id:'remote',local:false,name:'示例云端模型'}]};
    if(q.kind==='siteAuto'){if(q.enabled!==undefined)window.auto=q.enabled;return {enabled:!!window.auto};}
    if(q.kind==='openPanel'){window.opened=true;return {ok:true};}
    if(q.kind==='disableBubble'){await chrome.storage.local.set({bubble:false});return {ok:true};}
    sent.push(q);
    if(window.fail)return {error:'连接异常'};
    if(window.pause)return new Promise(resolve=>window.release=resolve);
    if(q.action==='retry')return {text:'新的译文'};
    if(q.action==='refine')return {text:'精译结果'};
    return {text:({'Morning light':'晨光','Sunlight fills the room.':'阳光洒满了房间。','Birds sing outside the window.':'窗外传来鸟鸣。'})[q.text]};
   }}};
  });
  const before=await page.locator('main').innerHTML();
  for(const file of ['reader.js','web-options.js','bubble.js','bubble.js'])await page.addScriptTag(script(file));
  const host=page.locator('[data-yc-result=bubble]'),orb=host.locator('#orb');
  await orb.waitFor();assert.equal(await host.count(),1);
  await page.waitForFunction(()=>document.querySelector('[data-yc-result=bubble]').shadowRoot.querySelector('section').hasAttribute('data-idle'),null,{timeout:5000});
  const resting=await orb.boundingBox();assert.ok(resting.x+resting.width>940);
  await page.mouse.move(934,resting.y+16);await host.locator('nav').waitFor();
  await orb.click();await page.waitForFunction(()=>yichuangReader.status().count===3);
  await page.mouse.move(20,20);await orb.hover();await host.locator('nav').waitFor();
  await page.screenshot({path:shot('bubble-preview')});
  await host.locator('#settings').click();await host.locator('#webModel').waitFor();await host.locator('#panel').click();assert.ok(await page.evaluate(()=>opened));
  const result=page.locator('p + [data-yc-result]').first();
  await result.hover();await page.getByText('复制',{exact:true}).click();assert.equal(await page.evaluate(()=>window.copied),'阳光洒满了房间。');
  await page.getByText('重译',{exact:true}).click();await page.getByText('新的译文').waitFor();
  await result.hover();await page.getByText('精译',{exact:true}).click();await page.getByText('精译结果').waitFor();
  assert.deepEqual(await page.evaluate(()=>sent.slice(-2).map(x=>[x.action,x.text])),[['retry','Sunlight fills the room.'],['refine','Sunlight fills the room.']]);
  await page.evaluate(()=>dispatch({kind:'readerStyle',style:{theme:'wash',size:'115',color:'#107964'}}));
  assert.equal(await result.evaluate(e=>e.style.color),'rgb(16, 121, 100)');assert.equal(await page.evaluate(()=>sent.length),5);
  await orb.hover();await host.locator('[data-mode=only]').click();await page.waitForFunction(()=>document.querySelector('p').textContent==='精译结果');
  await page.locator('p').first().hover();await page.getByText('重译',{exact:true}).click();await page.getByText('新的译文').waitFor();
  assert.equal(await page.evaluate(()=>sent.at(-1).text),'Sunlight fills the room.');
  await orb.click();assert.equal(await page.locator('main').innerHTML(),before);
  await orb.click();await page.waitForFunction(()=>yichuangReader.status().count===3);
  const initial=await page.evaluate(()=>sent.length);
  await orb.click({button:'right'});await host.locator('#webModel').selectOption('remote');
  await host.locator('#applyChoice').waitFor();assert.equal(await page.evaluate(()=>sent.length),initial);
  await host.locator('#later').click();assert.equal(await page.evaluate(()=>yichuangReader.status().webProfile),'');
  assert.ok(await page.evaluate(()=>yichuangReader.status().deferred));
  await host.locator('#lang').selectOption('英语');await host.locator('#applyChoice').waitFor();
  await page.screenshot({path:shot('bubble-model'),animations:'disabled'});
  await host.locator('#retranslate').click();await page.waitForFunction(()=>yichuangReader.status().count===3&&yichuangReader.status().webProfile==='remote');
  assert.ok(await page.evaluate(()=>sent.slice(-3).every(q=>q.profile==='remote'&&q.webProfile==='remote'&&q.target==='英语')));
  assert.ok(await host.locator('aside').isHidden());await orb.click({button:'right'});
  await host.locator('#always').click();assert.ok(await page.evaluate(()=>window.auto));
  await host.locator('#webModel').selectOption('');await host.locator('#lang').selectOption('简体中文');
  await orb.click();await page.waitForFunction(()=>yichuangReader.status().mode==='off');
  await orb.hover();await page.mouse.down();await page.mouse.move(48,146,{steps:8});await page.mouse.up();
  assert.equal(await page.evaluate(()=>saved.bubbleSide),'left');assert.equal(await page.evaluate(()=>yichuangReader.status().mode),'off');
  await page.mouse.move(400,400);await orb.click({button:'right'});await host.locator('#site').click();await host.waitFor({state:'detached'});
  await page.evaluate(()=>chrome.storage.local.set({['hideBubble:'+location.hostname]:false,bubbleSize:48}));await orb.waitFor();
  assert.equal((await orb.boundingBox()).width,48);
  await orb.hover();await host.locator('#more').click();await host.locator('#once').click();await host.waitFor({state:'detached'});
  await page.evaluate(()=>dispatch({kind:'showBubble'}));await orb.waitFor();
  await page.evaluate(()=>window.fail=true);await orb.click();await page.waitForFunction(()=>yichuangReader.status().error);await page.evaluate(()=>{window.fail=false;window.pause=true;});
  await orb.click();await page.waitForFunction(()=>window.release);await orb.click();await page.evaluate(()=>release({text:'迟到的结果'}));
  assert.equal(await page.locator('main').innerHTML(),before);
  await page.evaluate(()=>document.querySelector('main').requestFullscreen());await host.waitFor({state:'detached'});
  await page.evaluate(()=>document.exitFullscreen());await orb.waitFor();
  await orb.click({button:'right'});await host.locator('#disable').click();await host.waitFor({state:'detached'});
  console.log('Bubble hover, click, drag, panel, hiding, style, retry/refine, copy, restore and stale response OK');
  const panel=await browser.newPage({viewport:{width:372,height:598}});panel.setDefaultTimeout(3000);panel.on('pageerror',e=>errors.push(e.message));
  await panel.addInitScript(()=>{
    window.saved={bubble:true};window.scripts=['yc-bubble'];window.released=[];window.messages=[];window.mode='off';
    window.chrome={tabs:{query:async()=>[{id:1,url:location.search==='?restricted'?'edge://newtab/':'https://example.org/article'}],sendMessage:async(id,q)=>{messages.push(q);if(q.mode)mode=q.mode;return {mode,count:mode==='off'?0:3,lang:'简体中文',profile:'flm',webProfile:'',model:'HY-MT3 Flash 1.8B'};}},runtime:{sendMessage:async q=>q.kind==='panelTranslate'?(messages.push(q),{text:'Good night.'}):({inputVersion:1,model:'本地 · HY-MT3 Flash 1.8B',profile:'flm',local:true,models:[{id:'flm',name:'HY-MT3 Flash 1.8B',local:true},{id:'light',name:'混元轻量版',local:true},{id:'cloud',name:'示例云端模型',local:false}]})},
      permissions:{contains:async()=>true,request:async()=>!window.denied,remove:async q=>released.push(q)},
      scripting:{getRegisteredContentScripts:async q=>scripts.filter(id=>!q||q.ids.includes(id)).map(id=>({id})),registerContentScripts:async list=>scripts.push(list[0].id),unregisterContentScripts:async q=>window.scripts=scripts.filter(x=>!q.ids.includes(x)),executeScript:async()=>{}},
      storage:{local:{get:async()=>({...saved}),set:async data=>Object.assign(saved,data),remove:async key=>delete saved[key]}}};
  });
  await panel.goto(pathToFileURL(path.join(extension,'popup.html')).href);
  await panel.waitForFunction(()=>document.querySelector('#bubble').checked);
  await panel.screenshot({path:shot('popup-preview'),animations:'disabled'});
  await panel.click('#siteScope');await panel.selectOption('#webModel','light');await panel.selectOption('#lang','日语');
  assert.deepEqual(await panel.evaluate(()=>saved['siteRoute:example.org']),{webModel:'light',lang:'日语'});
  assert.ok(await panel.evaluate(()=>!saved.webModel&&!saved.lang));
  await panel.click('#localOnly');await panel.waitForFunction(()=>saved['localOnly:example.org']);
  await panel.click('#siteScope');await panel.waitForFunction(()=>!saved['siteRoute:example.org']&&!document.querySelector('#webModel').value);
  await panel.click('#localOnly');await panel.waitForFunction(()=>!saved['localOnly:example.org']);
  await panel.evaluate(()=>{saved.webModel='removed';});await panel.click('#model');
  await panel.getByText('原模型不可用，请重新选择。').waitFor();
  assert.equal(await panel.inputValue('#webModel'),'removed');
  await panel.selectOption('#webModel','');await panel.click('#model');
  await panel.waitForFunction(()=>document.querySelector('#modelHint').hidden);
  assert.equal(await panel.evaluate(()=>messages.filter(q=>q.mode).length),0);
  await panel.click('#main');await panel.waitForFunction(()=>document.querySelector('#main b').textContent==='恢复原文');
  await panel.selectOption('#webModel','cloud');await panel.waitForSelector('#applyChoice');
  assert.equal(await panel.evaluate(()=>saved.webModel),'cloud');assert.equal(await panel.evaluate(()=>messages.filter(q=>q.mode).length),1);
  await panel.click('#later');await panel.selectOption('#webModel','light');await panel.click('#retranslate');
  await panel.waitForFunction(()=>messages.some(q=>q.mode==='both'&&q.restart));await panel.selectOption('#webModel','');
  await panel.click('[data-page=styles]');await panel.click('[data-theme=line]');
  await panel.selectOption('#size','115');await panel.click('[data-color="#107964"]');
  assert.equal(await panel.evaluate(()=>saved.style.theme),'line');assert.equal(await panel.evaluate(()=>messages.filter(m=>m.kind==='readerStyle').length),3);
  await panel.emulateMedia({colorScheme:'dark'});await panel.waitForFunction(()=>document.querySelector('#preview').style.color==='rgb(109, 218, 191)');await panel.screenshot({path:shot('popup-style'),animations:'disabled'});
  await panel.click('#reset');await panel.click('#styles [data-page=home]');
  await panel.click('#inputPrefs');await panel.waitForFunction(()=>scripts.includes('yc-input'));assert.ok(await panel.isChecked('#inputAuto'));
  await panel.selectOption('#inputModel','light');await panel.selectOption('#inputSite','韩语');
  assert.ok(await panel.evaluate(()=>!saved.webModel&&saved.inputModel==='light'&&saved['inputTarget:example.org']==='韩语'&&!saved.inputDirect));
  await panel.screenshot({path:shot('popup-input'),animations:'disabled'});
  await panel.click('#inputAuto');await panel.waitForFunction(()=>!scripts.includes('yc-input'));await panel.click('#writing [data-page=home]');
  await panel.click('#selectionAuto');await panel.click('#bubble');
  assert.equal(await panel.evaluate(()=>released.length),0);await panel.click('#selectionAuto');
  assert.equal(await panel.evaluate(()=>released.length),1);
  await panel.evaluate(()=>window.denied=true);await panel.click('#bubble');await panel.waitForFunction(()=>!document.querySelector('#bubble').checked);
  await panel.click('[data-page=options]');await panel.selectOption('#speed','eco');
  assert.ok(await panel.isDisabled('#prefetch'));assert.equal(await panel.evaluate(()=>saved.webPerformance.speed),'eco');
  await panel.selectOption('#speed','fast');await panel.click('#prefetch');await panel.click('#reuse');
  assert.deepEqual(await panel.evaluate(()=>saved.webPerformance),{speed:'fast',prefetch:false,reuse:false});
  await panel.goto(pathToFileURL(path.join(extension,'popup.html')).href+'?restricted');await panel.waitForSelector('#standalone');
  await panel.getByText('桌面端已连接').waitFor();assert.ok(await panel.isHidden('#main'));
  await panel.selectOption('#webModel','light');await panel.selectOption('#lang','英语');
  assert.equal(await panel.evaluate(()=>saved.webModel),'light');assert.equal(await panel.evaluate(()=>saved.lang),'英语');
  await panel.fill('#quickText','晚安');assert.equal(await panel.evaluate(()=>messages.length),0);
  await panel.click('#quickRun');await panel.getByText('Good night.').waitFor();
  assert.deepEqual(await panel.evaluate(()=>messages),[{kind:'panelTranslate',text:'晚安',target:'英语',webProfile:'light'}]);
  await panel.screenshot({path:shot('popup-restricted'),animations:'disabled'});
  await panel.click('#inputPrefs');assert.ok(await panel.isEnabled('#inputAuto'));assert.ok(await panel.isHidden('#inputSite'));
  assert.deepEqual(errors,[]);console.log('Popup model, mode, live style, shared permissions and denied access OK');
 }finally{await browser.close();}
}
run().catch(e=>{console.error(e);process.exitCode=1});
