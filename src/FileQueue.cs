using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path=System.IO.Path;
namespace Yichuang {
public partial class Desktop {
    enum FileStage { Waiting, Parsing, Translating, Done, Review, Failed, Cancelled }
    sealed class FileTask {
        internal string Source,Output,Custom,Info,Detail,Summary;
        internal FileStage Stage;
        internal double Fraction;
        internal readonly Stopwatch Time=new Stopwatch();
        internal TextBlock Meta,State,Note;
        internal Button Terms,More;
        internal Border Row;
        internal Ellipse Dot;
        internal WrapPanel Actions;
        internal ProgressBar Meter;
        internal bool Saved {get{return Stage==FileStage.Done||Stage==FileStage.Review;}}
        internal bool Active {get{return Stage==FileStage.Parsing||Stage==FileStage.Translating;}}
    }
    readonly Dictionary<string,FileTask> fileTasks=new Dictionary<string,FileTask>(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim fileInfoSlot=new SemaphoreSlim(2);
    string outputFolder;
    FileTask runningFile;
    string batchPosition="";
    void SetupFileQueue(Preferences p){
        Get<CheckBox>("Recover").IsChecked=p.RecoverFiles;
        BindPreference("Recover",(prefs,v)=>prefs.RecoverFiles=v,v=>RecoveryHint());RecoveryHint();
        On("ClearRecovery",ClearRecovery);
        On("Pick",()=>{
            var d=new Microsoft.Win32.OpenFileDialog{Multiselect=true,Filter="文档和字幕|"+string.Join(";",Documents.Extensions.Select(ext=>"*"+ext))};
            if(d.ShowDialog(w)==true)SelectFiles(d.FileNames);
        });
        var page=Get<Grid>("Page1");
        page.PreviewDrop+=(o,e)=>{
            if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
            Get<Border>("Drop").SetResourceReference(Border.BackgroundProperty,"Paper");e.Handled=true;var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(paths!=null)SelectFiles(paths);
        };
        On("ClearQueue",()=>{
            if(selected.Any(s=>documentTerms.ContainsKey(s))||reviewedPapers.Count>0||reports.Count>0||!string.IsNullOrWhiteSpace(Get<TextBox>("PaperTerms").Text))
                if(!ConfirmDialog("清空文件列表？","将移除本批共用术语、文件专属术语、解析调整和预览。不会删除原文件、已保存的译文或续译进度。","清空列表",w,true))return;
            Get<TextBox>("PaperTerms").Clear();SetQueue(new string[0]);
        });
        On("ChangeOutput",OutputMenu);
        On("Export",()=>{if(fileJob!=null)fileJob.Cancel();else StartFiles(null);});
        On("PauseFile",()=>{paused=!paused;Btn("PauseFile").Content=paused?"继续":"暂停";Btn("PauseFile").Tag=paused?"\uE768":"\uE769";if(runningFile!=null)PaintFile(runningFile);});
    }
    void RecoveryHint(){Label("RecoveryHint",Checked("Recover")?"本机加密保存，完成后自动清除":"已关闭，不读取或写入进度");}
    static string[] ResumeFiles(string dir){
        if(!Directory.Exists(dir))return new string[0];
        return Directory.GetFiles(dir,"*.resume").Where(f=>System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f),@"^[0-9A-F]{64}\.resume$")).ToArray();
    }
    void ClearRecovery(){
        if(fileJob!=null)return;
        var items=ResumeFiles(Path.Combine(Bridge.Folder,"Recovery"));
        if(items.Length==0){Label("Progress","没有可清除的续译进度。");return;}
        if(!ConfirmDialog("清除全部续译进度？","本机所有文件的 "+items.Length+" 份未完成进度将被删除，包括未在列表中的文件。原文件和已经保存的译文不受影响。","清除全部进度",w,true))return;
        foreach(var item in items)File.Delete(item);
        Label("Progress","已清除本机续译进度。");
    }
    void SelectFiles(string[] paths){
        if(fileJob!=null)return;
        var valid=paths.Where(p=>File.Exists(p)&&Documents.Extensions.Contains(Path.GetExtension(p).ToLowerInvariant())).Select(Path.GetFullPath);
        var all=selected.Concat(valid).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(all.Length==selected.Length){Status("文件已在列表中，或格式不受支持。",false);return;}
        SetQueue(all);
    }
    void SetQueue(string[] next){
        if(fileJob!=null)return;
        var keep=new HashSet<string>(next,StringComparer.OrdinalIgnoreCase);
        foreach(string path in selected.Where(s=>!keep.Contains(s))){
            documentTerms.Remove(path);fileTasks.Remove(path);
            reports.RemoveAll(r=>r.SourcePath==path);
            foreach(var key in reviewedPapers.Keys.Where(k=>k.StartsWith(path+"|",StringComparison.OrdinalIgnoreCase)).ToList())reviewedPapers.Remove(key);
        }
        selected=next;
        if(next.Length==0)outputFolder=null;
        var queue=Get<StackPanel>("Queue");queue.Children.Clear();
        foreach(string path in next){
            FileTask item;bool added=!fileTasks.TryGetValue(path,out item);
            if(added)item=fileTasks[path]=new FileTask{Source=path,Info=Path.GetExtension(path).TrimStart('.').ToUpperInvariant()};
            BuildFileRow(item,next.Length>1);queue.Children.Add(item.Row);
            if(added)ReadFileInfo(item);
        }
        Label("DropHeading",next.Length==0?"拖入文件开始翻译":next.Length==1?"翻译文件":"翻译文件  ·  "+next.Length);
        Btn("Pick").Content=next.Length==0?"选择文件":"添加文件";
        Get<TextBlock>("DropInfo").Visibility=next.Length==0?Visibility.Visible:Visibility.Collapsed;
        Btn("ClearQueue").Visibility=Get<Border>("FileBar").Visibility=Get<Border>("FileOutput").Visibility=next.Length>0?Visibility.Visible:Visibility.Collapsed;
        Get<ProgressBar>("FileProgress").Visibility=Visibility.Collapsed;Label("Progress","");
        ChoosePaper();RefreshFileControls();
    }
    async void ReadFileInfo(FileTask item){
        string source=item.Source,info=item.Info;
        await fileInfoSlot.WaitAsync();
        try{
            FileTask current;if(!fileTasks.TryGetValue(source,out current)||current!=item)return;
            await Task.Run(()=>{
                try{
                    long n=new FileInfo(source).Length;
                    info+="   ·   "+(n<1024?n+" B":n<1048576?(n/1024d).ToString("0.#")+" KB":(n/1048576d).ToString("0.#")+" MB");
                    if(Path.GetExtension(source).Equals(".pdf",StringComparison.OrdinalIgnoreCase))
                        using(var pdf=UglyToad.PdfPig.PdfDocument.Open(source))info+="   ·   "+pdf.NumberOfPages+" 页";
                }catch(Exception){ /* Metadata is optional; parsing errors belong to the translation step. */ }
            });
            if(fileTasks.TryGetValue(source,out current)&&current==item){item.Info=info;item.Meta.Text=info;}
        }finally{fileInfoSlot.Release();}
    }
    void MoveFile(FileTask item,FileTask targetFile){
        if(fileJob!=null||item==targetFile)return;
        var list=selected.ToList();int at=list.IndexOf(targetFile.Source);
        if(at<0||!list.Remove(item.Source))return;list.Insert(at,item.Source);SetQueue(list.ToArray());
    }
    void WireReorder(FileTask item,FrameworkElement grip){
        Point? origin=null;grip.Cursor=Cursors.SizeAll;grip.ToolTip="拖动调整顺序";
        grip.MouseLeftButtonDown+=(o,e)=>origin=e.GetPosition(w);
        grip.MouseLeave+=(o,e)=>{if(e.LeftButton!=MouseButtonState.Pressed)origin=null;};
        grip.MouseMove+=(o,e)=>{
            if(fileJob!=null||e.LeftButton!=MouseButtonState.Pressed||!origin.HasValue||(e.GetPosition(w)-origin.Value).Length<4)return;
            origin=null;DragDrop.DoDragDrop(grip,new DataObject(typeof(FileTask),item),DragDropEffects.Move);
        };
        item.Row.AllowDrop=true;
        item.Row.DragOver+=(o,e)=>{if(e.Data.GetDataPresent(typeof(FileTask))){e.Effects=DragDropEffects.Move;e.Handled=true;item.Row.SetResourceReference(Border.BackgroundProperty,"Hover");}};
        item.Row.DragLeave+=(o,e)=>item.Row.Background=Brushes.Transparent;
        item.Row.Drop+=(o,e)=>{
            item.Row.Background=Brushes.Transparent;var source=e.Data.GetData(typeof(FileTask)) as FileTask;
            if(source!=null){e.Handled=true;MoveFile(source,item);}
        };
    }
    Button FileAction(string text,Action action){
        var button=new Button{Content=text,Style=(Style)w.Resources["Flat"],FocusVisualStyle=null,Padding=new Thickness(8,4,8,4),MinHeight=30,FontSize=13};
        button.SetResourceReference(Control.ForegroundProperty,"Accent");button.Click+=(o,e)=>{try{action();}catch(Exception ex){Error(ex);}};return button;
    }
    TextBlock FileCaption(string text){
        var block=new TextBlock{Text=text,VerticalAlignment=VerticalAlignment.Center,FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis};
        block.SetResourceReference(TextBlock.ForegroundProperty,"Muted");return block;
    }
    void BuildFileRow(FileTask item,bool multi){
        var body=new StackPanel();var row=item.Row=new Border{Child=body,BorderThickness=new Thickness(0,1,0,0),Margin=new Thickness(0,9,0,0),Padding=new Thickness(0,10,0,1),Background=Brushes.Transparent};
        row.SetResourceReference(Border.BorderBrushProperty,"Divider");var line=new DockPanel();body.Children.Add(line);
        var icon=FileCaption(multi?"\uE700":"\uE8A5");icon.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");icon.FontSize=multi?14:21;
        var tile=new Border{Child=icon,CornerRadius=new CornerRadius(9),Padding=new Thickness(multi?5:10),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)};
        if(multi)WireReorder(item,tile);else {tile.SetResourceReference(Border.BackgroundProperty,"Selected");icon.SetResourceReference(TextBlock.ForegroundProperty,"Accent");}
        line.Children.Add(tile);
        item.More=FileAction("⋯",()=>FileMenu(item));item.More.FontSize=20;item.More.ToolTip="更多操作";item.More.SetResourceReference(Control.ForegroundProperty,"Muted");
        DockPanel.SetDock(item.More,Dock.Right);line.Children.Add(item.More);
        var status=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(16,0,8,0),MinWidth=72};
        item.Dot=new Ellipse{Width=7,Height=7,Margin=new Thickness(0,0,8,0)};status.Children.Add(item.Dot);item.State=FileCaption("");status.Children.Add(item.State);
        DockPanel.SetDock(status,Dock.Right);line.Children.Add(status);
        item.Terms=FileAction("",()=>{if(fileJob==null)EditFileTerms(item.Source);});item.Terms.Width=118;
        DockPanel.SetDock(item.Terms,Dock.Right);line.Children.Add(item.Terms);
        var title=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)};line.Children.Add(title);
        title.Children.Add(new TextBlock{Text=Path.GetFileName(item.Source),ToolTip=item.Source,FontWeight=FontWeights.SemiBold,FontSize=multi?14:16,TextTrimming=TextTrimming.CharacterEllipsis});
        item.Meta=FileCaption(item.Info);item.Meta.FontSize=12;item.Meta.Margin=new Thickness(0,3,0,0);title.Children.Add(item.Meta);
        item.Meter=new ProgressBar{Height=3,Maximum=1,Margin=new Thickness(0,9,0,0),BorderThickness=new Thickness(0)};
        item.Meter.SetResourceReference(Control.ForegroundProperty,"Accent");item.Meter.SetResourceReference(Control.BackgroundProperty,"Selected");body.Children.Add(item.Meter);
        item.Note=FileCaption("");item.Note.Margin=new Thickness(0,6,0,0);body.Children.Add(item.Note);
        item.Actions=new WrapPanel{Margin=new Thickness(-8,3,0,0)};body.Children.Add(item.Actions);
        RefreshFileTerms(item.Source);PaintFile(item);
    }
    void RefreshFileTerms(string path){
        FileTask item;if(!fileTasks.TryGetValue(path,out item))return;
        string text;int count=documentTerms.TryGetValue(path,out text)?Documents.Glossary(text).Count():0;
        item.Terms.Content=count==0?"＋ 添加术语":"专属术语 "+count+" 条";item.Terms.ToolTip="仅用于此文件，优先于本批和个人术语";
    }
    void PaintFile(FileTask item){
        var stage=item.Stage;bool busy=item.Active;
        string state=busy?(paused?"已暂停":stage==FileStage.Parsing?"解析中":"翻译中"):stage==FileStage.Done?"已完成":stage==FileStage.Review?"待核对":stage==FileStage.Failed?"失败":stage==FileStage.Cancelled?"已取消":"待翻译";
        item.State.Text=state;
        if(stage==FileStage.Done)item.Dot.Fill=Brushes.MediumSeaGreen;
        else if(stage==FileStage.Failed)item.Dot.Fill=Brushes.IndianRed;
        else if(stage==FileStage.Review||busy&&paused)item.Dot.Fill=Brushes.DarkOrange;
        else item.Dot.SetResourceReference(Shape.FillProperty,busy?"Accent":"Muted");
        item.Meter.Visibility=busy?Visibility.Visible:Visibility.Collapsed;item.Meter.IsIndeterminate=stage==FileStage.Parsing&&!paused;item.Meter.Value=item.Fraction;
        var elapsed=item.Time.Elapsed;
        string time=elapsed.TotalMinutes<1?elapsed.TotalSeconds.ToString("0.#")+" 秒":(int)elapsed.TotalMinutes+" 分 "+elapsed.Seconds+" 秒";
        string detail=(busy&&stage!=FileStage.Parsing?Math.Floor(item.Fraction*100)+"%   ·   ":"")+time+(string.IsNullOrEmpty(item.Detail)?"":"   ·   "+item.Detail);
        item.Note.Visibility=stage==FileStage.Waiting?Visibility.Collapsed:Visibility.Visible;
        item.Note.Text=detail;item.Note.ToolTip=item.Saved?item.Output+(string.IsNullOrEmpty(item.Summary)?"":Environment.NewLine+item.Summary):detail;
        if(busy&&runningFile==item)Label("Progress",batchPosition+state+"   ·   "+detail+"   ·   "+Path.GetFileName(item.Source));
    }
    void FileMenu(FileTask item){
        var menu=TermMenu();string path=item.Source;
        if(fileJob==null){
            TermCommand(menu,"设置专属术语",()=>EditFileTerms(path));
            TermCommand(menu,"自定义译文文件名…",()=>CustomOutput(item));
            if(item.Custom!=null)TermCommand(menu,"恢复默认文件名",()=>{item.Custom=null;RefreshDestination();});
        }
        TermCommand(menu,"查看原文件",()=>OpenFile(path));TermCommand(menu,"打开原文件所在文件夹",()=>OpenFile(Path.GetDirectoryName(path)));
        if(fileJob==null){
            if(item.Saved)TermCommand(menu,"重新翻译此文件",()=>StartFiles(item));
            TermCommand(menu,"移出列表",()=>{
                if((documentTerms.ContainsKey(path)||reports.Any(r=>r.SourcePath==path)||reviewedPapers.Keys.Any(k=>k.StartsWith(path+"|",StringComparison.OrdinalIgnoreCase)))&&!ConfirmDialog("移出此文件？","将移除该文件的专属术语、解析调整和预览，不会删除磁盘上的文件。","移出列表",w,true))return;
                SetQueue(selected.Where(p=>p!=path).ToArray());
            });
        }
        OpenTermMenu(item.More,menu);
    }
    static void OpenFile(string path){
        if(!File.Exists(path)&&!Directory.Exists(path))throw new IOException("文件或文件夹已移动或删除。");
        Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
    }
    void FileActions(FileTask item){
        var panel=item.Actions;panel.Children.Clear();panel.Visibility=Visibility.Collapsed;
        if(item.Saved){
            var report=fileJob==null?reports.Find(r=>r.SourcePath==item.Source):null;
            if(report!=null)panel.Children.Add(FileAction("译文预览",()=>ReadingWindow(report).ShowDialog()));
            panel.Children.Add(FileAction("打开译文",()=>OpenFile(item.Output)));
            panel.Children.Add(FileAction("打开文件夹",()=>OpenFile(Path.GetDirectoryName(item.Output))));
            if(report!=null)panel.Children.Add(FileAction("质量报告",()=>ReportWindow(report).ShowDialog()));
        }else if(fileJob==null&&(item.Stage==FileStage.Failed||item.Stage==FileStage.Cancelled))panel.Children.Add(FileAction(item.Stage==FileStage.Failed?"重试此文件":"继续此文件",()=>StartFiles(item)));
        if(panel.Children.Count>0)panel.Visibility=Visibility.Visible;
    }
}
}
