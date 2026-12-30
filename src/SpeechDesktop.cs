using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Yichuang {
public partial class Desktop {
    Window speechMini;
    Border miniShell;
    StackPanel miniCard,miniBubble,miniWave,miniSmallWave,miniQuick;
    TextBlock miniState,miniSignal,miniClock,miniRaw,miniTranslation,miniSource,miniShort;
    Button miniPause,miniQuickPause,miniEnd,miniQuickEnd,miniRead,miniCopy,miniOriginalRead,miniOriginalCopy,miniPin,miniCollapse;
    DockPanel miniOriginalRow;
    SpeechLine miniLine,miniDismissed;
    bool miniCollapsed,miniDragging,miniPinned;
    string miniInput;
    Point? miniDown;
    readonly DispatcherTimer miniTimer=new DispatcherTimer();

    void SyncSpeechMini(){
        if(!SpeechDesktopVisible||speechJob==null||AudioFile||quitting){CloseSpeechMini();return;}
        bool opening=speechMini==null;
        if(opening){
            if(speechPreview)HideSpeechOverlay();
            CreateSpeechMini();SetMiniCollapsed(speech.DesktopMode!=1);
            if(!speechPaused){
                var current=liveLine??speechRows.LastOrDefault();
                // Switching away starts compact. Only new speech should reopen the card.
                UpdateSpeechMini(current,false);
            }
        }
        if(speechPaused||!speechReady)miniInput=null;
        RefreshMiniState();
        if(opening){speechMini.Show();PositionSpeechMini();}
        ScheduleMini();
    }
    void RefreshMiniState(){
        if(speechMini==null)return;
        string status=speechFinishing?"正在收尾":speechPaused?"已暂停":!speechReady?"准备中":
            miniInput??(AudioBoth?"等待双方声音":AudioMic?"等待人声":"等待系统声音");
        bool pending=miniLine!=null&&!Transcribing&&miniLine.Translation==null&&miniLine.Problem==null;
        miniState.Text=status;
        miniShort.Text=speechPaused||speechFinishing||!speechReady?status:status.Contains("没有输入")?"无输入":status.Contains("朗读")?"朗读中":pending?"翻译中":status.Contains("较轻")?"声音轻":AudioBoth?"双方":AudioMic?"麦克风":"系统声";
        miniBubble.ToolTip=status+" · 单击展开，拖动定位，右键更多";
        miniSignal.Text=AudioBoth?"\uE902":AudioMic?"\uE720":"\uE767";
        string direction=miniLine==null?"":miniLine.DirectionLabel;
        if(Transcribing)direction="转写";
        else if(direction.Length==0&&miniLine!=null&&!string.IsNullOrEmpty(miniLine.Target))direction=SourceLanguage(miniLine.Raw)+" → "+miniLine.Target;
        miniSource.Text=(AudioBoth?"双方":AudioMic?"麦克风":"系统声音")+(direction.Length>0?"   "+direction:"");
        foreach(var b in new[]{miniPause,miniQuickPause}){
            b.Content=speechPaused?"\uE768":"\uE769";b.ToolTip=speechPaused?"继续收音":"暂停收音";
            AutomationProperties.SetName(b,(string)b.ToolTip);b.IsEnabled=speechReady&&!speechFinishing;
        }
        miniEnd.IsEnabled=miniQuickEnd.IsEnabled=!speechFinishing;
        bool canPlay=miniLine!=null&&!speechPaused&&!speechFinishing;
        miniOriginalRead.IsEnabled=canPlay&&miniLine.CanReadSource;
        miniOriginalCopy.IsEnabled=miniLine!=null&&miniLine.CanReadSource;
        miniRead.IsEnabled=canPlay&&(Transcribing?miniLine.CanReadSource:miniLine.CanRead);
        miniCopy.IsEnabled=miniLine!=null&&(Transcribing?miniLine.CanReadSource:miniLine.CanRead);
        miniRead.Content=miniLine==null?"\uE767":Transcribing?miniLine.SourceIcon:miniLine.VoiceIcon;
        miniOriginalRead.Content=miniLine==null?"\uE767":miniLine.SourceIcon;
    }
    void MiniSignal(string status,AudioLane lane){
        if(speechMini==null||speechPaused||speechFinishing)return;
        if(AudioBoth&&status=="等待人声"&&audioLanes.Any(x=>x!=lane&&x.Status=="检测到人声"))status="检测到人声";
        if(miniInput==status)return;
        miniInput=status;RefreshMiniState();ScheduleMini();
    }
    void MiniLevel(int level){
        if(speechMini==null)return;
        var wave=miniCollapsed?miniSmallWave:miniWave;
        for(int i=0;i<wave.Children.Count;i++){
            var bar=(Border)wave.Children[i];
            bar.Height=!Motion||speechPaused||speechFinishing?3:i+1<wave.Children.Count?((Border)wave.Children[i+1]).Height:3+Math.Min(15,level*.16);
            bar.Opacity=speechPaused?.4:.95;
        }
    }
    void DiscardMiniDraft(SpeechLine draft){
        if(speechMini==null||miniLine!=draft)return;
        miniLine.PropertyChanged-=MiniLineChanged;
        miniLine=miniDismissed=null;
        miniRaw.Text="";miniOriginalRow.Visibility=Visibility.Collapsed;
        miniTranslation.Text=Transcribing?"等待转写…":"等待下一句译文…";
        RefreshMiniState();ScheduleMini();
    }
    void MiniLineChanged(object sender,System.ComponentModel.PropertyChangedEventArgs e){
        if(sender==miniLine&&!speechPaused)UpdateSpeechMini(miniLine);
    }
    void UpdateSpeechMini(SpeechLine line,bool expand=true){
        if(speechMini==null||line==null||speechPaused||quitting||speechJob==null)return;
        bool changed=line!=miniLine;
        if(changed){
            if(miniLine!=null)miniLine.PropertyChanged-=MiniLineChanged;
            miniLine=line;miniLine.PropertyChanged+=MiniLineChanged;miniDismissed=null;
        }
        string raw=Transcribing?"":line.Caption(line.Raw??"");
        string text=Transcribing?line.Caption(line.Raw):line.Display;
        bool revised=changed||miniRaw.Text!=raw||miniTranslation.Text!=text;
        miniRaw.Text=raw;miniOriginalRow.Visibility=string.IsNullOrEmpty(raw)?Visibility.Collapsed:Visibility.Visible;
        miniTranslation.Text=text;RefreshMiniState();
        // Final text can match the last draft exactly. Arm the idle timer even
        // when there is nothing new to paint, without extending it on every refresh.
        if(!revised){if(line.Reading||!miniTimer.IsEnabled)ScheduleMini();return;}
        if(expand&&speech.BubbleExpand&&speech.DesktopMode==2&&miniDismissed!=line&&!miniDragging&&miniCollapsed)SetMiniCollapsed(false);
        else if(changed&&!miniCollapsed)CaptionOpacity(miniTranslation,.65,1,120);
        ScheduleMini();
    }
    void ScheduleMini(){
        miniTimer.Stop();
        if(speechMini==null||miniCollapsed||miniPinned||miniDragging||speechMini.IsMouseOver||speechMini.ContextMenu.IsOpen)return;
        if(speechPaused||speechFinishing||!speech.BubbleExpand||speech.DesktopMode!=2||(miniLine!=null&&miniLine.Reading))return;
        if(miniInput=="检测到人声"||miniLine!=null&&(miniLine==liveLine||!Transcribing&&miniLine.Translation==null&&miniLine.Problem==null))return;
        miniTimer.Interval=TimeSpan.FromSeconds(speech.BubbleSeconds);miniTimer.Start();
    }
    void MiniTimeout(object sender,EventArgs e){
        miniTimer.Stop();if(speechMini!=null&&!speechMini.IsMouseOver&&!miniPinned&&!miniDragging)SetMiniCollapsed(true);
    }
    void CollapseSpeechMini(){miniDismissed=miniLine;miniPinned=false;SetMiniCollapsed(true);}
    void ExpandSpeechMini(){miniDismissed=null;SetMiniCollapsed(false);}
    void SetMiniCollapsed(bool compact){
        miniCollapsed=compact;miniTimer.Stop();
        miniShell.CornerRadius=new CornerRadius(compact?24:15);
        miniBubble.Visibility=compact?Visibility.Visible:Visibility.Collapsed;
        miniCard.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        miniQuick.Visibility=compact&&speechMini.IsMouseOver?Visibility.Visible:Visibility.Collapsed;
        miniPin.Visibility=speech.DesktopMode==2?Visibility.Visible:Visibility.Collapsed;
        miniPin.Opacity=miniPinned?1:.62;miniPin.ToolTip=miniPinned?"取消固定":"固定展开";AutomationProperties.SetName(miniPin,(string)miniPin.ToolTip);
        if(speechMini.IsVisible){
            speechMini.UpdateLayout();PositionSpeechMini();
            FrameworkElement target=compact?miniBubble:miniCard;
            CaptionOpacity(target,.45,1,185);
            if(Motion){var offset=new TranslateTransform();target.RenderTransform=offset;Animate(offset,TranslateTransform.YProperty,compact?-3:5,0,185);}
        }
        ScheduleMini();
    }
    Button MiniAction(Panel parent,string glyph,string label,Action action){
        var b=new Button{Style=(Style)w.FindResource("Flat"),FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=15,Content=glyph,ToolTip=label,Width=32,Height=32,MinHeight=0,Padding=new Thickness(0),Focusable=false,Cursor=Cursors.Hand};
        b.SetResourceReference(Control.ForegroundProperty,"Ink");AutomationProperties.SetName(b,label);
        ToolTipService.SetInitialShowDelay(b,300);b.Click+=(o,e)=>{if(speechMini!=null)action();};parent.Children.Add(b);return b;
    }
    TextBlock MiniText(Panel parent,double size,string color,string content=""){
        var t=new TextBlock{Text=content,FontSize=size,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        t.SetResourceReference(TextBlock.ForegroundProperty,color);parent.Children.Add(t);return t;
    }
    StackPanel MiniBars(Panel parent,int count){
        var bars=new StackPanel{Orientation=Orientation.Horizontal,Height=20,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
        for(int i=0;i<count;i++){
            var bar=new Border{Width=2,Height=3,CornerRadius=new CornerRadius(1),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,2,0)};
            bar.SetResourceReference(Border.BackgroundProperty,"Accent");bars.Children.Add(bar);
        }
        parent.Children.Add(bars);return bars;
    }
    DockPanel MiniSentenceRow(Panel body,bool sourceSide,out TextBlock text,out Button listen,out Button copy){
        bool raw=sourceSide||Transcribing;
        string name=raw?"原文":"译文";
        var row=new DockPanel();body.Children.Add(row);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        DockPanel.SetDock(actions,Dock.Right);row.Children.Add(actions);
        listen=MiniAction(actions,"\uE767","朗读"+name,()=>{if(miniLine!=null)ReadSentence(miniLine,raw);});
        Button duplicate=null;
        duplicate=copy=MiniAction(actions,"\uE8C8","复制"+name,()=>{if(miniLine!=null)CopyIconText(duplicate,raw?miniLine.Raw:miniLine.Translation);});
        text=MiniText(row,sourceSide?14:17,sourceSide?"Muted":"Ink");
        text.TextWrapping=TextWrapping.Wrap;text.Margin=new Thickness(0,2,6,2);return row;
    }
    void CreateSpeechMini(){
        var win=speechMini=new Window{Title="译窗 · 语音翻译",Topmost=true,ShowInTaskbar=false,ShowActivated=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,SizeToContent=SizeToContent.WidthAndHeight,WindowStartupLocation=WindowStartupLocation.Manual,FontFamily=w.FontFamily,UseLayoutRounding=true};
        win.Resources.MergedDictionaries.Add(w.Resources);
        var layout=new Grid();miniShell=new Border{Child=layout,BorderThickness=new Thickness(1),Margin=new Thickness(7),Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=7,ShadowDepth=2,Opacity=.19}};
        miniShell.SetResourceReference(Border.BackgroundProperty,"Paper");miniShell.SetResourceReference(Border.BorderBrushProperty,"Edge");
        var root=new Grid();root.Children.Add(miniShell);win.Content=root;
        miniBubble=new StackPanel{Orientation=Orientation.Horizontal,Height=42,Margin=new Thickness(14,0,12,0),Cursor=Cursors.Hand};layout.Children.Add(miniBubble);
        miniSignal=MiniText(miniBubble,16,"Accent");miniSignal.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");miniSignal.Margin=new Thickness(0,0,9,0);
        miniSmallWave=MiniBars(miniBubble,8);miniShort=MiniText(miniBubble,13,"Ink");miniShort.MinWidth=42;
        miniQuick=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(5,0,0,0)};miniBubble.Children.Add(miniQuick);
        miniQuickPause=MiniAction(miniQuick,"\uE769","暂停",PauseSpeech);miniQuickEnd=MiniAction(miniQuick,"\uE71A","结束并停止收音",EndDesktopSpeech);
        miniCard=new StackPanel{Width=330,Margin=new Thickness(15,7,15,8)};layout.Children.Add(miniCard);
        var head=new DockPanel{Cursor=Cursors.SizeAll};miniCard.Children.Add(head);
        var controls=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(controls,Dock.Right);head.Children.Add(controls);
        miniPin=MiniAction(controls,"\uE718","固定展开",()=>{miniPinned=!miniPinned;miniPin.Opacity=miniPinned?1:.62;miniPin.ToolTip=miniPinned?"取消固定":"固定展开";AutomationProperties.SetName(miniPin,(string)miniPin.ToolTip);ScheduleMini();});
        miniCollapse=MiniAction(controls,"\uE921","收起为气泡，继续收音",CollapseSpeechMini);
        MiniAction(controls,"\uE8A7","返回语音工作台",()=>{Show();Page(8);});
        miniSource=MiniText(head,13,"Accent");miniSource.FontWeight=FontWeights.SemiBold;
        var body=new StackPanel();miniCard.Children.Add(new ScrollViewer{Content=body,MaxHeight=166,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(0,6,0,10)});
        miniOriginalRow=MiniSentenceRow(body,true,out miniRaw,out miniOriginalRead,out miniOriginalCopy);
        miniOriginalRow.Visibility=Visibility.Collapsed;
        MiniSentenceRow(body,false,out miniTranslation,out miniRead,out miniCopy);
        miniTranslation.Text=Transcribing?"等待转写…":"等待第一句译文…";miniTranslation.FontWeight=FontWeights.SemiBold;
        var footer=new DockPanel();miniCard.Children.Add(footer);
        var row=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(row,Dock.Right);footer.Children.Add(row);
        miniPause=MiniAction(row,"\uE769","暂停",PauseSpeech);miniEnd=MiniAction(row,"\uE71A","结束并停止收音",EndDesktopSpeech);
        miniClock=MiniText(footer,12,"Muted",Get<TextBlock>("SpeechClock").Text);DockPanel.SetDock(miniClock,Dock.Right);miniClock.Margin=new Thickness(5,0,7,0);
        miniWave=MiniBars(footer,10);DockPanel.SetDock(miniWave,Dock.Left);miniState=MiniText(footer,12,"Muted");
        var menu=new ContextMenu{Style=(Style)w.Resources["PinMenu"],ItemContainerStyle=(Style)w.Resources["PinChoice"]};menu.Resources.MergedDictionaries.Add(w.Resources);win.ContextMenu=menu;
        Action<string,Action> add=(title,fn)=>{var item=new MenuItem{Header=title};item.Click+=(o,e)=>{if(win==speechMini)fn();};menu.Items.Add(item);};
        add("暂停 / 继续",PauseSpeech);add("结束翻译并停止收音",EndDesktopSpeech);add("返回语音工作台",()=>{Show();Page(8);});add("隐藏桌面显示，继续收音",()=>SetSpeechDesktopMode(0));
        menu.Opened+=(o,e)=>miniTimer.Stop();menu.Closed+=(o,e)=>ScheduleMini();
        win.MouseEnter+=(o,e)=>{miniTimer.Stop();if(miniCollapsed)miniQuick.Visibility=Visibility.Visible;};
        win.MouseLeave+=(o,e)=>{miniQuick.Visibility=Visibility.Collapsed;ScheduleMini();};
        miniShell.MouseLeftButtonDown+=(o,e)=>{miniDown=win.PointToScreen(e.GetPosition(win));miniShell.CaptureMouse();e.Handled=true;};
        miniShell.MouseMove+=MiniDrag;
        miniShell.MouseLeftButtonUp+=(o,e)=>{bool click=miniDown.HasValue;miniDown=null;miniShell.ReleaseMouseCapture();if(click&&miniCollapsed)ExpandSpeechMini();};
        miniShell.LostMouseCapture+=(o,e)=>miniDown=null;
        win.SizeChanged+=(o,e)=>PositionSpeechMini();win.SourceInitialized+=(o,e)=>{
            var h=new WindowInteropHelper(win).Handle;SetWindowLong(h,-20,GetWindowLong(h,-20)|0x08000000);SetWindowDisplayAffinity(h,0x11);
        };
        miniTimer.Tick+=MiniTimeout;Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=MiniScreensChanged;
        if(isolated)win.Opacity=0;
    }
    void MiniScreensChanged(object sender,EventArgs e){w.Dispatcher.BeginInvoke(new Action(PositionSpeechMini));}
    void PositionSpeechMini(){
        var win=speechMini;if(win==null||miniDragging||!win.IsVisible)return;
        var screen=Forms.Screen.AllScreens.FirstOrDefault(x=>x.DeviceName==speech.MiniScreen)??Forms.Screen.FromHandle(new WindowInteropHelper(w).Handle);
        var area=CaptionArea(screen);
        win.Left=Math.Round(area.Left+Math.Max(0,area.Width-win.ActualWidth)*Math.Min(1,Math.Max(0,speech.MiniX)));
        win.Top=Math.Round(area.Top+Math.Max(0,area.Height-win.ActualHeight)*Math.Min(1,Math.Max(0,speech.MiniY)));
    }
    static double MiniAnchor(double value,double room){return room<=0||value<18?0:value>room-18?1:value/room;}
    void MiniDrag(object sender,MouseEventArgs e){
        if(!miniDown.HasValue||e.LeftButton!=MouseButtonState.Pressed)return;
        var win=speechMini;var point=win.PointToScreen(e.GetPosition(win));
        if((point-miniDown.Value).Length<5)return;
        miniDragging=true;miniDown=null;miniShell.ReleaseMouseCapture();miniTimer.Stop();
        try{
            win.DragMove();if(win!=speechMini)return;
            var monitor=Forms.Screen.FromHandle(new WindowInteropHelper(win).Handle);var area=CaptionArea(monitor);
            speech.MiniScreen=monitor.DeviceName;
            speech.MiniX=MiniAnchor(win.Left-area.Left,area.Width-win.ActualWidth);speech.MiniY=MiniAnchor(win.Top-area.Top,area.Height-win.ActualHeight);
            if(speech.RememberMini)SaveSpeech();
        }catch(InvalidOperationException){}finally{miniDragging=false;PositionSpeechMini();ScheduleMini();}
    }
    void CloseSpeechMini(){
        if(speechMini==null)return;
        var win=speechMini;speechMini=null;win.ContextMenu.IsOpen=false;
        miniTimer.Stop();miniTimer.Tick-=MiniTimeout;Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=MiniScreensChanged;
        if(miniLine!=null)miniLine.PropertyChanged-=MiniLineChanged;
        miniLine=miniDismissed=null;miniPinned=false;miniDown=null;miniInput=null;win.Close();
    }
}
}
