using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Yichuang {
public sealed partial class Engine : IDisposable {
    public const string Model="hy-mt3-flash:1.8b";
    public static readonly string[] Languages={"自动互译", "简体中文", "英语", "日语", "韩语", "繁体中文", "法语", "德语", "西班牙语", "俄语", "意大利语", "葡萄牙语"};
    public static string Direction(string text,string target) {
        if (!Languages.Contains(target)) throw new ArgumentException("不支持的目标语言");
        if (target!=Languages[0]) return target;
        int han=Regex.Matches(text,@"[\u3400-\u9fff]").Count;
        return han>0 && !Regex.IsMatch(text,@"[\u3040-\u30ff\uff66-\uff9d\uac00-\ud7af]") && han*3>=Regex.Matches(text,"[a-zA-Z]").Count ? "英语":"简体中文";
    }
    public static IEnumerable<string> Split(string s,int max) {
        for(int i=0;i<s.Length;) {
            int end=Math.Min(s.Length,i+max);
            if(end<s.Length){
                int k=end;
                while(k>i+max/3 && "。？！.!?；;\n".IndexOf(s[k-1])<0)k--;
                if(k<=i+max/3){k=end;while(k>i+max/2 && !char.IsWhiteSpace(s[k-1]))k--;if(k<=i+max/2)k=end;}
                end=k;if(char.IsHighSurrogate(s[end-1]))end--;
            }
            yield return s.Substring(i,end-i);i=end;
        }
    }
    internal readonly EmbeddedRuntime Embedded=new EmbeddedRuntime();
    internal ModelProfile PolishModel{get{return Active.Embedded!=null&&!Active.BilingualOnly?Active:Active!=ModelProfile.Builtin&&EmbeddedFile.Q4.Find(Embedded.Folder)!=null?ModelProfile.Light:ModelProfile.Builtin;}}
    internal void WarmEmbedded(ModelProfile p,CancellationToken ct){ObserveFailure(TestModel(p,ct));}
    readonly HttpClient http;
    readonly int port;
    readonly object startupLock=new object();
    Task connecting;
    Process owned;
    IntPtr ownedJob;
    volatile bool disposed;
    readonly CancellationTokenSource lifetime=new CancellationTokenSource();
    public volatile bool AutoStart=true;
    internal volatile TermIndex Vocabulary=new TermIndex(new TermBook());
    internal void SetVocabulary(TermBook book){Vocabulary=new TermIndex(book);Clear();}
    public Engine():this(52625){}
    internal Engine(int localPort){
        port=localPort;
        http=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){
            BaseAddress=new Uri("http://127.0.0.1:"+port+"/"),Timeout=Timeout.InfiniteTimeSpan};
        http.DefaultRequestHeaders.ExpectContinue=false;
    }
    public Task<string> Health(){return Probe(lifetime.Token);}
    async Task<string> Probe(CancellationToken ct){
        using(var timer=CancellationTokenSource.CreateLinkedTokenSource(ct))try{
            timer.CancelAfter(850);
            using(var r=await http.GetAsync("health",timer.Token).ConfigureAwait(false)){
                if(!r.IsSuccessStatusCode)return "未知服务";
                var v=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(await r.Content.ReadAsStringAsync().ConfigureAwait(false));
                return v!=null&&v.ContainsKey("model")?Convert.ToString(v["model"]):"未知服务";
            }
        }catch(HttpRequestException){return null;}catch(OperationCanceledException){ct.ThrowIfCancellationRequested();return null;}
        catch(ArgumentException){return "未知服务";}
    }
    // Distinguish an unavailable listener from a busy external server. Never take over an occupied port.
    async Task<bool> Listening(CancellationToken ct){
        using(var client=new System.Net.Sockets.TcpClient()){
            var connection=client.ConnectAsync(System.Net.IPAddress.Loopback,port);
            if(await Task.WhenAny(connection,Task.Delay(150,ct)).ConfigureAwait(false)!=connection){
                ObserveFailure(connection);ct.ThrowIfCancellationRequested();return false;
            }
            try{await connection.ConfigureAwait(false);return true;}catch(System.Net.Sockets.SocketException){return false;}
        }
    }
    static void ObserveFailure(Task task){task.ContinueWith(t=>GC.KeepAlive(t.Exception),TaskContinuationOptions.OnlyOnFaulted);}
    bool OwnedAlive(){lock(startupLock){return owned!=null&&!owned.HasExited;}}
    void Launch(){
        var exe=Environment.GetEnvironmentVariable("YICHUANG_FLM");
        if(string.IsNullOrEmpty(exe))exe="flm.exe";
        var info=new ProcessStartInfo(exe,"serve "+Model+" --host 127.0.0.1 --port "+port){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true};
        if(Path.IsPathRooted(exe))info.WorkingDirectory=Path.GetDirectoryName(exe);
        lock(startupLock){
            if(disposed)throw new OperationCanceledException();
            owned=Process.Start(info);
            ownedJob=EmbeddedRuntime.AttachJob(owned);
            // Drain both streams without logging any user text or blocking FLM on a full pipe.
            owned.BeginOutputReadLine();owned.BeginErrorReadLine();
        }
    }
    void ReleaseOwned(){
        lock(startupLock){
            EmbeddedRuntime.CloseJob(ref ownedJob);
            if(owned==null)return;
            try{if(!owned.HasExited)owned.Kill();}catch(InvalidOperationException){}
            owned.Dispose();owned=null;lastReady=0;
        }
    }
    long lastReady,lastLocalUse;
    int localUsers;
    internal enum LocalState { Stopped,External,Connecting,Busy,Running }
    internal LocalState ModelState {
        get{lock(startupLock){
            if(connecting!=null&&!connecting.IsCompleted)return LocalState.Connecting;
            if(owned==null)return lastReady!=0?LocalState.External:LocalState.Stopped;
            if(owned.HasExited)return LocalState.Stopped;
            return localUsers>0?LocalState.Busy:LocalState.Running;
        }}
    }
    // A null timeout is an explicit stop. Never look up or stop processes by name or port.
    internal bool StopLocal(TimeSpan? timeout){
        lock(startupLock){
            if(disposed||ModelState!=LocalState.Running)return false;
            if(timeout.HasValue&&(timeout.Value<=TimeSpan.Zero||
                Stopwatch.GetTimestamp()-lastLocalUse<timeout.Value.TotalSeconds*Stopwatch.Frequency))return false;
            ReleaseOwned();return true;
        }
    }
    internal bool UsesLocalService(ModelProfile profile){
        return profile==ModelProfile.Builtin||profile.Local&&new Uri(profile.Endpoint).Port==port;
    }
    internal void ResetLocalIdle(){lock(startupLock){lastLocalUse=Stopwatch.GetTimestamp();}}
    void BeginLocalUse(){lock(startupLock){localUsers++;}}
    void EndLocalUse(){lock(startupLock){localUsers--;lastLocalUse=Stopwatch.GetTimestamp();}}
    async Task ConnectCore(bool allowStart){
        using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))try{
            deadline.CancelAfter(26000);var ct=deadline.Token;
            bool ours=OwnedAlive();
            bool online=ours||lastReady>0||await Listening(ct).ConfigureAwait(false);
            string model=online?await Probe(ct).ConfigureAwait(false):null;
            if(model==null){
                lastReady=0;
                if(online&&!ours)online=await Listening(ct).ConfigureAwait(false);
            }
            if(model==null&&allowStart&&(!online||ours)){
                for(int attempt=0;attempt<2 && model==null;attempt++){
                    if(!ours){ReleaseOwned();Launch();ours=true;}
                    var elapsed=Stopwatch.StartNew();
                    while(elapsed.ElapsedMilliseconds<11500){
                        await Task.Delay(180,ct).ConfigureAwait(false);
                        if(disposed)throw new OperationCanceledException();
                        if(!OwnedAlive())break;
                        if(await Listening(ct).ConfigureAwait(false))model=await Probe(ct).ConfigureAwait(false);
                        if(model!=null)break;
                    }
                    if(model==null){
                        ReleaseOwned();ours=false;
                        await Task.Delay(250,ct).ConfigureAwait(false);
                        if(await Listening(ct).ConfigureAwait(false)){model=await Probe(ct).ConfigureAwait(false);break;}
                    }
                }
            }
            if(model==null&&!online&&!allowStart)throw new IOException("本地模型未运行，请在托盘或偏好设置中启动。");
            if(model==null)throw new IOException(online&&!ours?"本机服务没有响应，请检查 FastFlowLM 后重新连接。":"模型启动失败，请检查 FastFlowLM 后重新连接。");
            if(model!=Model)throw new IOException(port+" 正在运行 "+model+"，请先切换到 "+Model);
            lock(startupLock){lastLocalUse=lastReady=Stopwatch.GetTimestamp();}
        }catch(OperationCanceledException){
            if(disposed)throw;
            throw new TimeoutException("模型加载超时，请检查 FastFlowLM 后重新连接。");
        }
    }
    // Overlap an idle reload with speech recognition. The first real request
    // shares this connection attempt and remains responsible for reporting errors.
    internal void PrepareLocal(CancellationToken ct){if(AutoStart)ObserveFailure(Ready(ct));}
    public Task Ready(CancellationToken ct){return Ready(ct,false);}
    internal async Task Ready(CancellationToken ct,bool manual){
        ct.ThrowIfCancellationRequested();Task task;
        lock(startupLock){
            if(disposed)throw new OperationCanceledException();
            if(connecting==null||connecting.IsCompleted){
                if(owned!=null&&!owned.HasExited&&lastReady>0&&Stopwatch.GetTimestamp()-lastReady<2*Stopwatch.Frequency){ResetLocalIdle();return;}
                connecting=ConnectCore(manual||AutoStart);ObserveFailure(connecting);
            }
            task=connecting;
        }
        // A newer keystroke cancels only its own wait, never the shared model launch.
        if(ct.CanBeCanceled&&!task.IsCompleted){
            var canceled=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using(ct.Register(()=>canceled.TrySetResult(true)))await Task.WhenAny(task,canceled.Task).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
        await task.ConfigureAwait(false);
    }
    class Job {
        public int priority; public CancellationToken token;public Func<Task<string>> action;
        public TaskCompletionSource<string> result=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    // Local inference stays exclusive. Independent cloud requests share a bounded
    // priority queue; keep an extra slot available for interactive requests.
    sealed class Lane {
        readonly List<Job> queue=new List<Job>();
        readonly bool cloud;
        int active,limit,successes;
        DateTime resume;
        public string Summary {get{lock(queue)return active+" 运行中  ·  "+queue.Count+" 等待";}}
        public Lane(bool remote){cloud=remote;limit=remote?4:1;}
        public async Task<string> Schedule(int priority,Func<Task<string>> work,CancellationToken ct){
            ct.ThrowIfCancellationRequested();
            var job=new Job{priority=priority,action=work,token=ct};
            lock(queue){queue.Add(job);Pump();}
            using(ct.Register(()=>{lock(queue)queue.Remove(job);job.result.TrySetCanceled();}))
                return await job.result.Task.ConfigureAwait(false);
        }
        void Pump(){
            while(queue.Count>0){
                var job=queue.OrderBy(x=>x.priority).First();
                if(active>=limit+(cloud&&job.priority<3?1:0))return;
                if(cloud&&job.priority>=3&&DateTime.UtcNow<resume)return;
                queue.Remove(job);active++;
                Task.Run(()=>Run(job));
            }
        }
        async Task Run(Job job){
            try{
                job.token.ThrowIfCancellationRequested();
                var value=await job.action().ConfigureAwait(false);
                if(cloud)lock(queue)if(limit<4&&DateTime.UtcNow>=resume&&++successes>=8){limit++;successes=0;}
                job.result.TrySetResult(value);
            }catch(Exception e){
                var limited=e as Throttled;
                if(cloud&&limited!=null)lock(queue){
                    limit=Math.Max(1,limit/2);successes=0;
                    var until=DateTime.UtcNow.AddMilliseconds(limited.Delay);
                    if(until>resume){resume=until;ObserveFailure(Wake(until));}
                }
                job.result.TrySetException(e);
            }finally{lock(queue){active--;Pump();}}
        }
        async Task Wake(DateTime until){
            while(until>DateTime.UtcNow)await Task.Delay(Math.Max(1,(int)(until-DateTime.UtcNow).TotalMilliseconds)).ConfigureAwait(false);
            lock(queue)Pump();
        }
    }
    internal string WorkSummary {get{return "本地  "+localLane.Summary+"       云端  "+cloudLane.Summary;}}
    readonly Lane localLane=new Lane(false),cloudLane=new Lane(true);
    readonly Dictionary<string,LinkedListNode<KeyValuePair<string,string>>> cache=new Dictionary<string,LinkedListNode<KeyValuePair<string,string>>>();
    readonly LinkedList<KeyValuePair<string,string>> cacheOrder=new LinkedList<KeyValuePair<string,string>>();
    public void Clear(){lock(cache){cache.Clear();cacheOrder.Clear();}}
    bool TryCache(string key,out string value){
        lock(cache){
            LinkedListNode<KeyValuePair<string,string>> node;
            if(!cache.TryGetValue(key,out node)){value=null;return false;}
            if(node!=cacheOrder.First){cacheOrder.Remove(node);cacheOrder.AddFirst(node);}
            value=node.Value.Value;return true;
        }
    }
    void Remember(string key,string value){
        lock(cache){
            LinkedListNode<KeyValuePair<string,string>> existing;
            if(cache.TryGetValue(key,out existing)){
                existing.Value=new KeyValuePair<string,string>(key,value);
                if(existing!=cacheOrder.First){cacheOrder.Remove(existing);cacheOrder.AddFirst(existing);}
                return;
            }
            if(cache.Count>=512){
                var oldest=cacheOrder.Last;
                if(oldest!=null){cacheOrder.RemoveLast();cache.Remove(oldest.Value.Key);}
            }
            cache[key]=cacheOrder.AddFirst(new KeyValuePair<string,string>(key,value));
        }
    }
    async Task<string> Dispatch(int priority,ModelProfile model,bool refine,string raw,string target,string hints,CancellationToken ct,Action<string> update,Action<string> phase,Writing options){
        string key=CachePrefix(model,refine)+options.Key+"\0"+target+"\0"+hints+"\0"+raw;string found;
        if(!options.Fresh&&TryCache(key,out found))return found;
        var lane=model.Local?localLane:cloudLane;
        for(int attempt=0;;attempt++){
            int delay;
            try{
                return await lane.Schedule(priority,()=>Request(model,refine,raw,target,hints,ct,update,phase,options),ct).ConfigureAwait(false);
            }catch(IOException e){
                // Retry only rejected or transient page requests, never user cancellation or bad credentials.
                if(attempt!=0||priority<3||priority>4||!(e is Throttled||e.InnerException is HttpRequestException||e.Message.StartsWith("API 503 ")||e.Message.StartsWith("API 502 ")))throw;
                delay=e is Throttled?((Throttled)e).Delay:700;
            }
            await Task.Delay(delay,ct).ConfigureAwait(false);
        }
    }
    public bool CachedLine(string text,string target,out string value){
        value=null;
        if(text.Length>850||text.IndexOfAny(new[]{'\r','\n','`'})>=0||text.Contains("://"))return false;
        var raw=text.Trim();if(raw.Length==0)return false;
        if(StyleOf(Active)=="自定义"&&string.IsNullOrWhiteSpace(CustomOf(Active)))return false;
        var key=CachePrefix(Active,false)+Options(Active,null).Key+"\0"+Direction(text,target)+"\0"+Vocabulary.Resolve(raw,Direction(text,target)).Prompt+"\0"+raw;
        string match;if(!TryCache(key,out match))return false;
        int pos=text.IndexOf(raw,StringComparison.Ordinal);
        value=text.Substring(0,pos)+match+text.Substring(pos+raw.Length);return true;
    }
    // Use the regular inference lane, but never retry/cache a transient ASR hypothesis.
    internal async Task<string> SpeechDraft(ModelProfile model,string phrase,string target,CancellationToken ct){
        using(var job=SceneSlot(model).Begin(model,ct)){
            target=Direction(phrase,target);
            var options=new Writing{Style=Styles[0],Custom="",Fresh=true,Speculative=true};
            options.Terminology=Vocabulary.Resolve(phrase,target,"",null,"");
            return await Dispatch(2,model,false,phrase,target,options.Terminology.Prompt,job.Token,ignore=>{},null,options).ConfigureAwait(false);
        }
    }
    // The popup owns this cancellation token. Choosing a model here does not
    // change or cancel the shared editor and document model slots.
    internal Task<string> TranslateOnce(ModelProfile profile,string text,string lang,CancellationToken ct,Action<string> update){
        return TranslateParts(text,lang,0,ct,update,null,profile,false,null,fresh:true);
    }
    ModelSlot SceneSlot(ModelProfile model){
        if(model==ModelProfile.Missing)throw new IOException("场景模型不可用，请在模型管理中重新选择。");
        return model==null||model==Active?directSlot:WebSlot(model.Id);
    }
    public async Task<string> Translate(string text,string target,int priority,CancellationToken ct,Action<string> update=null,Action<string> phase=null,ModelProfile profile=null,bool refine=false,string style=null,bool fresh=false,string paperTerms=null,string paperContext=null,string paperDraft=null,string fileTerms=null,string domain="",bool scoped=false){
        var slot=refine?refineSlot:scoped?SceneSlot(profile):directSlot;
        var model=profile??slot.Current;
        using(var request=slot.Begin(model,ct)){
            return await TranslateParts(text,target,priority,request.Token,update,phase,model,refine,style,paperDraft,fresh,paperTerms,paperContext,fileTerms,domain).ConfigureAwait(false);
        }
    }
    public class Delta {public string content;}
    public class Choice {public Delta delta,message;public string finish_reason;}
    public class Packet {public Choice[] choices;public Tokens usage;}
    static string CachePrefix(ModelProfile p,bool refine){return p.Identity+"\0"+(refine?"refined":"direct")+"\0";}
    internal Action<ModelProfile,bool> RuntimeActivity;
    async Task<string> Request(ModelProfile model,bool refine,string raw,string target,string hints,CancellationToken ct,Action<string> update,Action<string> phase,Writing options){
        string key=CachePrefix(model,refine)+options.Key+"\0"+target+"\0"+hints+"\0"+raw;string found;
        if(!options.Fresh&&TryCache(key,out found))return found;
        // Cancellation may release the caller before the HTTP worker has actually finished.
        bool local=UsesLocalService(model);if(local)BeginLocalUse();
        var notify=model.Managed==""?null:RuntimeActivity;
        try{
            if(model.Embedded!=null&&phase!=null)phase("正在准备内置翻译模型…");
            using(await ReserveRuntime(model,ct).ConfigureAwait(false)){
                if(notify!=null)notify(model,true);
                return await RunRequest(model,refine,raw,target,hints,ct,update,phase,options,key).ConfigureAwait(false);
            }
        }finally{if(local)EndLocalUse();if(notify!=null)notify(model,false);}
    }
    async Task<string> RunRequest(ModelProfile model,bool refine,string raw,string target,string hints,CancellationToken ct,Action<string> update,Action<string> phase,Writing options,string key){
        if(model==ModelProfile.Builtin){
            if(phase!=null)phase("正在连接本机模型…");
            await Ready(ct).ConfigureAwait(false);
        }
        ct.ThrowIfCancellationRequested();
        if(phase!=null)phase("正在翻译…");
        string value;
        try{value=await Complete(model,raw,target,hints,refine,ct,update,false,options).ConfigureAwait(false);}
        catch(IncompleteLocalTranslation){value=null;}
        if(options.Speculative){
            ct.ThrowIfCancellationRequested();
            return string.IsNullOrWhiteSpace(value)||QualityIssue(raw,value,target)!=null?null:value;
        }
        // PDF passages have their own formula/number review. Multi-line groups
        // are checked line by line after alignment, then split on mismatch.
        bool check=!options.Batch&&!options.Paper&&!Breaks.IsMatch(raw);
        if(value!=null&&(model.Hunyuan||model.BilingualOnly)&&(check&&QualityIssue(raw,value,target)!=null||(!model.BilingualOnly&&options.Terminology.Missing(value)!=null)))value=null;
        if(value==null){
            ct.ThrowIfCancellationRequested();
            if(phase!=null)phase("正在用本机模型重试…");
            await Task.Delay(100,ct).ConfigureAwait(false);
            value=await Complete(model,raw,target,hints,refine,ct,update,true,options).ConfigureAwait(false);
        }
        ct.ThrowIfCancellationRequested();
        if(options.Batch)return value;
        if(Breaks.IsMatch(raw)){
            value=Align(raw,value);if(value==null)return null;
            if(!options.Paper){
                var original=Breaks.Split(raw);var translated=Breaks.Split(value);
                for(int n=0;n<original.Length;n+=2)if(QualityIssue(original[n],translated[n],target)!=null)return null;
            }
        }else if(check){
            string issue=QualityIssue(raw,value,target);if(issue!=null)throw new QualityWarning(issue);
        }
        if(!model.BilingualOnly){
            var missing=options.Terminology.Missing(value);
            if(missing!=null){
                if(Breaks.IsMatch(raw))return null;
                if(!options.Paper)throw new QualityWarning("固定译法未采用：「"+missing+"」");
                return value; // document quality report flags this; never cache an unverified result
            }
        }
        if(!options.Transient)Remember(key,value);
        return value;
    }
    public void Dispose(){
        disposed=true;lifetime.Cancel();Embedded.Dispose();
        try{ReleaseOwned();}catch(System.ComponentModel.Win32Exception){}
        http.Dispose();api.Dispose();loopback.Dispose();
    }
}
}
