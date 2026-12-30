#if TESTING
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Threading;
using System.Threading.Tasks;
namespace Yichuang {
public partial class Desktop {
    string liveSample;
    public void LiveTest(string[] args){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-6000;w.Top=-6000;
        w.Loaded+=async(o,e)=>{
            try{
                Page(8);w.UpdateLayout();
                engine.Embedded.Folder=Path.GetFullPath(args[1]);engine.Active=ModelProfile.Light;
                if(LiveMode!=1||LivePhrase("The tribal to.","The tribal chief called.",false)!="The tribal"||LivePhrase(null,"I",true)!="")throw new Exception("phrase gate or default");
                bool chinese=Path.GetFileName(args[2]).StartsWith("zh");
                Get<ComboBox>("SpeechLanguage").SelectedIndex=chinese?1:2;
                Get<ComboBox>("SpeechTarget").SelectedIndex=chinese?2:1;
                CreateSpeechOverlay();speechOverlay.Opacity=0;SetSpeechFloat(true);liveSample=Path.GetFullPath(args[2]);
                await engine.TestModel(engine.Active);File.WriteAllText("live-test.txt","");
                foreach(int speed in new[]{1,0,2,3}){
                    engine.Clear();speechRows.Clear();Get<RadioButton>("LiveMode"+Math.Min(speed,2)).IsChecked=true;
                    if(speed==3){Get<RadioButton>("SpeechFile").IsChecked=true;speechFile=liveSample;}
                    StartSpeech();bool seen=false;
                    for(int i=0;i<1000&&speechJob!=null;i++){
                        await Task.Delay(50);
                        if(!seen&&liveLine!=null&&liveLine.Draft!=null){
                            seen=true;w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"live-"+speed+".png");
                            if(speechRows.Contains(liveLine))throw new Exception("draft in export");
                            if(speechShown!=liveLine||captions.Translated.Text!=liveLine.Draft)throw new Exception("live overlay missed draft");
                        }
                    }
                    File.AppendAllText("live-test.txt",speed+" previews="+previewCount+" latency="+string.Join(",",speechRows.Select(x=>x.FirstMs))+" ms; "+Get<TextBlock>("SpeechState").Text+" "+Get<TextBlock>("SpeechProblem").Text+"\n"+SpeechLine.Export(speechRows,".srt"));
                    if(speechJob!=null||speechRows.Count==0||speechRows.Any(x=>x.Translation==null||x.Draft!=null)||liveLine!=null)throw new Exception("incomplete finals");
                    if(speechMini!=null||speechOverlay.IsVisible)throw new Exception("overlay survived session end");
                    if(speechRows.Any(x=>x.Raw.Contains("50 pieces")&&!x.Translation.Contains("50")&&!x.Translation.Contains("五十")))throw new Exception("final lost quantity");
                    if(speed<2&&previewCount==0||speed>=2&&previewCount!=0||speed==3&&latencyCount!=0)throw new Exception("unexpected preview count");
                }
            }catch(Exception ex){File.AppendAllText("live-test.txt",ex.ToString());Environment.ExitCode=1;}finally{Quit();}
        };Run();
    }
    async Task CheckMicPanel(){
        liveSample=Path.Combine(SpeechModel.Root,"zh.wav");
        if(!File.Exists(liveSample)){liveSample=null;return;}
        Get<RadioButton>("SpeechMic").IsChecked=true;
        OpenSpeechGroup(1);w.UpdateLayout();
        var devices=Get<ComboBox>("MicDevice");devices.SelectedIndex=1;
        Get<RadioButton>("MicMode3").IsChecked=true;
        if(speech.MicId!="test"||Get<Grid>("MicTuning").Visibility!=Visibility.Collapsed)throw new Exception("device selection or raw mode: devices="+devices.Items.Count+", selected="+speech.MicId+", profile="+speech.MicProfile+", visible="+Get<Border>("MicPanel").IsVisible);
        Get<RadioButton>("MicMode1").IsChecked=true;Get<Slider>("MicSensitivity").Value=65;
        if(speech.MicProfile!=1||speech.MicSensitivity!=65||!speech.MicAgc)throw new Exception("mic tuning");
        var noise=Get<ComboBox>("MicNoise");noise.SelectedIndex=0;
        if(speech.MicNoise!=0||Get<CheckBox>("MicProtect").IsEnabled)throw new Exception("noise off");
        noise.SelectedIndex=1;
        if(!Get<CheckBox>("MicProtect").IsEnabled||speech.MicNoise!=1)throw new Exception("noise auto");
        TestMicrophone();
        if(micProbe==null||Btn("SpeechStart").IsEnabled)throw new Exception("probe conflict");
        for(int i=0;i<100&&micProbe!=null&&!Get<TextBlock>("MicStatus").Text.Contains("检测到人声");i++)await Task.Delay(50);
        if(micProbe==null||Get<ProgressBar>("MicMeter").Value==0)throw new Exception("probe: "+Get<TextBlock>("MicStatus").Text);
        if(!Get<TextBlock>("MicCompare").Text.Contains("人声概率"))throw new Exception("noise diagnostics");
        w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"mic-test.png");CloseSpeechGroup();
        Get<RadioButton>("SpeechSystem").IsChecked=true;
        for(int i=0;i<40&&micProbe!=null;i++)await Task.Delay(50);
        if(micProbe!=null||speechRows.Count!=0||speechJob!=null||!Btn("SpeechStart").IsEnabled||Get<StackPanel>("MicSection").IsVisible)throw new Exception("probe cleanup");
        Get<RadioButton>("SpeechMic").IsChecked=true;OpenSpeechGroup(1);w.UpdateLayout();devices.SelectedIndex=0;
        Get<RadioButton>("MicMode0").IsChecked=true;Get<Slider>("MicSensitivity").Value=50;
        if(EnglishModel.Installed){
            liveSample=Path.GetFullPath("words.wav");
            if(File.Exists(liveSample)){
                Btn("ReviewCompare").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for(int i=0;i<460&&micProbe!=null;i++)await Task.Delay(50);
                string result=Get<TextBlock>("MicStatus").Text;
                if(!result.Contains("Whisper Base")||!result.Contains("Paraformer")||speechRows.Count!=0||speechJob!=null)throw new Exception("compare: "+result);
                w.Height=870;w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"English-compare.png");
                StopMicTest();if(Get<TextBlock>("MicStatus").Text.Contains("Whisper"))throw new Exception("diagnostic cleanup");
            }
        }
        Theme(2);w.Width=810;w.Height=650;await Task.Delay(180);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"mic-dark.png");
        CloseSpeechGroup();
        Get<RadioButton>("SpeechSystem").IsChecked=true;liveSample=null;Theme(1);w.Width=1080;w.Height=720;
    }
    public void SpeechTest(string[] args){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-6000;w.Top=-6000;
        w.Loaded+=async(o,e)=>{
            try{
                Page(8);await Task.Delay(250);w.UpdateLayout();
                SaveSelectionPreview((FrameworkElement)w.Content,"voice-light.png");
                for(int group=0;group<6;group++){
                    OpenSpeechGroup(group);w.UpdateLayout();
                    if(!Get<Border>("SpeechShade").IsVisible||Get<Grid>("SpeechDesk").IsHitTestVisible||
                       Enumerable.Range(0,6).Any(n=>Get<StackPanel>("VoiceGroup"+n).IsVisible!=(n==group)))throw new Exception("drawer group "+group);
                }
                CloseSpeechGroup();w.UpdateLayout();
                if(Get<Border>("SpeechShade").IsVisible||!Get<Grid>("SpeechDesk").IsHitTestVisible)throw new Exception("drawer close");
                if(w.FindName("SpeechDesktopMode")!=null||!speech.SystemCaptions||!speech.BubbleAway||!speech.BubbleExpand)throw new Exception("automatic desktop defaults");
                Get<RadioButton>("SpeechMic").IsChecked=true;if(speech.Float||speechMini!=null)throw new Exception("idle mic overlay");
                Get<RadioButton>("SpeechSystem").IsChecked=true;if(!speech.Float)throw new Exception("automatic system captions");
                await CheckMicPanel();
                if(LiveMode!=1||Get<WrapPanel>("SpeechModeRow").Visibility!=Visibility.Visible)throw new Exception("no live selector");
                Get<RadioButton>("LiveMode0").IsChecked=true;
                if(LiveMode!=0)throw new Exception("fast mode");
                if(!SelectedSpeech.Builtin||!SelectedSpeech.Installed)throw new Exception("Paraformer not installed");
                Get<ComboBox>("SpeechEngine").SelectedIndex=1;
                if(LiveMode==2||Get<WrapPanel>("SpeechModeRow").Visibility!=Visibility.Visible)throw new Exception("SenseVoice should support preview");
                var sources=Get<ComboBox>("SpeechDownloadSource");
                if(sources.Items.Contains(ModelDownload.Labels[ModelDownload.Magic]))throw new Exception("unverified SenseVoice source offered");
                if(!Get<ComboBox>("SpeechLanguage").Items.Contains("日语")||Get<ComboBox>("SpeechLanguage").Items.Contains("俄语"))throw new Exception("SenseVoice language list");
                Get<ComboBox>("SpeechEngine").SelectedIndex=2;
                if(LiveMode!=2||Get<WrapPanel>("SpeechModeRow").Visibility!=Visibility.Collapsed)throw new Exception("Whisper must not preview");
                if(sources.Items.Contains(ModelDownload.Labels[ModelDownload.Magic]))throw new Exception("unverified Base encoder offered");
                sources.SelectedItem=ModelDownload.Labels[ModelDownload.Mirror];
                if(speech.DownloadSource!=ModelDownload.Mirror)throw new Exception("wrong source mapping");
                Get<ComboBox>("SpeechEngine").SelectedIndex=3;
                if(!sources.Items.Contains(ModelDownload.Labels[ModelDownload.Magic]))throw new Exception("missing Small source");
                sources.SelectedItem=ModelDownload.Labels[ModelDownload.Magic];
                Get<ComboBox>("SpeechEngine").SelectedIndex=2;
                if(sources.SelectedIndex!=0)throw new Exception("incompatible source retained");
                w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"voice-download.png");
                if(!Get<ComboBox>("SpeechLanguage").Items.Contains("俄语"))throw new Exception("language list");
                if(args.Length>2){
                    var testModel=SelectedSpeech;
                    using(var source=new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(5))){
                        await testModel.Install(new Progress<int>(x=>File.WriteAllText("install-progress.txt",x.ToString())),source.Token);
                    }
                    if(!testModel.Installed)throw new Exception("download failed");
                }else Get<ComboBox>("SpeechEngine").SelectedIndex=0;
                Get<RadioButton>("SpeechFile").IsChecked=true;Theme(2);w.Width=810;w.Height=540;
                w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"voice-small.png");
                var item=new SpeechLine{Raw="Hello",Translation="你好",Start=61327,End=63407};
                if(!SpeechLine.Export(new[]{item},".srt").Contains("00:01:01,327 --> 00:01:03,407")||!SpeechLine.Export(new[]{item},".vtt").Contains("00:01:01.327"))throw new Exception("timing");
                if(args.Length>1){
                    if(engine.Active!=ModelProfile.Builtin)throw new Exception("local test only");
                    speechFile=args[1];Label("SpeechPath",Path.GetFileName(speechFile));StartSpeech();
                    for(int i=0;i<700&&speechJob!=null;i++)await Task.Delay(100);
                    if(speechJob!=null||speechRows.Count==0||string.IsNullOrWhiteSpace(speechRows.First().Translation))throw new Exception("speech: "+Get<TextBlock>("SpeechProblem").Text+" "+Get<TextBlock>("SpeechState").Text);
                    File.WriteAllText("voice.srt",SpeechLine.Export(speechRows,".srt"));
                }else speechRows.Add(item);
                SpeechRecordState();w.Width=1080;w.Height=690;Get<ScrollViewer>("Page8").ScrollToTop();w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"voice-dark.png");
                var closeEdit=w.Dispatcher.BeginInvoke(new Action(()=>{
                    var dialog=Application.Current.Windows.OfType<Window>().First(x=>x.Title.StartsWith("校正字幕"));
                    dialog.Opacity=0;dialog.UpdateLayout();SaveSelectionPreview((FrameworkElement)dialog.Content,"voice-edit.png");
                    dialog.Close();
                }));
                string saved=speechRows[0].Pair;CorrectSpeech(speechRows[0]);await closeEdit.Task;if(speechRows[0].Pair!=saved)throw new Exception("cancel correction");
                OpenSpeechGroup(4);await Task.Delay(230);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"voice-settings.png");
                Get<RadioButton>("CaptionStyle2").IsChecked=true;Theme(1);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"voice-rolling.png");
                w.Width=810;w.Height=540;w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"voice-compact.png");
                w.Width=1080;w.Height=690;Get<RadioButton>("CaptionStyle0").IsChecked=true;w.UpdateLayout();
                var legacy=CaptionDefaults(new SpeechOptions{Display=2,Left=122,Bottom=221,Size=32,Alpha=40,Color=1});
                if(legacy.Appearance!=2||legacy.Display!=1||legacy.Left!=122||legacy.Size!=32||legacy.Color!=1||legacy.Alpha!=40||CaptionDefaults(legacy).Display!=1)throw new Exception("migration");
                if(!speech.Plain||speech.Appearance!=0||speech.Size!=28||speech.OriginalSize!=19||!speech.AutoHide||!speech.SmartWrap||speech.MaxPercent!=75)throw new Exception("cinema defaults");
                CreateSpeechOverlay();speechOverlay.Opacity=0;PreviewSpeech();await Task.Delay(220);speechOverlay.UpdateLayout();SaveSelectionPreview((FrameworkElement)speechOverlay.Content,"voice-overlay.png");
                Get<ComboBox>("SpeechOrder").SelectedIndex=1;speechOverlay.UpdateLayout();
                if(captions.Translated.TranslatePoint(new Point(),captions.Panel).Y>=captions.Original.TranslatePoint(new Point(),captions.Panel).Y)throw new Exception("caption order");
                Get<ComboBox>("SpeechOrder").SelectedIndex=0;
                Get<RadioButton>("CaptionStyle1").IsChecked=true;
                if(speech.Plain||speech.Alpha!=65)throw new Exception("minimal preset");
                var plain=Get<CheckBox>("SpeechPlain");var alpha=Get<Slider>("SpeechAlpha");
                plain.IsChecked=true;SpeechChanged();w.UpdateLayout();
                if(alpha.Value!=0||!alpha.IsEnabled)throw new Exception("plain slider disabled");
                var track=Part<Track>(alpha,"PART_Track");
                track.Thumb.RaiseEvent(new DragDeltaEventArgs(track.ActualWidth*.4,0){RoutedEvent=Thumb.DragDeltaEvent});
                if(speech.Plain||alpha.Value<30||alpha.Value>50||((System.Windows.Media.SolidColorBrush)captions.Panel.Background).Color.A<70)throw new Exception("alpha drag "+alpha.Value);
                double remembered=alpha.Value;alpha.Value=0;plain.IsChecked=false;SpeechChanged();
                if(alpha.Value!=remembered)throw new Exception("restore opacity");
                SpeechHover(true);await Task.Delay(220);speechOverlay.UpdateLayout();SaveSelectionPreview((FrameworkElement)speechOverlay.Content,"voice-controls.png");
                var dismiss=speechTools.Children.OfType<Button>().Last();
                dismiss.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(speechPreview||speechOverlay.IsVisible||speech.Float)throw new Exception("close preview");
                CloseSpeechGroup();
                Get<RadioButton>("SpeechSystem").IsChecked=true;SetSpeechFloat(true);
                Get<ComboBox>("SpeechDisplay").SelectedIndex=2;
                liveLine=new SpeechLine{Raw="What a beautiful day!"};RenderLive();PresentSpeech(speechRows.Last());
                if(speechShown!=liveLine||captions.Original.Text!=liveLine.Raw)throw new Exception("early original");
                Get<ComboBox>("SpeechDisplay").SelectedIndex=0;
                HideSpeechOverlay();liveLine=new SpeechLine{Raw="A new phrase"};RenderLive();speechOverlay.UpdateLayout();
                double baseline=captions.Original.PointToScreen(new Point()).Y;
                liveLine.Draft="一个新短语";liveLine.Stable=2;RenderLive();speechOverlay.UpdateLayout();
                if(Math.Abs(captions.Original.PointToScreen(new Point()).Y-baseline)>2)throw new Exception("source moved on first token");
                if(speechShown!=liveLine||captions.Translated.Stable!=2||captions.Translated.Text!=liveLine.Draft||speechRows.Contains(liveLine))throw new Exception("live preview");
                PresentSpeech(speechRows.Last());if(speechShown!=liveLine)throw new Exception("late final replaced preview");
                double narrow=speechOverlay.Width;
                for(int j=0;j<8;j++){
                    liveLine.Raw+=" After the rain the clouds have cleared away.";
                    liveLine.Draft+="雨过天晴，天空渐渐放晴。";RenderLive();
                }
                speechOverlay.UpdateLayout();double wide=speechOverlay.Width;
                if(wide<=narrow||wide>CaptionLimit(CaptionArea().Width)||captions.Translated.Text!=liveLine.Draft)throw new Exception("long draft size");
                await Task.Delay(210);SaveSelectionPreview((FrameworkElement)speechOverlay.Content,"voice-long.png");
                liveLine.Raw="Clear skies.";liveLine.Draft="天晴了。";RenderLive();
                if(speechOverlay.Width!=wide||!shrinkSpeech.IsEnabled)throw new Exception("draft jitter");
                await Task.Delay(1350);if(speechOverlay.Width>=wide)throw new Exception("no delayed shrink");
                Get<CheckBox>("SpeechHide").IsChecked=false;SpeechChanged();SpeechHover(false);
                if(fadeSpeech.IsEnabled||CaptionSeconds("好")!=1.5||CaptionSeconds(new string('好',50))!=7)throw new Exception("caption dwell");
                Get<CheckBox>("SpeechHide").IsChecked=true;SpeechChanged();
                SetSpeechFloat(false);RenderLive();
                if(speechOverlay.IsVisible)throw new Exception("live draft reopened closed overlay");
                SetSpeechFloat(true);RenderLive();
                speechReady=true;PauseSpeech();
                if(liveLine!=null||speechOverlay.IsVisible||!speechPaused)throw new Exception("pause retained preview");
                PauseSpeech();RenderSpeech(new SpeechLine{Raw=CaptionRaw,Translation=CaptionTranslation});
                SpeechHover(true);await Task.Delay(200);speechOverlay.UpdateLayout();SaveSelectionPreview((FrameworkElement)speechOverlay.Content,"voice-live-controls.png");
                speechToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(!speechPaused||speechShown!=pauseCaption||!speechOverlay.IsVisible)throw new Exception("toolbar pause");
                speechToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(speechPaused||speechOverlay.IsVisible)throw new Exception("toolbar resume");
                speechReady=false;speechTime.Reset();
                var oldLine=speechRows.Last();var current=new SpeechLine{Raw="New caption"};speechRows.Add(current);
                plain.IsChecked=true;SpeechChanged();
                var display=Get<ComboBox>("SpeechDisplay");display.SelectedIndex=1;
                PresentSpeech(oldLine);PresentSpeech(current);
                if(speechShown!=oldLine)throw new Exception("translation-only blanked");
                SpeechPartial(current,"新",CancellationToken.None);PresentSpeech(oldLine);
                if(speechShown!=current)throw new Exception("translation-only went backwards");
                display.SelectedIndex=2;
                if(captions.Translated.Visibility!=Visibility.Collapsed||captions.Original.Text!=current.Raw)throw new Exception("original only");
                HideSpeechOverlay();PresentSpeech(current);if(speechOverlay.IsVisible)throw new Exception("late translation revived source");
                PresentSpeech(current,true);
                Get<RadioButton>("CaptionStyle2").IsChecked=true;display.SelectedIndex=1;
                if(captions.Previous.Text!=oldLine.Translation||captions.Translated.Text!="新")throw new Exception("rolling draft");
                display.SelectedIndex=0;PresentSpeech(oldLine);
                if(speechShown!=current||captions.Translated.Text!="新"||current.Pair!=current.Raw)throw new Exception("stale caption or partial export");
                SpeechHover(true);
                if(!speechTools.IsHitTestVisible||fadeSpeech.IsEnabled)throw new Exception("hover toolbar");
                dismiss.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                SpeechPartial(current,"新字幕",CancellationToken.None);
                if(speech.Float||speech.DesktopMode!=0||speechOverlay.IsVisible)throw new Exception("caption reopened");
                SetSpeechFloat(true);PresentSpeech(current);
                Get<CheckBox>("SpeechPass").IsChecked=true;SpeechChanged();
                if((GetWindowLong(new System.Windows.Interop.WindowInteropHelper(speechOverlay).Handle,-20)&0x20)==0)throw new Exception("click through");
                var menu=(TrayMenu)tray.ContextMenuStrip;menu.Opacity=0;
                var screen=System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                Action showTray=()=>menu.Show(new System.Drawing.Point(screen.Right-1,screen.Bottom-1),System.Windows.Forms.ToolStripDropDownDirection.AboveLeft);
                using(var job=new CancellationTokenSource()){
                    speechJob=job;
                    try{
                        showTray();SaveTray(menu,"voice-tray.png");
                        menu.Items.OfType<TrayItem>().Single(i=>i.Text=="隐藏悬浮字幕"&&i.Visible).PerformClick();menu.Close();
                        if(speechOverlay.IsVisible||speech.Float||job.IsCancellationRequested)throw new Exception("tray hide");
                        showTray();menu.Items.OfType<TrayItem>().Single(i=>i.Text=="显示悬浮字幕"&&i.Visible).PerformClick();menu.Close();
                        if(!speechOverlay.IsVisible||!speech.Float||speechShown!=current)throw new Exception("tray restore");
                    }finally{speechJob=null;}
                }
                speechRows.Clear();SpeechRecordState();liveLine=null;speechShown=null;
                Get<RadioButton>("SpeechMic").IsChecked=true;deskFocus.Stop();SetSpeechAway(false);
                using(var desktopJob=new CancellationTokenSource()){
                    speechJob=desktopJob;speechReady=true;speechPaused=false;speechFinishing=false;
                    UpdateSpeech();if(speechMini!=null||speech.Float)throw new Exception("foreground microphone overlay");
                    w.Hide();await Task.Delay(340);
                    if(speechMini==null||!speechMini.IsVisible||!miniCollapsed)throw new Exception("bubble did not start collapsed");
                    w.Show();deskFocus.Stop();SetSpeechAway(false);
                    if(speechMini!=null||speechJob!=desktopJob)throw new Exception("return from tray");
                    SetSpeechAway(true);
                    var preference=Get<CheckBox>("BubbleAway");preference.IsChecked=false;preference.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(speechMini!=null||speechJob!=desktopJob)throw new Exception("bubble opt-out");
                    preference.IsChecked=true;preference.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(speechMini==null||!miniCollapsed)throw new Exception("bubble opt-in");
                    speechMini.UpdateLayout();SaveSelectionPreview((FrameworkElement)speechMini.Content,"voice-bubble.png");
                    ExpandSpeechMini();if(miniCollapsed)throw new Exception("bubble did not expand");
                    var floatingLine=new SpeechLine{Raw="Open Microsoft Word.",Translation="打开 Microsoft Word。",Target="简体中文"};UpdateSpeechMini(floatingLine);
                    if(miniRaw.Text!=floatingLine.Raw||miniTranslation.Text!=floatingLine.Translation)throw new Exception("mini translation content");
                    await Task.Delay(230);speechMini.UpdateLayout();SaveSelectionPreview((FrameworkElement)speechMini.Content,"voice-mini.png");
                    miniCollapse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(!miniCollapsed)throw new Exception("bubble did not collapse");
                    floatingLine.Translation="打开 Word。";floatingLine.Refresh();
                    if(!miniCollapsed)throw new Exception("late correction reopened bubble");
                    liveLine=new SpeechLine{Raw="A draft",Draft="草稿"};RenderLive();
                    if(miniCollapsed||miniTimer.IsEnabled||speechOverlay.IsVisible)throw new Exception("draft expansion");
                    ClearLive(false);if(miniLine!=null||miniRaw.Text!="")throw new Exception("discarded draft retained");
                    var final=new SpeechLine{Raw="A new line",Draft="新句子"};UpdateSpeechMini(final);
                    if(miniTimer.IsEnabled)throw new Exception("timer before final");
                    final.Translation=final.Draft;final.Refresh();
                    if(!miniTimer.IsEnabled)throw new Exception("unchanged final did not start idle timer");
                    miniPin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));MiniTimeout(null,EventArgs.Empty);
                    if(miniCollapsed||miniTimer.IsEnabled)throw new Exception("pin");
                    miniPin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));MiniTimeout(null,EventArgs.Empty);
                    if(!miniCollapsed)throw new Exception("auto collapse");
                    SetSpeechAway(false);if(speechMini!=null||desktopJob.IsCancellationRequested)throw new Exception("foreground cleanup");
                    speech.BubbleExpand=false;SetSpeechAway(true);UpdateSpeechMini(final);
                    if(!miniCollapsed)throw new Exception("bubble-only auto-expanded");
                    speech.BubbleExpand=true;ExpandSpeechMini();if(!speechMini.IsVisible||miniCollapsed)throw new Exception("manual expansion");
                    miniPause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(!speechPaused)throw new Exception("mini pause");
                    miniPause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(speechPaused)throw new Exception("mini resume");
                    SetSpeechDesktopMode(0);if(speechMini!=null||desktopJob.IsCancellationRequested)throw new Exception("desktop mode off");
                    speechJob=null;CloseSpeechMini();speechReady=false;
                }
                CloseSpeechOverlay();
                var records=Get<ListBox>("SpeechLines");
                for(int n=0;n<36;n++)speechRows.Add(new SpeechLine{Raw="Test sentence "+n,Translation="测试译文 "+n,Start=n*2000});
                SpeechRecordState();w.UpdateLayout();records.ScrollIntoView(speechRows.Last());await Task.Delay(120);
                records.ScrollIntoView(speechRows.First());await Task.Delay(120);
                if(followSpeech||!Btn("SpeechFollow").IsVisible)throw new Exception("history scroll did not pause following");
                AddSpeechLine(new SpeechLine{Raw="Next",Translation="下一句",Start=74000});await Task.Delay(100);
                if(followSpeech||records.ItemContainerGenerator.ContainerFromIndex(0)==null)throw new Exception("new line displaced history");
                Btn("SpeechFollow").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(120);
                if(!followSpeech||Btn("SpeechFollow").IsVisible||records.ItemContainerGenerator.ContainerFromItem(speechRows.Last())==null)throw new Exception("follow latest");
                File.WriteAllText("voice-test.txt","PASS");
            }catch(Exception ex){File.WriteAllText("voice-test.txt",ex.ToString());Environment.ExitCode=1;}finally{Quit();}
        };Run();
    }
}
}
#endif
