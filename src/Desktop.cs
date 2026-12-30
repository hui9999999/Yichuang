using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Web.Script.Serialization;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Forms=System.Windows.Forms;
using System.Collections.Generic;
namespace Yichuang {
public partial class Desktop {
    readonly Engine engine=new Engine();
    readonly Window w;
    readonly TextBox source,output;
    readonly ComboBox target;
    readonly DispatcherTimer debounce=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(450)};
    CancellationTokenSource translating,fileJob;
    readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
    System.Drawing.Icon trayIcon;
    Microsoft.Win32.UserPreferenceChangedEventHandler themeChanged;
    bool quitting,loading=true,silent;
    string[] selected=new string[0];
    public static Window Load(){using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))return (Window)XamlReader.Load(stream);}
    T Get<T>(string id) where T:class {return (T)w.FindName(id);}
    Button Btn(string id){return Get<Button>(id);}
    void On(string id,Action fn){Btn(id).Click+=(o,a)=>{try{fn();}catch(Exception e){Error(e);}};}
    bool Checked(string id){return Get<CheckBox>(id).IsChecked==true;}
    string Target {get{return (string)target.SelectedItem??Engine.Languages[0];}}
    void Label(string id,string v){Get<TextBlock>(id).Text=v;}
    void Status(string v,bool ok=true){Label("Status",v);Get<TextBlock>("Status").ToolTip=v;Get<TextBlock>("Status").TextTrimming=TextTrimming.CharacterEllipsis;Get<System.Windows.Shapes.Ellipse>("Lamp").Fill=ok?Brushes.SeaGreen:Brushes.DarkOrange;}
    void Error(Exception e){Status(e is OperationCanceledException?"任务已取消或请求超时":e.Message,false);}
    const int PageCount=11;
    bool railCollapsed;
    void Page(int i){
        if(archiveReady)ArchiveNavigation(i);
        if(i!=8&&speech!=null)CloseSpeechGroup();
        for(int j=0;j<PageCount;j++)Get<FrameworkElement>("Page"+j).Visibility=i==j?Visibility.Visible:Visibility.Collapsed;
        var tab=Get<RadioButton>("Nav"+i);if(tab.IsChecked!=true){tab.IsChecked=true;return;}Label("Heading",tab.Content.ToString());SlideIndicator(i);
        RefreshHubModel();
        if(i==6){Get<RadioButton>("LanguageModels").IsChecked=true;RefreshModels();}
        Get<StackPanel>("LangPanel").Visibility=i==1||i==2?Visibility.Visible:Visibility.Collapsed;
        if(i==4){CommitDraft();ExpireHistory();SearchHistory();}
        if(i==3)UpdateWebState();
        Reveal(Get<FrameworkElement>("Page"+i));
    }
    public void Show(){w.Show();if(w.WindowState==WindowState.Minimized)w.WindowState=WindowState.Normal;w.Activate();}
    public class Preferences {
        public bool InputAuto=true,InputEnhanced=true,InputDirect; public int? BrowserSelection;
        public string SelectionTarget;
        public string InputStyle="自然流畅",InputTarget="自动互译";
        public Dictionary<string,string> InputApps;
        public Dictionary<string,InputZone> InputZones;public bool FeishuComposer=true;
        public string[] InputDisabled,InputCompatible; public int InputMode;
        public bool? SaveVoiceHistory; public int VoiceDays=90; public VoiceBook Reader; public int ReadVoice,ReadServer,ReadIdle=2,ReadMode,SuperVoice,SuperSpeed=1,ReadLang; public bool SuperWarm=true,SuperTerms; public SpeechOptions Speech;public ScreenOptions Screen; public int IdleMinutes=15; public int Retention=-1; public bool? ProtectFavorites; public bool RecoverFiles=true;public bool ReduceMotion,IconPrompt;public bool Auto=true,Start=true,Keep=false,AutoSelect=false,PdfCopy=false,IncludeBrowsers=true,AppCopy=true,ConfirmSelection=true;public int Appearance; public double CaptionSize=20,Opacity=84,Interval=400; public string Terms="",Language,Target; public int[] Bindings; }
    readonly string settings=Path.Combine(Bridge.Folder,"settings.json");
    public Desktop(bool testing=false){
        w=Load();source=Get<TextBox>("Source");output=Get<TextBox>("Output");target=Get<ComboBox>("Target");
        trayIcon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);tray.Icon=trayIcon;
        w.Icon=Imaging.CreateBitmapSourceFromHIcon(trayIcon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());Get<Image>("Logo").Source=w.Icon;
        for(int i=0;i<PageCount;i++){int tab=i;Get<RadioButton>("Nav"+i).Checked+=(o,a)=>Page(tab);}
        bool firstUse=!testing&&!File.Exists(settings)&&!File.Exists(modelsPath);
        Preferences p=new Preferences();
        if(!testing&&File.Exists(settings))try{p=new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(settings))??p;}catch{Status("设置无法读取，已恢复默认值",false);}
        appearance=p.Appearance>=0&&p.Appearance<=2?p.Appearance:0;
        Get<RadioButton>("Look"+appearance).IsChecked=true;Theme(appearance);
        mainVersions=new Versions(this,output,Get<StackPanel>("MainVersions"),pending=>{Btn("PinOutput").IsEnabled=Btn("Copy").IsEnabled=!pending;LoadingLine(pending);});
        SetupModels(testing);
        SetupKeys(p.Bindings);
        Get<CheckBox>("AutoSelect").IsChecked=selectionPreferred=p.AutoSelect;Get<CheckBox>("PdfCopy").IsChecked=p.PdfCopy;
        browserSelection=BrowserChoice(p);
        SetInputList(Get<ComboBox>("BrowserSelection"),browserChoices,browserChoices[browserSelection]);
        Get<CheckBox>("AppCopy").IsChecked=allowAppCopy=p.AppCopy;
        confirmSelection=p.ConfirmSelection;Get<RadioButton>(confirmSelection?"ConfirmSelection":"DirectSelection").IsChecked=true;
        Get<Slider>("CaptionSize").Value=p.CaptionSize;Get<Slider>("OpacitySlider").Value=p.Opacity;Get<Slider>("Interval").Value=p.Interval;
        Get<CheckBox>("Start").IsChecked=engine.AutoStart=p.Start;SetupHistory(p,testing);Get<CheckBox>("Auto").IsChecked=p.Auto;
        LoadTerms(p.Terms);
        target.ItemsSource=Engine.Languages;target.SelectedIndex=Math.Max(0,Array.IndexOf(Engine.Languages,p.Target));
        var editorTarget=Get<ComboBox>("EditorTarget");editorTarget.ItemsSource=Engine.Languages;editorTarget.SelectedItem=target.SelectedItem;
        target.SelectionChanged+=(o,a)=>{if(editorTarget.SelectedItem!=target.SelectedItem)editorTarget.SelectedItem=target.SelectedItem;};
        editorTarget.SelectionChanged+=(o,a)=>{if(editorTarget.SelectedItem!=null&&target.SelectedItem!=editorTarget.SelectedItem)target.SelectedItem=editorTarget.SelectedItem;};
        On("Fold",FoldRail);SetupDesign(p);SetupPaper();
        
        Get<TextBox>("Output").TextChanged+=(o,a)=>Get<TextBlock>("OutputHint").Visibility=string.IsNullOrEmpty(output.Text)?Visibility.Visible:Visibility.Collapsed;
        SetupTranslationPages(p);
        SetupEditor();
        w.PreviewKeyDown+=(o,a)=>{if(a.OriginalSource is TextBox && keyFields.Contains(a.OriginalSource))return;if(a.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Control&&Get<RadioButton>("Nav0").IsChecked==true){a.Handled=true;Translate();}else if(a.Key==Key.Escape){if(ArchiveEscape(a)||VoiceEscape(a)||runtimeMenuOpen||SpeechMenuOpen()||SpeechDrawerEscape(a))return;if(new[]{"HubModel","SelectionTarget","BrowserSelection","InputMode","InputTarget","InputStyle","VoiceDays","ReadMode","ReadLang","ReadServer","ReadIdle","TermLanguage","TermMode","PaperParser","PaperFormat","PaperFile","Columns","PaperMode","PaperReviewer","PaperSubject","IdleDelay","EmbeddedMode","EmbeddedIdle","EmbeddedSource","Retention","Target","EditorTarget","WritingStyle","GlobalModel","Ocr","RegionList","RegionDisplay","RegionOrder","RegionFont","RegionColor","Provider","LocalStyle","ApiStyle","ModelId"}.Any(id=>Get<ComboBox>(id).IsDropDownOpen))return;w.Hide();}};
        On("Go",()=>{if(translating!=null)Cancel();else Translate();});On("Clear",()=>{source.Clear();source.Focus();});
        On("Paste",PasteEditor);On("Copy",()=>{if(output.Text.Length>0){Clipboard.SetText(output.Text);Copied(Btn("Copy"),"复制译文");Status("已复制译文");}});
        On("PinOutput",()=>PinOutput(PinMode.Content));Btn("PinOutput").ContextMenu=PinMenu(PinOutput);
        On("Repair",()=>source.Text=Vision.JoinLines(source.Text));On("Swap",()=>{if(output.Text.Length>0){string old=source.Text;SetPair(output.Text,old);}});
        On("Reconnect",()=>{if(engine.Active==ModelProfile.Builtin)Connect();else Page(6);});
        On("Install",()=>{Bridge.Register(true);UpdateWebState();Status("已为当前用户启用 Chrome 和 Edge 本机通信");});On("Remove",()=>{Bridge.Register(false);UpdateWebState();Status("已移除浏览器主机配置");});
        On("OpenDir",()=>Process.Start("explorer.exe","\""+Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"extension")+"\""));
        SetupFileQueue(p);SetupReadAloud(p);
        On("Shot",()=>Capture(false));On("Capture",()=>Capture(false));On("Watch",()=>Capture(true));
        On("Quit",Quit);loading=false;Changed();
        SetupTray(p,testing);SetupTermPage();SetupSpeech(p.Speech);SetupVoiceArchive(p);SetupDesktopInput(p);SetupTranslationHubs(p);
        if(firstUse){
            Get<Border>("Welcome").Visibility=Visibility.Visible;
            bool fastReady=EmbeddedFile.Haidass.Find(engine.Embedded.Folder)!=null;
            bool q4Ready=EmbeddedFile.Q4.Find(engine.Embedded.Folder)!=null;
            bool ready=fastReady||q4Ready;
            Label("WelcomeTip",fastReady?"极速轻量模型（仅中英）已就绪。输入文字即可离线翻译，多语种可在模型管理下载混元。":q4Ready?"混元轻量版已就绪。输入文字即可离线翻译，首次加载需要几秒。":"请先下载或导入内置翻译模型，也可以连接已有的本地模型或云端 API。");
            Btn("WelcomeModel").Content=ready?"管理翻译模型":"下载或选择模型";
            On("WelcomeModel",()=>Page(6));On("WelcomeScreen",()=>Page(2));On("WelcomeWeb",()=>Page(3));
            On("DismissWelcome",()=>{Get<Border>("Welcome").Visibility=Visibility.Collapsed;if(!File.Exists(settings))SavePreference(pref=>{});});
        }
        if(testing)return;
        themeChanged=(o,e)=>w.Dispatcher.BeginInvoke(new Action(()=>{if(!quitting&&appearance==0)Theme(0);}));
        Microsoft.Win32.SystemEvents.UserPreferenceChanged+=themeChanged;
        w.Closing+=(o,a)=>{if(!quitting){a.Cancel=true;w.Hide();}};
        w.SourceInitialized+=(o,a)=>{TitleTheme();RegisterKeys();};
        selectionTimer.Tick+=SelectionTick;
        ConfigureSelection(p.AutoSelect,p.PdfCopy);
        tray.DoubleClick+=(o,a)=>Show();tray.Visible=true;
        Bridge.Listen(engine,()=>w.Dispatcher.BeginInvoke(new Action(Show)),
            ()=>w.Dispatcher.BeginInvoke(new Action(()=>{Show();Page(6);})),
            (id,text,lang)=>w.Dispatcher.InvokeAsync(()=>ReadWebInput(id,text,lang)).Task.Unwrap(),
            (stamp,input)=>w.Dispatcher.Invoke(()=>ClaimWebGesture(stamp,input),System.Windows.Threading.DispatcherPriority.Background));
        w.Loaded+=(o,a)=>{source.Focus();Connect();WarmReader();};
    }
    static void SafeStep(Action step){try{step();}catch(Exception){}}
    public void Run(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.SessionEnding+=(o,a)=>{
            quitting=true;
            if(themeChanged!=null)SafeStep(()=>Microsoft.Win32.SystemEvents.UserPreferenceChanged-=themeChanged);
            SafeStep(CloseDesktopInput);
            SafeStep(CloseReadAloud);
            SafeStep(()=>{if(embeddedDownload!=null)embeddedDownload.Cancel();});
            SafeStep(CloseSpeech);
            SafeStep(SaveScreenOptions);
            SafeStep(CommitDraft);
            SafeStep(()=>ConfigureSelection(false,false));
            SafeStep(ClosePinned);
            SafeStep(()=>Cancel());
            SafeStep(()=>{if(fileJob!=null)fileJob.Cancel();});
            SafeStep(StopWatch);
            SafeStep(UnregisterKeys);
            SafeStep(()=>tray.Dispose());
            SafeStep(()=>{if(trayIcon!=null)trayIcon.Dispose();});
            SafeStep(()=>engine.Dispose());
        };
        app.Run(w);
    }
    async void Quit(){
        if(quitting)return;quitting=true;
        if(themeChanged!=null)SafeStep(()=>Microsoft.Win32.SystemEvents.UserPreferenceChanged-=themeChanged);
        SafeStep(CloseDesktopInput);
        SafeStep(CloseReadAloud);
        SafeStep(()=>{if(embeddedDownload!=null)embeddedDownload.Cancel();});
        SafeStep(CloseSpeech);
        SafeStep(()=>{if(fileNotice!=null)fileNotice.Close();});
        SafeStep(SaveScreenOptions);
        SafeStep(CommitDraft);
        SafeStep(()=>ConfigureSelection(false,false));
        SafeStep(ClosePinned);
        SafeStep(()=>Cancel());
        SafeStep(()=>{if(fileJob!=null)fileJob.Cancel();});
        SafeStep(StopWatch);
        SafeStep(UnregisterKeys);
        try{await ReleaseAtExit();}
        catch(Exception){}
        finally{
            SafeStep(()=>tray.Dispose());
            SafeStep(()=>{if(trayIcon!=null)trayIcon.Dispose();});
            SafeStep(()=>engine.Dispose());
            if(Application.Current!=null)Application.Current.Shutdown();
        }
    }
    async void Connect(){
        var profile=engine.Active;
        if(profile.Embedded!=null){Status(profile.Embedded.Find(engine.Embedded.Folder)==null?"请在「模型管理」中下载或导入内置离线模型。":profile.DisplayName+" · 已安装，首次翻译时自动加载");return;}
        if(profile!=ModelProfile.Builtin){Status(profile.Label+" · "+profile.Model+" · 可在模型管理测试连接");return;}
        Btn("Reconnect").IsEnabled=false;Status("正在连接 FastFlowLM…",false);
        try{await engine.Ready(CancellationToken.None);if(translating==null&&profile==engine.Active)Status("本地模型就绪"+conflicts);}
        catch(Exception e){if(profile==engine.Active)Error(e);}finally{Btn("Reconnect").IsEnabled=true;RefreshLocalControls();}
    }
    void SetPair(string a,string b,string language=null){
        EndEdit();Cancel();composing=false;compositionRevision++;silent=true;
        try{if(language!=null)target.SelectedItem=language;source.Text=a;output.Text=b;}finally{silent=false;}
    }
    void Cancel(bool preserveVersions=false){if(!preserveVersions)mainVersions.Reset();debounce.Stop();if(translating!=null){translating.Cancel();translating=null;LoadingLine(false);output.Clear();Status("已停止");}Btn("Go").Content="翻译   Ctrl + Enter";}
    void Changed(){if(loading)return;Cancel();output.Clear();string txt=source.Text;
        Get<TextBlock>("Hint").Visibility=txt.Length==0?Visibility.Visible:Visibility.Collapsed;
        Get<TextBlock>("Dest").Visibility=Target=="自动互译"?Visibility.Visible:Visibility.Collapsed;Label("Count",txt.Length+" 个字符");Label("Dest",txt.Length==0&&Target=="自动互译"?"简体中文 / 英语":Engine.Direction(txt,Target));
        if(!composing&&Checked("Auto")&&!silent&&!string.IsNullOrWhiteSpace(txt)){
            string hit;
            if(engine.CachedLine(txt,Target,out hit)){
                mainVersions.Bind(txt,Target,hit,engine.Active.Label);Status("译文缓存 · "+engine.Active.Label);mainVersions.HistoryId=Remember(txt,hit,Target,engine.Active.Label,engine.StyleOf(engine.Active),"文本",true);
            }else{int delay=AutoDelay(txt,engine.Active.Local,pasting,erasing);
                if(delay==0)Translate(true);else{debounce.Interval=TimeSpan.FromMilliseconds(delay);debounce.Start();}}
        }
    }
    async void Translate(bool preview=false,bool fresh=false){
        if(composing)return;
        if(!preview)CommitDraft();
        Cancel();string raw=source.Text;if(string.IsNullOrWhiteSpace(raw)){source.Focus();return;}
        var job=translating=new CancellationTokenSource();string lang=Target;var model=engine.Active;string style=engine.StyleOf(model);long first=-1;var watch=Stopwatch.StartNew();Btn("Go").Content="停止翻译";LoadingLine(true);Status("正在等待 · "+model.Label,false);output.Clear();
        try{
            var result=await engine.Translate(raw,lang,2,job.Token,
                t=>w.Dispatcher.BeginInvoke(new Action(()=>{if(translating==job){if(first<0)first=watch.ElapsedMilliseconds;output.Text=t;}})),
                phase=>w.Dispatcher.BeginInvoke(new Action(()=>{if(translating==job){
                    bool generating=phase=="正在翻译…";
                    Status(phase=="正在连接本机模型…"?"正在连接本机模型，首次加载需要几秒…":phase,generating);
                }})),fresh:fresh);
            if(job==translating){mainVersions.Bind(raw,lang,result,model.Label,style);Status((model.Local?"本地":"云端")+"翻译完成    "+watch.Elapsed.TotalSeconds.ToString("0.00")+" 秒");Get<TextBlock>("Status").ToolTip=model.Label+(first<0?"":" · 首字 "+first+" ms");mainVersions.HistoryId=Remember(raw,result,lang,model.Label,style,"文本",preview&&Get<RadioButton>("Nav4").IsChecked!=true);}
        }catch(Exception e){if(translating==job){output.Clear();Error(e);}}
        finally{if(translating==job){translating=null;Btn("Go").Content="翻译   Ctrl + Enter";LoadingLine(false);}job.Dispose();}
    }
    volatile bool paused;
