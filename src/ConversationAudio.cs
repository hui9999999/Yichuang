using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Yichuang {
public partial class Desktop {
    // A per-instance gate is shared with the live workers, never with file transcription.
    // It is set only around actual playback, not during model load or synthesis.
    readonly string playbackName="Local\\Yichuang.Read."+Guid.NewGuid().ToString("N");
    EventWaitHandle playbackGate;
    readonly Queue<SpeechLine> pendingSpeechAudio=new Queue<SpeechLine>();
    SpeechLine readingSentence;
    bool automaticSentence;
    int sentenceGeneration;
    void SetupSpeaking(){
        playbackGate=new EventWaitHandle(false,EventResetMode.ManualReset,playbackName);
        readerAudio.Output=(data,ct)=>{
            ct.ThrowIfCancellationRequested();playbackGate.Set();
            try{ReadEngine.Play(data,ct);}finally{playbackGate.Reset();}
        };
        var side=Get<ComboBox>("SpeakSide");PrepareMenu(side);
        SelectSpeech("SpeakSide",new[]{"双方译文","只读我方译文","只读对方译文"},speech.SpeakSide);
        side.SelectionChanged+=(o,e)=>{
            if(side.SelectedIndex<0)return;
            speech.SpeakSide=side.SelectedIndex;StopSentences();speechSave.Stop();speechSave.Start();
        };
        Get<CheckBox>("SpeakFinal").Click+=(o,e)=>{
            if(!Checked("SpeakFinal"))StopSentences();
            else if(!superTerms&&ReadPack.Super.Installed(superFolder)&&Pick("ReadMode")!=2&&!AcceptTerms())Get<CheckBox>("SpeakFinal").IsChecked=false;
            UpdateSpeaking();
        };
        On("StopVoiceLine",StopSentences);
        On("DialogueVoices",()=>OpenVoices(""));
    }
    void UpdateSpeaking(){
        if(archiveReady&&viewVoice!=null)TurnButtons();
        bool enabled=!AudioFile&&!Transcribing,auto=enabled&&Checked("SpeakFinal");
        Get<WrapPanel>("SpeechReadRow").Visibility=enabled||readingSentence!=null?Visibility.Visible:Visibility.Collapsed;
        Get<CheckBox>("SpeakFinal").Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
        Get<ComboBox>("SpeakSide").Visibility=enabled&&AudioBoth?Visibility.Visible:Visibility.Collapsed;
        Btn("StopVoiceLine").Visibility=readingSentence==null?Visibility.Collapsed:Visibility.Visible;
        var notice=Get<TextBlock>("SpeakNotice");
        notice.Visibility=enabled&&(auto||readingSentence!=null)?Visibility.Visible:Visibility.Collapsed;
        notice.Text="播放期间暂停收音，可能漏听同时说话的内容。朗读仅在本机播放。";
    }
    void StopSentences(){
        sentenceGeneration++;pendingSpeechAudio.Clear();
        if(readButton==Btn("StopVoiceLine"))StopReading();
        if(readingSentence!=null){readingSentence.Reading=readingSentence.ReadingSource=false;readingSentence.Refresh();readingSentence=null;}
        automaticSentence=false;UpdateSpeaking();
    }
    bool WantsSentence(SpeechLine line){
        if(Transcribing||AudioFile||speechPaused||speechFinishing||speechJob==null||!Checked("SpeakFinal")||!line.CanRead)return false;
        return !AudioBoth||speech.SpeakSide==0||line.Role==(speech.SpeakSide==1?"我方":"对方");
    }
    void QueueSentence(SpeechLine line){
        if(!WantsSentence(line)||quitting||readRequest!=null&&!automaticSentence)return;
        if(automaticSentence){
            // Avoid a minutes-long backlog when TTS is slower than the speakers.
            if(pendingSpeechAudio.Count>=3)pendingSpeechAudio.Dequeue();
            pendingSpeechAudio.Enqueue(line);return;
        }
        PlaySentence(line,true);
    }
    void ReadSentence(SpeechLine line,bool original=false){
        bool current=line==readingSentence&&line.ReadingSource==original;
        StopSentences();
        if(!current&&(original?line.CanReadSource:line.CanRead))PlaySentence(line,false,original);
    }
    async void PlaySentence(SpeechLine line,bool automatic,bool original=false){
        int generation=++sentenceGeneration;
        try{
            while(line!=null&&!quitting){
                var lines=original?Plan(line.Raw,line.Other,false).ToArray():Plan(line.Translation,line.Target,false).ToArray();
                if(automatic&&(readInstall!=null||readUnloading||lines.Any(x=>!x.Pack.Installed(x.Folder)||readRepair.Contains(x.Pack)||x.Pack==ReadPack.Super&&(!superTerms||x.Lang=="zh")))){
                    Get<CheckBox>("SpeakFinal").IsChecked=false;
                    SpeechProblem("自动朗读已关闭，请在模型管理中检查相应朗读模型并完成首次试听。");return;
                }
                automaticSentence=automatic;readingSentence=line;line.ReadingSource=original;line.Reading=true;line.Refresh();UpdateSpeaking();
                await PlaySequence(Btn("StopVoiceLine"),lines);
                if(generation!=sentenceGeneration)return;
                line.Reading=line.ReadingSource=false;line.Refresh();line=null;
                if(!automatic||readRequest!=null)return;
                while(pendingSpeechAudio.Count>0&&line==null){
                    var next=pendingSpeechAudio.Dequeue();if(WantsSentence(next))line=next;
                }
            }
        }catch(Exception ex){if(!quitting)SpeechProblem("朗读失败："+ex.Message);}
        finally{if(generation==sentenceGeneration&&!quitting)StopSentences();}
    }
}
}
