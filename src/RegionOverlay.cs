using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;
namespace Yichuang {
public partial class Desktop {
    CaptionSurface watchSurface;
    Border watchBar;
    Button watchToggle,watchLock;
    Window watchHighlight;
    bool movingWatch;
    void CloseWatchOverlay(){
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=WatchScreenChanged;
        if(watchHighlight!=null){watchHighlight.Close();watchHighlight=null;}
        if(overlay!=null){overlay.Close();overlay=null;}
        watchSurface=null;watchBar=null;currentArea=null;
    }
    void WatchScreenChanged(object sender,EventArgs args){
        w.Dispatcher.BeginInvoke(new Action(()=>{
            if(region==null)return;
            if(!MatchesScreen(currentArea)){StopWatch();Notice("屏幕布局已改变，区域翻译已停止。请重新框选。");}
            else RenderWatch();
        }));
    }
    async void HighlightWatch(){
        if(watchHighlight!=null||region==null)return;
        var s=CaptionScale();
        var marker=watchHighlight=new Window{WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Topmost=true,ShowActivated=false,ShowInTaskbar=false,Background=Brushes.Transparent,
            Left=watchArea.X*s.M11-3,Top=watchArea.Y*s.M22-3,Width=watchArea.Width*s.M11+6,Height=watchArea.Height*s.M22+6,
            Content=new Border{BorderBrush=Brushes.DeepSkyBlue,BorderThickness=new Thickness(2)}};
        var handle=new WindowInteropHelper(marker).EnsureHandle();SetWindowLong(handle,-20,GetWindowLong(handle,-20)|0x08000020);SetWindowDisplayAffinity(handle,0x11);
        marker.Show();await Task.Delay(1500);
        if(watchHighlight==marker){marker.Close();watchHighlight=null;}
    }
    void WatchHover(bool hover){
        if(watchBar==null)return;
        hover=hover&&!watchStyle.Pass;
        if(watchBar.IsHitTestVisible==hover)return;
        watchBar.IsHitTestVisible=hover;CaptionOpacity(watchBar,watchBar.Opacity,hover?1:0,hover?120:180);
    }
    void CreateWatchOverlay(){
        var win=overlay=new Window{Title="译窗 · 固定区域",Topmost=true,ShowInTaskbar=false,ShowActivated=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.Manual,FontFamily=w.FontFamily};
#if TESTING
        if(isolated)win.Opacity=0;
#endif
        var layout=new StackPanel{Background=new SolidColorBrush(Color.FromArgb(1,0,0,0))};win.Content=layout;
        var tools=new StackPanel{Orientation=Orientation.Horizontal};
        watchBar=new Border{Child=tools,Opacity=0,IsHitTestVisible=false,HorizontalAlignment=HorizontalAlignment.Center,Padding=new Thickness(5,3,5,3),Margin=new Thickness(0,0,0,5),Background=new SolidColorBrush(Color.FromArgb(244,28,30,35)),CornerRadius=new CornerRadius(10),BorderThickness=new Thickness(1),BorderBrush=new SolidColorBrush(Color.FromArgb(45,255,255,255))};
        layout.Children.Add(watchBar);
        var icons=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        Func<string,string,Action,Button> control=(glyph,label,action)=>{
            var b=new Button{Content=glyph,FontFamily=icons,Style=(Style)w.FindResource("Flat"),Foreground=Brushes.White,FontSize=15,Padding=new Thickness(0),Width=33,MinHeight=32,Height=32,Focusable=false,ToolTip=label};
            System.Windows.Automation.AutomationProperties.SetName(b,label);ToolTipService.SetInitialShowDelay(b,260);
            b.Click+=(o,e)=>action();tools.Children.Add(b);return b;
        };
        tools.Children.Add(new TextBlock{Text="\uE7C2",Width=27,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,FontFamily=icons,Foreground=Brushes.LightGray,Cursor=Cursors.SizeAll,ToolTip="拖动字幕"});
        watchToggle=control("\uE769","暂停采集",PauseWatch);
        control("\uE722","重新框选",()=>Capture(true,true));control("\uE890","显示识别范围",HighlightWatch);
        watchLock=control("\uE72E","锁定当前字幕（后台继续识别）",LockWatch);
        control("\uE7F0","切换双语、仅译文、仅原文",()=>Get<ComboBox>("RegionDisplay").SelectedIndex=(watchStyle.Display+1)%3);
        Action<int> step=d=>{var size=Get<Slider>(watchStyle.Display==2?"RegionOriginal":"CaptionSize");size.Value=Math.Max(size.Minimum,Math.Min(size.Maximum,size.Value+d));};
        control("\uE8E7","缩小字号",()=>step(-2));control("\uE8E8","放大字号",()=>step(2));
        control("\uE713","区域字幕设置",()=>{Show();Page(2);Get<RadioButton>("ScreenTab2").IsChecked=true;Get<ScrollViewer>("Page2").ScrollToBottom();});
        control("\uE962","鼠标穿透 · 在字幕外观中关闭",()=>{Get<CheckBox>("RegionPass").IsChecked=true;ReadWatchStyle();});
        control("\uE711","关闭并停止区域翻译",StopWatch);
        watchSurface=new CaptionSurface();layout.Children.Add(watchSurface.View);watchSurface.View.Cursor=Cursors.SizeAll;
        win.MouseEnter+=(o,e)=>WatchHover(true);win.MouseLeave+=(o,e)=>WatchHover(false);
        layout.MouseLeftButtonDown+=(o,e)=>{
            if(movingWatch||watchStyle.Pass)return;
            movingWatch=true;
            try{
                win.DragMove();if(overlay!=win)return;
                currentArea.Left=win.Left+win.ActualWidth/2;currentArea.Bottom=win.Top+win.ActualHeight;ScheduleScreenSave();
            }catch(InvalidOperationException){}finally{movingWatch=false;RenderWatch();}
        };
        win.SizeChanged+=(o,e)=>PositionWatch();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=WatchScreenChanged;
        var h=new WindowInteropHelper(win).EnsureHandle();SetWindowDisplayAffinity(h,0x11);
        RenderWatch();win.Show();PositionWatch();CaptionOpacity(watchSurface.View,0,1,120);
    }
    void RenderWatch(){
        if(overlay==null||watchSurface==null)return;
        var h=new WindowInteropHelper(overlay).Handle;int flags=GetWindowLong(h,-20)|0x08000000;
        SetWindowLong(h,-20,watchStyle.Pass?flags|0x20:flags&~0x20);WatchHover(overlay.IsMouseOver);
        watchToggle.Content=watchingPaused?"\uE768":"\uE769";watchToggle.ToolTip=watchingPaused?"继续采集":"暂停采集";
        watchLock.Content=watchLocked?"\uE785":"\uE72E";watchLock.ToolTip=watchLocked?"解锁并跟上最新字幕":"锁定当前字幕（后台继续识别）";
        watchLock.Foreground=watchLocked?Brushes.SkyBlue:Brushes.White;
        System.Windows.Automation.AutomationProperties.SetName(watchLock,(string)watchLock.ToolTip);
        System.Windows.Automation.AutomationProperties.SetName(watchToggle,(string)watchToggle.ToolTip);
        string raw=watchRaw,text=watchText,prev=watchStyle.Display==2?watchPreviousRaw:watchPrevious;
        if(watchingPaused||string.IsNullOrEmpty(raw)){
            string hint=watchingPaused?"已暂停采集":"等待文字…";
            raw=watchStyle.Display==2?hint:null;text=hint;prev=null;
        }else if(watchStyle.Display!=2&&text==null)text="正在翻译…";
        bool silent=watchRaw==""&&!watchingPaused;
        watchSurface.View.Opacity=silent?.5:1;
        double need=watchSurface.Populate(watchStyle,raw,text,prev,-1,true);
        var area=CaptionArea(WatchMonitor());
        watchSurface.View.MaxHeight=area.Height*.46;
        watchSurface.Panel.Width=Math.Min(Math.Max(320,area.Width*watchStyle.MaxPercent/100),Math.Max(240,Math.Ceiling(need/80)*80));
        overlay.Width=Math.Min(area.Width,Math.Max(380,watchSurface.Panel.Width));PositionWatch();
    }
    Forms.Screen WatchMonitor(){
        if(currentArea.Left.HasValue&&currentArea.Bottom.HasValue){
            var scale=CaptionScale();
            return Forms.Screen.FromPoint(new System.Drawing.Point((int)(currentArea.Left.Value/scale.M11),(int)(currentArea.Bottom.Value/scale.M22)-1));
        }
        return Forms.Screen.FromRectangle(watchArea);
    }
    void PositionWatch(){
        if(movingWatch||overlay==null||currentArea==null)return;
        var scale=CaptionScale();var monitor=WatchMonitor();
        bool custom=currentArea.Left.HasValue&&currentArea.Bottom.HasValue;
        var area=CaptionArea(monitor);double height=overlay.ActualHeight;
        double x=custom?currentArea.Left.Value:(watchArea.Left+watchArea.Width*.5)*scale.M11;
        double y=watchArea.Bottom*scale.M22+6;
        if(custom)y=currentArea.Bottom.Value-height;
        else if(y+height>area.Bottom){
            y=watchArea.Top*scale.M22-height-6;
            if(y<area.Top){
                double right=watchArea.Right*scale.M11+6,left=watchArea.Left*scale.M11-6;
                if(right+overlay.Width<=area.Right)x=right+overlay.Width/2;
                else if(left-overlay.Width>=area.Left)x=left-overlay.Width/2;
                else y=area.Bottom-height;
            }
        }
        overlay.Left=Math.Round(Math.Max(area.Left,Math.Min(x-overlay.Width/2,area.Right-overlay.Width)));
        overlay.Top=Math.Round(Math.Max(area.Top,Math.Min(y,area.Bottom-height)));
    }
}
}
