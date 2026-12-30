using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
namespace Yichuang {
public sealed partial class Engine {
    internal async Task<string> WebTranslate(string text,string lang,int priority,ModelProfile model,string style,bool fresh,CancellationToken token,Action<string> update){
        using(var job=WebSlot(model.Id).Begin(model,token)){
            return await TranslateParts(text,lang,priority,job.Token,update,null,model,false,style,fresh:fresh).ConfigureAwait(false);
        }
    }
    // Only plain, adjacent lines from the same page. A rejected batch is never
    // cached: the reader will retry its individual lines with normal prompts.
    internal async Task<string[]> WebBatch(string[] lines,string lang,int priority,ModelProfile model,string style,bool fresh,CancellationToken token,bool independent=false,bool refine=false){
        if(!model.Local||lines==null||lines.Length<2||lines.Length>8||
            lines.Any(x=>string.IsNullOrWhiteSpace(x)||x.Length>200||x!=x.Trim()||Regex.IsMatch(x,@"[\r\n\[\]`]|https?://"))||lines.Sum(x=>x.Length)>500)return null;
        var target=Direction(lines[0],lang);
        if(lines.Any(x=>Direction(x,lang)!=target||ShortEnglishQuestion(x,target)))return null;
        var slot=refine?refineSlot:independent?WebSlot(model.Id):directSlot;
        using(var job=slot.Begin(model,token)){
            var options=Options(model,style);
            string prefix=CachePrefix(model,false)+options.Key+"\0"+target+"\0";
            // A combined prompt cannot disambiguate the same word in independent paragraphs.
            var vocabulary=Vocabulary;
            if(lines.Any(x=>vocabulary.Resolve(x,target).Hints.Count!=0))return null;
            var keys=lines.Select(x=>prefix+"\0"+x).ToArray();
            var values=new string[lines.Length];
            if(!fresh)for(int i=0;i<lines.Length;i++)TryCache(keys[i],out values[i]);
            var missing=Enumerable.Range(0,lines.Length).Where(i=>values[i]==null).ToArray();
            if(missing.Length==0)return values;
            if(missing.Length==1){
                int i=missing[0];
                values[i]=await TranslateParts(lines[i],target,priority,job.Token,null,null,model,false,style,fresh:fresh).ConfigureAwait(false);
                return values;
            }
            string input=string.Join("\n",missing.Select((idx,n)=>"["+(n+1)+"] "+lines[idx]));
            options.Batch=options.Fresh=true;
            string output=await Dispatch(priority,model,false,input,target,"",job.Token,t=>{},null,options).ConfigureAwait(false);
            var rows=Regex.Split(output.Trim(),@"\r\n|\r|\n");
            if(rows.Length!=missing.Length)return null;
            for(int n=0;n<rows.Length;n++){
                int i=missing[n];var tag="["+(n+1)+"]";var row=rows[n].Trim();
                if(!row.StartsWith(tag,StringComparison.Ordinal))return null;
                string text=row.Substring(tag.Length).Trim();
                if(Abnormal(lines[i],text)||QualityIssue(lines[i],text,target)!=null||Regex.IsMatch(text,@"\[\d+\]"))return null;
                values[i]=text;
            }
            job.Token.ThrowIfCancellationRequested();
            foreach(int idx in missing)Remember(keys[idx],values[idx]);
            return values;
        }
    }
}
}
