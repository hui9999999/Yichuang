using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Yichuang {
// Work on the translation input only. ASR punctuation is often synthetic at a cut.
internal static class SpokenText {
    const RegexOptions Ignore=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    const string Gap=@"[\s，,、…]*";
    static readonly Regex OpenEnd=new Regex(@"(?:我想(?:要|问一下|预订|预定|订|要订)?|我要|我打算|我准备|我觉得|我需要|我希望|我们可以|能不能|能不能帮我|请帮我|这个|那个|因为|如果|但是|所以|关于|比如说|我的|一个|一张|一间|一份|一条|一本|一杯|要去|想去|然后|^我|不对|我是说|\b(?:i|i'd like|i would like|i think|i want|i would like to book|i want to book|can you|could you|please book|a|an|the|to|my|our|your|because|and|but|if|with|for|of|i mean))$",Ignore);
    static readonly Regex Hesitation=new Regex(@"^(?:呃+|uh+|um+|erm+)$",Ignore);
    static readonly Regex Restart=new Regex(@"^(?:不对[，, ]*|我是说|说错了|sorry\b|i mean\b)",Ignore);
    static readonly Regex Reply=new Regex(@"^(?:好[的吧]?|对|嗯+|是的|谢谢|不|不是|不用了|行|可以|没错|ok(?:ay)?|no|yes|yeah|sure|right|thanks|thank you)$",Ignore);
    static readonly Regex Sensitive=new Regex(@"(?:密码|验证码|电话|账号|金额|价格|合同|转账|地址|药|剂量|[¥￥$€£]|\b(?:password|code|account|price|contract|address|dose|mg|usd|phone)\b)",Ignore);
    static readonly Regex Correctable=new Regex(@"(?:[明后昨]天|(?:星期|周)[一二三四五六日天]|[零一二两三四五六七八九十\d]{1,3}(?:点(?:钟|半)?|间|张|个|位)|\b(?:today|tomorrow|monday|tuesday|wednesday|thursday|friday|saturday|sunday|(?:one|two|three|four|five|\d{1,2}) rooms?))$",Ignore);
    static string Core(string s){return s.TrimEnd(' ','\t','。','.','！','!','？','?','，',',','…','、');}
    internal static int Wait(string raw,int mode){
        if(mode==0||raw.Length>240||raw.EndsWith("?")||raw.EndsWith("？")||raw.EndsWith("！")||raw.EndsWith("!"))return 0;
        string text=Core(raw);
        if(text.Length==0||Reply.IsMatch(text))return 0;
        if(Hesitation.IsMatch(text))return 1000;
        if(raw.EndsWith("…")||raw.EndsWith("...")||OpenEnd.IsMatch(text))return 1450;
        if(raw.EndsWith("，")||raw.EndsWith(",")||raw.EndsWith("、"))return 950;
        return mode==2&&Correctable.IsMatch(text)&&!Sensitive.IsMatch(text)?1050:0;
    }
    internal static bool Continues(string previous,string next,int mode){
        string a=Core(previous),b=Core(next);
        if(b.Length==0||Reply.IsMatch(b))return false;
        if(mode==2&&Correctable.IsMatch(a)&&!OpenEnd.IsMatch(a)&&!Restart.IsMatch(b))return false;
        // A language switch on a shared mic is more likely a new speaker.
        if(Regex.IsMatch(a,@"[\u3400-\u9fff]")&&!Regex.IsMatch(b,@"[\u3400-\u9fff]")&&Regex.IsMatch(b,"[a-zA-Z]"))return false;
        if(!Regex.IsMatch(a,@"[\u3400-\u9fff]")&&Regex.IsMatch(a,"[a-zA-Z]")&&Regex.IsMatch(b,@"[\u3400-\u9fff]"))return false;
        return true;
    }
    internal static string Join(string previous,string next){
        string a=Core(previous);
        if(a.Length==0)return previous+next;
        bool space=a[a.Length-1]<128&&next.Length>0&&next[0]<128;
        // VAD creates a spurious sentence boundary. Only decapitalize ordinary
        // nouns after an article; keep names, acronyms and product spelling intact.
        if(space&&Regex.IsMatch(a,@"\b(?:a|an|the)$",Ignore)&&Regex.IsMatch(next,@"^(?:Room|Flight|Hotel|Ticket|Table|Train|Taxi|Meeting|Question|Appointment|Reservation|Order|Coffee|Bottle|Glass|Book|Car|Bus|Price|Time|Way|Problem|Product|Address)\b"))
            next=char.ToLowerInvariant(next[0])+next.Substring(1);
        if(Hesitation.IsMatch(a))return a+(space?", ":"，")+next;
        bool separate=Restart.IsMatch(next)||a.EndsWith("不对")||a.EndsWith("我是说");
        return a+(separate?(space?", ":"，"):space?" ":"")+next;
    }
    internal static string Clean(string raw,int mode){
        if(mode==0||string.IsNullOrWhiteSpace(raw)||raw.Length>1200)return raw;
        string s=raw;
        // Closed lists, not a generic duplicate-word regex: keep 'had had', emphasis,
        // negatives, names, quantities and standalone affirmative responses.
        s=Regex.Replace(s,@"(^|[，,。！？!?]\s*)(?:嗯+|呃+|额+)[，,、…\s]+(?=[\u3400-\u9fff])","$1");
        s=Regex.Replace(s,@"^(?:嗯+|呃+)(?=我|我们|那个|就是|请问|这个)","");
        s=Regex.Replace(s,@"^(?:就是说[，,、…\s]+)?那个[，,、…\s]+(?=我|我们|这个|请问|就是)","");
        s=Regex.Replace(s,@"([，,、…])那个[，,、…\s]+(?=我|这个|请问)","$1");
        s=Regex.Replace(s,@"(?<![\u3400-\u9fff])(我|你|他|她|我们|我想|我觉得|我需要|这个|那个|请问)(?:"+Gap+@"\1)+(?=[\u3400-\u9fff])","$1");
        s=Regex.Replace(s,@"\b(i|we|you|they|he|she|it),\s*(?:uh+|um+|erm+),\s+(?=[a-z])","$1 ",Ignore);
        s=Regex.Replace(s,@"(?<![\p{L}\d])(?:uh+|um+|erm+)[,\s…]+(?=[a-z])","",Ignore);
        s=Regex.Replace(s,@"\b(i want to|i would like|i think|can you|could you|i|we|the|this)(?:[\s,…]+\1\b)+(?=\s+[a-z])","$1",Ignore);
        if(mode==2&&!Sensitive.IsMatch(s)&&!Regex.IsMatch(s,@"不是|不能|不要|不想|不去|不用|也不对|没|\b(?:not|never|no)\b|n't\b",Ignore))s=Correct(s);
        return s.Any(char.IsLetterOrDigit)?s:raw;
    }
    // Only explicit repairs of matching slots. Do not infer new values from a bare pause.
    static string Correct(string s){
        const string marker=@"[，,、…\s]*(?:不对|说错了|我是说)[，,、…\s]*";
        const string number=@"[一二两三四五六七八九十\d]{1,2}";
        s=Regex.Replace(s,@"(?<![零一二两三四五六七八九十百千万\d.])"+number+@"(点(?:钟|半)?|间|张|个|位)"+marker+"("+number+@"\1)","$2");
        s=Regex.Replace(s,@"[明后昨]天"+marker+@"([明后昨]天)","$1");
        s=Regex.Replace(s,@"(?:星期|周)[一二三四五六日天]"+marker+@"((?:星期|周)[一二三四五六日天])","$1");
        const string day=@"(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday)";
        const string repair=@"[,\s…]+(?:sorry[,\s]+)?i mean[,\s]+";
        s=Regex.Replace(s,@"\b"+day+repair+"("+day+@")\b","$1",Ignore);
        const string rooms=@"(?:one|two|three|four|five|\d{1,2}) rooms?";
        return Regex.Replace(s,@"\b"+rooms+repair+"("+rooms+@")\b","$1",Ignore);
    }
}

// Per input stream. Use capture timestamps, not wall time: ASR and file decoding
// may run at very different speeds. Once speech resumes, wait for its actual text.
internal sealed class SpokenBuffer {
    internal SpeechLine Pending{get;private set;}
    long deadline;
    bool resumed;
    int count;
    internal SpeechLine Take(){var line=Pending;Pending=null;resumed=false;count=0;return line;}
    internal SpeechLine Advance(long now,bool speaking){
        if(Pending==null)return null;
        // Allow for VAD onset detection and coarsely sampled level reports.
        if(speaking&&now<=deadline+220)resumed=true;
        if(now>deadline+(resumed?8000:220))return Take();
        return null;
    }
    internal bool CanJoin(string next,string target,int mode){
        return Pending!=null&&Pending.Target==target&&SpokenText.Continues(Pending.Input,next,mode);
    }
    internal void Push(SpeechLine line,int mode,Action<SpeechLine> submit){
        if(Pending!=null){
            if(line.Start<=deadline&&line.Start>=Pending.Start&&line.Role==Pending.Role&&CanJoin(line.Raw,line.Target,mode)){
                var first=Pending;
                line.EnglishRaw=line.EnglishClean=line.WordSource=line.SecondPass=null; // a fragment is not a replacement for the merged sentence
                line.Prepared=SpokenText.Join(first.Input,line.Raw);
                line.Raw=first.Raw+" "+line.Raw;line.Start=first.Start;line.Onset=first.Onset;
                if(first.FirstMs>0)line.FirstMs=first.FirstMs;
                Pending=null;
            }else submit(Take());
        }
        int wait=SpokenText.Wait(line.Input,mode);
        if(wait>0&&count<2&&line.End-line.Start<9000){
            count++;Pending=line;deadline=line.End+wait;resumed=false;
        }else{count=0;submit(line);}
    }
}
}
