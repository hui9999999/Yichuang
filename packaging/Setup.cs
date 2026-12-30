using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Yichuang;
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
class Setup {
    static readonly byte[] FooterMagic={0x59,0x43,0x47,0x55,0x46,0x30,0x31,0x00};
    const string UninstallKey=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Yichuang";
    const string RunKey=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    const string RunValue="Yichuang";
    const string NativeHost="app.yichuang.translate";
    const long BaseInstallBytes=265L*1024*1024;
    const long BufferBytes=64L*1024*1024;
#if OFFLINE
    static readonly bool Offline=true;
#else
    static readonly bool Offline=false;
#endif
    static SolidColorBrush Frozen(byte r,byte g,byte b){var brush=new SolidColorBrush(Color.FromRgb(r,g,b));brush.Freeze();return brush;}
    static bool SystemDark(){
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")){
                if(key==null)return false;
                object v=key.GetValue("AppsUseLightTheme");
                return v!=null&&Convert.ToInt32(v)==0;
            }
        }catch(Exception){return false;}
    }
    static void ApplyPalette(FrameworkElement target,bool dark){
        ResourceDictionary r=target.Resources;
        if(dark){
            r["Paper"]=Frozen(28,33,43);
            r["CardBg"]=Frozen(36,42,54);
            r["Ink"]=Frozen(235,241,250);
            r["Muted"]=Frozen(155,168,189);
            r["Edge"]=Frozen(56,66,84);
            r["Accent"]=Frozen(68,128,255);
            r["AccentSoft"]=Frozen(34,53,88);
            r["TrackBg"]=Frozen(49,58,74);
            r["Success"]=Frozen(36,184,122);
            r["SuccessSoft"]=Frozen(24,52,44);
            r["Warn"]=Frozen(230,162,56);
            r["WarnSoft"]=Frozen(59,46,27);
            r["Danger"]=Frozen(239,96,104);
            r["DangerSoft"]=Frozen(62,32,37);
        }else{
            r["Paper"]=Brushes.White;
            r["CardBg"]=Frozen(246,248,252);
            r["Ink"]=Frozen(23,37,58);
            r["Muted"]=Frozen(96,112,135);
            r["Edge"]=Frozen(214,223,234);
            r["Accent"]=Frozen(35,95,229);
            r["AccentSoft"]=Frozen(236,243,255);
            r["TrackBg"]=Frozen(226,232,241);
            r["Success"]=Frozen(18,148,96);
            r["SuccessSoft"]=Frozen(232,248,240);
            r["Warn"]=Frozen(202,132,22);
            r["WarnSoft"]=Frozen(255,246,227);
            r["Danger"]=Frozen(196,49,58);
            r["DangerSoft"]=Frozen(254,238,239);
        }
    }
    static Window LoadWizard(bool dark){
        Window win;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("SetupWindow.xaml"))
            win=(Window)XamlReader.Load(stream);
        ApplyPalette(win,dark);
        try{
            using(var iconStream=Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.ico")){
                if(iconStream!=null){
                    var frame=BitmapFrame.Create(iconStream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                    win.Icon=frame;
                    var img=win.FindName("AppIcon") as Image;
                    if(img!=null)img.Source=frame;
                }
            }
        }catch(Exception){}
        win.MaxHeight=SystemParameters.WorkArea.Height*0.92;
        return win;
    }
    static string ReadRelease(){
        try{return FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).ProductVersion??"";}
        catch(Exception){return "";}
    }
    static string DefaultDest(){
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(UninstallKey)){
                string existing=key==null?null:key.GetValue("InstallLocation") as string;
                if(!string.IsNullOrWhiteSpace(existing)&&File.Exists(Path.Combine(existing,"Yichuang.exe")))
                    return existing;
            }
        }catch(Exception){}
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Yichuang");
    }
    static bool HasStartupEntry(string dest){
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(RunKey)){
                string val=key==null?null:key.GetValue(RunValue) as string;
                if(string.IsNullOrWhiteSpace(val))return false;
                string root=Path.GetFullPath(dest).TrimEnd('\\')+"\\";
                return val.IndexOf(root,StringComparison.OrdinalIgnoreCase)>=0;
            }
        }catch(Exception){return false;}
    }
    static string ExistingVersion(string dest){
        try{
            string exe=Path.Combine(dest,"Yichuang.exe");
            if(!File.Exists(exe))return null;
            return FileVersionInfo.GetVersionInfo(exe).ProductVersion;
        }catch(Exception){return null;}
    }
    static string FormatBytes(long bytes){
        if(bytes>=1024L*1024*1024)return (bytes/(1024.0*1024*1024)).ToString("0.0")+" GB";
        return Math.Max(1,(int)Math.Round(bytes/(1024.0*1024)))+" MB";
    }
    static long AvailableSpace(string folder){
        try{
            string root=Path.GetPathRoot(Path.GetFullPath(folder));
            var drive=new DriveInfo(root);
            if(drive.IsReady)return drive.AvailableFreeSpace;
        }catch(Exception){}
        return -1;
    }
    static string EntryModule(string name){
        string norm=name.Replace('\\','/');
        if(norm.StartsWith("ocr/",StringComparison.OrdinalIgnoreCase))return "本地 OCR 组件";
        if(norm.StartsWith("voice/",StringComparison.OrdinalIgnoreCase))return "离线语音识别组件";
        if(norm.StartsWith("runtime/haidass/",StringComparison.OrdinalIgnoreCase))return "极速翻译引擎";
        if(norm.StartsWith("runtime/",StringComparison.OrdinalIgnoreCase))return "离线推理运行库";
        if(norm.StartsWith("extension/",StringComparison.OrdinalIgnoreCase))return "浏览器扩展";
        return "主程序";
    }
    static void RenderPng(Window win,string file){
        var root=(FrameworkElement)win.Content;
        root.Measure(new Size(win.Width,double.PositiveInfinity));
        double maxH=win.MaxHeight>0?win.MaxHeight:900;
        double h=Math.Min(maxH,Math.Max(1,Math.Ceiling(root.DesiredSize.Height)));
        root.Measure(new Size(win.Width,h));
        root.Arrange(new Rect(0,0,win.Width,h));
        root.UpdateLayout();
        int pw=Math.Max(1,(int)Math.Ceiling(win.Width));
        int ph=Math.Max(1,(int)Math.Ceiling(h));
        var rtb=new RenderTargetBitmap(pw,ph,96,96,PixelFormats.Pbgra32);
        var bg=new DrawingVisual();
        using(var dc=bg.RenderOpen()){
            dc.DrawRectangle(win.Resources["CardBg"] as Brush,null,new Rect(0,0,pw,ph));
        }
        rtb.Render(bg);
        rtb.Render(root);
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file)));
        using(var fs=File.Create(file))enc.Save(fs);
    }
    static int RunPreview(string outDir){
        Directory.CreateDirectory(outDir);
        string release=ReadRelease();
        string dest=DefaultDest();
        for(int t=0;t<2;t++){
            bool dark=t==1;
            var w=LoadWizard(dark);
            new Wizard(w,dest,release,true).ConfigurePreview(0,dark);
            RenderPng(w,Path.Combine(outDir,dark?"step1-dark.png":"step1-light.png"));
        }
        var w2=LoadWizard(false);
        new Wizard(w2,dest,release,true).ConfigurePreview(1,false);
        RenderPng(w2,Path.Combine(outDir,"step2-install.png"));
        var w3=LoadWizard(false);
        new Wizard(w3,dest,release,true).ConfigurePreview(2,false);
        RenderPng(w3,Path.Combine(outDir,"step3-done.png"));
        return 0;
    }
    [STAThread] static int Main(string[] args){
        if(args.Length==1&&args[0]=="--verify")return RunVerify();
        if(args.Length==2&&args[0]=="--preview")return RunPreview(args[1]);
        try{
            string release=ReadRelease();
            string dest=DefaultDest();
            var win=LoadWizard(SystemDark());
            var wizard=new Wizard(win,dest,release,false);
            win.ShowDialog();
            return wizard.ExitCode;
        }catch(Exception e){
            new AppDialog(null,"安装程序出错",e.Message,"关闭").Inform();
            return 1;
        }
    }
    static int RunVerify(){
        string dest=Path.Combine(Environment.CurrentDirectory,"verify-"+Guid.NewGuid().ToString("N"));
        string stage=null;
        try{
            // Verify SetupWindow.xaml loads cleanly without displaying UI.
            LoadWizard(false);
            LoadWizard(true);
            stage=dest+".stage-"+Guid.NewGuid().ToString("N");
            string stageRoot=Path.GetFullPath(stage)+Path.DirectorySeparatorChar;
            ExtractPayload(stageRoot,null,CancellationToken.None);
            VerifyPayload(stageRoot);
            if(Offline)ExtractModel(Path.Combine(stageRoot,"models"),EmbeddedFile.Haidass,CancellationToken.None,null);
            return 0;
        }catch(Exception e){
            File.WriteAllText("setup-error.txt",e.ToString());
            return 1;
        }finally{
            if(stage!=null&&Directory.Exists(stage))try{Directory.Delete(stage,true);}catch(Exception){}
            if(Directory.Exists(dest))try{Directory.Delete(dest,true);}catch(Exception){}
        }
    }
    static void ExtractPayload(string stageRoot,Action<int,string> report,CancellationToken ct){
        Directory.CreateDirectory(stageRoot);
        using(var data=Assembly.GetExecutingAssembly().GetManifestResourceStream("portable.zip"))
        using(var zip=new ZipArchive(data,ZipArchiveMode.Read)){
            int total=Math.Max(1,zip.Entries.Count),done=0;
            foreach(var entry in zip.Entries){
                ct.ThrowIfCancellationRequested();
                string path=Path.GetFullPath(Path.Combine(stageRoot,entry.FullName));
                if(!path.StartsWith(stageRoot,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("压缩包路径异常");
                done++;
                if(string.IsNullOrEmpty(entry.Name))continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                entry.ExtractToFile(path,true);
                if(report!=null)report(done*100/total,EntryModule(entry.FullName));
            }
        }
    }
    sealed class Wizard {
        readonly Window win;
        readonly string release;
        readonly bool preview;
        internal int ExitCode;
        string dest;
        int modelChoice; // 0 = Haidass, 1 = Q4, 2 = Skip
        int source=ModelDownload.Auto;
        int currentStep;
        bool busyRunning,installedOk,modelReady,modelSkipped;
        string modelNote="";
        CancellationTokenSource modelStop;
        readonly Dictionary<int,Button> sourceButtons=new Dictionary<int,Button>();

        T Part<T>(string name) where T:FrameworkElement {return (T)win.FindName(name);}
        void SetStep(int step){
            currentStep=step;
            Part<StackPanel>("StepConfig").Visibility=step==0?Visibility.Visible:Visibility.Collapsed;
            Part<StackPanel>("StepInstall").Visibility=step==1?Visibility.Visible:Visibility.Collapsed;
            Part<StackPanel>("StepDone").Visibility=step==2?Visibility.Visible:Visibility.Collapsed;
            for(int i=0;i<3;i++){
                var dot=Part<Border>("StepDot"+i);
                var num=Part<TextBlock>("StepNum"+i);
                var lbl=Part<TextBlock>("StepLbl"+i);
                if(i<step){
                    dot.SetResourceReference(Border.BackgroundProperty,"Success");
                    num.Text="✓";num.Foreground=Brushes.White;
                    lbl.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
                    lbl.FontWeight=FontWeights.Normal;
                }else if(i==step){
                    dot.SetResourceReference(Border.BackgroundProperty,"Accent");
                    num.Text=(i+1).ToString();num.Foreground=Brushes.White;
                    lbl.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
                    lbl.FontWeight=FontWeights.SemiBold;
                }else{
                    dot.SetResourceReference(Border.BackgroundProperty,"TrackBg");
                    num.Text=(i+1).ToString();num.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
                    lbl.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
                    lbl.FontWeight=FontWeights.Normal;
                }
            }
            Part<Border>("StepLine0").SetResourceReference(Border.BackgroundProperty,step>0?"Success":"Edge");
            Part<Border>("StepLine1").SetResourceReference(Border.BackgroundProperty,step>1?"Success":"Edge");
            Part<CheckBox>("OptLaunch").Visibility=step==2?Visibility.Visible:Visibility.Collapsed;
            Part<Button>("BtnSkipModel").Visibility=Visibility.Collapsed;
            Part<Button>("BtnCancel").Visibility=step==2?Visibility.Collapsed:Visibility.Visible;
            if(step==0){
                Part<Button>("BtnCancel").IsEnabled=true;
                Part<Button>("BtnCancel").Content="取消";
                UpdateUpgradeAndSpace();
            }else if(step==1){
                Part<Button>("BtnPrimary").Visibility=Visibility.Collapsed;
                Part<Button>("BtnCancel").IsEnabled=false;
            }else{
                Part<Button>("BtnPrimary").Visibility=Visibility.Visible;
                Part<Button>("BtnPrimary").IsEnabled=true;
                UpdateDoneButton();
            }
        }
        void UpdateDoneButton(){
            bool launch=Part<CheckBox>("OptLaunch").IsChecked==true;
            Part<Button>("BtnPrimary").Content=launch?"完成并启动":"完成";
        }
        void SetStage(int index,string state,string sub){
            var dot=Part<Border>("StageDot"+index);
            var icon=Part<TextBlock>("StageIcon"+index);
            var label=Part<TextBlock>("StageSub"+index);
            label.Text=sub;
            if(state=="done"){
                dot.SetResourceReference(Border.BackgroundProperty,"Success");
                icon.Text="✓";icon.Foreground=Brushes.White;
                label.SetResourceReference(TextBlock.ForegroundProperty,"Success");
            }else if(state=="active"){
                dot.SetResourceReference(Border.BackgroundProperty,"Accent");
                icon.Text="●";icon.Foreground=Brushes.White;
                label.SetResourceReference(TextBlock.ForegroundProperty,"Accent");
            }else if(state=="warn"){
                dot.SetResourceReference(Border.BackgroundProperty,"Warn");
                icon.Text="!";icon.Foreground=Brushes.White;
                label.SetResourceReference(TextBlock.ForegroundProperty,"Warn");
            }else{
                dot.SetResourceReference(Border.BackgroundProperty,"TrackBg");
                icon.Text=(index+1).ToString();icon.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
                label.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            }
        }
        EmbeddedFile SelectedModel(){
            if(Offline)return EmbeddedFile.Haidass;
            return modelChoice==0?EmbeddedFile.Haidass:modelChoice==1?EmbeddedFile.Q4:null;
        }
        bool ModelAlreadyPresent(EmbeddedFile model){
            if(model==null)return false;
            try{
                string target=Path.Combine(EmbeddedFile.DefaultFolder,model.Name);
                return File.Exists(target)&&new FileInfo(target).Length==model.Size;
            }catch(Exception){return false;}
        }
        void UpdateEnvBanner(){
            bool ok=HasRuntime();
            var banner=Part<Border>("EnvBanner");
            var dot=Part<Border>("EnvDot");
            var icon=Part<System.Windows.Shapes.Path>("EnvIcon");
            var text=Part<TextBlock>("EnvText");
            var btn=Part<Button>("BtnInstallVc");
            if(ok){
                banner.SetResourceReference(Border.BackgroundProperty,"SuccessSoft");
                dot.SetResourceReference(Border.BackgroundProperty,"Success");
                icon.Data=Geometry.Parse("M 4.5,9.2 L 7.5,12.2 L 13.5,5.8");
                text.Text="运行环境已就绪（Visual C++ x64 运行库）";
                btn.Visibility=Visibility.Collapsed;
            }else{
                banner.SetResourceReference(Border.BackgroundProperty,"WarnSoft");
                dot.SetResourceReference(Border.BackgroundProperty,"Warn");
                icon.Data=Geometry.Parse("M 9,4.5 L 9,10 M 9,12.8 L 9,13.6");
                text.Text="需要安装或升级 Visual C++ x64 运行库才能运行本地组件。";
                btn.Visibility=Visibility.Visible;
            }
        }
        void UpdateUpgradeAndSpace(){
            string oldVer=preview?null:ExistingVersion(dest);
            string edition=Offline?"完整离线版":"标准版";
            if(!string.IsNullOrEmpty(oldVer)){
                Part<TextBlock>("Heading").Text="升级译窗";
                Part<TextBlock>("EditionBadge").Text=string.IsNullOrEmpty(release)?edition:"v"+oldVer+" → v"+release;
                Part<TextBlock>("UpgradeNote").Visibility=Visibility.Visible;
                Part<Button>("BtnPrimary").Content="开始升级";
            }else{
                Part<TextBlock>("Heading").Text="安装译窗";
                Part<TextBlock>("EditionBadge").Text=string.IsNullOrEmpty(release)?edition:"v"+release+" · "+edition;
                Part<TextBlock>("UpgradeNote").Visibility=Visibility.Collapsed;
                Part<Button>("BtnPrimary").Content="开始安装";
            }
            Part<TextBlock>("PathText").Text=dest;
            Part<TextBlock>("PathText").ToolTip=dest;
            EmbeddedFile m=SelectedModel();
            bool hasModel=ModelAlreadyPresent(m);
            long need=BaseInstallBytes+(m!=null&&!hasModel?m.Size:0L)+BufferBytes;
            long free=AvailableSpace(dest);
            var space=Part<TextBlock>("SpaceText");
            bool enough=free<0||free>=need;
            if(free>=0){
                space.Text="所需空间约 "+FormatBytes(need)+" · 目标盘可用 "+FormatBytes(free)+(enough?"":"（空间不足）");
            }else{
                space.Text="所需空间约 "+FormatBytes(need);
            }
            space.SetResourceReference(TextBlock.ForegroundProperty,enough?"Muted":"Danger");
            if(currentStep==0){
                Part<Button>("BtnPrimary").Visibility=Visibility.Visible;
                Part<Button>("BtnPrimary").IsEnabled=enough;
            }
            if(Offline){
                Part<Border>("OfflineModelCard").Visibility=Visibility.Visible;
                Part<StackPanel>("StandardModelCards").Visibility=Visibility.Collapsed;
                if(hasModel){
                    Part<TextBlock>("OfflineModelTitle").Text="已检测到本地极速轻量模型（Haidass 2.0 143M）";
                    Part<TextBlock>("OfflineModelDesc").Text="已通过本地检测，安装时将直接保留，不会重复覆盖。";
                }
            }else{
                Part<Border>("OfflineModelCard").Visibility=Visibility.Collapsed;
                Part<StackPanel>("StandardModelCards").Visibility=Visibility.Visible;
                bool hasH=ModelAlreadyPresent(EmbeddedFile.Haidass);
                bool hasQ=ModelAlreadyPresent(EmbeddedFile.Q4);
                Part<TextBlock>("BadgeTxt0").Text=hasH?"已就绪":"推荐 · 153 MB";
                Part<TextBlock>("Desc0").Text=hasH?"已检测到本地模型文件，安装后可直接离线中英互译。":"CPU 极速推理、低内存占用，适合日常中英互译。";
                Part<TextBlock>("BadgeTxt1").Text=hasQ?"已就绪":"1.35 GB";
                Part<TextBlock>("Desc1").Text=hasQ?"已检测到本地模型文件，安装后可直接多语种离线翻译。":"支持中、英、日、韩、俄、法、德等 12 语种，译质更佳。";
                SelectModelCard(modelChoice);
            }
        }
        void SelectModelCard(int idx){
            modelChoice=idx;
            for(int i=0;i<3;i++){
                bool active=i==idx;
                var card=Part<Border>("ModelOpt"+i);
                var radio=Part<Border>("Radio"+i);
                card.SetResourceReference(Border.BackgroundProperty,active?"AccentSoft":"Paper");
                card.SetResourceReference(Border.BorderBrushProperty,active?"Accent":"Edge");
                card.BorderThickness=new Thickness(active?1.2:1);
                radio.SetResourceReference(Border.BorderBrushProperty,active?"Accent":"Edge");
                radio.BorderThickness=new Thickness(active?5:1.5);
                if(i<2){
                    var badge=Part<Border>("Badge"+i);
                    var btxt=Part<TextBlock>("BadgeTxt"+i);
                    badge.SetResourceReference(Border.BackgroundProperty,active?"Paper":"TrackBg");
                    btxt.SetResourceReference(TextBlock.ForegroundProperty,active?"Accent":"Muted");
                }
            }
            EmbeddedFile m=SelectedModel();
            bool needDownload=m!=null&&!ModelAlreadyPresent(m);
            Part<StackPanel>("SourceBox").Visibility=needDownload?Visibility.Visible:Visibility.Collapsed;
            if(needDownload)RebuildSources(m);
        }
        void RebuildSources(EmbeddedFile m){
            var panel=Part<WrapPanel>("SourceButtons");
            panel.Children.Clear();
            sourceButtons.Clear();
            bool allowMagic=m!=EmbeddedFile.Haidass;
            if(!allowMagic&&source==ModelDownload.Magic)source=ModelDownload.Auto;
            for(int i=0;i<ModelDownload.Labels.Length;i++){
                if(i==ModelDownload.Magic&&!allowMagic)continue;
                int id=i;
                var btn=new Button{
                    Tag=id,
                    Content=i==0?"自动选择":ModelDownload.Labels[i],
                    Style=(Style)win.Resources["SegBtn"],
                    Margin=new Thickness(0,0,6,0)
                };
                btn.Click+=(s,e)=>ChooseSource(id);
                sourceButtons[id]=btn;
                panel.Children.Add(btn);
            }
            ChooseSource(source);
        }
        void ChooseSource(int id){
            source=id;
            foreach(var kv in sourceButtons){
                bool active=kv.Key==id;
                kv.Value.SetResourceReference(Control.BackgroundProperty,active?"Accent":"Paper");
                kv.Value.SetResourceReference(Control.BorderBrushProperty,active?"Accent":"Edge");
                if(active)kv.Value.Foreground=Brushes.White;
                else kv.Value.SetResourceReference(Control.ForegroundProperty,"Ink");
                kv.Value.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
            }
            Part<TextBlock>("SourceHint").Text=ModelDownload.Hint(id)+"。安装时可随时跳过，稍后在「模型管理」续传或导入。";
        }
        internal Wizard(Window window,string initialDest,string rel,bool isPreview){
            win=window;dest=initialDest;release=rel;preview=isPreview;
            Part<DockPanel>("Header").MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)win.DragMove();};
            Part<Button>("Dismiss").Click+=(s,e)=>{if(!busyRunning)win.Close();else if(modelStop!=null)modelStop.Cancel();};
            Part<Button>("BtnCancel").Click+=(s,e)=>{if(!busyRunning)win.Close();};
            win.KeyDown+=(s,e)=>{if(e.Key==Key.Escape&&!busyRunning&&!e.Handled){e.Handled=true;win.Close();}};
            Part<CheckBox>("OptStartup").IsChecked=HasStartupEntry(dest);
            Part<CheckBox>("OptLaunch").Click+=(s,e)=>UpdateDoneButton();
            Part<Button>("BtnInstallVc").Click+=(s,e)=>{InstallRuntime();UpdateEnvBanner();};
            Part<Button>("BtnBrowse").Click+=(s,e)=>BrowseFolder();
            Part<Button>("BtnKillAndContinue").Click+=(s,e)=>KillAndRetry();
            Part<Button>("BtnRetryBusy").Click+=(s,e)=>StartInstall();
            Part<Button>("BtnSkipModel").Click+=(s,e)=>{
                modelSkipped=true;
                if(modelStop!=null)modelStop.Cancel();
            };
            Part<Border>("ModelOpt0").MouseLeftButtonUp+=(s,e)=>{SelectModelCard(0);UpdateUpgradeAndSpace();};
            Part<Border>("ModelOpt1").MouseLeftButtonUp+=(s,e)=>{SelectModelCard(1);UpdateUpgradeAndSpace();};
            Part<Border>("ModelOpt2").MouseLeftButtonUp+=(s,e)=>{SelectModelCard(2);UpdateUpgradeAndSpace();};
            Part<Button>("BtnPrimary").Click+=(s,e)=>{
                if(currentStep==0)StartInstall();
                else if(currentStep==2)FinishAndClose();
            };
            Part<Button>("BtnOpenExt").Click+=(s,e)=>{
                string extDir=Path.Combine(dest,"extension");
                if(Directory.Exists(extDir))try{Process.Start("explorer.exe","\""+extDir+"\"");}catch(Exception){}
            };
            Part<Button>("BtnCopyExt").Click+=(s,e)=>{
                string extDir=Path.Combine(dest,"extension");
                try{
                    Clipboard.SetText(extDir);
                    Part<Button>("BtnCopyExt").Content="已复制 ✓";
                }catch(Exception){}
            };
            UpdateEnvBanner();
            SetStep(0);
        }
        internal void ConfigurePreview(int step,bool dark){
            ApplyPalette(win,dark);
            if(step==0){
                SetStep(0);
            }else if(step==1){
                SetStep(1);
                SetStage(0,"done","未发现运行进程");
                SetStage(1,"done","已完成");
                SetStage(2,"done","已注册快捷方式与通信");
                SetStage(3,"active","正在准备 62%");
                Part<TextBlock>("InstallTitle").Text="正在准备翻译模型…";
                Part<TextBlock>("InstallPercent").Text="62%";
                Part<ProgressBar>("InstallBar").Value=62;
                Part<TextBlock>("InstallDetail").Text="正在下载极速轻量翻译模型（Haidass 2.0 143M）· 94 MB / 153 MB";
                Part<Button>("BtnSkipModel").Visibility=Visibility.Visible;
            }else{
                SetStep(2);
                modelReady=true;
                modelNote="极速轻量翻译模型（Haidass 2.0 143M，仅中英）已就绪。";
                PopulateDone(true,true,false);
            }
        }
        void BrowseFolder(){
            using(var dlg=new System.Windows.Forms.FolderBrowserDialog()){
                dlg.Description="选择译窗安装目录";
                dlg.SelectedPath=Directory.Exists(dest)?dest:Path.GetDirectoryName(dest);
                if(dlg.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
                string chosen=dlg.SelectedPath.TrimEnd('\\');
                string leaf=Path.GetFileName(chosen);
                if(!File.Exists(Path.Combine(chosen,"Yichuang.exe"))&&!string.Equals(leaf,"Yichuang",StringComparison.OrdinalIgnoreCase)){
                    try{
                        if(Directory.Exists(chosen)&&Directory.GetFileSystemEntries(chosen).Length>0)
                            chosen=Path.Combine(chosen,"Yichuang");
                    }catch(Exception){chosen=Path.Combine(chosen,"Yichuang");}
                }
                dest=chosen;
                UpdateUpgradeAndSpace();
            }
        }
        void KillAndRetry(){
            Part<Border>("BusyCard").Visibility=Visibility.Collapsed;
            string root=Path.GetFullPath(dest).TrimEnd('\\')+"\\";
            foreach(var name in new[]{"Yichuang","Yichuang.Speech","llama-server","Yichuang.Haidass"}){
                Process[] list;
                try{list=Process.GetProcessesByName(name);}catch(Exception){continue;}
                foreach(var p in list)using(p){
                    try{
                        string file=p.MainModule==null?null:p.MainModule.FileName;
                        if(file==null||!file.StartsWith(root,StringComparison.OrdinalIgnoreCase))continue;
                        if(!p.HasExited){
                            try{p.CloseMainWindow();}catch(Exception){}
                            if(!p.WaitForExit(2500))try{p.Kill();p.WaitForExit(2000);}catch(Exception){}
                        }
                    }catch(Exception){}
                }
            }
            StartInstall();
        }
        async void StartInstall(){
            if(busyRunning)return;
            if(!HasRuntime()){
                if(!InstallRuntime()){UpdateEnvBanner();return;}
                UpdateEnvBanner();
            }
            bool wantDesktop=Part<CheckBox>("OptDesktop").IsChecked==true;
            bool wantBrowser=Part<CheckBox>("OptBrowser").IsChecked==true;
            bool wantStartup=Part<CheckBox>("OptStartup").IsChecked==true;
            EmbeddedFile chosenModel=SelectedModel();
            int chosenSource=source;

            SetStep(1);
            Part<Border>("BusyCard").Visibility=Visibility.Collapsed;
            Part<ProgressBar>("InstallBar").Value=0;
            Part<TextBlock>("InstallPercent").Text="0%";
            Part<TextBlock>("InstallTitle").Text="正在准备安装…";
            Part<TextBlock>("InstallDetail").Text="正在检查是否有旧版译窗正在运行…";
            for(int i=0;i<4;i++)SetStage(i,"wait","等待中");
            SetStage(0,"active","检查中");

            string root=Path.GetFullPath(dest).TrimEnd('\\')+"\\";
            string busy=RunningInside(root);
            if(busy!=null){
                SetStage(0,"warn","运行中");
                Part<TextBlock>("InstallTitle").Text="需要关闭运行中的程序";
                Part<TextBlock>("InstallDetail").Text="发现 "+busy+" 正在安装目录中运行。";
                Part<TextBlock>("BusyText").Text="进程「"+busy+"」正在使用旧版文件。点击「一键关闭并继续」可安全退出它并继续安装，也可手动从托盘退出后重试。";
                Part<Border>("BusyCard").Visibility=Visibility.Visible;
                Part<Button>("BtnCancel").IsEnabled=true;
                return;
            }
            SetStage(0,"done","未发现冲突");

            busyRunning=true;
            Part<Button>("Dismiss").IsEnabled=false;
            string stage=null;
            try{
                // Stage 1: Extract payload
                SetStage(1,"active","解压中");
                Part<TextBlock>("InstallTitle").Text="正在解压应用与离线组件…";
                stage=dest+".stage-"+Guid.NewGuid().ToString("N");
                string stageRoot=Path.GetFullPath(stage)+Path.DirectorySeparatorChar;
                int lastPct=-1;
                await Task.Run(()=>ExtractPayload(stageRoot,(pct,mod)=>{
                    if(pct==lastPct)return;
                    lastPct=pct;
                    win.Dispatcher.BeginInvoke(new Action(()=>{
                        int overall=(int)(pct*0.60);
                        Part<ProgressBar>("InstallBar").Value=overall;
                        Part<TextBlock>("InstallPercent").Text=overall+"%";
                        Part<TextBlock>("InstallDetail").Text="正在解压："+mod+"（"+pct+"%）";
                    }));
                },CancellationToken.None));
                SetStage(1,"done","已完成");

                // Stage 2: Verify + atomic swap + system integration
                SetStage(2,"active","处理中");
                Part<TextBlock>("InstallTitle").Text="正在校验完整性与写入系统配置…";
                Part<TextBlock>("InstallDetail").Text="校验核心程序、OCR、语音与推理组件…";
                Part<ProgressBar>("InstallBar").Value=65;
                Part<TextBlock>("InstallPercent").Text="65%";
                string actualRelease=await Task.Run(()=>{
                    string rel=VerifyPayload(stageRoot);
                    string checkBusy=RunningInside(root);
                    if(checkBusy!=null)throw new IOException("安装目录中仍有程序运行（"+checkBusy+"），请先退出后重试。");
                    string prev=null;
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dest)));
                    if(Directory.Exists(dest)){
                        prev=dest+".old-"+Guid.NewGuid().ToString("N");
                        Directory.Move(dest,prev);
                    }
                    try{
                        Directory.Move(stage,dest);
                        stage=null;
                        if(prev!=null){
                            string oldModels=Path.Combine(prev,"models"),newModels=Path.Combine(dest,"models");
                            if(Directory.Exists(oldModels)&&!Directory.Exists(newModels))Directory.Move(oldModels,newModels);
                        }
                    }catch{
                        if(prev!=null&&!Directory.Exists(dest)&&Directory.Exists(prev))try{Directory.Move(prev,dest);}catch(Exception){}
                        throw;
                    }
                    if(prev!=null)try{Directory.Delete(prev,true);}catch(Exception){}
                    string exe=Path.Combine(dest,"Yichuang.exe");
                    CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"译窗.lnk"),exe,dest);
                    if(wantDesktop)CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"译窗.lnk"),exe,dest);
                    ConfigureStartup(dest,exe,wantStartup);
                    if(wantBrowser){
                        try{
                            using(var proc=Process.Start(new ProcessStartInfo(exe,"--register-browser"){UseShellExecute=false,CreateNoWindow=true})){
                                if(proc!=null)proc.WaitForExit(5000);
                            }
                        }catch(Exception){}
                    }
                    RegisterUninstall(dest,exe,rel);
                    return rel;
                });
                SetStage(2,"done","已就绪");
                Part<ProgressBar>("InstallBar").Value=72;
                Part<TextBlock>("InstallPercent").Text="72%";

                // Stage 3: Model unpack / download
                modelReady=false;modelSkipped=false;
                if(chosenModel==null){
                    SetStage(3,"done","已跳过");
                    modelNote="未在安装时下载翻译模型，稍后可在「模型管理」下载或导入。";
                }else{
                    string folder=EmbeddedFile.DefaultFolder;
                    string target=Path.Combine(folder,chosenModel.Name);
                    bool already=false;
                    if(File.Exists(target)){
                        SetStage(3,"active","校验已有模型");
                        Part<TextBlock>("InstallDetail").Text="正在校验本机已有模型文件…";
                        already=await Task.Run(()=>chosenModel.Verify(target,CancellationToken.None));
                    }
                    if(already){
                        modelReady=true;
                        SetStage(3,"done","已保留");
                        modelNote=chosenModel.Title+"已存在并通过校验，无需重复安装。";
                    }else{
                        SetStage(3,"active",Offline?"解包中":"下载中");
                        Part<TextBlock>("InstallTitle").Text=Offline?"正在解包离线翻译模型…":"正在下载翻译模型…";
                        Part<Button>("BtnSkipModel").Visibility=Visibility.Visible;
                        Part<Button>("BtnSkipModel").IsEnabled=true;
                        using(modelStop=new CancellationTokenSource()){
                            var ct=modelStop.Token;
                            var statusProg=new Progress<string>(t=>{
                                if(!ct.IsCancellationRequested)Part<TextBlock>("InstallDetail").Text=t;
                            });
                            var pctProg=new Progress<int>(n=>{
                                if(ct.IsCancellationRequested)return;
                                int overall=72+(int)(n*0.28);
                                Part<ProgressBar>("InstallBar").Value=overall;
                                Part<TextBlock>("InstallPercent").Text=overall+"%";
                                SetStage(3,"active",(Offline?"解包 ":"下载 ")+n+"%");
                            });
                            try{
                                if(Offline){
                                    await Task.Run(()=>ExtractModel(folder,chosenModel,ct,pctProg));
                                }else{
                                    await Task.Run(()=>chosenModel.Install(folder,null,statusProg,ct,chosenSource,pctProg));
                                }
                                modelReady=true;
                                AlignFirstLaunchModel(chosenModel);
                                SetStage(3,"done","已就绪");
                                modelNote=chosenModel.Title+"已就绪，无需配置接口即可离线翻译。";
                            }catch(OperationCanceledException){
                                SetStage(3,"warn",modelSkipped?"已跳过":"已取消");
                                modelNote=(modelSkipped?"已跳过":"已取消")+"模型准备，稍后可在译窗「模型管理」继续下载或导入。";
                            }catch(Exception ex){
                                SetStage(3,"warn","稍后重试");
                                modelNote="模型准备未完成（"+ex.Message+"），稍后可在「模型管理」重试。";
                            }finally{
                                Part<Button>("BtnSkipModel").Visibility=Visibility.Collapsed;
                            }
                        }
                        modelStop=null;
                    }
                }
                installedOk=true;
                Part<ProgressBar>("InstallBar").Value=100;
                Part<TextBlock>("InstallPercent").Text="100%";
                Part<Button>("Dismiss").IsEnabled=true;
                PopulateDone(wantDesktop,wantBrowser,wantStartup);
                Part<TextBlock>("DoneHeading").Text="译窗 "+(string.IsNullOrEmpty(actualRelease)?"":"v"+actualRelease+" ")+"已安装完成";
                SetStep(2);
            }catch(Exception e){
                Part<Button>("Dismiss").IsEnabled=true;
                Part<Button>("BtnCancel").IsEnabled=true;
                Part<Button>("BtnSkipModel").Visibility=Visibility.Collapsed;
                new AppDialog(win,"安装未完成",e.Message,"返回").Inform();
                SetStep(0);
            }finally{
                busyRunning=false;
                if(stage!=null&&Directory.Exists(stage))try{Directory.Delete(stage,true);}catch(Exception){}
            }
        }
        static void AlignFirstLaunchModel(EmbeddedFile installed){
            try{
                string modelsJson=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Yichuang","models.json");
                string prefsJson=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Yichuang","settings.json");
                if(File.Exists(modelsJson)||File.Exists(prefsJson))return;
                if(installed==EmbeddedFile.Q4&&EmbeddedFile.Haidass.Find(EmbeddedFile.DefaultFolder)==null){
                    Directory.CreateDirectory(Path.GetDirectoryName(modelsJson));
                    File.WriteAllText(modelsJson,"{\"Active\":\"embedded-q4\"}",new UTF8Encoding(false));
                }
            }catch(Exception){}
        }
        void PopulateDone(bool desktop,bool browser,bool startup){
            var list=Part<StackPanel>("ReadyList");
            list.Children.Clear();
            AddReadyRow(list,"ok","桌面端、划词翻译、本地 OCR（INT8）与中英离线语音已就绪");
            AddReadyRow(list,modelReady?"ok":"warn",modelNote);
            var extras=new List<string>();
            extras.Add("开始菜单快捷方式");
            if(desktop)extras.Add("桌面快捷方式");
            if(browser)extras.Add("浏览器本机通信");
            if(startup)extras.Add("开机自启");
            AddReadyRow(list,"ok","已配置："+string.Join(" · ",extras.ToArray()));
            string extDir=Path.Combine(dest,"extension");
            Part<TextBlock>("ExtPathText").Text=extDir;
            Part<TextBlock>("ExtPathText").ToolTip=extDir;
            Part<TextBlock>("DoneSummary").Text=browser?"已自动启用浏览器本机通信，只需按下方 3 步加载扩展即可网页翻译。":"可在译窗「网页翻译」中开启本机通信，并按下方 3 步加载扩展。";
        }
        void AddReadyRow(StackPanel parent,string kind,string text){
            var row=new DockPanel{Margin=new Thickness(0,3,0,3)};
            var dot=new Border{Width=18,Height=18,CornerRadius=new CornerRadius(9),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,9,0)};
            dot.SetResourceReference(Border.BackgroundProperty,kind=="ok"?"Success":"Warn");
            var glyph=new TextBlock{Text=kind=="ok"?"✓":"!",FontSize=11,FontWeight=FontWeights.Bold,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            dot.Child=glyph;
            DockPanel.SetDock(dot,Dock.Left);
            row.Children.Add(dot);
            var lbl=new TextBlock{Text=text,FontSize=12.5,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
            lbl.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
            row.Children.Add(lbl);
            parent.Children.Add(row);
        }
        void FinishAndClose(){
            if(installedOk&&Part<CheckBox>("OptLaunch").IsChecked==true){
                string exe=Path.Combine(dest,"Yichuang.exe");
                try{if(File.Exists(exe))Process.Start(new ProcessStartInfo(exe){WorkingDirectory=dest});}catch(Exception){}
            }
            ExitCode=0;
            win.Close();
        }
    }
    static void CreateShortcut(string linkPath,string targetExe,string workDir){
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link=shell.CreateShortcut(linkPath);
        link.TargetPath=targetExe;link.WorkingDirectory=workDir;link.Save();
    }
    static void ConfigureStartup(string dest,string exe,bool enabled){
        using(var key=Registry.CurrentUser.CreateSubKey(RunKey)){
            if(key==null)return;
            if(enabled){
                key.SetValue(RunValue,"\""+exe+"\"");
            }else{
                string existing=key.GetValue(RunValue) as string;
                string root=Path.GetFullPath(dest).TrimEnd('\\')+"\\";
                if(existing!=null&&existing.IndexOf(root,StringComparison.OrdinalIgnoreCase)>=0)
                    key.DeleteValue(RunValue,false);
            }
        }
    }
    static string VerifyPayload(string root){
        string exe=Path.Combine(root,"Yichuang.exe");
        if(!File.Exists(exe)||!File.Exists(Path.Combine(root,"extension","manifest.json")))throw new InvalidDataException("安装包不完整");
        var release=FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).ProductVersion;
        var manifest=File.ReadAllText(Path.Combine(root,"extension","manifest.json"));
        if(FileVersionInfo.GetVersionInfo(exe).ProductVersion!=release||
           !Regex.IsMatch(manifest,"\\\"version\\\"\\s*:\\s*\\\""+Regex.Escape(release)+"\\\""))
            throw new InvalidDataException("安装程序、桌面端与扩展版本不一致。");
        foreach(var name in new[]{"onnxruntime.dll","onnxruntime_providers_shared.dll","PP-OCRv6_det_small.onnx","PP-OCRv6_rec_small.onnx","korean_PP-OCRv5_rec_mobile.onnx","eslav_PP-OCRv5_rec_mobile.onnx"}){
            var file=new FileInfo(Path.Combine(root,"ocr",name));
            if(!file.Exists||file.Length==0)throw new InvalidDataException("内置 OCR 组件不完整："+name);
        }
        foreach(var name in new[]{"Yichuang.Speech.exe","NAudio.Core.dll","NAudio.Wasapi.dll","sherpa-onnx.dll","sherpa-onnx-c-api.dll","onnxruntime.dll","model.int8.onnx","tokens.txt","silero_vad.onnx","rnnoise.dll","RNNoise-LICENSE.txt"}){
            var file=new FileInfo(Path.Combine(root,"voice",name));
            if(!file.Exists||file.Length==0||name=="model.int8.onnx"&&file.Length!=81828675)throw new InvalidDataException("内置语音组件不完整："+name);
        }
        foreach(var name in new[]{"llama-server.exe","llama-server-impl.dll","llama.dll","ggml.dll","ggml-cpu-x64.dll"}){
            if(!File.Exists(Path.Combine(root,"runtime","cpu",name)))throw new InvalidDataException("缺少内置推理组件："+name);
        }
        if(!File.Exists(Path.Combine(root,"runtime","vulkan","ggml-vulkan.dll")))throw new InvalidDataException("缺少 GPU 运行库");
        if(!File.Exists(Path.Combine(root,"runtime","haidass","Yichuang.Haidass.exe")))throw new InvalidDataException("缺少内置极速翻译组件");
        return release;
    }
    static string RunningInside(string root){
        foreach(var name in new[]{"Yichuang","Yichuang.Speech","llama-server","Yichuang.Haidass"}){
            Process[] list;
            try{list=Process.GetProcessesByName(name);}catch(Exception){continue;}
            foreach(var p in list)using(p){
                try{
                    string file=p.MainModule==null?null:p.MainModule.FileName;
                    if(file!=null&&file.StartsWith(root,StringComparison.OrdinalIgnoreCase))return name;
                }catch(Exception){}
            }
        }
        return null;
    }
    static void RegisterUninstall(string dest,string exe,string version){
        string script=Path.Combine(dest,"uninstall.ps1");
        string escapedDest=dest.Replace("'","''");
        string shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"译窗.lnk").Replace("'","''");
        string desktop=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"译窗.lnk").Replace("'","''");
        string body="$ErrorActionPreference='SilentlyContinue'\r\n"+
            "$dir='"+escapedDest+"'\r\n"+
            "$root=([IO.Path]::GetFullPath($dir)).TrimEnd('\\')+'\\'\r\n"+
            "foreach($n in 'Yichuang','Yichuang.Speech','llama-server','Yichuang.Haidass'){\r\n"+
            "  foreach($p in Get-Process -Name $n -ErrorAction SilentlyContinue){\r\n"+
            "    try{if($p.MainModule.FileName.StartsWith($root,[StringComparison]::OrdinalIgnoreCase)){$p.CloseMainWindow()|Out-Null;if(!$p.WaitForExit(3000)){$p.Kill()}}}catch{}\r\n"+
            "  }\r\n"+
            "}\r\n"+
            "foreach($v in 'Google\\Chrome','Microsoft\\Edge'){\r\n"+
            "  Remove-Item -Path ('HKCU:\\SOFTWARE\\'+$v+'\\NativeMessagingHosts\\"+NativeHost+"') -Force -ErrorAction SilentlyContinue\r\n"+
            "}\r\n"+
            "Remove-ItemProperty -Path 'HKCU:\\"+RunKey+"' -Name '"+RunValue+"' -ErrorAction SilentlyContinue\r\n"+
            "$native=Join-Path $env:LOCALAPPDATA 'Yichuang\\native.json'\r\n"+
            "if(Test-Path -LiteralPath $native){Remove-Item -LiteralPath $native -Force -ErrorAction SilentlyContinue}\r\n"+
            "if(Test-Path -LiteralPath '"+shortcut+"'){Remove-Item -LiteralPath '"+shortcut+"' -Force -ErrorAction SilentlyContinue}\r\n"+
            "if(Test-Path -LiteralPath '"+desktop+"'){Remove-Item -LiteralPath '"+desktop+"' -Force -ErrorAction SilentlyContinue}\r\n"+
            "Remove-Item -Path 'HKCU:\\"+UninstallKey+"' -Force -ErrorAction SilentlyContinue\r\n"+
            "Start-Process -FilePath cmd.exe -ArgumentList ('/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"'+$dir+'\"') -WindowStyle Hidden\r\n";
        File.WriteAllText(script,body,new UTF8Encoding(false));
        using(var key=Registry.CurrentUser.CreateSubKey(UninstallKey)){
            key.SetValue("DisplayName","译窗");
            key.SetValue("DisplayVersion",version??"");
            key.SetValue("Publisher","Yichuang");
            key.SetValue("InstallLocation",dest);
            key.SetValue("DisplayIcon",exe);
            key.SetValue("NoModify",1,RegistryValueKind.DWord);
            key.SetValue("NoRepair",1,RegistryValueKind.DWord);
            key.SetValue("UninstallString","powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \""+script+"\"");
        }
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct WINTRUST_FILE_INFO {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct WINTRUST_DATA {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public string pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll",ExactSpelling=true,SetLastError=true,CharSet=CharSet.Unicode)]
    static extern int WinVerifyTrust(IntPtr hwnd,ref Guid pgActionID,ref WINTRUST_DATA pWVTData);
    static bool HasMicrosoftSignature(string path){
        IntPtr filePtr=IntPtr.Zero;
        try{
            var cert=X509Certificate.CreateFromSignedFile(path);
            if(cert==null||cert.Subject==null||cert.Subject.IndexOf("CN=Microsoft Corporation",StringComparison.OrdinalIgnoreCase)<0)return false;
            var fileInfo=new WINTRUST_FILE_INFO{cbStruct=(uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)),pcwszFilePath=path};
            filePtr=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
            Marshal.StructureToPtr(fileInfo,filePtr,false);
            var data=new WINTRUST_DATA{
                cbStruct=(uint)Marshal.SizeOf(typeof(WINTRUST_DATA)),
                dwUIChoice=2,
                fdwRevocationChecks=0,
                dwUnionChoice=1,
                pFile=filePtr,
                dwStateAction=0
            };
            var action=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            return WinVerifyTrust(IntPtr.Zero,ref action,ref data)==0;
        }catch(Exception){return false;}
        finally{if(filePtr!=IntPtr.Zero){Marshal.DestroyStructure(filePtr,typeof(WINTRUST_FILE_INFO));Marshal.FreeHGlobal(filePtr);}}
    }
    static bool InstallRuntime(){
        var vc=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"VC_redist.x64.exe");
        if(File.Exists(vc)){
            bool trusted=false;
            using(var stream=File.OpenRead(vc))using(var sha=SHA256.Create()){
                trusted=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")=="7ACA0477C32519E54D888102ECF02495C8C05F83D61858A73BF75958DDC29835";
            }
            if(!trusted)trusted=HasMicrosoftSignature(vc);
            if(trusted){
                var ask=new AppDialog(null,"安装微软运行库","此电脑缺少或版本过低的 Visual C++ x64 运行库。已找到并校验同目录的微软安装包，安装完成后将继续安装译窗。","打开微软安装程序");
                if(ask.Show()!=DialogChoice.Primary)return false;
                try{
                    using(var child=Process.Start(new ProcessStartInfo(vc){UseShellExecute=true})){
                        if(child!=null)child.WaitForExit();
                    }
                }catch(System.ComponentModel.Win32Exception){return false;}
                if(HasRuntime())return true;
                new AppDialog(null,"运行库未就绪","请完成微软运行库安装，如需重启请先重启电脑，然后重新打开译窗安装包。","知道了").Inform();return false;
            }
        }
        var prereq=new AppDialog(null,"需要 Visual C++ x64 运行库","此电脑缺少或版本过低的本地推理运行库。请先运行微软安装程序，完成后重新打开本安装包。离线电脑可从其他电脑拷贝 VC_redist.x64.exe。","前往微软下载");
        if(prereq.Show()==DialogChoice.Primary)Process.Start(new ProcessStartInfo("https://aka.ms/vc14/vc_redist.x64.exe"){UseShellExecute=true});return false;
    }
    static bool HasRuntime(){
        foreach(var name in new[]{"msvcp140.dll","vcruntime140.dll","vcruntime140_1.dll"}){
            string path=Path.Combine(Environment.SystemDirectory,name);
            if(!File.Exists(path))return false;
            try{
                var v=FileVersionInfo.GetVersionInfo(path);
                if(v.FileMajorPart<14||(v.FileMajorPart==14&&v.FileMinorPart<38))return false;
            }catch(Exception){return false;}
        }
        return true;
    }
    static long FindModelOffset(FileStream input,long expectedSize){
        if(input.Length<expectedSize)return -1;
        int tailLen=(int)Math.Min(input.Length,1024*1024);
        byte[] tail=new byte[tailLen];
        input.Seek(input.Length-tailLen,SeekOrigin.Begin);
        int read=0;
        while(read<tailLen){
            int n=input.Read(tail,read,tailLen-read);
            if(n<=0)break;
            read+=n;
        }
        for(int i=read-24;i>=0;i--){
            bool match=true;
            for(int j=0;j<FooterMagic.Length;j++)if(tail[i+j]!=FooterMagic[j]){match=false;break;}
            if(!match)continue;
            long offset=BitConverter.ToInt64(tail,i+8);
            long size=BitConverter.ToInt64(tail,i+16);
            if(size==expectedSize&&offset>0&&offset+size<=input.Length-24)return offset;
        }
        return input.Length>expectedSize?input.Length-expectedSize:-1;
    }
    static void ExtractModel(string folder,EmbeddedFile model,CancellationToken ct,IProgress<int> percent){
        Directory.CreateDirectory(folder);
        try{
            var drive=new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder)));
            if(drive.IsReady&&drive.AvailableFreeSpace<model.Size+64L*1024*1024)throw new IOException("目标磁盘可用空间不足，需要至少 300 MB。");
        }catch(ArgumentException){}catch(IOException){throw;}catch(Exception){}
        string target=Path.Combine(folder,model.Name),temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var input=File.OpenRead(Assembly.GetExecutingAssembly().Location)){
                long offset=FindModelOffset(input,model.Size);
                if(offset<0)throw new InvalidDataException("离线安装包已损坏或不完整。");
                input.Seek(offset,SeekOrigin.Begin);
                using(var output=File.Create(temp))using(var sha=SHA256.Create()){
                    var buf=new byte[1024*1024];long left=model.Size;long done=0;int last=-1;
                    while(left>0){
                        ct.ThrowIfCancellationRequested();
                        int n=input.Read(buf,0,(int)Math.Min(buf.Length,left));
                        if(n<=0)throw new InvalidDataException("离线安装包已损坏或不完整。");
                        output.Write(buf,0,n);
                        sha.TransformBlock(buf,0,n,null,0);
                        left-=n;done+=n;
                        int pct=(int)(done*100/model.Size);
                        if(percent!=null&&pct!=last){last=pct;percent.Report(pct);}
                    }
                    sha.TransformFinalBlock(buf,0,0);
                    string digest=BitConverter.ToString(sha.Hash).Replace("-","");
                    if(!digest.Equals(model.Hash,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("模型校验失败，离线安装包可能已损坏。");
                }
            }
            ModelDownload.Publish(temp,target,ct);
        }finally{if(File.Exists(temp))try{File.Delete(temp);}catch(Exception){}}
    }
}
