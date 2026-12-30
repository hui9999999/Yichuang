const { chromium } = require('playwright');
const assert=require('node:assert/strict');
const crypto=require('node:crypto');
const manifest=require('../extension/manifest.json');
const {spawn}=require('node:child_process');
const path=require('node:path');
const id=Array.from(crypto.createHash('sha256').update(Buffer.from(manifest.key,'base64')).digest('hex').slice(0,32), x=>String.fromCharCode(97+parseInt(x,16))).join('');
assert.equal(id,'adafldgmbcofgbflehhdbgoknmbkahno');
async function run(){
 const browser=await chromium.launch({executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',headless:true});
 const native=spawn(path.resolve(__dirname,'../.tools/Yichuang.Tests.exe'),[`chrome-extension://${id}/`],{windowsHide:true});
 try{
  const page=await browser.newPage();page.on('pageerror',console.error);
  const nativeRequest=async q=>new Promise((resolve,reject)=>{
    const body=Buffer.from(JSON.stringify(q));const n=Buffer.alloc(4);n.writeUInt32LE(body.length);
    let data=Buffer.alloc(0);const timer=setTimeout(()=>reject(Error('Native timeout')),20000);
    const read=chunk=>{data=Buffer.concat([data,chunk]);if(data.length>=4&&data.length>=4+data.readUInt32LE()){
      clearTimeout(timer);native.stdout.off('data',read);resolve(JSON.parse(data.subarray(4).toString()));
    }};
    native.stdout.on('data',read);native.stdin.write(Buffer.concat([n,body]));
  });
  const status=await nativeRequest({action:'status'});
  assert.ok(status.models.some(m=>m.id==='fastflowlm'&&m.local));
  const web=await nativeRequest({action:'quick',webProfile:'fastflowlm',profile:'fastflowlm',text:'Good morning.',target:'简体中文'});
  assert.match(web.text,/\p{Script=Han}/u);console.log('Independent web model:',web.model,web.text);
  await page.exposeFunction('localTranslate',nativeRequest);
  await page.setContent('<main><p>The clouds are clearing.</p><pre><code>return 42</code></pre><p contenteditable="true">Unpublished text</p></main><input type="text" value="Good night."><input type="password">');
  await page.evaluate(()=>{globalThis.chrome={runtime:{onMessage:{addListener(){}},sendMessage:window.localTranslate}};});
  await page.evaluate(()=>{
    const attach=Element.prototype.attachShadow;
    Element.prototype.attachShadow=function(init){return attach.call(this,{...init,mode:'open'});};
  });
  await page.addScriptTag({path:path.resolve(__dirname,'../extension/reader.js')});
  const set=mode=>page.evaluate(mode=>yichuangReader({mode,lang:'简体中文'}),mode);
  const wait=async selector=>page.waitForSelector(selector,{timeout:15000});
  await set('both');await wait('main p + [data-yc-result]');const first=await page.locator('[data-yc-result]').allTextContents();console.log('Bilingual',first);assert.equal(first.length,1);assert.match(first[0],/[\u4e00-\u9fff]/);
  const retried=await nativeRequest({action:'retry',text:'The clouds are clearing.',target:'简体中文'});
  assert.match(retried.text,/\p{Script=Han}/u);
  const narrator=await nativeRequest({action:'page',text:'吾輩はここで始めて人間というものを見た。',target:'简体中文'});
  assert.match(narrator.text,/我/);assert.doesNotMatch(narrator.text,/吾[辈輩]|我们/);
  await page.evaluate(()=>document.querySelector('main').insertAdjacentHTML('beforeend','<p>Good morning.</p>'));
  await wait('main [data-yc-result]:last-child');assert.equal(await page.locator('main [data-yc-result]').count(),2);
  await set('off');assert.equal(await page.locator('[data-yc-result]').count(),0);
  const waitChinese=selector=>page.waitForFunction(s=>/[\u4e00-\u9fff]/.test(document.querySelector(s)?.textContent),selector,{timeout:25000});
  await set('only');await waitChinese('main p');assert.equal(await page.locator('p').first().isVisible(),true);
  await set('off');assert.equal(await page.locator('p').first().innerText(),'The clouds are clearing.');
  await page.evaluate(()=>{chrome.storage={local:{get:async()=>({})}};chrome.runtime.sendMessage=q=>localTranslate(q.kind==='modelStatus'?{action:'status'}:q.action==='input'?{...q,webProfile:q.profile}:q);});
  await page.addScriptTag({path:path.resolve(__dirname,'../extension/input.js')});
  await page.locator('input[type=text]').focus();await set('input');
  await page.locator('[data-yc-result=input] #apply').click({timeout:8000});
  assert.match(await page.locator('input[type=text]').inputValue(),/[\u4e00-\u9fff]/);
  await page.locator('[data-yc-result=input] #undo').click({timeout:3000});
  assert.equal(await page.locator('input[type=text]').inputValue(),'Good night.');
  await page.locator('input[type=password]').focus();await set('input');await page.locator('div[data-yc-result]').waitFor();assert.equal(await page.locator('div[data-yc-result]').count(),1);
  assert.match(await page.locator('div[data-yc-result]').innerText().then(async()=>page.evaluate(()=>document.querySelector('div[data-yc-result]').shadowRoot.textContent)),/密码/);
  await page.keyboard.press('Escape');await set('off');
  await page.evaluate(()=>{delete chrome.storage;chrome.runtime.sendMessage=window.localTranslate;});
  const fs=require('node:fs');
  const saved=path.resolve(__dirname,'../.tools/benchmarks.html');
  const real=process.env.YC_BENCHMARK==='1';
  const fixture=real?fs.readFileSync(saved,'utf8').match(/<main\b[^]*?<\/main>/)[0]:`<main>
    <h1 class="headline-xl" style="font-size:48px;font-weight:700">Measured on real laptops.</h1>
    <div class="copy-lg"><p>Find the results in <code>docs/benchmarks</code> to compare models.</p></div>
    <div><a class="btn" href="/docs/benchmarks/">View benchmark docs</a></div>
    <p class="metric-card__label">Qwen 3 0.6B</p><p class="metric-card__value" style="font-size:32px">80 tps</p>
    <p class="metric-card__desc">A computer with 32 GB DRAM</p><p class="metric-card__desc">Prefill speed: 1,356 tps with 2K prompt</p>
    <p><a id="inline" href="#hello">Good morning.</a> <strong>Good night.</strong></p>
    <form><button>Submit</button></form><button id="cta">Learn more</button>
  </main>`;
  await page.setViewportSize({width:1440,height:950});
  await page.evaluate(html=>{document.body.innerHTML=html;window.clicks=0;document.querySelector('.btn').onclick=e=>{e.preventDefault();window.clicks++};},fixture);
  if(real)await page.addStyleTag({path:saved.replace('.html','.css')});
  const snapshot=()=>page.evaluate(()=>[...document.querySelectorAll('h1,.metric-card__value,.metric-card__label')].map(el=>[el.tagName==='H1'?'':el.textContent,getComputedStyle(el).fontSize,getComputedStyle(el).fontWeight]));
  const original=await page.locator('main').innerHTML(),before=await snapshot();
  await set('only');await waitChinese('h1');await waitChinese('.copy-lg p');await waitChinese('.btn');
  await waitChinese('.metric-card__desc');await waitChinese('.metric-card:last-child .metric-card__desc,main>p.metric-card__desc:nth-of-type(4)');
  assert.deepEqual(await snapshot(),before);
  assert.equal(await page.locator('code').first().textContent(),'docs/benchmarks');
  assert.match(await page.locator('.metric-card__desc').first().innerText(),/32 GB DRAM/);
  assert.match((await page.locator('.metric-card__desc').allTextContents()).join(' '),/1,356 tps.*2K/);
  assert.equal(await page.locator('.btn').first().getAttribute('href'),'/docs/benchmarks/');
  await page.locator('.btn').first().click();assert.equal(await page.evaluate(()=>window.clicks),1);
  if(real){
    await waitChinese('.copy-lg p:nth-child(2)');
    console.log(await page.locator('.section--hero').innerText(),await snapshot());
    await page.locator('.section--hero').screenshot({path:path.resolve(__dirname,'../.tools/benchmarks-after.png')});
  }else{
    await waitChinese('#inline');await waitChinese('strong');await waitChinese('#cta');
    assert.equal(await page.locator('form button').textContent(),'提交');
  }
  await set('off');assert.equal(await page.locator('main').innerHTML(),original);
  await page.evaluate(()=>{document.body.innerHTML='<p>Good morning.</p>';});
  await set('only');await waitChinese('p');
  await page.evaluate(()=>document.querySelector('p').firstChild.data='Good night.');
  await waitChinese('p');await set('off');assert.equal(await page.locator('p').textContent(),'Good night.');
  console.log('Benchmark typography, units, code, actions, dynamic text and restoration OK');
  console.log('Input replacement and undo, dynamic paragraphs, protected content, restore, translated-only, and password exclusion OK');
  await require('./reader-lines.cjs')(page);
  await require('./reader-ruby.cjs')(page);
  await require('./selection.cjs')(page);
 }finally{native.stdin.end();await browser.close();}
}
run().catch(e=>{console.error(e);process.exitCode=1;});

