const {chromium}=require('playwright'),path=require('node:path'),assert=require('node:assert/strict');
(async()=>{
 const browser=await chromium.launch({executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',headless:true});
 try{
  const p=await browser.newPage({viewport:{width:910,height:600},reducedMotion:'reduce'}),errors=[];
  p.setDefaultTimeout(3000);p.on('pageerror',e=>errors.push(e.message));
  await p.route('https://example.test/**',route=>route.fulfill({contentType:'text/html',body:`<!doctype html><meta charset=utf-8><style>body{margin:0;background:#f5f7fa;font:16px Segoe UI;color:#192b45}main{width:610px;margin:300px auto 0;padding:24px;background:white;border-radius:20px;border:1px solid #e1e6ed}textarea{font:16px/1.6 Segoe UI;border:1px solid #acc3ec;width:100%;border-radius:10px;padding:14px;box-sizing:border-box;outline:none}button{float:right;background:#235bcf;color:white;border:0;padding:8px 24px;border-radius:8px}footer{margin-top:12px;height:30px}aside{margin-top:240px}input,[contenteditable]{display:block;width:350px;min-height:40px;margin:16px;background:white}</style><form><main><textarea rows=3></textarea><footer>团队讨论<button>发送</button></footer></main></form><aside><input id=one><input type=password><input autocomplete=one-time-code><input placeholder=银行卡号><input readonly><div contenteditable id=edit></div><div contenteditable id=mixed>Hi <b>world</b><img alt=photo></div></aside>`}));
  await p.goto('https://example.test/compose');
  await p.evaluate(()=>{
   const attach=Element.prototype.attachShadow;Element.prototype.attachShadow=function(init){return attach.call(this,{...init,mode:'open'});};
   window.claims=[];window.saved={selectionAuto:true,inputAuto:true,lang:'法语',webModel:'remote'};window.sent=[];window.submitCount=0;
   document.querySelector('form').onsubmit=e=>{submitCount++;e.preventDefault()};
   window.chrome={storage:{local:{get:async()=>({...saved}),set:async q=>Object.assign(saved,q)},onChanged:{addListener:f=>window.changed=f}},runtime:{id:'test',onMessage:{addListener:f=>window.receive=f},sendMessage:async q=>{
    if(q.kind==='claimGesture'){claims.push(q);return {web:true};}
    if(q.kind==='modelStatus')return {inputVersion:1,inputLocal:'local',models:[{id:'local',name:'HY-MT3 Flash',local:true},{id:'remote',name:'Cloud',local:false}]};
    if(q.kind==='translate'){sent.push(q);if(window.waiting)await new Promise(r=>window.release=r);return {text:'Would you be available for a meeting at 3 PM tomorrow?',target:'英语'};}
    return {};
   }}};
  });
  await p.addScriptTag({path:path.resolve(process.argv[2]||'extension','input.js')});
  await p.addScriptTag({path:path.resolve(process.argv[2]||'extension','selection.js')});
  const host=p.locator('[data-yc-result=input]'),orb=host.locator('#orb'),draft=host.locator('#draft'),apply=host.locator('#apply'),undo=host.locator('#undo');
  await p.evaluate(()=>{
    const el=document.createElement('input');el.id='search';el.type='search';el.placeholder='搜索';
    el.style.cssText='position:absolute;top:30px;left:36px;box-sizing:border-box;padding:0 20px;width:820px;height:50px;border:1px solid #d4dfef;border-radius:18px;outline:none;font:18px Microsoft YaHei UI';
    document.body.append(el);
  });
  const search=p.locator('#search');await search.fill('日本故事');await orb.waitFor();
  const bar=await search.boundingBox(),mark=await orb.boundingBox();assert.ok(mark.x>bar.x+95&&mark.x<bar.x+116&&Math.abs(mark.y+mark.height/2-bar.y-bar.height/2)<2);
  await p.screenshot({path:'.tools/input-search.png',clip:{x:32,y:32,width:860,height:80}});
  await orb.click();await draft.fill('A Japanese story');
  const card=host.locator('article'),compact=await card.boundingBox();
  assert.ok(compact.x>=bar.x&&compact.x<mark.x&&Math.abs(compact.y-bar.y-bar.height-7)<2&&compact.width<=300&&compact.height<95,JSON.stringify(compact));
  await p.screenshot({path:'.tools/input-search-card.png',clip:{x:10,y:10,width:890,height:200}});
  await host.locator('#more').click();await host.getByText(/HY-MT3/).waitFor();await p.keyboard.press('Escape');assert.ok(await host.locator('#style').isHidden());
  await draft.fill('long text '.repeat(100));const expanded=await card.boundingBox();assert.ok(expanded.height>compact.height+80&&expanded.width<=360&&expanded.height<330);
  await draft.fill('short');assert.equal((await card.boundingBox()).height,compact.height);await p.keyboard.press('Escape');
  await search.evaluate(f=>f.style.top='525px');await search.fill('今天');await orb.click();await draft.fill('Today');
  const above=await card.boundingBox(),bottomBar=await search.boundingBox();assert.ok(Math.abs(above.y+above.height+7-bottomBar.y)<2,JSON.stringify({above,bottomBar}));
  await p.keyboard.press('Escape');await search.evaluate(f=>f.style.top='30px');await p.evaluate(()=>sent.length=0);
  await search.fill('日本故事'.repeat(16));await orb.waitFor();assert.ok((await orb.boundingBox()).y>=bar.y+bar.height);
  await search.evaluate(el=>el.remove());
  const input=p.locator('main textarea');await input.focus();assert.equal(await host.count(),0);
  await input.fill('  \n\u200b');await p.waitForTimeout(380);assert.equal(await host.count(),0);
  await input.fill('字');await orb.waitFor();await input.evaluate(f=>f.value='');await host.waitFor({state:'detached'});
  await input.fill('word');await orb.waitFor();const frozen=await orb.boundingBox();await orb.hover();
  await input.evaluate(f=>f.setSelectionRange(0,1));await p.waitForTimeout(120);assert.deepEqual(await orb.boundingBox(),frozen);
  await p.mouse.move(22,22);await p.waitForFunction(x=>document.querySelector('[data-yc-result=input]').getBoundingClientRect().left<x,frozen.x-5);
  await input.fill('');await host.waitFor({state:'detached'});
  await input.fill('hello world');await orb.waitFor();await input.dblclick({position:{x:27,y:25}});await p.waitForTimeout(80);
  assert.equal(await p.locator('[data-yc-result=selection]').count(),0);
  assert.ok(await p.evaluate(()=>claims.length===1&&claims[0].editing&&!claims[0].text&&sent.length===0));
  await input.fill('日本故事');assert.equal(await host.count(),0);await orb.waitFor();
  const edge=await input.boundingBox(),short=await orb.boundingBox();assert.ok(short.x>edge.x+70&&short.x<edge.x+115);
  await input.fill('日本故事，测试文字位置');await orb.waitFor();assert.ok((await orb.boundingBox()).x>short.x+60);
  await input.evaluate(f=>f.setSelectionRange(1,4));await p.waitForFunction(()=>document.querySelector('[data-yc-result=input]').getBoundingClientRect().left<300);
  await input.fill('第一行\n第二行');await orb.waitFor();assert.ok((await orb.boundingBox()).y>short.y+15);
  await input.fill('明天下午三点方便开个会吗？');await orb.waitFor();assert.equal(await p.evaluate(()=>sent.length),0);
  await orb.click();await apply.waitFor();await p.waitForFunction(()=>!document.querySelector('[data-yc-result]').shadowRoot.querySelector('#apply').disabled);
  await p.screenshot({path:'.tools/input-web.png',animations:'disabled'});
  assert.ok(await p.evaluate(()=>sent[0].profile==='local'&&sent[0].localOnly&&sent[0].target==='自动互译'));
  await draft.fill('Edited');await apply.click();await undo.waitFor();assert.equal(await input.inputValue(),'Edited');await undo.click();await host.waitFor({state:"detached"});assert.equal(await input.inputValue(),'明天下午三点方便开个会吗？');
  await input.fill('ABC 123 DEF');await input.evaluate(f=>f.setSelectionRange(4,7));await orb.click();await draft.fill('456');await apply.click();await undo.waitFor();assert.equal(await input.inputValue(),'ABC 456 DEF');await input.fill('new');assert.ok(await undo.isDisabled());await p.keyboard.press('Escape');
  await p.locator('#one').fill('Hello');await orb.click();await host.locator('#language').selectOption('日语');await p.waitForFunction(()=>sent.at(-1).target==='日语');assert.equal(await p.evaluate(()=>saved['inputTarget:example.test']),'日语');
  await p.locator('#one').evaluate(f=>f.value='updated');await apply.evaluate(b=>b.click());assert.equal(await p.locator('#one').inputValue(),'updated');await p.keyboard.press('Escape');
  for(const sel of ['input[type=password]','input[autocomplete]','input[placeholder]']){await p.locator(sel).fill('abc');assert.equal(await host.count(),0);}
  await p.addScriptTag({path:path.resolve(process.argv[2]||'extension','reader.js')});
  const count=await p.evaluate(()=>sent.length);
  await p.locator('[autocomplete]').selectText();await p.evaluate(()=>yichuangReader({mode:'selection',lang:'英语'}));
  await host.getByText(/验证码/).waitFor();assert.equal(await p.evaluate(()=>sent.length),count);await p.keyboard.press('Escape');
  await p.evaluate(()=>{const f=document.createElement('div');f.contentEditable='true';document.body.append(f);f.focus();f.innerHTML='<div><br></div><span>&nbsp;\u200b</span>';f.dispatchEvent(new InputEvent('input',{bubbles:true}));});
  await p.waitForTimeout(370);assert.equal(await host.count(),0);
  await p.locator('#edit').fill('Hello');await orb.click();await draft.fill('Hi');await apply.click();await undo.waitFor();assert.equal(await p.locator('#edit').innerText(),'Hi');await undo.click();await host.waitFor({state:"detached"});assert.equal(await p.locator('#edit').innerText(),'Hello');
  await p.locator('#mixed').click();await orb.click();await draft.waitFor();assert.ok(await apply.isHidden());assert.equal(await p.locator('#mixed img').count(),1);await p.keyboard.press('Escape');
  await p.evaluate(()=>{const label=document.createElement('label');label.textContent='验证码';label.htmlFor='private';document.body.append(label);const f=document.createElement('input');f.id='private';document.body.append(f);});
  await p.locator('#private').fill('abc');assert.equal(await host.count(),0);
  await input.fill('composing');await input.dispatchEvent('compositionstart');assert.equal(await host.count(),0);
  await input.dispatchEvent('compositionend');await orb.waitFor();
  await input.evaluate(f=>f.setSelectionRange(0,3));await orb.click();await input.evaluate(f=>f.setSelectionRange(4,7));
  await host.getByText(/原内容已变更/).waitFor();assert.ok(await apply.isDisabled());await p.keyboard.press('Escape');
  await p.locator('#one').fill('leave alone');await orb.click();
  await p.locator('#one').evaluate(f=>f.addEventListener('beforeinput',e=>e.preventDefault(),{once:true}));await apply.click();
  await host.getByText(/未允许替换/).waitFor();assert.equal(await p.locator('#one').inputValue(),'leave alone');await p.keyboard.press('Escape');
  await input.fill('controlled');await orb.click();await input.evaluate(f=>f.addEventListener('input',()=>f.value='kept by site',{once:true}));
  await apply.click();await host.getByText(/重写了内容/).waitFor();assert.ok(await apply.isDisabled());assert.equal(await input.inputValue(),'kept by site');await p.keyboard.press('Escape');
  await p.evaluate(()=>saved.inputDirect=true);await input.fill('Test');await orb.click();await undo.waitFor();assert.match(await input.inputValue(),/meeting/);await undo.click();await host.waitFor({state:"detached"});
  await p.evaluate(()=>window.waiting=true);await input.fill('old');await orb.click();await p.waitForFunction(()=>window.release);await input.fill('keep');await p.evaluate(()=>release());await p.waitForTimeout(150);assert.equal(await input.inputValue(),'keep');await p.keyboard.press('Escape');
  await p.locator('#one').fill('do not replace');await p.evaluate(()=>window.release=null);await orb.click();await p.waitForFunction(()=>window.release);await input.focus();await p.evaluate(()=>release());await p.waitForTimeout(120);assert.equal(await p.locator('#one').inputValue(),'do not replace');
  await p.evaluate(()=>{window.waiting=false;saved.inputModel='remote';saved['localOnly:example.test']=true;});await p.locator('#one').fill('Private');await orb.click();await host.getByText(/仅允许本地/).waitFor();assert.ok(await p.evaluate(()=>!sent.some(q=>q.profile==='remote')&&!submitCount));
  assert.deepEqual(errors,[]);console.log('Input: click only, local route, language memory, preview/edit, selection, undo, stale guards, IME, focus changes, beforeinput veto, controlled rollback, rich text, privacy, direct mode and no submit OK');
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1});
