using System;
using System.Text.RegularExpressions;
namespace Yichuang {
// Keep citation metadata out of the model input, including during review and retry.
internal sealed class PaperReference {
    internal static readonly Regex Heading=new Regex(@"^(?:\d+\.?\s*)?(?:References|Bibliography|参考文献)\s*[:：]?$",RegexOptions.IgnoreCase);
    internal static readonly Regex Numbered=new Regex(@"^\s*(?:\[\d+\]|\d+[.)]\s)");
    static readonly Regex Year=new Regex(@"\b(?:18|19|20)\d\d[a-z]?\b");
    static readonly Regex EndAuthor=new Regex(@"(?<=\p{L}\p{L})\.\s+");
    static readonly Regex EndTitle=new Regex(@"[.?!]\s+|,\s+(?=(?:18|19|20)\d\d[a-z]?\.?$)");
    internal static readonly Regex AuthorYear=new Regex(@"\((?:18|19|20)\d\d[a-z]?\)\s*\.\s*");
    static readonly Regex AuthorName=new Regex(@"\p{L}{2,},\s*(?:(?:Jr|Sr)\.,?\s*)?\p{Lu}\.");
    internal static bool StartsEntry(string raw){return Numbered.IsMatch(raw)||Regex.IsMatch(raw,@"^\p{Lu}[\p{L}’'\- ]+,\s*(?:(?:Jr|Sr)\.,?\s*)?\p{Lu}\.");}
    internal static bool AuthorFragment(string raw){return raw.EndsWith(",")&&AuthorName.IsMatch(raw)&&!Year.IsMatch(raw);}
    // PDF text layers sometimes emit an extra space before a detached accent.
    internal static string ComposeAccents(string text){
        text=Regex.Replace(text,@" *([\u0300-\u036f])ı", "i$1");
        return Regex.Replace(text,@"(?<=[a-zA-Z]) +(?=[\u0300-\u036f])","").Normalize();
    }
    internal static readonly Regex Runs=new Regex(@"[\u0020-\u024f\u2010-\u2027]+|[^\u0020-\u024f\u2010-\u2027]+");
    internal static bool Latin(string run){return run[0]<=0x024f||run[0]>=0x2010&&run[0]<=0x2027;}
    internal const string LatinFont="Times New Roman";
    internal string Before,Title,After;
    internal static PaperReference Parse(string raw){
        if(raw.Length>4096||Regex.IsMatch(raw,@"\S\s+\[\d+\]\s+"))return null;
        var author=AuthorYear.Match(raw);
        bool dated=author.Success&&author.Index<700&&AuthorName.IsMatch(raw.Substring(0,author.Index));
        if(!dated)author=EndAuthor.Match(raw);
        if(!author.Success||dated&&author.NextMatch().Success)return null;
        int start=author.Index+author.Length;
        var end=EndTitle.Match(raw,start);
        while(end.Success&&raw[end.Index]=='.'&&Regex.IsMatch(raw.Substring(start,end.Index-start),@"\b(?:[A-Z]|Dr|Mr|Mrs|Prof|vs|e\.g|i\.e)$"))end=end.NextMatch();
        if(!end.Success||end.Index<=start)return null;
        string before=raw.Substring(0,start),title=raw.Substring(start,end.Index-start),after=raw.Substring(end.Index);
        if(!dated&&(!Year.IsMatch(after)||Year.IsMatch(before)||!Regex.IsMatch(before,@"\b\p{Lu}\."))||
            !Regex.IsMatch(title,@"\p{L}{2}")||Regex.IsMatch(title,@"(?i:https?://|\barxiv:|\bdoi:)|^In\s+[A-Z]{2,}\s*,"))return null;
        return new PaperReference{Before=before,Title=title,After=after};
    }
    internal string Restore(string value){
        if(value==Title)return Before+Title+After;
        value=value.Trim().TrimEnd('。','.');
        if(After.StartsWith("?")||After.StartsWith("!")){
            if(value.EndsWith("？")||value.EndsWith("！")||value.EndsWith("?")||value.EndsWith("!"))return Before+value+After.Substring(1);
            if(Regex.IsMatch(value,@"[\u3400-\u9fff]"))return Before+value+(After[0]=='?'?"？":"！")+After.Substring(1);
        }
        return Before+value+After;
    }
    // A hanging indent can split a citation at the subtitle or at the publication line.
    internal static void JoinContinuation(PaperPage page,int index){
        var a=page.Blocks[index];if(a.Keep||a.Exclude||!StartsEntry(ComposeAccents(a.Raw)))return;
        while(index+1<page.Blocks.Count){
            var b=page.Blocks[index+1];
            bool range=Regex.IsMatch(a.Raw,@"\d[-–]$")&&Regex.IsMatch(b.Raw,@"^\d+\.");
            if(b.Keep||b.Exclude||b.Column!=a.Column||b.Kind!="正文"&&b.Kind!="参考文献"&&!(range&&b.Kind=="列表")||
               b.X<a.X+3||b.X>a.X+35||b.Y<a.B-1||b.Y>a.B+4||!range&&StartsEntry(b.Raw)||Heading.IsMatch(b.Raw))break;
            if(!range&&Year.IsMatch(a.Raw)&&!AuthorYear.IsMatch(a.Raw))break;
            if(range){a.Raw+=b.Raw;a.Include(b);page.Blocks.RemoveAt(index+1);continue;}
            a.Raw=PaperPage.JoinText(a.Raw,b.Raw);a.Include(b);page.Blocks.RemoveAt(index+1);
        }
    }
}
}