#if TESTING
    public void Smoke(){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;
        w.Loaded+=async(o,a)=>{
            try{
                Page(0);
                for(int i=0;i<3;i++){
                    engine.Clear();source.Clear();
                    if(i==1){source.Text="你";await Task.Delay(210);source.Text="你是";await Task.Delay(220);}
                    if(i==2){source.Text="请将这封邮件翻译成中文，并确认明天上午的会议时间。";await Task.Delay(300);}
                    source.Text="你是谁";
                    for(int j=0;j<500&&(debounce.IsEnabled||translating!=null);j++)await Task.Delay(30);
                    if(!output.Text.ToLowerInvariant().Contains("who are you"))throw new Exception("Question #"+i+" failed: "+output.Text+" "+Get<TextBlock>("Status").Text);
                    if(i==2){w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"question-desktop.png");}
                }
                source.Text="The clouds are clearing.";
                for(int i=0;i<120&&(translating!=null||output.Text.Length==0);i++)await Task.Delay(250);
                if(!output.Text.Contains("云"))throw new Exception("No output. "+Get<TextBlock>("Status").Text);
                var versionBar=(DockPanel)Get<StackPanel>("MainVersions").Children[0];
                var polish=(Button)versionBar.Children[2];polish.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for(int j=0;j<500&&mainVersions.Pending;j++)await Task.Delay(30);
                if((string)polish.Content!="润色"||!output.Text.Contains("云"))throw new Exception("local polish failed "+output.Text);
                PinOutput(PinMode.Content);await Task.Delay(70);
                var card=pinned.Single();var menu=card.Alternatives.StylePicker;
                menu.SelectedItem="口语交流";
                for(int j=0;j<500&&card.Alternatives.Pending;j++)await Task.Delay(30);
                if((string)menu.SelectedItem!="口语交流"||engine.LocalStyle!="自然流畅"||!card.Body.Text.Contains("云"))throw new Exception("pinned style isolation");
                ClosePinned();
                var selector=Get<ComboBox>("WritingStyle");selector.SelectedItem="忠实直译";
                for(int j=0;j<500&&translating!=null;j++)await Task.Delay(30);
                if(engine.LocalStyle!="忠实直译"||!output.Text.Contains("云"))throw new Exception("main style selector");
                source.Clear();selector.SelectedItem="自然流畅";
                var stopwatch=Stopwatch.StartNew();source.Text="你好\r\n";
                for(int j=0;j<600&&(translating!=null||output.Text.Length==0);j++)await Task.Delay(10);
                if(!output.Text.ToLowerInvariant().Contains("hello"))throw new Exception("Greeting failed: "+output.Text);
                long actual=stopwatch.ElapsedMilliseconds;source.Clear();stopwatch.Restart();source.Text="你好";
                if(!output.Text.ToLowerInvariant().Contains("hello"))throw new Exception("Cache miss");
                long cacheMs=stopwatch.ElapsedMilliseconds;ApplyRetention(1);source.Clear();
                source.Text="你好，我是康慧，今天我站在这里";
                for(int j=0;j<500&&(debounce.IsEnabled||translating!=null||draft!=null);j++)await Task.Delay(30);
                if(memory.Count!=1)throw new Exception("first sentence failed: "+Get<TextBlock>("Status").Text);
                source.AppendText("，");BeginComposition();source.AppendText("shou'y");await Task.Delay(520);
                if(translating!=null||debounce.IsEnabled||memory.Count!=1)throw new Exception("translated preedit");
                source.Text="你好，我是康慧，今天我站在这里，首先要感谢";FinishComposition();await Task.Delay(60);
                for(int j=0;j<500&&(debounce.IsEnabled||translating!=null||draft!=null);j++)await Task.Delay(30);
                if(memory.Count!=1||memory[0].Raw!=source.Text||memory[0].Versions[0].Value!=output.Text)throw new Exception("history mismatch: "+Get<TextBlock>("Status").Text);
                Page(4);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"history-live.png");
                File.WriteAllText("desktop-test.txt","你是谁 -> Who are you (direct, typing, request replacement) OK. 你好 with newline: "+actual+" ms; cache: "+cacheMs+" ms; live history: "+memory.Count+" row, "+output.Text+"  "+Get<TextBlock>("Status").Text+"  "+conflicts+"  "+string.Join(",",bindings.Select(ShortcutName)));
            }catch(Exception e){Environment.ExitCode=1;File.WriteAllText("desktop-test.txt",e.ToString());}finally{Quit();}
        };Run();
    }
    public void Preview(string directory){
        w.Width=1010;w.Height=640;
        SetPair("The telescope collects faint light from distant galaxies. Some of that light has traveled for billions of years to reach us.","望远镜收集来自遥远星系的微弱光线。其中一些光穿越了数十亿年才抵达地球。");mainVersions.Bind(source.Text,Target,output.Text,engine.Active.Label);Status("本地模型就绪");
        for(int i=0;i<9;i++){
            Theme(i==6?2:1);Page(i>=7?6:i%6);if(i==8)EditModel(null);var root=(FrameworkElement)w.Content;var size=new Size(1000,590);root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
            var bmp=new RenderTargetBitmap(1000,590,96,96,PixelFormats.Pbgra32);bmp.Render(root);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));using(var f=File.Create(Path.Combine(directory,"page"+i+".png")))enc.Save(f);
        }
        tray.Dispose();engine.Dispose();
    }
#endif
}
}


