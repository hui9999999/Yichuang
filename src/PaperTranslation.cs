using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
namespace Yichuang {
public partial class Documents {
    internal PaperSettings Paper=new PaperSettings();
    internal List<PaperPage> Reviewed;
    internal string PaperNotice;
    internal sealed class Passage {
        internal PaperPage Page;
        internal PaperBlock Block;
        internal string Source,Warning,Hint;
        internal PaperReference Citation;
        internal string ModelText {get{return Citation==null?Source:Citation.Title;}}
        internal string Restore(string value){return Citation==null?value:Citation.Restore(value);}
        internal bool Reviewed,TermHit,Partial;
        bool splitAuthors;
        internal string Value {get{return splitAuthors?Parts[0].Value+" "+Parts[1].Value:string.Concat(Parts.Select(b=>b.Value));}}
        internal List<PaperBlock> Parts=new List<PaperBlock>();
        internal void Set(string text){
            // A split author list stays in its source column. Never redistribute
            // a translated title into the space occupied by authors on another page.
            splitAuthors=Citation!=null&&Parts.Count==2&&text.StartsWith(Parts[0].Raw+" ",StringComparison.Ordinal);
            if(splitAuthors){
                Parts[0].Value=Parts[0].Raw;Parts[0].Original=true;
                Parts[1].Value=text.Substring(Parts[0].Raw.Length+1);Parts[1].Original=text==Source;return;
            }
            int used=0;double remaining=Parts.Sum(b=>Math.Max(1,b.Width*b.Height));
            for(int i=0;i<Parts.Count;i++){
                var b=Parts[i];double space=Math.Max(1,b.Width*b.Height);
                int ideal=used+(int)Math.Round((text.Length-used)*space/remaining);
                int end=i==Parts.Count-1?text.Length:PaperSheet.BreakAt(text,used,ideal);
                b.Original=text==Source;b.Continuation=i>0;
                b.Value=text.Substring(used,end-used);used=end;remaining-=space;
            }
        }
    }
    internal static List<Passage> Plan(List<PaperPage> pages,PaperSettings opt){
        var result=new List<Passage>();Passage prior=null;PaperPage last=null;bool refs=false;Passage foot=null;bool acrossFigure=false;
        foreach(var page in pages)for(int i=0;i<page.Blocks.Count;i++){
            var b=page.Blocks[i];bool heading=PaperReference.Heading.IsMatch(b.Raw);
            if(heading)refs=true;
            else if(refs&&b.Kind=="标题"&&Regex.IsMatch(b.Raw,@"^(?:[A-Z]\. |Appendix|附录|Supplementary|Acknowledg)",RegexOptions.IgnoreCase))refs=false;
            if(b.Exclude)continue;
            if(heading||b.Kind=="参考文献"||refs&&(b.Kind=="正文"||b.Kind=="列表"||b.Kind=="脚注")){
                prior=foot=null;acrossFigure=false;
                b.Kind=heading?"标题":"参考文献";
                if(!heading){
                    PaperReference.JoinContinuation(page,i);
                    if(!b.Keep&&opt.References)b.Raw=PaperReference.ComposeAccents(b.Raw);
                }
                var entry=new Passage{Page=page,Block=b,Source=b.Raw};entry.Parts.Add(b);
                if(!heading&&!b.Keep&&opt.References){
                    var previous=result.LastOrDefault();
                    if(previous!=null&&previous.Block.Kind=="参考文献"&&previous.Parts.Count==1&&!previous.Parts[0].Keep&&
                       (previous.Page.Number+1==page.Number||previous.Page==page&&previous.Block.Column!=b.Column)&&
                       PaperReference.AuthorFragment(previous.Source)&&!PaperReference.StartsEntry(b.Raw)){
                        string joined=previous.Source+" "+b.Raw;
                        var citation=PaperReference.Parse(joined);
                        if(citation!=null){
                            previous.Source=joined;previous.Citation=citation;previous.Warning=null;previous.Block=previous.Parts[0];
                            previous.Parts.Add(b);continue;
                        }
                    }
                    entry.Citation=PaperReference.Parse(b.Raw);
                }
                if(!opt.References||!heading&&entry.Citation==null){
                    // This is a planning decision, not a manual keep flag on the preview.
                    entry.Block=b.Copy();entry.Block.Keep=true;
                    if(opt.References&&!b.Keep)entry.Warning="未能可靠区分文献题名与出版信息，已保留原文";
                }
                result.Add(entry);continue;
            }
            if(b.Kind=="插图"||b.Kind=="图注")acrossFigure=true;
            if(b.Kind=="插图"&&!opt.Illustrations)continue;
            if(opt.Join&&b.Kind=="脚注"){
                if(foot!=null&&foot.Page==page&&foot.Block.Keep==b.Keep&&foot.Block.Column!=b.Column&&Regex.IsMatch(foot.Source,@"[,a-z-]$")&&Regex.IsMatch(b.Raw,@"^[a-z]")){
                    foot.Source=PaperPage.JoinText(foot.Source,b.Raw);foot.Parts.Add(b);continue;
                }
            }
            if(b.Kind=="标题"||b.Kind=="列表"||refs||b.Kind=="公式"||b.Keep&&b.Kind=="正文")prior=null;
            if(b.Kind=="正文"&&!b.Keep&&opt.Join&&prior!=null&&page.Number-last.Number<=1&&
                (page!=last||prior.Parts.Last().Column!=b.Column||(prior.Source.EndsWith("-")||acrossFigure&&Regex.IsMatch(b.Raw,@"^[a-zα-ω]"))&&b.Y>=prior.Parts.Last().Y)&&!Regex.IsMatch(prior.Source,@"[.!?。！？:：][”’""']?[⁰¹²³⁴⁵⁶⁷⁸⁹]*$" )&&
                Regex.IsMatch(b.Raw,@"^(?:[a-zA-Zα-ωΑ-Ω\u3400-\u9fff(（]|\d+(?:[-–]|\.\d|%|\s))")){
                prior.Source=PaperPage.JoinText(prior.Source,b.Raw);prior.Parts.Add(b);last=page;acrossFigure=false;continue;
            }
            var item=new Passage{Page=page,Block=b,Source=b.Raw};item.Parts.Add(b);result.Add(item);
            if(b.Kind=="脚注")foot=item;
            if(b.Kind=="标题")foot=null;
            if(b.Kind=="正文"&&!b.Keep&&!refs){prior=item;last=page;acrossFigure=false;}
        }
        // Keep the source crop with passages whose font mapping is incomplete.
        // This also works for Word, HTML and the reflowed PDF via the normal image path.
        var output=new List<Passage>();
        foreach(var t in result){
            bool ambiguous=AmbiguousRatio.IsMatch(t.Source);
            if((ambiguous||t.Source.Contains("�"))&&t.Block.Kind!="公式"&&t.Block.Kind!="插图"){
                t.Source=t.Source.Replace("�","□");t.Warning=ambiguous?"行内分式的分母范围请核对原图":"□ 处字形缺失，请核对原图";
                foreach(var part in t.Parts.Where(b=>b.Raw.Contains("�")||AmbiguousRatio.IsMatch(b.Raw))){
                    var original=part.Copy();original.Kind="公式";original.Keep=true;original.Raw="";
                    var image=new Passage{Page=pages.First(p=>p.Blocks.Contains(part)),Block=original,Source=""};
                    image.Parts.Add(original);output.Add(image);
                }
            }
            output.Add(t);
        }
        return output;
    }
    static readonly Regex AmbiguousRatio=new Regex(@"/\s*\d+\s*[−+-]\s*[A-Za-z][₀-₉⁰¹²³⁴⁵⁶⁷⁸⁹]");
    // Protect a complete expression, including what each operator connects.
    const string Scripts=@"⁰¹²³⁴⁵⁶⁷⁸⁹₀₁₂₃₄₅₆₇₈₉";
    const string NumberPattern=@"\d+(?:,\d{3}(?!\d))*(?:\.\d+)?%?";
    const string Variable=@"[A-Za-zα-ωΑ-Ω](?:[_^]\{?\d+\}?|["+Scripts+@"])*";
    const string Atom=@"(?:"+NumberPattern+@"|(?:cov|var|[A-Za-z])(?:\[[^\]\r\n]{1,48}\]|\([^()\r\n]{1,32}\))["+Scripts+@"]*|(?:"+Variable+@"){1,2}(?![A-Za-z])|\([^()\r\n]{1,28}\))";
    const string Relation=@"(?<![A-Za-z0-9])\|?"+Atom+@"\|?(?:\s*(?:<=|>=|!=|:=|[+−=<>≤≥≠≈×÷*/^±-])\s*[−-]?\|?"+Atom+@"\|?)+";
    static readonly Regex Expressions=new Regex(Relation);
    static readonly Regex ProtectedPaper=new Regex(@"https?://[^\s<>]+|[\w.+-]+@[\w.-]+\.\w+|\[\d+(?:\s*[,–-]\s*\d+)*\]|\$[^$\r\n]+\$|[□†‡]|"+Relation+@"|(?<![a-zA-Z])(?:cov|var|[A-Za-z])(?:\([^()\r\n]{1,28}\)|\[[^\]\r\n]{1,48}\])[²³]?|(?<![A-Za-z]{2})[A-Za-zα-ωΑ-Ω]["+Scripts+@"]+|["+Scripts+@"]+|"+NumberPattern);
    static string CanonicalPaper(string text){
        text=Regex.Replace(text,@"[！-～]",m=>((char)(m.Value[0]-0xfee0)).ToString());
        // A translated explanatory parenthesis next to a variable is not a new
        // function call. Keep all of its numbers and any nested math in the checks.
        text=Regex.Replace(text,@"(?<=[A-Za-z])(?=\([^()\r\n]{0,24}[\u3400-\u9fff]{4})"," ");
        return Regex.Replace(text.Replace("、",",").Replace('−','-'),@"(?<=\d),\s*(?=\d{4}\b)",", ");
    }
    internal static bool Intact(string text,string translated){
        if(string.IsNullOrWhiteSpace(translated))return false;
        // Only normalize ordinals actually written as digits in the source. “Second”
        // in the same sentence as “1st” must not create an extra numeric token.
        if(Regex.IsMatch(text,@"\b1st\b",RegexOptions.IgnoreCase))translated=translated.Replace("第一","第1");
        if(Regex.IsMatch(text,@"\b2nd\b",RegexOptions.IgnoreCase))translated=translated.Replace("第二","第2");
        if(Regex.IsMatch(text,@"\b3rd\b",RegexOptions.IgnoreCase))translated=translated.Replace("第三","第3");
        text=CanonicalPaper(text);translated=CanonicalPaper(translated);
        var values=ProtectedPaper.Matches(translated).Cast<Match>().Select(m=>m.Value.Replace(" ","")).ToList();
        foreach(Match m in ProtectedPaper.Matches(text))if(!values.Remove(m.Value.Replace(" ","")))return false;
        if(Regex.IsMatch(text,@"(?i)\b(?:is|equals|of|to) (?:course )?unity\b"))values.Remove("1");
        return values.Count==0;
    }
    async Task<string> MaskedPassage(string text){
        if(text.Contains("⟦"))return null;
        var parts=new List<string>();
        var masked=ProtectedPaper.Replace(text,m=>{parts.Add(m.Value);return "⟦"+parts.Count+"⟧";});
        if(parts.Count==0||!Regex.IsMatch(masked,@"\p{L}"))return null;
        var context=paperContext;string retry;
        try{paperContext="";retry=CleanPaperResult(masked,await Segment(masked,true));}
        catch(Engine.IncompleteLocalTranslation){return null;}
        finally{paperContext=context;}
        if(string.IsNullOrWhiteSpace(retry))return null;
        for(int i=0;i<parts.Count;i++){
            string tag="⟦"+(i+1)+"⟧";
            if(retry.IndexOf(tag,StringComparison.Ordinal)<0||retry.IndexOf(tag,StringComparison.Ordinal)!=retry.LastIndexOf(tag,StringComparison.Ordinal))return null;
            retry=retry.Replace(tag,parts[i]);
        }
        retry=CleanPaperResult(text,retry);
        return !retry.Contains("⟦")&&!retry.Contains("⟧")&&!Echoed(text,retry)&&Intact(text,retry)?retry:null;
    }
    async Task<string> TranslatePassage(string text){
        if(!Regex.IsMatch(text,@"\p{L}"))return text;
        bool protect=Expressions.IsMatch(text)||text.Contains("$");
        if(protect){var safe=await MaskedPassage(text);if(safe!=null&&safe!=text&&!MeaningRisk(text,safe))return safe;}
        string value=null,context=paperContext;
        try{
            for(int pass=0;pass<2;pass++){
                try{value=CleanPaperResult(text,await Segment(text,true));}catch(Engine.IncompleteLocalTranslation){value=null;}
                if(!string.IsNullOrWhiteSpace(value)&&!Echoed(text,value)&&Intact(text,value)&&value!=text){
                    if(!MeaningRisk(text,value)&&!AttachmentRisk(text,value))return value;
                    if(string.IsNullOrEmpty(paperContext))break;
                }
                if(string.IsNullOrEmpty(paperContext))break;
                paperContext="";
            }
        }finally{paperContext=context;}
        if((Paper.Translator??engine.Active).Hunyuan&&value!=null&&(Echoed(text,value)||MeaningRisk(text,value)||AttachmentRisk(text,value)||!Intact(text,value))){
            try{
                var plain=await engine.Translate(text,target,5,token,scoped:true,profile:Paper.Translator??engine.Active,style:"忠实直译",paperTerms:paperHints,domain:PaperDomain);
                plain=CleanPaperResult(text,plain);
                if(plain!=text&&!Risk(text,plain,Engine.Direction(text,target)))return plain;
            }catch(Engine.IncompleteLocalTranslation){}
        }
        if(!string.IsNullOrEmpty(value)&&Intact(text,value)&&!Echoed(text,value)&&!MeaningRisk(text,value))return value;
        // Footnote markers are often swallowed or confused with a number by small MT models.
        // Use a separate plain-text anchor and require exactly one occurrence before restoring it.
        var anchored=await FootnotePassage(text);if(anchored!=null)return anchored;
        return protect?text:(await MaskedPassage(text)??text);
    }
    async Task<string> FootnotePassage(string text){
        if(!text.Contains("[FN")&&Regex.IsMatch(text,@"[a-zA-Z]{3}[⁰¹²³⁴⁵⁶⁷⁸⁹]+(?=[,.;: ]|$)")){
            var marks=new List<string>();
            string saved=Regex.Replace(text,@"(?<=[a-zA-Z]{3})[⁰¹²³⁴⁵⁶⁷⁸⁹]+(?=[,.;: ]|$)",m=>{marks.Add(m.Value);return "[FN"+marks.Count+"]";});
            try{
                var candidate=CleanPaperResult(saved,await Segment(saved,true));
                if(string.IsNullOrEmpty(candidate))return null;
                for(int i=0;i<marks.Count;i++){
                    string anchor="[FN"+(i+1)+"]";
                    if(candidate.IndexOf(anchor,StringComparison.Ordinal)<0||candidate.IndexOf(anchor,StringComparison.Ordinal)!=candidate.LastIndexOf(anchor,StringComparison.Ordinal))return null;
                    candidate=candidate.Replace(anchor,marks[i]);
                }
                if(!candidate.Contains("[FN")&&!Risk(text,candidate,Engine.Direction(text,target)))return candidate;
            }catch(Engine.IncompleteLocalTranslation){}
        }
        return null;
    }
    // Do not split decimal points, abbreviations, bracketed citations or math spans.
    internal static List<string> Sentences(string source){
        var result=new List<string>();int start=0;
        var span=ProtectedPaper.Match(source);
        foreach(Match m in Regex.Matches(source,@"[.!?](?=\s+|$)|[。！？]")){
            while(span.Success&&span.Index+span.Length<=m.Index)span=span.NextMatch();
            if(span.Success&&span.Index<=m.Index)continue;
            if(m.Value=="."&&Regex.IsMatch(source.Substring(Math.Max(0,m.Index-10),Math.Min(10,m.Index)),@"(?i)\b(?:e\.g|i\.e|et al|figs?|eqs?|sec|ref|vs|dr|mr|mrs|prof|no|[a-z])$"))continue;
            result.Add(source.Substring(start,m.Index+1-start));start=m.Index+1;
        }
        if(start<source.Length)result.Add(source.Substring(start));return result;
    }
    internal static bool Untranslated(string source,string value,string lang){
        if(string.IsNullOrWhiteSpace(value)||Echoed(source,value))return true;
        if(value==source&&lang=="英语"&&Regex.IsMatch(source,@"[\u3400-\u9fff]{2,}"))return true;
        if(value==source&&Regex.IsMatch(source,@"[a-z]{3,}")&&!Regex.IsMatch(source,@"[\u3400-\u9fff]")&&lang!="英语")return true;
        if(!lang.Contains("中文")||Regex.IsMatch(source,@"[\u3400-\u9fff]"))return false;
        if(!Regex.IsMatch(source,@"[a-z]{3,}"))return false;
        if(!Regex.IsMatch(value,@"[\u3400-\u9fff]"))return true;
        return Regex.Matches(value,@"\b[a-zA-Z]{2,}(?:[ \t]+[a-zA-Z]{2,}){6,}\b").Cast<Match>().Any(m=>source.Contains(m.Value));
    }
    // Only retry a rejected paragraph; never send the rest of the page or switch providers.
    // Partial recovery is explicit and each returned sentence must pass the same checks.
    async Task<string> RecoverPassage(Passage t,string source,string lang){
        var pieces=Sentences(source);
        string context=paperContext,hints=paperHints;
        int budget=(Paper.Translator??engine.Active).Local?18:6,failed=0;
        var result=new System.Text.StringBuilder();
        try{
            paperContext="";
            foreach(var piece in pieces){
                token.ThrowIfCancellationRequested();var s=piece.Trim();string v=s;
                if(Regex.IsMatch(s,@"\p{L}")&&Engine.Direction(s,target)==lang){
                    if(budget>0){
                        budget--;
                        paperHints=string.Join("\n",Glossary(hints??"").Where(h=>HasTerm(s,h[0])).Select(h=>h[0]+"="+h[1]));
                        try{
                            v=pieces.Count==1?CleanPaperResult(s,await engine.Translate(s,target,5,token,scoped:true,profile:Paper.Translator,style:"忠实直译",domain:PaperDomain)):CleanPaperResult(s,await Segment(s,true));
                        }catch(Engine.IncompleteLocalTranslation){v=null;}
                        if((Risk(s,v,lang)||Untranslated(s,v,lang))&&budget>0&&Regex.IsMatch(s,@"[a-zA-Z]{3}[⁰¹²³⁴⁵⁶⁷⁸⁹]")){
                            budget--;v=await FootnotePassage(s);
                        }
                        if((Risk(s,v,lang)||Untranslated(s,v,lang))&&budget>0&&ProtectedPaper.IsMatch(s)){
                            budget--;v=await MaskedPassage(s);
                        }
                    }
                    if(v==s||Risk(s,v,lang)||Untranslated(s,v,lang)){v=s;failed++;}
                }
                if(s.Length==0)result.Append(piece);
                else result.Append(piece.Substring(0,piece.Length-piece.TrimStart().Length)).Append(v).Append(piece.Substring(piece.TrimEnd().Length));
            }
        }finally{paperContext=context;paperHints=hints;}
        var combined=result.ToString();
        if(combined==source||!Intact(source,combined)||Echoed(source,combined)||MeaningRisk(source,combined))return source;
        if(failed>0){t.Partial=true;t.Warning="逐句补译后仍有 "+failed+" 句保留原文，请核对。"+t.Warning;}
        return combined;
    }
    internal static IEnumerable<string[]> Glossary(string terms){
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string line in terms.Split('\n')){
            var pair=line.Split(new[]{'='},2).Select(t=>t.Trim()).ToArray();
            if(pair.Length==2&&pair.All(t=>t.Length>0)&&seen.Add(pair[0]))yield return pair;
        }
    }
    string paperHints,paperContext;
    internal string PaperDomain {get{return Paper.Subject>0&&Paper.Subject<Subjects.Length?Subjects[Paper.Subject]:"";}}
    internal static string CheckLayout(List<PaperPage> pages){
        var blocks=pages.SelectMany(p=>p.Blocks).Where(b=>!b.Exclude).ToList();
        return pages.Count+" 页"+(pages.Any(p=>p.Miner)?" · MinerU "+pages.Count(p=>p.Miner)+" 页":"")+" · 双栏 "+pages.Count(p=>p.Columns==2)+" 页 · OCR "+pages.Count(p=>p.Ocr)+" 页 · 公式 "+blocks.Count(b=>b.Kind=="公式")+
            " 组 · 待核对 "+blocks.Count(b=>!b.Keep&&(b.Raw.Contains("�")||b.Raw.EndsWith("-")))+" 段";
    }
    internal static readonly string[] Subjects={"自动识别","因果推断","人工智能","计算机科学","数学与统计","医学","仅自定义"};
    // Allow CJK next to an acronym, but not e.g. AI in train or мир in кумир.
    static bool WordPart(char c){return char.IsDigit(c)||char.IsLetter(c)&&(c<0x0300||c>=0x0370&&c<=0x052f||c>=0x1e00&&c<=0x1eff);}
    internal static bool HasTerm(string source,string term){
        if(string.IsNullOrEmpty(term))return false;
        int pos=0;
        while((pos=source.IndexOf(term,pos,StringComparison.OrdinalIgnoreCase))>=0){
            int end=pos+term.Length;
            if((pos==0||!WordPart(term[0])||!WordPart(source[pos-1]))&&
                (end==source.Length||!WordPart(term[term.Length-1])||!WordPart(source[end])))return true;
            pos++;
        }
        return false;
    }
    internal static List<string[]> DomainTerms(List<PaperPage> pages,int subject=0){
        var text=string.Join("\n",pages.SelectMany(p=>p.Blocks).Where(b=>!b.Keep&&!b.Exclude).Select(b=>b.Raw));
        if(subject==6)return new List<string[]>();
        var words="This note=本文\nThis paper=本文\nIn this paper=在本文中";
        if(subject==1||subject==0&&Regex.IsMatch(text,@"(?i)\b(?:causal (?:effects?|inference)|confounding bias|instrumental variables?|confounders?)\b"))
            words+="\ncollider=碰撞节点\ncolliders=碰撞节点\nparents=父节点\ndescendant=后代节点\ninstrumental variables=工具变量\ninstrumental variable=工具变量\nconfounding bias=混杂偏倚\nselection-induced bias=选择引起的偏倚\nselection bias=选择偏倚\ncausal effect=因果效应\neffect estimates=效应估计\nconfounder=混杂因素\nconfounders=混杂因素\ninstruments=工具变量\npropensity score=倾向得分\nback-door criterion=后门准则\nbias-amplifying=放大偏倚的\nbias=偏倚\ntreatment=处理\ncovariate=协变量\nnon-linear=非线性";
        if(subject==2||subject==0&&Regex.IsMatch(text,@"(?i)\b(?:neural networks?|residual learning)\b"))
            words+="\nlarge language model=大语言模型\nattention mechanism=注意力机制\ndeep learning=深度学习\nresidual learning=残差学习\nresidual network=残差网络\nneural network=神经网络\nconvolutional layer=卷积层\ntraining error=训练误差\ntest error=测试误差\nensemble=集成\nidentity mapping=恒等映射\nshortcut connections=快捷连接\nresidual networks=残差网络\nresidual nets=残差网络\nfeature maps=特征图\nobject detection=目标检测\nplain networks=普通网络\nvanishing/exploding gradients=梯度消失或爆炸\ntraining accuracy=训练准确率";
        if(subject==3||subject==0&&Regex.IsMatch(text,@"(?i)\b(?:operating system|compiler|database)\b"))
            words+="\noperating system=操作系统\ncompiler=编译器\nthread=线程\ncache=缓存\ndatabase=数据库\ntime complexity=时间复杂度\nsource code=源代码";
        if(subject==4||subject==0&&Regex.IsMatch(text,@"(?i)\b(?:variance|regression|estimator)\b"))
            words+="\nconditional expectation=条件期望\nvariance=方差\nstandard deviation=标准差\nregression=回归\nconfidence interval=置信区间\nestimator=估计量\nlikelihood=似然";
        if(subject==5||subject==0&&Regex.IsMatch(text,@"(?i)\b(?:clinical trial|placebo)\b"))
            words+="\nclinical trial=临床试验\nplacebo=安慰剂\nadverse event=不良事件\nrandomized controlled trial=随机对照试验\npatient=患者\ntreatment=治疗";
        return Glossary(words).Where(pair=>HasTerm(text,pair[0])).ToList();
    }
    internal static string TermSuggestion(List<PaperPage> pages,string term,int subject=0){
        var pair=DomainTerms(pages,subject).FirstOrDefault(p=>p[0]==term);return pair==null?"":pair[1];
    }
    static readonly Regex TermPreface=new Regex(@"^\s*(?:将「[^」\r\n]{1,100}」译为「[^」\r\n]{1,100}」[；。:：;\s]*)+\s*");
    internal static string CleanPaperResult(string source,string value){
        if(string.IsNullOrEmpty(value)||source.Contains("译为"))return value;
        string cleaned=TermPreface.Replace(value,"").Trim();
        // 1 billion = 十亿, not 亿. Correct an unconverted unit only if its exact
        // original number always carries this unit. Keep the numeric token unchanged for Intact.
        if(source.IndexOf("billion",StringComparison.OrdinalIgnoreCase)>=0){
            foreach(Match m in Regex.Matches(source,@"(?i)(?<![\d.])(\d+(?:\.\d+)?)\s+billion\b")){
                string n=@"(?<![\d.])"+Regex.Escape(m.Groups[1].Value)+@"(?![\d.])";
                int count=Regex.Matches(source,n).Count;
                if(count==Regex.Matches(source,n+@"\s+billion\b",RegexOptions.IgnoreCase).Count&&count==Regex.Matches(cleaned,n).Count)
                    cleaned=Regex.Replace(cleaned,"("+n+@")\s*亿","$1 十亿");
            }
        }
        return cleaned.Length==0?value:cleaned;
    }
    static bool Echoed(string source,string value){
        if(string.IsNullOrWhiteSpace(value))return true;
        if(Regex.IsMatch(value,@"^\s*(?:原文|译文|翻译结果)[:：]")&&!Regex.IsMatch(source,@"^(?:原文|译文|翻译结果|Original|Translation)[:：]",RegexOptions.IgnoreCase))return true;
        if(!source.Contains("译为")&&Regex.IsMatch(value,@"将\s*[「『“][^」』”\r\n]{1,100}[」』”]\s*译为"))return true;
        if(!source.Contains("译为")&&TermPreface.IsMatch(value))return true;
        return Engine.PromptEcho(source,value);
    }
    static bool MeaningRisk(string source,string value){
        if(Regex.IsMatch(source,@"(?i)\bexcept\s*[†‡*]\s+(?:is\s+|are\s+)?reported\s+on\b")&&
            Regex.IsMatch(value,@"除\s*[†‡*]\s*(?:以)?外[，, ]*(?:其余|其他)"))return true;
        if(Regex.IsMatch(source,@"(?i)\bprevails? (?:over|in) all\b")&&value.Contains("优于所有"))return true;
        if(Regex.IsMatch(source,@"(?i)\b(?:for which|such that|satisf(?:y|ies|ying))\s+\|?[A-Za-zα-ωΑ-Ω]")&&
            Regex.IsMatch(value,@"(?:不符合|不满足|不成立|不适用)\s*\|?[A-Za-zα-ωΑ-Ω]"))return true;
        return Regex.IsMatch(source,@"(?i)\bwith strict inequality (?:holding )?(?:if|when|whenever)\b")&&Regex.IsMatch(value,@"(?:只要|若|如果|当)\s*严格不等");
    }
    static bool Suspicious(string source,string value,string lang){
        if(string.IsNullOrWhiteSpace(value)||Echoed(source,value)||!Intact(source,value))return true;
        if(lang.Contains("中文")&&MeaningRisk(source,value))return true;
        if(value.Length>=25&&Regex.IsMatch(value,@"(.{12,60}).{0,32}\1" )&&!Regex.IsMatch(source,@"(.{12,60}).{0,32}\1"))return true;
        if(source.Length<36)return false;
        if(value.Length*12<source.Length||value.Length>source.Length*6)return true;
        if(lang.Contains("中文")&&Regex.IsMatch(source,@"[a-z]{4}")&&!Regex.IsMatch(value,@"[\u3400-\u9fff]"))return true;
        return Regex.IsMatch(value,@"(.{16,70})\1\1");
    }
    // Flag mismatched modifiers without changing a model's numbers or named entities.
    internal static bool AttachmentRisk(string source,string value){
        if(string.IsNullOrEmpty(value))return false;
        if(Regex.IsMatch(value,@"具有[^，。；]{1,14}层网络的网络|网络的网络结构的网络"))return true;
        foreach(Match m in Regex.Matches(source,@"(?i)\bon\s+([a-z][\w-]*\d[\w-]*)\s+with\s+\d+(?:\s*(?:,|and|or)\s*\d+)*\s+layers?\b"))
            if(Regex.IsMatch(value,@"\d+\s*层的\s*"+Regex.Escape(m.Groups[1].Value)+@"(?![a-zA-Z0-9-])",RegexOptions.IgnoreCase))return true;
        return false;
    }
    internal Action<PaperPage,int> PageDone;
    internal Action<double> Fraction;
    internal List<Passage> Results;
    internal List<PaperPage> OutputPages;
    internal string Language {get{return target;}}
    internal bool Bilingual {get{return parallel;}}
    internal static string Summary(List<Passage> plan){
        var refs=plan.Where(t=>t.Block.Kind=="参考文献").ToList();
        string detail=refs.Count==0?"":refs.All(t=>t.Block.Keep&&t.Warning==null)?" · 参考文献原样保留":" · 参考文献题名已译 "+refs.Count(t=>!t.Block.Keep&&!t.Partial&&t.Value!=t.Source)+" / "+refs.Count+" 块";
        return "已翻译 "+plan.Count(t=>!t.Block.Keep&&!t.Partial&&t.Value!=t.Source)+" 段 · 部分翻译 "+plan.Count(t=>t.Partial)+" 段 · 保留原文 "+plan.Count(t=>!t.Block.Keep&&t.Value==t.Source)+" 段 · 公式 "+plan.Count(t=>t.Block.Kind=="公式"&&t.Source.Length>0)+" 组 · 匹配术语 "+plan.Count(t=>t.TermHit)+" 段 · 精校通过 "+plan.Count(t=>t.Reviewed)+" 段 · 待核对 "+plan.Count(t=>t.Warning!=null)+" 处"+detail;
    }
    internal static bool Risk(string source,string value,string lang){
        return Suspicious(source,value,lang)||lang.Contains("中文")&&AttachmentRisk(source,value)||source.EndsWith("-")||value==source&&Regex.IsMatch(source,@"[A-Za-z]{4}")&&lang.Contains("中文");
    }
    static string NormalizeTerms(string source,string value,List<string[]> matched){
        if(value==source)return value;
        if(Regex.IsMatch(source,@"(?i)^This (?:paper|note)\b")&&matched.Any(m=>m[1]=="本文"))value=Regex.Replace(value,@"^本(?:注文|注记|说明文)","本文");
        if(Regex.IsMatch(source,@"(?i)^This attitude\b"))value=Regex.Replace(value,@"^本文态度","这种态度");
        foreach(var m in matched){
            if(m[1]=="神经网络"||m[1]=="梯度消失或爆炸")value=Regex.Replace(value,@"具有([数几十百千0-9]+层)网络的网络","具有$1的网络");
            if(m[1]=="集成"&&Regex.IsMatch(source,@"(?i)\bensemble of (?:these |the )?(?:[\w-]+ ){0,3}(networks?|nets?|models?)\b"))
                value=Regex.Replace(value,@"(网络|模型)的集合", "$1的集成");
            if(m[1]=="碰撞节点")value=value.Replace("对撞机","碰撞节点").Replace("碰撞器","碰撞节点");
            if(m[1]=="父节点")value=value.Replace("父母粒子","父节点").Replace("父母节点","父节点");
            if(m[1]=="偏倚")value=value.Replace("偏差","偏倚");
            if(m[1]=="处理"){
                value=value.Replace("治疗分配","处理分配");
                if(!Regex.IsMatch(source,@"(?i)\b(patient|clinical|medical|therapy)\b"))value=value.Replace("治疗","处理");
            }
        }
        return value;
    }
    async Task<string> ReviewPassage(string source,string value){
        var model=Paper.Reviewer;var context=Paper.Hybrid?"":paperContext;
        var key=Digest(string.Join("\0","review-v1",model.Identity,Paper.Review.ToString(),target,source,value,paperHints,context));
        string saved;if(journal!=null&&recovered.TryGetValue(key,out saved))return saved;
        string reviewed=await engine.Translate(source,target,5,token,scoped:true,profile:model,refine:Paper.Review==2,style:"学术论文",paperTerms:paperHints,paperContext:context,paperDraft:value==source?null:value,domain:PaperDomain);
        return SaveProgress(key,CleanPaperResult(source,reviewed));
    }
    internal async Task TranslatePaper(string path,string output){
        if(Paper.Hybrid&&(!(Paper.Translator??engine.Active).Local||Paper.Review!=2||Paper.Reviewer==null))throw new IOException("智能混合翻译需要本地初译和已配置的精译模型。");
        var pages=Reviewed==null?await PaperPage.Read(path,Paper,report,token,false):Reviewed.Select(p=>p.Clone()).ToList();
        var plan=Plan(pages,Paper);if(plan.Count==0)throw new IOException("没有可导出的区块，请检查解析预览中的排除项。");
        var terms=Glossary(Paper.DocumentTerms+"\n"+Paper.Terms).ToList();
        var auto=Paper.Academic?DomainTerms(pages,Paper.Subject):new List<string[]>();
        foreach(var entry in auto)if(!terms.Any(t=>HasTerm(entry[0],t[0])))terms.Add(entry);
        terms=terms.OrderByDescending(x=>x[0].Length).ToList();
        report("译前检查 · "+CheckLayout(pages)+" · 候选术语 "+terms.Count);
        var seen=new HashSet<string>();int index=0;paperContext="";
        int published=0;var warnings=new SortedSet<int>();
        var blockPage=new Dictionary<PaperBlock,int>();
        foreach(var pg in pages)foreach(var b in pg.Blocks)blockPage[b]=pg.Number;
        var lastIndex=new Dictionary<int,int>();
        for(int pi=0;pi<plan.Count;pi++){
            var item=plan[pi];int prev;
            if(!lastIndex.TryGetValue(item.Page.Number,out prev)||pi>prev)lastIndex[item.Page.Number]=pi;
            foreach(var b in item.Parts){
                int pnum;
                if(blockPage.TryGetValue(b,out pnum)&&(!lastIndex.TryGetValue(pnum,out prev)||pi>prev))lastIndex[pnum]=pi;
            }
        }
        for(int pi=0;pi<plan.Count;pi++){
            var t=plan[pi];
            token.ThrowIfCancellationRequested();
            while(PageDone!=null&&published<pages.Count){
                int last;
                if(lastIndex.TryGetValue(pages[published].Number,out last)&&pi<=last)break;
                PageDone(pages[published++],pages.Count);
            }
            if(Fraction!=null)Fraction((double)index/plan.Count);
            report("第 "+t.Page.Number+" 页  ·  "+t.Block.Kind+"  "+(++index)+" / "+plan.Count);
            if(t.Warning!=null)warnings.Add(t.Page.Number);
            if(t.Block.Keep||string.IsNullOrWhiteSpace(t.Source)){t.Set(t.Source);continue;}
            string lang=Engine.Direction(t.ModelText,target);
            if(t.Block.Kind=="标题"||t.Citation!=null)paperContext="";
            if(t.Block.Kind=="标题"&&PaperReference.Heading.IsMatch(t.Source)&&lang=="简体中文"){
                t.Set(Regex.Replace(t.Source,@"(?i)References|Bibliography","参考文献"));continue;
            }
            var personal=engine.Vocabulary.Resolve(t.ModelText,lang,paperContext,null,PaperDomain);
            var matched=new List<string[]>();
            foreach(var pair in terms){
                if(!HasTerm(t.ModelText,pair[0]))continue;
                // “Instruments” alone can also mean measuring devices or musical instruments.
                if(pair[0]=="instruments"&&auto.Contains(pair)&&!Regex.IsMatch(t.ModelText,@"(?i)\b(?:confounders?|instrumental variables?|IVs?)\b"))continue;
                if(auto.Contains(pair)&&(lang!="简体中文"||personal.Words.Any(h=>HasTerm(h,pair[0])||HasTerm(pair[0],h))))continue;
                if(!matched.Any(m=>HasTerm(m[0],pair[0]))||pair[0]=="bias")matched.Add(pair);
            }
            t.TermHit=matched.Count>0||personal.Hints.Count>0;t.Hint=paperHints=string.Join("\n",matched.Select(x=>x[0]+"="+x[1]));
            var applied=engine.Vocabulary.Resolve(t.ModelText,lang,paperContext,paperHints,PaperDomain);
            var normalizable=matched.Where(m=>auto.Contains(m)).ToList();
            foreach(var item in applied.Pairs)if(!matched.Any(m=>m[0].Equals(item[0],StringComparison.OrdinalIgnoreCase)))matched.Add(item);
            var prefix=Regex.Match(t.Source,@"^\d+(?:\.\d+)*[.)]?\s+");
            var source=t.Block.Kind=="列表"||t.Block.Kind=="标题"?t.Source.Substring(prefix.Length):t.ModelText;
            var context=paperContext;
            if(source.Length<75||t.Block.Kind!="正文")paperContext="";
            string value=!t.TermHit&&source=="Writing"&&lang=="简体中文"&&Paper.Academic&&index<plan.Count&&plan[index].Block.Kind=="公式"?"记为：":await TranslatePassage(source);
            if(Paper.Academic&&lang=="简体中文")value=NormalizeTerms(source,value,normalizable);
            Func<string,bool> mismatch=v=>Paper.Academic&&matched.Any(m=>m[0]!=m[1]&&!v.Contains(m[1])&&(!auto.Contains(m)||
                new[]{"工具变量","混杂偏倚","父节点","碰撞节点","处理","偏倚"}.Contains(m[1])));
            bool risk=Risk(source,value,lang)||mismatch(value);
            if(Paper.Review>0&&(Paper.Hybrid?risk&&Regex.IsMatch(source,@"[A-Za-z]{2,}|[\u3400-\u9fff]{2,}"):value!=source)){
                report("第 "+t.Page.Number+" 页 · 精校 "+index+" / "+plan.Count);
                string candidate=null;
                try{candidate=await ReviewPassage(source,value);}
                catch(Engine.IncompleteLocalTranslation){}
                catch(IOException){if(!Paper.Hybrid)throw;t.Warning=t.Warning??"精校服务异常，保留初译";}
                catch(TimeoutException){if(!Paper.Hybrid)throw;t.Warning=t.Warning??"精校超时，保留初译";}
                if(!Risk(source,candidate,lang)&&candidate!=source&&(value==source||candidate.Length<value.Length*1.6+8)&&
                    (source.Contains("\n")||!candidate.Contains("\n"))&&matched.All(m=>!value.Contains(m[1])||candidate.Contains(m[1]))){value=candidate;t.Reviewed=true;}
                else t.Warning=t.Warning??"精校未通过检查，保留初译或原文";
            }
            if(!Intact(source,value)||MeaningRisk(source,value)||Untranslated(source,value,lang)){
                t.Reviewed=false;
                report("第 "+t.Page.Number+" 页 · 逐句补译 "+index+" / "+plan.Count);
                value=await RecoverPassage(t,source,lang);
                if(value==source)t.Warning="未获可靠译文，已保留原文。"+t.Warning;
            }
            if(Risk(source,value,lang)){
                t.Warning=t.Warning??(AttachmentRisk(source,value)?"请核对层数与模型、数据集的对应关系或重复措辞":"疑似漏译、重复或符号不一致，请核对原文");
                if(Echoed(source,value)||!Intact(source,value)||MeaningRisk(source,value)){value=source;t.Partial=false;}
            }
            if(value!=source)value=CleanPaperResult(source,value);
            if(mismatch(value)||applied.Missing(value)!=null)t.Warning=t.Warning??"术语与词库不一致，请核对";
            if(t.Warning!=null){
                warnings.Add(t.Page.Number);
                foreach(var part in t.Parts.Skip(1))warnings.Add(pages.First(p=>p.Blocks.Contains(part)).Number);
            }
            paperContext=context;
            if(Paper.Academic&&t.Block.Kind=="正文"&&!t.Partial&&value!=source&&value.Length>15){
                int offset=Math.Max(0,value.Length-90);if(char.IsLowSurrogate(value[offset]))offset++;
                paperContext=value.Substring(offset);
            }
            foreach(var pair in matched){
                if(pair[0]==pair[1]||auto.Contains(pair))continue;
                int k=value.IndexOf(pair[1],StringComparison.Ordinal);
                if(t.Citation==null&&k>=0&&Paper.OriginalTerm&&seen.Add(pair[0])&&value.IndexOf(pair[0],StringComparison.OrdinalIgnoreCase)<0)
                    value=value.Insert(k+pair[1].Length,"（"+pair[0]+"）");
            }
            t.Set(t.Restore((source==t.ModelText?"":prefix.Value)+value));
        }
        while(PageDone!=null&&published<pages.Count)PageDone(pages[published++],pages.Count);
        Results=plan;OutputPages=pages;
        PaperNotice=(pages.Any(p=>p.Miner)?"MinerU "+pages.Count(p=>p.Miner)+" 页 · 原稿补全 "+pages.Sum(p=>p.Restored)+" 块 · 本地 "+pages.Count(p=>!p.Miner)+" 页 · ":"")+Summary(plan)+"  "+(warnings.Count>0?"请核对第 "+string.Join("、",warnings)+" 页的字形或译文。未通过检查的内容保留原文，可在质量报告中重译。":
            pages.Any(p=>p.Uncertain)?"复杂版面建议对照原稿复核图表和公式。":null);
        report("正在排版  ·  "+PaperSettings.Formats[Paper.Format]);
        PaperExport.Save(output,pages,plan,Paper,parallel,token);
        var overflow=pages.Where(p=>p.Overflow>0).ToList();
        if(Paper.FixedLayout&&overflow.Count>0)PaperNotice+=" 第 "+string.Join("、",overflow.Select(p=>p.Number))+" 页共 "+overflow.Sum(p=>p.Overflow)+" 块译文排在文末，按蓝色编号查阅。";
    }
}
}
