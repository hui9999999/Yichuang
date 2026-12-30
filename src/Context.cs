using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
namespace Yichuang {
public sealed partial class Engine {
    internal static readonly string[] Styles={"自然流畅","忠实直译","文学润色","口语交流","专业技术","商务正式","自定义"};
    internal static string StyleName(string s){return s=="直译"?Styles[1]:Styles.Contains(s)?s:Styles[0];}
    internal string LocalStyle=Styles[0],LocalPrompt="";
    internal string StyleOf(ModelProfile p){return p.BilingualOnly?Styles[0]:StyleName(p.Hunyuan?LocalStyle:p.Style);}
    internal string CustomOf(ModelProfile p){return p.BilingualOnly?"":(p.Hunyuan?LocalPrompt:p.Prompt)??"";}
    internal string StyleKey {get{return StyleOf(Active)+"\0"+CustomOf(Active);}}
    sealed class Writing {
        internal string Style,Custom,Previous="",Draft="";
        internal TermPlan Terminology=new TermPlan();
        internal bool ExactDraft,Fresh,Batch,Paper,Speculative,Transient;
        internal string Key {get{return string.Join("\0",Style,Custom,Previous,Draft,ExactDraft.ToString(),Paper.ToString());}}
        internal string Instruction(bool shortText){
            switch(Style){
                case "忠实直译":return "忠实保留原文用词、句式和语序，不改写、不引申。";
                case "文学润色":return "用贴合原作的叙述口吻，讲究节奏和画面感，避免翻译腔，不增添情节。";
                case "口语交流":return "像日常对话一样简洁自然，保留说话人的语气和礼貌程度。";
                case "学术论文":return "用自然、简练的学术语言，保持术语一致，准确保留条件、否定、因果方向、公式、数字和引用编号。"+(shortText?"":"明确指标和数量各自修饰的对象，区分模型结构、数据集和实验结果。");
                case "专业技术":return "用准确一致的专业术语，保留代码、变量、数字和单位。";
                case "礼貌表达":return "礼貌、自然地传达请求或意见，不添加原文没有的承诺和信息。";
                case "简洁直接":return "使用简洁、直接的短句，保留所有事实、条件和否定。";
                case "商务正式":return "使用得体、清晰、正式的商务用语，准确保留日期、金额与承诺。";
                case "自定义":return "遵循以下翻译要求。";
                default:return "按目标语言习惯自然表达，避免逐字直译，不增删事实。";
            }
        }
    }
    Writing Options(ModelProfile p,string style){
        string selected=style==null?StyleOf(p):(style=="学术论文"||InputStyles.Contains(style))?style:StyleName(style);
        var custom=CustomOf(p);
        if(selected=="自定义"&&string.IsNullOrWhiteSpace(custom))throw new IOException("请先在模型管理中填写自定义翻译要求。");
        return new Writing{Style=selected,Custom=p.Hunyuan&&selected!="自定义"?"":custom};
    }
    // Preserve the exact original separators, blank lines and indentation even if the model normalizes them.
    static readonly Regex Breaks=new Regex(@"(\r\n|\r|\n)");
    static readonly Regex Reserved=new Regex(@"(`[^`\r\n]+`|https?://[^\s<>]+)");
    static string CompactLines(string value){
        return string.Join("\n",Regex.Split(value,@"\r\n|\r|\n").Where(x=>!string.IsNullOrWhiteSpace(x)).Select(x=>x.Trim()));
    }
    internal static string Align(string original,string translated){
        var lines=Breaks.Split(original);var values=Regex.Split(translated,@"\r\n|\r|\n").Where(x=>!string.IsNullOrWhiteSpace(x)).ToArray();
        int next=0;
        for(int i=0;i<lines.Length;i+=2){
            string line=lines[i],trim=line.Trim();if(trim.Length==0)continue;
            if(next==values.Length)return null;
            int start=line.IndexOf(trim,StringComparison.Ordinal);
            lines[i]=line.Substring(0,start)+values[next++].Trim()+line.Substring(start+trim.Length);
        }
        return next==values.Length?string.Concat(lines):null;
    }
    static string Tail(string text,int size){
        int start=Math.Max(0,text.Length-size);if(start>0&&char.IsLowSurrogate(text[start]))start++;
        return text.Substring(start);
    }
    internal Task<string> Polish(string text,string draft,string target,string style,CancellationToken ct,Action<string> update=null){
        if(string.IsNullOrWhiteSpace(draft))throw new ArgumentException("请先完成初译。");
        if(style=="自定义"&&string.IsNullOrWhiteSpace(LocalPrompt))style=Styles[0];
        return TranslateParts(text,target,0,ct,update,null,PolishModel,false,style,draft);
    }
    async Task<string> TranslateParts(string text,string target,int priority,CancellationToken ct,Action<string> update,Action<string> phase,ModelProfile model,bool refine,string style,string draft=null,bool fresh=false,string paperTerms=null,string paperContext=null,string fileTerms=null,string domain="",bool transient=false){
        ct.ThrowIfCancellationRequested();if(string.IsNullOrWhiteSpace(text))return text;
        // Keep the service available between chunks and while a local request is queued.
        bool local=UsesLocalService(model);if(local)BeginLocalUse();
        try{
        target=Direction(text,target);
        if(model.BilingualOnly&&target!="简体中文"&&target!="英语")throw new IOException("极速轻量模型（Haidass 2.0）仅支持简体中文与英语互译，请切换到其他模型。");
        var vocabulary=Vocabulary;
        var options=Options(model,style);options.Fresh=fresh||transient;options.Transient=transient;options.Paper=paperTerms!=null||options.Style=="学术论文";int limit=model.BilingualOnly?450:priority>=3?850:1100;
        var output=new StringBuilder();var lines=Breaks.Split(text);
        var drafts=draft==null?null:Breaks.Split(draft);
        string context=paperContext??"";
        for(int i=0;i<lines.Length;i+=2){
            ct.ThrowIfCancellationRequested();if(i>0)output.Append(lines[i-1]);
            int end=i;string part=lines[i];
            if(!model.BilingualOnly&&part.Length<=limit&&!Reserved.IsMatch(part)&&Regex.IsMatch(part,@"\p{L}")&&vocabulary.Resolve(part,target,context,paperTerms??fileTerms,domain).Hints.Count==0){
                int size=part.Length,count=1;
                for(int j=i+2;j<lines.Length&&count<12;j+=2){
                    size+=lines[j-1].Length+lines[j].Length;if(size>limit||Reserved.IsMatch(lines[j]))break;
                    if(string.IsNullOrWhiteSpace(lines[j]))continue;
                    if(!Regex.IsMatch(lines[j],@"\p{L}"))break;
                    if(vocabulary.Resolve(lines[j],target,context,paperTerms??fileTerms,domain).Hints.Count>0)break;
                    end=j;count++;
                }
            }
            if(end>i)part=string.Concat(lines.Skip(i).Take(end-i+1));
            string groupDraft=draft==null?"":drafts.Length==lines.Length?string.Concat(drafts.Skip(i).Take(end-i+1)):draft;
            var pieces=Reserved.Split(part);
            var draftPieces=Reserved.Split(groupDraft);
            for(int j=0;j<pieces.Length;j++){
                if(j%2!=0){output.Append(pieces[j]);continue;}
                string reference=draftPieces.Length==pieces.Length?draftPieces[j]:groupDraft;
                int offset=0;
                foreach(string chunk in Split(pieces[j],limit)){
                    ct.ThrowIfCancellationRequested();string raw=chunk.Trim();
                    int from=(int)((long)offset*reference.Length/pieces[j].Length);offset+=chunk.Length;
                    int to=(int)((long)offset*reference.Length/pieces[j].Length);
                    if(from>0&&from<reference.Length&&char.IsLowSurrogate(reference[from]))from--;
                    if(to<reference.Length&&char.IsLowSurrogate(reference[to]))to++;
                    if(to-from>1600){to=from+1600;if(char.IsLowSurrogate(reference[to]))to++;}
                    if(!Regex.IsMatch(raw,@"\p{L}")){output.Append(chunk);continue;}
                    int start=chunk.IndexOf(raw,StringComparison.Ordinal);
                    string prefix=update==null?null:output.ToString()+chunk.Substring(0,start);
                    options.Previous=context;
                    options.Draft=CompactLines(reference.Substring(from,to-from));
                    options.ExactDraft=drafts!=null&&drafts.Length==lines.Length&&draftPieces.Length==pieces.Length&&chunk.Length==pieces[j].Length&&reference.Length<=1600;
                    bool multiple=Breaks.IsMatch(raw);
                    options.Terminology=vocabulary.Resolve(raw,target,context,paperTerms??fileTerms,domain);
                    string result=await Dispatch(priority,model,refine,raw,target,options.Terminology.Prompt,ct,t=>{if(!multiple&&update!=null)update(prefix+t);},phase,options).ConfigureAwait(false);
                    if(result==null){
                        // A merged or missing paragraph cannot safely be mapped onto the source.
                        var rows=Breaks.Split(chunk);
                        for(int k=0;k<rows.Length;k+=2){
                            if(string.IsNullOrWhiteSpace(rows[k]))continue;
                            string rowDraft=drafts!=null&&drafts.Length==lines.Length?drafts[i+k]:null;
                            rows[k]=await TranslateParts(rows[k],target,priority,ct,null,phase,model,refine,options.Style,rowDraft,fresh,paperTerms,null,fileTerms,domain,transient).ConfigureAwait(false);
                        }
                        result=string.Concat(rows);
                    }else result=chunk.Substring(0,start)+result+chunk.Substring(start+raw.Length);
                    output.Append(result);
                    if(update!=null)update(output.ToString());
                    if(chunk.Length>=24||multiple)context=Tail(raw,120)+" → "+Tail(result.Trim(),120);
                }
            }
            i=end;
        }
        return output.ToString();
        }finally{if(local){EndLocalUse();if(RuntimeActivity!=null)RuntimeActivity(ModelProfile.Builtin,false);}}
    }
}
}
