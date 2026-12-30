using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Linq;
namespace Yichuang {
public sealed partial class Engine {
    internal static async Task CheckWebQueues(){
        var token=CancellationToken.None;
        var local=new Lane(false);var cloud=new Lane(true);
        var gate=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var order=new List<string>();
        int started=0;
        var pages=Enumerable.Range(0,7).Select(i=>cloud.Schedule(3,()=>{
            if(Interlocked.Increment(ref started)==4)ready.TrySetResult(true);
            return gate.Task;
        },token)).ToArray();
        if(await Task.WhenAny(ready.Task,Task.Delay(3000))!=ready.Task)throw new Exception("cloud concurrency");
        var manual=cloud.Schedule(0,()=>Task.FromResult("manual"),token);
        if(await Task.WhenAny(manual,Task.Delay(2000))!=manual||started!=4)throw new Exception("cloud slot reservation");
        var busy=local.Schedule(3,()=>gate.Task,token);
        var slow=local.Schedule(4,()=>{order.Add("prefetch");return Task.FromResult("");},token);
        var visible=local.Schedule(3,()=>{order.Add("visible");return Task.FromResult("");},token);
        var quick=local.Schedule(0,()=>{order.Add("quick");return Task.FromResult("");},token);
        using(var stop=new CancellationTokenSource()){
            var old=local.Schedule(3,()=>{order.Add("stale");return Task.FromResult("");},stop.Token);
            stop.Cancel();try{await old;throw new Exception("stale job");}catch(OperationCanceledException){}
        }
        gate.SetResult("ready");await Task.WhenAll(pages);await Task.WhenAll(busy,quick,visible,slow);
        if(string.Join(",",order)!="quick,visible,prefetch")throw new Exception("priority");
        var limit=new System.Net.Http.HttpResponseMessage((System.Net.HttpStatusCode)429);
        limit.Headers.RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
        try{await cloud.Schedule(3,()=>{throw new Throttled(limit);},token);}catch(Throttled){}
        var watch=Stopwatch.StartNew();await cloud.Schedule(3,()=>Task.FromResult("ok"),token);
        if(watch.ElapsedMilliseconds<850)throw new Exception("429 cooldown");
        using(var e=new Engine{AutoStart=false}){
            var wait=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var block=e.localLane.Schedule(3,()=>wait.Task,token);
            const string raw="Cache demo",lang="简体中文";
            e.Remember(CachePrefix(e.Active,false)+e.Options(e.Active,null).Key+"\0"+lang+"\0\0"+raw,"缓存");
            var hit=e.Translate(raw,lang,3,token);
            if(await Task.WhenAny(hit,Task.Delay(500))!=hit||await hit!="缓存")throw new Exception("queued cache hit");
            wait.SetResult("");await block;
        }
    }
}
public static class Tests {
    // Opt-in HTTPS smoke test. Deliberately bypass saved profiles and credentials.
    public static void CheckSiliconFlow(){
        using(var engine=new Engine()){
            try{engine.Discover(new ModelProfile{Endpoint=ModelProfile.SiliconFlow}).GetAwaiter().GetResult();}
            catch(IOException ex){if(!ex.Message.StartsWith("API 401"))throw;}
            File.WriteAllText("silicon-check.txt","SiliconFlow model discovery HTTPS reached the API without credentials. TLS="+System.Net.ServicePointManager.SecurityProtocol);
        }
    }

