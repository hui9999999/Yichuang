using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
namespace Yichuang {
public partial class Desktop {
    AppDialog CachedLayoutPrompt(string file,string pages){
        return Prompt(w,"复用本机解析结果？","MinerU 已解析过以下页面，结果已加密保存在本机。","复用解析结果")
            .Document(file,pages).Note("复用无需联网。若重新解析，上传前会再次向你确认。","\uE72E")
            .Alternative("重新解析").SafeDefault();
    }
    AppDialog UploadLayoutPrompt(string file,string pages,string model){
        return Prompt(w,"确认上传到 MinerU？","仅将所选页面的全部可见内容制成图片 PDF，上传至 MinerU 及其文件存储服务（"+model.ToUpperInvariant()+"）。","确认上传")
            .Document(file,pages).Note("上传可能消耗额度。取消等待无法撤回已上传的内容。","\uE7BA");
    }
    int[] ChooseEnhancement(string path,List<PaperPage> pages,int mode){
        var risk=pages.Where(MinerLayout.Complex).Select(p=>p.Number).ToArray();
        if(mode==1||mode==0&&risk.Length==0)return new int[0];
        var body=new StackPanel();var win=MinerDialog(mode==0?"发现复杂版面":"MinerU 选页增强",body);
        MinerText(body,Path.GetFileName(path)+"  ·  共 "+pages.Count+" 页",15);
        MinerText(body,risk.Length==0?"本机未发现明显的复杂区域。":"有 "+risk.Length+" 页含扫描图像、跨栏图表、密集公式或缺失字形。其他页面将使用本地结果。");
        var range=new TextBox{Text=risk.Length==0?"1-"+pages.Count:MinerLayout.Ranges(risk),Margin=new Thickness(0,10,0,6),MaxLength=8000};body.Children.Add(range);
        var choices=new WrapPanel();body.Children.Add(choices);
        var complex=MinerButton(choices,"仅复杂页面");complex.IsEnabled=risk.Length>0;complex.Click+=(s,e)=>range.Text=MinerLayout.Ranges(risk);
        MinerButton(choices,"全部页面").Click+=(s,e)=>range.Text="1-"+pages.Count;
        var tip=MinerText(body,"可输入 1,3-5。下一步先检查本机缓存，不会自动上传。");
        var buttons=MinerFooter(win);
        int[] decision=null;
        MinerButton(buttons,"取消任务").IsCancel=true;
        var local=MinerButton(buttons,"继续本地解析",mode==0);
        var cloud=MinerButton(buttons,"使用 MinerU…",mode==2);
        if(mode==0){buttons.Children.Remove(local);buttons.Children.Add(local);}
        local.Click+=(s,e)=>{decision=new int[0];win.DialogResult=true;};
        cloud.Click+=(s,e)=>{
            try{decision=MinerLayout.Range(range.Text,pages.Count);if(decision.Length>600){decision=null;tip.Text="一次最多选择 600 页。";return;}win.DialogResult=true;}
            catch(IOException ex){tip.Text=ex.Message;}
        };
        if(win.ShowDialog()!=true||decision==null)throw new OperationCanceledException();return decision;
    }
    static Task<List<PaperPage>> MergeLayout(List<PaperPage> local,List<PaperPage> replacements,CancellationToken ct){
        return Task.Run(()=>{
            var result=local.ToList();
            foreach(var p in replacements){
                ct.ThrowIfCancellationRequested();int i=p.Number-1;
                result[i]=MinerLayout.Complete(local[i],p,i+1<local.Count?local[i+1]:null);
            }
            return result;
        },ct);
    }
    async Task<List<PaperPage>> PreparePaper(string path,PaperSettings opt,bool preview,CancellationToken ct){
        var existing=ReviewedPaper(path,opt);if(existing!=null)return preview?existing.Select(p=>p.Clone()).ToList():existing;
        Action<string> progress=s=>{ct.ThrowIfCancellationRequested();w.Dispatcher.Invoke(()=>{if(runningFile!=null){runningFile.Detail=s;PaintFile(runningFile);}else Label("Progress",s);});};
        var pages=await PaperPage.Read(path,opt,progress,ct,preview);ct.ThrowIfCancellationRequested();
        if(opt.Parser==1)return pages;
        if(opt.Parser==3){
            var picker=new Microsoft.Win32.OpenFileDialog{Title="选择与 "+Path.GetFileName(path)+" 对应的 MinerU 解析结果",Filter="带版面坐标的解析结果|*.zip;*.json"};
            if(picker.ShowDialog(w)!=true)throw new OperationCanceledException();string chosen=picker.FileName;
            if(new FileInfo(chosen).Length>256L*1024*1024)throw new IOException("解析结果超过 256 MB，请单独导入结构化 JSON。");
            progress("正在本机导入解析结果…");
            var imported=await Task.Run(()=>MinerLayout.Read(File.ReadAllBytes(chosen),pages,ct),ct);
            ct.ThrowIfCancellationRequested();
            if(!preview&&!ConfirmDialog("核对解析结果",Path.GetFileName(path)+"  ←  "+Path.GetFileName(chosen)+"\n匹配到 "+imported.Count(p=>p.Miner)+" 页。仅能核对页码和尺寸，请确认两份文件来自同一文档。导入文字将使用已选翻译模型。","确认使用"))throw new OperationCanceledException();
            return await MergeLayout(pages,imported,ct);
        }
        var ids=ChooseEnhancement(path,pages,opt.Parser);if(ids.Length==0)return pages;
        var input=ids.Select(i=>pages[i-1]).ToList();string fileName=Path.GetFileName(path);
        string pageRange="第 "+MinerLayout.Ranges(ids).Replace(",","、").Replace("-","–")+" 页  ·  共 "+ids.Length+" 页";
        progress("检查本机解析记录…");string hash=await Task.Run(()=>miner.Key(input),ct);
        var cached=await Task.Run(()=>miner.Read(hash,input),ct);ct.ThrowIfCancellationRequested();
        if(cached!=null){
            var use=CachedLayoutPrompt(fileName,pageRange).Show();
            if(use==DialogChoice.Primary)return await MergeLayout(pages,cached,ct);
            if(use!=DialogChoice.Secondary)throw new OperationCanceledException();
        }
        if(!miner.Configured&&(!ConfigureMiner(true)||!miner.Configured)){
            if(ConfirmDialog("尚未启用 MinerU","本次未上传任何文档，是否使用内置解析继续？","继续本地解析"))return pages;
            throw new OperationCanceledException();
        }
        while(true){
            ct.ThrowIfCancellationRequested();string model=miner.Settings.Model;
            if(UploadLayoutPrompt(fileName,pageRange,model).Show()!=DialogChoice.Primary)throw new OperationCanceledException();
            progress("正在本机生成选页副本…");
            try{
                var pdf=await Task.Run(()=>MinerApi.SelectedPdf(input,ct),ct);ct.ThrowIfCancellationRequested();
                byte[] file;using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct))using(var api=new MinerApi(miner.Token(),null,miner.Settings.Formulas,miner.Settings.Tables)){
                    deadline.CancelAfter(TimeSpan.FromMinutes(20));
                    file=await api.Parse(pdf,model,progress,deadline.Token);
                }
                progress("正在对齐原文页码与图表…");var parsed=await Task.Run(()=>MinerLayout.Read(file,input,ct),ct);
                ct.ThrowIfCancellationRequested();
                var id=await Task.Run(()=>miner.Key(input),ct);ct.ThrowIfCancellationRequested();
            if(!await Task.Run(()=>miner.Write(id,parsed),ct))Prompt(w,"未能保存解析缓存","本次解析结果仍可使用，下次打开时可能需要重新解析。","知道了").Inform();
                return await MergeLayout(pages,parsed,ct);
            }catch(Exception ex){
                ct.ThrowIfCancellationRequested();
                string message=ex is IOException&&(ex.Message.StartsWith("MinerU")||ex.Message.Contains("Token")||ex.Message.StartsWith("请减少")||ex.Message.StartsWith("选页副本"))?ex.Message:ex is OperationCanceledException?"等待解析结果超时。":"无法完成云端解析，请检查网络、页数和版面结果。";
                var choice=Prompt(w,"MinerU 解析未完成",message,"继续本地解析").Alternative("重新解析")
                    .Note("重新解析前会再次确认上传，可能重复消耗额度。","\uE7BA").SafeDefault().Show();
                if(choice==DialogChoice.Primary)return pages;if(choice!=DialogChoice.Secondary)throw new OperationCanceledException();
                if(message.Contains("Token")&&!ConfigureMiner(true))throw new OperationCanceledException();
            }
        }
    }
}
}
