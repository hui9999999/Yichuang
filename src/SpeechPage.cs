using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
namespace Yichuang {
internal sealed partial class SpeechLine : INotifyPropertyChanged {
    internal long Start,End,Onset,FirstMs;
    internal int Stable,Sequence;
    public string Raw{get;set;}
    internal string Prepared,SpeechStyle;
    public string Input{get{return Prepared??Raw;}}
    public Visibility CompareVisible{get{return Input==Raw?Visibility.Collapsed:Visibility.Visible;}}
    internal string Translation,Problem,Target,Draft,DraftSource;
    internal bool Transcript,Reversing;
    internal string Other,Role;
    internal bool Reading,ReadingSource,Marked;
    internal long ArchiveKey;
    internal int ReadingMode;
    public string ArchiveStamp{get{return (Marked?"★  ":"")+Stamp+"    "+DirectionLabel;}}
    public Visibility ArchiveSource{get{return ReadingMode==1&&!Transcript?Visibility.Collapsed:Visibility.Visible;}}
    public Visibility ArchiveTarget{get{return ReadingMode==2||Transcript?Visibility.Collapsed:Visibility.Visible;}}
    public Visibility ArchiveCompare{get{return ReadingMode==1?Visibility.Collapsed:CompareVisible;}}
    public string CompareText{get{return "整理后  "+Input;}}
    public bool CanRead{get{return !Reversing&&!string.IsNullOrWhiteSpace(Translation);}}
    public bool CanReadSource{get{return !string.IsNullOrWhiteSpace(Raw);}}
    public string SourceIcon{get{return Reading&&ReadingSource?"\uE71A":"\uE767";}}
    public string VoiceIcon{get{return Reading&&!ReadingSource?"\uE71A":"\uE767";}}
    internal string Caption(string text){return Role==null||string.IsNullOrEmpty(text)?text:Role+" · "+text;}
    public bool CanReverse{get{return Other!=null&&!Reversing&&(Translation!=null||Problem!=null);}}
    public Visibility ReverseVisible{get{return Other!=null?Visibility.Visible:Visibility.Collapsed;}}
    public Visibility SourceVisible{get{return Transcript?Visibility.Collapsed:Visibility.Visible;}}
    public string DirectionLabel{get{return (Role??"")+(Other==null?"":(Role==null?"":" · ")+ConversationLanguage.Short(Other)+" → "+ConversationLanguage.Short(Target));}}
    public string Display{get{return Correcting?"正在校正并重译…":Transcript?Raw:Reversing?"正在换向…":Translation??Draft??Problem??"正在翻译…";}}
    public string Stamp{get{return Clock(Start);}}
    public event PropertyChangedEventHandler PropertyChanged;
    internal void Refresh(){if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs(""));}
    internal static string Clock(long ms){return string.Format("{0:00}:{1:00}:{2:00}",ms/3600000,ms/60000%60,ms/1000%60);}
    static string Timestamp(long ms,bool vtt){return Clock(ms)+(vtt?".":",")+(ms%1000).ToString("000");}
    internal string Pair{get{return Caption(Raw)+(string.IsNullOrWhiteSpace(Translation)||Translation==Raw?"":"\r\n"+Translation);}}
    internal static string Export(IEnumerable<SpeechLine> rows,string ext){
        var s=new StringBuilder();bool vtt=ext==".vtt",srt=ext==".srt";int index=0;
        if(vtt)s.AppendLine("WEBVTT").AppendLine();
        foreach(var row in rows){
            if(srt)s.AppendLine((++index).ToString());
            if(vtt||srt)s.AppendLine(Timestamp(row.Start,vtt)+" --> "+Timestamp(row.End,vtt));
            else s.AppendLine(ext==".md"?"**"+row.Stamp+"**  ":row.Stamp);
            var pair=row.Pair;
            if(vtt)pair=pair.Replace("&","&amp;").Replace("<","&lt;").Replace(">","&gt;");
            if(ext==".md")pair=pair.Replace("\r\n","  \r\n");
            s.AppendLine(pair).AppendLine();
        }
        return s.ToString();
    }
}
public partial class Desktop {
    public sealed class SpeechOptions {
        public string MicId,MicName;
        public int MicProfile,MicSensitivity=50,MicNoise=1;
        public bool MicProtect=true,FileNoise;
        public bool MicAgc=true,ReviewWords=true,ReviewContext=true,ReviewTerms=true;
        public int ReviewMode=1,EnglishModel=1;
        public string WordMemory;
        public int Mode,SpeakSide,OralMode=1;
        public bool SmartPause=true,KeepRaw=true;
        public string LeftLanguage="简体中文",RightLanguage="英语";
        public int Model,Language,Target=1,Display,Color,DownloadSource,Speed=1;
        public bool Float=true,Plain,Pass;
        public int DesktopMode=-1;
        public string MiniScreen;
        public double MiniX=1,MiniY=1;
        public bool BubbleAway=true,BubbleExpand=true,SystemCaptions=true,RememberMini=true;
        public int BubbleSeconds=5;
        public double Width=780,Alpha=78,Size=24;
        public double? Left,Bottom;
        public int CaptionVersion,Appearance,Order,Font,MaxPercent;
        public double OriginalSize;
        public bool SmartWrap=true,AutoHide=true,Outline=true;
        public string Monitor;
        public Dictionary<string,CaptionPosition> Positions=new Dictionary<string,CaptionPosition>();
    }
    public sealed class CaptionPosition {
        public double Center,Bottom;
        public int Edge;
    }
    static SpeechOptions CaptionDefaults(SpeechOptions saved){
        if(saved==null)saved=new SpeechOptions{Float=false,CaptionVersion=1,Plain=true,Size=28,OriginalSize=19,Alpha=65,MaxPercent=75,DesktopMode=0};
        if(saved.CaptionVersion==0){
            saved.Appearance=saved.Display==2?2:saved.Plain||saved.Alpha==0?0:1;
            if(saved.Display==2)saved.Display=1;
            saved.OriginalSize=Math.Round(saved.Size*.76);saved.CaptionVersion=1;
        }
        saved.DesktopMode=0;saved.Float=false;
        if(!saved.RememberMini){saved.MiniScreen=null;saved.MiniX=saved.MiniY=1;}
        if(!new[]{3,5,8,12}.Contains(saved.BubbleSeconds))saved.BubbleSeconds=5;
        if(saved.MaxPercent!=0)saved.MaxPercent=Math.Min(100,Math.Max(30,saved.MaxPercent));
        saved.Width=Math.Min(1440,Math.Max(360,saved.Width));
        if(saved.Positions==null)saved.Positions=new Dictionary<string,CaptionPosition>();
        if(saved.Appearance<0||saved.Appearance>2)saved.Appearance=0;
        return saved;
    }
    static readonly string[] speechCombos={"SpeechEngine","SpeechLanguage","SpeechTarget","SpeechDisplay","SpeechColor","SpeechOrder","SpeechFont"};
    static readonly string[] voiceLabels={"自动识别","普通话","英语","日语","韩语","粤语","俄语","法语","德语","西班牙语","意大利语","葡萄牙语"};
    static readonly string[] voiceCodes={"auto","zh","en","ja","ko","yue","ru","fr","de","es","it","pt"};
    readonly ObservableCollection<SpeechLine> speechRows=new ObservableCollection<SpeechLine>();
    readonly DispatcherTimer speechSave=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
    SpeechOptions speech;
    CancellationTokenSource speechJob,speechDownload;

