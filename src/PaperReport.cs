using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
namespace Yichuang {
public partial class Desktop {
    readonly Dictionary<string,string> documentTerms=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    void TransferTerms(bool import,TextBox box){
        var owner=Window.GetWindow(box)??w;const string filter="UTF-8 词库|*.txt";
        try{
            if(import){
                var dialog=new Microsoft.Win32.OpenFileDialog{Filter=filter};if(dialog.ShowDialog(owner)!=true)return;
                if(new FileInfo(dialog.FileName).Length>512000)throw new IOException("请选择小于 500 KB 的词库。");
                string text=File.ReadAllText(dialog.FileName,new System.Text.UTF8Encoding(false,true));
                if(!Documents.Glossary(text).Any())throw new IOException("没有有效的词条，请按每行 原词=译词 填写。");
                box.Text=string.Join(Environment.NewLine,Documents.Glossary(box.Text+"\n"+text).Select(t=>t[0]+"="+t[1]));
            }else{
                var dialog=new Microsoft.Win32.SaveFileDialog{Filter=filter,FileName="文档词库.txt"};
                if(dialog.ShowDialog(owner)==true)File.WriteAllText(dialog.FileName,box.Text);
            }
        }catch(Exception e){Prompt(owner,"词库操作失败",e.Message,"知道了").Inform();}
    }
    sealed class PaperReport {
        internal string SourcePath,Name,Language,Domain;
        internal List<Documents.Passage> Items,ReviewOrder;
        internal readonly Dictionary<Documents.Passage,string> Drafts=new Dictionary<Documents.Passage,string>();
        internal List<PaperPage> Pages;
        internal int Format,Total;
        internal bool Both;
    }
    readonly List<PaperReport> reports=new List<PaperReport>();
    void AddReport(string path,Documents docs){
        reports.Add(new PaperReport{SourcePath=path,Name=Path.GetFileName(path),Language=docs.Language,Domain=docs.PaperDomain,Items=docs.Results,Pages=docs.OutputPages,Format=docs.Paper.Format,Both=docs.Bilingual});
    }
    Window ReportWindow(PaperReport selectedReport=null,Documents.Passage selectedItem=null){
        var host=new Window{Owner=w,Title="翻译质量报告",Width=Math.Min(920,SystemParameters.WorkArea.Width*.94),Height=Math.Min(680,SystemParameters.WorkArea.Height*.93),MinWidth=540,MinHeight=440,WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=w.FontFamily,FontSize=14};
        StyleWindow(host);host.SetResourceReference(Control.BackgroundProperty,"MainSurface");
        var root=new DockPanel{Margin=new Thickness(22)};var panel=new Border{Child=root};panel.SetResourceReference(Border.BackgroundProperty,"MainSurface");host.Content=panel;
        var header=new StackPanel();DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        var files=new ComboBox{ItemsSource=reports.Select((r,i)=>(i+1)+" · "+r.Name).ToArray()};PrepareMenu(files);header.Children.Add(files);
        var stats=new TextBlock{FontSize=15,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12)};header.Children.Add(stats);
        var pick=new ComboBox();PrepareMenu(pick);header.Children.Add(pick);
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,8)};message.SetResourceReference(TextBlock.ForegroundProperty,"Accent");header.Children.Add(message);
        var footer=new WrapPanel{Margin=new Thickness(0,15,0,0)};DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var retry=new Button{Content="重译此段",Style=Btn("Quit").Style,ToolTip="仅重译当前段落，使用全局模型"};footer.Children.Add(retry);
        var apply=new Button{Content="应用修改",Margin=new Thickness(10,0,10,0),Style=Btn("Quit").Style};footer.Children.Add(apply);
        var save=new Button{Content="另存修订版",Style=Btn("Export").Style};footer.Children.Add(save);
        var image=new Button{Content="查看原图",Margin=new Thickness(10,0,0,0),Style=Btn("Quit").Style};footer.Children.Add(image);
        var grid=new Grid();root.Children.Add(grid);grid.RowDefinitions.Add(new RowDefinition());grid.RowDefinitions.Add(new RowDefinition());
        var original=new TextBox{IsReadOnly=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(12),VerticalContentAlignment=VerticalAlignment.Top};grid.Children.Add(original);
        var draft=new TextBox{AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,0),Padding=new Thickness(12),VerticalContentAlignment=VerticalAlignment.Top};Grid.SetRow(draft,1);grid.Children.Add(draft);
        PaperReport doc=null;Documents.Passage item=null;List<Documents.Passage> rows=null;CancellationTokenSource pending=null;
        image.Click+=(o,e)=>{
            if(item==null)return;
            var stack=new StackPanel{Margin=new Thickness(14)};
            foreach(var part in item.Parts){
                var page=doc.Pages.FirstOrDefault(p=>p.Blocks.Contains(part))??item.Page;
                var bytes=page.Crop(part);if(bytes==null)continue;
                var bmp=new BitmapImage();using(var stream=new MemoryStream(bytes)){bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;bmp.StreamSource=stream;bmp.EndInit();}bmp.Freeze();
                stack.Children.Add(new TextBlock{Text="第 "+page.Number+" 页",Margin=new Thickness(0,10,0,6)});
                stack.Children.Add(new Image{Source=bmp,Stretch=System.Windows.Media.Stretch.Uniform,MaxWidth=880});
            }
            var viewer=new Window{Owner=host,Title="原文截图",Width=host.ActualWidth*.94,Height=host.ActualHeight*.9,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
            StyleWindow(viewer);viewer.SetResourceReference(Control.BackgroundProperty,"MainSurface");viewer.ShowDialog();
        };
        Action remember=()=>{if(item!=null&&draft.Text!=item.Value)doc.Drafts[item]=draft.Text;else if(item!=null)doc.Drafts.Remove(item);};
        Action statsUpdate=()=>stats.Text=doc.Pages.Count+" 页 · "+Documents.Summary(doc.Items);
        Action load=()=>{
            remember();int n=pick.SelectedIndex;item=n<0?null:rows[n];
            original.Text=item==null?"":item.Source;string edited;draft.Text=item==null?"":doc.Drafts.TryGetValue(item,out edited)?edited:item.Value;image.IsEnabled=item!=null;
            retry.IsEnabled=apply.IsEnabled=draft.IsEnabled=item!=null&&!item.Block.Keep;
            message.Text=item==null?"未发现可检查的段落。":(item.Warning??"未检测到异常")+(item.Block.Keep?" · 原样保留":" · 下方可编辑，应用后另存为新文件。");
        };
        pick.SelectionChanged+=(o,e)=>load();
        files.SelectionChanged+=(o,e)=>{
            if(files.SelectedIndex<0)return;remember();item=null;doc=reports[files.SelectedIndex];statsUpdate();
            if(doc.ReviewOrder==null)doc.ReviewOrder=doc.Items.Where(t=>t.Source.Length>0&&(t.Warning!=null||!t.Block.Keep)).OrderByDescending(t=>!t.Block.Keep&&(t.Partial||t.Value==t.Source)).ThenByDescending(t=>t.Warning!=null).ToList();
            rows=doc.ReviewOrder;
            pick.ItemsSource=rows.Select((t,i)=>(i+1)+" · 第 "+t.Page.Number+" 页 · "+(t.Partial?"部分翻译":!t.Block.Keep&&t.Value==t.Source?"保留原文":t.Warning==null?t.Block.Kind:"待核对")+"   "+Truncate(t.Source,55)).ToArray();pick.SelectedIndex=rows.Count>0?0:-1;load();
        };
        files.SelectedIndex=Math.Max(0,reports.IndexOf(selectedReport));
        if(selectedItem!=null&&rows.Contains(selectedItem))pick.SelectedIndex=rows.IndexOf(selectedItem);
        Action<bool> busy=b=>{files.IsEnabled=pick.IsEnabled=save.IsEnabled=apply.IsEnabled=draft.IsEnabled=!b;if(b)retry.IsEnabled=true;retry.Content=b?"取消重译":"重译此段";};
        host.Closed+=(o,e)=>{remember();if(pending!=null)pending.Cancel();};
        retry.Click+=async(o,e)=>{
            if(pending!=null){pending.Cancel();return;}
            var model=Scene(FileScene);
            if(!model.Local&&!ConfirmDialog("使用云端模型重译？","仅发送选中段落的原文及匹配术语到 "+new Uri(model.Endpoint).Authority+"（"+model.Model+"），可能产生费用。","发送并重译",host))return;
            var job=pending=new CancellationTokenSource();busy(true);message.Text="正在重译 · "+model.Label;
            try{
                var result=await engine.Translate(item.ModelText,doc.Language,0,job.Token,profile:model,scoped:true,style:"学术论文",fresh:true,paperTerms:item.Hint,domain:doc.Domain);
                job.Token.ThrowIfCancellationRequested();
                result=Documents.CleanPaperResult(item.ModelText,result);
                if(Documents.Risk(item.ModelText,result,Engine.Direction(item.ModelText,doc.Language)))message.Text="重译未通过检查，已保留原译文。";
                else{draft.Text=item.Restore(result);message.Text="请确认新译文，点击应用修改后再另存。";}
            }catch(OperationCanceledException){message.Text="已取消重译。";}catch(Exception ex){message.Text=ex.Message;}
            finally{pending=null;job.Dispose();busy(false);}
        };
        apply.Click+=(o,e)=>{
            if(string.IsNullOrWhiteSpace(draft.Text)){message.Text="译文不能为空。";return;}
            if(!Documents.Intact(item.Source,draft.Text)){
                if(!item.Source.Contains("□")&&!(item.Warning??"").Contains("原图")){message.Text="数字或公式与原文不一致，请核对后再应用。";return;}
                if(!ConfirmDialog("应用修订后的公式？","数字或公式与提取的原文不一致，请先对照原图核实。应用后仍会保留原图提示。","应用修订",host))return;
            }
            if(item.Value!=draft.Text){item.Reviewed=false;item.Partial=false;}
            item.Set(draft.Text);doc.Drafts.Remove(item);if(!item.Source.Contains("□")&&!(item.Warning??"").Contains("原图"))item.Warning=null;
            if(item.Warning==null){
                int at=pick.SelectedIndex;var choices=((string[])pick.ItemsSource).ToArray();choices[at]=choices[at].Replace("· 待核对   ","· 已确认   ").Replace("· 部分翻译   ","· 已确认   ").Replace("· 保留原文   ","· 已确认   ");pick.ItemsSource=choices;pick.SelectedIndex=at;
            }
            statsUpdate();message.Text="已应用到报告，点击另存修订版导出。";
        };
        save.Click+=async(o,e)=>{
            remember();var outstanding=rows.FirstOrDefault(t=>doc.Drafts.ContainsKey(t));
            if(outstanding!=null){pick.SelectedIndex=rows.IndexOf(outstanding);message.Text="此段修改尚未应用，请先点击应用修改。";return;}
            string ext=PaperSettings.Extensions[doc.Format];var dialog=new Microsoft.Win32.SaveFileDialog{Filter="修订版|*"+ext,DefaultExt=ext,FileName=Path.GetFileNameWithoutExtension(doc.Name)+".修订"+ext};
            if(dialog.ShowDialog(host)!=true)return;
            string path=dialog.FileName,temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            if(File.Exists(path)){message.Text="请选择未使用的文件名。";return;}
            var job=pending=new CancellationTokenSource();busy(true);retry.Content="取消导出";message.Text="正在导出…";
            try{
                await Task.Run(()=>PaperExport.Save(temp,doc.Pages,doc.Items,new PaperSettings{Format=doc.Format},doc.Both,job.Token));
                job.Token.ThrowIfCancellationRequested();File.Move(temp,path);message.Text="已保存到 "+path;
            }catch(OperationCanceledException){message.Text="已取消导出。";}catch(Exception ex){message.Text=ex.Message;}
            finally{pending=null;job.Dispose();busy(false);if(item==null||item.Block.Keep)retry.IsEnabled=apply.IsEnabled=draft.IsEnabled=false;try{File.Delete(temp);}catch(IOException){}}
        };
        return host;
    }
}
}
