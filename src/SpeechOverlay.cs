using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
namespace Yichuang {
public partial class Desktop {
    const string CaptionRaw="The sky is clearing after the rain.",CaptionTranslation="雨后，天空渐渐放晴。";
    readonly CaptionSurface captionSample=new CaptionSurface();
    CaptionSurface captions;
    Window speechOverlay;
    StackPanel speechTools;
    Border toolFrame;
    Button speechToggle,captionDisplay,captionStyle,captionEnd;
    SpeechLine speechShown;
    readonly SpeechLine pauseCaption=new SpeechLine{Raw="听译已暂停",Translation="听译已暂停"};
    bool speechPreview,speechDragging,captionHover,captionFinal,captionFading;
    double desiredCaptionWidth;
    readonly DispatcherTimer fadeSpeech=new DispatcherTimer();
    readonly DispatcherTimer shrinkSpeech=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1100)};
    readonly DispatcherTimer leaveSpeech=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(270)};

    void UpdateCaptionSample(){
        double available=Get<Grid>("SpeechSample").ActualWidth;if(available<1)return;
        double need=captionSample.Populate(speech,CaptionRaw,CaptionTranslation,CaptionContent==2?"The clouds are drifting away.":"云层正在散去。",-1,true);
        captionSample.Panel.Width=Math.Min(CaptionLimit(available),Math.Max(240,need));
    }
    void SetSpeechFloat(bool enabled){SetSpeechDesktopMode(enabled?3:0);}
    void RestoreCaption(){
        if(liveLine!=null&&(liveLine.Draft!=null||CaptionContent!=1)){ShowSpeechLine(liveLine);return;}
        var last=CaptionContent==1?speechRows.LastOrDefault(x=>x.Translation!=null||x.Draft!=null||x.Problem!=null):speechRows.LastOrDefault();
        if(last!=null)ShowSpeechLine(last);
    }
    void ToggleSpeechCaptions(){
        if(speechPreview){HideSpeechOverlay();return;}
        SetSpeechDesktopMode(speech.DesktopMode==0?lastDesktopMode:0);
    }
    void CaptionOpacity(UIElement element,double from,double to,int ms){
        element.BeginAnimation(UIElement.OpacityProperty,null);element.Opacity=to;
        if(Motion&&from!=to)element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){FillBehavior=FillBehavior.Stop});
    }
    void SpeechHover(bool hover){
        leaveSpeech.Stop();hover=hover&&!speech.Pass;
        if(captionHover!=hover){
            captionHover=hover;speechTools.IsHitTestVisible=hover;
            CaptionOpacity(toolFrame,toolFrame.Opacity,hover?1:0,hover?120:180);
        }
        ScheduleCaptionHide();
    }
    static double CaptionSeconds(string value){
        double seconds=1.15;
        foreach(char c in value??"")seconds+=c<128?.055:.17;
        return Math.Max(1.5,Math.Min(7,seconds));
    }
    void ScheduleCaptionHide(){
        fadeSpeech.Stop();
        if(captionFading){captionFading=false;CaptionOpacity(captions.View,1,1,0);}
        if(speechShown==null||speechShown.Correcting||captionHover||speechDragging||!speechOverlay.IsVisible)return;
        if(!speechPreview&&(!speech.AutoHide||speechPaused))return;
        string value=CaptionContent==2?speechShown.Raw:speechShown.Translation??speechShown.Draft;
        double seconds=speechPreview?7:captionFinal||CaptionContent==2?CaptionSeconds(value):7;
        if(!speechPreview&&CaptionContent==0)seconds=Math.Max(seconds,CaptionSeconds(speechShown.Raw));
        fadeSpeech.Interval=TimeSpan.FromSeconds(seconds);fadeSpeech.Start();
    }
    void CaptionTimeout(object sender,EventArgs e){
        fadeSpeech.Stop();
        if(!Motion||captionFading){HideSpeechOverlay();return;}
        captionFading=true;CaptionOpacity(captions.View,1,0,200);
        fadeSpeech.Interval=TimeSpan.FromMilliseconds(200);fadeSpeech.Start();
    }
    void CloseSpeechOverlay(){
        CloseSpeechMini();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=CaptionScreenChanged;
        HideSpeechOverlay();fadeSpeech.Tick-=CaptionTimeout;shrinkSpeech.Tick-=ShrinkCaption;leaveSpeech.Tick-=LeaveCaption;
        if(speechOverlay!=null)speechOverlay.Close();speechOverlay=null;
    }
    void HideSpeechOverlay(){
        speechShown=null;speechPreview=false;captionFading=false;captionHover=false;
        if(speechOverlay!=null){
            speechOverlay.Hide();speechTools.IsHitTestVisible=false;CaptionOpacity(toolFrame,0,0,0);CaptionOpacity(captions.View,1,1,0);
        }
        fadeSpeech.Stop();shrinkSpeech.Stop();leaveSpeech.Stop();
    }
    void PreviewSpeech(){
        if(speechJob!=null&&SpeechDesktopVisible){Status("请结束当前听译后再预览影院字幕。");return;}
        if(speechShown!=null&&!speechPreview&&speechJob!=null){ApplySpeechOverlay();return;}
        speechPreview=true;RenderSpeech(new SpeechLine{Raw=CaptionRaw,Translation=CaptionTranslation});
    }
    void ShowSpeechLine(SpeechLine line){
        if(!speech.Float||quitting)return;
        bool wasPreview=speechPreview;speechPreview=false;
        RenderSpeech(line);
        if(wasPreview)ApplySpeechOverlay();
    }
    void RenderSpeech(SpeechLine line){
        if(speechOverlay==null)CreateSpeechOverlay();
        bool opening=!speechOverlay.IsVisible,changed=speechShown!=line;
        if(!changed&&!opening&&!captionFading&&captionFinal==(line.Transcript||line.Translation!=null||line.Problem!=null)
            &&(CaptionContent==1||captions.Original.Text==line.Caption(line.Raw))
            &&(CaptionContent==2||captions.Translated.Text==(line.Translation??line.Draft??line.Problem??"\u00A0")
                &&captions.Translated.Stable==(line==liveLine&&line.Draft!=null?line.Stable:-1)))return;
        bool confirmed=!changed&&!captionFinal&&line.Translation!=null;
        speechShown=line;
        if(opening){
            ApplySpeechOverlay();speechOverlay.Show();PositionSpeech();CaptionOpacity(captions.View,0,1,120);
        }else{
            UpdateSpeechText();
            if(changed&&speech.Appearance==2&&Motion){
                var offset=new TranslateTransform();captions.Panel.RenderTransform=offset;
                Animate(offset,TranslateTransform.YProperty,5,0,150);
            }else if(confirmed&&CaptionContent!=2)CaptionOpacity(captions.Translated,.88,1,100);
        }
        ScheduleCaptionHide();
    }
    void ToolbarPause(){
        if(!speechReady||speechFinishing)return;
        PauseSpeech();
        if(speechPaused&&speech.Float){ShowSpeechLine(pauseCaption);SpeechHover(speechOverlay.IsMouseOver);}else if(speechPaused&&SpeechDesktopVisible)SyncSpeechMini();
    }
    void CaptionSizeStep(int step){
        var slider=Get<Slider>(CaptionContent==2?"SpeechOriginalSize":"SpeechSize");
        slider.Value=Math.Max(slider.Minimum,Math.Min(slider.Maximum,slider.Value+step));
    }
    void CreateSpeechOverlay(){
        var win=speechOverlay=new Window{Title="译窗 · 语音字幕",Topmost=true,ShowInTaskbar=false,ShowActivated=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.Manual,FontFamily=w.FontFamily};
        // A nonzero alpha keeps the layered window draggable between glyphs.
        var layout=new StackPanel{Background=new SolidColorBrush(Color.FromArgb(1,0,0,0))};win.Content=layout;
        speechTools=new StackPanel{Orientation=Orientation.Horizontal,IsHitTestVisible=false};
        toolFrame=new Border{Child=speechTools,Opacity=0,HorizontalAlignment=HorizontalAlignment.Center,Padding=new Thickness(5,3,5,3),Margin=new Thickness(0,0,0,5),Background=new SolidColorBrush(Color.FromArgb(244,28,30,35)),CornerRadius=new CornerRadius(10),BorderThickness=new Thickness(1),BorderBrush=new SolidColorBrush(Color.FromArgb(45,255,255,255))};
        layout.Children.Add(toolFrame);
        var icons=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        Func<string,string,Action,Button> control=(glyph,label,action)=>{
            var b=new Button{Content=glyph,FontFamily=icons,Style=(Style)w.FindResource("Flat"),Foreground=Brushes.White,FontSize=15,Padding=new Thickness(0),Width=32,MinHeight=32,Height=32,Focusable=false,ToolTip=label};
            System.Windows.Automation.AutomationProperties.SetName(b,label);
            ToolTipService.SetInitialShowDelay(b,300);b.Click+=(o,e)=>action();speechTools.Children.Add(b);return b;
        };
        var handle=new TextBlock{Text="\uE7C2",FontFamily=icons,Width=28,FontSize=15,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Cursor=Cursors.SizeAll,Foreground=Brushes.LightGray,ToolTip="拖动字幕"};
        speechTools.Children.Add(handle);handle.MouseLeftButtonDown+=DragCaption;
        speechToggle=control("\uE769","暂停听译",ToolbarPause);
        captionDisplay=control("\uE7F0","切换字幕内容",()=>Get<ComboBox>("SpeechDisplay").SelectedIndex=(CaptionContent+1)%3);
        control("\uE8E7","缩小字号",()=>CaptionSizeStep(-2));control("\uE8E8","放大字号",()=>CaptionSizeStep(2));
        captionStyle=control("\uE790","切换字幕样式",()=>Get<RadioButton>("CaptionStyle"+((speech.Appearance+1)%3)).IsChecked=true);
        control("\uE713","字幕设置",()=>{Show();Page(8);OpenSpeechGroup(4);});
        control("\uE962","鼠标穿透 · 在语音设置中关闭",()=>{Get<CheckBox>("SpeechPass").IsChecked=true;SpeechChanged();});
        speechTools.Children.Add(new Border{Width=1,Height=16,Margin=new Thickness(3,0,3,0),Background=Brushes.DimGray});
        captionEnd=control("\uE71A","结束听译并停止收音",EndDesktopSpeech);
        control("\uE711","关闭字幕，不停止听译",ToggleSpeechCaptions);
        captions=new CaptionSurface();layout.Children.Add(captions.View);
        captions.View.Cursor=Cursors.SizeAll;layout.MouseLeftButtonDown+=DragCaption;
        win.MouseEnter+=(o,e)=>SpeechHover(true);
        win.MouseLeave+=(o,e)=>{if(win.IsVisible)leaveSpeech.Start();};
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=CaptionScreenChanged;
        fadeSpeech.Tick+=CaptionTimeout;shrinkSpeech.Tick+=ShrinkCaption;leaveSpeech.Tick+=LeaveCaption;
        win.SizeChanged+=(o,e)=>PositionSpeech();
    }
    void LeaveCaption(object sender,EventArgs e){leaveSpeech.Stop();if(!speechOverlay.IsMouseOver)SpeechHover(false);}
    void DragCaption(object sender,MouseButtonEventArgs e){
        if(speech.Pass||speechDragging)return;
        e.Handled=true;speechDragging=true;fadeSpeech.Stop();shrinkSpeech.Stop();
        try{
            var win=speechOverlay;win.DragMove();
            var scale=CaptionScale();
            var monitor=Forms.Screen.FromPoint(new System.Drawing.Point((int)((win.Left+win.Width/2)/scale.M11),(int)((win.Top+win.ActualHeight/2)/scale.M22)));
            speech.Monitor=monitor.DeviceName;speech.Left=speech.Bottom=null;
            var area=CaptionArea();double bottom=win.Top+win.ActualHeight;
            speech.Positions[speech.Monitor]=new CaptionPosition{
                Center=(win.Left+win.Width/2-area.Left)/area.Width,
                Bottom=bottom>=area.Bottom-16?1:(bottom-area.Top)/area.Height,
                Edge=win.Left<=area.Left+16?-1:win.Left+win.Width>=area.Right-16?1:0};
            SaveSpeech();
        }catch(InvalidOperationException){}
        finally{speechDragging=false;if(speechShown!=null)UpdateSpeechText(true);SpeechHover(speechOverlay.IsMouseOver);}
    }
    void CaptionScreenChanged(object sender,EventArgs e){
        w.Dispatcher.BeginInvoke(new Action(()=>{if(!quitting&&speechOverlay!=null&&speechShown!=null)UpdateSpeechText(true);}));
    }
    Matrix CaptionScale(){
        var source=PresentationSource.FromVisual(w);return source==null?Matrix.Identity:source.CompositionTarget.TransformFromDevice;
    }
    Forms.Screen CaptionMonitor(){
        var scale=CaptionScale();var monitor=Forms.Screen.AllScreens.FirstOrDefault(x=>x.DeviceName==speech.Monitor);
        if(monitor==null&&speech.Left.HasValue&&speech.Bottom.HasValue)
            monitor=Forms.Screen.FromPoint(new System.Drawing.Point((int)(speech.Left.Value/scale.M11),(int)(speech.Bottom.Value/scale.M22)-5));
        return monitor??Forms.Screen.FromHandle(new WindowInteropHelper(w).Handle);
    }
    Rect CaptionArea(Forms.Screen monitor=null){
        var scale=CaptionScale();var r=(monitor??CaptionMonitor()).WorkingArea;
        return new Rect(r.Left*scale.M11,r.Top*scale.M22,r.Width*scale.M11,r.Height*scale.M22);
    }
    void ResetCaptionPosition(){
        speech.Left=speech.Bottom=null;speech.Monitor=null;speech.Positions.Clear();SpeechChanged();PreviewSpeech();
    }
    double CaptionLimit(double width){
        double limit=speech.MaxPercent>0?width*speech.MaxPercent/100:speech.Width;
        return Math.Min(width,Math.Max(360,limit));
    }
    void PositionSpeech(){
        var win=speechOverlay;if(win==null||speechDragging)return;
        var device=CaptionMonitor();var r=CaptionArea(device);
        double x=speech.Left??r.Left+(r.Width-win.Width)/2,bottom=speech.Bottom??r.Top+r.Height*.9;
        CaptionPosition pos;
        if(speech.Positions.TryGetValue(device.DeviceName,out pos)&&pos!=null){
            x=pos.Edge<0?r.Left:pos.Edge>0?r.Right-win.Width:r.Left+pos.Center*r.Width-win.Width/2;
            bottom=r.Top+pos.Bottom*r.Height;
        }
        win.Left=Math.Round(Math.Max(r.Left,Math.Min(r.Right-win.Width,x)));
        win.Top=Math.Round(Math.Max(r.Top,Math.Min(r.Bottom,bottom)-win.ActualHeight));
    }
    void ApplySpeechOverlay(){
        if(speechOverlay==null||speechShown==null)return;
        if(!speech.Float&&!speechPreview){HideSpeechOverlay();return;}
        if(!speechPreview&&!speechPaused&&liveLine!=null&&(CaptionContent==2||liveLine.Draft!=null))speechShown=liveLine;
        if(!speechPreview&&CaptionContent==1&&speechShown.Translation==null&&speechShown.Draft==null&&speechShown.Problem==null){
            speechShown=speechRows.LastOrDefault(x=>x.Draft!=null||x.Translation!=null||x.Problem!=null);
            if(speechShown==null){HideSpeechOverlay();return;}
        }
        var h=new WindowInteropHelper(speechOverlay).EnsureHandle();int flags=GetWindowLong(h,-20)|0x08000000;
        SetWindowLong(h,-20,speech.Pass?flags|0x20:flags&~0x20);SetWindowDisplayAffinity(h,0x11);
        speechToggle.Visibility=speechReady&&!speechFinishing&&!AudioFile&&!speechPreview?Visibility.Visible:Visibility.Collapsed;
        captionEnd.Visibility=speechJob!=null&&!speechFinishing&&!AudioFile&&!speechPreview?Visibility.Visible:Visibility.Collapsed;
        speechToggle.Content=speechPaused?"\uE768":"\uE769";speechToggle.ToolTip=speechPaused?"继续听译":"暂停听译";
        System.Windows.Automation.AutomationProperties.SetName(speechToggle,(string)speechToggle.ToolTip);
        captionDisplay.IsEnabled=!Transcribing;captionDisplay.ToolTip=Transcribing?"转写模式只显示原文":"切换为"+new[]{"仅译文","仅原文","双语字幕"}[CaptionContent];
        captionStyle.ToolTip="切换为"+new[]{"极简悬浮","实时滚动","影院字幕"}[speech.Appearance];
        UpdateSpeechText(true);SpeechHover(speechOverlay.IsMouseOver);
    }
    string PreviousCaption(){
        if(speech.Appearance!=2||speechPaused)return null;
        if(speechPreview)return CaptionContent==2?"The clouds are drifting away.":"云层正在散去。";
        int index=speechShown==liveLine?speechRows.Count:speechRows.IndexOf(speechShown);
        if(index<=0)return null;
        var prev=speechRows[index-1];return prev.Caption(CaptionContent==2?prev.Raw:prev.Translation);
    }
    void UpdateSpeechText(bool reset=false){
        var line=speechShown;if(line==null)return;
        captionFinal=line.Transcript||line.Translation!=null||line.Problem!=null;
        string translated=line.Translation??line.Draft??line.Problem;
        if(CaptionContent==1)translated=line.Caption(translated);
        int stable=line==liveLine&&line.Draft!=null?Math.Min(line.Draft.Length,Math.Max(0,line.Stable)):-1;
        double need=captions.Populate(speech,line==pauseCaption&&CaptionContent==0?null:line.Caption(line.Raw),translated,PreviousCaption(),stable,captionFinal);
        var area=CaptionArea();double limit=CaptionLimit(area.Width);
        desiredCaptionWidth=Math.Min(limit,Math.Max(240,Math.Ceiling(need/80)*80));
        captions.View.MaxHeight=Math.Max(80,area.Height*.46);
        if(speechDragging)return;
        if(!reset&&desiredCaptionWidth==captions.Panel.Width){shrinkSpeech.Stop();return;}
        if(reset||desiredCaptionWidth>captions.Panel.Width||double.IsNaN(captions.Panel.Width)||captions.Panel.Width>limit){
            shrinkSpeech.Stop();SizeCaption();
        }else if(!shrinkSpeech.IsEnabled)shrinkSpeech.Start();
    }
    void ShrinkCaption(object sender,EventArgs e){
        shrinkSpeech.Stop();if(!speechDragging&&speechShown!=null)SizeCaption();
    }
    void SizeCaption(){
        captions.Panel.Width=desiredCaptionWidth;
        speechOverlay.Width=Math.Max(336,desiredCaptionWidth);PositionSpeech();
    }
}
}
