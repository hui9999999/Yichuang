using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Yichuang;

// No network or user model directory. Build with src/ModelDownload.cs and System.Net.Http.dll.
class DownloadTests {
    const int Block=8388608;
    static byte[] data=new byte[2*Block+12345];
    static string hash,target;
    static void Assert(bool ok,string why){if(!ok)throw new Exception(why);}
    sealed class Server : HttpMessageHandler {
        internal string Mode;
        internal CancellationTokenSource Stop;
        internal bool Switched,Full,Redirected;
        internal int Requests;
        internal string First;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            string host=req.RequestUri.Host;
            Interlocked.Increment(ref Requests);
            if(Mode!="failover")Assert(host=="modelscope.cn","manual source contacted "+host);
            if(Mode=="redirect"&&req.RequestUri.AbsolutePath=="/test"){
                var moved=new HttpResponseMessage((HttpStatusCode)308){RequestMessage=req};
                moved.Headers.Location=new Uri("/cdn",UriKind.Relative);return moved;
            }
            if(Mode=="redirect"){
                Assert(req.RequestUri.AbsolutePath=="/cdn"&&req.Headers.Range!=null,"redirect lost range");Redirected=true;
            }
            var range=req.Headers.Range;
            int from=range==null?0:(int)range.Ranges.First().From.Value;
            int end=range==null?data.Length-1:(int)range.Ranges.First().To.Value;
            bool probe=from==65536&&end==196607;
            if(probe&&host!="modelscope.cn")await Task.Delay(50,ct);
            if(!probe){
                if(First==null)First=host;
                if(Mode=="failover"&&host==First&&from==Block)throw new HttpRequestException("simulated disconnect");
                if(host!=First&&from==Block)Switched=true;
                if(Mode=="pause"&&from==Block){await Task.Delay(100,ct);Stop.Cancel();ct.ThrowIfCancellationRequested();}
            }
            bool full=Mode=="full"||range==null;
            if(range==null)Full=true;
            if(full){from=0;end=data.Length-1;}
            byte[] bytes=data;
            if(Mode=="corrupt"&&from==0){bytes=(byte[])data.Clone();bytes[100]^=1;}
            var response=new HttpResponseMessage(full?HttpStatusCode.OK:HttpStatusCode.PartialContent){
                RequestMessage=req,Content=new ByteArrayContent(bytes,from,end-from+1)
            };
            if(!full)response.Content.Headers.ContentRange=new ContentRangeHeaderValue(from,end,Mode=="wrong"?data.Length+1:data.Length);
            if(Mode=="short"&&end-from+1>Block/4){
                response.Content.Dispose();
                response.Content=new ByteArrayContent(bytes,from,Block/4);
                response.Content.Headers.ContentLength=end-from+1;
                response.Content.Headers.ContentRange=new ContentRangeHeaderValue(from,end,data.Length);
            }
            return response;
        }
    }
    static void Run(Server server,int choice=1){
        Console.WriteLine("case: "+server.Mode);var file=new ModelDownload("https://huggingface.co/test","https://modelscope.cn/test",data.Length,hash,(n,text)=>{});
        file.Install(target,choice,server.Stop==null?CancellationToken.None:server.Stop.Token,server).GetAwaiter().GetResult();
        Assert(ModelDownload.Verify(target,data.Length,hash,CancellationToken.None),"published invalid file");
    }
    static int Main(){
        try{Test();return 0;}
        catch(Exception ex){for(;ex!=null;ex=ex.InnerException)Console.WriteLine(ex.GetType().Name+": "+ex.Message);return 1;}
    }
    static void Test(){
        new Random(7).NextBytes(data);
        using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(data)).Replace("-","");
        target=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid().ToString("N")+".fixture");
        string part=target+".part";
        try{
            var fail=new Server{Mode="failover"};Run(fail,0);
            Assert(fail.Switched&&fail.First=="modelscope.cn","did not resume on the second source");
            using(var stop=new CancellationTokenSource()){
                try{Run(new Server{Mode="pause",Stop=stop});throw new Exception("ignored pause");}catch(OperationCanceledException){}
                Assert(new FileInfo(part).Length==Block,"pause lost prefix: "+new FileInfo(part).Length);
            }
            var full=new Server{Mode="full"};Run(full);Assert(full.Full,"200 fallback missing");
            File.Copy(target,part);var cached=new Server{Mode="cached"};Run(cached);Assert(cached.Requests==0,"complete part re-downloaded");
            var shortRead=new Server{Mode="short"};Run(shortRead);
            Assert(shortRead.Requests==9,"short response did not resume by lane");
            var redirect=new Server{Mode="redirect"};Run(redirect);Assert(redirect.Redirected,"308 not followed");
            foreach(var kind in new[]{"wrong","corrupt"}){
                File.WriteAllText(target,"previous");
                try{Run(new Server{Mode=kind});throw new Exception("accepted "+kind);}catch(IOException){}
                Assert(File.ReadAllText(target)=="previous","replaced prior installation");
                Assert(!File.Exists(part)||new FileInfo(part).Length==0,"kept invalid data");
            }
            Console.WriteLine("PASS: source isolation, failover, pause, short 206 resume, 200 fallback, cached part, wrong range, checksum, atomic replacement");
        }finally{File.Delete(target);File.Delete(part);}
    }
}
