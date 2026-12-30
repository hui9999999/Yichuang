using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NAudio.Wave;
using Forms=System.Windows.Forms;
namespace Yichuang {
// One player for both text panes and the voice preview. Cancellation goes
// through synthesis and WASAPI, so switching panes never mixes the two voices.
internal sealed class ReadEngine {
    internal static readonly string[] Voices={"","Yuewen","Junhao","Xiaoyu","Zhiming","Ava","Adam","Bella","Saki","Mei","Soyo"};
    internal static readonly string[] Labels={"自动匹配语言","中文女声 · Yuewen","中文男声 · Junhao","中文女声 · Xiaoyu","中文男声 · Zhiming","英语女声 · Ava","英语男声 · Adam","英语女声 · Bella","日语女声 · Saki","日语女声 · Mei","日语女声 · Soyo"};
    internal static string PickVoice(string text,string language,int choice){
        if(choice>0&&choice<Voices.Length)return Voices[choice];
        if(language=="日语"||Regex.IsMatch(text,@"[\u3040-\u30ff]"))return "Saki";
        if(Regex.IsMatch(text,@"[\u0400-\u04ff]"))return "Bella";
        if(Regex.IsMatch(text,@"[\uac00-\ud7af]"))return "Ava";
        return Regex.IsMatch(text,@"[\u3400-\u9fff]")?"Yuewen":"Ava";
    }
    internal Action<byte[],CancellationToken> Output=Play;
    readonly object gate=new object();
    internal sealed class Line {
        internal ReadPack Pack;internal string Folder,Text,Voice,Lang;internal float Speed;internal int Volume=100,Pause;
    }
    volatile MossNano moss;
    volatile Supertonic super;
    internal bool Loaded {get{return moss!=null||super!=null;}}
    internal bool Has(ReadPack p){return p==ReadPack.Super?super!=null:moss!=null;}
    internal void Release(){lock(gate){if(super!=null){super.Dispose();super=null;}if(moss!=null){moss.Dispose();moss=null;}}}
    internal void Warm(string path,CancellationToken ct){
        lock(gate){ct.ThrowIfCancellationRequested();if(!Loaded)super=new Supertonic(path,ct);}
    }
    sealed class Clip {internal byte[] Data;internal int Pause;}
    IEnumerable<Clip> Render(IEnumerable<Line> lines,Action<Line> loading,CancellationToken ct){
        foreach(var line in lines){
            ct.ThrowIfCancellationRequested();
            loading(line);
            if(!Has(line.Pack)){
                Release();ct.ThrowIfCancellationRequested();
                if(line.Pack==ReadPack.Super)super=new Supertonic(line.Folder,ct);
                else moss=new MossNano(line.Folder,ct);
            }
            // More aggressive native compression can drop the final word.
            // Keep the duration predictor near normal and stretch the remainder.
            float native=line.Pack==ReadPack.Super?Math.Max(.9f,Math.Min(1.1f,line.Speed)):1f;
            var audio=line.Pack==ReadPack.Super?super.Generate(line.Text,line.Lang,line.Voice,native,ct):moss.Generate(line.Text,line.Voice,ct);
            bool first=true;
            foreach(var wav in audio){
                yield return new Clip{Data=ReadTempo.Process(wav,line.Speed/native,line.Volume,ct),Pause=first?line.Pause:0};
                first=false;
            }
        }
    }
    internal void Read(IEnumerable<Line> lines,Action<Line> loading,Action started,CancellationToken ct){
        lock(gate){
            ct.ThrowIfCancellationRequested();
            using(var stop=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                Task playing=null;var gap=new System.Diagnostics.Stopwatch();
                try{
                    foreach(var wav in Render(lines,loading,stop.Token)){
                        if(playing!=null){
                            playing.GetAwaiter().GetResult();
                            int remaining=wav.Pause-(int)gap.ElapsedMilliseconds;
                            if(remaining>0)stop.Token.WaitHandle.WaitOne(remaining);
                        }
                        else started();
                        stop.Token.ThrowIfCancellationRequested();
                        playing=Task.Run(()=>{Output(wav.Data,stop.Token);gap.Restart();},stop.Token);
                    }
                    if(playing==null)throw new IOException("请选择包含文字或数字的内容。");
                    playing.GetAwaiter().GetResult();
                }finally{
                    stop.Cancel();if(playing!=null&&!playing.IsCompleted)try{playing.Wait();}catch(AggregateException){}
                }
            }
        }
    }
    internal static void Play(byte[] wav,CancellationToken ct){
        using(var data=new MemoryStream(wav,false))using(var input=new WaveFileReader(data))
        using(var device=new WasapiOut(NAudio.CoreAudioApi.AudioClientShareMode.Shared,80))
        using(var stopped=new ManualResetEventSlim(false)){
            Exception error=null;
            device.PlaybackStopped+=(s,e)=>{error=e.Exception;stopped.Set();};
            device.Init(input);ct.ThrowIfCancellationRequested();device.Play();
            if(WaitHandle.WaitAny(new[]{stopped.WaitHandle,ct.WaitHandle})==1){
                device.Stop();stopped.Wait(1000);ct.ThrowIfCancellationRequested();
            }
            if(error!=null)throw new IOException("音频播放失败，请检查输出设备。",error);
        }
    }
}
public partial class Desktop {
    readonly ReadEngine readerAudio=new ReadEngine();
    readonly DispatcherTimer readTimer=new DispatcherTimer();
    readonly int[] readMinutes={0,1,5,10,30,-1};
    string readFolder=ReadPack.Moss.Folder,superFolder=ReadPack.Super.Folder;
    bool readReady,readUnloading,superTerms;
    readonly HashSet<ReadPack> readRepair=new HashSet<ReadPack>();
    CancellationTokenSource readRequest,readInstall,readWarm;
    Button readButton;
    ReadPack managed=ReadPack.Super;
    ReadPack playingPack;
    string FolderFor(ReadPack pack){return pack==ReadPack.Super?superFolder:readFolder;}
    int Pick(string name){return Math.Max(0,Get<ComboBox>(name).SelectedIndex);}
    void Choice(string name,string[] choices,int index,Action<int> changed){
        var box=Get<ComboBox>(name);box.ItemsSource=choices;PrepareMenu(box);
        box.SelectedIndex=index>=0&&index<choices.Length?index:0;
        box.SelectionChanged+=(o,e)=>{if(box.SelectedIndex>=0){StopReading();changed(box.SelectedIndex);}};
    }
    void Manage(ReadPack pack){
        if(pack==managed)return;
        if(readButton==Btn("ReadPreview"))StopReading();managed=pack;Label("ReadMessage","");ReadControls();
    }
    void ShowTerms(){
        var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"voice","Supertonic-OpenRAIL-M.txt");
        if(!File.Exists(path)){Status("缺少语音模型许可文件，请使用完整安装包。",false);return;}
        try{OpenFile(path);}catch(Exception ex){Error(ex);}
    }
    bool AcceptTerms(Window host=null){
        if(superTerms)return true;
        for(;;){
            var d=Prompt(host??w,"使用 Supertonic 3","本地朗读的声音由 AI 生成。使用须遵守 OpenRAIL-M 许可和附录 A 的全部用途限制，包括禁止未经同意冒充他人、用于医疗建议或有害用途。对外使用时须明确说明声音由 AI 生成。","同意并继续").Alternative("查看完整许可").Show();
            if(d==DialogChoice.Cancel)return false;
            if(d==DialogChoice.Secondary){ShowTerms();continue;}
            superTerms=SavePreference(p=>p.SuperTerms=true);return superTerms;
        }
    }
    void SetupReadAloud(Preferences p){
        superTerms=p.SuperTerms;
        Choice("ReadMode",new[]{"智能选择（推荐）","默认用 Supertonic 3","默认用 MOSS-TTS Nano"},p.ReadMode,i=>{
            SavePreference(v=>v.ReadMode=i);CancelWarm();ReadControls();
            if(i==2&&readerAudio.Has(ReadPack.Super))ReleaseReader();else if(i!=2)WarmReader();
        });
        Choice("ReadLang",Supertonic.Languages,p.ReadLang,i=>SavePreference(v=>v.ReadLang=i));
        voiceBook=VoiceBook.Load(p);
        Choice("ReadIdle",new[]{"朗读后立即释放","1 分钟","5 分钟","10 分钟","30 分钟","保持加载"},p.ReadIdle,i=>{
            SavePreference(v=>v.ReadIdle=i);if(i==0)CancelWarm();ScheduleRelease();ReadControls();});
        Choice("ReadServer",new[]{"自动选择（推荐）","HF-Mirror","Hugging Face"},p.ReadServer,i=>SavePreference(v=>v.ReadServer=i));
        var warm=Get<CheckBox>("SuperWarm");warm.IsChecked=p.SuperWarm;
        warm.Click+=(s,e)=>{bool yes=warm.IsChecked==true;SavePreference(v=>v.SuperWarm=yes);if(yes)WarmReader();else CancelWarm();};
        Get<RadioButton>("ManageSuper").Checked+=(s,e)=>Manage(ReadPack.Super);
        Get<RadioButton>("ManageMoss").Checked+=(s,e)=>Manage(ReadPack.Moss);
        On("ReadTerms",ShowTerms);
        readTimer.Tick+=(s,e)=>ReleaseReader();
        var tab=Get<RadioButton>("ReadModels");
        RoutedEventHandler change=(s,e)=>{
            bool read=tab.IsChecked==true;if(!read&&readButton==Btn("ReadPreview"))StopReading();
            Get<StackPanel>("TranslateModels").Visibility=Btn("AddModel").Visibility=read?Visibility.Collapsed:Visibility.Visible;
            var section=Get<StackPanel>("ReadSettings");section.Visibility=read?Visibility.Visible:Visibility.Collapsed;
            Get<ScrollViewer>("Page6").ScrollToTop();if(read){ReadControls();Reveal(section);}
        };
        tab.Checked+=change;Get<RadioButton>("LanguageModels").Checked+=change;
        On("ReadInstall",()=>{if(readInstall!=null)readInstall.Cancel();else InstallReader(null);});
        On("ReadImport",()=>{
            using(var folder=new Forms.FolderBrowserDialog{Description=managed==ReadPack.Super?"选择包含 onnx 与 voice_styles 子目录或平铺模型文件的 Supertonic 3 目录。":"选择包含 MOSS-TTS-Nano-100M-ONNX 和 MOSS-Audio-Tokenizer-Nano-ONNX 的目录，也支持把两个模型的文件放在同一目录。"}){
                if(folder.ShowDialog()==Forms.DialogResult.OK)InstallReader(folder.SelectedPath);
            }
        });
        On("ReadDelete",()=>{
            if(!ConfirmDialog("删除朗读模型？","会删除本机 "+managed.Name+" 的模型文件和未完成的下载，不影响翻译模型、语音识别或个人设置。","删除模型",w,true))return;
            try{managed.Remove(FolderFor(managed));readRepair.Remove(managed);Label("ReadMessage","");}
            catch(Exception ex){ReadNote("删除失败："+ex.Message);Error(ex);}
            finally{ReadControls();}
        });
        On("ReadFolder",()=>{string dir=FolderFor(managed);Directory.CreateDirectory(dir);OpenFile(dir);});
        On("ReadUnload",ReleaseReader);
        On("ReadPreview",()=>{
            if(managed==ReadPack.Super){
                int lang=Pick("ReadLang");
                ReadAloud(Btn("ReadPreview"),Supertonic.Examples[lang],Supertonic.Languages[lang==0?1:lang]);return;
            }
            string name=ReadEngine.Voices[voiceBook.Default.Moss];string sample=name=="Saki"||name=="Mei"||name=="Soyo"?"こんにちは。今日はいい天気ですね。":name=="Ava"||name=="Adam"||name=="Bella"?"Hello, this is a local voice preview.":"你好，欢迎使用译窗。这是一段本地朗读示例。";
            ReadAloud(Btn("ReadPreview"),sample,null);
        });
        SetupVoicePanel();
        WireReadButton("ListenSource",source);WireReadButton("ListenOutput",output);
        foreach(var tabName in new[]{"Nav0","Nav6"})Get<RadioButton>(tabName).Unchecked+=(s,e)=>{if(!automaticSentence)StopReading();};
        w.IsVisibleChanged+=(s,e)=>{if(!w.IsVisible&&!automaticSentence)StopReading();};
        ReadControls();
    }
    void WireReadButton(string id,TextBox box){
        var b=Btn(id);
        Action refresh=()=>b.IsEnabled=!string.IsNullOrWhiteSpace(box.Text);
        box.TextChanged+=(s,e)=>{if(readButton==b)StopReading();if(VoiceFlyoutOpen&&voiceFlyout.PlacementTarget==b)voiceFlyout.IsOpen=false;refresh();};refresh();
        b.IsVisibleChanged+=(s,e)=>{if(!b.IsVisible&&VoiceFlyoutOpen&&voiceFlyout.PlacementTarget==b)voiceFlyout.IsOpen=false;};
        On(id,()=>ReadAloud(b,box.SelectionLength>0?box.SelectedText:box.Text,box==output?Target:null));
        Action panel=()=>QuickVoice(b,box,box==output?Target:null);
        b.PreviewMouseRightButtonUp+=(s,e)=>{e.Handled=true;panel();};
        On(id+"Options",panel);
    }
    void OpenReadPage(ReadPack pack){if(!w.IsVisible)Show();Page(6);Get<RadioButton>("ReadModels").IsChecked=true;if(readInstall==null)Get<RadioButton>(pack==ReadPack.Super?"ManageSuper":"ManageMoss").IsChecked=true;}
    void ReadControls(){
        bool transfer=readInstall!=null,isSuper=managed==ReadPack.Super,repair=readRepair.Contains(managed);
        string folder=FolderFor(managed);readReady=!transfer&&managed.Installed(folder);
        bool partial=!readReady&&managed.HasFiles(folder);
        bool active=readRequest!=null,loaded=readerAudio.Has(managed),free=!readUnloading&&!active&&!transfer&&readWarm==null;
        foreach(string id in new[]{"ManageSuper","ManageMoss"})Get<RadioButton>(id).IsEnabled=!transfer;
        Get<CheckBox>("SuperWarm").IsEnabled=Pick("ReadMode")!=2&&Pick("ReadIdle")!=0;
        Label("ReadLive",readUnloading?"正在释放":readWarm!=null?"正在加载 Supertonic":readerAudio.Has(ReadPack.Super)?"Supertonic 已加载":readerAudio.Loaded?"MOSS 已加载":"未占用模型内存");
        Label("ReadPolicy",Pick("ReadMode")==0?UseMossFallback()?"Supertonic 暂不可用，当前使用 MOSS。安装或修复后自动优先使用 Supertonic。":"外语优先使用 Supertonic，中文按需加载 MOSS。切换时释放上一个模型。":Pick("ReadMode")==1?"默认朗读外语；中文可在偏好设置中单独指定 MOSS。":"按需加载 MOSS，不预加载 Supertonic。单独指定的语言优先。");
        Label("ReadDetail",isSuper?"31 种外语 · 约 401 MB · AI 合成语音，仅在本机处理":"中文和多语种 · 约 717 MB · 按需加载，自动拦截异常长的合成结果");
        Get<WrapPanel>("SuperOptions").Visibility=isSuper?Visibility.Visible:Visibility.Collapsed;
        RefreshVoiceButtons();
        Label("ReadStatus",transfer?"正在安装":repair?"需要修复":active&&playingPack==managed?"朗读中":loaded?"已加载":readReady?"已安装":partial?"未安装完整":"未安装");
        var install=Btn("ReadInstall");install.Content=transfer?"取消安装":repair?"修复模型":partial?"继续下载":"下载模型";
        install.Visibility=Get<WrapPanel>("ReadServers").Visibility=!readReady||repair?Visibility.Visible:Visibility.Collapsed;
        install.IsEnabled=transfer||free&&!loaded;
        Btn("ReadImport").Visibility=install.Visibility;Btn("ReadImport").IsEnabled=free&&!loaded;Get<ComboBox>("ReadServer").IsEnabled=!transfer;
        Btn("ReadDelete").Visibility=(readReady||partial)&&!transfer?Visibility.Visible:Visibility.Collapsed;
        Btn("ReadDelete").IsEnabled=free&&!loaded;Btn("ReadDelete").ToolTip=loaded?"请先释放朗读内存":"仅删除朗读模型";
        Btn("ReadUnload").IsEnabled=free&&readerAudio.Loaded;Btn("ReadPreview").IsEnabled=readReady&&!readUnloading&&!repair;
        Get<ProgressBar>("ReadMeter").Visibility=transfer?Visibility.Visible:Visibility.Collapsed;
        foreach(string id in new[]{"ListenSource","ListenOutput","ReadPreview"}){
            var b=Btn(id);bool current=b==readButton;
            if(id=="ReadPreview"){b.Content=current?"停止":"试听";b.Tag=current?"\uE71A":"\uE768";}
            else{
                string label=id=="ListenSource"?"原文":"译文";
                b.ToolTip=current?"停止朗读"+label:"朗读"+label+" · 有选区时仅读选中内容 · 右键调整声音";
                System.Windows.Automation.AutomationProperties.SetName(b,(current?"停止朗读":"朗读")+label);
                b.Content=current?"\uE71A":"\uE767";
                if(current){b.SetResourceReference(Control.ForegroundProperty,"Accent");b.SetResourceReference(Control.BackgroundProperty,"Selected");}
                else {b.ClearValue(Control.ForegroundProperty);b.ClearValue(Control.BackgroundProperty);}
            }
        }
        Get<TextBlock>("ReadMessage").Visibility=string.IsNullOrWhiteSpace(Get<TextBlock>("ReadMessage").Text)?Visibility.Collapsed:Visibility.Visible;
    }
    void ReadNote(string message){Label("ReadMessage",message);Get<TextBlock>("ReadMessage").Visibility=Visibility.Visible;}
    async void InstallReader(string import){
        if(readInstall!=null||readRequest!=null||readerAudio.Has(managed)||readUnloading||readWarm!=null)return;
        var pack=managed;if(pack==ReadPack.Super&&!AcceptTerms())return;
        string folder=FolderFor(pack);
        var job=readInstall=new CancellationTokenSource();int sourceIndex=Get<ComboBox>("ReadServer").SelectedIndex;
        int server=sourceIndex==0?ModelDownload.Auto:sourceIndex+1;
        Get<ProgressBar>("ReadMeter").Value=0;ReadControls();
        try{
            await Task.Run(()=>pack.Install(folder,import,server,(n,s)=>w.Dispatcher.BeginInvoke(new Action(()=>{
                if(readInstall==job&&!quitting){ReadNote(s);Get<ProgressBar>("ReadMeter").Value=100.0*n/pack.Total;}
            })),job.Token));
            readRepair.Remove(pack);Label("ReadMessage","安装完成，可以试听或在文本翻译页点击喇叭朗读。");
        }catch(OperationCanceledException){Label("ReadMessage","已取消，已下载的部分会保留。");}
        catch(Exception ex){Label("ReadMessage",ex.Message);}
        finally{readInstall=null;job.Dispose();if(!quitting){ReadControls();if(pack==ReadPack.Super&&readReady&&!readRepair.Contains(pack))WarmReader();}}
    }
    void CancelWarm(){if(readWarm!=null)readWarm.Cancel();}
    async void WarmReader(){
        if(quitting||readWarm!=null||readRequest!=null||readInstall!=null||readUnloading||readerAudio.Loaded||Pick("ReadMode")==2||Pick("ReadIdle")==0||Get<CheckBox>("SuperWarm").IsChecked!=true||!ReadPack.Super.Installed(superFolder)||readRepair.Contains(ReadPack.Super))return;
        var warm=readWarm=new CancellationTokenSource();ReadControls();
        try{await Task.Run(()=>readerAudio.Warm(superFolder,warm.Token),warm.Token);}
        catch(OperationCanceledException){}
        catch(Exception ex){if(!quitting){if(ex is InvalidDataException)readRepair.Add(ReadPack.Super);if(managed==ReadPack.Super)ReadNote("预加载失败："+ex.Message);}}
        finally{readWarm=null;warm.Dispose();if(!quitting){ReadControls();ScheduleRelease();}}
    }
    void StopReading(){if(readRequest!=null)readRequest.Cancel();}
    void CloseReadAloud(){readTimer.Stop();CancelWarm();StopReading();if(readInstall!=null)readInstall.Cancel();}
    void ScheduleRelease(){
        readTimer.Stop();if(readRequest!=null||!readerAudio.Loaded||quitting)return;
        int minutes=readMinutes[Get<ComboBox>("ReadIdle").SelectedIndex];
        if(minutes==0)ReleaseReader();else if(minutes>0){readTimer.Interval=TimeSpan.FromMinutes(minutes);readTimer.Start();}
    }
    async void ReleaseReader(){
        readTimer.Stop();if(readRequest!=null||readUnloading||!readerAudio.Loaded)return;
        readUnloading=true;ReadControls();
        try{await Task.Run(()=>readerAudio.Release());Label("ReadMessage","已释放朗读内存，下次使用自动加载。");}
        catch(Exception ex){Label("ReadMessage",ex.Message);}
        finally{readUnloading=false;if(!quitting)ReadControls();}
    }
    bool UseMossFallback(){
        return (!ReadPack.Super.Installed(superFolder)||readRepair.Contains(ReadPack.Super))&&ReadPack.Moss.Installed(readFolder)&&!readRepair.Contains(ReadPack.Moss);
    }
    Button webReadButton;
    async Task ReadWebInput(string session,string text,string language){
        if(text.Length==0){
            if(webReadButton!=null&&readButton==webReadButton&&(string)webReadButton.Tag==session)StopReading();
            return;
        }
        var lines=Plan(text,language,false).ToArray();
        if(quitting||readInstall!=null||readUnloading||lines.Length==0||lines.Any(x=>!x.Pack.Installed(FolderFor(x.Pack))||readRepair.Contains(x.Pack)||x.Pack==ReadPack.Super&&(!superTerms||x.Lang=="zh")))
            throw new IOException("请在桌面端「模型管理 → 语音朗读」安装并配置对应语言的模型。");
        var b=webReadButton=new Button{Tag=session};
        try{await PlaySequence(b,lines);if(b.ToolTip!=null)throw new IOException(b.ToolTip.ToString());}
        finally{if(webReadButton==b)webReadButton=null;}
    }
    void ReadAloud(Button b,string text,string language){
        if(readButton==b){StopReading();return;}
        PlayLines(b,Plan(text,language,b==Btn("ReadPreview")).ToArray());
    }
    async void PlayLines(Button b,ReadEngine.Line[] lines){
        try{await PlaySequence(b,lines);}
        catch(Exception ex){Error(ex);}
    }
    async Task PlaySequence(Button b,ReadEngine.Line[] lines){
        if(readButton==b&&b!=Btn("StopVoiceLine")){StopReading();return;}
        if(readUnloading){VoiceMessage(b,"正在释放朗读内存，请稍后重试。",false);return;}
        if(readInstall!=null){OpenReadPage(managed);return;}
        if(lines.Length==0){VoiceMessage(b,"请选择包含文字或数字的内容。",false);return;}
        if(lines.Any(x=>x.Pack==ReadPack.Super&&x.Lang=="zh")){
            VoiceMessage(b,"中文请选 MOSS，或将默认引擎改为智能选择。",false);return;
        }
        var owner=Window.GetWindow(b)??w;
        foreach(var pack in lines.Select(x=>x.Pack).Distinct()){
            bool repair=readRepair.Contains(pack);
            if(!pack.Installed(FolderFor(pack))||repair){
                var prompt=Prompt(owner,repair?"修复本地朗读模型？":"使用 "+pack.Name+" 朗读？",pack.Name+" 需要"+pack.SizeLabel+"，完成后无需联网。只下载模型，不会发送你的文字。",repair?"修复模型":"下载模型").Alternative("朗读设置");
                var choice=prompt.Show();if(choice==DialogChoice.Cancel)return;OpenReadPage(pack);if(choice==DialogChoice.Primary)InstallReader(null);return;
            }
        }
        if(lines.Any(x=>x.Pack==ReadPack.Super)&&!AcceptTerms(owner))return;
        if(quitting||b!=webReadButton&&b!=Btn("StopVoiceLine")&&!b.IsVisible||b==Btn("StopVoiceLine")&&readingSentence==null)return;
        if(b!=Btn("StopVoiceLine")&&readingSentence!=null)StopSentences();
        var rendering=lines[0];playingPack=rendering.Pack;string voice=rendering.Voice;
        if(playingPack!=ReadPack.Super)CancelWarm();
        readTimer.Stop();StopReading();ClearVoiceButton();var job=readRequest=new CancellationTokenSource();readButton=b;ReadControls();
        Action<string> message=s=>{if(readButton==Btn("ReadPreview"))ReadNote(s);VoiceMessage(b,s,true);};
        message(readerAudio.Has(playingPack)?"正在合成语音…":"正在加载本地朗读模型…");
        try{
            await Task.Run(()=>readerAudio.Read(lines,line=>rendering=line,()=>w.Dispatcher.BeginInvoke(new Action(()=>{
                if(readRequest==job&&!job.IsCancellationRequested)message("AI 朗读 · "+(lines.Any(x=>x.Pack!=playingPack)?"智能切换":playingPack.Name+" / "+voice)+"，再次点击可停止");
            })),job.Token));
            if(readRequest==job)message("朗读完成");
        }catch(OperationCanceledException){if(readRequest==job&&!quitting)message("已停止朗读");}
        catch(Exception ex){if(readRequest==job&&!quitting){if(!readerAudio.Loaded&&ex is InvalidDataException)readRepair.Add(rendering.Pack);string error=ex.GetBaseException().Message;Label("ReadMessage",error);VoiceMessage(b,"朗读失败："+error,false);}}
        finally{
            if(readRequest==job){readRequest=null;ClearVoiceButton();readButton=null;if(!quitting){ReadControls();ScheduleRelease();}}
            job.Dispose();
        }
    }
}
}
