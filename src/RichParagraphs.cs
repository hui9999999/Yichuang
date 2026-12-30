using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Yichuang {
// Text nodes stay in the original tree. Never serialize links, field codes or
// attributes into prompts; split at hard boundaries instead of moving markup.
internal static class RichParagraphs {
    static readonly HashSet<string> Blocks=new HashSet<string>("body article section div p li h1 h2 h3 h4 h5 h6 th td dt dd blockquote caption figcaption br hr".Split(' '));
    static readonly HashSet<string> Protected=new HashSet<string>("script style pre code kbd samp svg math textarea ruby img audio video".Split(' '));
    static readonly HashSet<string> WordBreaks=new HashSet<string>("p br cr tab sym fldChar instrText drawing object pict footnoteReference endnoteReference".Split(' '));
    internal static List<List<XText>> Read(XDocument doc,bool word){
        var result=new List<List<XText>>();var current=new List<XText>();
        Action flush=()=>{if(current.Count>0){result.Add(current);current=new List<XText>();}};
        XNamespace w=doc.Root.Name.Namespace;
        int field=0;
        foreach(var n in doc.DescendantNodes()){
            var el=n as XElement;
            if(el!=null){
                string tag=el.Name.LocalName;
                if(word&&el.Name==w+"fldChar"){
                    string type=(string)el.Attribute(w+"fldCharType");
                    if(type=="begin")field++;if(type=="end"&&field>0)field--;
                }
                if(word?WordBreaks.Contains(tag):Blocks.Contains(tag)||Protected.Contains(tag))flush();
                continue;
            }
            var t=n as XText;if(t==null||t.Parent==null||string.IsNullOrWhiteSpace(t.Value))continue;
            if(word){
                if(field>0||t.Parent.Name!=w+"t"||t.Ancestors().Any(a=>a.Name==w+"fldSimple"||a.Name==w+"del"||a.Name==w+"moveFrom")){flush();continue;}
            }else if(!t.Ancestors().Any(a=>a.Name.LocalName=="body")||t.Ancestors().Any(a=>Protected.Contains(a.Name.LocalName)||
                string.Equals((string)a.Attribute("translate"),"no",StringComparison.OrdinalIgnoreCase)||Regex.IsMatch((string)a.Attribute("class")??"",@"(?:^|\s)notranslate(?:$|\s)"))){flush();continue;}
            if(current.Count>0&&Block(current[0],word)!=Block(t,word))flush();
            current.Add(t);
        }
        flush();return result;
    }
    static XElement Block(XText t,bool word){return t.Ancestors().FirstOrDefault(a=>word?a.Name.LocalName=="p":Blocks.Contains(a.Name.LocalName));}
    static string Wrap(string source,string value){
        string trimmed=source.Trim();int i=source.IndexOf(trimmed,StringComparison.Ordinal);
        return source.Substring(0,i)+value.Trim()+source.Substring(i+trimmed.Length);
    }
    // For ordinary prose keep the two sentences together instead of alternating
    // languages at every style boundary. Do not duplicate bookmarks or objects.
    static bool AppendTranslation(List<XText> nodes,string[] values){
        var paragraph=nodes[0].Ancestors().FirstOrDefault(a=>a.Name.LocalName=="p");
        if(paragraph==null||!paragraph.DescendantNodes().OfType<XText>().Where(t=>!string.IsNullOrWhiteSpace(t.Value)).SequenceEqual(nodes))return false;
        XNamespace ns=paragraph.Name.Namespace;
        bool word=nodes[0].Parent.Name==ns+"t"&&nodes[0].Parent.Parent.Name==ns+"r";
        if(word){
            if(paragraph.Elements().Any(x=>x.Name!=ns+"pPr"&&x.Name!=ns+"r"&&x.Name!=ns+"hyperlink"))return false;
            if(paragraph.Descendants(ns+"hyperlink").Any(x=>x.Elements().Any(r=>r.Name!=ns+"r")))return false;
            if(paragraph.Descendants(ns+"r").Any(r=>r.Elements().Any(x=>x.Name!=ns+"rPr"&&x.Name!=ns+"t")))return false;
        }else if(paragraph.Descendants().Any(a=>!PlainInline.Contains(a.Name.LocalName)||a.Attributes().Any(x=>x.Name.LocalName=="id"||x.Name.LocalName=="name")))return false;
        var copy=new XElement(paragraph);
        if(word)copy.Elements(ns+"pPr").Remove();
        var text=copy.DescendantNodes().OfType<XText>().Where(t=>!string.IsNullOrWhiteSpace(t.Value)).ToArray();
        if(text.Length!=values.Length)return false;
        for(int i=0;i<values.Length;i++)text[i].Value=values[i];
        var br=new XElement(ns+"br");paragraph.Add(word?new XElement(ns+"r",br):br);
        paragraph.Add(copy.Nodes().ToArray());return true;
    }
    static readonly HashSet<string> PlainInline=new HashSet<string>("a em strong b i u span small sub sup s mark q".Split(' '));
    static bool Valid(string s){return !string.IsNullOrWhiteSpace(s)&&s.IndexOfAny(new[]{'⟦','⟧','\r','\n'})<0;}
    internal static async Task Apply(List<XText> nodes,bool both,Func<string,Task<string>> translate,CancellationToken token){
        token.ThrowIfCancellationRequested();
        var source=nodes.Select(n=>n.Value).ToArray();string[] values=null;
        if(source.Length>1&&source.Length<=16&&source.Sum(s=>s.Length)<800&&source.All(Valid)){
            string masked=string.Concat(source.Select((s,i)=>(i==0?"":"⟦"+i+"⟧")+s));
            try{
                string answer=await translate(masked.Trim()).ConfigureAwait(false);
                var parts=Regex.Split(answer,@"⟦(\d+)⟧");
                if(parts.Length==2*source.Length-1&&Enumerable.Range(0,source.Length).All(i=>
                    (i==0||parts[i*2-1]==i.ToString())&&Valid(parts[i*2])&&
                    (source[i].Any(char.IsLetter)?parts[i*2].Any(char.IsLetter):source[i].Trim()==parts[i*2].Trim())))
                    values=source.Select((s,i)=>Wrap(s,parts[i*2])).ToArray();
            }catch(Engine.QualityWarning){}catch(Engine.IncompleteLocalTranslation){}
        }
        if(values==null){
            values=(string[])source.Clone();
            for(int i=0;i<source.Length;i++){
                token.ThrowIfCancellationRequested();if(!source[i].Any(char.IsLetter))continue;
                var text=await translate(source[i].Trim()).ConfigureAwait(false);
                if(string.IsNullOrWhiteSpace(text)||!source[i].Contains("⟦")&&(text.Contains("⟦")||text.Contains("⟧")))throw new Engine.QualityWarning("段落格式异常");
                values[i]=Wrap(source[i],text);
            }
        }
        token.ThrowIfCancellationRequested();
        if(both&&!source.SequenceEqual(values)&&AppendTranslation(nodes,values))return;
        for(int i=0;i<source.Length;i++)if(source[i]!=values[i])nodes[i].Value=both?source[i]+"  "+values[i]:values[i];
    }
}
}
