using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;

namespace Yichuang {
public partial class Desktop {
    enum PinMode { None, Content, Follow }
    enum CardView { Translation, Source, Both }
    sealed class TranslationCard {
        public Window Window;
        public Versions Alternatives;
        public ShotTools Tools;
        public DockPanel Content;
        public TextBox Body, Original;
        public TextBlock Title;
        public Button Copy, Pin, Rerun, Listen, OriginalListen, OriginalCopy;
        public ScrollViewer Reader;
        public Border Switcher, VersionArea;
        public StackPanel TopActions;
        public DockPanel OriginalHeader, TranslationHeader;
        public RadioButton[] Views=new RadioButton[3];
        public CardView View;
        public double[] Offsets=new double[3];
        public double Zoom,ReaderLimit;
        public Thumb Grip;
        public PinMode Mode;
        public string Direction;
        public bool Manual, Closed, Screenshot;
        public CancellationTokenSource Job;
    }
    readonly List<TranslationCard> pinned=new List<TranslationCard>();
    TranslationCard follow,temporary;
    bool PinMenuOpen {get{return VoiceFlyoutOpen||termFlyout||temporary!=null&&(temporary.Tools!=null&&temporary.Tools.Language.IsDropDownOpen||temporary.Body.ContextMenu.IsOpen||temporary.Pin.ContextMenu.IsOpen||temporary.Rerun.ContextMenu.IsOpen||temporary.Alternatives.MenuOpen);}}
    void ClosePinned(){foreach(var card in pinned.ToArray())card.Window.Close();}
    void ForgetCard(TranslationCard card){
        pinned.Remove(card);
        if(follow==card)follow=null;
        if(temporary==card)temporary=null;
    }
    static void StopCard(TranslationCard card){
        var job=card.Job;card.Job=null;
        if(job!=null){job.Cancel();job.Dispose();}
    }
    static string SourceLanguage(string raw){
        if(string.IsNullOrWhiteSpace(raw))return "原文";
        var code=Supertonic.Detect(raw.Length>500?raw.Substring(0,500):raw,null,0);
        int index=Array.IndexOf(Supertonic.Codes,code);
        return code=="zh"?"中文":index>0?Supertonic.Languages[index]:"原文";
    }
    static void CardTitle(TranslationCard card){
        if(card.Tools!=null&&card.Tools.Reviewing)return;
        string title=card.Mode==PinMode.Content?"固定内容":card.Mode==PinMode.Follow?"连续翻译":card.Screenshot?"截图翻译":"划词翻译";
        string language=SourceLanguage(card.Original.Text)+"  →  "+card.Direction;
        bool narrow=card.Window.Width<(card.View==CardView.Both?410:465);
        card.Title.Text=narrow?(card.Mode==PinMode.Follow?"连续":""):card.Mode==PinMode.Follow?"连续 · "+language:language;
        card.Switcher.ToolTip=card.Title.ToolTip=title+"  ·  "+language;
    }
    Button CardIcon(string icon,string hint){
        var b=new Button{Content=icon,Style=(Style)w.FindResource("Listen"),Width=31,MinHeight=30,Height=30,FontSize=15,ToolTip=hint,VerticalAlignment=VerticalAlignment.Center};
        System.Windows.Automation.AutomationProperties.SetName(b,hint);ToolTipService.SetInitialShowDelay(b,250);return b;
    }
    async void CopyIconText(Button b,string text){
        if(string.IsNullOrWhiteSpace(text))return;
        try{Clipboard.SetText(text);}catch(Exception ex){Error(ex);return;}
        b.Content="\uE73E";
        await Task.Delay(1100);
        if(Equals(b.Content,"\uE73E"))b.Content="\uE8C8";
    }
    TextBox CardText(Window pop){
        var box=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(0,2,0,3),
            VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            Background=Brushes.Transparent,BorderThickness=new Thickness(0)};
        box.SetResourceReference(Control.ForegroundProperty,"Ink");return box;
    }
    DockPanel CardHeader(string text){
        var row=new DockPanel{LastChildFill=false,Visibility=Visibility.Collapsed,Margin=new Thickness(0,0,0,2)};
        var label=new TextBlock{Text=text,FontSize=13,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
        label.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        row.Children.Add(label);
        return row;
    }
    static void PlaceActions(Panel panel,Button read,Button copy){
        var old=read.Parent as Panel;
        if(old==panel)return;
        if(old!=null){old.Children.Remove(read);old.Children.Remove(copy);}
        if(panel==null)return;
        if(panel is DockPanel){
            DockPanel.SetDock(copy,Dock.Right);DockPanel.SetDock(read,Dock.Right);
            panel.Children.Add(copy);panel.Children.Add(read);
        }else{panel.Children.Add(read);panel.Children.Add(copy);}
    }
    static bool ShortCardText(TextBox box){return box.Text.Length<=32&&!box.Text.Contains("\n");}
    static void CardTypography(TranslationCard card,TextBox box){
        bool compact=ShortCardText(box);
        box.FontSize=(compact?18:16)+card.Zoom;
        box.FontWeight=compact?FontWeights.SemiBold:FontWeights.Normal;
        TextBlock.SetLineHeight(box,box.FontSize*1.6);
    }
    void ShowCardView(TranslationCard card,CardView view,bool reset=false){
        bool reviewing=card.Tools!=null&&card.Tools.Reviewing;
        if(!reset&&(card.View==view||reviewing))return;
        if(reset)Array.Clear(card.Offsets,0,card.Offsets.Length);
        else{
            card.Offsets[(int)card.View]=card.Reader.VerticalOffset;
            if(readButton==card.Listen||readButton==card.OriginalListen)StopReading();
        }
        // A source-only view lends the footer space to the reader. Keep the header
        // anchored even when the popup is positioned above the selection.
        if(card.Window.SizeToContent==SizeToContent.Height){
            double previousExtra=card.Reader.MaxHeight-card.ReaderLimit;
            double extra=view==CardView.Source?card.VersionArea.ActualHeight:0;
            card.Reader.MaxHeight=card.ReaderLimit+extra;
            bool compact=ShortCardText(card.Original)&&ShortCardText(card.Body);
            card.Reader.MinHeight=reset||compact?0:Math.Max(0,Math.Min(card.Reader.MaxHeight,card.Reader.ActualHeight-previousExtra+extra));
        }
        card.View=view;card.Views[(int)view].IsChecked=true;
        bool both=view==CardView.Both,source=view==CardView.Source;
        card.Reader.Visibility=card.Switcher.Visibility=ShowIf(!reviewing);
        card.VersionArea.Visibility=ShowIf(!reviewing&&!source);
        card.Rerun.Visibility=source&&!reviewing?Visibility.Hidden:ShowIf(!reviewing);
        card.Original.Visibility=ShowIf(!reviewing&&(source||both));
        card.Body.Visibility=ShowIf(!reviewing&&!source);
        card.OriginalHeader.Visibility=card.TranslationHeader.Visibility=ShowIf(both);
        Panel translated=both?(Panel)card.TranslationHeader:card.TopActions;
        Panel original=both?(Panel)card.OriginalHeader:card.TopActions;
        PlaceActions(card.Body.Visibility==Visibility.Visible?translated:null,card.Listen,card.Copy);
        PlaceActions(card.Original.Visibility==Visibility.Visible?original:null,card.OriginalListen,card.OriginalCopy);
        if(!reviewing)CardTitle(card);
        card.Reader.ScrollToVerticalOffset(card.Offsets[(int)view]);
        if(!reset)Reveal(card.Reader,false);
    }
    void SetPin(TranslationCard card,PinMode mode){
        if(card.Closed||card.Mode==mode)return;
        var pop=card.Window;
        // A new follow window takes over future requests without dropping the old result.
        if(mode==PinMode.Follow&&follow!=null)SetPin(follow,PinMode.Content);
        ForgetCard(card);
        card.Mode=mode;
        bool fixedWindow=mode!=PinMode.None;
        if(fixedWindow){
            if(selectionWindow==pop){selectionWindow=null;CancelSelection();}
            pinned.Add(card);
            if(mode==PinMode.Follow)follow=card;
            if(pop.SizeToContent!=SizeToContent.Manual){
                card.Manual=true;
                pop.Height=Math.Max(pop.ActualHeight,mode==PinMode.Follow?236:218);
                pop.SizeToContent=SizeToContent.Manual;
                pop.MinHeight=card.View==CardView.Both&&card.Alternatives.Comparing?286:236;pop.MinWidth=372;
                card.Reader.MinHeight=0;card.Reader.MaxHeight=double.PositiveInfinity;
                var area=Forms.Screen.FromHandle(new WindowInteropHelper(pop).Handle).WorkingArea;
                var scale=PresentationSource.FromVisual(pop).CompositionTarget.TransformFromDevice;
                pop.Top=Math.Max(area.Top*scale.M22,Math.Min(pop.Top,area.Bottom*scale.M22-pop.Height));
            }
        }else{
            CancelSelection();temporary=card;selectionWindow=pop;
            selectionHandle=selectionOrigin=new WindowInteropHelper(pop).Handle;
            pop.Activate();
        }
        card.Grip.Visibility=fixedWindow?Visibility.Visible:Visibility.Collapsed;
        if(fixedWindow){var activePin=new SolidColorBrush(Color.FromRgb(37,99,235));activePin.Freeze();card.Pin.Background=activePin;card.Pin.Foreground=Brushes.White;}
        else{card.Pin.Background=Brushes.Transparent;card.Pin.SetResourceReference(Control.ForegroundProperty,"Accent");}
        card.Pin.ToolTip=fixedWindow?"解除固定 · 右键切换模式":"固定内容 · 右键选择连续翻译";
        CardTitle(card);if(card.Tools!=null&&card.Tools.Shot!=null)FitShot(card);
    }
    ContextMenu PinMenu(Action<PinMode> choose){
        var menu=new ContextMenu{Style=(Style)w.Resources["PinMenu"],ItemContainerStyle=(Style)w.Resources["PinChoice"]};menu.Resources.MergedDictionaries.Add(w.Resources);
        var keep=new MenuItem{Header="固定内容，保留这条译文"};
        var next=new MenuItem{Header="固定位置，连续翻译"};
        keep.Click+=(o,e)=>choose(PinMode.Content);next.Click+=(o,e)=>choose(PinMode.Follow);
        menu.Items.Add(keep);menu.Items.Add(next);return menu;
    }
    void PinOutput(PinMode mode){
        if(translating!=null||string.IsNullOrWhiteSpace(output.Text)){Status("请等待译文完成后再固定。",false);return;}
        CancelSelection();
        ShowOutput(source.Text,output.Text,mode);
    }
    async void ShowOutput(string raw,string translated,PinMode mode){
        try{await ShowSelection(raw,Forms.Cursor.Position,IntPtr.Zero,null,true,translated,mode);}
        catch(Exception ex){Error(ex);}
    }
    TranslationCard CreateCard(Window pop,double maxHeight){
        var card=temporary=new TranslationCard{Window=pop,ReaderLimit=maxHeight};
        var root=new Grid();var content=new DockPanel();root.Children.Add(content);
        var bar=new DockPanel{Margin=new Thickness(12,8,9,5),Background=Brushes.Transparent};
        DockPanel.SetDock(bar,Dock.Top);content.Children.Add(bar);
        Func<string,string,Button> action=(label,hint)=>{
            var b=CardIcon(label,hint);DockPanel.SetDock(b,Dock.Right);bar.Children.Add(b);return b;
        };
        action("\uE711","关闭").Click+=(o,a)=>pop.Close();
        var pin=card.Pin=action("\uE718","固定内容 · 右键选择连续翻译");
        pin.Click+=(o,a)=>SetPin(card,card.Mode==PinMode.None?PinMode.Content:PinMode.None);
        pin.ContextMenu=PinMenu(mode=>SetPin(card,mode));
        var rerun=card.Rerun=action("\uE72C","重译 · 选择本次翻译模型");
        card.TopActions=new StackPanel{Orientation=Orientation.Horizontal};
        DockPanel.SetDock(card.TopActions,Dock.Right);bar.Children.Add(card.TopActions);
        card.OriginalListen=CardIcon("\uE767","朗读原文 · 右键调整声音");
        card.OriginalCopy=CardIcon("\uE8C8","复制原文");
        card.Listen=CardIcon("\uE767","朗读译文 · 右键调整声音");
        var copy=card.Copy=CardIcon("\uE8C8","复制译文");
        var chooseModel=rerun.ContextMenu=new ContextMenu{PlacementTarget=rerun,Placement=PlacementMode.Bottom,Style=(Style)w.Resources["PinMenu"],ItemContainerStyle=(Style)w.Resources["PinChoice"]};
        chooseModel.Resources.MergedDictionaries.Add(w.Resources);
        Action populate=()=>{
            chooseModel.Items.Clear();
            foreach(var p in Models){
                var item=new MenuItem{Header=p.Label,ToolTip=p.Model+" · "+(p.Embedded!=null?"内置离线翻译":new Uri(p.Endpoint).Authority)};
                item.Click+=(s,e)=>card.Alternatives.Rerun(p);chooseModel.Items.Add(item);
            }
        };
        rerun.Click+=(s,e)=>{populate();chooseModel.IsOpen=true;};
        rerun.ContextMenuOpening+=(s,e)=>populate();
        var tabs=new StackPanel{Orientation=Orientation.Horizontal};
        card.Switcher=new Border{Child=tabs,CornerRadius=new CornerRadius(8),Padding=new Thickness(2)};
        card.Switcher.SetResourceReference(Border.BackgroundProperty,"MainSurface");
        DockPanel.SetDock(card.Switcher,Dock.Left);bar.Children.Add(card.Switcher);
        string[] labels={"译文","原文","双语"};
        for(int i=0;i<labels.Length;i++){
            var view=(CardView)i;
            var tab=card.Views[i]=new RadioButton{Content=labels[i],Style=(Style)w.FindResource("Segment"),Padding=new Thickness(8,4,8,4),IsChecked=i==0};
            tab.Checked+=(s,e)=>ShowCardView(card,view);tabs.Children.Add(tab);
        }
        card.Title=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0),
            FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis};
        card.Title.SetResourceReference(TextBlock.ForegroundProperty,"Muted");bar.Children.Add(card.Title);
        bar.MouseLeftButtonDown+=(o,a)=>{if(a.LeftButton==MouseButtonState.Pressed){card.Manual=true;pop.DragMove();}};
        card.Content=content;
        var original=card.Original=CardText(pop);var body=card.Body=CardText(pop);
        var pages=new StackPanel{Margin=new Thickness(15,0,14,0)};
        card.TranslationHeader=CardHeader("译文");card.OriginalHeader=CardHeader("原文");
        card.OriginalHeader.Margin=new Thickness(0,9,0,2);
        pages.Children.Add(card.TranslationHeader);pages.Children.Add(body);
        pages.Children.Add(card.OriginalHeader);pages.Children.Add(original);
        card.Reader=new ScrollViewer{Content=pages,MaxHeight=maxHeight,Margin=new Thickness(0,0,0,9),Focusable=false,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        foreach(var box in new[]{original,body}){
            CardTypography(card,box);
            box.TextChanged+=(s,e)=>CardTypography(card,(TextBox)s);
            // The read-only TextBox has an internal scroll host; route wheel input to the shared reader.
            box.PreviewMouseWheel+=(s,e)=>{
                e.Handled=true;
                card.Reader.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice,e.Timestamp,e.Delta){RoutedEvent=UIElement.MouseWheelEvent});
            };
        }
        copy.Click+=(s,e)=>CopyIconText(copy,body.Text);
        card.OriginalCopy.Click+=(s,e)=>CopyIconText(card.OriginalCopy,original.Text);
        original.Visibility=Visibility.Collapsed;PlaceActions(card.TopActions,card.Listen,copy);
        WireCardVoice(card);
        AttachTermMenu(body,original,()=>card.Direction,()=>{if(!card.Closed)RefreshCardTerms(card);},()=>!card.Closed&&card.Copy.IsEnabled);
        var versions=new StackPanel();
        var footer=new Border{Child=versions,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(0,6,0,1)};
        footer.SetResourceReference(Border.BorderBrushProperty,"Divider");
        footer.SetBinding(UIElement.VisibilityProperty,new System.Windows.Data.Binding("Visibility"){Source=versions});
        card.VersionArea=new Border{Child=footer};
        DockPanel.SetDock(card.VersionArea,Dock.Bottom);content.Children.Add(card.VersionArea);
        card.Alternatives=new Versions(this,body,versions,pending=>{rerun.IsEnabled=copy.IsEnabled=!pending;copy.Content="\uE8C8";});
        content.Children.Add(card.Reader);
        pop.PreviewMouseWheel+=(o,a)=>{
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            card.Zoom=Math.Max(-4,Math.Min(18,card.Zoom+Math.Sign(a.Delta)));
            CardTypography(card,original);CardTypography(card,body);a.Handled=true;
        };
        var grip=card.Grip=new Thumb{Width=17,Height=17,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,
            Cursor=Cursors.SizeNWSE,Visibility=Visibility.Collapsed,ToolTip="拖动调整大小",Margin=new Thickness(3)};
        var gripPath=new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        gripPath.SetValue(System.Windows.Shapes.Path.DataProperty,Geometry.Parse("M1,13 L13,1 M7,13 L13,7"));
        gripPath.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty,1.4);
        gripPath.SetValue(System.Windows.Shapes.Shape.StrokeProperty,new DynamicResourceExtension("Muted"));
        var handle=new FrameworkElementFactory(typeof(Border));
        handle.SetValue(Border.BackgroundProperty,Brushes.Transparent);
        handle.AppendChild(gripPath);
        grip.Template=new ControlTemplate(typeof(Thumb)){VisualTree=handle};
        root.Children.Add(grip);
        grip.DragDelta+=(o,a)=>{
            var area=Forms.Screen.FromHandle(new WindowInteropHelper(pop).Handle).WorkingArea;
            var scale=PresentationSource.FromVisual(pop).CompositionTarget.TransformFromDevice;
            pop.Width=Math.Max(pop.MinWidth,Math.Min(area.Right*scale.M11-pop.Left,pop.Width+a.HorizontalChange));
            pop.Height=Math.Max(pop.MinHeight,Math.Min(area.Bottom*scale.M22-pop.Top,pop.Height+a.VerticalChange));
        };
        Action fitSections=()=>{
            if(card.Closed||card.Mode==PinMode.None)return;
            bool both=card.View==CardView.Both&&card.Alternatives.Comparing;
            pop.MinHeight=both?286:236;if(card.Tools!=null&&card.Tools.Shot!=null)FitShot(card);
            if(both&&pop.IsVisible){
                var area=Forms.Screen.FromHandle(new WindowInteropHelper(pop).Handle).WorkingArea;
                var scale=PresentationSource.FromVisual(pop).CompositionTarget.TransformFromDevice;
                pop.Top=Math.Max(area.Top*scale.M22,Math.Min(pop.Top,area.Bottom*scale.M22-Math.Max(pop.MinHeight,pop.ActualHeight)));
            }
        };
        card.OriginalHeader.IsVisibleChanged+=(o,a)=>fitSections();card.Alternatives.ComparisonChanged=fitSections;
        pop.SizeChanged+=(o,a)=>{
            if((card.Tools==null||!card.Tools.Reviewing)&&card.Direction!=null)CardTitle(card);
            card.Alternatives.SetHeight(card.Manual?Math.Max(34,Math.Min(140,(pop.ActualHeight-187)*0.58)):116);
        };
        var shell=new Border{Child=root,CornerRadius=new CornerRadius(16),Margin=new Thickness(8),Effect=new System.Windows.Media.Effects.DropShadowEffect{Opacity=0.21,BlurRadius=13,ShadowDepth=2,Color=Color.FromRgb(15,35,61)},BorderThickness=new Thickness(1)};
        shell.SetResourceReference(Border.BorderBrushProperty,"InputEdge");
        shell.SetResourceReference(Border.BackgroundProperty,"Paper");
        pop.Content=shell;
        pop.Closed+=(o,a)=>{card.Alternatives.Reset();card.Closed=true;ForgetCard(card);StopCard(card);
            if(card.Tools!=null){card.Tools.Revision++;card.Tools.Preview.Source=null;card.Tools.Shot=null;}};
        return card;
    }
    async Task FillCard(TranslationCard card,string raw,string lang,bool remember,string existing=null,bool screenshot=false,HistoryEntry saved=null,HistoryVersion version=null,ShotData shot=null,bool review=false){
        StopCard(card);card.Alternatives.Reset();
        var scene=screenshot?ShotScene:SelectionScene;card.Alternatives.SceneName=scene;
        var model=Scene(scene);string style=engine.StyleOf(model);
        if(shot!=null&&card.Tools==null)AddShotTools(card,card.Content);
        if(card.Tools!=null)BindShot(card,shot??(screenshot?card.Tools.Shot:null),raw,review);
        card.Screenshot=screenshot;
        card.Window.Title=screenshot?"译窗 · 截图翻译":"译窗 · 划词翻译";
        card.Direction=Engine.Direction(raw,lang);card.Original.Text=raw;
        bool reviewing=card.Tools!=null&&card.Tools.Reviewing;
        ShowCardView(card,card.Mode==PinMode.None?CardView.Translation:card.View,true);
        card.Copy.Content=card.OriginalCopy.Content="\uE8C8";
        card.Rerun.IsEnabled=card.Copy.IsEnabled=existing!=null;card.Body.Text=existing??"正在翻译…";
        if(reviewing){card.Body.Clear();card.Title.Text=review?"核对截图":"提取文字";card.Title.ToolTip=card.Title.Text;return;}
        if(existing!=null){if(saved!=null)card.Alternatives.Restore(saved,version);else card.Alternatives.CopyFrom(mainVersions);return;}
        if(!AllowCloud(model,scene)){card.Body.Text="未启动翻译，请检查场景模型或云端授权。";return;}
        if(card.Closed||quitting)return;
        var job=card.Job=new CancellationTokenSource();bool finished=false;
        try{
            var result=await engine.Translate(raw,lang,0,job.Token,t=>w.Dispatcher.BeginInvoke(new Action(()=>{
                if(card.Job==job&&!finished)card.Body.Text=t;
            })),profile:model,scoped:true);
            if(card.Job!=job)return;
            SelectionTrace("translation complete");
            card.Alternatives.Bind(raw,lang,result,model.Label,style);card.Rerun.IsEnabled=card.Copy.IsEnabled=true;
            if(remember)card.Alternatives.HistoryId=Remember(raw,result,lang,model.Label,style,screenshot?"截图":"划词");
        }catch(OperationCanceledException){if(card.Job==job)card.Body.Text="翻译已停止，请重新选择原文。";}
        catch(Exception ex){if(card.Job==job)card.Body.Text="翻译失败："+ex.Message;}
        finally{finished=true;}
    }
}
}
