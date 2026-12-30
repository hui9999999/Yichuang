using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using NAudio.CoreAudioApi;

namespace Yichuang {
public partial class Desktop {
    static readonly string[] MicNames={"自动","轻声增强","嘈杂环境","原始输入"};
    static readonly string[] MicHints={
        "随音量和底噪调整，适合日常对话。",
        "更容易听到轻声和短词。若频繁误触发，请降低灵敏度。",
        "限制增益，减少风扇、键盘等背景声的干扰。",
        "不增强音量，使用原有的人声检测参数。适合自带增益的麦克风。"};
    sealed class MicChoice {
        internal string Id,Name,Label;
        public override string ToString(){return Label;}
    }
    bool loadingMics;
    AudioLane micProbe;
    string activeMic;
    void SetupMicrophone(){
        if(speech.MicProfile<0||speech.MicProfile>=MicNames.Length)speech.MicProfile=0;
        if(speech.MicSensitivity<0||speech.MicSensitivity>100)speech.MicSensitivity=50;
        Get<RadioButton>("MicMode"+speech.MicProfile).IsChecked=true;
        for(int i=0;i<MicNames.Length;i++){
            int index=i;
            Get<RadioButton>("MicMode"+i).Checked+=(s,e)=>{speech.MicProfile=index;MicChanged();};
        }
        var noise=Get<ComboBox>("MicNoise");PrepareMenu(noise);
        noise.ItemsSource=new[]{"关闭","自动 · 推荐","标准","强力"};
        if(speech.MicNoise<0||speech.MicNoise>3)speech.MicNoise=1;
        noise.SelectedIndex=speech.MicNoise;
        noise.SelectionChanged+=(s,e)=>{if(noise.SelectedIndex>=0){speech.MicNoise=noise.SelectedIndex;MicChanged();}};
        var protect=Get<CheckBox>("MicProtect");protect.IsChecked=speech.MicProtect;
        protect.Click+=(s,e)=>{speech.MicProtect=protect.IsChecked==true;MicChanged();};
        var file=Get<CheckBox>("FileNoise");file.IsChecked=speech.FileNoise;
        file.Click+=(s,e)=>{speech.FileNoise=file.IsChecked==true;SaveSpeech();};
        var auto=Get<CheckBox>("MicAuto");auto.IsChecked=speech.MicAgc;
        auto.Click+=(s,e)=>{speech.MicAgc=auto.IsChecked==true;MicChanged();};
        var slider=Get<Slider>("MicSensitivity");slider.Value=speech.MicSensitivity;
        slider.ValueChanged+=(s,e)=>{speech.MicSensitivity=(int)slider.Value;MicChanged();};
        var box=Get<ComboBox>("MicDevice");PrepareMenu(box);
        box.SelectionChanged+=(s,e)=>{
            var choice=box.SelectedItem as MicChoice;
            if(loadingMics||choice==null)return;
            speech.MicId=choice.Id;speech.MicName=choice.Name;MicChanged();
        };
        var panel=Get<Border>("MicPanel");
        panel.Visibility=Visibility.Visible;
        panel.IsVisibleChanged+=(o,e)=>{if(panel.IsVisible&&micProbe==null&&speechJob==null)LoadMics();};
        On("MicRefresh",LoadMics);On("MicTest",()=>TestMicrophone());
        panel.IsVisibleChanged+=(s,e)=>{if(!panel.IsVisible)StopMicTest();};
        w.StateChanged+=(s,e)=>{if(w.WindowState==WindowState.Minimized)StopMicTest();};
    }
    void LoadMics(){
        if(micProbe!=null)return;
        var choices=new List<MicChoice>();
        string status=null,defaultName=null;
        try{
#if TESTING
            if(liveSample!=null){defaultName="离线测试";choices.Add(new MicChoice{Id="test",Name="离线测试",Label="离线测试"});}
            else
#endif
            using(var devices=new MMDeviceEnumerator()){
                foreach(var device in devices.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active)){
                    using(device)choices.Add(new MicChoice{Id=device.ID,Name=device.FriendlyName,Label=device.FriendlyName});
                }
                if(choices.Count!=0)using(var d=devices.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Console))defaultName=d.FriendlyName;
                else status="没有可用的麦克风，请连接设备后刷新。";
            }
        }catch(Exception){status="未能读取全部设备，请检查 Windows 声音设置后刷新。";}
        choices.Insert(0,new MicChoice{Label="跟随系统"+(defaultName==null?"":" · "+defaultName)});
        var current=choices.FirstOrDefault(c=>string.Equals(c.Id,speech.MicId,StringComparison.OrdinalIgnoreCase));
        if(current==null){
            current=new MicChoice{Id=speech.MicId,Name=speech.MicName,Label="不可用 · "+speech.MicName};
            choices.Add(current);status="所选设备已断开，请重新选择麦克风或刷新。";
        }
        loadingMics=true;
        try{var box=Get<ComboBox>("MicDevice");box.ItemsSource=choices;box.SelectedItem=current;}
        finally{loadingMics=false;}
        ResetMicMeter(status);
    }
    void MicChanged(){
        speechSave.Stop();speechSave.Start();RefreshMic(false);ResetMicMeter(null);
    }
    void ShowMicSummary(string name){
        activeMic=name;
        var text=Get<TextBlock>("MicSummary");
        text.Text=MicNames[speech.MicProfile]+" · "+(name??speech.MicName??"跟随系统麦克风");text.ToolTip=text.Text;
    }
    void ResetMicMeter(string status){
        Get<ProgressBar>("MicMeter").Value=0;
        Get<TextBlock>("MicCompare").Visibility=Visibility.Collapsed;
        Label("MicStatus",status??"测试 15 秒，仅检测人声，不保存录音。");
    }
    void RefreshMic(bool busy){
        bool testing=micProbe!=null;
        Get<StackPanel>("MicSection").Visibility=AudioMic||AudioBoth?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("MicControls").IsEnabled=!busy&&!testing;
        Get<Grid>("MicTuning").Visibility=speech.MicProfile==3?Visibility.Collapsed:Visibility.Visible;
        Get<DockPanel>("NoiseTuning").Visibility=Get<Grid>("MicTuning").Visibility;
        Get<CheckBox>("MicProtect").IsEnabled=speech.MicNoise!=0;
        Btn("MicTest").Content=testing&&!comparing?"停止测试":"测试麦克风";
        Btn("MicTest").IsEnabled=!busy&&!comparing;
        Label("MicSenseValue",speech.MicSensitivity.ToString());
        Label("MicHint",busy?"结束本次听译后可以调整收音设置。":MicHints[speech.MicProfile]);
        ShowMicSummary(busy||testing?activeMic:null);
    }
    void ConfigureMic(ProcessStartInfo start){
        start.EnvironmentVariables["YICHUANG_MIC_NOISE"]=speech.MicNoise.ToString();
        start.EnvironmentVariables["YICHUANG_MIC_PROTECT"]=speech.MicProtect?"1":"0";
        start.EnvironmentVariables["YICHUANG_MIC_DEVICE"]=speech.MicId??"";
        start.EnvironmentVariables["YICHUANG_MIC_MODE"]=speech.MicProfile.ToString();
        start.EnvironmentVariables["YICHUANG_MIC_SENS"]=speech.MicSensitivity.ToString();
        start.EnvironmentVariables["YICHUANG_MIC_AGC"]=speech.MicAgc?"1":"0";
    }
    static string CaptureStatus(string[] fields,AudioLane channel){
        string flag=fields.Length>4?fields[4]:"0";
        bool gained=fields.Length>=8&&int.Parse(fields[7])>=3;
        return channel.Status=flag=="1"?"正在朗读，暂停收音":flag=="2"?"没有输入，请检查麦克风或静音开关":
            flag=="4"?"已过滤疑似敲击声":fields[3]=="1"?"检测到人声":DateTime.UtcNow<channel.UnclearUntil?"未能听清，请再说一次":
            flag=="3"?(gained?"声音较轻，已增强":"声音较轻"):"等待人声";
    }
    string CombinedStatus(){
        return string.Join("  ·  ",audioLanes.Select(a=>(a.Mic?"我方：":"对方：")+(a.Status??"准备中")));
    }
    void ShowMicLevel(string[] fields,string status){
        if(fields.Length<8||!Get<Border>("MicPanel").IsVisible)return;
        int db=int.Parse(fields[5]),output=int.Parse(fields[6]);
        Get<ProgressBar>("MicMeter").Value=Math.Max(0,Math.Min(100,(output+72)*100/72));
        var comparison=Get<TextBlock>("MicCompare");
        comparison.Visibility=fields.Length>=12&&fields[4]!="1"?Visibility.Visible:Visibility.Collapsed;
        if(comparison.IsVisible)comparison.Text=fields[8]=="0"?"降噪不可用，已回退至原声":
            "原声 "+fields[9]+"  /  降噪后 "+fields[10]+" dBFS  ·  人声概率 "+fields[11]+"%";
        Label("MicStatus",status+"  ·  "+(db<=-100?"静音":db+" → "+output+" dBFS"));
    }
    void StopMicTest(){
        if(micProbe!=null){probeCancelled=true;if(comparing)micProbe.Abort();else micProbe.Send("finish");}
        if(comparisonShown){comparisonShown=false;ResetMicMeter(null);}
    }
    bool comparisonShown;
    // Meter mode never transcribes. The separate one-shot comparison bypasses
    // the normal translation, caption, auto-read and history handlers.
    async void TestMicrophone(bool compare=false){
        if(micProbe!=null){StopMicTest();return;}
        if(speechJob!=null||speechDownload!=null||quitting)return;
        comparing=compare;probeCancelled=comparisonShown=false;
        var m=compare&&SelectedSpeech.FastLive&&SelectedSpeech.Installed?SelectedSpeech:SpeechModel.All[0];
        var start=new ProcessStartInfo(Path.Combine(SpeechModel.Root,"Yichuang.Speech.exe"),compare?"mic "+m.Id+" auto 2":"meter "+m.Id+" auto 1"){
            WorkingDirectory=SpeechModel.Root,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        string sample="";
#if TESTING
        if(liveSample!=null){start.Arguments=compare?"mic-replay "+m.Id+" auto 2":"meter-replay "+m.Id+" auto 1";sample=SpeechArg(liveSample);}
#endif
        if(!string.IsNullOrEmpty(playbackName))start.EnvironmentVariables["YICHUANG_PLAYBACK_GATE"]=playbackName;
        ConfigureMic(start);ConfigureEnglish(start,compare);
        var lane=micProbe=new AudioLane{Child=new Process{StartInfo=start},Mic=true};
        string result=null;bool detected=false,started=false,filtered=false,fallback=false;
        var timeout=Task.Delay(compare?23000:15000);
        bool unavailable=false;
        try{
            UpdateSpeech();ResetMicMeter("正在打开麦克风…");
            lane.Child.Start();started=true;lane.Child.BeginErrorReadLine();
            lane.Send(SpeechArg(m.Folder));lane.Send(sample);
            while(!timeout.IsCompleted){
                var packet=lane.Child.StandardOutput.ReadLineAsync();
                if(await Task.WhenAny(packet,timeout)!=packet){lane.Send("finish");break;}
                string line=await packet;
                if(line==null)throw new IOException("测试组件已退出，请检查设备和语音组件。");
                var fields=line.Split(' ');
                if(fields[0]=="review-unavailable"){unavailable=true;continue;}
                if(fields[0]=="comparison"&&fields.Length>=5){result=ComparisonText(fields,unavailable,fallback);comparisonShown=true;break;}
                if(fields[0]=="done")break;
                if(fields[0]=="error")throw new IOException(SpeechText(fields[1]));
                if(fields[0]=="ready"&&fields.Length>2)ShowMicSummary(SpeechText(fields[2]));
                if(fields[0]!="level")continue;
                detected|=fields[3]=="1";
                filtered|=fields[4]=="4";
                fallback|=fields.Length>=12&&fields[8]=="0"&&fields[4]!="1";
                var state=CaptureStatus(fields,lane);
                ShowMicLevel(fields,compare?(detected?"正在对比，请稍候…":"请说一句英语 · 最多 15 秒，不保存录音"):state);
            }
            if(compare)result=result??"未获取对比结果，请再说一句短语。";
            else result=fallback?"降噪不可用，已回退至原声。":filtered?"测试结束，已过滤疑似敲击声。":detected?"测试结束，已检测到人声。":"未检测到人声，请核对设备或试试轻声增强。";
        }catch(Exception ex){result="测试失败，请检查输入设备和麦克风权限。"+ex.Message;}
        try{
            if(started){lane.Send("finish");if(!await Task.Run(()=>lane.Child.WaitForExit(750)))lane.Abort();}
        }catch(InvalidOperationException){lane.Abort();}
        finally{
            lane.Child.Dispose();micProbe=null;comparing=false;
            if(probeCancelled){result=null;comparisonShown=false;}
            if(!quitting){UpdateSpeech();ResetMicMeter(result);}
        }
    }
}
}
