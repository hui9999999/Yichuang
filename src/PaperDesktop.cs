using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Yichuang {
public partial class Desktop {
    readonly Dictionary<string,List<PaperPage>> reviewedPapers=new Dictionary<string,List<PaperPage>>();
    string[] pdfPaths=new string[0];
    static readonly string[] layouts={"自动分栏","单栏","双栏","三栏"};
    void SetupPaper(){
        var col=Get<ComboBox>("Columns");var format=Get<ComboBox>("PaperFormat");
        col.ItemsSource=layouts;format.ItemsSource=PaperSettings.Formats;col.SelectedIndex=0;format.SelectedIndex=PaperSettings.Spread;
        var mode=Get<ComboBox>("PaperMode");var reviewer=Get<ComboBox>("PaperReviewer");
        var subject=Get<ComboBox>("PaperSubject");subject.ItemsSource=Documents.Subjects;subject.SelectedIndex=0;PrepareMenu(subject);
        On("ImportTerms",()=>TransferTerms(true,Get<TextBox>("PaperTerms")));On("ExportTerms",()=>TransferTerms(false,Get<TextBox>("PaperTerms")));
        On("PaperRead",()=>{if(livePaper!=null||reports.Count>0)ReadingWindow().ShowDialog();});
        mode.ItemsSource=new[]{"快速翻译","学术翻译","精校翻译","智能混合翻译"};mode.SelectedIndex=1;
        reviewer.ItemsSource=new[]{"当前模型审校","使用精译模型审校"};reviewer.SelectedIndex=0;
        mode.SelectionChanged+=(o,e)=>{reviewer.Visibility=mode.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;PaperHint();};
        reviewer.SelectionChanged+=(o,e)=>PaperHint();
        foreach(string key in new[]{"Columns","PaperFormat","PaperFile","PaperMode","PaperReviewer"})PrepareMenu(Get<ComboBox>(key));
        format.SelectionChanged+=(o,e)=>PaperHint();col.SelectionChanged+=(o,e)=>InvalidateReview();
        var scan=Get<CheckBox>("ForceScan");scan.Click+=(o,e)=>InvalidateReview();
        Get<ComboBox>("PaperFile").SelectionChanged+=(o,e)=>PaperHint();;On("PaperPreview",PreviewPaper);SetupMiner();
    }
    void InvalidateReview(){
        bool changed=reviewedPapers.Count!=0;reviewedPapers.Clear();PaperHint();
        if(changed)Label("PaperState","识别设置已改变，将重新解析。可在预览中逐页调整。");
    }
    PaperSettings GetPaper(){
        bool hybrid=Get<ComboBox>("PaperMode").SelectedIndex==3;
        return new PaperSettings{Parser=Get<ComboBox>("PaperParser").SelectedIndex,Hybrid=hybrid,Subject=Get<ComboBox>("PaperSubject").SelectedIndex,Columns=Get<ComboBox>("Columns").SelectedIndex,Format=Get<ComboBox>("PaperFormat").SelectedIndex,Academic=Get<ComboBox>("PaperMode").SelectedIndex!=0,Review=hybrid?2:Get<ComboBox>("PaperMode").SelectedIndex==2?1+Get<ComboBox>("PaperReviewer").SelectedIndex:0,Translator=Scene(FileScene),Reviewer=hybrid||Get<ComboBox>("PaperReviewer").SelectedIndex==1?engine.Preferred:Scene(FileScene),Scan=Checked("ForceScan"),References=Checked("TranslateRefs"),OriginalTerm=Checked("OriginalTerm"),Terms=Get<TextBox>("PaperTerms").Text,Illustrations=Get<ComboBox>("PaperFormat").SelectedIndex==PaperSettings.Spread||Get<ComboBox>("PaperFormat").SelectedIndex==1||Checked("KeepFigures"),Join=Checked("JoinPaper")};}
    static string PaperKey(string path,PaperSettings opt){return path+"|"+File.GetLastWriteTimeUtc(path).Ticks+"|"+opt.Parser+"|"+opt.Columns+"|"+opt.Scan+"|"+Vision.Language;}
    List<PaperPage> ReviewedPaper(string path,PaperSettings opt){List<PaperPage> pages;reviewedPapers.TryGetValue(PaperKey(path,opt),out pages);return pages;}
    void ChoosePaper(){
        int old=Get<ComboBox>("PaperFile").SelectedIndex;
        string previous=old>=0&&old<pdfPaths.Length?pdfPaths[old]:null;
        pdfPaths=selected.Where(IsPdf).ToArray();
        Get<Border>("PaperPanel").Visibility=pdfPaths.Length==0?Visibility.Collapsed:Visibility.Visible;
        Get<StackPanel>("PaperChoice").Visibility=pdfPaths.Length>1?Visibility.Visible:Visibility.Collapsed;
        var box=Get<ComboBox>("PaperFile");box.ItemsSource=pdfPaths.Select((s,i)=>(i+1)+" · "+Path.GetFileName(s)).ToArray();box.SelectedIndex=pdfPaths.Length==0?-1:Math.Max(0,Array.IndexOf(pdfPaths,previous));PaperHint();
    }
    void PaperHint(){
        var opt=GetPaper();int index=Get<ComboBox>("PaperFile").SelectedIndex;
        Label("PaperHelp",opt.Hybrid?(!opt.Translator.Local?"请先切换到本地模型作为初译。":opt.Reviewer==null?"请先在模型管理中设置精译模型。":"本地初译，仅将可疑段落的原文、初译和匹配术语交给 "+opt.Reviewer.Label+" 审校。") :opt.Review>0?"精校会发送原文和初译给"+(opt.Reviewer==null?"所选模型，请先在模型管理中设置精译模型。":(opt.Reviewer.Local?"本地模型 ":"云端模型 ")+opt.Reviewer.DisplayName+"，耗时和调用量增加。") :opt.Format==PaperSettings.Spread?"左侧原页，右侧按原分栏放置译文。保留图表和原文，放不下的段落按编号附于文末。":opt.Format==1?"在原页图像上覆盖译文，放不下的内容按编号附在文末。原图和未翻译区域仍可见。":opt.Format==2||opt.Format==3?"对照 PDF 自带原页，译文过长时自动续页。":opt.Format==7?"纯文本会用页码标记图表位置，无法嵌入图片。":"优先读取文字坐标，扫描页自动识别。复杂图表建议先预览，无需调用翻译模型。");
        var pages=index>=0&&index<pdfPaths.Length?ReviewedPaper(pdfPaths[index],opt):null;
        Label("PaperState",pages==null?"":"已应用预览 · "+Documents.CheckLayout(pages));
        Get<CheckBox>("KeepFigures").Visibility=opt.FixedLayout?Visibility.Collapsed:Visibility.Visible;
        bool fixedContent=pdfPaths.Length>0&&(opt.FixedLayout||opt.Format==2||opt.Format==3);
        bool canChoose=!fixedContent||pdfPaths.Length<selected.Length;
        Get<Border>("OutputChoice").Visibility=canChoose?Visibility.Visible:Visibility.Collapsed;
        Label("OutputHintFile",!fixedContent?"":(opt.Format==1?"原版式 PDF 在原页覆盖译文，仍可能看到原文。":"所选 PDF 格式自带原页，无需另选双语。")+(canChoose?"此选项仅用于其他文件。":""));
        RefreshDestination();
    }
    async void PreviewPaper(){
        int index=Get<ComboBox>("PaperFile").SelectedIndex;if(index<0||fileJob!=null)return;
        var path=pdfPaths[index];var opt=GetPaper();var job=fileJob=new CancellationTokenSource();
        try{
            RefreshFileControls();Btn("Export").Content="取消解析";
            Label("Progress","正在读取 PDF…");Get<TextBlock>("Progress").BringIntoView();
            var key=PaperKey(path,opt);var pages=await PreparePaper(path,opt,true,job.Token);
            job.Token.ThrowIfCancellationRequested();Label("Progress","");
            if(ReviewWindow(pages,path).ShowDialog()==true){reviewedPapers[key]=pages;PaperHint();}
        }catch(OperationCanceledException){Label("Progress","已取消解析。");}catch(Exception e){Label("Progress",job.IsCancellationRequested?"已取消解析":e.Message);}
        finally{fileJob=null;job.Dispose();RefreshModels();RefreshFileControls();}
    }
    static string[] SuggestedTerms(List<PaperPage> pages,int subject){
        var skip=new HashSet<string>("that with this from have which also these they their when than into more such there were been will only each other figure table shown using results between where both first used show some then after over very same those for networked".Split(' '));
        return Documents.DomainTerms(pages,subject).Select(x=>x[0]).Concat(pages.SelectMany(p=>p.Blocks).Where(b=>b.Kind=="正文"&&!b.Exclude).SelectMany(b=>Regex.Matches(b.Raw,@"\b[A-Za-z][A-Za-z0-9-]{2,}\b").Cast<Match>().Select(m=>m.Value)).Where(t=>!skip.Contains(t.ToLowerInvariant())&&(t.Length>5||t.Any(char.IsUpper))).GroupBy(t=>t,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>2).OrderByDescending(g=>g.Count()).Take(30).Select(g=>g.First())).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    Window ReviewWindow(List<PaperPage> pages,string path){
        string name=Path.GetFileName(path),stored;documentTerms.TryGetValue(path,out stored);
        var host=new Window{Owner=w,Title="解析预览   /   "+name,Width=Math.Min(1130,SystemParameters.WorkArea.Width*.95),Height=Math.Min(810,SystemParameters.WorkArea.Height*.94),MinWidth=760,MinHeight=535,WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=w.FontFamily,FontSize=14};
        StyleWindow(host);host.SetResourceReference(Control.BackgroundProperty,"MainSurface");
        var main=new DockPanel{Margin=new Thickness(18)};var surface=new Border{Child=main};surface.SetResourceReference(Border.BackgroundProperty,"MainSurface");host.Content=surface;
        var top=new WrapPanel();DockPanel.SetDock(top,Dock.Top);main.Children.Add(top);
        var foot=new DockPanel{Margin=new Thickness(0,12,0,0)};DockPanel.SetDock(foot,Dock.Bottom);main.Children.Add(foot);
        var grid=new Grid();main.Children.Add(grid);grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.12,GridUnitType.Star)});grid.ColumnDefinitions.Add(new ColumnDefinition());
        var canvas=new Canvas{Width=612,Background=Brushes.White,ClipToBounds=true};var view=new Viewbox{Child=canvas,Stretch=Stretch.Uniform};grid.Children.Add(view);
        var side=new DockPanel{Margin=new Thickness(16,0,0,0)};Grid.SetColumn(side,1);grid.Children.Add(side);
        Func<Panel,string,Button> button=(panel,label)=>{var btn=new Button{Content=label,Margin=new Thickness(0,0,6,6),Padding=new Thickness(11,5,11,5)};panel.Children.Add(btn);return btn;};
        Func<Panel,string[],double,ComboBox> combo=(panel,items,width)=>{var box=new ComboBox{Width=width,ItemsSource=items,SelectedIndex=0,Margin=new Thickness(0,0,8,6)};PrepareMenu(box);panel.Children.Add(box);return box;};
        var back=button(top,"上一页");var status=new TextBlock{Margin=new Thickness(6,9,14,0)};top.Children.Add(status);var next=button(top,"下一页");
        var mode=combo(top,layouts.Concat(new[]{"自定双栏"}).ToArray(),124);mode.SelectedIndex=Get<ComboBox>("Columns").SelectedIndex;var split=new Slider{Width=100,Minimum=20,Maximum=80,Value=50,VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed,AutoToolTipPlacement=System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft};top.Children.Add(split);
        mode.SelectionChanged+=(o,e)=>split.Visibility=mode.SelectedIndex==4?Visibility.Visible:Visibility.Collapsed;
        var reset=button(top,"重新分栏");reset.ToolTip="重新分析当前页，将重置本页修改";
        var risk=button(top,"下一处需检查");risk.IsEnabled=pages.Any(p=>p.Uncertain);
        var note=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,10),FontWeight=FontWeights.SemiBold};DockPanel.SetDock(note,Dock.Top);side.Children.Add(note);
        var tools=new StackPanel();DockPanel.SetDock(tools,Dock.Bottom);side.Children.Add(tools);
        var controls=new WrapPanel{Margin=new Thickness(0,10,0,2)};tools.Children.Add(controls);
        var up=button(controls,"上移");var down=button(controls,"下移");var keep=button(controls,"原样保留");var exclude=button(controls,"排除");var region=button(controls,"框选插图");
        var edit=new TextBox{Height=116,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalContentAlignment=VerticalAlignment.Top};tools.Children.Add(edit);
        var list=new ListBox{BorderThickness=new Thickness(0),Padding=new Thickness(5)};list.SetResourceReference(Control.BackgroundProperty,"Paper");list.SetResourceReference(Control.ForegroundProperty,"Ink");ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);side.Children.Add(list);
        var save=button(foot,"应用预览");save.Style=(Style)w.Resources["Blue"];DockPanel.SetDock(save,Dock.Right);
        var cancel=button(foot,"取消");DockPanel.SetDock(cancel,Dock.Right);cancel.IsCancel=true;
        var subject=GetPaper().Subject;var suggestions=SuggestedTerms(pages,subject);var words=combo(foot,suggestions,146);words.ToolTip="高频候选词，选择后点击加入术语并填写译词";var add=button(foot,"加入术语");add.IsEnabled=suggestions.Length>0;
        var glossary=new TextBox{Text=stored??"",ToolTip="在此确认候选词的译法，应用预览后同步到文件列表中的专属术语。",Height=44,AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};foot.Children.Add(glossary);
        add.Click+=(o,e)=>{
            if(words.SelectedItem==null)return;
            var word=words.SelectedItem.ToString();glossary.Focus();
            if(Documents.Glossary(glossary.Text).Any(t=>string.Equals(t[0],word,StringComparison.OrdinalIgnoreCase)))return;
            glossary.AppendText((glossary.Text.Length==0?"":"\r\n")+word+"="+Documents.TermSuggestion(pages,word,subject));glossary.CaretIndex=glossary.Text.Length;
        };
        int pageIndex=0;bool loading=false,drawing=false;PaperBlock current=null;var boxes=new List<Border>();
        Func<PaperPage> page=()=>pages[pageIndex];Func<PaperBlock,int,string> caption=(b,i)=>(i+1).ToString("00")+"    "+b.ToString().Replace("\n"," ").Replace("\r","");
        Action select=()=>{
            if(loading)return;int i=list.SelectedIndex;current=i<0?null:page().Blocks[i];
            for(int j=0;j<boxes.Count;j++){var border=boxes[j];border.BorderBrush=j==i?Brushes.DodgerBlue:Brushes.SlateGray;border.BorderThickness=new Thickness(j==i?2:1);border.Background=new SolidColorBrush(Color.FromArgb((byte)(j==i?41:4),40,130,220));}
            if(current==null)return;loading=true;edit.Text=current.Raw;edit.IsReadOnly=current.Kind=="插图";loading=false;
            keep.Content=current.Keep?"参与翻译":"原样保留";keep.IsEnabled=current.Kind!="插图";exclude.Content=current.Exclude?"恢复":"排除";up.IsEnabled=i>0;down.IsEnabled=i+1<boxes.Count;list.ScrollIntoView(list.SelectedItem);
        };
        list.SelectionChanged+=(o,e)=>select();edit.TextChanged+=(o,e)=>{if(!loading&&current!=null){current.Raw=edit.Text;((TextBlock)list.SelectedItem).Text=caption(current,list.SelectedIndex);}};
        Action<int> refresh=focus=>{
            loading=true;current=null;drawing=false;region.Content="框选插图";var p=page();edit.Clear();edit.IsReadOnly=true;back.IsEnabled=pageIndex>0;next.IsEnabled=pageIndex+1<pages.Count;
            status.Text=(pageIndex+1)+" / "+pages.Count;note.Text=(p.Miner?"MinerU":p.Ocr?"OCR":"文字层")+"   ·   "+p.Columns+" 栏   ·   "+p.Blocks.Count+" 个区块"+(p.Uncertain?"   ·   建议核对顺序与图表":"");
            canvas.Height=p.Height;canvas.Children.Clear();boxes.Clear();list.Items.Clear();
            var image=new BitmapImage();using(var ms=new MemoryStream(p.Image)){image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=ms;image.EndInit();}image.Freeze();canvas.Children.Add(new Image{Source=image,Width=612,Height=p.Height,Stretch=Stretch.Fill});
            for(int i=0;i<p.Blocks.Count;i++){
                int idx=i;var b=p.Blocks[i];var row=new TextBlock{Text=caption(b,i),TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(4,6,4,6),Opacity=b.Exclude?.45:1};list.Items.Add(row);
                var box=new Border{Width=Math.Max(6,b.Width),Height=Math.Max(6,b.Height),Opacity=b.Exclude?.35:1,Cursor=System.Windows.Input.Cursors.Hand};Canvas.SetLeft(box,b.X);Canvas.SetTop(box,b.Y);boxes.Add(box);canvas.Children.Add(box);
                var num=new TextBlock{Text=(i+1).ToString(),FontSize=11,Padding=new Thickness(3,0,3,0),Background=Brushes.SteelBlue,Foreground=Brushes.White,IsHitTestVisible=false};Canvas.SetLeft(num,Math.Max(0,b.X-19));Canvas.SetTop(num,b.Y);canvas.Children.Add(num);
                box.MouseLeftButtonDown+=(o,e)=>{if(!drawing)list.SelectedIndex=idx;};
            }
            loading=false;list.SelectedIndex=Math.Min(Math.Max(focus,0),p.Blocks.Count-1);select();
        };
        Action<int> move=delta=>{int i=list.SelectedIndex;if(i<0||i+delta<0||i+delta>=page().Blocks.Count)return;var b=current;page().Blocks.RemoveAt(i);page().Blocks.Insert(i+delta,b);refresh(i+delta);};
        up.Click+=(o,e)=>move(-1);down.Click+=(o,e)=>move(1);
        keep.Click+=(o,e)=>{if(current!=null){current.Keep=!current.Keep;refresh(list.SelectedIndex);}};exclude.Click+=(o,e)=>{if(current!=null){current.Exclude=!current.Exclude;refresh(list.SelectedIndex);}};
        back.Click+=(o,e)=>{pageIndex--;refresh(0);};next.Click+=(o,e)=>{pageIndex++;refresh(0);};
        risk.Click+=(o,e)=>{for(int n=1;n<=pages.Count;n++){int j=(pageIndex+n)%pages.Count;if(pages[j].Uncertain){pageIndex=j;refresh(0);break;}}};
        reset.Click+=(o,e)=>{page().Miner=false;page().Analyze(mode.SelectedIndex,split.Value/100);refresh(0);};
        Point start=new Point();Border drag=null;
        region.Click+=(o,e)=>{drawing=!drawing;region.Content=drawing?"取消框选":"框选插图";note.Text=drawing?"在左侧拖出插图范围，框内文字将自动排除。":"点击编号定位区块";};
        canvas.MouseLeftButtonDown+=(o,e)=>{if(!drawing)return;start=e.GetPosition(canvas);canvas.CaptureMouse();drag=new Border{BorderBrush=Brushes.DodgerBlue,BorderThickness=new Thickness(2)};canvas.Children.Add(drag);};
        canvas.MouseMove+=(o,e)=>{if(drag==null)return;var r=new Rect(start,e.GetPosition(canvas));Canvas.SetLeft(drag,r.Left);Canvas.SetTop(drag,r.Top);drag.Width=r.Width;drag.Height=r.Height;};
        canvas.MouseLeftButtonUp+=(o,e)=>{
            if(drag==null)return;canvas.ReleaseMouseCapture();var r=Rect.Intersect(new Rect(start,e.GetPosition(canvas)),new Rect(0,0,612,page().Height));canvas.Children.Remove(drag);drag=null;if(r.Width<8||r.Height<8)return;
            var blocks=page().Blocks;int i=blocks.FindIndex(b=>b.Y>=r.Top);if(i<0)i=blocks.Count;
            foreach(var b in blocks)if(r.Contains(new Point((b.X+b.R)/2,(b.Y+b.B)/2)))b.Exclude=true;
            blocks.Insert(i,new PaperBlock{Kind="插图",Keep=true,X=r.Left,Y=r.Top,R=r.Right,B=r.Bottom});refresh(i);
        };
        save.Click+=(o,e)=>{try{SetFileTerms(path,glossary.Text);host.DialogResult=true;}
            catch(Exception ex){Prompt(host,"请检查专属术语",ex.Message,"知道了").Inform();glossary.Focus();}};refresh(0);return host;
    }
}
}
#if TESTING
namespace Yichuang {
public partial class Desktop {
    async Task CheckFileNotices(){
        string output=Path.Combine(Environment.CurrentDirectory,"sample.pdf");
        if(FileOutcome.From(3,1,0,0,output,true)!=null)throw new Exception("Cancelled task must stay silent");
        var success=FileOutcome.From(1,1,0,0,output,false);
        var mixed=FileOutcome.From(5,3,1,1,output,false);
        var failed=FileOutcome.From(1,0,0,0,output,false);
        var skipped=FileOutcome.From(2,0,2,0,output,false);
        var review=FileOutcome.From(1,1,0,1,output,false);
        if(success.Attention||success.Folder!=Environment.CurrentDirectory||!mixed.Detail.Contains("失败 1")||!mixed.Detail.Contains("跳过 1")||failed.Folder!=null||skipped.Folder!=null||!review.Attention)throw new Exception("File outcome accounting");
        int n=0;
        foreach(var item in new[]{success,mixed,failed,skipped,review}){
            Theme(n%2+1);var box=FileToast(item);box.Opacity=0;box.Show();await Task.Delay(250);
            var h=new System.Windows.Interop.WindowInteropHelper(box).Handle;
            if(box.IsActive||box.ShowActivated||(GetWindowLong(h,-20)&0x08000000)==0)throw new Exception("Unexpected toast focus");
            SaveSelectionPreview((FrameworkElement)box.Content,"notice-"+(n++)+".png");box.Close();
        }
        Theme(1);
    }
    public void PaperUiTest(string path){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;
        w.Loaded+=async(o,e)=>{
            try{
                Theme(1);Page(1);SelectFiles(new[]{Path.GetFullPath(path)});w.UpdateLayout();await Task.Delay(150);SaveSelectionPreview((FrameworkElement)w.Content,"pdf-settings.png");
                await CheckFileNotices();
                var opt=GetPaper();if(!opt.References)throw new Exception("reference titles default");
                Get<CheckBox>("TranslateRefs").IsChecked=false;if(GetPaper().References)throw new Exception("reference switch");
                Get<CheckBox>("TranslateRefs").IsChecked=true;
                var pages=await PaperPage.Read(path,opt,s=>{},CancellationToken.None);
                Get<ComboBox>("PaperMode").SelectedIndex=3;
                if(!GetPaper().Hybrid||GetPaper().Review!=2)throw new Exception("hybrid choice");
                Get<ComboBox>("PaperMode").SelectedIndex=1;
                var copy=pages.Select(p=>p.Clone()).ToList();
                var doc=new Documents(engine,"简体中文",true,x=>{},CancellationToken.None){OutputPages=copy,Results=Documents.Plan(copy,opt)};
                foreach(var t in doc.Results)t.Set(t.Source);
                if(GetPaper().Format!=PaperSettings.Spread||Get<Border>("OutputChoice").Visibility!=Visibility.Collapsed||!Get<TextBlock>("OutputHintFile").Text.Contains("自带原页"))throw new Exception("Spread choice");
                AttachReader(doc,path);doc.PageDone(copy[0],copy.Count);
                var reader=ReadingWindow();reader.Opacity=0;reader.ShowInTaskbar=false;reader.ShowActivated=false;reader.Show();await Task.Delay(120);
                var menu=(WrapPanel)((DockPanel)reader.Content).Children[0];var turn=(Button)menu.Children[3];
                if(reader.Title!="译文预览"||(string)Btn("PaperRead").Content!="译文预览"||(string)((Button)menu.Children[7]).Content!="原文对照")throw new Exception("Preview mode");
                if(turn.IsEnabled||((Button)menu.Children[8]).IsEnabled)throw new Exception("Premature page or edit");
                doc.PageDone(copy[1],copy.Count);if(!turn.IsEnabled)throw new Exception("Progressive pages");
                turn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(((ComboBox)menu.Children[2]).SelectedIndex!=1)throw new Exception("Page change");
                ((Button)menu.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                string[] stored=File.Exists("spread-values.txt")?File.ReadAllLines("spread-values.txt"):new string[0];
                if(stored.Length==doc.Results.Count)for(int j=0;j<stored.Length;j++)doc.Results[j].Set(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(stored[j])));
                AddReport(path,doc);livePaper=null;RefreshReader();await Task.Delay(180);reader.UpdateLayout();SaveSelectionPreview((FrameworkElement)reader.Content,"reading.png");
                if(!((Button)menu.Children[8]).IsEnabled)throw new Exception("Missing edit");
                ((Button)menu.Children[7]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if((string)((Button)menu.Children[7]).Content!="仅看译文")throw new Exception("Comparison mode");
                ((Button)menu.Children[6]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));reader.Close();
                var report=ReportWindow();report.Opacity=0;report.ShowActivated=false;report.ShowInTaskbar=false;report.Show();await Task.Delay(130);report.UpdateLayout();SaveSelectionPreview((FrameworkElement)report.Content,"report.png");
                var reportRoot=(DockPanel)((Border)report.Content).Child;
                var pick=(ComboBox)((StackPanel)reportRoot.Children[0]).Children[2];
                var draft=(TextBox)((Grid)reportRoot.Children[2]).Children[1];
                var apply=(Button)((WrapPanel)reportRoot.Children[1]).Children[1];
                var entries=doc.Results.Where(t=>t.Source.Length>0&&(t.Warning!=null||!t.Block.Keep)).OrderByDescending(t=>t.Warning!=null).ToList();
                int index=entries.FindIndex(t=>!t.Block.Keep&&t.Source.Length>30&&t.Warning==null);
                if(index<0||pick.Items.Count<2)throw new Exception("Missing report entries");
                pick.SelectedIndex=index;string revised=entries[index].Source+" test";draft.Text=revised;
                pick.SelectedIndex=(index+1)%pick.Items.Count;pick.SelectedIndex=index;
                if(draft.Text!=revised)throw new Exception("Report draft lost on selection change");
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(entries[index].Value!=revised||pick.SelectedIndex!=index)throw new Exception("Report edits not applied");
                draft.Text="unsaved";report.Close();
                var reopened=ReportWindow();var reopenedRoot=(DockPanel)((Border)reopened.Content).Child;
                ((ComboBox)((StackPanel)reopenedRoot.Children[0]).Children[2]).SelectedIndex=index;
                if(((TextBox)((Grid)reopenedRoot.Children[2]).Children[1]).Text!="unsaved")throw new Exception("Report draft lost on close");
                reopened.Close();
                var win=ReviewWindow(pages,"Sample");win.Opacity=0;win.ShowActivated=false;win.ShowInTaskbar=false;win.Show();await Task.Delay(250);win.UpdateLayout();SaveSelectionPreview((FrameworkElement)win.Content,"pdf-preview.png");
                var main=(DockPanel)((Border)win.Content).Child;var grid=(Grid)main.Children[2];var side=(DockPanel)grid.Children[1];var tools=(StackPanel)side.Children[1];var controls=(WrapPanel)tools.Children[0];var list=(ListBox)side.Children[2];
                list.SelectedIndex=5;((TextBox)tools.Children[1]).Text="edited";
                ((Button)controls.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));((Button)controls.Children[3]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(pages[0].Blocks[6].Raw!="edited"||!pages[0].Blocks[6].Exclude)throw new Exception("preview edit / reorder / exclude");
                var top=(WrapPanel)main.Children[0];((Button)top.Children[5]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((Button)top.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));((Button)top.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Theme(2);win.Width=810;win.Height=550;win.UpdateLayout();await Task.Delay(180);SaveSelectionPreview((FrameworkElement)win.Content,"pdf-dark.png");win.Close();
            }catch(Exception ex){File.WriteAllText("test-error.txt",ex.ToString());Environment.ExitCode=1;}finally{Quit();}
        };Run();
    }
}
}
#endif