    static void Check(bool b,string hint){if(!b)throw new Exception(hint);}
    internal static byte[] OcrSample(string text,int width,int height,int size,string fontName="Microsoft YaHei UI"){
        using(var bitmap=new Bitmap(width,height))using(var g=Graphics.FromImage(bitmap))
        using(var font=new Font(fontName,size,GraphicsUnit.Pixel))using(var stream=new MemoryStream()){
            g.Clear(Color.White);g.DrawString(text,font,Brushes.Black,4,5);
            bitmap.Save(stream,ImageFormat.Png);return stream.ToArray();
        }
    }
    internal static async Task CheckScreenshotOcr(){
        const string ja="吾輩は猫である。名前はまだ無い。";
        Check(Engine.Direction(ja,"自动互译")=="简体中文"&&Engine.Direction(ja,"英语")=="英语","Japanese direction");
        Check(Engine.Direction("設定ﾒﾆｭｰ","自动互译")=="简体中文","Japanese half-width kana");
        Check(Vision.EnhanceScreenshot(OcrSample("",180,80,28))==null,"blank enhancement");
        using(var raw=new Bitmap(320,60))using(var g=Graphics.FromImage(raw))using(var bytes=new MemoryStream()){
            g.Clear(Color.FromArgb(36,36,36));using(var brush=new SolidBrush(Color.FromArgb(80,80,80)))g.FillRectangle(brush,130,15,40,25);
            raw.Save(bytes,ImageFormat.Png);
            using(var enhanced=new MemoryStream(Vision.EnhanceScreenshot(bytes.ToArray())))using(var img=new Bitmap(enhanced))
                Check(img.Width==640&&img.GetPixel(10,10).R>235&&img.GetPixel(300,55).R<20,"low contrast dark screenshot");
        }
        var original=Vision.Language;
        try{
            Vision.Language="auto";
            var title=OcrSample("更新方式",190,58,30);
            var mixed=OcrSample("API Key 复制链接",355,64,30);
            string text=await Vision.Image(title,true);
            Check(text=="更新方式"&&Engine.Direction(text,"自动互译")=="英语","Chinese screenshot: "+text);
            string bilingual=await Vision.Image(mixed,true);
            Check(bilingual.Contains("API Key")&&bilingual.Contains("复制链接"),"bilingual OCR: "+bilingual);
            Check(await Vision.Image(OcrSample("翻译",64,32,16),true)=="翻译","small label");
            Check(string.IsNullOrWhiteSpace(await Vision.Image(OcrSample("",180,80,28),true)),"blank image");
            string japanese=await Vision.Image(OcrSample(ja,710,80,34),true);
            Check(japanese==ja,"Japanese screenshot: "+japanese);
            var samples=new[]{OcrSample("Привет, мир!",300,65,30),OcrSample("안녕하세요",240,65,30,"Malgun Gothic"),OcrSample("The clouds are clearing.",445,65,30)};
            string[] langs={"eslav","korean","universal"},words={"Привет","안녕하세요","clouds are clearing"};
            for(int i=0;i<langs.Length;i++){
                string auto=await Vision.Image(samples[i],true);
                Check(auto.Contains(words[i])&&Vision.Language=="auto","auto "+langs[i]+": "+auto);
            }
            for(int i=0;i<langs.Length;i++){
                Vision.Language=langs[i];string manual=await Vision.Image(samples[i]);
                Check(manual.Contains(words[i])&&Vision.Language==langs[i],"manual "+langs[i]+": "+manual);
            }
            Vision.Language="auto";
            using(var image=new Bitmap(560,200))using(var g=Graphics.FromImage(image))using(var output=new MemoryStream())
            using(var font=new Font("Malgun Gothic",30,GraphicsUnit.Pixel)){
                g.Clear(Color.FromArgb(22,28,32));
                g.DrawString("The clouds are clearing.",font,Brushes.White,8,6);
                g.DrawString("안녕하세요",font,Brushes.White,8,70);
                g.DrawString("Привет, мир!",font,Brushes.White,8,135);
                image.Save(output,ImageFormat.Png);
                string rows=await Vision.Image(output.ToArray(),true);
                Check(rows.Contains("clouds")&&rows.Contains("안녕하세요")&&rows.Contains("Привет"),"dark mixed OCR: "+rows);
            }
            var cancelled=new CancellationToken(true);
            try{await LocalOcr.Read(title,"auto",false,false,cancelled);Check(false,"cancelled OCR started");}catch(OperationCanceledException){}
            LocalOcr.Release(true);
            Check(LocalOcr.Loaded==0,"OCR session release");
            Check(await Vision.Image(title)=="更新方式","OCR reload after release");
        }finally{Vision.Language=original;}
    }
    static async Task CheckStalledServer(List<string> lines){
        var server=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        server.Start();
        try{using(var engine=new Engine(((System.Net.IPEndPoint)server.LocalEndpoint).Port)){
            var watch=Stopwatch.StartNew();
            var pending=engine.Ready(CancellationToken.None);
            using(var cancel=new CancellationTokenSource(60)){
                try{await engine.Ready(cancel.Token);throw new Exception("canceled wait succeeded");}
                catch(OperationCanceledException){}
            }
            try{await pending;throw new Exception("stalled server accepted");}
            catch(IOException ex){Check(ex.Message.Contains("没有响应"),ex.Message);}
            Check(watch.ElapsedMilliseconds<3500&&server.Server.IsBound,"stalled service timeout");
            lines.Add("unresponsive external service + concurrent cancellation: "+watch.ElapsedMilliseconds+" ms");
        }}finally{server.Stop();}
    }
    // Run a disposable loopback service in the test executable. Never stop a real FLM instance.
    public static void LocalFixture(int port){
        var server=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,port);
        server.Start();var timeout=Stopwatch.StartNew();
        try{while(timeout.Elapsed.TotalSeconds<45){
            if(!server.Pending()){Thread.Sleep(10);continue;}
            using(var socket=server.AcceptTcpClient())try{
                socket.ReceiveTimeout=2000;
                using(var stream=socket.GetStream())using(var reader=new StreamReader(stream,System.Text.Encoding.ASCII,false)){
                    string request=reader.ReadLine();if(request==null)continue;
                    int length=0;string header;
                    while(!string.IsNullOrEmpty(header=reader.ReadLine()))if(header.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))length=int.Parse(header.Substring(15));
                    if(length>0){var body=new char[length];reader.ReadBlock(body,0,length);}
                    bool translate=request.StartsWith("POST");if(translate)Thread.Sleep(200);
                    string json=translate?@"{""choices"":[{""message"":{""content"":""hello""},""finish_reason"":""stop""}]}":"{\"model\":\""+Engine.Model+"\"}";
                    var data=System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: "+json.Length+"\r\n\r\n"+json);
                    stream.Write(data,0,data.Length);
                }
            }catch(IOException){}
        }}finally{server.Stop();}
    }
    public static async Task IdleTest(){
        var probe=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);probe.Start();
        int port=((System.Net.IPEndPoint)probe.LocalEndpoint).Port;probe.Stop();
        string prior=Environment.GetEnvironmentVariable("YICHUANG_FLM");
        Environment.SetEnvironmentVariable("YICHUANG_FLM",typeof(Tests).Assembly.Location);
        var ct=CancellationToken.None;var delay=TimeSpan.FromMilliseconds(70);
        try{using(var local=new Engine(port){AutoStart=false}){
            try{await local.Ready(ct);throw new Exception("unexpected autostart");}catch(IOException){}
            var launch=local.Ready(ct,true);Check(!local.StopLocal(null),"stop during startup");await launch;
            Check(local.ModelState==Engine.LocalState.Running&&!local.StopLocal(TimeSpan.FromMinutes(15)),"idle delay");
            using(var external=new Engine(port){AutoStart=false}){
                await external.Ready(ct);Check(external.ModelState==Engine.LocalState.External&&!external.StopLocal(null)&&!external.StopLocal(TimeSpan.FromTicks(1)),"external ownership");
            }
            var job=local.Translate("hello world","简体中文",1,ct);await Task.Delay(95);
            Check(!local.StopLocal(delay)&&!local.StopLocal(null),"busy protection");Check(await job=="hello","fixture response");
            Check(!local.StopLocal(delay),"timer reset");await Task.Delay(110);
            Check(!local.StopLocal(TimeSpan.Zero)&&local.StopLocal(delay),"idle stop");
            await Task.Delay(100);Check(await local.Health()==null,"worker still listening");
            local.AutoStart=true;Check(await local.Translate("new local request","简体中文",1,ct)=="hello","automatic restart");
            Check(local.StopLocal(null)&&local.ModelState==Engine.LocalState.Stopped,"manual stop");
            Check(await local.Translate("new local request","简体中文",1,ct)=="hello"&&local.ModelState==Engine.LocalState.Stopped,"cache restart");
            File.WriteAllText("idle-test.txt","Manual start, protected startup and in-flight requests, external ownership, timer reset, disabled idle, idle stop, automatic restart, manual stop and cached result OK");
        }}finally{Environment.SetEnvironmentVariable("YICHUANG_FLM",prior);}
    }
    public static async Task Cold(){
        using(var engine=new Engine(52636)){
            var watch=Stopwatch.StartNew();var ready=engine.Ready(CancellationToken.None);
            var greeting=engine.Translate("你好","自动互译",2,CancellationToken.None);
            await ready;long loaded=watch.ElapsedMilliseconds;
            var result=await greeting;Check(result.ToLowerInvariant().Contains("hello"),result);
            File.WriteAllText("cold-test.txt","cold ready="+loaded+" ms; greeting="+watch.ElapsedMilliseconds+" ms; "+result);
        }
    }
    public static async Task Run(string path){
        var lines=new List<string>();
        try{using(var e=new Engine{AutoStart=false}){
            await CheckStalledServer(lines);
            var ct=CancellationToken.None;
            Check(Engine.Direction("Hi there!","自动互译")=="简体中文"&&Engine.Direction("你好，世界","自动互译")=="英语","direction");
            var longText=new string('A',849)+"🌎"+new string('中',1500);Check(string.Concat(Engine.Split(longText,850))==longText,"split");
            lines.Add("direction + chunking OK");
            await CheckScreenshotOcr();
            Vision.Language="auto";
            using(var bmp=new Bitmap(980,145))using(var g=Graphics.FromImage(bmp))using(var stream=new MemoryStream()){
                g.Clear(Color.White);g.DrawString("Local translation",new Font("Arial",52,GraphicsUnit.Pixel),Brushes.Black,20,10);bmp.Save(stream,ImageFormat.Png);
                var ocr=await Vision.Image(stream.ToArray());lines.Add("OCR: "+ocr);Check(ocr.ToLowerInvariant().Contains("translation"),"OCR");
            }
            lines.Add("model: "+await e.Health());
            foreach(string source in new[]{"康慧是谁","康慧是谁？","你是谁"}){
                var question=await e.Translate(source,"自动互译",2,ct);
                lines.Add(source+" -> "+question);
                Check(question.IndexOf("who",StringComparison.OrdinalIgnoreCase)>=0&&question.Contains("?"),"question translation: "+question);
            }
            for(int i=0;i<2;i++){
                e.Clear();var events=new List<string>();
                var lookup=await e.Translate("sab","自动互译",2,ct,t=>events.Add(t));
                Check(lookup.Length<=16&&events.Count==1&&events[0]==lookup,"unexpected short translation: "+lookup);
                lines.Add("Short lookup sab -> "+lookup);
            }
            var watch=Stopwatch.StartNew();long first=-1;
            var result=await e.Translate("The clouds are clearing.","自动互译",2,ct,t=>{if(first<0)first=watch.ElapsedMilliseconds;});
            lines.Add(result+" first="+first+" ms total="+watch.ElapsedMilliseconds+" ms");Check(first>=0&&result!="The clouds are clearing.","stream");
            watch.Restart();Check(await e.Translate("The clouds are clearing.","自动互译",2,ct)==result,"cache");lines.Add("cache="+watch.ElapsedMilliseconds+" ms");
            string english=await e.Translate("请把原图发给我。","自动互译",2,ct);lines.Add(english);Check(System.Text.RegularExpressions.Regex.IsMatch(english,"[a-zA-Z]"),"English");
            string foxes=File.ReadAllText(@"..\tests\foxes.txt").Trim().Replace("\n","\r\n\r\n  ");
            watch.Restart();string story=await e.Translate(foxes,"自动互译",0,ct);
            lines.Add("Story "+watch.ElapsedMilliseconds+" ms: "+story);File.WriteAllText("story.txt",story);
            Check(story.Split('\n').Length==11&&story.Contains("狐狸")&&story.Contains("池")&&story.Contains("\r\n\r\n  "),"paragraph grouping");
            watch.Restart();var polished=await e.Polish(foxes,story,"自动互译","自然流畅",ct);
            lines.Add("Polish "+watch.ElapsedMilliseconds+" ms: "+polished);File.WriteAllText("polished.txt",polished);
            Check(polished.Split('\n').Length==11&&polished.Contains("狐狸"),"polish");
            var docs=new Documents(e,"简体中文",true,x=>{},ct);
            string srt=await docs.Lines("1\r\n00:00:02,000 --> 00:00:03,100\r\nThe clouds are clearing.\r\n\r\n",".srt");
            Check(srt.Contains(result)&&srt.Contains("00:00:02,000 --> 00:00:03,100"),"srt");lines.Add("subtitle OK");
            var md=await docs.Lines("# The clouds are clearing.\n```js\nlet x = 2;\n```",".md");Check(md.Contains(result)&&md.Contains("```js\nlet x = 2;\n```"),"markdown");lines.Add("markdown OK");
            string sampleMd="---\ntitle: Example\n---\n# Release notes\n\nThe API returns **three results** when you call `load_items()`.\n\nSee [the guide](docs/guide(v2).md) for details.\n\n| Item | Value |\n| :--- | ---: |\n| Error rate | 12.5% |\n\nIn 2024, the error rate dropped from 12.5% to 9.3%.\n\nThe result is $x^2 + y^2$.\n\n```python\nprint('Hello')\n```\n";
            var mdOnly=new Documents(e,"简体中文",false,x=>{},ct);
            string rendered=await mdOnly.Lines(sampleMd,".md");
            File.WriteAllText("markdown-preview.md",rendered);
            foreach(string item in new[]{"title: Example","`load_items()`","(docs/guide(v2).md)","| :--- | ---: |","12.5%","9.3%","$x^2 + y^2$","print('Hello')"})Check(rendered.Contains(item),"Markdown lost "+item);
            Check(!rendered.Contains("⟦")&&!rendered.Contains("打电话")&&!rendered.Contains("仅供衔接")&&rendered.Contains("调用")&&rendered.Contains("2024")&&rendered.Contains("**")&&rendered.Contains("率"),"Markdown failed: "+rendered);
            lines.Add("Technical Markdown, code, links, formulas, table and figures OK. "+mdOnly.MarkdownNotice);
            Bridge.Listen(e,()=>{});var reply=Bridge.Send("{\"text\":\"The clouds are clearing.\",\"target\":\"简体中文\"}");Check(reply.Contains(result),reply);lines.Add("native pipe OK");
            foreach(string ext in new[]{"docx","epub","pdf"}){
                if(!File.Exists("sample."+ext))continue;
                if(ext=="pdf"){
                    docs.Paper.Format=7;
                    var scan=await PaperPage.Read(Path.GetFullPath("sample.pdf"),new PaperSettings{Scan=true},x=>{},ct);
                    Check(scan.Any(p=>p.Ocr&&p.Glyphs.Any(g=>g.Text.Contains("clouds"))),"forced OCR PDF");
                    lines.Add("scanned PDF OCR OK");
                }
                var dest=Path.GetFullPath(Guid.NewGuid().ToString()+"."+(ext=="pdf"?"txt":ext));
                await docs.Run(Path.GetFullPath("sample."+ext),dest);
                if(ext=="pdf"){string pdf=File.ReadAllText(dest);lines.Add(pdf);Check(pdf.Contains("clouds")&&pdf.Contains("云"),"pdf");}
                else using(var zip=System.IO.Compression.ZipFile.OpenRead(dest))using(var rd=new StreamReader(zip.GetEntry(ext=="docx"?"word/document.xml":"content/chapter.xhtml").Open())){
                    var xml=rd.ReadToEnd();Check(xml.Contains(result)&&xml.Contains("The clouds"),ext);
                }
                lines.Add(ext+" OK");File.Delete(dest);
            }
            var cancelled=new CancellationTokenSource();cancelled.Cancel();
            try{await e.Translate("Never translate me.","简体中文",3,cancelled.Token);throw new Exception("cancel");}catch(OperationCanceledException){lines.Add("cancel OK");}
            string dir=Path.GetFullPath(Guid.NewGuid().ToString());Directory.CreateDirectory(dir);
            string file=Path.Combine(dir,"input.txt"),output=Path.Combine(dir,"output.txt");
            File.WriteAllText(file,"The clouds are clearing.\nThe clouds are clearing.");
            var stop=new CancellationTokenSource();
            int count=0;var partial=new Documents(e,"简体中文",false,x=>{if(++count==2)stop.Cancel();},stop.Token){RecoveryDirectory=dir};
            try{await partial.Run(file,output,true);throw new Exception("Interrupt failed");}catch(OperationCanceledException){}
            Check(!File.Exists(output)&&Directory.GetFiles(dir,"*.resume").Length==1,"partial saved");
            var resume=new Documents(e,"简体中文",false,x=>{},ct){RecoveryDirectory=dir};
            await resume.Run(file,output,true);Check(File.ReadAllText(output)==result+"\n"+result&&Directory.GetFiles(dir,"*.resume").Length==0,"resume");
            File.Delete(file);File.Delete(output);Directory.Delete(dir);lines.Add("resume OK");
            lines.Add("PASS");
        }}catch(Exception ex){lines.Add(ex.ToString());Environment.ExitCode=1;}
        File.WriteAllLines(path,lines);
    }
}
}



