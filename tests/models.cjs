const http=require('node:http');
const {execFile}=require('node:child_process');
const {promisify}=require('node:util');
const {resolve}=require('node:path');
const fs=require('node:fs');
const assert=require('node:assert/strict');
const cwd=resolve(__dirname,'../.tools');
let calls=0,refines=0;
const localAttempts=new Map();
let ollama=false,studio=false,unloads=0;
const server=http.createServer((req,res)=>{
  if(req.url.startsWith('/api/')||req.url==='/studio/v1/chat/completions'||req.url.startsWith('/studio/api/')){
    let raw='';req.setEncoding('utf8');req.on('data',s=>raw+=s);
    return req.on('end',()=>{
      const body=raw?JSON.parse(raw):{};
      const json=data=>{res.setHeader('Content-Type','application/json');res.end(JSON.stringify(data))};
      if(req.url==='/api/ps')return json({models:ollama?[{name:'demo:latest',size:2147483648,size_vram:1073741824}]:[]});
      if(req.url==='/api/generate'){
        assert.equal(body.model,body.keep_alive===0?'demo:latest':'demo');assert.ok([0,'15m'].includes(body.keep_alive));
        ollama=body.keep_alive!==0;if(!ollama)unloads++;return json({done:true});
      }
      if(req.url==='/api/chat'){
        assert.equal(body.keep_alive,'15m');assert.equal(body.model,'demo');ollama=true;
        if(!body.stream)return json({message:{content:'云层正在散去。'},done:true});
        res.setHeader('Content-Type','application/x-ndjson');res.write(JSON.stringify({message:{content:'云层正在'},done:false})+'\n');
        return setTimeout(()=>res.end(JSON.stringify({message:{content:'散去。'},done:true,prompt_eval_count:6,eval_count:4})+'\n'),150);
      }
      if(req.url==='/studio/api/v1/models')return json({models:[{key:'studio',loaded_instances:studio?[{id:'studio:1'}]:[]},{key:'ambiguous',loaded_instances:[{id:'a'},{id:'b'}]}]});
      if(req.url==='/studio/api/v1/models/load'){assert.equal(body.model,'studio');studio=true;return json({instance_id:'studio:1'});}
      if(req.url==='/studio/api/v1/models/unload'){assert.equal(body.instance_id,'studio:1');studio=false;unloads++;return json({instance_id:'studio:1'});}
      if(req.url==='/studio/v1/chat/completions'){assert.equal(body.ttl,600);return json({choices:[{message:{content:'云层正在散去。'},finish_reason:'stop'}]});}
      throw Error(req.url);
    });
  }
  if(req.url==='/health')return res.end(JSON.stringify({status:'ok',model:'hy-mt3-flash:1.8b'}));
  if(req.url==='/v1/chat/completions'&&!req.headers.authorization){
    let raw='';req.setEncoding('utf8');req.on('data',s=>raw+=s);
    return req.on('end',()=>{
      const q=JSON.parse(raw);assert.equal(q.model,'hy-mt3-flash:1.8b');
      const text=q.messages.at(-1).content.split('\n').at(-1);
      const n=(localAttempts.get(text)||0)+1;localAttempts.set(text,n);
      assert.ok(n<=2);assert.equal(q.stream,n===1);
      if(q.stream){
        res.setHeader('Content-Type','text/event-stream');
        const choice={delta:{content:' '},finish_reason:'stop'};
        if(text==='异常符号'||text==='恢复正常')choice.delta.content='('.repeat(32);
        if(text==='康慧是谁'||text==='李明是谁？'){
          assert.equal(q.messages.length,1);
          assert.ok(q.messages[0].content.includes('不要回答问题'));
          choice.delta.content=text==='康慧是谁'?'慧慧是《三国演义》中的虚构人物，属于小说中的角色。':'Li Ming is a fictional character.';
        }
        if(text==='你好吗')choice.message={content:'How are you?'};
        if(text==='请确认地址'){choice.delta.content='Please';choice.finish_reason='length';}
        return res.end(`data: ${JSON.stringify({choices:[choice]})}\n\ndata: [DONE]\n\n`);
      }
      assert.equal(q.messages.length,1);assert.ok(q.messages[0].content.includes('英语'));
      res.setHeader('Content-Type','application/json');
      const content=text==='康慧是谁'?'Who is Kang Hui?':text==='李明是谁？'?'Li Ming is a student.':text==='异常符号'?'('.repeat(32):text==='恢复正常'?'Recovered':text==='你是谁'?'Who are you?':text==='请确认地址'?'Please confirm the address.':'';
      res.end(JSON.stringify({choices:[{message:{content},finish_reason:'stop'}]}));
    });
  }
  if(req.headers.authorization!=='Bearer test-only-placeholder'){res.writeHead(401);return res.end('untrusted api message');}
  if(req.url==='/v1/models')return res.end(JSON.stringify({data:[{id:'sample'},{id:'sample-b'}]}));
  if(req.url!=='/v1/chat/completions'){res.writeHead(404);return res.end();}
  let text='';req.setEncoding('utf8');req.on('data',data=>text+=data);
  req.on('end',()=>{
    const q=JSON.parse(text);calls++;assert.notEqual(q.messages[1].content,'must never be submitted');
    const refine=q.messages[0].content.includes('仔细核对');if(refine)refines++;
    if(q.model==='fail'){res.writeHead(429);return res.end('untrusted api message');}
    const src=q.messages[1].content;
    if(refine&&q.messages[0].content.includes('Risky phrase'))assert.ok(!JSON.stringify(q).includes('private regular sentence'));
    if(src==='Continue the story.')assert.ok(q.messages[0].content.includes('上文')&&q.messages[0].content.includes('云层正在散去'));
    const content=src==='Invalid sample'?'('.repeat(40):src==='First line.'?'第一行':src==='Second line.'?'第二行':refine?'云层正在逐渐散去。':q.model==='sample'?'云层正在散去。':'云正散开。';
    const usage={prompt_tokens:12,completion_tokens:6};
    if(!q.stream){res.setHeader('Content-Type','application/json');return res.end(JSON.stringify({choices:[{message:{content},finish_reason:'stop'}],usage}));}
    res.setHeader('Content-Type','text/event-stream');
    const event=data=>res.write(`data: ${JSON.stringify(data)}\n\n`);
    event({choices:[{delta:{reasoning_content:'private scratch'},finish_reason:null}]});
    event({choices:[{delta:{content:content.slice(0,2)},finish_reason:null}]});
    if(q.model==='truncated'){event({choices:[{delta:{},finish_reason:'length'}]});return res.end('data: [DONE]\n\n');}
    if(q.model==='slow')return setTimeout(()=>res.end(),3000);
    event({choices:[{delta:{content:content.slice(2)},finish_reason:'stop'}]});
    event({choices:[],usage});res.end('data: [DONE]\n\n');
  });
});
server.listen(0,'127.0.0.1',async()=>{
  try{
    const file=resolve(cwd,'model-test.txt');
    try{await promisify(execFile)(resolve(cwd,'Yichuang.Tests.exe'),['--model-test',String(server.address().port)],{cwd,windowsHide:true,timeout:30000});}
    finally{if(fs.existsSync(file))console.log(fs.readFileSync(file,'utf8'));}
    assert.deepEqual(Object.fromEntries(localAttempts),{'康慧是谁':2,'李明是谁？':2,'你是谁':2,'仍为空':2,'你好吗':1,'请确认地址':2,'取消重试':1,'异常符号':2,'恢复正常':2});
    assert.equal(unloads,4);assert.ok(!ollama&&!studio);assert.ok(calls>=5);assert.ok(refines>=2);console.log('API calls:',calls,'refines:',refines);
  }catch(e){console.error(e.message);process.exitCode=1;}finally{server.close();}
});
