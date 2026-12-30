const assert=require('node:assert/strict');
module.exports=async function readerRuby(page){
  await page.evaluate(()=>{
    document.body.innerHTML=`<main lang="zh-Hans"><header><h1 lang="ja"><ruby>吾輩は猫である<rt>わがはいはねこである</rt></ruby></h1><p class="r-title-zh">我是猫</p></header>
      <p lang="ja" id="book"><a data-href="/word"><ruby>吾輩<rp>(</rp><rt>わがはい</rt><rp>)</rp></ruby></a>は<a data-href="/cat">猫</a>である。<a data-href="/name">名前</a>は<a data-href="/yet">まだ</a><a data-href="/none">無い</a>。</p>
      <p lang="ja" id="words"><a data-href="/one">風</a><a data-href="/two">が</a><a data-href="/three">吹く。</a></p>
      <p id="ruby"><ruby>雨<rt>あめ</rt></ruby>だ。<br>译文：下雨了。</p>
      <h2 lang="ja"><ruby>吾輩は猫である<rt>わがはいはねこである</rt></ruby></h2>
      <p id="end">End</p></main>`;
    window.clicked=0;window.link=document.querySelector('#book a');link.onclick=()=>clicked++;
    window.sent=[];chrome.runtime.sendMessage=async q=>{
      sent.push([q.text,q.action]);
      const map={'吾輩は猫である。名前はまだ無い。':'我是一只猫。还没有名字。','風が吹く。':'起风了。','雨だ。':'下雨了。','吾輩は猫である':'我是猫','End':'结束','風が止む。':'风停了。'};
      return {text:(q.action==='retry'?'重译：':'')+(map[q.text]||'分词错误')};
    };
  });
  const html=()=>page.locator('main').innerHTML(), original=await html();
  const run=mode=>page.evaluate(mode=>{sent.length=0;yichuangReader({mode,lang:'简体中文'});},mode);
  const expected=['吾輩は猫である。名前はまだ無い。','風が吹く。','雨だ。','吾輩は猫である','End'];
  await run('both');await page.waitForSelector('#end + [data-yc-result]',{timeout:3000});
  assert.deepEqual(await page.evaluate(()=>sent.map(x=>x[0])),expected);
  assert.equal(await page.locator('#book + [data-yc-result]').textContent(),'我是一只猫。还没有名字。');
  assert.equal(await page.locator('header [data-yc-result]').count(),0);
  assert.ok(await page.locator('#book rt').isVisible());
  await run('only');await page.waitForFunction(()=>document.querySelector('#end').textContent==='结束',null,{timeout:3000});
  assert.deepEqual(await page.evaluate(()=>sent.map(x=>x[0])),[]);
  assert.equal(await page.locator('#book').innerText(),'我是一只猫。还没有名字。');
  assert.equal(await page.locator('header').innerText(),'我是猫');
  assert.equal(await page.locator('h2').innerText(),'我是猫');
  assert.equal(await page.locator('#words').innerText(),'起风了。');
  assert.equal(await page.locator('#ruby').innerText(),'下雨了。\n译文：下雨了。');
  assert.ok(!await page.locator('#book rt').isVisible());
  await page.locator('#book').hover();await page.getByText('重译',{exact:true}).click({timeout:3000});
  await page.waitForFunction(()=>document.querySelector('#book').innerText.startsWith('重译：'),null,{timeout:3000});
  assert.deepEqual(await page.evaluate(()=>sent.at(-1)),[expected[0],'retry']);
  await page.evaluate(()=>{document.querySelector('#words a:last-child').firstChild.data='止む。';});
  await page.waitForFunction(()=>document.querySelector('#words').innerText==='风停了。',null,{timeout:3000});
  await run('off');assert.equal(await html(),original.replace('吹く。','止む。'));
  assert.ok(await page.evaluate(()=>link===document.querySelector('#book a')));
  await page.locator('#book a').first().click({timeout:3000});assert.equal(await page.evaluate(()=>clicked),1);
  console.log('Japanese ruby, tokenized links, existing title, no repeated requests switching modes, retry and restore OK');
};
