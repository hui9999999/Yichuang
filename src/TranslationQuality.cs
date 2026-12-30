using System;
using System.Linq;
using System.IO;
using System.Text.RegularExpressions;
namespace Yichuang {
public sealed partial class Engine {
    // Only reject strong degeneration signals. Preserve deliberate repetitions in the original.
    internal static bool Abnormal(string raw,string value){
        if(string.IsNullOrWhiteSpace(value))return true;
        if(value.Length==1&&value[0]<128&&char.IsLetter(value[0])&&raw.Count(c=>c>='\u3400'&&c<='\u9fff')>=12)return true;
        if(value.Length<12)return false;
        int run=1;
        for(int i=1;i<value.Length;i++){
            char c=value[i];run=c==value[i-1]?run+1:1;
            if(run==12&&(char.IsPunctuation(c)||char.IsSymbol(c))&&
               ("()（）[]{}【】".IndexOf(c)>=0||value.All(x=>x==c||char.IsWhiteSpace(x)))&&
               !raw.Contains(new string(c,6)))return true;
        }
        if(value.Length<32)return false;
        // Require at least six repetitions accounting for almost the entire answer.
        for(int length=1;length<=Math.Min(80,value.Length/6);length++){
            if(string.CompareOrdinal(value,0,value,length,length)!=0)continue;
            int i=length*2;
            while(i<value.Length&&value[i]==value[i%length])i++;
            if(i>=length*6&&i>=value.Length-2&&value.Take(length).Any(char.IsLetter)&&
               !raw.Contains(value.Substring(0,length*2)))return true;
        }
        return false;
    }
    // Keep the stronger question prompt for short standalone Chinese questions.
    // Indirect speech (e.g. 我不知道他是谁) need not become an English question.
    static readonly Regex IdentityQuestion=new Regex(@"^[\u3400-\u9fffA-Za-z· ]{1,15}(?:是谁|是哪位)[?？]?$",RegexOptions.CultureInvariant);
    static bool IsIdentityQuestion(string raw){
        return IdentityQuestion.IsMatch(raw)&&!Regex.IsMatch(raw,"知道|清楚|明白|记得|问|猜|查|告诉|了解|确认|管|无论|不论|在意|关心|决定|说明|解释|看看|想想|忘了|好奇");
    }
    static bool ShortEnglishQuestion(string raw,string target){
        if(target!="英语"||raw.Length>80||!Regex.IsMatch(raw,@"[\u3400-\u9fff]")||Regex.IsMatch(raw,@"[\r\n。！!；;]|[?？]."))return false;
        return raw.EndsWith("？")||raw.EndsWith("?")||raw.EndsWith("吗")||IsIdentityQuestion(raw);
    }
    internal static bool MissedQuestion(string raw,string value){
        // Chinese names and quoted terms may legitimately remain beside English words.
        if(!Regex.IsMatch(value,"[A-Za-z]"))return true;
        if(value.Count(c=>c>='\u3400'&&c<='\u9fff')>raw.Length+2)return true;
        if(IsIdentityQuestion(raw)){
            if(!Regex.IsMatch(value,@"(?i)\bwho\b"))return true;
            if(Regex.IsMatch(value,@"[?？]\s*[\p{L}\p{N}]"))return true;
        }
        return false;
    }
    internal sealed class QualityWarning : IOException {
        internal QualityWarning(string issue):base(issue+"，请核对原文或换用其他模型。"){}
    }
    // Compare a multiset rather than a digit string: order and thousands
    // separators can legitimately change. Ignore ordinary small number words.
    static readonly Regex Figures=new Regex(@"(?<![0-9])[-−]?(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]+)*(?:[ \t]*%)?");
    static string[] NumericTokens(string text){
        text=Regex.Replace(text,@"⟦\d+⟧|\[\d+\]","");
        return Figures.Matches(text.Normalize(System.Text.NormalizationForm.FormKC)).Cast<Match>()
            .Select(m=>m.Value.Replace("−","-").Replace(",","").Replace(" ","").Replace("\t",""))
            .OrderBy(x=>x,StringComparer.Ordinal).ToArray();
    }
    static bool ImportantFigure(string x){return x.Length>=3||x.EndsWith("%")||x.StartsWith("-");}
    internal static bool AcademicEcho(string raw,string value){
        return new[]{"各自修饰的对象","区分模型结构、数据集和实验结果","准确保留条件、否定、因果方向"}.Any(x=>value.Contains(x)&&!raw.Contains(x));
    }
    internal static bool PromptEcho(string raw,string value){
        return AcademicEcho(raw,value)||new[]{"按以下术语表","原文中的阿拉伯数字","保留所有 ⟦","只翻译正文","不要输出术语表","仅供衔接的上文","上文仅供衔接","以下初译仅供参考","保持术语一致，准确保留条件","请使用以下术语：","注意只需要输出翻译后的结果","只输出润色后的译文"}.Any(x=>value.Contains(x)&&!raw.Contains(x));
    }
    internal static string QualityIssue(string raw,string value,string target){
        if(PromptEcho(raw,value))return "译文混入了翻译提示";
        if(Regex.IsMatch(raw,@"\d")){
            var expected=NumericTokens(raw);var actual=NumericTokens(value);
            if((expected.Any(ImportantFigure)||actual.Any(ImportantFigure))&&!expected.Where(ImportantFigure).SequenceEqual(actual.Where(ImportantFigure)))
                return "译文中的关键数字、版本号或百分比与原文不一致";
            // Do not reject ordinary small numbers spelled out in translation.
            if(expected.Length>0&&expected.Length==actual.Length&&!expected.SequenceEqual(actual))
                return "译文中的数字与原文不一致";
        }
        // Do not flag short labels, names, code or deliberate same-language input.
        int letters=raw.Count(char.IsLetter);
        if(letters>=75&&Regex.Matches(raw,@"[。！？!?]|\.(?:\s|$)").Count>=2&&value.Count(char.IsLetter)*12<letters)
            return "译文过短，可能漏译了部分句子";
        if(raw.Trim()==value.Trim()&&letters>=24){
            bool toChinese=target=="简体中文"||target=="繁体中文";
            if(toChinese&&!Regex.IsMatch(raw,@"[\u3400-\u9fff]")&&Regex.Matches(raw,@"[a-zA-Z]{2,}").Count>=6||
               target=="英语"&&Regex.Matches(raw,@"[\u3400-\u9fff]").Count>=20)return "模型只返回了原文";
        }
        return null;
    }
    static string NaturalHint(string raw,string target){
        if(target!="简体中文"&&target!="繁体中文")return "";
        if(Regex.IsMatch(raw,@"[\u3040-\u30ff]"))return "日语省略主语时结合语境判断，指代不明时不擅自补人称，保留原有语气。";
        if(Regex.IsMatch(raw,@"(?i)\b(?:API|SDK|SQL|JSON|HTTP|GPU|CPU|NPU|compiler|runtime|repository|database)\b"))
            return "按技术文档习惯表达，保留标识符、缩写、单位和版本号。";
        if(raw.Length>=30&&Regex.IsMatch(raw,"[“”「」]"))return "区分叙述和对白，保持说话人的口吻与称谓。";
        return "";
    }
    static void ValidateOutput(string raw,string value,bool builtin,bool question){
        if(question&&MissedQuestion(raw,value))
            throw new IncompleteLocalTranslation("本地模型未能将问句翻译成英语，请重试或切换模型。");
        if(!Abnormal(raw,value))return;
        const string message="译文疑似异常或不完整，请补充上下文或切换模型重试。";
        if(builtin)throw new IncompleteLocalTranslation(message);
        throw new IOException(message);
    }
}
}
