const {chromium}=require('playwright');
const {resolve}=require('node:path');
const {execFile}=require('node:child_process');
const {promisify}=require('node:util');
const fs=require('node:fs');
(async()=>{
  const marker=require('node:crypto').randomUUID();
  const cwd=resolve(__dirname,'../.tools');
  const ctx=await chromium.launchPersistentContext('',{headless:false,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',viewport:null,args:['--app=about:blank','--window-size=820,570','--force-renderer-accessibility','--disable-background-networking']});
  try{
    const page=ctx.pages()[0];
    await page.setContent(`<title>${marker}</title><h2>Local mail sample</h2><iframe width="650" height="270" srcdoc="<p style='font:24px Arial'>The clouds are clearing.</p>"></iframe>`);
    await page.bringToFront();
    const para=page.frameLocator('iframe').locator('p');
    const pos=await para.boundingBox();
    await page.mouse.move(pos.x+1,pos.y+12);await page.mouse.down();await page.mouse.move(pos.x+340,pos.y+12,{steps:10});await page.mouse.up();
    if((await para.evaluate(el=>el.ownerDocument.getSelection().toString())).trim()!=='The clouds are clearing.')throw Error('no sample selection');
    const ready=resolve(cwd,marker+'.ready'),report=resolve(cwd,marker+'.txt');
    const test=promisify(execFile)(resolve(cwd,'Yichuang.Tests.exe'),['--copy-test',marker],{cwd,timeout:18000,windowsHide:true}).catch(err=>err);
    for(let i=0;i<500&&!fs.existsSync(ready)&&!fs.existsSync(report);i++)await page.waitForTimeout(20);
    if(fs.existsSync(ready))await page.keyboard.press('Control+c');
    const result=await test;
    if(fs.existsSync(report))console.log(fs.readFileSync(report,'utf8'));
    if(result instanceof Error)throw result;
    fs.unlinkSync(ready);fs.unlinkSync(report);
  }finally{await ctx.close();}
})().catch(err=>{console.error(err.message);process.exitCode=1;});
