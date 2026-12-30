using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Yichuang {
public partial class Desktop {
    void SetupOral(){
        if(speech.OralMode<0||speech.OralMode>2)speech.OralMode=1;
        Get<RadioButton>("OralMode"+speech.OralMode).IsChecked=true;
        Get<CheckBox>("SmartPause").IsChecked=speech.SmartPause;
        Get<CheckBox>("KeepSpeechRaw").IsChecked=speech.KeepRaw;
        for(int i=0;i<3;i++){
            int id=i;
            Get<RadioButton>("OralMode"+i).Checked+=(o,e)=>{speech.OralMode=id;SpeechChanged();};
        }
        Get<CheckBox>("SmartPause").Click+=(o,e)=>{speech.SmartPause=Checked("SmartPause");SpeechChanged();};
        Get<CheckBox>("KeepSpeechRaw").Click+=(o,e)=>{speech.KeepRaw=Checked("KeepSpeechRaw");SpeechChanged();};
    }
    void RefreshOral(bool busy){
        Get<Border>("OralModes").IsEnabled=!busy&&!Transcribing;
        var options=Get<WrapPanel>("OralOptions");
        options.Visibility=Transcribing||speech.OralMode==0?Visibility.Collapsed:Visibility.Visible;
        options.IsEnabled=!busy;
        Label("OralHint",Transcribing?"仅转写始终保留识别原文，不进行口语整理。":
            speech.OralMode==0?"按识别片段直接翻译，不合并停顿，也不清理口吃。":
            speech.OralMode==1?"清理中英文里明显的口吃和填充词，保留强调和否定。":
            "在自然口语的基础上，处理明确的改口，如“三点，不对，四点”。重要信息请核对原文。");
    }
    string PrepareSpoken(string text,string target){
        string result=SpokenText.Clean(text,speech.OralMode);
        if(result!=text&&engine.Vocabulary.Resolve(text,target).Words.Any(word=>!Documents.HasTerm(result,word)))return text;
        return result;
    }
    void ShowWaitingTurn(){
        if(AudioFile||speechPaused||liveLine!=null||quitting)return;
        var waiting=audioLanes.Select(a=>a.Turns.Pending).Where(x=>x!=null).ToArray();
        Get<StackPanel>("LivePreview").Visibility=waiting.Length>0?Visibility.Visible:Visibility.Collapsed;
        if(waiting.Length==0)return;
        Label("LiveRaw",string.Join("\n",waiting.Select(x=>x.Caption(x.Raw))));
        Get<TextBlock>("LiveTranslation").Visibility=Visibility.Visible;
        Label("LiveTranslation","等待后半句…");
    }
}
}
