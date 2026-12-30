using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace Yichuang {
public partial class Desktop {
    SpeechModel EnglishModel {get{return SpeechModel.ById(speech.EnglishModel==2?"small":"base");}}
    bool fetchingReview,comparing,probeCancelled;
    void SetupEnglishReview(){
        if(!speech.ReviewWords)speech.ReviewMode=0;
        if(speech.ReviewMode<0||speech.ReviewMode>2)speech.ReviewMode=1;
        if(speech.EnglishModel!=2)speech.EnglishModel=1;
        var policy=Get<ComboBox>("ReviewMode");PrepareMenu(policy);
        policy.ItemsSource=new[]{"极速 · 仅主模型","智能 · 推荐","精准 · 多路复核"};policy.SelectedIndex=speech.ReviewMode;
        var model=Get<ComboBox>("ReviewModel");PrepareMenu(model);
        model.ItemsSource=new[]{"Whisper Base","Whisper Small"};model.SelectedIndex=speech.EnglishModel-1;
        var context=Get<CheckBox>("ReviewContext");context.IsChecked=speech.ReviewContext;
        var terms=Get<CheckBox>("ReviewTerms");terms.IsChecked=speech.ReviewTerms;
        Action save=()=>{
            if(policy.SelectedIndex<0||model.SelectedIndex<0)return;
            speech.ReviewMode=policy.SelectedIndex;speech.ReviewWords=speech.ReviewMode!=0;
            speech.EnglishModel=model.SelectedIndex+1;speech.ReviewContext=context.IsChecked==true;speech.ReviewTerms=terms.IsChecked==true;
            RefreshEnglish(false);SaveSpeech();
        };
        policy.SelectionChanged+=(o,e)=>save();model.SelectionChanged+=(o,e)=>save();
        context.Click+=(o,e)=>save();terms.Click+=(o,e)=>save();
        On("ReviewInstall",()=>ManageSpeechModel(EnglishModel,true));
        On("ReviewCompare",()=>TestMicrophone(true));
    }
    void RefreshEnglish(bool busy){
        bool testing=micProbe!=null,enabled=speech.ReviewWords;
        var model=EnglishModel;
        Get<ComboBox>("ReviewMode").IsEnabled=!busy&&!testing;
        Get<ComboBox>("ReviewModel").IsEnabled=enabled&&!busy&&!testing;
        Get<WrapPanel>("ReviewFlags").Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
        Get<WrapPanel>("ReviewFlags").IsEnabled=!busy&&!testing;
        var install=Btn("ReviewInstall");
        install.Visibility=enabled&&(!model.Installed||fetchingReview)?Visibility.Visible:Visibility.Collapsed;
        install.IsEnabled=fetchingReview||!busy&&!testing;
        install.Content=fetchingReview?"暂停下载":model.Resumable?"继续下载":"下载 · "+model.SizeMB+" MB";
        Label("ReviewHint",!enabled?"仅用主模型，不复核短句。":!SelectedSpeech.FastLive?"当前主模型已是 Whisper。切回 Paraformer 或 SenseVoice 可启用双模型复核。":
            !model.Installed?"未安装复核模型，暂用 "+SelectedSpeech.Title+" 复听。下载后自动启用，不上传音频。":
            (speech.ReviewMode==1?"短词和可疑混合短句由 Whisper 复听。":"对较长短语同时复核原声和降噪音频。")+"仅限麦克风自动或英语，候选需点选。空闲 90 秒释放。");
        Btn("ReviewCompare").IsEnabled=!busy&&(!testing||comparing);
        Btn("ReviewCompare").Content=testing&&comparing?"停止对比":"识别对比";
        Btn("ReviewCompare").ToolTip="主动测试一句英语，比较原声与降噪。仅本机处理，不翻译、不保存。";
    }
    void ConfigureEnglish(ProcessStartInfo start,bool compare){
        var env=start.EnvironmentVariables;var model=EnglishModel;
        env["YICHUANG_COMPARE"]=compare?"1":"0";
        env["YICHUANG_REVIEW_MODE"]=speech.ReviewMode.ToString();
        env["YICHUANG_REVIEW_CONTEXT"]=speech.ReviewContext?"1":"0";
        env["YICHUANG_REVIEW_MODEL"]=model.Installed?model.Id:"";
        env["YICHUANG_REVIEW_FOLDER"]=model.Folder;
    }
    // A result can arrive while smart punctuation still holds the turn. Never
    // attach it to a merged turn, a different lane or a manually edited row.
    void AcceptEnglish(AudioLane lane,string[] f){
        if(!lane.Mic||!lane.Review||f.Length<5)return;
        int id;if(!int.TryParse(f[1],out id))return;
        SpeechLine line;
        if(!lane.ReviewRows.TryGetValue(id,out line))return;
        lane.ReviewRows.Remove(id);
        if(line.WordSource==null||line.Raw!=SpeechText(f[2])||line.Correcting||line.Reversing||
            (line!=lane.Turns.Pending&&!speechRows.Contains(line)))return;
        SetAcousticChoices(line,SpeechText(f[3]),SpeechText(f[4]));
        if(line.EnglishRaw==null&&line.EnglishClean==null&&!(line.ReviewAgrees&&line.Cues!=null))return;
        bool remember=line.RememberWord;
        ReviewChoices(line);line.RememberWord=remember;line.Refresh();
    }
    static void SetAcousticChoices(SpeechLine line,string raw,string clean){
        // Agreement is evidence too. Candidate() intentionally removes duplicates.
        line.ReviewAgrees=string.Equals(line.WordSource,ShortWords.Token(raw),StringComparison.OrdinalIgnoreCase)&&
            string.Equals(line.WordSource,ShortWords.Token(clean),StringComparison.OrdinalIgnoreCase);
        line.EnglishRaw=ReviewPolicy.Candidate(line.WordSource,raw);
        line.EnglishClean=ReviewPolicy.Candidate(line.WordSource,clean);
        // Keep a stable display spelling when an acoustic result agrees with
        // an existing suggestion. Its provenance now becomes Whisper.
        string hint=ShortWords.Confusion(line.WordSource);
        if(string.Equals(hint,line.EnglishRaw,StringComparison.OrdinalIgnoreCase))line.EnglishRaw=hint;
        if(string.Equals(hint,line.EnglishClean,StringComparison.OrdinalIgnoreCase))line.EnglishClean=hint;
    }
    string ComparisonText(string[] f,bool unavailable,bool fallback){
        string primary=SelectedSpeech.FastLive&&SelectedSpeech.Installed?SelectedSpeech.Title:SpeechModel.All[0].Title;
        Func<int,string> show=i=>fallback&&(i==2||i==4)?"降噪不可用":string.IsNullOrEmpty(f[i])?"未识别":SpeechText(f[i]);
        return primary+"   原声："+show(1)+"   /   降噪："+show(2)+"\n"+EnglishModel.Title+
            (unavailable?"   加载失败，请重新安装模型":EnglishModel.Installed?"   原声："+show(3)+"   /   降噪："+show(4):"   未安装，可在语音设置下载");
    }
}
}
