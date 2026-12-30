const {chromium}=require('playwright');
const {resolve}=require('node:path');
const run=require('node:util').promisify(require('node:child_process').execFile);
const fs=require('node:fs');
(async()=>{
  const marker=require('node:crypto').randomUUID();
  const cwd=resolve(__dirname,'../.tools');
  const ctx=await chromium.launchPersistentContext('',{headless:false,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',viewport:null,args:['--app=about:blank','--window-size=820,570','--window-position=-4000,10','--force-renderer-accessibility','--disable-background-networking']});
  try{
    const page=ctx.pages()[0];
    await page.setContent(`<title>${marker}</title><textarea></textarea><div role="textbox" contenteditable></div>
      <dialog style="width:600px"><input type="search" aria-label="搜索"><input id="combo" role="combobox" aria-expanded="true"><input id="popup" role="combobox" aria-expanded="true" aria-controls="matches" aria-activedescendant="top"><ul id="matches" role="listbox"><li id="top" role="option">result</li></ul>
      <ul role="listbox"><li id="unlinked" role="option" tabindex="-1">other</li></ul>
      <input type="password"><input readonly><select><option>Choice only</option></select></dialog>`);
    await page.bringToFront();
    for(const selector of ['textarea','div','input[type=search]','#combo','#popup']){
      const draft='ABC tomorrow '+marker;
      await page.locator(selector).evaluate((el,value)=>{
        if(el.closest('dialog')&&!el.closest('dialog').open)el.closest('dialog').showModal();
        const plain=el.tagName!=='DIV';
        document.title=(el.id==='popup'?'popup-':plain?'plain-':'rich-')+value.slice(13);
        el.focus();window.changes=[];window.events=0;
        if(plain){el.value=value;el.setSelectionRange(4,12);}
        else {el.textContent=value;getSelection().setBaseAndExtent(el.firstChild,4,el.firstChild,12);}
        if(!plain)new MutationObserver(()=>window.changes.push(el.textContent)).observe(el,{childList:true,subtree:true,characterData:true});
        el.oninput=()=>{window.events++;if(plain)window.changes.push(el.value);};
      },draft);
      await page.waitForTimeout(400);
      try{
        await run(resolve(cwd,'Yichuang.Tests.exe'),['--editor-test',marker],{cwd,timeout:12000,windowsHide:true});
        const {changes,events}=await page.evaluate(()=>({changes:window.changes,events:window.events}));
        if(selector==='#popup'){
          if(events||changes.length)throw Error('active suggestion edited');
          console.log('highlighted suggestion: search draft preview only OK');continue;
        }
        if(changes.length!==2||changes[0]!=='ABC 明天 '+marker||changes[1]!==draft)throw Error('unexpected edits: '+changes.length);
        if(selector!=='div'&&events!==2)throw Error('missing input event');
        console.log(selector,'selection, replacement and undo OK; input events:',events);
      }catch(err){
        const report=resolve(cwd,marker+'.txt');
        console.error(selector,fs.existsSync(report)?fs.readFileSync(report,'utf8'):err.message);
        if(fs.existsSync(report))fs.unlinkSync(report);process.exitCode=1;
      }
    }
    for(const selector of ['#unlinked','input[type=password]','input[readonly]','select','input[type=search]']){
      await page.locator(selector).evaluate((el,m)=>{
        document.title=(el.type==='search'?'empty-':'blocked-')+m;
        if(el.tagName==='INPUT')el.value=el.type==='search'?'':'fake fixture';
        el.focus();
        if(document.activeElement!==el)throw Error('missing test focus');
      },marker);
      await page.waitForTimeout(300);
      await run(resolve(cwd,'Yichuang.Tests.exe'),['--editor-test',marker],{cwd,timeout:12000,windowsHide:true});
      console.log(selector,'no bubble OK');
    }
  }finally{await ctx.close();}
})().catch(err=>{console.error(err.message);process.exitCode=1;});