    bool speechPaused,speechFinishing,speechReady,syncSpeechAlpha;
    string speechFile="",sessionLabel;
    int speechPending;
    long duration;
    readonly Stopwatch speechTime=new Stopwatch();
    readonly DispatcherTimer speechTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
    void UpdateSpeechTray(){tray.Text=Truncate("译窗 · "+(speechJob==null?"":Btn("SpeechLive").Content+" · ")+(speechJob==null?engine.Active:Scene(VoiceSceneKey)).Label,62);}
    bool SpeechMenuOpen(){return new[]{"BubbleDelay","SpeechCategory","SpeechTask"}.Any(id=>Get<ComboBox>(id).IsDropDownOpen)||Get<ComboBox>("ReviewMode").IsDropDownOpen||Get<ComboBox>("ReviewModel").IsDropDownOpen||Get<ComboBox>("MicNoise").IsDropDownOpen||Get<ComboBox>("MicDevice").IsDropDownOpen||Get<ComboBox>("SpeakSide").IsDropDownOpen||Get<ComboBox>("SpeechLeft").IsDropDownOpen||Get<ComboBox>("SpeechRight").IsDropDownOpen||Get<ComboBox>("SpeechDownloadSource").IsDropDownOpen||speechCombos.Any(n=>Get<ComboBox>(n).IsDropDownOpen);}
    bool AudioFile{get{return Get<RadioButton>("SpeechFile").IsChecked==true;}}
    bool AudioMic{get{return Get<RadioButton>("SpeechMic").IsChecked==true;}}
    SpeechModel SelectedSpeech{get{return SpeechModel.All[Math.Max(0,Get<ComboBox>("SpeechEngine").SelectedIndex)];}}
    void SelectSpeech(string name,string[] choices,int selected){
        var box=Get<ComboBox>(name);box.ItemsSource=choices;box.SelectedIndex=selected>=0&&selected<choices.Length?selected:0;
    }
    void SpeechLanguages(int language){
        var items=SelectedSpeech.Id=="paraformer"?voiceLabels.Take(3).ToArray():SelectedSpeech.Id=="sense"?voiceLabels.Take(6).ToArray():voiceLabels.Where((x,i)=>i!=5).ToArray();
        SelectSpeech("SpeechLanguage",items,language);
    }
    void SpeechDownloadOptions(){
        var box=Get<ComboBox>("SpeechDownloadSource");
        var choices=ModelDownload.Labels.Where((name,i)=>(SelectedSpeech.Id!="base"&&SelectedSpeech.Id!="sense")||i!=ModelDownload.Magic).ToArray();
        int id=speech.DownloadSource;
        if(id<0||id>=ModelDownload.Labels.Length||!choices.Contains(ModelDownload.Labels[id]))id=0;
        box.ItemsSource=choices;box.SelectedItem=ModelDownload.Labels[id];
        Label("SpeechSourceHint",ModelDownload.Hint(id));
    }
    void SetupSpeech(SpeechOptions options){
        speech=CaptionDefaults(options);SetupMicrophone();SetupWordReview();SetupLiveMode();SetupOral();
        SelectSpeech("SpeechEngine",SpeechModel.All.Select(m=>m.Title).ToArray(),speech.Model);
        SpeechDownloadOptions();var source=Get<ComboBox>("SpeechDownloadSource");PrepareMenu(source);
        source.SelectionChanged+=(o,e)=>{
            if(source.SelectedIndex<0)return;
            speech.DownloadSource=Array.IndexOf(ModelDownload.Labels,(string)source.SelectedItem);
            Label("SpeechSourceHint",ModelDownload.Hint(speech.DownloadSource));speechSave.Stop();speechSave.Start();
        };
        SetupSpeaking();SetupConversation();SpeechLanguages(speech.Language);SelectSpeech("SpeechTarget",Engine.Languages,speech.Target);
        SelectSpeech("SpeechDisplay",new[]{"双语字幕","仅译文","仅原文"},speech.Display);
        SelectSpeech("SpeechColor",new[]{"译文 · 白色","译文 · 浅黄","译文 · 浅蓝"},speech.Color);
        SelectSpeech("SpeechOrder",new[]{"原文在上","译文在上"},speech.Order);
        SelectSpeech("SpeechFont",new[]{"系统字体","微软雅黑","宋体"},speech.Font);
        Get<CheckBox>("SpeechWrap").IsChecked=speech.SmartWrap;Get<CheckBox>("SpeechHide").IsChecked=speech.AutoHide;
        Get<CheckBox>("SpeechOutline").IsChecked=speech.Outline;
        Get<RadioButton>("CaptionStyle"+speech.Appearance).IsChecked=true;
        foreach(int i in new[]{0,1,2})Get<RadioButton>("CaptionStyle"+i).Checked+=(o,a)=>{
            speech.Appearance=i;Get<CheckBox>("SpeechPlain").IsChecked=i==0;
            speech.Alpha=i==2?76:65;
            syncSpeechAlpha=true;try{Get<Slider>("SpeechAlpha").Value=speech.Alpha;}finally{syncSpeechAlpha=false;}
            SpeechChanged();
        };
        var sample=Get<Grid>("SpeechSample");sample.Children.Add(captionSample.View);sample.SizeChanged+=(o,a)=>UpdateCaptionSample();
        Get<CheckBox>("SpeechPlain").IsChecked=speech.Plain;Get<CheckBox>("SpeechPass").IsChecked=speech.Pass;
        Get<Slider>("SpeechSize").Value=speech.Size;Get<Slider>("SpeechOriginalSize").Value=speech.OriginalSize;
        var width=Get<Slider>("SpeechWidth");width.Value=speech.MaxPercent>0?speech.MaxPercent:Math.Round(speech.Width*100/CaptionArea().Width);
        width.ValueChanged+=(o,a)=>{speech.MaxPercent=(int)width.Value;SpeechChanged();};Get<Slider>("SpeechAlpha").Value=speech.Alpha;
        foreach(var id in new[]{"SpeechSize","SpeechOriginalSize"})Get<Slider>(id).ValueChanged+=(o,a)=>SpeechChanged();
        Get<Slider>("SpeechAlpha").ValueChanged+=(o,a)=>{
            if(syncSpeechAlpha)return;
            Get<CheckBox>("SpeechPlain").IsChecked=a.NewValue==0;
            SpeechChanged();
        };
        foreach(var id in new[]{"SpeechPlain","SpeechPass","SpeechOutline","SpeechWrap","SpeechHide"})Get<CheckBox>(id).Click+=(o,a)=>SpeechChanged();
        SetupSpeechDesk();
        speechSave.Tick+=(o,e)=>SaveSpeech();
        foreach(var id in speechCombos){
            var box=Get<ComboBox>(id);PrepareMenu(box);
            box.SelectionChanged+=(o,a)=>{if(box.SelectedIndex<0)return;if(box.Name=="SpeechEngine"){SpeechLanguages(0);ConfigurePair();SpeechDownloadOptions();SpeechProblem(null);}SpeechChanged();};
        }
        foreach(var id in new[]{"SpeechMic","SpeechSystem","SpeechFile","SpeechBoth"})Get<RadioButton>(id).Checked+=(o,e)=>{
            if(AudioBoth&&!Transcribing)Get<ComboBox>("SpeechTask").SelectedIndex=1;
            SpeechProblem(null);UpdateSpeech();
        };
        var list=Get<ListBox>("SpeechLines");list.ItemsSource=speechRows;
        list.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((o,e)=>{
            var button=e.OriginalSource as Button;var line=button==null?null:button.DataContext as SpeechLine;
            if(button!=null&&button.DataContext is WordOption){ApplyWord((WordOption)button.DataContext);return;}
            if(line==null)return;
            switch(button.Name){
                case "SpeakSourceSentence":ReadSentence(line,true);break;
                case "SpeakSentence":ReadSentence(line);break;
                case "CopySourceSentence":CopyIconText(button,line.Raw);break;
                case "CopyTranslationSentence":CopyIconText(button,line.Translation);break;
                case "ReverseSentence":ReverseSpeech(line);break;
                case "EditSentence":CorrectSpeech(line);break;
                default:CopySpeech(line.Pair);break;
            }
        }));
        for(int i=0;i<18;i++){
            var bar=new Border{Width=3,Height=3,CornerRadius=new CornerRadius(2),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,2,0)};
            bar.SetResourceReference(Border.BackgroundProperty,"Accent");Get<StackPanel>("SpeechWave").Children.Add(bar);
        }
        On("SpeechLive",()=>Page(8));On("SpeechPreview",PreviewSpeech);On("SpeechReset",ResetCaptionPosition);
        On("SpeechChoose",ChooseSpeechFile);On("SpeechManage",ManageSpeech);On("SpeechStart",StartSpeech);On("SpeechPause",PauseSpeech);
        On("SpeechClear",()=>{if(ConfirmDialog("清空本次记录？",recentVoice!=0?"只清空当前列表，已保存的会话仍可在历史中查看。":"清空后无法找回，已导出的文件不受影响。","清空",destructive:true)){StopSentences();recentVoice=0;Label("VoiceSaved","");speechRows.Clear();HideSpeechOverlay();SpeechProblem(null);Label("SpeechClock","00:00:00");UpdateSpeech();}});
        On("SpeechCopy",()=>CopySpeech(string.Join("\r\n\r\n",speechRows.Select(x=>x.Pair))));On("SpeechExport",ExportSpeech);
        speechTimer.Tick+=(o,e)=>{Label("SpeechClock",SpeechLine.Clock(speechTime.ElapsedMilliseconds));if(speechMini!=null)miniClock.Text=Get<TextBlock>("SpeechClock").Text;};
        if(!isolated)w.IsVisibleChanged+=(o,e)=>{
            if(!w.IsVisible&&!quitting&&speechJob!=null&&!AudioFile&&!speechPaused&&!speechFinishing)
                tray.ShowBalloonTip(3000,"译窗 · 语音翻译",(AudioBoth?"麦克风和系统声音":AudioMic?"麦克风":"系统声音")+"仍在翻译，右键托盘图标可关闭桌面显示或停止翻译。",System.Windows.Forms.ToolTipIcon.Info);
        };
        SpeechChanged(false);UpdateLevel(0);
    }
    void SpeechChanged(bool persist=true){
        speech.Model=Get<ComboBox>("SpeechEngine").SelectedIndex;speech.Language=Get<ComboBox>("SpeechLanguage").SelectedIndex;speech.Target=Get<ComboBox>("SpeechTarget").SelectedIndex;
        speech.Display=Get<ComboBox>("SpeechDisplay").SelectedIndex;speech.Color=Get<ComboBox>("SpeechColor").SelectedIndex;
        var alpha=Get<Slider>("SpeechAlpha");
        // Keep the last nonzero background for toggling plain text off again.
        if(!persist&&alpha.Value==0)Get<CheckBox>("SpeechPlain").IsChecked=true;
        speech.Plain=Checked("SpeechPlain");speech.Pass=Checked("SpeechPass");
        speech.Size=Math.Round(Get<Slider>("SpeechSize").Value);speech.OriginalSize=Math.Round(Get<Slider>("SpeechOriginalSize").Value);
        speech.Font=Get<ComboBox>("SpeechFont").SelectedIndex;speech.Order=Get<ComboBox>("SpeechOrder").SelectedIndex;
        speech.SmartWrap=Checked("SpeechWrap");speech.AutoHide=Checked("SpeechHide");speech.Outline=Checked("SpeechOutline");
        Get<ComboBox>("SpeechOrder").IsEnabled=speech.Display==0;
        if(alpha.Value>0)speech.Alpha=Math.Round(alpha.Value);
        if(speech.Alpha<=0)speech.Alpha=78;
        syncSpeechAlpha=true;
        try{alpha.Value=speech.Plain?0:speech.Alpha;}finally{syncSpeechAlpha=false;}
        Label("SpeechSizeLabel","译文字号  "+speech.Size);Label("SpeechOriginalSizeLabel","原文字号  "+speech.OriginalSize);
        Label("SpeechAlphaLabel","背景不透明度  "+alpha.Value+"%");Label("SpeechWidthLabel","最大宽度  "+(speech.MaxPercent>0?speech.MaxPercent+"%":speech.Width+" px"));
        Label("SpeechHelp",speech.Pass?"鼠标已穿透。右键托盘图标可隐藏字幕，取消勾选后可再次拖动。":"拖动字幕可移动，移入显示工具栏。关闭字幕不会停止听译。");
        UpdateCaptionSample();
        if(persist){speechSave.Stop();speechSave.Start();}
        UpdateSpeech();ApplySpeechOverlay();
    }
    void SaveSpeech(){speechSave.Stop();SavePreference(p=>p.Speech=speech);}
    void SpeechProblem(string message){var t=Get<TextBlock>("SpeechProblem");t.Text=message;t.Visibility=string.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;}
    void UpdateSpeech(){
        bool active=speechJob!=null,down=speechDownload!=null,busy=active||down;
        RefreshEnglish(busy);
        RefreshMic(busy);RefreshLiveMode(busy);ConversationControls(busy);RefreshOral(busy);
        var m=SelectedSpeech;bool ready=m.Installed;
        Get<DockPanel>("SpeechPicker").Visibility=AudioFile?Visibility.Visible:Visibility.Collapsed;
        foreach(var id in new[]{"SpeechSources","SpeechPicker","SpeechSelectors"})Get<FrameworkElement>(id).IsEnabled=!busy;
        Get<WrapPanel>("SpeechDownloadRow").Visibility=m.Builtin||ready?Visibility.Collapsed:Visibility.Visible;
        Get<ComboBox>("SpeechDownloadSource").IsEnabled=!busy;
        Btn("SpeechManage").Visibility=m.Builtin?Visibility.Collapsed:Visibility.Visible;
        Btn("SpeechManage").IsEnabled=!active&&micProbe==null&&!fetchingReview;Btn("SpeechManage").Content=down?"暂停下载":ready?"移除模型":m.Resumable?"继续下载":"下载模型";
        Label("SpeechModelHint",m.Builtin?(ready?(Dialogue?"内置 · 轻量快速，双向支持中、英。日韩请下载 SenseVoice，俄语等请选 Whisper。":"内置 · 轻量快速，支持中、英双语。日韩粤语请下载 SenseVoice，俄语等请选 Whisper。"):"缺少内置组件，请使用完整安装包。"):
            m.Id=="sense"?(ready?"已安装 · 支持中、英、日、韩、粤语":"按需下载 · "+m.SizeMB+" MB，支持中、英、日、韩、粤语"):
            (ready?"已安装 · 支持俄语等多种语言"+(AudioFile?"":" · 整句听译"):"按需下载 · "+m.SizeMB+" MB，安装后可离线识别"));
        var start=Btn("SpeechStart");start.IsEnabled=micProbe==null&&!down&&(active||ready)&&!quitting;
        start.Content=speechFinishing?"取消剩余":active?(Transcribing?"结束转写":Dialogue?"结束对话":"结束翻译"):Transcribing?"开始转写":Dialogue?"开始对话":"开始翻译";start.Tag=active?"\uE71A":"\uE768";
        Btn("SpeechPause").Visibility=active&&!speechFinishing?Visibility.Visible:Visibility.Collapsed;Btn("SpeechPause").IsEnabled=speechReady;Btn("SpeechPause").Content=speechPaused?"继续":"暂停";
        Btn("SpeechLive").Visibility=active?Visibility.Visible:Visibility.Collapsed;Btn("SpeechLive").Content=speechPaused?"已暂停":speechFinishing?"收尾中":AudioFile?"转写中":AudioBoth?"双方采集中":AudioMic?"麦克风开启":"系统听译中";
        Get<ComboBox>("GlobalModel").IsEnabled=!active;
        UpdateSpeechTray();
        if(!active)Label("SpeechState",down?"正在下载并校验模型…":AudioFile?"在本机提取音轨，按原始时间轴生成字幕。":AudioBoth?"开始后同时采集麦克风和系统声音，不保存录音。":AudioMic?"开始后使用所选麦克风，不保存录音。":"点击开始后，识别默认播放设备的声音。");
        Get<ProgressBar>("SpeechProgress").Visibility=down||active&&AudioFile?Visibility.Visible:Visibility.Collapsed;
        SpeechRecordState();
        UpdateSpeechDesk(busy,ready);
    }
    void SpeechRecordState(){
        bool has=speechRows.Count!=0;
        Get<StackPanel>("SpeechEmpty").Visibility=has?Visibility.Collapsed:Visibility.Visible;
        Get<ListBox>("SpeechLines").Visibility=has?Visibility.Visible:Visibility.Collapsed;
        Btn("SpeechClear").IsEnabled=Btn("SpeechExport").IsEnabled=has&&speechJob==null;Btn("SpeechCopy").IsEnabled=has;
        Label("SpeechCount",has?"本次记录  "+speechRows.Count:"本次记录");
    }
    void CopySpeech(string s){try{Clipboard.SetText(s);Status("已复制语音记录");}catch(Exception e){SpeechProblem(e.Message);}}
    void CorrectSpeech(SpeechLine line){
        if(line.Reversing)return;
        if(line.Reading)StopSentences();
        if(!line.Transcript&&line.Translation==null&&line.Problem==null){SpeechProblem("本句正在翻译，请稍后再校正。");return;}
        var dialog=Prompt(w,"校正字幕 · "+line.Stamp,"修改只作用于本句，不改变时间轴。","保存");
        var panel=(StackPanel)dialog.Host.FindName("Body");
        Func<string,string,TextBox> field=(title,initial)=>{
            panel.Children.Add(new TextBlock{Text=title,Margin=new Thickness(0,14,0,6)});
            var edit=new TextBox{Text=initial??"",AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=64,MaxHeight=160,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            panel.Children.Add(edit);return edit;
        };
        bool compare=line.Input!=line.Raw;
        if(compare){
            var original=field("识别原文 · 仅供核对",line.Raw);original.IsReadOnly=true;original.MaxHeight=82;
        }
        var raw=field(compare?"翻译用原文":"识别原文",line.Input);
        string heard=line.WordSource,lineBefore=line.Raw;
        var remember=new CheckBox{Content="记住这次短词纠正，仅作候选提示",Margin=new Thickness(0,10,0,0),Visibility=Visibility.Collapsed};
        panel.Children.Add(remember);
        raw.TextChanged+=(o,e)=>{
            var word=ShortWords.Token(raw.Text);
            remember.Visibility=!line.WordPrivate&&heard!=null&&word!=null&&!string.Equals(heard,word,StringComparison.OrdinalIgnoreCase)?Visibility.Visible:Visibility.Collapsed;
        };
        Action finishWord=()=>{
            if(heard==null||line.Raw==lineBefore)return;
            if(remember.Visibility==Visibility.Visible&&remember.IsChecked==true)RememberCorrection(line,heard,line.Raw);
            line.Cues=null;line.WordSource=ShortWords.Token(line.Raw);line.EnglishRaw=line.EnglishClean=line.SecondPass=null;ReviewChoices(line,heard);
        };
        if(line.Transcript){
            if(dialog.Show()==DialogChoice.Primary&&!string.IsNullOrWhiteSpace(raw.Text)){
                line.Raw=raw.Text.Trim();finishWord();line.Refresh();UpdatedTurn(line);if(line==speechShown)UpdateSpeechText(true);
            }
            return;
        }
        var translated=field("译文",line.Translation);
        var model=Scene(VoiceSceneKey);
        var feedback=new TextBlock{Text=model.Label,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,0),FontSize=12};
        feedback.SetResourceReference(TextBlock.ForegroundProperty,"Muted");panel.Children.Add(feedback);
        var retry=new Button{Content="重新翻译",Margin=new Thickness(10,4,0,0)};
        ((WrapPanel)dialog.Host.FindName("Actions")).Children.Insert(1,retry);
        var stop=new CancellationTokenSource();bool retryRunning=false,dialogClosed=false;
        dialog.Host.Closed+=(o,e)=>{dialogClosed=true;stop.Cancel();if(!retryRunning)stop.Dispose();};
        Action validate=()=>dialog.Accept.IsEnabled=!string.IsNullOrWhiteSpace(raw.Text)&&!string.IsNullOrWhiteSpace(translated.Text);
        raw.TextChanged+=(o,e)=>validate();translated.TextChanged+=(o,e)=>validate();validate();
        retry.Click+=async(o,e)=>{
            if(string.IsNullOrWhiteSpace(raw.Text)||!AllowCloud(model,"语音翻译（只发送识别后的文字，不上传音频）"))return;
            retryRunning=true;
            retry.IsEnabled=dialog.Accept.IsEnabled=raw.IsEnabled=translated.IsEnabled=false;feedback.Text="正在重新翻译…";
            try{
                var value=await engine.Translate(raw.Text.Trim(),line.Target,2,stop.Token,profile:model,scoped:true,fresh:true,style:line.SpeechStyle);
                if(!stop.IsCancellationRequested){translated.Text=value;feedback.Text=model.Label;}
            }catch(OperationCanceledException){}catch(Exception ex){if(!dialogClosed)feedback.Text=ex.Message;}
            finally{retryRunning=false;if(dialogClosed)stop.Dispose();else if(!stop.IsCancellationRequested){retry.IsEnabled=raw.IsEnabled=translated.IsEnabled=true;validate();}}
        };
        if(dialog.Show()!=DialogChoice.Primary)return;
        if(compare)line.Prepared=raw.Text.Trim();else{line.Raw=raw.Text.Trim();line.Prepared=null;}
        line.Translation=translated.Text.Trim();line.Problem=null;finishWord();line.Refresh();
        UpdatedTurn(line);if(line==speechShown)ApplySpeechOverlay();
        if(speechRows.Contains(line)&&!speechRows.Any(x=>x.Problem!=null))SpeechProblem(null);
    }
    void ExportSpeech(){ExportSpeechRows(speechRows);}
    void ExportSpeechRows(IEnumerable<SpeechLine> rows){
        var dlg=new SaveFileDialog{FileName="译窗字幕-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"),Filter="字幕 (*.srt)|*.srt|网页字幕 (*.vtt)|*.vtt|文本 (*.txt)|*.txt|Markdown (*.md)|*.md"};
        if(dlg.ShowDialog(w)!=true)return;
        try{File.WriteAllText(dlg.FileName,SpeechLine.Export(rows,Path.GetExtension(dlg.FileName).ToLowerInvariant()),new UTF8Encoding(false));Status("已导出："+dlg.FileName);}
        catch(Exception e){Status("导出失败："+e.Message,false);}
    }
    void ChooseSpeechFile(){
        var dlg=new OpenFileDialog{Filter="音视频|*.wav;*.mp3;*.m4a;*.aac;*.flac;*.mp4;*.mkv;*.mov;*.wma;*.wmv;*.avi;*.webm|所有文件|*.*"};
        if(dlg.ShowDialog(w)!=true)return;
        speechFile=dlg.FileName;Label("SpeechPath",Path.GetFileName(speechFile));Get<TextBlock>("SpeechPath").ToolTip=speechFile;
    }
    void ManageSpeech(){ManageSpeechModel(SelectedSpeech,false);}
    async void ManageSpeechModel(SpeechModel m,bool review){
        if(speechDownload!=null){speechDownload.Cancel();return;}
        if(m.Builtin||speechJob!=null||micProbe!=null||review&&m.Installed)return;SpeechProblem(null);
        try{
            if(m.Installed){if(ConfirmDialog("移除 "+m.Title+"？","只删除此识别模型，现有记录和其他模型不受影响。","移除",destructive:true))m.Remove();return;}
            int choice=review?ModelDownload.Auto:Array.IndexOf(ModelDownload.Labels,(string)Get<ComboBox>("SpeechDownloadSource").SelectedItem);
            if(!m.Resumable&&!ConfirmDialog("下载 "+m.Title+"？","模型大小约 "+m.SizeMB+" MB，下载源："+ModelDownload.Labels[choice]+"。仅在本机识别，不会上传音频。","下载"))return;
            fetchingReview=review;var job=speechDownload=new CancellationTokenSource();UpdateSpeech();var bar=Get<ProgressBar>("SpeechProgress");bar.Value=0;
            var progress=new Progress<int>(value=>{if(speechDownload==job)bar.Value=value;});
            var status=new Progress<string>(text=>{if(speechDownload==job)Label("SpeechState",text);});
            await Task.Run(()=>m.Install(progress,job.Token,choice,status));
        }catch(OperationCanceledException){if(speechDownload!=null&&!speechDownload.IsCancellationRequested)SpeechProblem("网络超时，请重试。");}
        catch(Exception e){SpeechProblem("模型管理失败："+e.Message);}
        finally{fetchingReview=false;if(speechDownload!=null)speechDownload.Dispose();speechDownload=null;UpdateSpeech();}
    }
    void PauseSpeech(){
        if(!speechReady||speechFinishing)return;speechPaused=!speechPaused;SendSpeech(speechPaused?"pause":"resume");
        if(!AudioFile){if(speechPaused)speechTime.Stop();else speechTime.Start();}
        if(speechPaused){StopSentences();UpdateLevel(0);ClearLive(false);}
        else if(speechMini!=null)UpdateSpeechMini(speechRows.LastOrDefault());
        Label("SpeechState",speechPaused?"已暂停":"正在继续…");UpdateSpeech();if(speechPaused||speechShown==pauseCaption)HideSpeechOverlay();
    }
    int speechSideUsers;
    CancellationTokenSource pendingSpeechDispose;
    CancellationToken AcquireSpeechToken(out CancellationTokenSource leased){
        leased=speechJob;
        if(leased==null)return CancellationToken.None;
        speechSideUsers++;
        return leased.Token;
    }
    void ReleaseSpeechToken(CancellationTokenSource leased){
        if(leased==null)return;
        speechSideUsers--;
        if(leased==pendingSpeechDispose&&speechSideUsers==0){pendingSpeechDispose=null;leased.Dispose();}
    }
    void AbortSpeech(){
        if(speechJob!=null)speechJob.Cancel();
        // Only the private child created for this exact session may be stopped.
        foreach(var lane in audioLanes)lane.Abort();
    }
    void CloseSpeech(){
        StopMicTest();deskFocus.Stop();StopSentences();if(speechDownload!=null)speechDownload.Cancel();AbortSpeech();
        foreach(var lane in audioLanes){
            var tail=lane.Turns.Take();
            if(tail!=null){tail.Draft=null;tail.Problem="输入中断，已保留原文";AddSpeechLine(tail);}
        }
        CloseVoiceArchive();CloseSpeechOverlay();if(speechSave.IsEnabled)SaveSpeech();
    }
    static string SpeechArg(string s){return Convert.ToBase64String(Encoding.UTF8.GetBytes(s));}
    static string SpeechText(string s){return Encoding.UTF8.GetString(Convert.FromBase64String(s));}
    void UpdateLevel(int level){
        var bars=Get<StackPanel>("SpeechWave").Children;
        for(int i=0;i<bars.Count;i++){
            var bar=(Border)bars[i];bar.Height=!Motion||speechPaused||speechJob==null?3:i+1<bars.Count?((Border)bars[i+1]).Height:3+level*.26;
            if(speechJob==null)bar.Height=3+Math.Round(19*Math.Pow(Math.Sin(i*.46),2)*Math.Pow(Math.Sin(i*Math.PI/(bars.Count-1)),2));
            bar.Opacity=speechJob==null?.52:.86;
        }
        MiniLevel(level);
    }
    // Called on the UI thread only. Late results still belong in the transcript,
    // but must never replace a newer caption or reopen a dismissed window.
    void PresentSpeech(SpeechLine line,bool newSource=false){
        if(quitting||speechPaused||speechRows.Count==0)return;
        if(SpeechDesktopVisible){
            if(liveLine==null&&speechRows.Last()==line)UpdateSpeechMini(line);
            return;
        }
        if(!speech.Float)return;
        // In source-only mode a late translation must not resurrect a line
        // that already timed out or extend its reading time.
        if(CaptionContent==2&&!newSource)return;
        if(liveLine!=null&&(liveLine.Draft!=null||CaptionContent==2||speechShown==liveLine)){
            if(speech.Appearance==2&&speechShown==liveLine)UpdateSpeechText();return;
        }
        int index=speechRows.Count-1;
        // Keep the previous valid translation until there is something to read.
        if(CaptionContent==1||CaptionContent==0&&speechShown!=null&&(speechShown.Translation!=null||speechShown.Draft!=null)){
            while(index>=0&&speechRows[index].Draft==null&&speechRows[index].Translation==null&&speechRows[index].Problem==null)index--;
            if(index<0)return;
        }
        var latest=speechRows[index];
        if(latest!=line){
            if(speech.Appearance==2&&speechShown==latest)UpdateSpeechText();
            return;
        }
        ShowSpeechLine(line);
    }
    void SpeechPartial(SpeechLine line,string text,CancellationToken ct){
        if(ct.IsCancellationRequested||quitting||line.Translation!=null||line.Problem!=null)return;
        line.Draft=text;line.Refresh();PresentSpeech(line);FirstCaption(line,text);
    }
    async Task TranslateAudioLine(Task previous,SpeechLine line,ModelProfile model,string lang,CancellationToken ct){
        bool live=!AudioFile;
        try{
            if(live)PresentSpeech(line,true);
            await previous;ct.ThrowIfCancellationRequested();
            // The engine reports cumulative text from a worker thread. Limit layout
            // work while always allowing the first token and the final result through.
            var throttle=new Stopwatch();Action<string> update=null;
            if(live&&line.Draft==null)update=text=>{
                if(ct.IsCancellationRequested||string.IsNullOrWhiteSpace(text)||throttle.IsRunning&&throttle.ElapsedMilliseconds<65)return;
                throttle.Restart();w.Dispatcher.BeginInvoke(new Action(()=>SpeechPartial(line,text,ct)));
            };
            var result=await engine.Translate(line.Input,line.Target,live?1:2,ct,update:update,profile:model,scoped:true,style:line.SpeechStyle);
            if(string.IsNullOrWhiteSpace(result))throw new IOException("模型未返回译文");
            line.Translation=result;
        }catch(OperationCanceledException){throw;}
        catch(Exception e){line.Problem="翻译失败，已保留原文";SpeechProblem(e.Message);}
        finally{line.Draft=null;speechPending--;line.Refresh();TrackTurn(line);AdjustLiveLoad();}
        if(live&&!ct.IsCancellationRequested){PresentSpeech(line);FirstCaption(line,line.Translation);QueueSentence(line);PumpDraft(model,lang,ct);}
    }
    async void StartSpeech(){
        if(micProbe!=null)return;
        if(speechJob!=null){
            StopSentences();if(!speechReady||speechFinishing){AbortSpeech();return;}
            speechTimer.Stop();speechTime.Stop();speechFinishing=true;speechPaused=false;if(speechShown==pauseCaption)HideSpeechOverlay();if(draftStop!=null)draftStop.Cancel();SendSpeech("finish");Label("SpeechState",Transcribing?"已停止输入，正在完成转写…":"已停止输入，正在完成剩余翻译…");UpdateSpeech();return;
        }
        if(speechDownload!=null)return;
        if(AudioFile&&!File.Exists(speechFile)){ChooseSpeechFile();if(!File.Exists(speechFile))return;}
        var model=Scene(VoiceSceneKey);var m=SelectedSpeech;
        if(!File.Exists(Path.Combine(SpeechModel.Root,"Yichuang.Speech.exe"))||!File.Exists(Path.Combine(SpeechModel.Root,"silero_vad.onnx"))){SpeechProblem("缺少语音组件，请重新解压完整便携包或安装新版。");return;}
        int mode=LiveMode;
        if(!m.Installed||!Transcribing&&!AllowCloud(model,mode==2?"语音翻译（只发送识别后的文字，不上传音频）":"实时听译（会多次发送未定稿的识别文字，可能增加费用，不上传音频）"))return;
        if(speechRows.Count!=0&&!ConfirmDialog(Transcribing?"开始新一轮转写？":"开始新一轮翻译？",recentVoice!=0?"当前列表将被替换，已保存的会话可在历史中查看。":"本次记录将被清空。如需保留，请先导出。","重新开始"))return;
        if(!AskVoicePolicy())return;
        StopSentences();StopReading();
        var job=speechJob=new CancellationTokenSource();var ct=job.Token;
        ResetDesktopSession();BeginVoice(model);
        // Match the single local inference lane; allow two independent online
        // requests for live captions. File transcription remains strictly ordered.
        var tails=Enumerable.Repeat<Task>(Task.FromResult(0),!AudioFile&&!model.Local?2:1).ToArray();
        var input=AudioFile?"file":AudioMic?"mic":"system";
        string media=AudioFile?speechFile:"";
        ClearLive(false);latencyCount=previewCount=0;latencyTotal=0;slowing=false;
        Get<TextBlock>("SpeechLatency").Visibility=Visibility.Collapsed;
        string lang=Engine.Languages[speech.Target],code=voiceCodes[Array.IndexOf(voiceLabels,(string)Get<ComboBox>("SpeechLanguage").SelectedItem)];
        if(Dialogue)code="auto";
        priorDirection=null;
        // Only a committed turn reaches history, translation and automatic playback.
        Action<SpeechLine> submit=line=>{
            if(line==null)return;
            if(!line.Transcript){
                string cleaned=PrepareSpoken(line.Input,line.Target);
                if(!speech.KeepRaw)line.Raw=cleaned;
                line.Prepared=cleaned==line.Raw?null:cleaned;
                if(!model.Hunyuan&&speech.OralMode!=0&&engine.StyleOf(model)=="自然流畅")line.SpeechStyle="口语交流";
                if(line.DraftSource!=null&&!line.Input.StartsWith(line.DraftSource,StringComparison.OrdinalIgnoreCase)){
                    line.Draft=line.DraftSource=null;line.Stable=0;
                }
            }
            ReviewChoices(line);AddSpeechLine(line);
            if(line.Transcript){if(!AudioFile)PresentSpeech(line,true);return;}
            int lane=Array.FindIndex(tails,t=>t.IsCompleted);
            if(lane<0)lane=(speechRows.Count-1)%tails.Length;
            speechPending++;AdjustLiveLoad();tails[lane]=TranslateAudioLine(tails[lane],line,model,lang,ct);
        };
        sessionLabel=Transcribing?m.Title:model.Label;duration=0;speechPending=0;speechRows.Clear();SpeechProblem(null);HideSpeechOverlay();
        Get<ProgressBar>("SpeechProgress").Value=0;Label("SpeechClock","00:00:00");UpdateSpeech();Label("SpeechState","正在加载 "+m.Title+"…");
        string result="已结束";bool stoppedEarly=false;speechTime.Reset();
        try{
            if(AudioBoth){
                OpenLane("mic",Dialogue?ConversationLanguage.Code(speech.LeftLanguage):code,m,2,"");
                OpenLane("system",Dialogue?ConversationLanguage.Code(speech.RightLanguage):code,m,2,"");
            }else OpenLane(input,code,m,mode,media);
            if(!Transcribing&&!AudioFile&&model==ModelProfile.Builtin)engine.PrepareLocal(ct);
            if(!Transcribing&&!AudioFile&&model.Embedded!=null)engine.WarmEmbedded(model,ct);
            while(audioLanes.Any(a=>a.Packet!=null)){
                var available=await Task.WhenAny(audioLanes.Where(a=>a.Packet!=null).Select(a=>a.Packet));
                ct.ThrowIfCancellationRequested();
                var channel=audioLanes.First(a=>a.Packet==available);
                string packet=await available;
                if(packet==null)throw new IOException("识别组件意外退出，请检查模型文件和音频设备。");
                string[] fields=packet.Split(' ');
                if(fields[0]=="done"){submit(channel.Turns.Take());channel.Packet=null;ShowWaitingTurn();continue;}
                channel.Packet=channel.Child.StandardOutput.ReadLineAsync();
                if(fields[0]=="error")throw new IOException((AudioBoth?(channel.Mic?"麦克风：":"系统声音："):"")+SpeechText(fields[1]));

                if(fields[0]=="review"){AcceptEnglish(channel,fields);continue;}
                if(fields[0]=="review-unavailable"){Label("ReviewHint","Whisper 加载失败，已回退为主模型复听。请检查复核模型。");continue;}
                if(fields[0]=="ready"){
                    if(channel.Mic&&fields.Length>2)ShowMicSummary(SpeechText(fields[2]));
                    if(!channel.Ready)channel.Offset=speechTime.ElapsedMilliseconds;
                    channel.Ready=true;duration=long.Parse(fields[1]);speechReady=audioLanes.All(a=>a.Ready);UpdateSpeech();
                    if(!AudioFile&&!speechPaused&&!speechFinishing){speechTime.Start();speechTimer.Start();}
                    if(!speechPaused&&!speechFinishing)Label("SpeechState",(AudioFile?"正在转写":AudioBoth?"同时采集双方声音":AudioMic?"麦克风已开启":"等待系统声音")+" · "+sessionLabel);
                }
                if(fields[0]=="paused")channel.Context.Clear();
                if(fields[0]=="paused"||fields[0]=="discard"){
                    submit(channel.Turns.Take());ShowWaitingTurn();
                }
                if(!AudioFile&&fields[0]=="level"&&channel.Turns.Pending!=null){
                    var due=channel.Turns.Advance(long.Parse(fields[1])+channel.Offset,fields[3]=="1");
                    if(due!=null){submit(due);ShowWaitingTurn();}
                }
                if(fields[0]=="level"&&!speechPaused&&!speechFinishing){
                    long ms=long.Parse(fields[1]);if(AudioFile)Label("SpeechClock",SpeechLine.Clock(ms));UpdateLevel(int.Parse(fields[2]));
                    if(duration>0)Get<ProgressBar>("SpeechProgress").Value=ms*100.0/duration;
                    string state=AudioFile?"正在转写":CaptureStatus(fields,channel);
                    if(channel.Mic)ShowMicLevel(fields,state);
                    MiniSignal(state,channel);
                    if(AudioBoth)state=CombinedStatus();
                    if(speechPending>0)state+=" · "+(slowing?"整句追赶 ":"翻译中 ")+speechPending+" 句";
                    Label("SpeechState",state+" · "+sessionLabel);
                }
                if(fields[0]=="draft"&&mode!=2){
                    LivePacket(int.Parse(fields[1]),long.Parse(fields[2]),SpeechText(fields[3]),model,lang,ct,channel.Turns);continue;
                }
                if(fields[0]=="discard"){if(fields.Length<3)channel.UnclearUntil=DateTime.UtcNow.AddSeconds(1.5);ClearLive(false);continue;}
                if(fields[0]!="text")continue;
                var line=fields.Length>=6?FinishLive(int.Parse(fields[4]),long.Parse(fields[5])):new SpeechLine();
                line.Start=long.Parse(fields[1]);line.End=long.Parse(fields[2]);line.Raw=SpeechText(fields[3]);
                if(AudioBoth){
                    line.Role=channel.Mic?"我方":"对方";line.Start+=channel.Offset;line.End+=channel.Offset;
                }
                if(channel.Review&&fields.Length>=6){
                    channel.Context.Observe(line,speech.ReviewMode,speech.ReviewContext);
                    if(line.WordSource!=null){
                        line.WordPrivate=Checked("VoicePrivate");
                        if(fields.Length>6)line.SecondPass=ShortWords.Token(SpeechText(fields[6]));
                        if(channel.ReviewRows.Count>=16)channel.ReviewRows.Remove(channel.ReviewRows.Keys.Min());
                        channel.ReviewRows[int.Parse(fields[4])]=line;
                    }
                }
                string destination=AudioBoth&&Dialogue?(channel.Mic?speech.RightLanguage:speech.LeftLanguage):DirectionForSpeech(line.Raw,lang,line.WordSource!=null);
                if(ReviewPolicy.IsMixed(line.WordSource)&&!Transcribing&&!AudioBoth){
                    if(Dialogue)destination=speech.LeftLanguage=="英语"?speech.RightLanguage:speech.LeftLanguage;
                    else if(lang=="自动互译")destination="简体中文";
                }
                if(line.Target!=destination)line.Draft=line.DraftSource=null;
                line.Target=destination;line.Transcript=Transcribing;
                if(Dialogue){priorDirection=destination;line.Other=destination==speech.LeftLanguage?speech.RightLanguage:speech.LeftLanguage;}
                if(Transcribing||speechPaused||!speech.SmartPause||speech.OralMode==0){
                    submit(channel.Turns.Take());submit(line);
                }else channel.Turns.Push(line,speech.OralMode,submit);
                ShowWaitingTurn();
                // Keep live capture responsive. File decoding can safely wait for the translator.
                if(AudioFile&&speechPending>=6)await tails[0];
                if(!AudioFile&&speechPending>24)throw new IOException("翻译积压超过 24 句，已停止采集。请换用更快的翻译模型。");
            }
            ct.ThrowIfCancellationRequested();
            stoppedEarly=speechFinishing;speechFinishing=true;UpdateSpeech();Label("SpeechState",Transcribing?"正在完成转写…":"正在完成剩余翻译…");await Task.WhenAll(tails);
            ct.ThrowIfCancellationRequested();
            if(duration>0&&AudioFile&&!stoppedEarly)Label("SpeechClock",SpeechLine.Clock(duration));
            result=stoppedEarly&&AudioFile?"已提前停止 · "+speechRows.Count+" 句":speechRows.Count==0?"未检测到人声，请检查音源和音量。":"已结束 · "+speechRows.Count+" 句";
        }catch(OperationCanceledException){result="已取消，保留已识别的内容。";}
        catch(Exception e){SpeechProblem((AudioFile?"请检查文件和系统解码器。":AudioBoth?"请检查麦克风权限和默认播放设备。":AudioMic?"请检查麦克风权限及所选输入设备。":"请检查默认播放设备。")+e.Message);result="语音翻译已停止";}
        foreach(var lane in audioLanes){
            // Even if a device disconnects, retain the last recognized words for manual retry.
            var tail=lane.Turns.Take();
            if(tail!=null){tail.Draft=null;tail.Problem="输入中断，已保留原文";AddSpeechLine(tail);}
        }
        StopSentences();speechTimer.Stop();speechTime.Stop();AbortSpeech();ClearLive(false);await draftTask;
        try{await Task.WhenAll(tails);}catch(OperationCanceledException){}catch(Exception e){SpeechProblem(e.Message);}
        foreach(var line in speechRows.Where(x=>!x.Transcript&&x.Translation==null&&x.Problem==null)){line.Problem="未翻译";line.Refresh();}
        HideSpeechOverlay();
        CloseLanes();ResetMicMeter(null);await FinishVoice();speechJob=null;if(speechSideUsers==0)job.Dispose();else pendingSpeechDispose=job;RefreshVoicePolicy();if(viewVoice!=null)TurnButtons();speechReady=speechPaused=speechFinishing=false;
        if(!quitting){
            int failed=speechRows.Count(x=>x.Problem!=null);
            UpdateSpeech();UpdateLevel(0);Label("SpeechState",result+(failed>0?" · "+failed+" 句可校正重译":""));
        }
    }
}
}

