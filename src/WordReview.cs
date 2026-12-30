using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Yichuang {
internal sealed class WordOption {
    internal SpeechLine Owner;
    public string Text{get;set;}
    public string Hint{get;set;}
}
internal sealed partial class SpeechLine {
    internal string WordSource,SecondPass,EnglishRaw,EnglishClean;
    internal bool EnglishContext,ReviewAgrees;
    internal ReviewCues Cues;
    internal bool WordPrivate,Correcting;
    public WordOption[] Choices{get;set;}
    public string ChoiceLabel{get{return Choices!=null&&Choices.Length>0&&Choices[0].Hint.StartsWith("上下文 · ")?"上下文建议":"其他可能";}}
    public bool RememberWord{get;set;}
    public bool CanChoose{get{return !Reversing&&(Transcript||Translation!=null||Problem!=null);}}
    public Visibility ChoicesVisible{get{return Choices!=null&&Choices.Length>0?Visibility.Visible:Visibility.Collapsed;}}
    public Visibility RememberVisible{get{return WordPrivate?Visibility.Collapsed:Visibility.Visible;}}
}
internal static class ShortWords {
    internal static string Token(string value){return ReviewPolicy.Token(value);}
    // Only propose a suffix repair for a known word, never strip doubles in
    // arbitrary names. A real word (e.g. What) is not a substitution rule.
    static readonly HashSet<string> EnglishWords=new HashSet<string>(("word what world work would could should where when which while why whose who how with that this the these those there their have had are can may might want need help good right wrong yes no okay hello thanks thank please open close stop read write send start save file text time today tomorrow morning welcome english microsoft windows office document computer software language translate translation").Split(' '),StringComparer.OrdinalIgnoreCase);
    internal static string EchoCandidate(string text){
        if(text==null||text.Contains(" ")||EnglishWords.Contains(text))return null;
        for(int n=1;n<=2&&text.Length>=n*2+1;n++){
            string shorter=text.Substring(0,text.Length-n);
            if(EnglishWords.Contains(shorter)&&shorter.EndsWith(text.Substring(text.Length-n),StringComparison.OrdinalIgnoreCase))return shorter;
        }
        return null;
    }
    static string SoundKey(string word){
        // A weak spelling cue only for ranking an existing enabled term.
        var key=word.ToLowerInvariant().Replace("wh","w").Replace('d','t').Replace('v','f');
        return Regex.Replace(key,"[aeiou]+r?","_");
    }
    internal static bool Similar(string a,string b){
        if(a.Length<4||b.Length<4||Math.Abs(a.Length-b.Length)>1||char.ToUpperInvariant(a[0])!=char.ToUpperInvariant(b[0]))return false;
        if(SoundKey(a)==SoundKey(b))return true;
        if(a.Length>b.Length){var swap=a;a=b;b=swap;}
        int i=0;while(i<a.Length&&char.ToUpperInvariant(a[i])==char.ToUpperInvariant(b[i]))i++;
        return i==a.Length||string.Equals(a.Substring(i+(a.Length==b.Length?1:0)),b.Substring(i+1),StringComparison.OrdinalIgnoreCase);
    }
    internal static IEnumerable<string> Terms(TermBook book,string heard,string target){
        if(book==null||heard==null)yield break;
        var parts=heard.Split(' ');
        foreach(var entry in book.Entries){
            if(!entry.Enabled||book.Disabled.Contains(entry.Group)||entry.Source!="自动"&&entry.Source!="英语"||target!=null&&entry.Target!=target)continue;
            string term=Token(entry.Word);if(term==null)continue;
            if(!string.IsNullOrEmpty(entry.Aliases)&&TermEntry.Parts(entry.Aliases).Contains(heard,StringComparer.OrdinalIgnoreCase)){yield return term;continue;}
            if(string.Equals(heard.Replace(" ",""),term.Replace(" ",""),StringComparison.OrdinalIgnoreCase)){yield return term;continue;}
            if(ReviewPolicy.IsCommand(heard)&&!term.Contains(" ")&&!ReviewPolicy.IsMixed(term)){
                string command=Regex.Match(heard,"^[A-Za-z]+").Value+" "+term;
                if(Similar(parts.Last(),term)||string.Equals(command,Confusion(heard),StringComparison.OrdinalIgnoreCase))yield return command;
            }
            var words=term.Split(' ');
            if(parts.Length==words.Length&&(parts.Length==1||string.Equals(parts[0],words[0],StringComparison.OrdinalIgnoreCase))&&Similar(parts.Last(),words.Last()))yield return term;
        }
    }
    // An explicit, labelled confusion list is not acoustic evidence. Only the
    // entire phrase may match; in particular never rewrite a question.
    internal static string Confusion(string word){
        switch(word.ToLowerInvariant()){
            case "what":return "Word";
            case "word":return "What";
            // Only a labelled suggestion for an entire phrase, not a rule
            // rewriting the standalone noun order or real mixed sentences.
            case "open order":case "open out":case "open 我的":case "open我的":return "Open Word";
            default:return null;
        }
    }
    internal static bool EnglishCue(string text){return EnglishWords.Contains(Token(text)??"");}
}
// Explicit opt-in hints are separate from the user's translation glossary and
// from the session archive. No audio, full sentences or translation text here.
internal sealed class WordHints {
    readonly List<string[]> pairs=new List<string[]>();
    static readonly byte[] Purpose=Encoding.UTF8.GetBytes("Yichuang.WordHints.1");
    internal int Count{get{return pairs.Count;}}
    internal IEnumerable<string> For(string key){return pairs.Where(p=>string.Equals(key,p[0],StringComparison.OrdinalIgnoreCase)).Select(p=>p[1]);}
    internal void Add(string from,string to){
        from=ShortWords.Token(from);to=ShortWords.Token(to);
        if(from==null||to==null||string.Equals(from,to,StringComparison.OrdinalIgnoreCase))return;
        pairs.RemoveAll(p=>string.Equals(p[0],from,StringComparison.OrdinalIgnoreCase)&&string.Equals(p[1],to,StringComparison.OrdinalIgnoreCase));
        pairs.Insert(0,new[]{from,to});if(pairs.Count>128)pairs.RemoveAt(128);
    }
    internal string Seal(){
        if(Count==0)return null;
        string text=string.Join("\n",pairs.Select(p=>p[0]+"\t"+p[1]));
        return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text),Purpose,DataProtectionScope.CurrentUser));
    }
    internal static WordHints Open(string data){
        var hints=new WordHints();if(string.IsNullOrEmpty(data))return hints;
        var bytes=ProtectedData.Unprotect(Convert.FromBase64String(data),Purpose,DataProtectionScope.CurrentUser);
        foreach(string row in Encoding.UTF8.GetString(bytes).Split('\n').Reverse()){
            var fields=row.Split('\t');if(fields.Length==2)hints.Add(fields[0],fields[1]);
        }
        return hints;
    }
}
public partial class Desktop {
    WordHints wordHints;
    void SetupWordReview(){
        try{wordHints=WordHints.Open(speech.WordMemory);}
        catch(Exception){wordHints=new WordHints();Status("未能读取本机纠错记忆，可在语音设置清空后重试。");}
        SetupEnglishReview();
        Btn("ForgetWords").IsEnabled=!string.IsNullOrEmpty(speech.WordMemory);
        On("ForgetWords",()=>{
            if(!ConfirmDialog("清空纠错记忆？","删除本机记住的短词提示，不影响术语库或历史会话。","清空",destructive:true))return;
            if(StoreWordHints(new WordHints()))foreach(var row in speechRows){ReviewChoices(row);row.Refresh();}
        });
    }
    bool StoreWordHints(WordHints next){
        string prior=speech.WordMemory;speech.WordMemory=next.Seal();
        if(!SavePreference(p=>p.Speech=speech)){speech.WordMemory=prior;return false;}
        wordHints=next;Btn("ForgetWords").IsEnabled=next.Count!=0;return true;
    }
    void RememberCorrection(SpeechLine line,string from,string to){
        if(line.WordPrivate||from==null||ShortWords.Token(to)==null)return;
        try{var next=WordHints.Open(speech.WordMemory);next.Add(from,to);if(StoreWordHints(next))Status("已记住纠正，下次仅提示候选");}
        catch(Exception ex){SpeechProblem("已校正本句，但未保存纠错记忆："+ex.Message);}
    }
    void ReviewChoices(SpeechLine line,string undo=null){
        RankChoices(line,undo,wordHints,speech.ReviewTerms?book:null,speech.ReviewContext);
    }
    internal static void RankChoices(SpeechLine line,string undo,WordHints hints,TermBook glossary,bool useContext){
        line.Choices=null;line.RememberWord=false;
        var heard=line.WordSource;
        if(heard==null||line.Input!=line.Raw||ShortWords.Token(line.Raw)!=heard)return;
        var cues=useContext?line.Cues:null;
        bool protectOrder=cues!=null&&cues.ProtectOrder(heard);
        var choices=new List<WordOption>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase){heard};
        Action<string,string> add=(text,source)=>{
            if(text==null||!seen.Add(text))return;
            choices.Add(new WordOption{Owner=line,Text=text,Hint=source+(line.Transcript?" · 点按校正原文":" · 点按校正并重译")});
        };
        add(undo,"更改前的识别结果");
        if(!line.WordPrivate)foreach(string value in hints.For(heard).Take(2))add(value,"已记住的纠正");
        int pinned=choices.Count;
        var terms=ShortWords.Terms(glossary,heard,line.Target).Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
        var candidates=new[]{line.EnglishRaw,line.EnglishClean}.Where(t=>t!=null).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach(var candidate in candidates.OrderByDescending(t=>terms.Contains(t,StringComparer.OrdinalIgnoreCase)))
            add(candidate,"Whisper 英语复核 · "+(string.Equals(line.EnglishRaw,line.EnglishClean,StringComparison.OrdinalIgnoreCase)?"原声及降噪":candidate==line.EnglishRaw?"原声":"降噪"));
        var echo=ShortWords.EchoCandidate(heard);
        if(line.SecondPass!=null&&ShortWords.EchoCandidate(line.SecondPass)==null&&
           (ShortWords.EnglishCue(line.SecondPass)||!ShortWords.EnglishCue(heard)&&echo==null&&line.SecondPass.Length>=3))
            add(line.SecondPass,"同一段语音的复核结果");
        add(echo,"疑似重复尾音");
        string confusion=ShortWords.Confusion(heard);
        if((useContext&&line.EnglishContext||ReviewPolicy.IsMixed(heard))&&ReviewPolicy.IsCommand(heard))
            foreach(var term in terms)add(term,"个人术语库 · 英语上下文");
        if(terms.Contains(confusion,StringComparer.OrdinalIgnoreCase))add(confusion,"个人术语库");
        if(!protectOrder)add(confusion,"易混词表 · 非语音复核结果");
        foreach(var term in terms)add(term,"个人术语库");
        if(cues!=null&&!protectOrder&&!line.ReviewAgrees){
            add(cues.Suggestion,"相似指令 · 非语音复核结果");
            // Keep undo/opt-in memory first. Stable ties retain acoustic provenance.
            var rest=choices.Skip(pinned).OrderByDescending(c=>cues.Support(c.Text)!=null).ToArray();
            foreach(var option in rest){
                string reason=cues.Support(option.Text);
                if(reason!=null)option.Hint="上下文 · "+reason+" · "+option.Hint;
            }
            choices=choices.Take(pinned).Concat(rest).ToList();
        }
        // Preserve the actual source if a single-word hint would fall off the list.
        if(choices.Count>3&&pinned<3&&confusion!=null&&!confusion.Contains(" ")){
            int at=choices.FindIndex(c=>string.Equals(c.Text,confusion,StringComparison.OrdinalIgnoreCase));
            if(at>=3)choices[2]=choices[at];
        }
        if(choices.Count>3)choices.RemoveRange(3,choices.Count-3);
        line.Choices=choices.ToArray();
    }
    async void ApplyWord(WordOption option){
        try{await ApplyWordAsync(option);}
        catch(Exception ex){SpeechProblem(ex.Message);}
    }
    async Task ApplyWordAsync(WordOption option){
        var x=option.Owner;
        if(speechFinishing){SpeechProblem("正在保存会话，结束后可校正短词。");return;}
        if(!x.CanChoose||x.Choices==null||!x.Choices.Contains(option)||!speechRows.Contains(x))return;
        string original=x.WordSource,prior=x.Raw,translation=x.Translation,target=x.Target;
        var model=Scene(VoiceSceneKey);bool remember=x.RememberWord;
        if(!x.Transcript&&!AllowCloud(model,"短词校正（仅发送所选文字，不上传音频）"))return;
        if(x.Reading)StopSentences();
        CancellationTokenSource leased;var token=AcquireSpeechToken(out leased);
        x.Correcting=x.Reversing=true;x.Refresh();
        if(x==speechShown)ScheduleCaptionHide();
        try{
            string value=null;
            if(!x.Transcript){
                value=await engine.Translate(option.Text,target,2,token,profile:model,scoped:true,fresh:true,style:x.SpeechStyle);
                if(string.IsNullOrWhiteSpace(value))throw new IOException("模型未返回译文");
            }
            if(speechFinishing){SpeechProblem("正在保存会话，未修改本句，请稍后再试。");return;}
            if(quitting||token.IsCancellationRequested||!speechRows.Contains(x)||x.Raw!=prior||x.Target!=target||x.Translation!=translation)return;
            x.Cues=null;x.Raw=x.WordSource=option.Text;x.EnglishRaw=x.EnglishClean=x.Prepared=x.SecondPass=x.Draft=x.Problem=null;x.Translation=value;
            if(remember)RememberCorrection(x,original,x.Raw);
            ReviewChoices(x,original);UpdatedTurn(x);
            if(x==speechShown)UpdateSpeechText(true);
        }catch(OperationCanceledException){}catch(Exception ex){SpeechProblem("校正失败，已保留原文和译文："+ex.Message);}
        finally{ReleaseSpeechToken(leased);x.Correcting=x.Reversing=false;x.Refresh();if(x==speechShown)ScheduleCaptionHide();}
    }
}
}
