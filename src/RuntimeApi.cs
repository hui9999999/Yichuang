using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Yichuang {
public sealed partial class Engine {
    public sealed class OllamaChunk { public bool done;public string error,done_reason;public Delta message;public long prompt_eval_count,eval_count; }
    public sealed class RuntimeList { public RuntimeModel[] models; }
    public sealed class RuntimeModel {public string key,name,model,id; public long size,size_vram; public RuntimeModel[] loaded_instances;}
    internal sealed class Snapshot {internal bool Loaded,Ambiguous;internal string Instance,Message;}
    static object OllamaTime(ModelProfile p){return p.IdleMinutes==0?(object)(-1):p.IdleMinutes+"m";}
    internal static string MemoryLabel(long bytes){return (bytes/1073741824.0).ToString("0.00")+" GiB";}
    internal string OwnedMemory(){lock(startupLock){
        try{if(owned!=null&&!owned.HasExited){owned.Refresh();return " · 进程内存 "+MemoryLabel(owned.WorkingSet64);}}
        catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}return "";
    }}
    readonly Dictionary<string,string> usedModels=new Dictionary<string,string>();
    static string Tag(string name){return name.Split('/').Last().Contains(":")?name:name+":latest";}
    internal static string RuntimeKey(ModelProfile p){return p.Managed+"|"+p.Endpoint+"|"+(p.Managed=="Ollama"?Tag(p.Model):p.Model);}
    void MarkUsed(ModelProfile p,bool used,string instance=null){
        lock(usedModels){
            string key=RuntimeKey(p);
            if(!used)usedModels.Remove(key);
            else if(instance!=null||!usedModels.ContainsKey(key))usedModels[key]=instance;
        }
    }
    internal bool UsedRuntime(ModelProfile p){lock(usedModels)return usedModels.ContainsKey(RuntimeKey(p));}
    internal string UsedInstance(ModelProfile p){lock(usedModels){string id;usedModels.TryGetValue(RuntimeKey(p),out id);return id;}}
    // Serialize mutations with requests on the same local service, including aliases of a model.
    readonly Dictionary<int,SemaphoreSlim> runtimeGates=new Dictionary<int,SemaphoreSlim>();
    sealed class RuntimeLease : IDisposable {internal SemaphoreSlim Gate;public void Dispose(){Gate.Release();}}
    async Task<IDisposable> ReserveRuntime(ModelProfile p,CancellationToken ct,bool immediate=false){
        if(p.Embedded!=null)return await Embedded.Acquire(p.Embedded,loopback,ct).ConfigureAwait(false);
        if(p==ModelProfile.Builtin||!p.Local)return null;
        int key=new Uri(p.Endpoint).Port;SemaphoreSlim gate;
        lock(runtimeGates){if(!runtimeGates.TryGetValue(key,out gate))runtimeGates[key]=gate=new SemaphoreSlim(1,1);}
        if(immediate){if(!gate.Wait(0))throw new IOException("本地服务正在处理任务，请稍后再试。");}
        else await gate.WaitAsync(ct).ConfigureAwait(false);
        return new RuntimeLease{Gate=gate};
    }
    async Task<string> RuntimeApi(ModelProfile p,string route,object body,CancellationToken token){
        if(!p.Local||p==ModelProfile.Builtin||p.Managed=="")throw new IOException("当前服务未提供受支持的管理接口。");
        using(var timer=CancellationTokenSource.CreateLinkedTokenSource(token,lifetime.Token))
        using(var request=new HttpRequestMessage(body==null?HttpMethod.Get:HttpMethod.Post,p.Native(route))){
            timer.CancelAfter(body==null?4000:Math.Max(60000,p.Seconds*1000));
            if(body!=null)request.Content=new StringContent(new JavaScriptSerializer().Serialize(body),Encoding.UTF8,"application/json");
            p.Authenticate(request);
            try{using(var response=await loopback.SendAsync(request,timer.Token).ConfigureAwait(false)){
                CheckResponse(response);return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }}catch(HttpRequestException ex){throw ConnectionError(p,ex);}
        }
    }
    internal async Task<Snapshot> ReadRuntime(ModelProfile p,CancellationToken ct){
        bool ollama=p.Managed=="Ollama";
        var raw=await RuntimeApi(p,ollama?"api/ps":"api/v1/models",null,ct).ConfigureAwait(false);
        var list=new JavaScriptSerializer().Deserialize<RuntimeList>(raw);
        if(list==null||list.models==null)throw new IOException("无法读取模型状态，请检查服务类型和版本。");
        var state=new Snapshot{Message="未加载"};
        if(ollama){
            var item=list.models.FirstOrDefault(m=>m!=null&&Tag(m.name??m.model??"")==Tag(p.Model));
            if(item!=null){state.Loaded=true;state.Instance=item.name??item.model;state.Message="已加载 · 总占用 "+MemoryLabel(item.size)+" · 显存 "+MemoryLabel(item.size_vram);}
        }else{
            var items=list.models.Where(m=>m!=null).SelectMany(m=>(m.loaded_instances??new RuntimeModel[0]).Where(x=>x!=null&&(m.key==p.Model||x.id==p.Model))).ToList();
            if(items.Count>0){
                state.Loaded=true;state.Ambiguous=items.Count!=1||string.IsNullOrWhiteSpace(items[0].id);
                state.Instance=state.Ambiguous?null:items[0].id;
                state.Message=state.Ambiguous?"多个实例或缺少实例 ID，请在 LM Studio 中管理":"已加载 · 实例 "+state.Instance;
            }else if(!list.models.Any(m=>m!=null&&m.key==p.Model))state.Message="未找到该模型，请核对模型 ID";
        }
        return state;
    }
    internal async Task<Snapshot> SetRuntime(ModelProfile p,bool load,CancellationToken ct,string expected=null){
        using(await ReserveRuntime(p,ct,true).ConfigureAwait(false)){
            var state=await ReadRuntime(p,ct).ConfigureAwait(false);
            if(state.Loaded==load){if(!load)MarkUsed(p,false);return state;}
            if(state.Ambiguous||expected!=null&&state.Instance!=expected)throw new IOException("模型实例已变化，请刷新后重试。");
            if(p.Managed=="Ollama"){
                var body=new {model=load?p.Model:state.Instance,stream=false,keep_alive=load?OllamaTime(p):(object)0};
                await RuntimeApi(p,"api/generate",body,ct).ConfigureAwait(false);
            }else if(load){
                await RuntimeApi(p,"api/v1/models/load",new {model=p.Model},ct).ConfigureAwait(false);
            }else await RuntimeApi(p,"api/v1/models/unload",new {instance_id=state.Instance},ct).ConfigureAwait(false);
            await Task.Delay(150,ct).ConfigureAwait(false);
            var after=await ReadRuntime(p,ct).ConfigureAwait(false);
            if(after.Loaded==load)MarkUsed(p,load,after.Instance);
            return after;
        }
    }
}
}
