using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
namespace Yichuang {
internal sealed class TermPlan {
    internal readonly List<string> Words=new List<string>(),Hints=new List<string>(),Required=new List<string>();
    internal readonly List<string[]> Pairs=new List<string[]>();
    internal string Prompt {get{return string.Join("；",Hints);}}
    internal string Missing(string text){return Required.FirstOrDefault(x=>text.IndexOf(x,StringComparison.Ordinal)<0);}
}
// Immutable after publication. Background translation requests never read a UI draft.
internal sealed class TermIndex {
    sealed class Binding {internal TermEntry Entry;internal string Spelling;internal bool Alias;}
    sealed class Pick {internal Sense Sense;internal TermEntry Entry;internal int Rank;}
    readonly Dictionary<char,List<Binding>> starts=new Dictionary<char,List<Binding>>();
    readonly bool needsLanguage;
    internal readonly string Revision;
    internal TermIndex(TermBook book){
        Revision=Documents.Digest(book.Encode());
        foreach(var entry in book.Entries.Where(e=>e.Enabled&&!book.Disabled.Contains(e.Group))){
            if(entry.Source!="自动")needsLanguage=true;
            foreach(string word in new[]{entry.Word}.Concat(TermEntry.Parts(entry.Aliases)).Distinct(StringComparer.OrdinalIgnoreCase)){
                char first=char.ToUpperInvariant(word[0]);List<Binding> bucket;
                if(!starts.TryGetValue(first,out bucket))starts[first]=bucket=new List<Binding>();
                bucket.Add(new Binding{Spelling=word,Entry=entry,Alias=word!=entry.Word});
            }
        }
    }
    // Script tests are intentionally conservative: bare Han and Latin words can
    // be shared by several source languages. Prefer explicit cues in the sentence.
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int LCMapStringW(int locale,uint flags,string source,int length,System.Text.StringBuilder mapped,int size);
    internal static string HanLanguage(string text){
        // Compare the simplified form without changing the user's spelling.
        var mapped=new System.Text.StringBuilder(text.Length+8);
        return LCMapStringW(0x0804,0x02000000,text,text.Length,mapped,mapped.Capacity)>0&&mapped.ToString()!=text?"繁体中文":"简体中文";
    }
    internal static string SourceOf(string text){
        if(Regex.IsMatch(text,@"[\u3040-\u30ff\uff66-\uff9d]"))return "日语";
        if(Regex.IsMatch(text,@"[\uac00-\ud7af]"))return "韩语";
        if(Regex.IsMatch(text,@"[\u0400-\u052f]"))return "俄语";
        if(Regex.IsMatch(text,@"[\u3400-\u9fff]"))return HanLanguage(text);
        if(Regex.IsMatch(text,@"(?i)[ßäöü]|\b(der|die|das|und|ist|ein|eine|nicht)\b"))return "德语";
        if(Regex.IsMatch(text,@"(?i)[¿¡ñ]|\b(el|los|las|una|para|del|con|que)\b"))return "西班牙语";
        if(Regex.IsMatch(text,@"(?i)[ãõ]|\b(uma|não|são|dos|da)\b"))return "葡萄牙语";
        if(Regex.IsMatch(text,@"(?i)[àâçèêëîïôœû]|\b(le|les|des|une|est|et|dans|avec)\b"))return "法语";
        if(Regex.IsMatch(text,@"(?i)\b(il|gli|della|delle|dello|nel|sono)\b"))return "意大利语";
        return "英语";
    }
    static bool Applies(string source,string detected){
        return source=="自动"||source==detected;
    }
    static int Hits(string raw,string context,string keys){
        int n=0;foreach(var key in TermEntry.Parts(keys)){
            if(Documents.HasTerm(raw,key))n+=10;
            else if(context.Length>0&&Documents.HasTerm(context,key))n++;
        }
        return n;
    }
    internal TermPlan Resolve(string raw,string target,string context="",string extra=null,string domain=""){
        var plan=new TermPlan();
        if(starts.Count==0&&string.IsNullOrEmpty(extra))return plan;
        var explicitPairs=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if(!string.IsNullOrEmpty(extra))foreach(var pair in Documents.Glossary(extra))if(Documents.HasTerm(raw,pair[0]))explicitPairs.Add(pair[0],pair[1]);
        if(starts.Count==0&&explicitPairs.Count==0)return plan;
        var found=new Dictionary<string,List<Pick>>(StringComparer.OrdinalIgnoreCase);
        string source=needsLanguage?SourceOf(raw):"自动";
        foreach(char c in raw.Select(char.ToUpperInvariant).Distinct()){
            List<Binding> bucket;if(!starts.TryGetValue(c,out bucket))continue;
            foreach(var b in bucket){
                var e=b.Entry;string word=b.Spelling;
                if(e.Target!=target||!Applies(e.Source,source)||explicitPairs.ContainsKey(word)||raw.IndexOf(word,StringComparison.OrdinalIgnoreCase)<0||!Documents.HasTerm(raw,word))continue;
                List<Pick> list;if(!found.TryGetValue(word,out list))found[word]=list=new List<Pick>();
                int weight=(domain==e.Group?500:0)+(b.Alias?0:4)+(e.Source=="自动"?0:2);
                foreach(var v in e.Senses){
                    int hits=Hits(raw,context??"",v.Context);
                    list.Add(new Pick{Entry=e,Sense=v,Rank=weight+Math.Min(hits,40)*10+(e.Mode=="优先采用"?1:0)});
                }
            }
        }
        // File-specific entries win even over a conflicting personal fixed term.
        foreach(var p in explicitPairs)found[p.Key]=new List<Pick>{new Pick{Entry=new TermEntry{Mode="优先采用"},Sense=new Sense{Value=p.Value}}};
        var covered=plan.Words;int budget=1800;
        foreach(var item in found.OrderByDescending(p=>explicitPairs.ContainsKey(p.Key)).ThenByDescending(p=>p.Key.Length)){
            if(plan.Hints.Count>=15)break;
            if(covered.Any(w=>Documents.HasTerm(w,item.Key))){
                var remainder=covered.Aggregate(raw,(s,w)=>Regex.Replace(s,Regex.Escape(w)," ",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant));
                if(!Documents.HasTerm(remainder,item.Key))continue;
            }
            var ranked=item.Value.OrderByDescending(p=>p.Rank).ToArray();var best=ranked[0];
            string value=best.Sense.Value,mode=best.Entry.Mode;
            var tied=ranked.Where(p=>p.Rank==best.Rank).Select(p=>p.Sense.Value).Distinct().Take(3).ToArray();
            // Don't force an arbitrary meaning when two enabled groups disagree.
            bool uncertain=tied.Length>1&&(mode=="智能匹配"||ranked.Any(p=>p.Entry!=best.Entry&&p.Rank==best.Rank));
            string hint=item.Key+"="+value;
            if(uncertain)hint=item.Key+"（按语境只选一个，首选在前）："+string.Join(" / ",tied);
            else if(mode=="固定译法")hint="必须将「"+item.Key+"」译为「"+value+"」";
            else if(mode=="优先采用")hint="将「"+item.Key+"」译为「"+value+"」";
            if(hint.Length>budget)continue;
            if(!uncertain){
                if(mode=="固定译法")plan.Required.Add(value);
                plan.Pairs.Add(new[]{item.Key,value});
            }
            plan.Hints.Add(hint);covered.Add(item.Key);budget-=hint.Length;
        }
        return plan;
    }
}
}
