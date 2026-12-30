const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const path=require('node:path');
(async()=>{
 const dir=path.resolve(__dirname,'../dist/extension');
 const ctx=await chromium.launchPersistentContext('',{headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',args:['--disable-extensions-except='+dir,'--load-extension='+dir,'--no-first-run','--disable-background-networking']});
 try{
  const worker=ctx.serviceWorkers()[0]||await ctx.waitForEvent('serviceworker',{timeout:8000});
  console.log(worker.url());
  const result=await worker.evaluate(async()=>await native({text:'The clouds are clearing.',target:'简体中文',action:'page'}));
  console.log(result);assert.match(result.text||'',/云/);
  const second=await worker.evaluate(async()=>await native({text:'请把原图发给我。',target:'英语',action:'quick'}));
  console.log(second);assert.match(second.text||'',/[a-z]/);
 }finally{await ctx.close();}
})().catch(e=>{console.error(e);process.exitCode=1});
