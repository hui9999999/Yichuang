using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Yichuang {
// The ASR binding returns text, not a reliable language id. Compare only the
// selected pair. Never interpret a non-Chinese phrase as English unconditionally.
internal static class ConversationLanguage {
    internal static readonly string[] Names={"简体中文","英语","日语","韩语","俄语","法语","德语","西班牙语","意大利语","葡萄牙语"};
    internal static string Code(string name){return new[]{"zh","en","ja","ko","ru","fr","de","es","it","pt"}[Array.IndexOf(Names,name)];}
    internal static string Short(string name){
        int i=Array.IndexOf(Names,name);return i<0?name:new[]{"中","英","日","韩","俄","法","德","西","意","葡"}[i];
    }
    static readonly string[] clues={"", "the a an i we you this that is are it to of for from and or in with how can do what have hello hi yes no thanks thank good morning please sorry welcome right okay my your me nice today", "","","",
        "je tu il elle est nous vous bonjour oui non merci très une un le les des du la comment ça avec et bien pour salut au revoir maintenant",
        "ich du wir sie der die das ein eine ist und nicht zu mit hallo ja nein danke guten morgen wie geht es bitte heute auf",
        "yo tú usted el la los un una es está y con por para hola gracias sí buenos días cómo qué bien favor adiós hoy buen",
        "io tu lui lei il lo un una è che non con per ciao grazie sì buongiorno come stai buona bene oggi arrivederci",
        "eu você ele ela nós uma um o trabalho é não sim e com que para obrigado obrigada olá bom dia como está bem hoje tudo"};
    static int Score(string language,string text){
        int id=Array.IndexOf(Names,language);
        if(id==0)return Regex.Matches(text,@"[\u3400-\u9fff]").Count*3;
        if(id==2)return Regex.IsMatch(text,@"[\u3040-\u30ff\uff66-\uff9d]")?10000:Regex.Matches(text,@"[\u3400-\u9fff]").Count*2;
        if(id==3)return Regex.Matches(text,@"[\uac00-\ud7af\u1100-\u11ff]").Count*4;
        if(id==4)return Regex.Matches(text,@"[\u0400-\u04ff]").Count*3;
        int score=0;
        foreach(Match word in Regex.Matches(text,@"[a-zà-öø-ÿœ]+")){
            score++;if((" "+clues[id]+" ").Contains(" "+word.Value+" "))score+=2;
        }
        if(id==5&&Regex.IsMatch(text,"[œçèêà]")||id==6&&Regex.IsMatch(text,"[ßäöü]")||id==7&&Regex.IsMatch(text,"[¿¡ñ]")||id==9&&Regex.IsMatch(text,"[ãõ]"))score+=5;
        return score;
    }
    internal static string Target(string raw,string left,string right,string previous,bool englishCue=false){
        string text=raw.ToLowerInvariant();int a=Score(left,text),b=Score(right,text);
        if(englishCue&&a==b&&(left=="英语"||right=="英语")&&ShortWords.EnglishCue(text))return left=="英语"?right:left;
        if(a==b)return previous==left||previous==right?previous:right;
        return a>b?right:left;
    }
}
public partial class Desktop {
    bool Dialogue{get{return speech.Mode==1;}}
    bool Transcribing{get{return speech.Mode==2;}}
    int CaptionContent{get{return Transcribing?2:speech.Display;}}
    bool changingPair;
    string priorDirection;
    string DirectionForSpeech(string text,string fallback,bool englishCue=false){
        if(Transcribing)return null;
        if(Dialogue)return ConversationLanguage.Target(text,speech.LeftLanguage,speech.RightLanguage,priorDirection,englishCue);
        return Engine.Direction(text,fallback);
    }
    void SetupConversation(){
        if(speech.Mode<0||speech.Mode>2)speech.Mode=0;
        if(speech.SpeakSide<0||speech.SpeakSide>2)speech.SpeakSide=0;
        var task=Get<ComboBox>("SpeechTask");PrepareMenu(task);
        SelectSpeech("SpeechTask",new[]{"单向翻译","双向对话","仅转写"},speech.Mode);
        task.SelectionChanged+=(o,e)=>{
            if(task.SelectedIndex<0)return;
            speech.Mode=task.SelectedIndex;
            if(speech.Mode==0&&AudioBoth)Get<RadioButton>("SpeechSystem").IsChecked=true;
            SpeechProblem(null);HideSpeechOverlay();SpeechChanged();
        };
        ConfigurePair();
        foreach(string id in new[]{"SpeechLeft","SpeechRight"}){
            var combo=Get<ComboBox>(id);PrepareMenu(combo);
            combo.SelectionChanged+=(s,e)=>{
                if(changingPair||combo.SelectedIndex<0)return;
                string value=(string)combo.SelectedItem;
                if(combo.Name=="SpeechLeft"){
                    if(value==speech.RightLanguage)speech.RightLanguage=speech.LeftLanguage;
                    speech.LeftLanguage=value;
                }else{
                    if(value==speech.LeftLanguage)speech.LeftLanguage=speech.RightLanguage;
                    speech.RightLanguage=value;
                }
                ConfigurePair();SpeechChanged();
            };
        }
        On("SpeechSwap",()=>{
            var left=speech.LeftLanguage;speech.LeftLanguage=speech.RightLanguage;speech.RightLanguage=left;
            ConfigurePair();SpeechChanged();
        });
    }
    void ConfigurePair(){
        int count=SelectedSpeech.Id=="paraformer"?2:SelectedSpeech.Id=="sense"?4:ConversationLanguage.Names.Length;
        var names=ConversationLanguage.Names.Take(count).ToArray();
        if(!names.Contains(speech.LeftLanguage))speech.LeftLanguage=names[0];
        if(!names.Contains(speech.RightLanguage)||speech.RightLanguage==speech.LeftLanguage)speech.RightLanguage=names.First(x=>x!=speech.LeftLanguage);
        changingPair=true;
        try{
            SelectSpeech("SpeechLeft",names,Array.IndexOf(names,speech.LeftLanguage));
            SelectSpeech("SpeechRight",names,Array.IndexOf(names,speech.RightLanguage));
        }finally{changingPair=false;}
    }
    void ConversationControls(bool busy){
        Get<TextBlock>("LaneHint").Visibility=AudioBoth&&Dialogue?Visibility.Visible:Visibility.Collapsed;
        Label("SpeechLeftLabel",AudioBoth?"我方 · 麦克风":"语言 A");Label("SpeechRightLabel",AudioBoth?"对方 · 系统声音":"语言 B");
        UpdateSpeaking();
        Get<StackPanel>("SpeechInputBox").Visibility=Dialogue?Visibility.Collapsed:Visibility.Visible;
        Get<StackPanel>("SpeechOutputBox").Visibility=Dialogue||Transcribing?Visibility.Collapsed:Visibility.Visible;
        Get<TextBlock>("SpeechArrow").Visibility=Dialogue||Transcribing?Visibility.Collapsed:Visibility.Visible;
        foreach(string name in new[]{"SpeechLeftBox","SpeechRightBox","SpeechSwap"})Get<FrameworkElement>(name).Visibility=Dialogue?Visibility.Visible:Visibility.Collapsed;
        Grid.SetColumnSpan(Get<StackPanel>("SpeechInputBox"),Transcribing?3:1);
        var note=Get<TextBlock>("SpeechDirectionHint");
        note.Text=Transcribing?"仅在本机识别原文，不调用翻译模型。":AudioBoth?"按音源固定方向，停顿后整句翻译。建议佩戴耳机，避免对方声音传入麦克风。":Dialogue?"按句判断语言，自动译成另一种语言。方向有误时，点记录旁的换向按钮。":speech.Target==0?"自动互译按中英双向处理；其他语言组合请选择双向对话。":"";
        note.Visibility=note.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
        Get<ComboBox>("SpeechDisplay").Visibility=Transcribing?Visibility.Collapsed:Visibility.Visible;
        Get<ComboBox>("SpeechOrder").Visibility=Transcribing?Visibility.Collapsed:Visibility.Visible;
        Get<ComboBox>("SpeechOrder").IsEnabled=CaptionContent==0;
        Label("SpeechEmptyTitle",Transcribing?"识别的文字将在这里逐句显示":"原文和译文将在这里逐句显示");
    }
    async void ReverseSpeech(SpeechLine line){
        if(!line.CanReverse)return;
        if(line.Reading)StopSentences();
        var model=Scene(VoiceSceneKey);
        if(!AllowCloud(model,"本句换向翻译（只发送识别后的文字）"))return;
        var next=line.Other;System.Threading.CancellationTokenSource leased;var token=AcquireSpeechToken(out leased);
        line.Reversing=true;line.Refresh();
        try{
            var value=await engine.Translate(line.Input,next,2,token,profile:model,scoped:true,fresh:true,style:line.SpeechStyle);
            if(!speechRows.Contains(line)||string.IsNullOrWhiteSpace(value)||quitting)return;
            line.Other=line.Target;line.Target=next;line.Translation=value;line.Problem=null;ReviewChoices(line);UpdatedTurn(line);
            if(line==speechShown)UpdateSpeechText(true);
        }catch(OperationCanceledException){}catch(Exception ex){SpeechProblem(ex.Message);}
        finally{ReleaseSpeechToken(leased);line.Reversing=false;line.Refresh();}
    }
}
}
