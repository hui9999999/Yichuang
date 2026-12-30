using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Yichuang {
public partial class Desktop {
    PaperReport livePaper;
    event Action ReaderChanged;
    void RefreshReader(){
        Btn("PaperRead").Visibility=livePaper!=null?Visibility.Visible:Visibility.Collapsed;
        if(ReaderChanged!=null)ReaderChanged();
    }
    void AttachReader(Documents docs,string path){
        // A page is published only once all its passages have been assigned. The
        // worker never writes to that page again; editing waits for job completion.
        docs.PageDone=(page,total)=>w.Dispatcher.Invoke(()=>{
            if(livePaper==null)livePaper=new PaperReport{SourcePath=path,Name=Path.GetFileName(path),Pages=new List<PaperPage>(),Total=total};
            livePaper.Pages.Add(page);RefreshReader();
        });
    }
    static void Put(Canvas canvas,FrameworkElement child,double x,double y){
        Canvas.SetLeft(child,x);Canvas.SetTop(child,y);canvas.Children.Add(child);
    }
    static Canvas PageCanvas(PaperPage page,BitmapSource bitmap){
        var view=new Canvas{Width=page.Width,Height=page.Height,Background=Brushes.White,ClipToBounds=true};
        Put(view,new Image{Source=bitmap,Width=page.Width,Height=page.Height,Stretch=Stretch.Fill},0,0);return view;
    }
    static void DrawSheet(Canvas view,PaperSheet sheet){
        var typeface=new FontFamily("SimHei");var citationFace=new FontFamily(PaperReference.LatinFont+", SimHei");var ink=new SolidColorBrush(Color.FromRgb(29,43,57));
        foreach(var a in sheet.Areas)if(a.Note==0)
            Put(view,new Border{Background=Brushes.White,Width=a.Right-a.Left,Height=a.Bottom-a.Top},a.Left,a.Top);
        foreach(var a in sheet.Areas){
            var b=a.Block;
            if(a.Note>0){Put(view,new TextBlock{Text="["+a.Note+"]",FontSize=7,Foreground=Brushes.RoyalBlue},Math.Max(0,b.X-16),b.Y);continue;}
            for(int j=0;j<a.Lines.Count;j++){
                double indent=j==0?a.Indent:0;
                var line=new TextBlock{Text=a.Lines[j],FontFamily=b.Kind=="参考文献"?citationFace:typeface,Foreground=ink,FontSize=a.Size,Width=b.Width-indent,TextAlignment=a.Center?TextAlignment.Center:TextAlignment.Left};
                Put(view,line,b.X+indent,b.Y+j*a.Step+(a.Lines.Count==1&&b.Kind=="标题"?Math.Max(0,(b.Height-a.Size*1.05)/2):0));
            }
        }
    }
    Window ReadingWindow(PaperReport initial=null){
        var host=new Window{Owner=w,Title="译文预览",Width=Math.Min(1370,SystemParameters.WorkArea.Width*.96),Height=SystemParameters.WorkArea.Height*.94,MinWidth=610,MinHeight=440,WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=w.FontFamily,FontSize=14};
        StyleWindow(host);host.SetResourceReference(Control.BackgroundProperty,"MainSurface");
        var root=new DockPanel{Margin=new Thickness(16)};host.Content=root;
        var tools=new WrapPanel();DockPanel.SetDock(tools,Dock.Top);root.Children.Add(tools);
        var files=new ComboBox{Width=200,Margin=new Thickness(0,0,12,8)};PrepareMenu(files);tools.Children.Add(files);
        Func<string,Button> button=text=>{var btn=new Button{Content=text,Padding=new Thickness(11,5,11,5),Margin=new Thickness(0,0,6,8)};tools.Children.Add(btn);return btn;};
        var back=button("上一页");var number=new ComboBox{Width=114,Margin=new Thickness(0,0,6,8)};PrepareMenu(number);tools.Children.Add(number);
        var next=button("下一页");var minus=button("−");var fit=button("适宽");var plus=button("＋");var toggle=button("原文对照");var edit=button("校对与重译");
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2,10,2,0)};hint.SetResourceReference(TextBlock.ForegroundProperty,"Ink");DockPanel.SetDock(hint,Dock.Bottom);root.Children.Add(hint);
        var scroll=new ScrollViewer{HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};root.Children.Add(scroll);
        var pair=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top};scroll.Content=pair;
        var scale=new ScaleTransform(1,1);pair.LayoutTransform=scale;
        PaperReport current=null;int index=0;double zoom=0;bool single=true,updating=false;
        Action resize=()=>{
            double z=zoom==0?Math.Max(.35,(scroll.ActualWidth-24)/(single?612:1236)):zoom;
            scale.ScaleX=scale.ScaleY=z;fit.Content=zoom==0?"适宽":"适宽 · "+Math.Round(z*100)+"%";
        };
        Action<double> magnify=delta=>{double old=scale.ScaleY,offset=scroll.VerticalOffset;zoom=delta==0?0:Math.Min(3,Math.Max(.4,old+delta));resize();scroll.ScrollToVerticalOffset(offset*scale.ScaleY/old);};
        Action render=null;
        Action<Documents.Passage> correct=item=>{
            if(current==null||fileJob!=null||!reports.Contains(current))return;
            var dialog=ReportWindow(current,item);dialog.Owner=host;dialog.ShowDialog();render();
        };
        render=()=>{
            if(current==null||current.Pages.Count==0)return;
            var page=current.Pages[index];var sheet=PaperSheet.Layout(page,CancellationToken.None);
            var image=new BitmapImage();using(var stream=new MemoryStream(page.Image)){image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;image.EndInit();}image.Freeze();
            var original=PageCanvas(page,image);var translated=PageCanvas(page,image);DrawSheet(translated,sheet);
            pair.Children.Clear();if(!single){original.Margin=new Thickness(0,0,12,0);pair.Children.Add(original);}pair.Children.Add(translated);
            var items=new Dictionary<PaperBlock,Documents.Passage>();
            if(current.Items!=null)foreach(var passage in current.Items)foreach(var part in passage.Parts)items[part]=passage;
            var highlight=new SolidColorBrush(Color.FromArgb(42,21,157,139));
            foreach(var block in page.Blocks.Where(b=>!b.Exclude&&!b.Keep&&b.Width>0&&b.Height>0)){
                var b=block;Documents.Passage t;items.TryGetValue(b,out t);if(t!=null&&t.Block.Keep&&t.Warning==null)continue;
                var matches=new List<Border>();
                foreach(var plane in new[]{original,translated}){
                    var box=new Border{Background=Brushes.Transparent,Width=b.Width,Height=b.Height,Cursor=t==null?Cursors.Arrow:Cursors.Hand};
                    var tip=new TextBlock{Text=t==null?b.Value:t.Value,MaxWidth=470,TextWrapping=TextWrapping.Wrap};box.ToolTip=tip;
                    box.MouseEnter+=(s,e)=>matches.ForEach(r=>r.Background=highlight);
                    box.MouseLeave+=(s,e)=>matches.ForEach(r=>r.Background=Brushes.Transparent);
                    box.MouseLeftButtonDown+=(s,e)=>{if(t!=null&&e.ClickCount==2){e.Handled=true;correct(t);}};
                    matches.Add(box);Put(plane,box,b.X,b.Y);
                }
            }
            edit.IsEnabled=fileJob==null&&current.Items!=null;
            hint.Text=(edit.IsEnabled?"悬停对照同一段落，双击校对或重译。":"正在翻译 · 已完成 "+current.Pages.Count+" / "+current.Total+" 页，任务结束后可校对。")+(sheet.Notes.Count>0?"   本页 "+sheet.Notes.Count+" 处保留原文，悬停查看译文。":"");
            back.IsEnabled=index>0;next.IsEnabled=index+1<current.Pages.Count;resize();
        };
        Action refresh=()=>{
            if(livePaper==null&&reports.Count==0){if(host.IsVisible)host.Close();return;}
            updating=true;
            int selected=files.SelectedIndex;
            if(initial!=null){selected=reports.IndexOf(initial);initial=null;}
            else if(current!=null&&current.Items==null&&livePaper==null)selected=reports.FindIndex(r=>r.SourcePath==current.SourcePath);
            selected=livePaper!=null?0:Math.Max(0,Math.Min(reports.Count-1,selected));
            current=livePaper??reports[selected];files.ItemsSource=livePaper!=null?new[]{current.Name}:reports.Select(r=>r.Name).ToArray();files.SelectedIndex=selected;
            index=Math.Min(index,current.Pages.Count-1);number.ItemsSource=current.Pages.Select(p=>"第 "+p.Number+" 页").ToArray();number.SelectedIndex=index;
            updating=false;render();
        };
        files.SelectionChanged+=(s,e)=>{if(!updating&&files.SelectedIndex>=0){index=0;refresh();scroll.ScrollToTop();}};
        number.SelectionChanged+=(s,e)=>{if(!updating&&number.SelectedIndex>=0){index=number.SelectedIndex;render();scroll.ScrollToTop();}};
        back.Click+=(s,e)=>number.SelectedIndex--;next.Click+=(s,e)=>number.SelectedIndex++;
        minus.Click+=(s,e)=>magnify(-.15);plus.Click+=(s,e)=>magnify(.15);fit.Click+=(s,e)=>magnify(0);
        toggle.Click+=(s,e)=>{single=!single;toggle.Content=single?"原文对照":"仅看译文";zoom=0;render();};
        edit.Click+=(s,e)=>correct(null);
        scroll.SizeChanged+=(s,e)=>resize();scroll.PreviewMouseWheel+=(s,e)=>{if((Keyboard.Modifiers&ModifierKeys.Control)!=0){magnify(Math.Sign(e.Delta)*.1);e.Handled=true;}};
        host.PreviewKeyDown+=(s,e)=>{
            if(number.IsDropDownOpen||files.IsDropDownOpen)return;
            if(e.Key==Key.Escape){host.Close();e.Handled=true;}
            if(e.Key==Key.PageDown&&next.IsEnabled){number.SelectedIndex++;e.Handled=true;}
            if(e.Key==Key.PageUp&&back.IsEnabled){number.SelectedIndex--;e.Handled=true;}
        };
        host.Loaded+=(s,e)=>{ReaderChanged+=refresh;refresh();};host.Closed+=(s,e)=>ReaderChanged-=refresh;
        return host;
    }
}
}
