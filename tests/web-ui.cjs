const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const path=require('node:path');

async function run(){
  const browser=await chromium.launch({executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',headless:true});
  try{
    const p=await browser.newPage({viewport:{width:1200,height:900}}),errors=[];
    p.setDefaultTimeout(3200);p.on('pageerror',e=>errors.push(e.message));
    const labels=['Models','Datasets','Spaces','Buckets','Docs','Pricing','Log In','Sign Up'];
    const expected=['模型','数据集','应用空间','存储桶','文档','价格','登录','注册'];
    await p.setContent(`<style>body{font:16px/1.6 Segoe UI, Microsoft YaHei}nav ul{display:flex;gap:20px;list-style:none} .closed{visibility:hidden} .fade{opacity:0}</style>
      <header><nav aria-label="Main"><ul>${labels.map((s,i)=>`<li><a href="#link${i}"><svg width="14" height="14"><title>Icon only</title></svg> ${i===6?'Log <span>In</span>':s}</a></li>`).join('')}</ul></nav></header>
      <main><p>Models</p><p id="prose">A body paragraph with <a href="#inline">a link</a>.</p>
        <button id="save" title="Ctrl+S"><span>Save</span><kbd>Ctrl+S</kbd></button>
        <div role="tablist"><div role="tab">Overview</div></div>
        <div role="navigation"><a href="#home">Home</a><a href="#other">Custom workspace</a></div>
        <div role="menu" hidden><div role="menuitem">Settings</div></div>
        <aside><ul><li><a href="#other">Custom workspace</a><a href="#docs">Docs</a></li></ul><span>Support</span></aside>
        <form><label>Email<input type="email" value="private@example.org"></label><label>Password<input type="password" value="secret"></label>
          <textarea>Private draft</textarea><output>Private result</output><div role="textbox">Private entry</div><small>Required field</small><button>Submit</button></form>
        <footer><a href="#a">GitHub</a><a href="#b">Hugging Face</a><a href="#c">PyTorch</a><a href="#d">Privacy Policy</a></footer>
        <div translate="no"><button>Save</button></div><div contenteditable><p>Private message</p></div><code><button>Open</button></code>
        <div aria-hidden="true"><button>Hidden control</button></div><nav inert><a href="#help">Help</a></nav>
        <div class="closed" role="dialog"><button>Cancel</button></div>
        <button id="late" class="fade">Download</button><button id="same">Unchanged</button>
      </main>`);
    await p.evaluate(()=>{
      window.sent=[];window.clicks=0;window.link=document.querySelector('header a');
      link.onclick=e=>{e.preventDefault();clicks++;};
      window.chrome={storage:{local:{get:async()=>({})}},runtime:{onMessage:{addListener(){}},sendMessage:async q=>{
        if(q.kind==='modelStatus')return {protocol:2,local:true,batch:true};
        if(q.kind!=='translate')return {};
        const translate=t=>{sent.push(t);return t==='Unchanged'?t:'译'+t;};
        await new Promise(resolve=>setTimeout(resolve,16));
        return q.lines?{items:q.lines.map(translate)}:{text:translate(q.text)};
      }}};
    });
    await p.addScriptTag({path:path.resolve('extension/reader.js')});
    const mode=(mode,lang='简体中文')=>p.evaluate(q=>yichuangReader(q),{mode,lang,style:{size:135,color:'#1564ae'}});
    const text=(s,t)=>p.waitForFunction(([s,t])=>document.querySelector(s)?.innerText.trim()===t,[s,t]);
    const html=()=>p.locator('body').innerHTML();const original=await html();
    const links=()=>p.locator('header a').evaluateAll(nodes=>nodes.map(n=>n.innerText.trim()));
    await mode('both');await p.waitForSelector('#prose + [data-yc-result]');
    assert.deepEqual(await links(),expected);
    assert.equal(await p.locator('header a').first().getAttribute('title'),'Models');
    assert.equal(await p.locator('header [data-yc-result],aside [data-yc-result],form [data-yc-result]').count(),0);
    assert.equal(await p.locator('header a').first().evaluate(a=>getComputedStyle(a).fontSize),'16px');
    assert.equal(await p.locator('header svg').count(),8);
    await p.locator('header a').first().click();assert.equal(await p.evaluate(()=>clicks),1);
    await text('form button','提交');await text('form label','电子邮箱');await text('form small','译Required field');
    await text('#save span','保存');await text('aside span','支持');await text('footer a:last-child','隐私政策');
    await text('[role=tab]','概览');await text('aside li a','译Custom workspace');
    assert.equal(await p.locator('main p + [data-yc-result]').first().textContent(),'译Models');
    assert.equal(await p.locator('input[type=password]').inputValue(),'secret');
    assert.equal(await p.locator('[translate=no] button').innerText(),'Save');
    assert.equal(await p.locator('code button').innerText(),'Open');
    assert.deepEqual(await p.locator('footer a').allTextContents(),['GitHub','Hugging Face','PyTorch','隐私政策']);
    await p.waitForTimeout(500);
    const sent=await p.evaluate(()=>sent);
    assert.deepEqual(sent.sort(),['Models','A body paragraph with a link.','Custom workspace','Required field','Unchanged'].sort());
    await mode('off');assert.equal(await html(),original);
    await mode('only');await text('header a','模型');await text('main p','译Models');
    assert.deepEqual(await links(),expected);assert.equal(await p.locator('header a').first().getAttribute('title'),null);
    await p.evaluate(()=>{
      document.querySelector('[role=menu]').hidden=false;document.querySelector('nav[inert]').removeAttribute('inert');
      document.querySelector('[role=dialog]').classList.remove('closed');
      document.querySelector('aside').insertAdjacentHTML('beforeend','<button role="menuitem">Copy</button>');
      document.querySelector('#late').classList.remove('fade');
      link.lastChild.data=' Sign Out';
    });
    await text('header a','退出登录');await text('nav a[href="#help"]','帮助');await text('aside button','复制');
    await text('[role=menuitem]','设置');await text('[role=dialog] button','取消');await text('#late','下载');
    await mode('off');assert.equal(await p.evaluate(()=>link===document.querySelector('header a')),true);
    assert.equal((await links())[0],'Sign Out');assert.equal(await p.locator('#save').getAttribute('title'),'Ctrl+S');
    await p.evaluate(()=>{document.body.innerHTML='<nav><a href="#models">Models</a></nav>';sent.length=0;});
    await mode('both','日语');await text('nav a','译Models');assert.deepEqual(await p.evaluate(()=>sent),['Models']);
    await mode('off');
    // Keep a real slot occupied, then add a menu. Its dictionary entries must
    // render before the model releases the paragraph, even with a width of one.
    await p.evaluate(()=>{
      document.body.innerHTML='<main><p>Long job</p></main>';
      chrome.storage.local.get=async()=>({webPerformance:{speed:'eco'}});
      const send=chrome.runtime.sendMessage;
      chrome.runtime.sendMessage=q=>q.text==='Long job'?new Promise(resolve=>window.release=()=>resolve({text:'正文'})):send(q);
    });
    await mode('both');await p.waitForFunction(()=>window.release!==undefined);
    await p.evaluate(()=>document.body.insertAdjacentHTML('afterbegin','<nav><a href="#m">Models</a></nav>'));
    await text('nav a','模型');await p.evaluate(()=>release());await text('main p + [data-yc-result]','正文');
    await mode('off');
    // No attribute or text mutation: visibility changes only in the stylesheet.
    await p.evaluate(()=>{
      document.body.innerHTML='<nav><button id="reveal">Docs</button><a href="#card"><h2>Card heading</h2><p>Card paragraph</p></a></nav>';
      const style=document.createElement('style');document.head.append(style);window.sheet=style.sheet;sheet.insertRule('#reveal {opacity:0}');
      sent.length=0;
    });
    const card=await html();await mode('both');await p.waitForSelector('h2 + [data-yc-result]');
    assert.equal(await p.locator('#reveal').textContent(),'Docs');await p.evaluate(()=>sheet.deleteRule(0));
    await text('#reveal','文档');assert.deepEqual(await p.evaluate(()=>sent),['Card heading','Card paragraph']);
    await mode('off');assert.equal(await html(),card);assert.deepEqual(errors,[]);
    console.log('Navigation, actions, menu visibility, dynamic labels, protected inputs, dictionary, coalescing, languages and restore OK');
  }finally{await browser.close();}
}
run().catch(e=>{console.error(e);process.exitCode=1;});
