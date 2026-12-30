using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace Yichuang {
internal sealed class MinerApi:IDisposable {
    const string Api="https://mineru.net/api/v4/";
    const int MB=1024*1024;
    readonly HttpClient client;
    readonly string key;
    readonly bool formulas,tables,customHandler;
    internal MinerApi(string token,HttpMessageHandler handler=null,bool formulas=true,bool tables=true){
        this.formulas=formulas;this.tables=tables;customHandler=handler!=null;
        key=token.Trim();
        if(key.Length<6||key.Length>8192||key.Any(c=>c<=32||c>=127))throw new IOException("请填写完整的 MinerU Token，不含 Bearer 前缀或空格。");
        client=new HttpClient(handler??new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=Timeout.InfiniteTimeSpan};
    }
    public void Dispose(){client.Dispose();}
    internal static byte[] SelectedPdf(IEnumerable<PaperPage> pages,CancellationToken ct){
        // Rebuild from visible pixels, never copy the source object graph, metadata or other pages.
        using(var doc=new PdfDocument())using(var buffer=new MemoryStream()){
            long bytes=0;
            foreach(var p in pages){
                ct.ThrowIfCancellationRequested();bytes+=p.Image.Length;
                if(doc.PageCount>=600||bytes>200L*MB)throw new IOException("请减少增强页数，每次最多 600 页、200 MB。");
                var page=doc.AddPage();page.Width=p.Width;page.Height=p.Height;
                using(var stream=new MemoryStream(p.Image))using(var image=XImage.FromStream(stream))using(var g=XGraphics.FromPdfPage(page))g.DrawImage(image,0,0,p.Width,p.Height);
            }
            if(doc.PageCount==0)throw new IOException("至少选择一页。");
            doc.Save(buffer,false);if(buffer.Length>200L*MB)throw new IOException("选页副本超过 200 MB，请分批处理。");
            return buffer.ToArray();
        }
    }
    sealed class Upload:HttpContent {
        readonly byte[] bytes;readonly Action<string> progress;readonly CancellationToken token;
        internal Upload(byte[] data,Action<string> update,CancellationToken ct){bytes=data;progress=update;token=ct;}
        protected override bool TryComputeLength(out long length){length=bytes.Length;return true;}
        protected override async Task SerializeToStreamAsync(Stream stream,TransportContext context){
            int last=-1;for(int i=0;i<bytes.Length;){
                int n=Math.Min(bytes.Length-i,131072);await stream.WriteAsync(bytes,i,n,token).ConfigureAwait(false);i+=n;
                int percent=(int)(100L*i/bytes.Length);if(last!=percent){last=percent;progress("MinerU · 正在上传选页副本 "+percent+"%");}
            }
        }
    }
    static Uri Signed(string url){
        Uri uri;if(!Uri.TryCreate(url,UriKind.Absolute,out uri)||uri.Scheme!="https"||!uri.IsDefaultPort||uri.HostNameType!=UriHostNameType.Dns||uri.IsLoopback||uri.UserInfo!=""||!uri.Host.Contains("."))throw new IOException("MinerU 返回的文件地址无效。");
        string host=uri.Host.ToLowerInvariant();
        if(host.EndsWith(".localhost")||host.EndsWith(".local")||host.EndsWith(".internal")||host.EndsWith(".nip.io")||host.EndsWith(".sslip.io")||host.EndsWith(".xip.io"))throw new IOException("MinerU 返回的文件地址指向受限网络。");
        return uri;
    }
    static bool PrivateAddress(IPAddress ip){
        if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
        if(IPAddress.IsLoopback(ip)||ip.Equals(IPAddress.Any)||ip.Equals(IPAddress.IPv6Any)||ip.Equals(IPAddress.None)||ip.Equals(IPAddress.Broadcast))return true;
        byte[] b=ip.GetAddressBytes();
        if(ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork){
            return b[0]==0||b[0]==10||b[0]==127||(b[0]==169&&b[1]==254)||(b[0]==172&&b[1]>=16&&b[1]<=31)||(b[0]==192&&b[1]==168)||(b[0]==100&&b[1]>=64&&b[1]<=127);
        }
        return ip.IsIPv6LinkLocal||ip.IsIPv6SiteLocal||ip.IsIPv6Multicast||(b[0]&0xfe)==0xfc;
    }
    async Task<Uri> VerifiedSigned(string url,CancellationToken ct){
        var uri=Signed(url);
        if(customHandler)return uri;
        IPAddress[] addrs;
        try{addrs=await Dns.GetHostAddressesAsync(uri.Host).ConfigureAwait(false);}
        catch(Exception ex){ct.ThrowIfCancellationRequested();throw new IOException("无法解析 MinerU 文件地址。",ex);}
        ct.ThrowIfCancellationRequested();
        if(addrs.Length==0||addrs.Any(PrivateAddress))throw new IOException("MinerU 返回的文件地址指向受限网络。");
        return uri;
    }
    async Task<byte[]> Send(HttpMethod method,Uri url,HttpContent body,bool api,CancellationToken token){
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token))using(var req=new HttpRequestMessage(method,url)){
            req.Content=body;limit.CancelAfter(api?45000:300000);
            // Never attach API credentials to the upload server, CDN or redirects.
            if(api){if(url.GetLeftPart(UriPartial.Authority)!="https://mineru.net")throw new IOException("解析服务地址错误。");req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);}
            try{
                using(var res=await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,limit.Token).ConfigureAwait(false)){
                    int code=(int)res.StatusCode;
                    if(api&&(code==401||code==403))throw new IOException("MinerU Token 无效或已过期，请重新配置。");
                    if(code==429)throw new IOException("MinerU 请求过多或额度不足，请稍后再试。");
                    if(code>=500)throw new HttpRequestException();
                    if(!res.IsSuccessStatusCode)throw new IOException("MinerU 请求失败（HTTP "+code+"），请检查服务或重新申请上传地址。");
                    if(method==HttpMethod.Put)return null;
                    int max=api?2*MB:256*MB;
                    if(res.Content.Headers.ContentLength>max)throw new IOException("MinerU 结果过大，请减少页数。");
                    using(var input=await res.Content.ReadAsStreamAsync().ConfigureAwait(false))using(limit.Token.Register(input.Dispose))using(var output=new MemoryStream()){
                        byte[] chunk=new byte[65536];int n;
                        while((n=await input.ReadAsync(chunk,0,chunk.Length,limit.Token).ConfigureAwait(false))>0){
                            if(output.Length+n>max)throw new IOException("MinerU 结果过大，请减少页数。");output.Write(chunk,0,n);
                        }
                        limit.Token.ThrowIfCancellationRequested();return output.ToArray();
                    }
                }
            }catch(OperationCanceledException){token.ThrowIfCancellationRequested();throw new IOException("MinerU 请求超时，请稍后重试。");}
            catch(ObjectDisposedException){token.ThrowIfCancellationRequested();throw new IOException("MinerU 连接中断。");}
        }
    }
    async Task<byte[]> Fetch(Uri uri,bool api,CancellationToken ct){
        for(int retry=0;;retry++){
            if(retry>0)await Task.Delay(1000*retry,ct).ConfigureAwait(false);
            try{return await Send(HttpMethod.Get,uri,null,api,ct).ConfigureAwait(false);}
            catch(HttpRequestException){if(retry==2)throw;}
        }
    }
    static Map Data(byte[] reply){
        var response=new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(reply)) as Map;
        string code=MinerLayout.Str(response,"code");
        if(code=="A0202"||code=="A0211")throw new IOException("MinerU Token 无效或已过期，请重新配置。");
        if(code=="-60018")throw new IOException("MinerU 当日任务数已达上限，建议改用本地解析。");
        if(code=="-60005"||code=="-60006")throw new IOException("MinerU 文件或页数超限，请分批选择页面。");
        if(code!="0"||!response.ContainsKey("data")||!(response["data"] is Map))throw new IOException("MinerU 未接受请求，请检查 Token、额度和文件限制。"+(Regex.IsMatch(code,@"^-?[A-Z]?\d{1,8}$")?" 错误码："+code:""));
        return (Map)response["data"];
    }
    async Task<Map> Apply(string model,CancellationToken ct){
        var payload=new {files=new[]{new {name="pages.pdf",is_ocr=true}},model_version=model,enable_formula=formulas,enable_table=tables};
        var body=new StringContent(new JavaScriptSerializer().Serialize(payload),Encoding.UTF8,"application/json");
        return Data(await Send(HttpMethod.Post,new Uri(Api+"file-urls/batch"),body,true,ct).ConfigureAwait(false));
    }
    internal async Task Verify(string model,CancellationToken ct){
        var data=await Apply(model,ct).ConfigureAwait(false);
        var urls=MinerLayout.Arr(data,"file_urls");
        if(urls.Length!=1||MinerLayout.Str(data,"batch_id")=="")throw new IOException("MinerU 未提供有效的上传地址。");
        await VerifiedSigned(urls[0] as string,ct).ConfigureAwait(false);
    }
    internal async Task<byte[]> Parse(byte[] pdf,string model,Action<string> progress,CancellationToken ct){
        progress("MinerU · 申请上传地址");var data=await Apply(model,ct).ConfigureAwait(false);
        var id=MinerLayout.Str(data,"batch_id");var urls=MinerLayout.Arr(data,"file_urls");
        if(urls.Length!=1||!Regex.IsMatch(id,@"^[a-zA-Z0-9_-]{1,128}$"))throw new IOException("MinerU 未返回有效的任务编号。");
        var uploadUrl=await VerifiedSigned(urls[0] as string,ct).ConfigureAwait(false);
        await Send(HttpMethod.Put,uploadUrl,new Upload(pdf,progress,ct),false,ct).ConfigureAwait(false);
        var query=new Uri(Api+"extract-results/batch/"+id);
        progress("MinerU · 正在排队");
        for(int i=0;i<300;i++){
            ct.ThrowIfCancellationRequested();if(i>0)await Task.Delay(3000,ct).ConfigureAwait(false);
            var task=MinerLayout.Arr(Data(await Fetch(query,true,ct).ConfigureAwait(false)),"extract_result").FirstOrDefault() as Map;
            string state=MinerLayout.Str(task,"state");
            if(state=="failed")throw new IOException("MinerU 解析失败，请减少页数或检查账户额度。");
            if(state=="done"){
                progress("MinerU · 正在下载版面结果");
                var downloadUrl=await VerifiedSigned(MinerLayout.Str(task,"full_zip_url"),ct).ConfigureAwait(false);
                return await Fetch(downloadUrl,false,ct).ConfigureAwait(false);
            }
            var info=task!=null&&task.ContainsKey("extract_progress")?task["extract_progress"] as Map:null;
            progress(state=="running"?"MinerU · 解析中"+(info==null?"":"  "+MinerLayout.Int(info,"extracted_pages")+" / "+MinerLayout.Int(info,"total_pages")):state=="converting"?"MinerU · 生成结果":"MinerU · 排队中");
        }
        throw new IOException("等待 MinerU 结果超时，云端任务可能仍在运行。");
    }
}
}
