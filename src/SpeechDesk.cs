using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Yichuang {
public partial class Desktop {
    bool followSpeech=true,deskReady;
    int deskScene=-2,lastDesktopMode=3;
    bool awayFromApp;
    readonly System.Windows.Threading.DispatcherTimer deskFocus=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
    static readonly int[] bubbleTimes={3,5,8,12};
    int SpeechScene {get{return AudioFile?-1:AudioBoth?2:AudioMic?1:0;}}
    bool SpeechDesktopVisible {get{return speech!=null&&!AudioFile&&(speech.DesktopMode==1||speech.DesktopMode==2&&awayFromApp);}}
    void SpeechFocusChanged(){
        deskFocus.Stop();
        if(quitting||!deskReady)return;
        if(w.IsActive&&w.IsVisible&&w.WindowState!=WindowState.Minimized)SetSpeechAway(false);
        else deskFocus.Start();
    }
    void SetSpeechAway(bool away){
        if(awayFromApp==away)return;
        awayFromApp=away;
        if(AudioMic&&speechJob!=null)SyncSpeechMini();
    }
    void SetupSpeechDesk(){
        deskFocus.Tick+=(o,e)=>{
            deskFocus.Stop();if(quitting)return;
            // A dialog owned by the application is not a switch to another app.
            var app=Application.Current;
            bool active=app!=null&&app.Windows.OfType<Window>().Any(x=>x!=speechMini&&x!=speechOverlay&&x.IsVisible&&x.IsActive&&x.WindowState!=WindowState.Minimized);
            SetSpeechAway(!active);
        };
        w.Activated+=(o,e)=>SpeechFocusChanged();w.Deactivated+=(o,e)=>SpeechFocusChanged();
        w.StateChanged+=(o,e)=>SpeechFocusChanged();w.IsVisibleChanged+=(o,e)=>SpeechFocusChanged();
        w.Loaded+=(o,e)=>{
            Application.Current.Activated+=(s,a)=>SpeechFocusChanged();
            Application.Current.Deactivated+=(s,a)=>SpeechFocusChanged();SpeechFocusChanged();
        };
        Get<CheckBox>("BubbleAway").IsChecked=speech.BubbleAway;
        Get<CheckBox>("BubbleExpand").IsChecked=speech.BubbleExpand;
        Get<CheckBox>("SystemCaptions").IsChecked=speech.SystemCaptions;
        Get<CheckBox>("RememberMini").IsChecked=speech.RememberMini;
        foreach(var id in new[]{"BubbleAway","BubbleExpand","SystemCaptions","RememberMini"})Get<CheckBox>(id).Click+=(o,e)=>{
            speech.BubbleAway=Checked("BubbleAway");speech.BubbleExpand=Checked("BubbleExpand");
            speech.SystemCaptions=Checked("SystemCaptions");speech.RememberMini=Checked("RememberMini");
            if(!speech.RememberMini){speech.MiniScreen=null;speech.MiniX=speech.MiniY=1;}
            if((AudioMic&&((CheckBox)o).Name=="BubbleAway")||(SpeechScene==0&&((CheckBox)o).Name=="SystemCaptions")){ResetDesktopSession();SyncSpeechMini();if(speech.Float&&speechJob!=null)RestoreCaption();}
            if(speechMini!=null&&AudioMic&&!speech.BubbleExpand&&!miniPinned)CollapseSpeechMini();
            ScheduleMini();SaveSpeech();
        };
        var delay=Get<ComboBox>("BubbleDelay");PrepareMenu(delay);
        SelectSpeech(delay.Name,bubbleTimes.Select(n=>n+" 秒").ToArray(),Array.IndexOf(bubbleTimes,speech.BubbleSeconds));
        delay.SelectionChanged+=(o,e)=>{if(delay.SelectedIndex<0)return;speech.BubbleSeconds=bubbleTimes[delay.SelectedIndex];ScheduleMini();speechSave.Stop();speechSave.Start();};
        var category=Get<ComboBox>("SpeechCategory");PrepareMenu(category);
        category.SelectionChanged+=(o,e)=>{
            for(int i=0;i<6;i++)Get<StackPanel>("VoiceGroup"+i).Visibility=i==category.SelectedIndex?Visibility.Visible:Visibility.Collapsed;
            Get<ScrollViewer>("SpeechSettingsScroll").ScrollToTop();
        };
        SelectSpeech(category.Name,new[]{"语音识别","收音与降噪","翻译与纠错","自动朗读","桌面与字幕","历史与隐私"},0);
        On("SpeechOptionsButton",()=>OpenSpeechGroup(category.SelectedIndex));
        On("SpeechSettingsClose",CloseSpeechGroup);On("SpeechMissing",()=>OpenSpeechGroup(0));
        On("MiniReset",()=>{speech.MiniScreen=null;speech.MiniX=speech.MiniY=1;PositionSpeechMini();SaveSpeech();});
        On("PrivacyJump",()=>{Page(5);Get<RadioButton>("PrefTab0").IsChecked=true;w.Dispatcher.BeginInvoke(new Action(()=>Get<CheckBox>("VoiceSave").BringIntoView()));});
        Get<Border>("SpeechShade").MouseLeftButtonDown+=(o,e)=>{e.Handled=true;CloseSpeechGroup();};
        Get<Grid>("SpeechViewport").SizeChanged+=(o,e)=>{
            double height=e.NewSize.Height;
            Get<TextBlock>("SpeechEmptyIcon").Visibility=ShowIf(height>=105);
            Get<TextBlock>("SpeechEmptyNote").Visibility=ShowIf(height>=58);
            Get<TextBlock>("SpeechEmptyTitle").Visibility=ShowIf(height>=26);
        };
        var list=Get<ListBox>("SpeechLines");
        list.IsVisibleChanged+=(o,e)=>{
            if(list.IsVisible&&followSpeech&&speechRows.Count>0)list.ScrollIntoView(speechRows.Last());
        };
        list.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((o,e)=>{
            if(!list.IsVisible||e.VerticalChange==0||e.ExtentHeightChange!=0||e.ViewportHeightChange!=0)return;
            SetFollow(e.VerticalOffset+e.ViewportHeight>=e.ExtentHeight-.1);
        }));
        On("SpeechFollow",()=>{SetFollow(true);if(speechRows.Count!=0)list.ScrollIntoView(speechRows.Last());});
        speechRows.CollectionChanged+=(o,e)=>{if(speechRows.Count==0)SetFollow(true);};
        deskReady=true;
    }
    void SetFollow(bool value){followSpeech=value;Btn("SpeechFollow").Visibility=value?Visibility.Collapsed:Visibility.Visible;}
    void OpenSpeechGroup(int group){
        Get<ComboBox>("SpeechCategory").SelectedIndex=group;
        var panel=Get<Border>("SpeechSettings");panel.Visibility=Visibility.Visible;
        // Keep the transcript in its normal theme behind the modal shade.
        var desk=Get<Grid>("SpeechDesk");desk.IsHitTestVisible=false;
        KeyboardNavigation.SetTabNavigation(desk,KeyboardNavigationMode.None);
        Get<ScrollViewer>("SpeechSettingsScroll").ScrollToTop();Btn("SpeechSettingsClose").Focus();
        if(Motion){var offset=new TranslateTransform();panel.RenderTransform=offset;Animate(offset,TranslateTransform.XProperty,24,0,180);}
    }
    void CloseSpeechGroup(){
        var panel=Get<Border>("SpeechSettings");if(panel.Visibility!=Visibility.Visible)return;
        bool restore=panel.IsKeyboardFocusWithin;
        panel.Visibility=Visibility.Collapsed;
        var desk=Get<Grid>("SpeechDesk");desk.IsHitTestVisible=true;
        desk.ClearValue(KeyboardNavigation.TabNavigationProperty);
        if(restore)Btn("SpeechOptionsButton").Focus();
    }
    bool SpeechDrawerEscape(KeyEventArgs e){
        if(!Get<Border>("SpeechSettings").IsVisible)return false;
        e.Handled=true;CloseSpeechGroup();return true;
    }
    void UpdateSpeechDesk(bool busy,bool ready){
        if(!deskReady)return;
        Get<ComboBox>("SpeechEngine").IsEnabled=!busy&&micProbe==null;
        Get<TextBlock>("MicUnavailable").Visibility=AudioBoth||AudioMic?Visibility.Collapsed:Visibility.Visible;
        Btn("SpeechMissing").Visibility=ready?Visibility.Collapsed:Visibility.Visible;
        Btn("SpeechMissing").Content=SelectedSpeech.Title+" 未就绪，打开识别设置";
        if(deskScene!=SpeechScene)ResetDesktopSession();
        SyncSpeechMini();
    }
    void ResetDesktopSession(){
        deskScene=SpeechScene;
        lastDesktopMode=AudioBoth?1:AudioMic?2:3;
        bool enabled=!AudioFile&&(AudioBoth|| (AudioMic?speech.BubbleAway:speech.SystemCaptions));
        ApplyDesktopMode(enabled?lastDesktopMode:0);
        if(!speech.RememberMini){speech.MiniScreen=null;speech.MiniX=speech.MiniY=1;}
    }
    // Tray commands only affect the current session, never the next one.
    void SetSpeechDesktopMode(int mode){
        if(AudioFile)return;
        ApplyDesktopMode(mode);SyncSpeechMini();
        if(mode==3&&speechJob!=null){if(speechPaused)ShowSpeechLine(pauseCaption);else RestoreCaption();}
    }
    void ApplyDesktopMode(int mode){
        HideSpeechOverlay();CloseSpeechMini();
        if(mode!=0)lastDesktopMode=mode;
        speech.DesktopMode=mode;speech.Float=mode==3;
    }
    void EndDesktopSpeech(){if(speechJob!=null&&!speechFinishing&&!AudioFile)StartSpeech();}
}
}

