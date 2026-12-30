using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
namespace Yichuang {
// Each source must serve the same pinned bytes; the digest is never supplied by the server.
internal sealed class ModelDownload {
    internal static readonly string[] Labels={"自动选择（推荐）","魔搭社区","HF-Mirror","Hugging Face"};
    internal const int Auto=0,Magic=1,Mirror=2,Official=3;
    internal static string Hint(int id){
        return id==Auto?"优先国内源，连接失败时自动切换":id==Mirror?"第三方镜像，仅从此源下载":"仅从此源下载";
    }
    const int Block=8*1024*1024,Lanes=3;
    readonly string[] urls;
    readonly long size,prior,total;
    readonly string hash;
    readonly Action<long,string> report;
    internal ModelDownload(string official,string magic,long size,string hash,Action<long,string> report,long prior=0,long total=0){
        this.size=size;this.hash=hash;this.report=report;this.prior=prior;this.total=total==0?size:total;
        urls=new[]{null,magic,official.Replace("https://huggingface.co/","https://hf-mirror.com/"),official};
    }
    internal static bool Verify(string path,long expected,string sha,CancellationToken ct){
        using(var file=File.OpenRead(path))using(var digest=SHA256.Create()){
            if(file.Length!=expected)return false;
            var buffer=new byte[1024*1024];int n;
            while((n=file.Read(buffer,0,buffer.Length))>0){ct.ThrowIfCancellationRequested();digest.TransformBlock(buffer,0,n,null,0);}
            digest.TransformFinalBlock(buffer,0,0);
            return BitConverter.ToString(digest.Hash).Replace("-","").Equals(sha,StringComparison.OrdinalIgnoreCase);
        }
    }
    internal static void Publish(string part,string target,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        if(File.Exists(target))File.Replace(part,target,null);else File.Move(part,target);
    }
    sealed class NoRanges : IOException {}
    // .NET Framework does not automatically follow HTTP 308. Keep Range and our
    // client identifier across HTTPS redirects; never downgrade to plain HTTP.
    static async Task<HttpResponseMessage> Open(HttpClient client,string url,RangeHeaderValue range,CancellationToken ct){
        var uri=new Uri(url);
        for(int hop=0;hop<=8;hop++){
            if(uri.Scheme!=Uri.UriSchemeHttps||!string.IsNullOrEmpty(uri.UserInfo))throw new IOException("下载地址必须为 HTTPS。");
            using(var req=new HttpRequestMessage(HttpMethod.Get,uri)){
                req.Headers.UserAgent.ParseAdd("Yichuang/1.0");req.Headers.Range=range;
                var res=await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
                int code=(int)res.StatusCode;
                if(code!=301&&code!=302&&code!=303&&code!=307&&code!=308)return res;
                using(res){
                    var next=res.Headers.Location;
                    if(next==null)throw new IOException("下载源未提供跳转地址。");
                    uri=new Uri(uri,next);
                }
            }
        }
        throw new IOException("下载地址跳转次数过多。");
    }
    async Task Read(HttpClient client,int source,long start,long count,bool range,Action<byte[],int> accept,CancellationToken ct){
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            timeout.CancelAfter(15000);
            var requested=range?new RangeHeaderValue(start,start+count-1):null;
            using(var res=await Open(client,urls[source],requested,timeout.Token).ConfigureAwait(false))
            using(timeout.Token.Register(()=>res.Dispose())){
                if(res.RequestMessage.RequestUri.Scheme!=Uri.UriSchemeHttps)throw new IOException("下载连接必须使用 HTTPS。");
                res.EnsureSuccessStatusCode();
                var headers=res.Content.Headers;
                if(range&&res.StatusCode==HttpStatusCode.OK&&headers.ContentRange==null)throw new NoRanges();
                if(range){
                    var r=headers.ContentRange;
                    if(res.StatusCode!=HttpStatusCode.PartialContent||r==null||r.Unit!="bytes"||r.From!=start||r.To!=start+count-1||r.Length!=size)
                        throw new IOException("下载源返回的文件范围不匹配。");
                }else if(res.StatusCode!=HttpStatusCode.OK||headers.ContentRange!=null)throw new IOException("下载源未返回完整文件。");
                if(headers.ContentLength.HasValue&&headers.ContentLength!=count)throw new IOException("下载长度不符。");
                using(var stream=await res.Content.ReadAsStreamAsync().ConfigureAwait(false)){
                    var buf=new byte[131072];long left=count;
                    while(left>0){
                        timeout.CancelAfter(20000);
                        int n=await stream.ReadAsync(buf,0,(int)Math.Min(buf.Length,left),timeout.Token).ConfigureAwait(false);
                        timeout.Token.ThrowIfCancellationRequested();
                        if(n==0)throw new EndOfStreamException();
                        accept(buf,n);left-=n;
                    }
                }
            }
        }
    }
    async Task<long> Probe(HttpClient client,int id,CancellationToken ct){
        var timer=Stopwatch.StartNew();
        try{
            await Read(client,id,65536,131072,true,(b,n)=>{},ct).ConfigureAwait(false);
            return timer.ElapsedMilliseconds;
        }catch(Exception){return long.MaxValue;}
    }
    async Task<int[]> Rank(HttpClient client,int[] ids,CancellationToken ct){
        // Bound the wait for unreachable hosts. Prefer domestic sources at comparable speeds.
        using(var stop=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            stop.CancelAfter(9000);
            var probes=ids.ToDictionary(id=>id,id=>Probe(client,id,stop.Token));
            var pending=probes.Values.ToList();
            while(pending.Count!=0){
                var first=await Task.WhenAny(pending).ConfigureAwait(false);pending.Remove(first);
                if(first.Result!=long.MaxValue){stop.CancelAfter(350);break;}
            }
            await Task.WhenAll(pending).ConfigureAwait(false);ct.ThrowIfCancellationRequested();
            return ids.OrderBy(id=>probes[id].Result==long.MaxValue?double.MaxValue:
                probes[id].Result*(id==Magic?0.8:id==Mirror?0.95:1.0)).ToArray();
        }
    }
    sealed class Chunk {
        internal readonly byte[] Data;
        internal int Length;
        internal Task Work;
        internal Chunk(int capacity){Data=new byte[capacity];}
    }
    async Task Fetch(HttpClient client,int id,Chunk chunk,long start,int length,Action<int> tick,CancellationToken ct){
        chunk.Length=0;
        // A CDN may close a successful 206 response mid-body. Keep the received
        // prefix of this lane and ask only for its missing tail, not the other lanes.
        for(int retry=0;chunk.Length<length;retry++){
            int before=chunk.Length;
            try{
                await Read(client,id,start+before,length-before,true,(b,n)=>{
                    Buffer.BlockCopy(b,0,chunk.Data,chunk.Length,n);chunk.Length+=n;tick(n);
                },ct).ConfigureAwait(false);
            }catch(Exception ex){
                ct.ThrowIfCancellationRequested();
                if(chunk.Length<=before||retry>=8||!(ex is IOException||ex is HttpRequestException||ex is WebException||ex is OperationCanceledException||ex is ObjectDisposedException))throw;
            }
            if(chunk.Length<length)await Task.Delay(200,ct).ConfigureAwait(false);
        }
    }
    // Only write consecutive bytes. A .part from any previous version remains a valid prefix.
    async Task Ranges(HttpClient client,int id,FileStream file,Action<int> tick,CancellationToken ct){
        using(var stop=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            var queue=new Queue<Chunk>();long next=file.Position;
            Exception error=null;
            try{
                while(next<size||queue.Count>0){
                    Chunk reuse=null;
                    if(queue.Count==Lanes||next==size){
                        reuse=queue.Dequeue();
                        try{await reuse.Work.ConfigureAwait(false);}
                        finally{if(reuse.Length>0)file.Write(reuse.Data,0,reuse.Length);}
                    }
                    if(next==size)continue;
                    // If cancelled, drain the oldest request before returning. This saves
                    // its contiguous prefix even if a later request observed cancellation first.
                    if(stop.IsCancellationRequested&&queue.Count>0)next=size;
                    if(next==size)continue;
                    stop.Token.ThrowIfCancellationRequested();
                    int bytes=(int)Math.Min(Block,size-next);
                    var chunk=reuse??new Chunk(bytes);
                    chunk.Work=Fetch(client,id,chunk,next,bytes,tick,stop.Token);
                    queue.Enqueue(chunk);next+=bytes;
                }
            }catch(Exception ex){error=ex;stop.Cancel();}
            if(error==null)ct.ThrowIfCancellationRequested();
            if(error!=null){
                try{await Task.WhenAll(queue.Select(c=>c.Work)).ConfigureAwait(false);}catch(Exception){}
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
            }
        }
    }
    async Task Transfer(HttpClient client,int id,string part,CancellationToken ct){
        using(var output=new FileStream(part,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None)){
            long offset=output.Position=output.Length;
            long received=0,last=0;var clock=new Stopwatch();object gate=new object();
            Action<int> tick=n=>{
                lock(gate){
                    if(!clock.IsRunning)clock.Start();
                    received+=n;long ms=clock.ElapsedMilliseconds;
                    if(ms-last<350||ct.IsCancellationRequested)return;
                    last=ms;double speed=received/1000.0/ms;long done=prior+offset+received;
                    string rate=speed<0.1?string.Format("{0:0.0} KB/s",speed*1000):string.Format("{0:0.0} MB/s",speed);
                    double seconds=Math.Ceiling((total-done)/1e6/speed);
                    string eta=seconds>90?Math.Ceiling(seconds/60)+" 分钟":seconds+" 秒";
                    report(offset+received,string.Format("{0}  ·  {1:P1}  ·  {2:0.0} / {3:0.0} MB  ·  {4}  ·  约 {5}",Labels[id],done/(double)total,done/1e6,total/1e6,rate,eta));
                }
            };
            report(offset,"正在连接 "+Labels[id]+"…");
            if(size>=1024*1024){
                try{await Ranges(client,id,output,tick,ct).ConfigureAwait(false);return;}
                catch(NoRanges){ct.ThrowIfCancellationRequested();}
            }
            // Small text files and non-range servers: never append the entire 200 body to a partial file.
            long skip=output.Position;offset=skip;received=last=0;clock.Reset();
            await Read(client,id,0,size,false,(buf,n)=>{
                int ignored=(int)Math.Min(n,skip);skip-=ignored;
                if(n>ignored){output.Write(buf,ignored,n-ignored);tick(n-ignored);}
            },ct).ConfigureAwait(false);
        }
    }
    internal async Task Install(string target,int choice,CancellationToken ct,HttpMessageHandler handler=null){
        if(choice<Auto||choice>Official||choice!=Auto&&urls[choice]==null)throw new InvalidOperationException("该版本不支持此下载源，请改用自动选择。");
        string part=target+".part";
        using(var lease=new FileStream(part+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose))
        using(var client=new HttpClient(handler??new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,MaxConnectionsPerServer=Lanes})){
            ct.ThrowIfCancellationRequested();
            if(File.Exists(part)&&new FileInfo(part).Length>=size){
                report(0,"正在检查已有文件…");
                if(Verify(part,size,hash,ct)){Publish(part,target,ct);return;}
                File.Delete(part);
            }
            var ids=choice==Auto?new[]{Magic,Mirror,Official}.Where(i=>urls[i]!=null).ToArray():new[]{choice};
            if(ids.Length>1&&size>=1024*1024){
                report(File.Exists(part)?new FileInfo(part).Length:0,urls[Magic]==null?"正在检测可用下载源…":"正在测速，优先国内源…");
                ids=await Rank(client,ids,ct).ConfigureAwait(false);
            }
            Exception error=null;
            for(int attempt=0;attempt<Math.Max(3,ids.Length+1);attempt++){
                ct.ThrowIfCancellationRequested();int id=ids[attempt%ids.Length];
                if(attempt>0){
                    report(File.Exists(part)?new FileInfo(part).Length:0,(choice==Auto?"正在切换到 ":"正在重试 ")+Labels[id]+"…");
                    await Task.Delay(500*attempt,ct).ConfigureAwait(false);
                }
                bool resumed=File.Exists(part)&&new FileInfo(part).Length>0;
                try{
                    await Transfer(client,id,part,ct).ConfigureAwait(false);
                }catch(Exception ex){
                    ct.ThrowIfCancellationRequested();
                    if(!(ex is IOException||ex is HttpRequestException||ex is OperationCanceledException||ex is ObjectDisposedException||ex is WebException))throw;
                    error=ex;continue;
                }
                ct.ThrowIfCancellationRequested();report(size,Labels[id]+"  ·  正在校验模型…");
                if(Verify(part,size,hash,ct)){Publish(part,target,ct);return;}
                File.Delete(part);error=new InvalidDataException("模型校验失败。");
                if(choice!=Auto&&!resumed)break;
            }
            throw new IOException((error is InvalidDataException?"模型校验失败，已丢弃错误文件。":"下载中断，已保留可续传的进度。")+"请检查网络或更换下载源。",error);
        }
    }
}
}
