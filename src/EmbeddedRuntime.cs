using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
namespace Yichuang {
internal sealed class EmbeddedRuntime : IDisposable {
    internal string Folder=EmbeddedFile.DefaultFolder;
    internal string Mode="auto";
    internal volatile string Status="未加载";
    internal volatile EmbeddedFile Loaded;
    readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
    readonly object sync=new object();
    readonly Stopwatch idle=Stopwatch.StartNew();
    readonly Dictionary<string,long> verified=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
    Process child;IntPtr group;bool disposed;
    string address,key;
    // Windows closes the job handle even on abnormal termination of the parent.
    [DllImport("kernel32.dll")]static extern IntPtr CreateJobObject(IntPtr attributes,string name);
    [DllImport("kernel32.dll")]static extern bool SetInformationJobObject(IntPtr job,int kind,IntPtr data,uint length);
    [DllImport("kernel32.dll")]static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
    internal static IntPtr AttachJob(Process process){
        if(process==null)return IntPtr.Zero;
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, Windows x64. LimitFlags at byte 16.
        IntPtr job=CreateJobObject(IntPtr.Zero,null);if(job==IntPtr.Zero)return IntPtr.Zero;
        byte[] limits=new byte[144];limits[17]=0x20;var mem=Marshal.AllocHGlobal(limits.Length);
        try{Marshal.Copy(limits,0,mem,limits.Length);
            if(!SetInformationJobObject(job,9,mem,(uint)limits.Length)||!AssignProcessToJobObject(job,process.Handle)){CloseHandle(job);return IntPtr.Zero;}
            return job;
        }finally{Marshal.FreeHGlobal(mem);}
    }
    internal static void CloseJob(ref IntPtr handle){
        if(handle!=IntPtr.Zero){CloseHandle(handle);handle=IntPtr.Zero;}
    }
    void Attach(){group=AttachJob(child);}
    void CloseChild(){
        lock(sync){
            CloseJob(ref group);
            if(child!=null){
                try{if(!child.HasExited)child.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                child.Dispose();child=null;
            }
            Loaded=null;Status="未加载";key=address=null;
        }
    }
    internal async Task ReleaseAfterUse(EmbeddedFile previous){
        await gate.WaitAsync().ConfigureAwait(false);
        try{if(Loaded==previous)CloseChild();}finally{gate.Release();}
    }
    internal bool Release(int minutes=0){
        if(!gate.Wait(0))return false;
        try{if(minutes>0&&idle.Elapsed.TotalMinutes<minutes)return false;CloseChild();return true;}
        finally{gate.Release();}
    }
    public void Dispose(){lock(sync){disposed=true;CloseChild();}}
    sealed class Lease:IDisposable {
        internal EmbeddedRuntime Owner;
        public void Dispose(){Owner.idle.Restart();Owner.gate.Release();}
    }
    internal void Authorize(HttpRequestMessage request){
        lock(sync){
            if(child==null||child.HasExited||Loaded==null)throw new IOException("内置引擎已退出，请重新翻译。");
            request.RequestUri=new Uri(address+"v1/chat/completions");request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
        }
    }
    internal async Task<IDisposable> Acquire(EmbeddedFile model,HttpClient client,CancellationToken ct){
        await gate.WaitAsync(ct).ConfigureAwait(false);var lease=new Lease{Owner=this};
        try{
            lock(sync){if(disposed)throw new OperationCanceledException();if(Loaded==model&&child!=null&&!child.HasExited)return lease;}
            CloseChild();var file=model.Find(Folder);
            if(file==null)throw new IOException("尚未安装"+model.Title+"，请前往「模型管理」下载或导入。");
            Status="正在校验";long stamp=File.GetLastWriteTimeUtc(file).Ticks,prev;
            if(!verified.TryGetValue(file,out prev)||prev!=stamp){
                if(!await Task.Run(()=>model.Verify(file,ct),ct).ConfigureAwait(false))throw new IOException("模型损坏，请前往「模型管理」重新下载或导入。");
                verified[file]=stamp;
            }
            if(model.IsHaidass){
                await StartHaidass(model,file,client,ct).ConfigureAwait(false);return lease;
            }
            bool gpu=Mode!="cpu"&&File.Exists(Path.Combine(Environment.SystemDirectory,"vulkan-1.dll"));
            if(gpu){
                try{await Start(model,file,true,client,ct).ConfigureAwait(false);return lease;}
                catch(OperationCanceledException){throw;}
                catch(Exception){CloseChild();ct.ThrowIfCancellationRequested();}
            }
            await Start(model,file,false,client,ct).ConfigureAwait(false);return lease;
        }catch{CloseChild();lease.Dispose();throw;}
    }
    async Task StartHaidass(EmbeddedFile model,string file,HttpClient client,CancellationToken ct){
        ct.ThrowIfCancellationRequested();Status="正在加载极速 CPU 引擎";
        string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime","haidass");
        string exe=Path.Combine(folder,"Yichuang.Haidass.exe");if(!File.Exists(exe))throw new IOException("缺少内置极速翻译运行库，请使用完整程序包。");
        var listener=new TcpListener(IPAddress.Loopback,0);int port;
        try{listener.Start();port=((IPEndPoint)listener.LocalEndpoint).Port;}finally{listener.Stop();}
        string endpoint="http://127.0.0.1:"+port+"/",token=Guid.NewGuid().ToString("N"),alias="yichuang-"+Guid.NewGuid().ToString("N");
        var info=new ProcessStartInfo(exe,"--model \""+file+"\" --alias "+alias+" --host 127.0.0.1 --port "+port+" -t "+Math.Max(1,Math.Min(8,Environment.ProcessorCount/2))){
            WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        info.EnvironmentVariables["LLAMA_API_KEY"]=token;
        lock(sync){
            if(disposed)throw new OperationCanceledException();
            child=new Process{StartInfo=info};
            child.Start();Attach();child.BeginOutputReadLine();child.BeginErrorReadLine();
        }
        var elapsed=Stopwatch.StartNew();
        while(elapsed.ElapsedMilliseconds<30000){
            await Task.Delay(120,ct).ConfigureAwait(false);
            lock(sync){if(disposed)throw new OperationCanceledException();if(child.HasExited)throw new IOException("无法启动内置极速翻译引擎，请检查可用内存和模型文件。");}
            using(var req=new HttpRequestMessage(HttpMethod.Get,endpoint+"v1/models"))
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                timeout.CancelAfter(1300);req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
                try{using(var res=await client.SendAsync(req,timeout.Token).ConfigureAwait(false)){
                    if(!res.IsSuccessStatusCode)continue;
                    if(!(await res.Content.ReadAsStringAsync().ConfigureAwait(false)).Contains(alias))throw new IOException("内置极速引擎启动冲突，请重试。");
                    lock(sync){if(disposed)throw new OperationCanceledException();address=endpoint;key=token;Loaded=model;Status="CPU 极速运行";}return;
                }}catch(HttpRequestException){}catch(OperationCanceledException){ct.ThrowIfCancellationRequested();}
            }
        }
        throw new IOException("内置极速模型加载超时，请检查内存后重试。");
    }
    async Task Start(EmbeddedFile model,string file,bool gpu,HttpClient client,CancellationToken ct){
        ct.ThrowIfCancellationRequested();Status=gpu?"正在尝试 GPU 加速":"正在加载 CPU 引擎";
        string cpuFolder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime","cpu");
        string exe=Path.Combine(cpuFolder,"llama-server.exe");if(!File.Exists(exe))throw new IOException("缺少内置运行库，请使用完整程序包。");
        string folder=gpu?Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime","vulkan"):cpuFolder;
        if(gpu&&!File.Exists(Path.Combine(folder,"ggml-vulkan.dll")))throw new IOException("缺少 GPU 运行库，正在回退至 CPU 运行。");
        var listener=new TcpListener(IPAddress.Loopback,0);int port;
        try{listener.Start();port=((IPEndPoint)listener.LocalEndpoint).Port;}finally{listener.Stop();}
        string endpoint="http://127.0.0.1:"+port+"/",token=Guid.NewGuid().ToString("N"),alias="yichuang-"+Guid.NewGuid().ToString("N");
        var info=new ProcessStartInfo(exe,"--model \""+file+"\" --alias "+alias+" --host 127.0.0.1 --port "+port+" -lv 4 --no-webui --no-agent --no-slots -c 8192 -np 1 -t "+Math.Max(1,Math.Min(8,Environment.ProcessorCount/2))+(gpu?" --fit on":" --device none -ngl 0")){
            WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        // Do not inherit external server settings (port, proxies or optional tools).
        foreach(string variable in new List<string>(System.Linq.Enumerable.Cast<string>(info.EnvironmentVariables.Keys)))
            if(variable.StartsWith("LLAMA_ARG_",StringComparison.OrdinalIgnoreCase))info.EnvironmentVariables.Remove(variable);
        info.EnvironmentVariables["LLAMA_API_KEY"]=token;
        int accelerated=0;
        lock(sync){
            if(disposed)throw new OperationCanceledException();
            child=new Process{StartInfo=info};
            child.ErrorDataReceived+=(o,e)=>{if(e.Data!=null&&System.Text.RegularExpressions.Regex.IsMatch(e.Data,@"offloaded [1-9]\d*/\d+ layers"))Interlocked.Exchange(ref accelerated,1);};
            child.Start();Attach();child.BeginOutputReadLine();child.BeginErrorReadLine();
        }
        var elapsed=Stopwatch.StartNew();
        while(elapsed.ElapsedMilliseconds<(gpu?45000:90000)){
            await Task.Delay(150,ct).ConfigureAwait(false);
            lock(sync){if(disposed)throw new OperationCanceledException();if(child.HasExited)throw new IOException("无法启动内置翻译引擎，请检查可用内存和运行库。");}
            using(var req=new HttpRequestMessage(HttpMethod.Get,endpoint+"v1/models"))
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                timeout.CancelAfter(1300);req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
                try{using(var res=await client.SendAsync(req,timeout.Token).ConfigureAwait(false)){
                    if(!res.IsSuccessStatusCode)continue;
                    if(!(await res.Content.ReadAsStringAsync().ConfigureAwait(false)).Contains(alias))throw new IOException("内置引擎启动冲突，请重试。");
                    lock(sync){if(disposed)throw new OperationCanceledException();address=endpoint;key=token;Loaded=model;Status=accelerated!=0?"GPU 加速 · Vulkan":"CPU 运行";}return;
                }}catch(HttpRequestException){}catch(OperationCanceledException){ct.ThrowIfCancellationRequested();}
            }
        }
        throw new IOException("内置模型加载超时，请检查内存后重试。");
    }
}
}
