using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Yichuang {
public partial class Desktop {
    // Speculative state is deliberately outside speechRows. Only a VAD final
    // creates a transcript row, even if the recognizer revises every word.
    SpeechLine liveLine;
    string queuedPhrase,requestedPhrase;
    CancellationTokenSource draftStop;
    Task draftTask=Task.FromResult(0);
    int latencyCount,previewCount;
    long latencyTotal;
    bool slowing;
    int LiveMode{get{return SelectedSpeech.FastLive&&!AudioFile&&!AudioBoth?speech.Speed:2;}}
    void SetupLiveMode(){
        if(speech.Speed<0||speech.Speed>2)speech.Speed=1;
        Get<RadioButton>("LiveMode"+speech.Speed).IsChecked=true;
        for(int i=0;i<3;i++){
            int id=i;
            Get<RadioButton>("LiveMode"+i).Checked+=(s,e)=>{speech.Speed=id;SpeechChanged();};
        }
    }
    void RefreshLiveMode(bool busy){
        var row=Get<WrapPanel>("SpeechModeRow");
        row.Visibility=AudioFile||AudioBoth||!SelectedSpeech.FastLive?Visibility.Collapsed:Visibility.Visible;
        if(AudioFile||Transcribing)Get<TextBlock>("SpeechLatency").Visibility=Visibility.Collapsed;
        row.IsEnabled=!busy;
        Label("LiveModeHint",Transcribing?(speech.Speed==2?"停顿后显示完整原文":"边听边显示，停顿后校正"):speech.Speed==0?"尽早出字，句尾可能调整":speech.Speed==1?"边听边译，停顿后校正":"等语句完整后再翻译");
    }
    // Count from the estimated onset in the capture callback, not API send time.
    void FirstCaption(SpeechLine line,string text){
        if(line.Onset<=0||line.FirstMs>0||speechPaused||string.IsNullOrWhiteSpace(text)||!text.Any(char.IsLetterOrDigit))return;
        long ms=(Stopwatch.GetTimestamp()-line.Onset)*1000/Stopwatch.Frequency;
        if(ms<1)return;
        line.FirstMs=ms;latencyTotal+=ms;latencyCount++;
        if(line==liveLine)previewCount++;
        var label=Get<TextBlock>("SpeechLatency");label.Visibility=Visibility.Visible;
        label.Text="首译 "+(ms/1000.0).ToString("0.0")+" 秒";
        label.ToolTip="从语音起点到首段译文显示的估计时间，含识别与排队。\n本次平均 "+(latencyTotal/1000.0/latencyCount).ToString("0.0")+" 秒，共 "+latencyCount+" 句。";
    }
    static int CommonText(string a,string b){
        int n=0;if(a==null||b==null)return n;
        while(n<a.Length&&n<b.Length&&a[n]==b[n])n++;
        if(n>0&&char.IsHighSurrogate(a[n-1]))n--;
        return n;
    }
    // SenseVoice often emits artificial sentence punctuation at a window edge.
    // In balanced mode prefer confirmed words and stop before a dangling function word.
    internal static string LivePhrase(string before,string now,bool fast){
        string value=now.Trim().TrimEnd('。','！','？','!','?',',','，','、','.','…').TrimEnd();
        if(!fast&&!string.IsNullOrEmpty(before)){
            int stable=CommonText(before,value);
            if(stable<value.Length&&stable>0){
                if(stable>=3&&Regex.IsMatch(value.Substring(stable),@"^[\u3040-\u30ff\u3400-\u9fff\uac00-\ud7af]"))value=value.Substring(0,stable);
                else if(stable>=3){
                    int cut=value.LastIndexOf(' ',stable);
                    if(cut>0)value=value.Substring(0,cut);
                }
            }
        }
        value=Regex.Replace(value,@"(?:\s+(?:a|an|the|of|to|with|for|and|or|in|on|at|that))+$","",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant).Trim();
        if(!Regex.IsMatch(value,@"\p{L}"))return "";
        bool cjk=Regex.IsMatch(value,@"[\u3040-\u30ff\u3400-\u9fff\uac00-\ud7af]");
        if(cjk)return value.Length>=(fast?2:3)?value:"";
        return value.Length>=(fast?4:6)&&(value.Contains(" ")||value.Length>=8)?value:"";
    }
    void RenderLive(){
        var line=liveLine;if(line==null||speechPaused||quitting)return;
        Get<StackPanel>("LivePreview").Visibility=Visibility.Visible;
        Label("LiveRaw",line.Raw);Get<TextBlock>("LiveTranslation").Visibility=Transcribing?Visibility.Collapsed:Visibility.Visible;
        Label("LiveTranslation",line.Draft??"正在听译…");
        if(SpeechDesktopVisible)UpdateSpeechMini(line);
        if(line.Draft!=null){
            ShowSpeechLine(line);FirstCaption(line,line.Draft);
        }else if(CaptionContent==2||CaptionContent==0&&(speechShown==null||speechShown==line||speechPreview))ShowSpeechLine(line);
    }
    void LivePacket(int sequence,long tick,string raw,ModelProfile model,string lang,CancellationToken ct,SpokenBuffer turns){
        if(speechPaused||speechFinishing||LiveMode==2||quitting||ct.IsCancellationRequested)return;
        if(liveLine==null||liveLine.Sequence!=sequence){
            ClearLive(false);liveLine=new SpeechLine{Onset=tick,Sequence=sequence,Target=lang};
        }
        raw=raw.Trim();
        var destination=DirectionForSpeech(raw,lang);
        if(turns.CanJoin(raw,destination,speech.OralMode))raw=SpokenText.Join(turns.Pending.Input,raw);
        if(!Transcribing)raw=PrepareSpoken(raw,destination);
        if(liveLine.DraftSource!=null&&!raw.StartsWith(liveLine.DraftSource,StringComparison.OrdinalIgnoreCase)){
            liveLine.Draft=liveLine.DraftSource=requestedPhrase=null;liveLine.Stable=0;
        }
        string phrase=LivePhrase(liveLine.Raw,raw,speech.Speed==0);
        if(liveLine.Target!=destination){liveLine.Draft=liveLine.DraftSource=requestedPhrase=null;liveLine.Stable=0;}
        liveLine.Target=destination;liveLine.Raw=raw;RenderLive();
        if(Transcribing)return;
        queuedPhrase=phrase==requestedPhrase||phrase.Length==0?null:phrase;
        PumpDraft(model,lang,ct);
    }
    void PumpDraft(ModelProfile model,string lang,CancellationToken ct){
        if(liveLine!=null&&draftTask.IsCompleted&&queuedPhrase!=null&&speechPending==0&&!ct.IsCancellationRequested)
            draftTask=DraftLoop(liveLine,model,lang,ct);
    }
    // A single speculative request plus one replaceable slot. Finals own the lane
    // as soon as VAD closes the segment. No speculative retries or paid fallback.
    async Task DraftLoop(SpeechLine line,ModelProfile model,string lang,CancellationToken ct){
        using(var stop=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            draftStop=stop;
            try{
                while(line==liveLine&&queuedPhrase!=null&&speechPending==0&&!speechPaused&&!speechFinishing){
                    string phrase=requestedPhrase=queuedPhrase;queuedPhrase=null;
                    var timer=Stopwatch.StartNew();
                    var direction=line.Target;
                    var translated=await engine.SpeechDraft(model,phrase,direction,stop.Token);
                    if(stop.IsCancellationRequested||line!=liveLine)return;
                    // A newer ASR revision can correct the beginning, not just extend it.
                    if(direction==line.Target&&!string.IsNullOrWhiteSpace(translated)&&!quitting&&line.Raw.StartsWith(phrase,StringComparison.OrdinalIgnoreCase)){
                        line.Stable=CommonText(line.Draft,translated);line.Draft=translated;line.DraftSource=phrase;
                        RenderLive();
                    }
                    // Avoid a continuous stream of work when inference is slower than ASR.
                    int period=Math.Max(model.Local?(speech.Speed==0?380:650):1100,(int)Math.Min(1700,timer.ElapsedMilliseconds*1.3));
                    int wait=period-(int)timer.ElapsedMilliseconds;
                    if(wait>0)await Task.Delay(wait,stop.Token);
                }
            }catch(OperationCanceledException){}
            catch(Exception ex){Debug.WriteLine("Live preview skipped: "+ex.GetType().Name);}
            finally{if(draftStop==stop)draftStop=null;}
        }
    }
    void ClearLive(bool final){
        queuedPhrase=requestedPhrase=null;
        if(draftStop!=null)draftStop.Cancel();
        if(liveLine!=null&&!final){
            if(speechShown==liveLine)HideSpeechOverlay();
            DiscardMiniDraft(liveLine);
        }
        liveLine=null;Get<StackPanel>("LivePreview").Visibility=Visibility.Collapsed;
    }
    SpeechLine FinishLive(int sequence,long tick){
        var line=liveLine!=null&&liveLine.Sequence==sequence?liveLine:new SpeechLine();
        ClearLive(line==liveLine);
        line.Onset=tick;
        return line;
    }
    void AdjustLiveLoad(){
        if(AudioFile||LiveMode==2||speechJob==null||speechFinishing)return;
        bool hold=speechPending>=2;
        if(slowing==hold)return;
        slowing=hold;SendSpeech(hold?"hold":"preview");
    }
}
}
