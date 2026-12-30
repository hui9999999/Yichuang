#if TESTING
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace Yichuang {
internal static class MinerTests {
    static void Check(bool condition,string msg){if(!condition)throw new Exception(msg);}
    const string Key="test-credential-not-real";
    const string Body="{\"pdf_info\":[{\"page_idx\":0,\"page_size\":[612,792],\"para_blocks\":[{\"type\":\"title\",\"bbox\":[61,80,525,120],\"lines\":[{\"spans\":[{\"type\":\"text\",\"content\":\"Residual Learning\"}]}]},{\"type\":\"table\",\"bbox\":[55,150,550,300],\"blocks\":[{\"type\":\"table_body\",\"bbox\":[55,150,550,250]},{\"type\":\"table_caption\",\"bbox\":[60,255,550,298],\"lines\":[{\"spans\":[{\"content\":\"Table 1. Testing\"}]}]}]}]}]}";
    static byte[] Zip(){
        using(var file=new MemoryStream()){
            using(var zip=new ZipArchive(file,ZipArchiveMode.Create,true)){
                using(var sw=new StreamWriter(zip.CreateEntry("results/layout.json").Open()))sw.Write(Body);
                using(var sw=new StreamWriter(zip.CreateEntry("../not-extracted.txt").Open()))sw.Write("ignored");
            }return file.ToArray();
        }
    }
    sealed class Fake:HttpMessageHandler {
        internal int Calls;internal bool Reject,Retry;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token){
            Calls++;bool official=req.RequestUri.Host=="mineru.net";
            Check(official?req.Headers.Authorization!=null&&req.Headers.Authorization.Parameter==Key:req.Headers.Authorization==null,"credential scope");
            var response=new HttpResponseMessage(HttpStatusCode.OK);
            if(Reject)return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            if(req.Method==HttpMethod.Post){
                var payload=await req.Content.ReadAsStringAsync();
                Check(req.RequestUri.AbsolutePath=="/api/v4/file-urls/batch"&&payload.Contains("pages.pdf")&&!payload.Contains(Key)&&!payload.Contains("resnet")&&payload.Contains("model_version"),"verify request");
                response.Content=new StringContent("{\"code\":0,\"data\":{\"batch_id\":\"batch-01\",\"file_urls\":[\"https://storage.example.com/input\"]}}");
            }else if(req.Method==HttpMethod.Put){
                var bytes=await req.Content.ReadAsByteArrayAsync();Check(req.RequestUri.Host=="storage.example.com"&&bytes.Length>20&&req.Content.Headers.ContentType==null,"signed upload");
                using(var doc=UglyToad.PdfPig.PdfDocument.Open(bytes)){Check(doc.NumberOfPages==1&&doc.GetPage(1).Letters.Count==0,"only selected image pages");}
            }else if(official){
                if(Retry){Retry=false;return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);}
                Check(req.RequestUri.AbsolutePath=="/api/v4/extract-results/batch/batch-01","query");
                response.Content=new StringContent("{\"code\":0,\"data\":{\"extract_result\":[{\"state\":\"done\",\"full_zip_url\":\"https://storage.example.com/result\"}]}}");
            }else response.Content=new ByteArrayContent(Zip());return response;
        }
    }
    internal static async Task Run(string path){
        var ct=CancellationToken.None;var pages=await PaperPage.Read(path,new PaperSettings(),s=>{},ct);
        var first=pages.First();var missing=first.Blocks.First(b=>b.Raw.StartsWith("The depth of"));
        var sample=first.Clone();sample.Miner=true;sample.Blocks.RemoveAll(b=>b.Raw==missing.Raw);
        var restored=MinerLayout.Complete(first,sample);
        Check(restored.Restored==1&&restored.Blocks.Select(b=>b.Raw).SequenceEqual(first.Blocks.Select(b=>b.Raw)),"repair missing abstract in reading order");
        Check(MinerLayout.Complete(first,restored).Blocks.Count==first.Blocks.Count,"no repeated repairs");
        var shield=missing.Copy();shield.Raw="";shield.Kind="插图";shield.Keep=true;sample.Blocks.Add(shield);
        Check(MinerLayout.Complete(first,sample).Restored==0,"do not cover a figure");
        sample.Blocks.Remove(shield);var shortBlock=missing.Copy();shortBlock.Raw=shortBlock.Raw.Substring(0,80);sample.Blocks.Add(shortBlock);
        Check(MinerLayout.Complete(first,sample).Blocks.Count(b=>b.Raw==missing.Raw)==1,"repair truncated passage");
        shortBlock.Raw=missing.Raw+" Unique content available only from the remote parser.";
        Check(MinerLayout.Complete(first,sample).Blocks.Any(b=>b.Raw==shortBlock.Raw),"preserve unmatched extra OCR text");
        var col=pages[5].Clone();col.Miner=true;
        var start=col.Blocks.First(b=>b.Raw.StartsWith("Identity vs."));var end=col.Blocks.First(b=>b.Raw.StartsWith("parameter-free,"));
        start.Raw+=" "+end.Raw;col.Blocks.Remove(end);
        var separate=MinerLayout.Complete(pages[5],col);
        Check(separate.Blocks.Count(b=>b.Raw.Contains("parameter-free, identity shortcuts"))==1&&separate.Blocks.Any(b=>b.Raw==end.Raw),"restore column geometry");
        var boundary=pages[5].Clone();boundary.Blocks=new List<PaperBlock>{start.Copy(),end.Copy()};
        boundary.Blocks[0].Raw="The mechanism is absent if the coefficient β₁ is zero, and";
        boundary.Blocks[1].Raw="the other mechanism is absent if β₂ is zero.¹⁰";
        var overlap=boundary.Clone();overlap.Miner=true;
        string lead=@"The mechanism is absent if the coefficient \beta_{1} is zero, and";
        overlap.Blocks[0].Raw=lead+@" the other mechanism is absent if \beta_{2} is zero.^{10}";
        var trimmed=MinerLayout.Complete(boundary,overlap);
        Check(trimmed.Blocks[0].Raw==lead&&trimmed.Blocks[1].Raw==boundary.Blocks[1].Raw,"math spill across columns");
        boundary.Blocks[0].Raw=boundary.Blocks[0].Raw.Replace("β₁","�");
        Check(MinerLayout.Complete(boundary,overlap).Blocks[0].Raw==lead,"retain OCR for missing glyph");
        overlap.Blocks[0].Raw+=" Important extra sentence.";
        Check(MinerLayout.Complete(boundary,overlap).Blocks[0].Raw==overlap.Blocks[0].Raw,"do not remove partial matches");
        var math=pages[2].Clone();math.Miner=true;
        var eq=math.Blocks.First(b=>b.Raw.StartsWith("Let us consider"));eq.Raw=eq.Raw.Replace("H(x)",@"\mathcal{H}(\mathbf{x})");
        Check(MinerLayout.Complete(pages[2],math).Blocks.Any(b=>b.Raw.StartsWith("Let us consider H(x)")),"native inline math");
        Check(pages.Count==12&&pages.Any(MinerLayout.Complex),"local preflight");
        Check(MinerLayout.Range("3,1-3，11",12).SequenceEqual(new[]{1,2,3,11}),"ranges");
        foreach(string bad in new[]{"0","13","2-1","1,,2","1-2-3",""}){try{MinerLayout.Range(bad,12);throw new Exception("bad page range");}catch(IOException){}}
        var chosen=pages[10].Clone();chosen.Blocks.Clear();var input=new List<PaperPage>{chosen};var file=MinerApi.SelectedPdf(input,ct);
        var fake=new Fake();List<PaperPage> parsed;
        using(var api=new MinerApi(Key,fake)){
            await api.Verify("vlm",ct);Check(fake.Calls==1,"verification must not upload");
            fake.Retry=true;var bytes=await api.Parse(file,"vlm",s=>{},ct);Check(fake.Calls==6,"full transfer");
            parsed=MinerLayout.Read(bytes,input,ct);var p=parsed.Single();
            Check(p.Number==11&&p.Miner&&p.Blocks.Count==3&&p.Blocks[0].Raw=="Residual Learning"&&p.Blocks[1].Kind=="插图"&&p.Blocks[1].Keep&&p.Blocks[2].Kind=="图注","structural json");
            Check(!File.Exists("../not-extracted.txt"),"zip was extracted");
            fake.Reject=true;try{await api.Verify("vlm",ct);throw new Exception("401 ignored");}catch(IOException e){Check(!e.Message.Contains(Key)&&e.Message.Contains("Token"),"credential failure");}
        }
        var refs=Encoding.UTF8.GetBytes("[{\"type\":\"reference\",\"page_idx\":0,\"text\":\"[1] A. Smith. A study of words. In CVPR, 2015.\",\"bbox\":[100,100,900,200]},{\"type\":\"code\",\"page_idx\":0,\"text\":\"int x = 5;\",\"bbox\":[100,300,900,400]}]");
        var cited=MinerLayout.Read(refs,input,ct);
        Check(Documents.Plan(cited,new PaperSettings{References=false}).All(t=>t.Block.Keep),"references off");
        var refPlan=Documents.Plan(cited,new PaperSettings());
        Check(refPlan.Count==2&&refPlan[0].ModelText=="A study of words"&&refPlan[0].Restore("词语研究")=="[1] A. Smith. 词语研究. In CVPR, 2015."&&refPlan[1].Block.Keep,"reference title only; keep code");
        var grouped=pages[8].Clone();grouped.Miner=true;
        var merged=grouped.Blocks[1];merged.Kind="参考文献";
        merged.Include(grouped.Blocks[2]);merged.Raw+=" "+grouped.Blocks[2].Raw;grouped.Blocks.RemoveAt(2);
        var repaired=MinerLayout.Complete(pages[8],grouped);
        Check(Documents.Plan(new List<PaperPage>{repaired},new PaperSettings()).Count(t=>t.Citation!=null)==50,"split a merged reference list");
        var flat=Encoding.UTF8.GetBytes("[{\"type\":\"text\",\"page_idx\":0,\"text\":\"hello\",\"bbox\":[100,100,900,300]}]");
        var mapped=MinerLayout.Read(flat,input,ct)[0].Blocks.Single();Check(Math.Abs(mapped.X-61.2)<.001&&Math.Abs(mapped.B-chosen.Height*.3)<.001,"normalized coordinates");
        var modern=Encoding.UTF8.GetBytes("{\"schema\":\"docvortex.middle\",\"pages\":[{\"page_idx\":0,\"blocks\":[{\"type\":\"text\",\"bbox\":[100,100,900,300],\"content\":[{\"type\":\"text\",\"content\":\"hello\"}]}]}]}");
        Check(MinerLayout.Read(modern,input,ct)[0].Blocks.Single().Raw=="hello","new format text spans");
        try{MinerLayout.Read(flat,pages,ct);throw new Exception("wrong page count");}catch(IOException){}
        try{MinerApi.SelectedPdf(input,new CancellationToken(true));throw new Exception("cancellation");}catch(OperationCanceledException){}
        string folder=Directory.CreateDirectory("miner-"+Guid.NewGuid().ToString("N")).FullName;var store=new MinerStore(folder);
        Check(store.Settings.Mode==0&&store.Settings.Days==30,"defaults");store.Save(0,30,"vlm",Key);
        Check(!File.ReadAllText(Path.Combine(folder,"miner.json")).Contains(Key)&&new MinerStore(folder).Token()==Key,"token protection");
        string id=store.Key(input);Check(store.Write(id,parsed),"cache write");
        var cached=new MinerStore(folder).Read(id,input);Check(cached!=null&&cached.Single().Blocks.First().Raw=="Residual Learning"&&cached[0].Blocks[1].Keep,"cache round trip");
        var legacy=cited[0].Clone();foreach(var block in legacy.Blocks){block.Kind="正文";block.Keep=true;}
        Check(store.Write(id,new List<PaperPage>{legacy}),"legacy citation cache");
        var recovered=store.Read(id,input).Single().Blocks;
        Check(recovered[0].Kind=="参考文献"&&!recovered[0].Keep&&recovered[1].Keep,"recover citation without enabling code");
        var stored=Directory.GetFiles(Path.Combine(folder,"MinerCache")).Single();Check(!Encoding.UTF8.GetString(File.ReadAllBytes(stored)).Contains("Residual Learning"),"cache encrypted");
        store.Save(0,30,"pipeline",null);Check(store.Key(input)!=id,"model key");File.SetLastWriteTimeUtc(stored,DateTime.UtcNow.AddDays(-31));Check(store.Read(id,input)==null&&store.Prune(false)==0&&!File.Exists(stored),"expiration");
        store.Save(0,0,"vlm","");Check(!store.Configured&&store.Write(id,parsed)&&store.Read(id,input)==null,"disable caching + remove token");
        var joined=pages.ToList();joined[10]=parsed[0];var plan=Documents.Plan(joined,new PaperSettings());
        foreach(var t in plan)t.Set(t.Block.Keep?t.Source:t.Page.Number==11?"版面接入测试":t.Source);
        PaperExport.Save("miner-mapped.pdf",joined,plan,new PaperSettings{Format=PaperSettings.Spread},true,ct);
        File.WriteAllText("miner-ok.txt","PASS: selection, verification, upload, polling, retry, cancellation, token scope, offline ZIP/JSON, cache, mapping and PDF export");
    }
}
public partial class Desktop {
    void CheckPrompt(AppDialog box,string name,DialogChoice expected,bool safe=false,bool dismiss=false){
        if(box.Accept.IsDefault!=safe||box.Cancel.IsDefault==safe)throw new Exception("unsafe prompt default: "+name);
        var win=box.Host;win.Opacity=0;win.ShowActivated=false;win.ShowInTaskbar=false;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(260)};
        Exception error=null;
        timer.Tick+=(s,e)=>{
            timer.Stop();
            try{
                win.UpdateLayout();var surface=(FrameworkElement)win.Content;
                SaveSelectionPreview(surface,name+".png");
                if(win.ActualHeight>win.MaxHeight+1||box.Accept.ActualWidth<60||box.Accept.TranslatePoint(new Point(),win).Y+box.Accept.ActualHeight>win.ActualHeight)throw new Exception("clipped prompt "+name);
                if(dismiss){win.Close();return;}
                var b=expected==DialogChoice.Primary?box.Accept:expected==DialogChoice.Secondary?box.Other:box.Cancel;
                if(!b.IsVisible)throw new Exception("missing button "+name);
                var peer=new System.Windows.Automation.Peers.ButtonAutomationPeer(b);
                ((System.Windows.Automation.Provider.IInvokeProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
            }catch(Exception ex){error=ex;win.Close();}
        };
        timer.Start();var result=box.Show();timer.Stop();if(error!=null)throw error;
        if(result!=expected)throw new Exception("wrong prompt selection: "+name);
    }
    internal void MinerWindowTest(){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;
        w.Loaded+=async(s,e)=>{
            try{
                Theme(1);Page(5);await Task.Delay(180);w.UpdateLayout();
                if(Get<ComboBox>("PaperParser").SelectedIndex!=0)throw new Exception("default parser");
                string file="01_ResNet.pdf",range="第 3、5–6、8、11–12 页  ·  共 6 页";
                CheckPrompt(CachedLayoutPrompt(file,range),"cache-light",DialogChoice.Primary,true);
                CheckPrompt(UploadLayoutPrompt(file,range,"vlm"),"upload-light",DialogChoice.Cancel);
                CheckPrompt(Prompt(w,"清空解析缓存？","将清除本机保存的所有 MinerU 解析结果，不影响原文件和本次预览。","清空缓存").Destructive(),"delete-light",DialogChoice.Cancel,false,true);
                CheckPrompt(new AppDialog(null,"安装译窗","将安装桌面应用、离线 OCR 和浏览器扩展。","开始安装"),"setup",DialogChoice.Cancel);
                Theme(2);CheckPrompt(CachedLayoutPrompt(file,range),"cache-dark",DialogChoice.Secondary,true);
                CheckPrompt(CachedLayoutPrompt(new string('X',128)+".pdf",string.Join("、",Enumerable.Range(1,600))),"long-dark",DialogChoice.Cancel,true);
                Theme(1);
                var chooseTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};
                chooseTimer.Tick+=(a,b)=>{
                    chooseTimer.Stop();var dialog=w.OwnedWindows.Cast<Window>().Single(x=>x.Title=="发现复杂版面");
                    SaveSelectionPreview((FrameworkElement)dialog.Content,"choose-light.png");
                    var proceed=(Button)MinerFooter(dialog).Children[2];
                    if((string)proceed.Content!="继续本地解析")throw new Exception("unexpected primary");
                    proceed.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                };
                chooseTimer.Start();
                if(ChooseEnhancement(file,new List<PaperPage>{new PaperPage{Number=1,Ocr=true}},0).Length!=0)throw new Exception("local choice");
                foreach(bool quick in new[]{false,true}){
                    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};
                    timer.Tick+=(a,b)=>{timer.Stop();var host=w.OwnedWindows.Cast<Window>().FirstOrDefault(x=>x.Title=="文档解析设置");
                        if(host==null){File.WriteAllText("test-error.txt","missing setup");Environment.Exit(1);}
                        host.UpdateLayout();SaveSelectionPreview((FrameworkElement)host.Content,quick?"miner-dark.png":"miner-light.png");host.Close();};
                    timer.Start();ConfigureMiner(quick);Theme(2);
                }
            }catch(Exception ex){File.WriteAllText("test-error.txt",ex.ToString());Environment.ExitCode=1;}finally{Quit();}
        };Run();
    }
}
}
#endif
