using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Yichuang {
public partial class Documents {
    internal string MarkdownNotice;
    async Task<string> MarkdownDocument(string input){
        MarkdownNotice=null;
        var model=Paper.Translator??engine.Active;
        var style=engine.StyleOf(model);
        var reader=new MarkdownReader(parallel,token,async (text,context)=>{
            token.ThrowIfCancellationRequested();
            string key=Digest("md-v2\0"+context+"\0"+text),saved;
            if(journal!=null&&recovered.TryGetValue(key,out saved))return saved;
            var value=await engine.Translate(text,target,5,token,profile:model,scoped:true,style:style,paperContext:context,fileTerms:Paper.DocumentTerms).ConfigureAwait(false);
            return SaveProgress(key,value);
        },target,Paper.DocumentTerms);
        reader.HasPersonal=cell=>engine.Vocabulary.Resolve(cell,Engine.Direction(cell,target)).Hints.Count>0;
        string output=await reader.Run(input,(i,total)=>{
            if(Fraction!=null)Fraction((i-1.0)/total);
            report("Markdown · 第 "+i+" / "+total+" 行");
        });
        if(reader.Review.Count>0)MarkdownNotice="有 "+reader.Review.Count+" 行未通过校验，已保留原文。请核对第 "+string.Join("、",reader.Review.Take(12))+(reader.Review.Count>12?" 等":"")+" 行。";
        return output;
    }
}

// Keep the original syntax and line terminators instead of rendering Markdown
// to HTML and attempting to reconstruct the source. Only prose goes to the model.
internal sealed class MarkdownReader {
    readonly bool both;
    readonly CancellationToken token;
    readonly Func<string,string,Task<string>> translate;
    internal readonly SortedSet<int> Review=new SortedSet<int>();
    readonly string target,terms;
    internal Func<string,bool> HasPersonal;
    internal MarkdownReader(bool bilingual,CancellationToken ct,Func<string,string,Task<string>> translator,string language=null,string glossary=null){
        both=bilingual;token=ct;translate=translator;target=language;terms=glossary??"";
    }
    static readonly Regex Container=new Regex(@"^(?:[ \t]*>[ \t]?)*[ \t]*(?:(?:[-+*]|\d{1,9}[.)])[ \t]+(?:\[[ xX-]\][ \t]+)?)?");
    static readonly Regex Fence=new Regex(@"^(`{3,}|~{3,})");
    static readonly Regex Rule=new Regex(@"^(?:={2,}|(?:-[ \t]*){3,}|(?:\*[ \t]*){3,}|(?:_[ \t]*){3,})$");
    static readonly Regex Divider=new Regex(@"^(?:\|\s*:?-+:?\s*\||\|?\s*:?-+:?\s*(?:\|\s*:?-+:?\s*)+\|?)$");
    static readonly Regex Letter=new Regex(@"\p{L}");
    static readonly Regex Slot=new Regex(@"⟦(\d+)⟧");
    static readonly Regex PlainToken=new Regex(@"\G(?:<!--.*?-->|</?[A-Za-z][^>]*>|<[^<>\s]+(?:@|:)[^<>\s]+>|&(?:#[xX]?[0-9a-fA-F]+|[a-zA-Z]+);|!?\[\[.*?\]\]|\[\^[^\]]+\]|\[\d+(?:[,\- ]+\d+)*\]|(?:https?://|www\.)[^\s<>|]+|[\w.+-]+@[\w.-]+\.[a-zA-Z]{2,}|\\\(.+?\\\)|\\\[.+?\\\]|\\[^\p{L}\d]|\{\{.*?\}\}|\{[#.][^}]+\}|(?:\*+|_+|~~|==|\[|\]|\|))");
    static string Body(string line){return line.Substring(Container.Match(line).Length);}
    static int Balanced(string s,int open,char left,char right){
        int depth=0;
        for(int i=open;i<s.Length;i++){
            if(s[i]=='\\'){i++;continue;}
            if(s[i]==left)depth++;
            if(s[i]==right&&--depth==0)return i+1;
        }
        return -1;
    }
    static int TokenEnd(string s,int i){
        char c=s[i];
        if(c=='`'||c=='$'){
            int n=1;while(i+n<s.Length&&s[i+n]==c)n++;
            if(c=='$'&&n==1&&(i+n==s.Length||char.IsWhiteSpace(s[i+n])))return i;
            for(int j=i+n;j<s.Length;){
                if(c=='$'&&s[j]=='\\'){j+=2;continue;}
                if(s[j]!=c){j++;continue;}
                int k=j+1;while(k<s.Length&&s[k]==c)k++;
                if(k-j==n&&(c!='$'||!char.IsWhiteSpace(s[j-1])))return k;
                j=k;
            }
            return i;
        }
        if(c=='<'&&s.IndexOf("<!--",i,StringComparison.Ordinal)==i){
            int end=s.IndexOf("-->",i+4,StringComparison.Ordinal);return end<0?s.Length:end+3;
        }
        if(c=='<'&&s.Length-i>=5){
            var tag=Regex.Match(s.Substring(i,Math.Min(12,s.Length-i)),@"^<(code|script|style|pre)\b",RegexOptions.IgnoreCase);
            if(tag.Success){string end="</"+tag.Groups[1].Value+">";int j=s.IndexOf(end,i,StringComparison.OrdinalIgnoreCase);return j<0?s.Length:j+end.Length;}
        }
        if(c=='!'&&i+1<s.Length&&s[i+1]=='['){
            int end=Balanced(s,i+1,'[',']');
            if(end>0){
                if(end<s.Length&&(s[end]=='('||s[end]=='[')){
                    int next=Balanced(s,end,s[end],s[end]=='('?')':']');
                    if(next>0)return next;
                }
                return end;
            }
        }
        if(c==']'&&i+1<s.Length&&(s[i+1]=='('||s[i+1]=='[')){
            int end=Balanced(s,i+1,s[i+1],s[i+1]=='('?')':']');if(end>0)return end;
        }
        if(char.IsLetterOrDigit(c)&&i>0&&char.IsLetterOrDigit(s[i-1]))return i;
        var m=PlainToken.Match(s,i);return m.Success?i+m.Length:i;
    }
    // Even entries are prose, odd entries are immutable spans. Do not split a
    // table at a pipe inside a code span, a link destination, a formula or \|.
    static List<string> Tokens(string s){
        var parts=new List<string>();int start=0;
        for(int i=0;i<s.Length;){
            int end=TokenEnd(s,i);if(end<=i){i++;continue;}
            parts.Add(s.Substring(start,i-start));parts.Add(s.Substring(i,end-i));start=i=end;
        }
        parts.Add(s.Substring(start));return parts;
    }
    static string Trimmed(string source,string value){
        string raw=source.Trim();if(raw.Length==0)return source;
        int start=source.IndexOf(raw,StringComparison.Ordinal);
        return source.Substring(0,start)+value.Trim()+source.Substring(start+raw.Length);
    }
    static string Safe(string value){
        // Never let generated text introduce a new cell, code span or HTML tag.
        return Regex.Replace(value.Trim(),@"[\\`*_$\[\]|<>~]",m=>"\\"+m.Value);
    }
    async Task<string> TranslatePiece(string source,string context){
        string raw=source.Trim();if(!Letter.IsMatch(raw))return source;
        string result=(await translate(raw,context).ConfigureAwait(false)).Trim();
        if(result==raw)return source;
        if(result.Length==0||result.IndexOfAny(new[]{'\r','\n','⟦','⟧'})>=0)throw new Engine.QualityWarning("段落格式异常");
        return Trimmed(source,Safe(result));
    }
    // A whole code span or formula may move with the clause it belongs to.
    // Paired delimiters and link boundaries must remain in their original order.
    static bool Movable(string text){return text.StartsWith("`")||text.StartsWith("$")||text.StartsWith(@"\(")||text.StartsWith(@"\[");}
    static string[] RestoreSlots(List<string> parts,string result){
        string[] rows=Slot.Split(result.Trim());
        if(rows.Length!=parts.Count)return null;
        var used=new HashSet<int>();int lastFixed=0;
        for(int i=1;i<rows.Length;i+=2){
            int id;
            if(!int.TryParse(rows[i],out id)||id<=0||id>parts.Count/2||!used.Add(id))return null;
            int original=id*2-1;
            if(!Movable(parts[original])){
                if(original<=lastFixed)return null;
                lastFixed=original;
            }else if(i!=original){
                // Never move an atom into/out of a link or emphasis range.
                int lo=Math.Min(original,i),hi=Math.Max(original,i);
                var crossed=new List<string>();
                for(int j=lo;j<=hi;j+=2)if(!Movable(parts[j]))crossed.Add(parts[j]);
                if(crossed.Count%2!=0)return null;
                for(int j=0;j<crossed.Count;j+=2)if(crossed[j]!=crossed[j+1]||!Regex.IsMatch(crossed[j],@"^(?:\*+|_+|~~|==)$"))return null;
            }
            rows[i]=parts[original];
        }
        for(int i=0;i<rows.Length;i+=2){
            if(rows[i].IndexOfAny(new[]{'\r','\n','⟦','⟧'})>=0)return null;
            if(i>0&&i+1<rows.Length&&Letter.IsMatch(parts[i])&&
               (rows[i-1]=="["||Regex.IsMatch(rows[i-1],@"^(?:\*+|_+|~~|==)$"))&&!Letter.IsMatch(rows[i]))return null;
            string trimmed=rows[i].Trim();
            if(trimmed.Length>0)rows[i]=Trimmed(rows[i],Safe(trimmed));
        }
        if(!rows.Where((x,i)=>i%2==0).Any(x=>Letter.IsMatch(x)))return null;
        return rows;
    }
    async Task<string[]> Spans(List<string> parts,string context){
        var values=parts.ToArray();
        if(parts.Count==1){values[0]=await TranslatePiece(parts[0],context);return values;}
        var masked=new StringBuilder();int count=0;
        for(int i=0;i<parts.Count;i++){
            if(i%2!=0)masked.Append("⟦").Append((i+1)/2).Append("⟧");
            else{masked.Append(parts[i]);if(Letter.IsMatch(parts[i]))count++;}
        }
        if(count==0)return values;
        if(parts.Count<=31&&masked.Length<800&&!parts.Any(x=>x.Contains("⟦")||x.Contains("⟧"))){
            // Supply the complete sentence, but keep previous prose out of labels
            // and equations: some small models echo the previous line verbatim.
            string result;
            try{result=await translate(masked.ToString().Trim(),"").ConfigureAwait(false);}
            catch(Engine.QualityWarning){result="";}
            catch(Engine.IncompleteLocalTranslation){result="";}
            var restored=RestoreSlots(parts,result);
            if(restored!=null){
                restored[0]=parts[0].Substring(0,parts[0].Length-parts[0].TrimStart().Length)+restored[0];
                string end=parts.Last();restored[restored.Length-1]+=end.Substring(end.TrimEnd().Length);
                return restored;
            }
        }
        // Missing/duplicate marker, malformed pair, or unsafe movement: recover
        // each prose span independently and reinsert the untouched syntax.
        for(int i=0;i<parts.Count;i+=2)values[i]=await TranslatePiece(parts[i],"").ConfigureAwait(false);
        return values;
    }
    string previous="";
    async Task<string> Prose(List<string> parts,bool cell,bool structured,string nl,int line){
        string original=string.Concat(parts);if(!Letter.IsMatch(original))return original;
        string context=cell||structured||original.Length<25?"":previous;
        try{
            var values=await Spans(parts,context).ConfigureAwait(false);
            string rendered=string.Concat(values);
            if(!cell&&!structured){
                // Context contains prose only, never hidden metadata or link targets.
                string text=string.Join(" ",values.Where((x,i)=>i%2==0)).Trim();
                if(text.Length>=8){
                    int start=Math.Max(0,text.Length-100);if(char.IsLowSurrogate(text[start]))start++;
                    previous=text.Substring(start);
                }
            }
            if(original==rendered)return original;
            if(!both)return rendered;
            if(parts.Count==1)return Trimmed(original,original.Trim()+(cell||structured?"<br>":nl)+rendered.Trim());
            // Show the complete reordered sentence for inline code and emphasis.
            // Never duplicate a link destination, image, reference or HTML node.
            if(!cell&&parts.Where((part,i)=>i%2!=0).All(part=>Movable(part)||Regex.IsMatch(part,@"^(?:\*+|_+|~~|==)$")))
                return Trimmed(original,original.Trim()+(cell||structured?"<br>":nl)+rendered.Trim());
            // Keep references and their targets only in the original. Put the
            // complete translated sentence beside it, not a patchwork of spans.
            string plain=string.Concat(values.Where((v,i)=>i%2==0||Movable(v))).Trim();
            if(plain.Length==0)return original;
            return Trimmed(original,original.Trim()+(cell||structured?"<br>":nl)+plain);
        }catch(Engine.QualityWarning){Review.Add(line);previous="";return original;}
         catch(Engine.IncompleteLocalTranslation){Review.Add(line);previous="";return original;}
    }
    // Short labels read in isolation often take the wrong sense (e.g. market
    // value instead of parameter value). Limit these defaults to table headers.
    static readonly Dictionary<string,string> Headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
        {"Item","项目"},{"Value","值"},{"Parameter","参数"},{"Default","默认值"},{"Name","名称"},{"Type","类型"},
        {"Unit","单位"},{"Description","说明"},{"Example","示例"},{"Notes","备注"},{"Required","是否必填"},
        {"Field","字段"},{"Version","版本"},{"Status","状态"},{"Method","方法"},{"Result","结果"}
    };
    async Task<string> Row(string body,bool table,bool structured,string nl,int line,bool header){
        var tokens=Tokens(body);
        if(!table)return await Prose(tokens,false,structured,nl,line);
        var output=new StringBuilder();int pos=0;
        for(int i=1;i<=tokens.Count;i+=2){
            if(i<tokens.Count&&tokens[i]!="|")continue;
            string cell=tokens[pos].Trim();
            string label;
            if(header&&i==pos+1&&Headers.TryGetValue(cell,out label)&&(HasPersonal==null||!HasPersonal(cell))&&!Documents.Glossary(terms).Any(x=>Documents.HasTerm(cell,x[0]))){
                output.Append(Trimmed(tokens[pos],both?cell+"<br>"+label:label));
            }else output.Append(await Prose(tokens.GetRange(pos,i-pos),true,true,nl,line));
            if(i<tokens.Count)output.Append('|');pos=i+1;
        }
        return output.ToString();
    }
    internal async Task<string> Run(string input,Action<int,int> progress){
        var lines=Regex.Split(input,@"(\r\n|\n|\r)");string nl=lines.Length>1?lines[1]:Environment.NewLine;
        string close=null;char fence='\0';int width=0;bool table=false;
        for(int i=0;i<lines.Length;i+=2){
            token.ThrowIfCancellationRequested();int number=1+i/2;progress(number,(lines.Length+1)/2);
            string raw=lines[i],prefix=Container.Match(raw).Value,body=raw.Substring(prefix.Length),trim=body.Trim();
            if(fence!='\0'){
                if(trim.Length>=width&&trim.All(c=>c==fence))fence='\0';continue;
            }
            if(close!=null){if(Regex.IsMatch(raw.Trim(),close,RegexOptions.IgnoreCase))close=null;continue;}
            string next=i+2<lines.Length?Body(lines[i+2]).Trim():"";
            if(i==0&&(raw.Trim()=="---"||raw.Trim()=="+++")&&lines.Where((x,k)=>k>0&&k%2==0).Any(x=>x.Trim()==raw.Trim()||raw.Trim()=="---"&&x.Trim()=="...")){
                close=raw.Trim()=="---"?@"^(---|\.\.\.)$":@"^\+\+\+$";continue;
            }
            var block=Fence.Match(body);
            if(block.Success){fence=body[0];width=block.Length;previous="";table=false;continue;}
            if(trim.Length==0){table=false;continue;}
            if(trim.StartsWith("$$")||trim.StartsWith(@"\[")){
                string end=trim[0]=='$'?"$$":@"\]";
                if(!trim.Substring(2).Contains(end)){close=Regex.Escape(end);continue;}
            }
            var env=Regex.Match(trim,@"^\\begin\{([\w*]+)\}");
            if(env.Success){string end=@"\end{"+env.Groups[1].Value+"}";if(!trim.Contains(end))close=Regex.Escape(end);continue;}
            var html=Regex.Match(trim,@"^<(script|style|pre|code|svg|textarea)\b",RegexOptions.IgnoreCase);
            if(html.Success){string end="</"+html.Groups[1].Value+">";if(trim.IndexOf(end,StringComparison.OrdinalIgnoreCase)<0)close=Regex.Escape(end);continue;}
            int comment=trim.IndexOf("<!--",StringComparison.Ordinal);
            if(comment>=0&&trim.IndexOf("-->",comment,StringComparison.Ordinal)<0){close="-->";continue;}
            if(trim.StartsWith("<!--"))continue;
            if(Rule.IsMatch(raw.Trim())||Regex.IsMatch(trim,@"^\[(?!\^)[^\]]+\]:")||Regex.IsMatch(trim,@"^\[![\w-]+\][+-]?$")||
               (Regex.IsMatch(raw,@"^(?: {4}|\t)")&&!Regex.IsMatch(prefix,@"(?:[-+*]|\d+[.)])\s")))continue;
            if(Divider.IsMatch(trim)){table=true;continue;}
            table=body.Contains("|")&&(table||Divider.IsMatch(next));
            var label=Regex.Match(body,@"^(?:#{1,6}[ \t]+|\[\^[^\]]+\]:[ \t]*)");
            if(label.Success){prefix+=label.Value;body=body.Substring(label.Length);}
            bool heading=label.Value.StartsWith("#")||Regex.IsMatch(next,@"^(?:=+|-+)$");
            if(heading||table||prefix.Length>0)previous="";
            string suffix=Regex.Match(body,heading?@"(?:\s+#+)?\s*$":@"(?:\\|\s+)$").Value;
            body=body.Substring(0,body.Length-suffix.Length);
            bool header=table&&Divider.IsMatch(next)&&(target=="简体中文"||target=="自动互译");
            lines[i]=prefix+await Row(body,table,heading||prefix.Length>0||suffix.Length>0,nl,number,header).ConfigureAwait(false)+suffix;
        }
        return string.Concat(lines);
    }
}
}
