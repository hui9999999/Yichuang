const assert=require('node:assert/strict');
module.exports=async function readerLines(page){
  // Split font tags and nested line breaks mirror bilingual reading sites. Assert
  // what actually reaches the model, not just the text left after rendering.
  await page.evaluate(()=>{
    document.body.innerHTML=`<main lang="zh-Hans" style="color:black">
      <p id="story"><span>②</span><span>山羊は</span><strong>話しました。</strong><span style="font-size:1px;color:white">2 m&quot; ^; F%</span><span><br> <br><span style="display:none">hidden</span></span><span style="opacity:0"><i>transparent</i></span><span style="visibility:hidden">invisible</span><span style="color:transparent">blank</span><span aria-hidden="true">icon</span><span>翻</span><span>译</span><span id="gloss">：山羊说了话（A）。</span></p>
      <p id="heading"><span>狐と山羊</span><span>&nbsp; &nbsp;</span><span>狐狸与山羊</span><br><span style="color:red">森にいます。</span><br>在森林里。</p>
      <p id="cn"><a href="#">各位大侠，有一词不明，还望赐教。</a></p>
      <p lang="ja">図書館</p><p>你好 Hello</p><p>끝입니다.</p><p id="last">End</p>
    </main>`;
    window.requests=[];
    chrome.runtime.sendMessage=async q=>{requests.push(q.text);return {text:'译('+q.text+')'};};
  });
  const html=()=>page.locator('main').innerHTML(), original=await html();
  const run=(mode,lang='简体中文')=>page.evaluate(q=>{requests.length=0;yichuangReader(q);},{mode,lang});
  const sent=()=>page.evaluate(()=>requests);
  const expected=['山羊は話しました。','狐と山羊','森にいます。','図書館','你好 Hello','끝입니다.','End'];
  await run('both');
  await page.waitForSelector('#last + [data-yc-result]',{timeout:3000});
  assert.deepEqual(await sent(),expected);
  assert.equal(await page.locator('#story + [data-yc-result]').textContent(),'②译(山羊は話しました。)');
  assert.equal(await page.locator('#heading + [data-yc-result]').textContent(),'译(狐と山羊)\n译(森にいます。)');
  assert.equal(await page.locator('#cn + [data-yc-result]').count(),0);
  await run('off');assert.equal(await html(),original);
  await run('only');
  await page.waitForFunction(()=>document.querySelector('#last').textContent==='译(End)',null,{timeout:3000});
  assert.deepEqual(await sent(),expected);
  assert.equal(await page.locator('#gloss').textContent(),'：山羊说了话（A）。');
  await run('off');assert.equal(await html(),original);
  await page.evaluate(()=>{document.body.innerHTML='<p>已有中文。</p>';});
  for(const lang of ['自动互译','英语','繁体中文']){
    await run('both',lang);
    await page.waitForSelector('p + [data-yc-result]',{timeout:3000});
    assert.deepEqual(await sent(),['已有中文。']);await run('off');
  }
  console.log('Bilingual lines, hidden filler, existing translations, target languages and restoration OK');
};
