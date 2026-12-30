using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Yichuang {
// Capture a small evidence snapshot before this result enters the lane. A late
// Whisper response must not see subsequent sentences, or feed its own guesses back.
internal sealed class ReviewWindow {
    readonly Queue<SpeechLine> turns=new Queue<SpeechLine>();
    long englishUntil;
    internal void Clear(){turns.Clear();englishUntil=0;}
    internal void Observe(SpeechLine line,int mode,bool enabled){
        if(!enabled)Clear();
        while(turns.Count>0&&line.Start-turns.Peek().End>20000)turns.Dequeue();
        var token=ReviewPolicy.Token(line.Raw);
        bool recent=enabled&&line.Start<englishUntil;
        if(ReviewPolicy.Eligible(token,line.End-line.Start,mode,recent)){
            line.WordSource=token;line.EnglishContext=recent;
            if(enabled&&turns.Count>0&&!line.Raw.TrimEnd().EndsWith("?")&&!line.Raw.TrimEnd().EndsWith("？"))
                line.Cues=new ReviewCues(turns.Reverse(),token);
        }
        if(!enabled||mode==0)return;
        if(ReviewPolicy.EnglishLead(line.Raw))englishUntil=line.End+8000;
        else if(!ReviewPolicy.IsMixed(token))englishUntil=0;
        if(turns.Count==3)turns.Dequeue();
        turns.Enqueue(line);
    }
}

internal sealed class ReviewCues {
    static readonly Regex Office=new Regex(@"\b(?:excel|powerpoint|outlook|office|docx|xlsx|pptx|spreadsheet|microsoft word)\b|办公软件|电子表格|幻灯片|微软办公",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Shopping=new Regex(@"\b(?:orders?|shipping|shipment|checkout|purchase|invoice|delivery|refund|payment|cart)\b|订单|物流|发货|付款|退款|购物车",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Apps=new Regex(@"^(?:word|excel|powerpoint|outlook|onenote)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Lexeme=new Regex("[a-zA-Z]{4,24}");
    readonly HashSet<string> mentions=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly bool office,shopping;
    internal readonly string Suggestion;
    internal ReviewCues(IEnumerable<SpeechLine> history,string heard){
        var parts=heard.Split(' ');string last=parts.Last();
        bool command=ReviewPolicy.IsCommand(heard)&&parts.Length==2&&!ReviewPolicy.IsMixed(heard);
        // Only the newest explicit topic wins. A genuine order is not an app.
        foreach(var previous in history){
            string text=previous.Raw;
            if(string.IsNullOrWhiteSpace(text)||text.Length>240)continue;
            bool shop=Shopping.IsMatch(text)&&!string.Equals(ReviewPolicy.Token(text),"open order",StringComparison.OrdinalIgnoreCase);
            bool work=Office.IsMatch(text);
            if((office&&shop)||(shopping&&work))break;
            if(shop||work){shopping=shop;office=work&&!shop;}
            foreach(Match match in Lexeme.Matches(text))mentions.Add(match.Value);
            // An earlier command supplies a possible object, never a new verb.
            // Do not invent alternatives for an ordinary question or a lone noun.
            if(!command||Suggestion!=null||Apps.IsMatch(last)||text.EndsWith("?")||text.EndsWith("？"))continue;
            string prior=ReviewPolicy.Token(text);
            if(!ReviewPolicy.IsCommand(prior)||ReviewPolicy.IsMixed(prior))continue;
            var words=prior.Split(' ');
            if(words.Length==2&&string.Equals(parts[0],words[0],StringComparison.OrdinalIgnoreCase)&&
               !string.Equals(words[1],last,StringComparison.OrdinalIgnoreCase)&&ShortWords.Similar(last,words[1]))
                Suggestion=parts[0]+" "+words[1];
        }
    }
    internal bool ProtectOrder(string heard){return shopping&&string.Equals(heard,"open order",StringComparison.OrdinalIgnoreCase);}
    internal string Support(string candidate){
        string last=candidate.Split(' ').Last();
        if(office&&Apps.IsMatch(last))return "办公软件话题";
        if(last.Length>=4&&mentions.Contains(last))return "前文提及";
        return null;
    }
}
}
