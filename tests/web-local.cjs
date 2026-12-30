// Uses the isolated --test-host pipe. Run with the local FLM service and test host running.
const {spawn}=require('node:child_process');
const path=require('node:path');
const assert=require('node:assert/strict');
const proc=spawn(path.resolve('.tools/Yichuang.Tests.exe'),['chrome-extension://adafldgmbcofgbflehhdbgoknmbkahno/'],{windowsHide:true});
const jobs=new Map();let incoming=Buffer.alloc(0);
proc.stdout.on('data',part=>{
 incoming=Buffer.concat([incoming,part]);
 while(incoming.length>=4&&incoming.length>=4+incoming.readUInt32LE()){
  const end=4+incoming.readUInt32LE();
  const {id,data}=JSON.parse(incoming.subarray(4,end));incoming=incoming.subarray(end);
  const done=jobs.get(id);assert.ok(done);
  if(!data.progress){jobs.delete(id);done(data);}
 }
});
function call(q){
 const requestId=crypto.randomUUID();
 const body=Buffer.from(JSON.stringify({action:'page',target:'简体中文',requestId,...q})),n=Buffer.alloc(4);n.writeUInt32LE(body.length);
 return new Promise(resolve=>{jobs.set(requestId,resolve);proc.stdin.write(Buffer.concat([n,body]));});
}
async function bench(cases){
 const browser=await require('playwright').chromium.launch({executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',headless:true});
 try{
  const texts=cases.flat();
  for(const version of ['before','after','after','before']){
   const page=await browser.newPage({viewport:{width:1000,height:1600}});
   await page.setContent('<style>p{margin:0;line-height:23px}</style><main>'+texts.map(t=>`<p>${t}</p>`).join('')+'</main>');
   await page.exposeFunction('nativeTest',q=>q.kind==='modelStatus'?call({action:'status'}):call({...q,fresh:true}));
   await page.evaluate(()=>{window.chrome={storage:{local:{get:async()=>({})}},runtime:{onMessage:{addListener(){}},sendMessage:window.nativeTest}};});
   await page.addScriptTag({path:version==='before'?process.env.YC_OLD_READER:'extension/reader.js'});
   const stats=await page.evaluate(async n=>{
    const t=performance.now();let first;
    yichuangReader({mode:'both',lang:'简体中文'});
    return new Promise((resolve,reject)=>{
     const timeout=setTimeout(()=>reject(Error(JSON.stringify(yichuangReader.status()))),20000);
     const observer=new MutationObserver(()=>{
      const count=document.querySelectorAll('main [data-yc-result]').length;
      if(count&&!first)first=Math.round(performance.now()-t);
      if(count===n){clearTimeout(timeout);observer.disconnect();resolve({first,total:Math.round(performance.now()-t)});}
     });observer.observe(document.body,{childList:true,subtree:true});
    });
   },texts.length);
   console.log(version,stats);
   await page.setViewportSize({width:1000,height:800});
   await page.evaluate(texts=>{
    yichuangReader({mode:'off'});
    document.querySelector('main').innerHTML='<p>The sun is shining.</p><section style="position:absolute;top:1200px;height:850px">'+texts.map(t=>`<p>${t}</p>`).join('')+'</section>';
    yichuangReader({mode:'both',lang:'简体中文'});
   },texts.slice(0,5));
   await page.waitForSelector('main>p + [data-yc-result]');await page.waitForTimeout(2000);
   const scroll=await page.evaluate(()=>new Promise((resolve,reject)=>{
    const count=()=>document.querySelectorAll('section [data-yc-result]').length;
    const ready=count(),t=performance.now();scrollTo(0,1200);
    const timeout=setTimeout(()=>reject(Error('scroll timeout')),10000);
    function check(){if(count()===5){clearTimeout(timeout);resolve({ready,waitMs:Math.round(performance.now()-t)});}else requestAnimationFrame(check);}
    check();
   }));
   console.log(version,'after reading for 2s',scroll);await page.close();
  }
 }finally{await browser.close();}
}
async function run(){
 const info=await call({action:'status'});assert.equal(info.protocol,2);assert.ok(info.local);
 assert.ok((await call({text:'Good morning.'})).text);
 const cases=[['窓を開けました。','今日はいい天気です。','一緒に散歩しませんか？','公園で会いましょう。','また明日。'],['The rain has stopped.','The sun is shining.','We can go outside now.','Please close the door.','See you tomorrow.'],['Check the current version.','Select a local file.','Choose a target language.','Click the button to start.','Save the translated file.']];
 if(process.env.YC_OLD_READER)await bench(cases);
 for(const lines of cases){
  const before=Date.now();const single=[];
  for(const text of lines){const one=await call({text,fresh:true});assert.ok(one.text,one.error);single.push(one.text);}
  const t=Date.now();const batch=await call({lines,fresh:true});const end=Date.now();
  console.log(JSON.stringify({singleMs:t-before,batchMs:end-t,single,batch}));
  if(batch.items){assert.equal(batch.items.length,lines.length);const all=await Promise.all(lines.map(text=>call({text})));assert.deepEqual(all.map(r=>r.text),batch.items);}
 }
 const bad=await call({lines:['[1] one','two']});assert.equal(bad.items,null);
 const mixed=await call({profile:'not-active',text:'untranslated'});assert.match(mixed.error,/模型已更改/);
}
const timer=setTimeout(()=>proc.kill(),85000);
run().catch(e=>{console.error(e);process.exitCode=1;}).finally(()=>{clearTimeout(timer);proc.stdin.end();});
