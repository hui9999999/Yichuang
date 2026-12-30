using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
namespace Yichuang {
public sealed partial class Engine {
    internal static readonly string[] InputStyles={"自然流畅","口语交流","礼貌表达","商务正式","简洁直接","专业技术","忠实直译"};
    internal ModelProfile InputLocal(){
        var current=Active;
        if(current!=ModelProfile.Missing&&current.Local)return current;
        var options=WebModels.Where(p=>p.Local).ToArray();
        return options.FirstOrDefault(p=>p.Embedded!=null)??options.FirstOrDefault()??ModelProfile.Missing;
    }
    // Never pass opaque identifiers and code to the translator or its context.
    // Split on whole tokens, not individual UTF-16 units (emoji sequences, flags).
    static readonly Regex InputLiteral=new Regex(@"(```[\s\S]*?(?:```|\z)|`[^`\r\n]*`|(?:https?://|www\.)[^\s<>，。！？]+|(?<![a-z0-9._+-])[a-z0-9._+-]+@[a-z0-9.-]+\.[a-z]{2,}|@[\p{L}\p{N}_.-]+|\]\([^\r\n)]*\)|(?m:^[ \t]*(?:#{1,6}|>|[-+*]|\d+[.)])[ \t]+)|\*{1,3}|~~|__|(?<!\w)_(?=\w)|(?<=\w)_(?!\w)|\[(?=[^\]\r\n]*\]\()|(?:[\uD83C-\uD83E][\uDC00-\uDFFF]|[\u2600-\u27BF])(?:\uFE0F|\u200D|[\uD83C-\uD83E][\uDC00-\uDFFF]|[\u2600-\u27BF])*)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(300));
    internal static string InputDirection(string text,string target){return Direction(InputLiteral.Replace(text," "),target);}
    internal async Task<string> InputTranslate(ModelProfile model,string text,string target,string style,bool fresh,CancellationToken token,Action<string> progress){
        if(string.IsNullOrWhiteSpace(text)||text.Length>16000)throw new IOException("请先输入或选中 1 至 16000 个字符。");
        if(model==null||model==ModelProfile.Missing)throw new IOException("输入翻译模型不可用，请重新选择。");
        using(var job=WebSlot(model.Id).Begin(model,token)){
            token=job.Token;
            var pieces=InputLiteral.Split(text);
            if(pieces.Count(p=>p.Any(char.IsLetter))>128)throw new IOException("格式片段过多，请分段选择后翻译。");
            target=InputDirection(text,target);if(!InputStyles.Contains(style))style=InputStyles[0];
            var result=new StringBuilder();
            for(int i=0;i<pieces.Length;i++){
                token.ThrowIfCancellationRequested();var part=pieces[i];
                if(i%2!=0||!part.Any(char.IsLetter)){result.Append(part);continue;}
                var prefix=result.ToString();
                string value=await TranslateParts(part,target,0,token,progress==null?null:(Action<string>)(s=>progress(prefix+s)),null,model,false,style,fresh:fresh,transient:true).ConfigureAwait(false);
                if(string.IsNullOrWhiteSpace(value))throw new IOException("译文为空，请重试。");
                result.Append(value);
            }
            token.ThrowIfCancellationRequested();return result.ToString();
        }
    }
}
}
