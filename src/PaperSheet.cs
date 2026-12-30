using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
namespace Yichuang {
// Coordinates are PDF points in the same normalized page space as PaperPage.
// The reader and PDF writer consume exactly the same line breaks and fallback list.
internal sealed class PaperSheet {
    internal sealed class Area {
        internal PaperBlock Block;
        internal double Size,Step,Indent,Left,Right,Top,Bottom;
        internal bool Center;
        internal List<string> Lines;
        internal int Note;
    }
    internal readonly List<Area> Areas=new List<Area>();
    internal readonly List<PaperBlock> Notes=new List<PaperBlock>();
    const string Closing="。，、：；？！）］】》」』”’％,.!?:;%)]}";
    const string Opening="（［【《「『“‘([{";
    static readonly Regex Tokens=new Regex(@"\r?\n|\[\d+(?:\s*[,–-]\s*\d+)*\]|[a-zA-Z0-9]+(?:[._/-][a-zA-Z0-9]+)*%?|[\uD800-\uDBFF][\uDC00-\uDFFF]|.");
    static bool Boundary(string s,int i){return i==0||i==s.Length||(!char.IsLowSurrogate(s[i])&&Closing.IndexOf(s[i])<0&&Opening.IndexOf(s[i-1])<0);}
    // Prefer complete sentences, clauses, or word boundaries near the available
    // capacity. Never split an identifier, decimal, bracketed citation or surrogate.
    internal static int BreakAt(string s,int start,int ideal){
        if(ideal>=s.Length||start>=s.Length)return s.Length;
        int radius=Math.Max(5,Math.Min(64,Math.Min(ideal-start,s.Length-ideal)/3));
        int best=-1;double cost=double.MaxValue;
        foreach(Match m in Tokens.Matches(s,start)){
            int i=m.Index+m.Length;
            if(i>ideal+radius&&best>=0)break;
            if(i<=start||!Boundary(s,i))continue;
            char c=s[i-1];double penalty="。！？；.!?\n".IndexOf(c)>=0?0:",，、：;:".IndexOf(c)>=0?.25:char.IsWhiteSpace(c)?.4:.82;
            double score=Math.Abs(i-ideal)+penalty*radius;
            if(score<cost){cost=score;best=i;}
        }
        return best<0?s.Length:best;
    }
    static readonly Dictionary<string,string> MathSymbols=new Dictionary<string,string>{
        {"alpha","α"},{"beta","β"},{"gamma","γ"},{"delta","δ"},{"epsilon","ε"},{"sigma","σ"},
        {"leq","≤"},{"geq","≥"},{"neq","≠"},{"times","×"},{"pm","±"},{"cdot","·"}
    };
    internal static string InlineSymbols(string text){
        if(!text.Contains("\\")&&!text.Contains("_{")&&!text.Contains("^{"))return text;
        text=Regex.Replace(text,@"\\([a-z]+)(?![a-zA-Z])",m=>MathSymbols.ContainsKey(m.Groups[1].Value)?MathSymbols[m.Groups[1].Value]:m.Value);
        return Regex.Replace(text,@"([_^])\{([a-zA-Z]|\d+)\}","$1$2");
    }
    internal static string Printable(string value){
        value=InlineSymbols(value);
        // Linearize only simple, un-nested expressions. Keep grouping explicit.
        if(value.Contains(@"\frac"))value=Regex.Replace(value,@"\\frac\s*\{([\p{L}\d_^. +−-]+)\}\s*\{([\p{L}\d_^. +−-]+)\}","($1)/($2)");
        if(value.Contains("∼"))value=Regex.Replace(value,@"https?://[^\s<>]+",m=>m.Value.Replace('∼','~'));
        // SimHei lacks dagger glyphs. Keep their meaning rather than printing .notdef.
        if(value.Contains("†")||value.Contains("‡")){
            bool han=Regex.IsMatch(value,@"[\u3400-\u9fff]");
            value=value.Replace("†",han?"单剑号":"[dagger]").Replace("‡",han?"双剑号":"[double dagger]");
        }
        return Regex.Replace(value,@"[⁰¹²³⁴⁵⁶⁷⁸⁹]+|[₀₁₂₃₄₅₆₇₈₉]+",m=>("₀₁₂₃₄₅₆₇₈₉".Contains(m.Value[0])?"_":"^")+m.Value.Normalize(System.Text.NormalizationForm.FormKC)).Replace('−','-').Replace("□","[?]");
    }
    static List<string> Wrap(string text,double width,double indent,int limit,Func<string,double> measure){
        var lines=new List<string>();int start=0,last=0;double used=indent;
        foreach(Match m in Tokens.Matches(text)){
            int i=m.Index;string word=m.Value;
            if(word.EndsWith("\n")){lines.Add(text.Substring(start,i-start).Trim());start=last=i+word.Length;used=0;continue;}
            double advance=measure(word);
            if(used+advance>width){
                if(last<=start)return null;
                lines.Add(text.Substring(start,last-start).Trim());if(lines.Count>=limit)return null;
                start=last;while(start<i&&text[start]==' ')start++;
                used=measure(text.Substring(start,i-start));
                if(used+advance>width)return null;
            }
            used+=advance;int end=i+word.Length;
            if(Boundary(text,end))last=end;
        }
        if(start<text.Length)lines.Add(text.Substring(start).Trim());
        return lines.Count>0&&lines.Count<=limit?lines:null;
    }
    internal static PaperSheet Layout(PaperPage p,CancellationToken token){
        var sheet=new PaperSheet();
        using(var measure=XGraphics.CreateMeasureContext(new XSize(p.Width,p.Height),XGraphicsUnit.Point,XPageDirection.Downwards)){
            var widths=new Dictionary<string,double>();var font=new XFont("SimHei",10,XFontStyle.Regular,new XPdfFontOptions(PdfFontEncoding.Unicode));
            Func<string,double> units=word=>{
                if(word.Length==0)return 0;
                double n;if(!widths.TryGetValue(word,out n)){
                    n=word==" "?.5:measure.MeasureString(word,font).Width/10;
                    widths[word]=n;
                }return n;
            };
            XFont latin=null;var latinWidths=new Dictionary<string,double>();
            Func<string,double> referenceUnits=word=>{
                if(word.Length==0||!PaperReference.Latin(word))return units(word);
                if(latin==null)latin=new XFont(PaperReference.LatinFont,10,XFontStyle.Regular,new XPdfFontOptions(PdfFontEncoding.Unicode));
                double n;if(!latinWidths.TryGetValue(word,out n))latinWidths[word]=n=word==" "?.25:measure.MeasureString(word,latin).Width/10;
                return n;
            };
            double normal=Math.Max(8.5,Math.Min(13,Math.Round(p.Font*2)/2));
            foreach(var b in p.Blocks){
                token.ThrowIfCancellationRequested();
                if(b.Exclude||b.Keep||b.Kind=="插图"||b.Kind=="公式"||b.Value==null||b.Value==b.Raw||b.Original)continue;
                var a=new Area{Block=b,Left=Math.Max(0,b.X-1.5),Right=Math.Min(p.Width,b.R+1.8),Top=Math.Max(0,b.Y-.7),Bottom=Math.Min(p.Height,b.B+1.25)};sheet.Areas.Add(a);
                // Allow for italic overhang and antialiasing; never extend into a neighbour.
                foreach(var o in p.Blocks){
                    if(o==b)continue;
                    if(o.R>a.Left&&o.X<a.Right){if(o.B<=b.Y)a.Top=Math.Max(a.Top,o.B);if(o.Y>=b.B)a.Bottom=Math.Min(a.Bottom,o.Y);}
                    if(o.B>a.Top&&o.Y<a.Bottom){if(o.R<=b.X)a.Left=Math.Max(a.Left,o.R);if(o.X>=b.R)a.Right=Math.Min(a.Right,o.X);}
                }
                if(b.Value.Length==0){a.Lines=new List<string>();a.Size=normal;continue;}
                bool title=b.Kind=="标题",caption=b.Kind=="图注"||b.Kind=="脚注",body=b.Kind=="正文";
                a.Center=b.Kind=="机构"||title&&(b.Column<0||Regex.IsMatch(b.Raw,@"(?i)^(abstract|摘要)$"))||caption&&b.Column<0&&b.Height<normal*1.45;
                double preferred=title?normal*(b.Column<0?1.55:1.17):caption?normal*.88:normal;
                double minimum=b.Kind=="脚注"||b.Kind=="参考文献"?7:caption?7.5:Math.Max(8,normal*.8);
                string text=Printable(b.Value.Trim());
                // Never erase a display, an omitted region, or another paragraph to make room.
                bool clash=p.Blocks.Any(o=>o!=b&&Math.Min(o.R,b.R)-Math.Max(o.X,b.X)>1&&Math.Min(o.B,b.B)-Math.Max(o.Y,b.Y)>1.25);
                if(!clash&&b.X>=0&&b.R<=p.Width+1&&b.Y>=0&&b.B<=p.Height+1&&b.Width>=12&&!b.Raw.Contains("�")&&!text.Contains("[?]")){
                    for(double size=Math.Floor(preferred*2)/2;size>=minimum;size-=.5){
                        int limit=1+(int)Math.Floor((b.Height-size*1.03)/(size*1.17));if(limit<1)continue;
                        double indent=body&&!b.Continuation&&limit>2&&b.Width>size*14&&Regex.IsMatch(text,@"^[\u3400-\u9fff]")?size*2:0;
                        var width=b.Kind=="参考文献"?referenceUnits:units;
                        var lines=Wrap(text,b.Width-.6,indent,limit,w=>width(w)*size);
                        if(lines==null&&indent>0){indent=0;lines=Wrap(text,b.Width-.6,0,limit,w=>units(w)*size);}
                        if(lines==null)continue;
                        a.Lines=lines;a.Size=size;a.Indent=indent;
                        a.Step=lines.Count>1?Math.Min(size*1.5,(b.Height-1.03*size)/(lines.Count-1)):0;break;
                    }
                }
                if(a.Lines==null){sheet.Notes.Add(b);a.Note=sheet.Notes.Count;}
            }
        }
        return sheet;
    }
}
}