namespace Yichuang {
public partial class Desktop {
    static bool selectionProbe,mailProbe;
    static bool SampleForeground(){
        try{using(var p=Process.GetProcessById(Pid(GetForegroundWindow())))return mailProbe?p.ProcessName=="msedge"&&p.MainWindowTitle.Contains("Yichuang Mail Fixture"):p.ProcessName=="wps"&&p.MainWindowTitle=="sample.pdf - WPS Office";}catch{return false;}
    }
    public void ProbeSample(bool mail=false){
        mailProbe=mail;
        selectionProbe=true;engine.AutoStart=false;w.Opacity=0;w.ShowActivated=false;w.ShowInTaskbar=false;
        w.Loaded+=async(o,a)=>{
            SelectionTrace("start");
            selectionMenu=new System.Windows.Forms.ToolStripMenuItem();selectionTimer.Tick+=SelectionTick;
            ConfigureSelection(true,true);await Task.Delay(mail?240000:120000);Quit();
        };Run();
    }
    public static void SelectionFixture(){
        var field=new TextBox{Text="The clouds are clearing.",FontSize=20,IsReadOnly=true,Width=450,Height=60};
        var panel=new StackPanel();panel.Children.Add(field);panel.Children.Add(new PasswordBox());
        var demo=new System.Windows.Window{Title="Yichuang selection fixture",Content=panel,ShowInTaskbar=false,Width=490,Height=150,Left=60,Top=60,Opacity=0.01};
        demo.Loaded+=async(o,a)=>{field.Focus();field.SelectAll();File.WriteAllText("fixture-"+Process.GetCurrentProcess().Id+".txt",new WindowInteropHelper(demo).Handle.ToString());await Task.Delay(15000);demo.Close();};
        new System.Windows.Application().Run(demo);
    }
    static void SaveSelectionPreview(System.Windows.FrameworkElement view,string path){
        view.UpdateLayout();
        // Include the floating card's outer margin and shadow in off-screen previews.
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth+view.Margin.Left+view.Margin.Right),(int)Math.Ceiling(view.ActualHeight+view.Margin.Top+view.Margin.Bottom),96,96,System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(view);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using(var file=File.Create(path))png.Save(file);
    }
    // Use the test browser's own keyboard so no input goes to the user's foreground app.
    public void TestCopy(string marker){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;
        w.Loaded+=async(o,a)=>{
            var report=new List<string>();
            try{
                var fixture=Process.GetProcessesByName("msedge").First(x=>x.MainWindowTitle.Contains(marker));
                var origin=fixture.MainWindowHandle;int pid=fixture.Id;
                var pending=ShowSelection("",new Point(330,220),origin,()=>CopyText(pid,()=>!fixture.HasExited,()=>File.WriteAllText(marker+".ready","copy")));
                var button=(Button)selectionWindow.Content;
                SaveSelectionPreview(button,"copy-confirm.png");
                button.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                await pending;
                if(temporary==null||!temporary.Copy.IsEnabled||temporary.Original.Text.Trim()!="The clouds are clearing."||!temporary.Body.Text.Contains("云")){
                    var row=((Border)selectionWindow.Content).Child as DockPanel;
                    throw new Exception(row==null?"Missing result":((TextBlock)row.Children[1]).Text);
                }
                report.Add("Edge iframe, clipboard copy, desktop popup and local translation OK");
            }catch(Exception ex){Environment.ExitCode=1;report.Add(ex.ToString());}
            finally{File.WriteAllLines(marker+".txt",report);Quit();}
        };Run();
    }
    static async Task CheckWebRoutes(ModelProfile model,ModelProfile cloud){
        using(var service=new Engine{AutoStart=false}){
            service.PublishWebModels(new[]{ModelProfile.Builtin,model,cloud});
            service.Preferred=model;service.Consent=(m,feature)=>false;
            Bridge.Listen(service,()=>{},claim:(time,editing)=>time==1234&&editing);
            var json=new System.Web.Script.Serialization.JavaScriptSerializer();
            Func<object,Task<string>> send=q=>Task.Run(()=>Bridge.Send(json.Serialize(q)));
            string status=await send(new {action="status"});
            if(await send(new {action="claimGesture",released=1234L,editing=true})!="{\"web\":true}"||
               await send(new {action="claimGesture",released=1234L})!="{\"web\":false}")throw new Exception("gesture protocol");
            if(!status.Contains(model.Id)||!status.Contains(cloud.Id)||status.Contains(model.Secret)||status.Contains(model.Endpoint)||status.Contains("test-only-placeholder"))throw new Exception("unsafe web metadata");
            const string source="The clouds are clearing.",lang="简体中文";
            if(!(await send(new {action="inputRead",session=Guid.NewGuid().ToString(),text="example"})).Contains("朗读设置"))throw new Exception("unexpected inputRead route");
            var draft=await send(new {action="input",profile=model.Id,webProfile=model.Id,text="@Alice The clouds are clearing. https://example.org 🦊 `abc`",target="自动互译",style="自然流畅"});
            if(!status.Contains("inputVersion")||!draft.Contains("@Alice 云层正在散去。 https://example.org 🦊 `abc`")||!draft.Contains("简体中文"))throw new Exception("input tokens: "+draft);
            if(Engine.InputDirection(new string('汉',16000),"自动互译")!="英语")throw new Exception("input length");
            if(Engine.InputDirection("你好 @a_long_username https://example.org","自动互译")!="英语")throw new Exception("input auto direction");
            if(!(await send(new {action="input",profile=cloud.Id,webProfile=cloud.Id,localOnly=true,text=source,target=lang})).Contains("仅允许本地"))throw new Exception("input local restriction");
            string permission=null;service.Consent=(m,feature)=>{permission=feature;return false;};
            if(!(await send(new {action="input",profile=cloud.Id,webProfile=cloud.Id,text=source,target=lang})).Contains("未允许网页")||permission!="网页输入翻译")throw new Exception("missing independent input permission");
            if(!status.Contains("sitePolicy")||!(await send(new {action="quick",webProfile=cloud.Id,profile=cloud.Id,localOnly=true,text=source,target=lang})).Contains("仅允许本地"))throw new Exception("site cloud restriction");
            service.Preferred=cloud;
            if(!(await send(new {action="refine",webProfile=model.Id,profile=model.Id,localOnly=true,text=source,target=lang})).Contains("仅允许本地"))throw new Exception("site refine restriction");
            service.Preferred=model;
            if(await service.Translate(source,lang,0,CancellationToken.None,profile:model,scoped:true)!="云层正在散去。"||service.Active!=ModelProfile.Builtin)throw new Exception("independent scene model");
            var request=new {action="page",profile=model.Id,webProfile=model.Id,text=source,target=lang};
            if(!(await send(request)).Contains("云层正在散去。")||service.Active!=ModelProfile.Builtin)throw new Exception("independent page model");
            var batch=await send(new {action="page",profile=model.Id,webProfile=model.Id,lines=new[]{source,"Second line."},target=lang});
            if(!batch.Contains("云层正在散去。")||!batch.Contains("第二行"))throw new Exception("independent web batch: "+batch);
            if(!(await send(new {action="quick",webProfile=cloud.Id,profile=cloud.Id,text=source,target=lang})).Contains("未允许网页"))throw new Exception("cloud consent");
            if(!(await send(new {action="page",profile=model.Id,text=source,target=lang})).Contains("模型已更改"))throw new Exception("stale desktop route");
            service.PublishWebModels(new[]{ModelProfile.Builtin});
            if(!(await send(request)).Contains("网页模型已移除"))throw new Exception("deleted profile fallback");
        }
    }
    public void TestModels(int port){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;
        w.Loaded+=async(o,a)=>{
            var report=new List<string>();
            try{
                if(Documents.CleanupJournal("test",x=>{throw new IOException();})==null||Documents.CleanupJournal("test",x=>{throw new UnauthorizedAccessException();})==null||Documents.CleanupJournal("test",x=>{})!=null)throw new Exception("post-commit cleanup");
                report.Add("Committed exports survive locked or inaccessible recovery journals OK");
                await MarkdownTests.Run();report.Add("Translation quality, Markdown syntax, bilingual tables, fallback, privacy and cancellation OK");
                await Engine.CheckWebQueues();report.Add("Web queue concurrency, priority, cancellation, 429 cooldown and cache bypass OK");
                string sample="The clouds are clearing.",lang="简体中文",secret="test-only-placeholder";
                var ct=CancellationToken.None;
                using(var local=new Engine(port){AutoStart=false}){
                    var updates=new List<string>();
                    string question=await local.Translate("你是谁","自动互译",2,ct,t=>updates.Add(t));
                    if(question!="Who are you?"||updates.Count!=1||updates[0]!=question)throw new Exception("local retry lost result");
                    if(await local.Translate("你是谁","自动互译",2,ct)!=question)throw new Exception("retry cache");
                    string empty;
                    updates.Clear();
                    var translated=await local.Translate("康慧是谁","自动互译",2,ct,t=>updates.Add(t));
                    if(translated!="Who is Kang Hui?"||updates.Count!=1||updates[0]!=translated||!local.CachedLine("康慧是谁","英语",out empty)||empty!=translated)throw new Exception("wrong language leaked or cached");
                    updates.Clear();
                    try{await local.Translate("李明是谁？","英语",2,ct,t=>updates.Add(t));throw new Exception("answer accepted as a question");}
                    catch(Engine.IncompleteLocalTranslation){if(updates.Count!=0||local.CachedLine("李明是谁？","英语",out empty))throw new Exception("answer leaked or cached");}
                    const string narrator="吾輩はここで始めて人間というものを見た。",person="第一人称单数";
                    if(!Engine.Payload(ModelProfile.Builtin,narrator,lang,"",false).Contains(person)||
                       !Engine.Payload(ModelProfile.Builtin,"吾輩は猫である。",lang,"",false).Contains(person)||
                       Engine.Payload(ModelProfile.Builtin,"吾輩當自強",lang,"",false).Contains(person)||
                       Engine.Payload(ModelProfile.Builtin,"吾輩たちは帰る。",lang,"",false).Contains(person)||
                       Engine.Payload(ModelProfile.Builtin,narrator,lang,"吾輩=本大爷",false).Contains(person)||
                       Engine.Payload(ModelProfile.Builtin,narrator,"英语","",false).Contains(person)||
                       Engine.Payload(new ModelProfile(),narrator,lang,"",false).Contains(person))throw new Exception("Japanese self-reference boundaries");
                    if(Engine.MissedQuestion("康慧是谁","Who is 康慧?")||!Engine.MissedQuestion("康慧是谁","Who is Kang Hui? He is a student.")||Engine.Payload(ModelProfile.Builtin,"我不知道他是谁","英语","",false).Contains("不要回答问题"))throw new Exception("question boundaries");
                    report.Add("Wrong-language answer retried, English answer rejected, no partial or cached failures OK");
                    try{await local.Translate("仍为空","自动互译",2,ct);throw new Exception("empty accepted");}
                    catch(IOException){if(local.CachedLine("仍为空","自动互译",out empty))throw new Exception("cached empty");}
                    try{await local.Translate("异常符号","自动互译",2,ct);throw new Exception("repeated brackets accepted");}
                    catch(IOException){if(local.CachedLine("异常符号","自动互译",out empty))throw new Exception("cached broken output");}
                    if(await local.Translate("恢复正常","自动互译",2,ct)!="Recovered")throw new Exception("retry did not recover");
                    if(Engine.Abnormal("x = ((((((((((((a))))))))))))","x = ((((((((((((a))))))))))))")||Engine.Abnormal("Y","y")||!Engine.Abnormal("今天我站在这里，首先要感谢大家","y")||!Engine.Abnormal("hello",string.Concat(Enumerable.Repeat("Hello ",8))))throw new Exception("quality check");
                    if(await local.Translate("你好吗","自动互译",2,ct)!="How are you?")throw new Exception("final message missed");
                    if(await local.Translate("请确认地址","自动互译",2,ct)!="Please confirm the address.")throw new Exception("truncation retry");
                    using(var cancel=new CancellationTokenSource()){
                        try{await local.Translate("取消重试","自动互译",2,cancel.Token,null,phase=>{if(phase.Contains("重试"))cancel.Cancel();});throw new Exception("ignored cancel");}
                        catch(OperationCanceledException){}
                    }
                    report.Add("Local empty response, final message, truncation, one retry, cancellation and cache OK");
                }
                var root="http://127.0.0.1:"+port+"/";
                var ollama=new ModelProfile{Name="Demo",Model="demo",Endpoint=root+"v1/",Runtime="Ollama",AutoLoad=false};
                var studio=new ModelProfile{Name="Studio",Model="studio",Endpoint=root+"studio/v1/",Runtime="LM Studio",IdleMinutes=10};
                var multi=new ModelProfile{Name="Multi",Model="ambiguous",Endpoint=studio.Endpoint,Runtime="LM Studio"};
                using(var service=new Engine()){
                    try{await service.TranslateOnce(ollama,sample,lang,ct,null);throw new Exception("automatic load when disabled");}catch(IOException){}
                    var started=await service.SetRuntime(ollama,true,ct);
                    if(!started.Loaded||!started.Message.Contains("显存"))throw new Exception("ollama memory");
                    var first=new TaskCompletionSource<bool>();var answer=service.TranslateOnce(ollama,sample,lang,ct,x=>first.TrySetResult(true));
                    if(await Task.WhenAny(first.Task,answer)!=first.Task)throw new Exception("ollama stream failed: "+await answer);
                    try{await service.SetRuntime(ollama,false,ct);throw new Exception("released busy model");}catch(IOException){}
                    if(await answer!="云层正在散去。")throw new Exception("ollama translation");
                    ollama.Stream=false;if(await service.TranslateOnce(ollama,sample,lang,ct,null)!="云层正在散去。")throw new Exception("ollama json");
                    if(!(await service.SetRuntime(studio,true,ct)).Loaded||await service.TranslateOnce(studio,sample,lang,ct,null)!="云层正在散去。")throw new Exception("studio load");
                    try{await service.SetRuntime(multi,false,ct);throw new Exception("ambiguous instance");}catch(IOException){}
                    try{await service.SetRuntime(studio,false,ct,"stale");throw new Exception("stale instance");}catch(IOException){}
                    catalog.Profiles.AddRange(new[]{ollama,studio});Page(6);Get<Expander>("RuntimePanel").IsExpanded=true;
                    await Task.Delay(350);w.UpdateLayout();SaveSelectionPreview((System.Windows.FrameworkElement)w.Content,"runtime-panel.png");
                    Get<Expander>("RuntimePanel").IsExpanded=false;catalog.Profiles.Remove(ollama);catalog.Profiles.Remove(studio);
                    if((await service.SetRuntime(studio,false,ct,"studio:1")).Loaded||(await service.SetRuntime(ollama,false,ct)).Loaded)throw new Exception("unload");
                    report.Add("Ollama load / busy / NDJSON / JSON / unload, LM Studio TTL / instance guards / unload OK");
                }
                Page(6);EditModel(null);
                Get<ComboBox>("Provider").SelectedIndex=4;
                if(Draft(true).Managed!="LM Studio"||!Draft(true).Endpoint.Contains(":1234/"))throw new Exception("LM Studio preset");
                EditModel(ollama);var restoredPolicy=Draft(false);
                if(restoredPolicy.Managed!="Ollama"||restoredPolicy.AutoLoad||restoredPolicy.ReleaseOnExit||restoredPolicy.ReleaseOnSwitch)throw new Exception("Runtime policy lost");
                CloseEditor();catalog.Profiles.AddRange(new[]{ollama,studio});
                await engine.SetRuntime(ollama,true,ct);await engine.SetRuntime(studio,true,ct);
                await ReleasePrevious(ollama,ModelProfile.Builtin);await ReleaseAtExit();
                if(!(await engine.ReadRuntime(ollama,ct)).Loaded||!(await engine.ReadRuntime(studio,ct)).Loaded)throw new Exception("unexpected default release");
                ollama.ReleaseOnSwitch=true;studio.ReleaseOnExit=true;
                await ReleasePrevious(ollama,ModelProfile.Builtin);await ReleaseAtExit();
                if((await engine.ReadRuntime(ollama,ct)).Loaded||(await engine.ReadRuntime(studio,ct)).Loaded)throw new Exception("opt-in release");
                catalog.Profiles.Remove(ollama);catalog.Profiles.Remove(studio);RefreshModels();
                report.Add("Local presets, policy preservation, shared defaults, switch and exit release OK");
                EditModel(null);
                if(Get<ComboBox>("ModelId").Text!="deepseek-flash")throw new Exception("missing preset");
                Get<PasswordBox>("ApiKey").Password=secret;
                var deep=Draft(false);string payload=Engine.Payload(deep,sample,lang,"",false);
                if(!payload.Contains("disabled")||payload.Contains(secret)||!payload.Contains("include_usage"))throw new Exception("DeepSeek payload");
                var think=Get<CheckBox>("ThinkApi");var modelBox=Get<ComboBox>("ModelId");var name=Get<TextBox>("ModelName");
                if(think.Visibility!=System.Windows.Visibility.Visible)throw new Exception("missing thinking option");
                think.IsChecked=true;modelBox.Text="other";
                if(think.Visibility!=System.Windows.Visibility.Collapsed||Checked("ThinkApi")||Engine.Payload(Draft(false),sample,lang,"",false).Contains("thinking"))throw new Exception("stale thinking");
                var hunyuan=new ModelProfile{Name="硅基流动",Endpoint=ModelProfile.SiliconFlow,Model="tencent/Hunyuan-MT-7B",Thinking=true};
                hunyuan.SetKey(secret);EditModel(hunyuan);var edited=Draft(false);
                string requestBody=Engine.Payload(edited,sample,lang,"",false);
                if(think.Visibility!=System.Windows.Visibility.Collapsed||edited.Thinking||edited.Name!="Hunyuan-MT-7B"||hunyuan.DisplayName!=edited.Name||edited.Secret!=hunyuan.Secret||!requestBody.Contains(hunyuan.Model)||requestBody.Contains("thinking")||requestBody.Contains("deepseek")||requestBody.Contains("stream_options"))throw new Exception("Hunyuan profile or request mismatch: "+edited.Name);
                w.Height=820;w.UpdateLayout();SaveSelectionPreview((System.Windows.FrameworkElement)w.Content,"hunyuan-editor.png");
                ApplyModelList(new[]{"vendor/other"},modelBox.Text);
                if(modelBox.Text!=hunyuan.Model)throw new Exception("manual ID overwritten");
                modelBox.SelectedIndex=0;
                if(name.Text!="other")throw new Exception("automatic display name: "+name.Text);
                name.Text="我的翻译";modelBox.Text="vendor/custom";
                if(name.Text!="我的翻译")throw new Exception("custom name replaced");
                Get<ComboBox>("Provider").SelectedIndex=2;
                if(think.Visibility!=System.Windows.Visibility.Collapsed||Draft(true).Secret.Length!=0)throw new Exception("provider isolation");
                EditModel(null);Get<PasswordBox>("ApiKey").Password=secret;
                report.Add("SiliconFlow Hunyuan request, hidden options, key retention, manual ID and custom names OK");
                Get<ComboBox>("Provider").SelectedIndex=1;
                if(Get<PasswordBox>("ApiKey").Password!="")throw new Exception("key retained across providers");
                Get<TextBox>("ModelName").Text="示例模型";Get<TextBox>("ApiUrl").Text="http://127.0.0.1:"+port+"/v1/chat/completions";
                Get<ComboBox>("ModelId").Text="sample";Get<PasswordBox>("ApiKey").Password=secret;
                Get<TextBox>("InputPrice").Text="2";Get<TextBox>("OutputPrice").Text="3";
                ProbeEditor(true);modelBox.Text="manually-entered";await Task.Delay(150);
                if(modelBox.Text!="manually-entered"||!Btn("FetchModels").IsEnabled||editorProbe!=null)throw new Exception("stale editor request");
                ProbeEditor(true);for(int i=0;i<150&&editorProbe!=null;i++)await Task.Delay(20);
                if(modelBox.Items.Count!=2||modelBox.Text!="manually-entered")throw new Exception("discovery lost ID");
                modelBox.Text="sample";SaveModel();var model=catalog.Profiles.Single();
                if(engine.Active!=ModelProfile.Builtin||engine.Preferred!=model)throw new Exception("unexpected active model");
                try{ModelProfile.BaseUrl("http://example.org/v1");throw new Exception("insecure cloud");}catch(ArgumentException){}
                var file=Path.GetFullPath(Guid.NewGuid().ToString()+".json");
                var scenes=Get<StackPanel>("SceneList").Children.OfType<DockPanel>().SelectMany(r=>r.Children.OfType<ComboBox>()).ToArray();
                if(scenes.Length!=6)throw new Exception("scene controls");
                scenes[0].SelectedItem=model.Label;
                if(Scene(SelectionScene)!=model||Scene(VoiceSceneKey)!=engine.Active)throw new Exception("scene isolation");
                ModelSettings.Store(file,catalog);
                if(ModelSettings.Read(file).Scenes[SelectionScene]!=model.Id)throw new Exception("scene persistence");
                scenes[0].SelectedIndex=0;
                if(Scene(SelectionScene)!=engine.Active)throw new Exception("scene reset");
                catalog.Scenes[FileScene]="missing";
                if(GetPaper().Translator!=ModelProfile.Missing)throw new Exception("missing scene fallback");
                catalog.Scenes.Remove(FileScene);
                report.Add("Independent scene selectors, persistence, missing route, DOCX/EPUB protected markup and fallback OK");
                if(File.ReadAllText(file).Contains(secret))throw new Exception("plaintext key");
                var restored=ModelSettings.Read(file).Profiles.Single();File.Delete(file);
                var ids=await engine.Discover(restored);
                if(ids.Length!=2||!ids.Contains("sample"))throw new Exception("discovery");
                await CheckWebRoutes(restored,deep);report.Add("Web model metadata, independent routing, batch, consent, stale and deleted profile guards OK");
                await engine.TestModel(restored);
                report.Add("Presets, address validation, key isolation, DPAPI round trip, model list and test connection OK");
                Get<ComboBox>("GlobalModel").SelectedItem=model;
                if(engine.Active!=model)throw new Exception("global switch");
                var events=new List<string>();var original=await engine.Translate(sample,lang,2,ct,t=>events.Add(t));
                if(original!="云层正在散去。"||events.First()!="云层")throw new Exception("stream decoding");
                long requests=engine.Today(model).Requests;
                if(engine.Today(model).Input!=24||engine.Today(model).Cost!=0.000084m)throw new Exception("usage");
                string hit;
                if(!engine.CachedLine(sample,lang,out hit)||hit!=original)throw new Exception("cache failed");
                var formats=new HashSet<string>();
                foreach(string choice in Engine.Styles){
                    var option=new ModelProfile{Style=choice,Prompt=choice=="自定义"?"请使用简短句子":""};
                    formats.Add(Engine.Payload(option,sample,lang,"",false));
                }
                if(formats.Count!=7||Engine.StyleName("直译")!="忠实直译")throw new Exception("style mapping");
                if(await engine.Translate("  First line.\r\n\r\n  Second line.  ",lang,0,ct)!="  第一行\r\n\r\n  第二行  ")throw new Exception("split after lost paragraph");
                await engine.Translate(new string('A',1090)+"\nContinue the story.",lang,0,ct);
                await engine.Translate(sample,lang,0,ct,null,null,model,false,"忠实直译");
                if(engine.Today(model).Requests!=requests+6)throw new Exception("context or style cache collision");
                requests=engine.Today(model).Requests;
                report.Add("7 styles, legacy settings, missing paragraph recovery, long context and cache isolation OK");
                Page(0);SetPair(sample,original);mainVersions.Bind(sample,lang,original,model.Label);
                var versions=Get<StackPanel>("MainVersions");var row=(DockPanel)versions.Children[0];
                Action<int> click=i=>((Button)row.Children[i]).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                click(1);for(int i=0;i<250&&mainVersions.Pending;i++)await Task.Delay(20);
                if(output.Text!="云层正在逐渐散去。")throw new Exception("refine failed");
                click(0);if(((TextBox)versions.Children[1]).Text.IndexOf(original)<0)throw new Exception("compare");
                PinOutput(PinMode.Content);await Task.Delay(90);
                SaveSelectionPreview((Border)pinned.Single().Window.Content,"versions.png");ClosePinned();
                click(4);if(output.Text!=original||engine.Today(model).Requests!=requests+1)throw new Exception("extra API calls");
                report.Add("Global selection, streaming, usage, caching, refine, compare, pin and free switching OK");
                var other=new ModelProfile{Endpoint=model.Endpoint,Name="示例二",Model="sample-b",Stream=false};other.SetKey(secret);
                ChangeModel(ModelProfile.Builtin);click(1);
                if(versions.Visibility!=System.Windows.Visibility.Visible||output.Text!="云层正在逐渐散去。"||engine.Today(model).Requests!=requests+1)throw new Exception("lost comparison on model switch");
                webDenials.Add(deep.Identity+"|网页翻译");
                if(AllowCloud(deep,"网页翻译"))throw new Exception("denied web request allowed");
                ResetWebConsent();if(webDenials.Count!=0)throw new Exception("web consent reset");
                engine.Preferred=deep;mainVersions.Bind(sample,lang,original,model.Label);click(1);
                if(mainVersions.Pending||!((TextBox)versions.Children[1]).Text.Contains("api.deepseek.com"))throw new Exception("missing inline consent");
                click(0);if(output.Text!=original||((TextBox)versions.Children[1]).Visibility!=System.Windows.Visibility.Collapsed)throw new Exception("decline inline consent");
                report.Add("Retained comparison, inline cloud confirmation and cached web refusal OK");
                engine.Active=other;
                if(await engine.Translate(sample,lang,0,ct,null,null,other)!="云正散开。")throw new Exception("nonstream/cache separation");
                other.Model="truncated";other.Stream=true;SetPair("incomplete stream test","");Translate();
                for(int i=0;i<250&&translating!=null;i++)await Task.Delay(20);
                if(output.Text.Length!=0||!Get<TextBlock>("Status").Text.Contains("长度上限")||engine.CachedLine(source.Text,Target,out hit))throw new Exception("partial stream was kept");
                report.Add("Truncated response cleared and not cached OK");
                other.Model="invalid";long previousRequests=engine.Today(other).Requests;
                try{await engine.Translate("Invalid sample",lang,2,ct,null,null,other);throw new Exception("invalid provider result accepted");}catch(IOException){}
                if(engine.Today(other).Requests!=previousRequests+1||engine.CachedLine("Invalid sample",lang,out hit))throw new Exception("unexpected provider retry");
                report.Add("Malformed responses, local recovery and no provider retry OK");
                SetPair(sample,original);other.Model="fail";engine.Preferred=other;mainVersions.Bind(sample,lang,original,model.Label);click(1);
                for(int i=0;i<250&&mainVersions.Pending;i++)await Task.Delay(20);
                if(output.Text!=original||!((TextBlock)row.Children[5]).Text.Contains("429"))throw new Exception("failed refine lost original");
                other.Model="slow";other.Stream=true;click(1);await Task.Delay(100);SetPair("next text","new output");await Task.Delay(100);
                if(output.Text!="new output"||mainVersions.Pending)throw new Exception("stale update");
                var slow=engine.Translate("test cancellation",lang,0,ct);
                var queued=engine.Translate("must never be submitted",lang,1,ct);
                await Task.Delay(90);ChangeModel(ModelProfile.Builtin);
                foreach(var task in new[]{slow,queued})try{await task;throw new Exception("old model was not canceled");}catch(OperationCanceledException){}
                if(engine.CachedLine(sample,lang,out hit))throw new Exception("local cache contaminated");
                report.Add("Non-streaming, model isolation, HTTP 429 fallback, cancellation and local switch OK");
                mainVersions.Bind(sample,lang,"old","local");mainVersions.Rerun(model);
                for(int i=0;i<200&&mainVersions.Pending;i++)await Task.Delay(20);
                if(output.Text!=original||engine.Active!=ModelProfile.Builtin)throw new Exception("per request model");
                engine.Active=model;other.Model="sample-b";other.Stream=false;engine.Preferred=other;
                var tmp=Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory,Guid.NewGuid().ToString("N"))).FullName;
                string pdf=Path.Combine(tmp,"input.pdf"),dest=Path.Combine(tmp,"out.html");File.WriteAllText(pdf,"fixture");
                var page=new PaperPage{Number=1};page.Blocks.Add(new PaperBlock{Raw="A private regular sentence in this mock paper."});page.Blocks.Add(new PaperBlock{Raw="Risky phrase in this mock paper."});
                var opts=new PaperSettings{Translator=model,Reviewer=other,Format=6,Review=2,Hybrid=true,DocumentTerms="Risky phrase=测试短语"};
                var stop=new CancellationTokenSource();var before=engine.Today(other).Requests;
                var trial=new Documents(engine,"简体中文",true,x=>{if(x.Contains("正在排版"))stop.Cancel();},stop.Token){RecoveryDirectory=tmp,Reviewed=new List<PaperPage>{page},Paper=opts};
                try{await trial.Run(pdf,dest,true);throw new Exception("resume cancellation");}catch(OperationCanceledException){}
                if(engine.Today(other).Requests!=before+1||File.Exists(dest))throw new Exception("selective review");
                engine.Clear();var resumed=new Documents(engine,"简体中文",true,x=>{},ct){RecoveryDirectory=tmp,Reviewed=new List<PaperPage>{page},Paper=opts};
                await resumed.Run(pdf,dest,true);
                if(engine.Today(other).Requests!=before+1||!resumed.Results[1].Reviewed||resumed.Results[0].Reviewed||Directory.GetFiles(tmp,"*.resume").Length!=0)throw new Exception("review resume");
                File.Delete(pdf);File.Delete(dest);Directory.Delete(tmp);stop.Dispose();
                report.Add("One-shot model, selective review and encrypted reviewer resume OK");
            }catch(Exception ex){Environment.ExitCode=1;report.Add(ex.ToString());}
            finally{File.WriteAllLines("model-test.txt",report);Quit();}
        };Run();
    }
    Func<Task<string>> testDocumentCopy;
    async Task CheckWpsPrompt(IntPtr handle,int pid,Point start,Point end){
        var provider=selectionProvider;bool oldConfirm=confirmSelection,oldPdf=allowPdfCopy;
        int copies=0,reads=0;
        try{
            confirmSelection=allowPdfCopy=true;
            selectionProvider=(id,x,y)=>{Interlocked.Increment(ref reads);return "";};
            testDocumentCopy=()=>{copies++;return Task.FromResult("The clouds are clearing.");};
            var pending=ReadDocumentGesture(handle,pid,"wps",start,end,selectionVersion,true);
            var confirm=selectionWindow==null?null:selectionWindow.Content as Button;
            if(confirm==null||!confirm.IsVisible||(string)confirm.Content!="复制翻译"||reads!=0||copies!=0||selectionJob!=null)throw new Exception("WPS prompt must precede UIA, clipboard and translation");
            CancelSelection();await pending;
            if(copies!=0||reads!=0)throw new Exception("WPS dismissal copied");
            pending=ReadDocumentGesture(handle,pid,"wps",start,end,selectionVersion,true);
            ((Button)selectionWindow.Content).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));await pending;
            if(copies!=1||reads!=1||temporary==null||!temporary.Body.Text.Contains("云")||!selectionWindow.IsVisible)throw new Exception("WPS confirmed translation");
            CancelSelection();
            selectionProvider=(id,x,y)=>null;
            pending=ReadDocumentGesture(handle,pid,"wps",start,end,selectionVersion,true);
            ((Button)selectionWindow.Content).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));await pending;
            if(copies!=1||selectionJob!=null||!(selectionWindow.Content is Border)||!selectionWindow.IsVisible)throw new Exception("WPS denied selection must not copy");
            CancelSelection();
            int frames=0;
            selectionProvider=(id,x,y)=>Interlocked.Increment(ref frames)==1?null:"The clouds are clearing.";
            pending=ReadDocumentGesture(handle,pid,"wps",start,end,selectionVersion,true);
            ((Button)selectionWindow.Content).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));await pending;
            if(frames!=2||copies!=1||temporary==null||!temporary.Body.Text.Contains("云"))throw new Exception("WPS delayed text");
            CancelSelection();
            selectionProvider=(id,x,y)=>"";
            pending=ReadDocumentGesture(handle,pid,"wps",start,end,selectionVersion,true);
            selectionForeground=()=>IntPtr.Zero;
            ((Button)selectionWindow.Content).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));await pending;
            if(copies!=1||selectionJob!=null)throw new Exception("WPS stale focus copied");
        }finally{
            CancelSelection();selectionProvider=provider;selectionForeground=()=>handle;testDocumentCopy=null;
            confirmSelection=oldConfirm;allowPdfCopy=oldPdf;
        }
    }
    public void TestSelection(){
        w.Opacity=0;w.ShowActivated=false;w.ShowInTaskbar=false;
        w.Loaded+=async(o,a)=>{
            var report=new List<string>();Process fixture=null;
            try{
                if(!Dragged(new Point(2,3),new Point(50,3))||Dragged(new Point(2,3),new Point(2,3))||!Browser("msedge")||!Reader("wpspdf")||Reader("cmd")||!SelectionApp("msedge")||!SelectionApp("msedgewebview2")||!CanOfferCopy("notepad")||CanOfferCopy("wpspdf")||SelectionApp("windowsterminal"))throw new Exception("gesture or app filters");
                report.Add("Gesture thresholds, browser, document and deferred-copy eligibility OK");
                var image=new System.Windows.DataObject();
                image.SetImage(new WriteableBitmap(8,8,96,96,System.Windows.Media.PixelFormats.Pbgra32,null));
                foreach(string format in image.GetFormats(false))if(!BitmapFormat(format))throw new Exception("unhandled restored image type: "+format);
                if(!BitmapFormat("System.Drawing.Bitmap")||!BitmapFormat("System.Windows.Media.Imaging.BitmapSource")||BitmapFormat("FileDrop"))throw new Exception("clipboard bitmap aliases");
                var rich=new System.Windows.DataObject();rich.SetText("sample");rich.SetData(System.Windows.DataFormats.Html,"<b>sample</b>");
                var preserved=await SnapshotClipboard(rich);
                if(preserved.GetText()!="sample"||(string)preserved.GetData(System.Windows.DataFormats.Html)!="<b>sample</b>")throw new Exception("clipboard text and HTML");
                rich.SetData("unsupported-private-format","skip");
                try{await SnapshotClipboard(rich);throw new Exception("unsafe clipboard accepted");}catch(SelectionCopyException){}
                int attempts=0;
                var recovered=await ClipboardRetry(()=>{if(++attempts<3)throw new System.Runtime.InteropServices.COMException("busy",unchecked((int)0x800401d0));return "ok";});
                if(recovered!="ok"||attempts!=3)throw new Exception("clipboard retry");
                report.Add("Restored bitmap aliases and busy clipboard retry OK");
                fixture=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--selection-fixture"){UseShellExecute=false,WindowStyle=ProcessWindowStyle.Hidden});
                IntPtr handle=IntPtr.Zero;
                for(int i=0;i<50&&handle==IntPtr.Zero;i++){await Task.Delay(80);var location="fixture-"+fixture.Id+".txt";if(File.Exists(location))handle=new IntPtr(long.Parse(File.ReadAllText(location)));}
                if(handle==IntPtr.Zero)throw new Exception("fixture not ready");
                await Task.Delay(250);
                var dragStart=new Point();var dragEnd=new Point();
                var raw=await Task.Run(()=>{
                    var element=AutomationElement.FromHandle(handle);
                    var controls=element.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit));
                    if(controls.Count!=2)throw new Exception("missing fixture controls "+controls.Count);
                    var field=controls[0];var r=field.Current.BoundingRectangle;
                    var start=new Point((int)r.Left+6,(int)r.Top+12);var end=new Point(start.X+125,start.Y);
                    dragStart=start;dragEnd=end;
                    if(ReadRanges(field,controls[1],start,end)!=null)throw new Exception("password guard");
                    return ReadRanges(field,field,start,end);
                });
                if(raw!="The clouds are clearing.")throw new Exception("cross-process selection");
                report.Add("Cross-process UI Automation and password guard OK");
                var original=GetForegroundWindow();
                // The hidden test desktop does not necessarily grant foreground activation.
                // Use the fixture's real text provider without changing the user's focus.
                selectionForeground=()=>handle;
                selectionProvider=(pid,start,end)=>{
                    if(pid!=fixture.Id)throw new Exception("unexpected selection process");
                    var element=AutomationElement.FromHandle(handle);
                    var field=element.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit));
                    return ReadRanges(field,field,start,end);
                };
                ConfigureSelection(true,false);
                HandleSelectionButton(true,dragStart,handle);HandleSelectionButton(false,dragEnd,handle);
                if(!ClaimWebGesture(gesture.Stamp,false))throw new Exception("web claim refused");
                await Task.Delay(240);
                if(selectionWindow!=null||selectionJob!=null)throw new Exception("duplicate desktop after web claim");
                HandleSelectionButton(true,dragStart,handle);HandleSelectionButton(false,dragEnd,handle);
                for(int i=0;i<180&&selectionWindow==null;i++)await Task.Delay(15);
                if(selectionWindow==null)throw new Exception("missing automatic selection popup");
                if(ClaimWebGesture(gesture.Stamp,false))throw new Exception("late web claim");
                report.Add("Web takeover, next-gesture desktop fallback and late web suppression OK");
                var confirm=selectionWindow.Content as Button;
                if(confirm==null||!confirm.IsVisible||confirm.Content.ToString()!="翻译")throw new Exception("missing confirmation button");
                await Task.Delay(350);
                if(selectionJob!=null||selectionWindow.Content!=confirm)throw new Exception("translation started before confirmation");
                if(GetForegroundWindow()!=original)throw new Exception("popup stole focus");
                SaveSelectionPreview(confirm,"selection-confirm.png");
                report.Add("Mouse release shows only confirmation, no translation job or focus change OK");
                var popupHandle=new WindowInteropHelper(selectionWindow).Handle;
                WindowBounds bounds;
                if(!GetWindowRect(popupHandle,out bounds))throw new Exception("popup bounds");
                var center=new Point((bounds.Left+bounds.Right)/2,(bounds.Top+bounds.Bottom)/2);
                bool inside=InsideSelection(center);
                if(!inside||InsideSelection(new Point(bounds.Right,bounds.Bottom)))throw new Exception("popup hit testing");
                selectionForeground=()=>IntPtr.Zero;SelectionTick(null,EventArgs.Empty);
                selectionForeground=()=>popupHandle;SelectionTick(null,EventArgs.Empty);
                if(selectionWindow==null)throw new Exception("transient foreground canceled confirmation");
                selectionForeground=()=>handle;
                // A delayed hit-test can now point to the browser behind the moved popup.
                HandleSelectionButton(true,center,handle,inside);HandleSelectionButton(false,center,handle);
                if(selectionWindow==null||selectionJob!=null)throw new Exception("misrouted popup press");
                report.Add("Popup hit captured before layout changes, transient foreground preserved OK");
                confirm.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                for(int i=0;i<300;i++){
                    await Task.Delay(20);
                    var card=selectionWindow.Content as Border;
                    if(card!=null&&temporary!=null&&temporary.Copy.IsEnabled)break;
                }
                if(!(selectionWindow.Content is Border))throw new Exception("result did not open: "+Get<TextBlock>("Status").Text);
                var view=(Border)selectionWindow.Content;
                var text=temporary.Body;
                if(!text.Text.Contains("云"))throw new Exception("unexpected result after confirmation: "+text.Text);
                SaveSelectionPreview(view,"selection-desktop.png");
                report.Add("Confirmed selection and local model OK: "+text.Text);
                CancelSelection();
                HandleSelectionButton(true,dragStart,handle);HandleSelectionButton(false,dragStart,handle);
                if(selectionOrigin!=IntPtr.Zero)throw new Exception("single click triggered");
                HandleSelectionButton(true,dragStart,handle);HandleSelectionButton(false,dragStart,handle);
                for(int i=0;i<100&&selectionWindow==null;i++)await Task.Delay(20);
                if(selectionWindow==null||!(selectionWindow.Content is Button))throw new Exception("double click missed");
                var dismissed=(Button)selectionWindow.Content;
                HandleSelectionButton(true,dragStart,handle);
                dismissed.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(50);
                if(selectionWindow!=null||selectionJob!=null)throw new Exception("dismissed selection translated");
                report.Add("Single click ignored, double click prompts and outside click cancels OK");
                await CheckWpsPrompt(handle,fixture.Id,dragStart,dragEnd);
                report.Add("WPS immediate prompt, confirmed mock copy, late range, denied range and stale focus OK");
                ConfigureSelection(false,false);
                var pending=ShowSelection(raw,dragEnd,handle);
                CancelSelection();
                if(await Task.WhenAny(pending,Task.Delay(500))!=pending||selectionJob!=null)throw new Exception("pending prompt not canceled");
                await pending;
                var json=new System.Web.Script.Serialization.JavaScriptSerializer();
                if(!json.Deserialize<Preferences>("{\"AutoSelect\":true}").ConfirmSelection)throw new Exception("legacy settings");
                confirmSelection=json.Deserialize<Preferences>(json.Serialize(new Preferences{ConfirmSelection=false})).ConfirmSelection;
                if(confirmSelection)throw new Exception("direct mode setting");
                browserSelection=1;
                if(SelectionApp("msedge")||!SelectionApp("notepad"))throw new Exception("browser exclusion");
                browserSelection=0;
                if(SelectionText(new string('x',16001),"msedge")!=null)throw new Exception("oversized fallback");
                int copies=0;
                bool buttonHidden=false;
                Func<Task<string>> read=()=>{buttonHidden=!selectionWindow.IsVisible;copies++;return Task.FromResult(raw);};
                var deferred=ShowSelection("",dragEnd,handle,read);
                if(copies!=0||selectionJob!=null||!(selectionWindow.Content is Button))throw new Exception("copy started without confirmation");
                CancelSelection();await deferred;
                if(copies!=0)throw new Exception("canceled prompt triggered copy");
                deferred=ShowSelection("",dragEnd,handle,read);
                ((Button)selectionWindow.Content).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                await deferred;
                if(copies!=1||!buttonHidden||selectionJob==null||!selectionWindow.IsVisible)throw new Exception("copy confirmation");
                CancelSelection();
                deferred=ShowSelection("",dragEnd,handle,()=>Task.FromResult(new string('X',16001)));
                ((Button)selectionWindow.Content).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                await deferred;
                if(selectionJob!=null)throw new Exception("oversized input reached translator");
                var retryRow=(DockPanel)((Border)selectionWindow.Content).Child;
                if(!selectionWindow.IsVisible||((Button)retryRow.Children[0]).Content.ToString()!="截图翻译")throw new Exception("missing screenshot fallback");
                CancelSelection();
                ConfigureSelection(true,false);
                int delayed=0;
                selectionProvider=(pid,start,end)=>{int n=Interlocked.Increment(ref delayed);return n==1?null:n==2?"":"non-linear models";};
                confirmSelection=true;
                HandleSelectionButton(true,dragStart,handle);HandleSelectionButton(false,dragEnd,handle);
                for(int i=0;i<80&&selectionWindow==null;i++)await Task.Delay(15);
                if(delayed!=3||selectionWindow==null||!(selectionWindow.Content is Button)||selectionJob!=null)throw new Exception("delayed PDF range");
                CancelSelection();confirmSelection=false;
                delayed=0;HandleSelectionButton(true,dragStart,handle);HandleSelectionButton(false,dragEnd,handle);
                await Task.Delay(105);CancelSelection();await Task.Delay(320);
                if(selectionWindow!=null||delayed>1)throw new Exception("stale retry");
                report.Add("Delayed range and canceled retry OK");
                if(SelectionText("non-\r\nlinear models pre-\nvent learn-\ning","acrobat")!="non-linear models prevent learning")throw new Exception("PDF hyphen");
                var blocked=new TaskCompletionSource<string>();selectionRead=blocked.Task;
                confirmSelection=true;selectionProvider=(pid,start,end)=>"non-linear models";
                HandleSelectionButton(true,dragStart,handle);HandleSelectionButton(false,dragEnd,handle);
                for(int i=0;i<80&&selectionWindow==null;i++)await Task.Delay(15);
                blocked.SetResult(null);
                if(selectionWindow==null||!(selectionWindow.Content is Button)||selectionJob!=null)throw new Exception("blocked previous provider");
                CancelSelection();confirmSelection=false;
                if(Vision.JoinLines("selection-\ninduced bias-\namplifying X-\nray non-\nlinear learn-\ning")!="selection-induced bias-amplifying X-ray non-linear learning")throw new Exception("compound hyphens");
                report.Add("Blocked previous provider and PDF hyphen OK");
                int reads=0;
                selectionProvider=(pid,start,end)=>{Interlocked.Increment(ref reads);return "";};
                HandleSelectionButton(true,dragStart,handle);HandleSelectionButton(false,dragEnd,handle);
                for(int i=0;i<100&&selectionWindow==null;i++)await Task.Delay(20);
                if(selectionWindow==null||!(selectionWindow.Content is Button)||reads!=3)throw new Exception("missing fallback prompt");
                selectionForeground=()=>IntPtr.Zero;
                ((Button)selectionWindow.Content).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(100);
                if(reads!=3||selectionJob!=null)throw new Exception("stale selection after changing apps");
                selectionForeground=()=>handle;
                ConfigureSelection(false,false);
                report.Add("Browser switch, deferred copy, dismissal, focus change and size limit OK");
                var first=ShowSelection("Keep an eye on the weather forecast.",new Point(340,280),handle);
                var token=selectionJob.Token;CancelSelection();
                if(!token.IsCancellationRequested)throw new Exception("running translation not canceled");
                await ShowSelection(raw,new Point(300,280),handle);await first;
                if(!temporary.Body.Text.Contains("云"))throw new Exception("stale response");
                var saved=temporary;var savedJob=saved.Job;string savedText=saved.Body.Text;
                Action<Button> click=b=>b.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                click(saved.Pin);
                if(temporary!=null||selectionWindow!=null||saved.Mode!=PinMode.Content||saved.Job!=savedJob||!saved.Window.Topmost)throw new Exception("content pin ownership");
                HandleSelectionButton(true,dragStart,handle);HandleSelectionButton(false,dragStart,handle);
                if(!saved.Window.IsVisible||saved.Body.Text!=savedText)throw new Exception("content lost after outside press");
                var during=ShowSelection("Good morning.",dragEnd,handle);
                var second=temporary;var inFlight=second.Job;
                click(second.Pin);CancelSelection();await during;
                if(second.Job!=inFlight||!second.Copy.IsEnabled||saved.Body.Text!=savedText||pinned.Count!=2)throw new Exception("pin during translation job="+(second.Job==inFlight)+" ready="+second.Copy.IsEnabled+" saved="+(saved.Body.Text==savedText)+" count="+pinned.Count+" body="+second.Body.Text);
                SaveSelectionPreview((Border)second.Window.Content,"pin-content.png");
                report.Add("Two independent pins, no restart during translation and outside click OK");
                Action<TranslationCard> continuous=c=>((MenuItem)c.Pin.ContextMenu.Items[1]).RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
                continuous(second);
                second.Window.Left=140;second.Window.Top=120;second.Window.Width=480;second.Window.Height=215;
                confirmSelection=true;
                var request=ShowSelection(raw,dragEnd,handle);
                if(second.Job!=inFlight||!(selectionWindow.Content is Button))throw new Exception("follow bypassed confirmation");
                click((Button)selectionWindow.Content);await request;
                if(follow!=second||selectionWindow!=null||second.Body.Text!=savedText||second.Original.Text!=raw||second.Window.Left!=140||second.Window.Top!=120||second.Window.Width!=480||second.Window.Height!=215)throw new Exception("follow lost position or text");
                SaveSelectionPreview((Border)second.Window.Content,"pin-follow.png");
                var older=ShowSelection("This request will be replaced by the next selection.",dragEnd,handle,null,true);
                var oldToken=follow.Job.Token;
                await ShowSelection(raw,dragEnd,handle,null,true);await older;
                if(!oldToken.IsCancellationRequested||follow.Body.Text!=savedText||saved.Job!=savedJob)throw new Exception("follow stale job");
                report.Add("Follow respects confirmation, geometry and newest quick translation OK");
                SetPair(raw,savedText);PinOutput(PinMode.Follow);
                if(follow==second||second.Mode!=PinMode.Content||follow.Job!=null||follow.Body.Text!=savedText||pinned.Count!=3)throw new Exception("main result pin retranslated");
                var snapshot=follow;click(snapshot.Pin);
                if(follow!=null||pinned.Count!=2||temporary!=snapshot)throw new Exception("unpin");
                CancelSelection();if(!snapshot.Closed)throw new Exception("unpin dismissal");
                continuous(second);
                var pendingClose=FillCard(second,"Close the window while this is translating.",Target,false);
                var closeToken=second.Job.Token;ClosePinned();await pendingClose;
                if(!closeToken.IsCancellationRequested||pinned.Count!=0||follow!=null||!saved.Closed||!second.Closed)throw new Exception("bulk pin close");
                report.Add("Main snapshot, follow handoff, unpin, close all and request cancellation OK");
                ConfigureSelection(false,false);if(selectionWindow!=null||selectionTimer.IsEnabled)throw new Exception("disable");
                Vision.Language="auto";
                byte[] shot;
                using(var bitmap=new Bitmap(1000,125))using(var g=Graphics.FromImage(bitmap))using(var stream=new MemoryStream())using(var font=new Font("Arial",48,GraphicsUnit.Pixel)){
                    g.Clear(Color.White);g.DrawString("The clouds are clearing.",font,Brushes.Black,22,15);bitmap.Save(stream,ImageFormat.Png);shot=stream.ToArray();
                }
                var box=new Rectangle(180,120,425,95);
                SetPair("unchanged source","unchanged output");
                var staleShot=ShowCapture(shot,box,selectionVersion);CancelSelection();await staleShot;
                if(temporary!=null)throw new Exception("stale OCR result displayed");
                await ShowCapture(shot,box,selectionVersion);
                if(temporary==null||!temporary.Screenshot||!temporary.Copy.IsEnabled||!temporary.Body.Text.Contains("云")||source.Text!="unchanged source"||output.Text!="unchanged output")throw new Exception("screenshot card");
                var captureCard=temporary;
                SaveSelectionPreview((Border)captureCard.Window.Content,"capture-card.png");
                continuous(captureCard);await ShowCapture(shot,box,selectionVersion);
                if(follow!=captureCard||!follow.Screenshot||temporary!=null||!follow.Copy.IsEnabled)throw new Exception("screenshot follow");
                ClosePinned();
                report.Add("Screenshot OCR popup, unchanged editor, follow and stale OCR cancellation OK");
                report.Add("Legacy preferences, direct translation, cancel, rapid re-selection and disable OK");
            }catch(Exception ex){Environment.ExitCode=1;report.Add(ex.ToString());}
            finally{if(fixture!=null){if(!fixture.HasExited)fixture.Kill();File.Delete("fixture-"+fixture.Id+".txt");fixture.Dispose();}File.WriteAllLines("selection-test.txt",report);Quit();}
        };Run();
    }
}
}


