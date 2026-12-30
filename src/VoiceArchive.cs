using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Yichuang {
public partial class Desktop {
    string voiceFile=Path.Combine(Bridge.Folder,"speech-history.db");
    readonly DispatcherTimer saveTurns=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    readonly DispatcherTimer expireTurns=new DispatcherTimer{Interval=TimeSpan.FromHours(6)};
    readonly HashSet<SpeechLine> dirtyTurns=new HashSet<SpeechLine>();
    readonly int[] keepDays={7,30,90,180,365,0};
    bool? keepVoice;
    int daysVoice;
    VoiceSession recording;
    long recentVoice,sequenceVoice;
    Task writeTurns=Task.FromResult(0);
    bool failedTurns,changingRetention;
    long ActiveVoice{get{return recording==null?0:recording.Id;}}
    // All writes are serialized. No worker ever waits on the dispatcher, including on exit.
    Task WriteVoice(Action<VoiceDb> work){
        string file=voiceFile;
        return writeTurns=writeTurns.ContinueWith(previous=>{
            if(previous.IsFaulted){var observed=previous.Exception;}
            using(var db=new VoiceDb(file))work(db);
        },CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
    }
    void SetupVoiceArchive(Preferences p){
        keepVoice=isolated?(bool?)false:p.SaveVoiceHistory;
        if(isolated)voiceFile=null;
        daysVoice=keepDays.Contains(p.VoiceDays)?p.VoiceDays:90;
        var days=Get<ComboBox>("VoiceDays");PrepareMenu(days);
        SelectSpeech("VoiceDays",new[]{"7 天","30 天","90 天","180 天","365 天","永久保留"},Array.IndexOf(keepDays,daysVoice));
        days.SelectionChanged+=(o,e)=>{
            if(changingRetention||days.SelectedIndex<0)return;
            int next=keepDays[days.SelectedIndex];changingRetention=true;
            try{
                if(next>0&&(daysVoice==0||daysVoice>next)&&File.Exists(voiceFile)&&!ConfirmDialog("缩短语音历史保存期限？","超过 "+next+" 天的未收藏会话将被删除，收藏会话保留。","确认更改",destructive:true))return;
                if(SavePreference(x=>x.VoiceDays=next)){daysVoice=next;RefreshVoicePolicy();MaintainVoice();}
            }finally{days.SelectedIndex=Array.IndexOf(keepDays,daysVoice);changingRetention=false;}
        };
        Get<CheckBox>("VoiceSave").Click+=(o,e)=>SetVoicePolicy(Checked("VoiceSave"));
        Get<CheckBox>("VoicePrivate").Click+=(o,e)=>RefreshVoicePolicy();
        On("VoiceManage",OpenVoicePage);
        Action policy=()=>{
            bool voice=Get<RadioButton>("PolicyVoice").IsChecked==true;
            Get<Border>("PolicyVoicePanel").Visibility=ShowIf(voice);
            Get<Border>("PolicyRegularPanel").Visibility=ShowIf(!voice);
            var panel=Get<Border>(voice?"PolicyVoicePanel":"PolicyRegularPanel");Reveal(panel,false);
            panel.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{if(panel.IsVisible)panel.BringIntoView();}));
        };
        Get<RadioButton>("PolicyVoice").Checked+=(o,e)=>policy();
        Get<RadioButton>("PolicyRegular").Checked+=(o,e)=>policy();
        On("VoicePrivacy",()=>{Page(5);Get<RadioButton>("PrefTab0").IsChecked=true;Get<RadioButton>("PolicyVoice").IsChecked=true;w.Dispatcher.BeginInvoke(new Action(()=>Get<ScrollViewer>("PrefScroll").ScrollToBottom()));});
        Get<StackPanel>("PrefBody0").IsVisibleChanged+=(o,e)=>{if((bool)e.NewValue)MaintainVoice();};
        saveTurns.Tick+=async(o,e)=>{if(recording!=null&&writeTurns.IsCompleted&&(dirtyTurns.Count!=0||failedTurns))await SaveVoiceBatch(false);};
        expireTurns.Tick+=(o,e)=>MaintainVoice();
        SetupVoiceBrowse();RefreshVoicePolicy();
        if(!isolated){expireTurns.Start();MaintainVoice();}
    }
    void RefreshVoicePolicy(){
        Get<CheckBox>("VoiceSave").IsChecked=keepVoice==true;
        Get<CheckBox>("VoiceSave").IsEnabled=Get<ComboBox>("VoiceDays").IsEnabled=speechJob==null;
        Get<CheckBox>("VoicePrivate").IsEnabled=speechJob==null;
        Get<CheckBox>("VoicePrivate").Visibility=keepVoice==false?Visibility.Collapsed:Visibility.Visible;
        string days=daysVoice==0?"永久保留":"保留 "+daysVoice+" 天";
        Label("VoicePolicy",keepVoice==null?"首次开始时询问是否保存文字，不保存录音。":keepVoice==true?"仅文字 · 本机加密 · "+days+"，收藏不过期。":"不保存新会话。可在偏好设置中开启。 ");
        if(Checked("VoicePrivate"))Label("VoicePolicy","本次不写入历史，不改变翻译服务。");
    }
    bool SetVoicePolicy(bool value){
        if(!SavePreference(x=>x.SaveVoiceHistory=value)){RefreshVoicePolicy();return false;}
        keepVoice=value;Get<CheckBox>("VoicePrivate").IsChecked=false;RefreshVoicePolicy();return true;
    }
    bool AskVoicePolicy(){
        if(keepVoice!=null||Checked("VoicePrivate"))return true;
        var d=Prompt(w,"保存语音会话到本机？","保存文字与时间轴，按当前 Windows 用户加密，不保存录音。关闭“保留识别原文”时，整理前的原话不会写入历史。\n\n"+(daysVoice==0?"会话永久保留。":"普通会话保留 "+daysVoice+" 天，收藏不过期。")+"可在偏好设置中修改。","保存文字").Alternative("不保存");
        var choice=d.Show();return (choice==DialogChoice.Primary||choice==DialogChoice.Secondary)&&SetVoicePolicy(choice==DialogChoice.Primary);
    }
    async void MaintainVoice(){
        if(!File.Exists(voiceFile)){Label("VoiceStorage","还没有保存的会话");return;}
        int days=daysVoice,n=0;long active=ActiveVoice;
        try{
            await WriteVoice(db=>{db.Expire(days,active);n=db.Count();});
            if(!quitting)Label("VoiceStorage",n+" 场会话  ·  "+(new FileInfo(voiceFile).Length/1048576.0).ToString("0.00")+" MB");
        }catch(Exception ex){if(!quitting)Label("VoiceStorage","读取失败："+ex.Message);}
    }
    void BeginVoice(ModelProfile model){
        recording=null;recentVoice=sequenceVoice=0;dirtyTurns.Clear();failedTurns=false;RefreshVoicePolicy();
        if(keepVoice!=true||Checked("VoicePrivate")){Label("VoiceSaved","本次不保存");return;}
        string origin=AudioFile?"音视频文件":AudioBoth?"双方声音":AudioMic?"麦克风":"系统声音";
        string langs=Dialogue?ConversationLanguage.Short(speech.LeftLanguage)+" ⇄ "+ConversationLanguage.Short(speech.RightLanguage):
            Get<ComboBox>("SpeechLanguage").Text+(Transcribing?"":" → "+Engine.Languages[speech.Target]);
        string name=AudioFile?Path.GetFileNameWithoutExtension(speechFile):Transcribing?origin+"转写":Dialogue?langs+(AudioBoth?" 语音会议":" 双向对话"):origin+"听译";
        recording=new VoiceSession{Id=DateTime.UtcNow.Ticks,Title=name,Source=origin,Languages=langs,Model=Transcribing?"仅转写":model.Label,Recognizer=SelectedSpeech.Title};
        Label("VoiceSaved","仅保存文字");saveTurns.Start();
    }
    void TrackTurn(SpeechLine line){
        if(recording==null)return;
        if(line.ArchiveKey==0){line.ArchiveKey=++sequenceVoice;recording.Count++;}
        recording.Duration=Math.Max(recording.Duration,line.End);
        dirtyTurns.Add(line);
    }
    Task CommitTurns(bool final){
        var h=recording;h.Closed=final;
        h.Preview=speechRows.First().Raw;
        if(h.Preview.Length>120)h.Preview=h.Preview.Substring(0,120);

        if(!AudioFile)h.Duration=Math.Max(h.Duration,speechTime.ElapsedMilliseconds);
        else if(final&&duration>0&&Get<ProgressBar>("SpeechProgress").Value>=100)h.Duration=Math.Max(h.Duration,duration);
        var meta=h.Copy();var entries=dirtyTurns.Select(x=>new VoiceEntry(x)).ToArray();dirtyTurns.Clear();
        return WriteVoice(db=>db.Save(meta,entries,true));
    }
    async Task SaveVoiceBatch(bool final){
        if(recording==null||recording.Count==0)return;
        var h=recording;
        try{
            if(final){try{await writeTurns;}catch{failedTurns=true;}}
            if(h!=recording||quitting)return;
            if(failedTurns)dirtyTurns.UnionWith(speechRows);
            await CommitTurns(final);
            if(h==recording){failedTurns=false;Label("VoiceSaved",final?"已保存到历史会话":"已自动保存");}
        }catch(Exception ex){if(h==recording){failedTurns=true;Label("VoiceSaved","保存失败，请手动导出");SpeechProblem("语音历史："+ex.Message);}}
    }
    async Task FinishVoice(){
        saveTurns.Stop();await SaveVoiceBatch(true);
        if(recording!=null&&recording.Count>0&&!failedTurns)recentVoice=recording.Id;
        if(speechRows.Count==0)Label("VoiceSaved","");
        recording=null;dirtyTurns.Clear();Get<CheckBox>("VoicePrivate").IsChecked=false;
        if(!quitting&&ArchiveVisible&&viewVoice==null)SearchVoices();
    }
    void CloseVoiceArchive(){
        saveTurns.Stop();expireTurns.Stop();CancelVoiceTasks();
        try{
            if(recording!=null&&recording.Count>0){
                try{writeTurns.GetAwaiter().GetResult();}catch{failedTurns=true;}
                if(failedTurns)dirtyTurns.UnionWith(speechRows);
                CommitTurns(false).GetAwaiter().GetResult();
            }
            else writeTurns.GetAwaiter().GetResult();
        }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
        recording=null;
    }
    async void UpdatedTurn(SpeechLine line){
        if(recording!=null&&speechRows.Contains(line)){TrackTurn(line);return;}
        if(recentVoice==0||!speechRows.Contains(line))return;
        long id=recentVoice;var change=new VoiceEntry(line);bool first=speechRows.First()==line;
        try{
            await WriteVoice(db=>{
                var h=db.Header(id);if(h==null)return;
                if(first)h.Preview=change.Raw;
                db.Save(h,new[]{change},false);
            });
        }catch(Exception ex){SpeechProblem("未保存校正："+ex.Message);}
    }
}
}
