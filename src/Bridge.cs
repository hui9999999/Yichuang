using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;
namespace Yichuang {
public static class Bridge {
    public const string Origin="chrome-extension://adafldgmbcofgbflehhdbgoknmbkahno/";
    const string Host="app.yichuang.translate";
    static readonly SecurityIdentifier User=WindowsIdentity.GetCurrent().User;
    public static readonly string Pipe=Host+"."+User.Value+"."+System.Diagnostics.Process.GetCurrentProcess().SessionId
#if TESTING
        +".tests"
#endif
        ;
    public static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Yichuang");
    internal static bool Registered(){
        try{
            var file=Path.Combine(Folder,"native.json");if(!File.Exists(file))return false;
            foreach(string vendor in new[]{@"Google\Chrome",@"Microsoft\Edge"})
                using(var reg=Registry.CurrentUser.OpenSubKey(@"SOFTWARE\"+vendor+@"\NativeMessagingHosts\"+Host))
                    if(reg==null||!string.Equals(reg.GetValue("") as string,file,StringComparison.OrdinalIgnoreCase))return false;
            return true;
        }catch(Exception){return false;}
    }
    public static void Register(bool install){
        var file=Path.Combine(Folder,"native.json");
        if(install){Directory.CreateDirectory(Folder);File.WriteAllText(file,new JavaScriptSerializer().Serialize(new {name=Host,description="Yichuang local translator",path=Assembly.GetExecutingAssembly().Location,type="stdio",allowed_origins=new[]{Origin}}),new UTF8Encoding(false));}
        foreach(string vendor in new[]{@"Google\Chrome",@"Microsoft\Edge"}){
            string key=@"SOFTWARE\"+vendor+@"\NativeMessagingHosts\"+Host;
            if(install){using(var reg=Registry.CurrentUser.CreateSubKey(key))reg.SetValue("",file);}
            else Registry.CurrentUser.DeleteSubKey(key,false);
        }
        if(!install&&File.Exists(file))File.Delete(file);
    }
    public class Query {
        public long released;public bool editing;
        public string requestId,profile,webProfile,cancelId,session;public string[] lines;public bool preview,fresh,background,localOnly;
        public string style{get;set;}public string draft{get;set;}public string text{get;set;}public string target{get;set;}public string action{get;set;}}
    public static string Read(Stream stream){
        var r=new BinaryReader(stream);int n=r.ReadInt32();if(n<1||n>500000)throw new InvalidDataException();
        var bytes=r.ReadBytes(n);if(bytes.Length!=n)throw new EndOfStreamException();return Encoding.UTF8.GetString(bytes);
    }
    public static void Write(Stream stream,string data){var bytes=Encoding.UTF8.GetBytes(data);var w=new BinaryWriter(stream);w.Write(bytes.Length);w.Write(bytes);w.Flush();}
    public static string Send(string request){
        using(var client=new NamedPipeClientStream(".",Pipe,PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification)){
            client.Connect(2000);Write(client,request);return Read(client);
        }
    }
    // The extension multiplexes one native port. Keep the legacy one-frame
    // protocol for older extensions and serialize only writes, not inference.
    static void Forward(string request,string id,Stream output){
        var json=new JavaScriptSerializer();
        Action<string> reply=frame=>{lock(output)Write(output,json.Serialize(new {id=id,data=json.DeserializeObject(frame)}));};
        try{
            using(var client=new NamedPipeClientStream(".",Pipe,PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification)){
                client.Connect(2000);Write(client,request);
                while(true){string frame=Read(client);reply(frame);if(!frame.StartsWith("{\"progress\":",StringComparison.Ordinal))break;}
            }
        }catch{try{reply("{\"error\":\"请先打开译窗桌面端。\"}");}catch(IOException){}}
    }
    public static void Native(){
        var input=Console.OpenStandardInput();var output=Console.OpenStandardOutput();
        var slots=new SemaphoreSlim(12);var json=new JavaScriptSerializer();
        try{while(true){
            string q=Read(input);var query=json.Deserialize<Query>(q);if(query==null)continue;string id=query.requestId;
            if(string.IsNullOrEmpty(id)){
                string response;try{response=Send(q);}catch{response="{\"error\":\"请先打开译窗桌面端。\"}";}
                lock(output)Write(output,response);continue;
            }
            if(query.action=="cancel"){Task.Run(()=>Forward(q,id,output));continue;}
            slots.Wait();Task.Run(()=>{try{Forward(q,id,output);}finally{slots.Release();}});
        }}catch(IOException){}catch(InvalidDataException){}catch(ArgumentException){}
    }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,CancellationTokenSource> requests=new System.Collections.Concurrent.ConcurrentDictionary<string,CancellationTokenSource>();
    static readonly SemaphoreSlim approval=new SemaphoreSlim(1,1);
    public static void Listen(Engine engine,Action show,Action manageModels=null,Func<string,string,string,Task> readInput=null,Func<long,bool,bool> claim=null){
        Task.Run(()=>{
            var acl=new PipeSecurity();acl.SetAccessRuleProtection(true,false);acl.AddAccessRule(new PipeAccessRule(User,PipeAccessRights.FullControl,AccessControlType.Allow));
            while(true){
                NamedPipeServerStream pipe=null;
                try{
                    pipe=new NamedPipeServerStream(Pipe,PipeDirection.InOut,16,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,acl);
                    pipe.WaitForConnection();var connected=pipe;pipe=null;
                    Task.Run(()=>Serve(connected,engine,show,manageModels,readInput,claim));
                }catch(IOException){if(pipe!=null)pipe.Dispose();Thread.Sleep(250);}
            }
        });
    }
    static async Task Serve(NamedPipeServerStream pipe,Engine engine,Action show,Action manageModels,Func<string,string,string,Task> readInput,Func<long,bool,bool> claim){
        using(pipe)using(var timer=new CancellationTokenSource(120000))using(timer.Token.Register(()=>pipe.Dispose())){
            var json=new JavaScriptSerializer();string registered=null;
            using(var job=CancellationTokenSource.CreateLinkedTokenSource(timer.Token))try{
                var query=json.Deserialize<Query>(Read(pipe));
                if(query.action=="show"){show();Write(pipe,"{}");return;}
                if(query.action=="manageModels"&&manageModels!=null){manageModels();Write(pipe,"{\"ok\":true}");return;}
                if(query.action=="claimGesture"){
                    bool web=claim==null||claim(query.released,query.editing);
                    Write(pipe,json.Serialize(new {web=web}));return;
                }
                var model=engine.Active;var alternate=engine.Preferred;
                if(query.action=="cancel"){
                    CancellationTokenSource previous;
                    if(query.cancelId!=null&&requests.TryGetValue(query.cancelId,out previous))try{previous.Cancel();}catch(ObjectDisposedException){}
                    Write(pipe,"{}");return;
                }
                if(query.action=="status"){
                    // Only public display metadata crosses the native bridge.
                    var models=engine.WebModels.Select(p=>new {id=p.Id,name=p.DisplayName,local=p.Local,batch=p.Local&&!p.Hunyuan&&!p.BilingualOnly}).ToArray();
                    Write(pipe,json.Serialize(new {protocol=2,sitePolicy=true,inputVersion=1,inputLocal=engine.InputLocal().Id,local=model.Local,batch=model.Local&&!model.Hunyuan&&!model.BilingualOnly,profile=model.Id,model=model.Label,models=models,refiner=alternate==null?null:alternate.Label}));return;
                }
                if(query.action=="inputRead"){
                    Guid session;
                    if(readInput==null||!Guid.TryParse(query.session,out session)||query.text==null||query.text.Length>16000)throw new IOException("请检查桌面端朗读设置和文本长度。");
                    await readInput(session.ToString(),query.text,query.target);
                    Write(pipe,"{}");return;
                }
                bool input=query.action=="input";
                if(input&&(string.IsNullOrEmpty(query.webProfile)||query.webProfile!=query.profile||query.lines!=null))throw new IOException("请重新选择输入翻译模型。");
                bool independent=!string.IsNullOrEmpty(query.webProfile);
                if(independent)model=engine.WebModel(query.webProfile);
                if(!string.IsNullOrEmpty(query.requestId)&&requests.TryAdd(query.requestId,job))registered=query.requestId;
                if(query.profile!=null&&query.profile!=model.Id)throw new IOException("模型已更改，请重新启动网页翻译。");
                if(query.lines==null&&(string.IsNullOrWhiteSpace(query.text)||query.text.Length>16000))throw new IOException("段落为空或超过 16000 字符。");
                if(query.action=="polish"){
                    if(string.IsNullOrWhiteSpace(query.draft)||query.draft.Length>64000)throw new IOException("初译为空或过长。");
                    string polishStyle=query.style??engine.StyleOf(model);
                    var polishModel=engine.PolishModel;
                    string polished=await engine.Polish(query.text,query.draft,query.target,polishStyle,job.Token);
                    Write(pipe,json.Serialize(new {text=polished,model=polishModel.Label,style=polishStyle}));return;
                }
                bool refine=query.action=="refine";
                if(refine){if(alternate==null)throw new IOException("请先在译窗中添加精译模型。");model=alternate;}
                string style=query.style??engine.StyleOf(model);
                if(query.localOnly&&!model.Local)throw new IOException("此网站仅允许本地翻译，请选择本地模型。");
                if(refine&&style=="自定义"&&string.IsNullOrWhiteSpace(engine.CustomOf(model)))style=engine.StyleOf(model);
                if(!model.Local){
                    await approval.WaitAsync(job.Token);
                    try{
                        string feature=input?"网页输入翻译":refine?"网页精译":"网页翻译";
                        bool allowed=engine.ConsentCancel!=null?engine.ConsentCancel(model,feature,job.Token):engine.Consent!=null&&engine.Consent(model,feature);
                        job.Token.ThrowIfCancellationRequested();
                        if(!allowed)throw new IOException("未允许网页内容发送到云端。可在译窗的模型管理中重置网页授权。");
                    }finally{approval.Release();}
                }
                job.Token.ThrowIfCancellationRequested();
                if(model!=(refine?engine.Preferred:independent?engine.WebModel(query.webProfile):engine.Active))throw new IOException("模型已更改，请重试。");
                int priority=input||query.action=="quick"||refine?0:query.action=="retry"?1:query.background?4:3;
                if(query.lines!=null){
                    var items=await engine.WebBatch(query.lines,query.target,priority,model,style,query.fresh,job.Token,independent&&!refine,refine);
                    Write(pipe,json.Serialize(new {items=items}));return;
                }
                Action<string> update=null;
                if(query.preview&&registered!=null&&(input||priority>=3)){
                    var clock=System.Diagnostics.Stopwatch.StartNew();int shown=0;
                    update=text=>{
                        if(clock.ElapsedMilliseconds<(input?70:180)||job.IsCancellationRequested)return;
                        int end=input?text.Length:text.LastIndexOfAny(new[]{'。','！','？','!','?','.'})+1;
                        if(end<=shown)return;
                        Write(pipe,json.Serialize(new {progress=text.Substring(0,end)}));shown=end;clock.Restart();
                    };
                }
                bool fresh=query.fresh||query.action=="retry";
                if(input){
                    var value=await engine.InputTranslate(model,query.text,query.target,style,fresh,job.Token,update);
                    Write(pipe,json.Serialize(new {text=value,model=model.Label,target=Engine.InputDirection(query.text,query.target)}));return;
                }
                string result=independent&&!refine
                    ?await engine.WebTranslate(query.text,query.target,priority,model,style,fresh,job.Token,update)
                    :await engine.Translate(query.text,query.target,priority,job.Token,update,null,model,refine,style,fresh:fresh);
                Write(pipe,json.Serialize(new {text=result,model=model.Label,style=style,refiner=alternate==null?null:alternate.Label}));
            }catch(Exception e){try{Write(pipe,json.Serialize(new {error=e.Message}));}catch(IOException){}catch(ObjectDisposedException){}}
            finally{CancellationTokenSource removed;if(registered!=null)requests.TryRemove(registered,out removed);}
        }
    }
}
}
