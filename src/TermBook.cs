using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace Yichuang {
// Group, source language and target distinguish independent senses of one spelling.
internal sealed class Sense {
    public string Value="",Context="";
}
internal sealed class TermEntry {
    public string Word="",Aliases="",Source="自动",Target="简体中文",Group="通用",Mode="智能匹配",Note="";
    public bool Enabled=true;
    public List<Sense> Senses=new List<Sense>(); // first is the preferred fallback
    internal string Key {get{return Group+"\t"+Source+"\t"+Target+"\t"+Word;}}
    internal static string[] Parts(string text){return text.Split(new[]{'|','、','，',',',';','；'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x.Length>0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();}
}
internal sealed class TermBook {
    public int Version=1;
    public List<string> Groups=new List<string>{"通用"},Disabled=new List<string>();
    public List<TermEntry> Entries=new List<TermEntry>();
    internal static readonly string[] Modes={"智能匹配","优先采用","固定译法"};
    internal static readonly string[] Sources=new[]{"自动"}.Concat(Engine.Languages.Skip(1)).ToArray();
    internal static readonly string[] Targets=Engine.Languages.Skip(1).ToArray();
    static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=32*1024*1024,RecursionLimit=16};}
    internal string Encode(){return Json().Serialize(this);}
    internal TermBook Copy(){return Decode(Encode());}
    internal static TermBook Decode(string data){
        var json=Json();var obj=json.DeserializeObject(data) as Dictionary<string,object>;
        if(obj==null||!new[]{"Version","Entries","Groups","Disabled"}.All(obj.ContainsKey)||!(obj["Entries"] is object[]))throw new IOException("JSON 缺少术语库字段，请使用完整的译窗备份。");
        var book=json.ConvertToType<TermBook>(obj);
        if(book==null||book.Version!=1||book.Groups==null||book.Disabled==null||book.Entries==null)throw new IOException("无法识别术语库版本。请使用译窗导出的 JSON。");
        book.Validate();return book;
    }
    static string Field(string value,int max,bool required=false){
        var text=(value??"").Trim();
        if(required&&text.Length==0||text.Length>max||text.Any(char.IsControl))throw new IOException("请检查术语字段：必填项不能为空，且不能换行或过长。");
        return text;
    }
    internal void Validate(){
        if(Groups.Count==0||!Groups.Contains("通用")||Groups.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Groups.Count||Groups.Any(g=>Field(g,64,true)!=g||g=="全部分组")||Disabled.Any(g=>!Groups.Contains(g)))throw new IOException("术语分组缺失或重名。");
        var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var e in Entries){
            if(e==null||!Groups.Contains(e.Group)||!Sources.Contains(e.Source)||!Targets.Contains(e.Target)||!Modes.Contains(e.Mode)||e.Senses==null||e.Senses.Count==0)throw new IOException("请检查语言、策略、分组和候选译词。");
            e.Word=Field(e.Word,4096,true);e.Aliases=Field(e.Aliases,4096);e.Note=Field(e.Note,4096);
            if(e.Word.Contains("=")||!keys.Add(e.Key))throw new IOException("原词不能含等号。同组同语言的原词请在原条目中添加译词。");
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var v in e.Senses){
                if(v==null)throw new IOException("译词无效。");
                v.Value=Field(v.Value,4096,true);v.Context=Field(v.Context,2048);
                if(!seen.Add(v.Value))throw new IOException("同一译词只需添加一次，可合并语境关键词。");
            }
        }
    }
    internal static TermBook Load(string file,string legacy){
        if(File.Exists(file))return Decode(File.ReadAllText(file,new UTF8Encoding(false,true)));
        var b=FromText(legacy??"","通用",null,false);
        // Never erase the legacy setting. Even an intentionally emptied book
        // has a file, so reopening cannot re-import entries the user deleted.
        if(!string.IsNullOrWhiteSpace(legacy))b.Save(file);
        return b;
    }
    internal void Save(string file){
        Validate();string data=Encode();Directory.CreateDirectory(Path.GetDirectoryName(file));
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(temp,data,new UTF8Encoding(false));
            if(File.Exists(file))File.Replace(temp,file,file+".bak");else File.Move(temp,file);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static string GuessTarget(string value){
        if(Regex.IsMatch(value,@"[\u3040-\u30ff\uff66-\uff9d]"))return "日语";
        if(Regex.IsMatch(value,@"[\uac00-\ud7af]"))return "韩语";
        if(Regex.IsMatch(value,@"[\u0400-\u052f]"))return "俄语";
        if(Regex.IsMatch(value,@"[\u3400-\u9fff]"))return TermIndex.HanLanguage(value);
        return "英语";
    }
    internal static TermBook FromText(string text,string group,string target,bool strict=true){
        var book=new TermBook();if(!book.Groups.Contains(group))book.Groups.Add(group);
        var lookup=new Dictionary<string,TermEntry>(StringComparer.OrdinalIgnoreCase);int n=0;
        foreach(var row in text.TrimStart('\ufeff').Split('\n')){
            n++;if(string.IsNullOrWhiteSpace(row))continue;
            var p=row.Split(new[]{'='},2).Select(x=>x.Trim()).ToArray();
            if(!strict&&p.Any(x=>x.Any(char.IsControl)))continue;
            if(p.Length!=2||p[0]==""||p[1]==""){if(strict)throw new IOException("第 "+n+" 行请按 原词=译词 填写。");continue;}
            var e=new TermEntry{Group=group,Word=p[0],Target=target??GuessTarget(p[1])};TermEntry old;
            if(!lookup.TryGetValue(e.Key,out old)){lookup.Add(e.Key,e);book.Entries.Add(e);old=e;}
            if(!old.Senses.Any(x=>x.Value==p[1]))old.Senses.Add(new Sense{Value=p[1]});
        }
        book.Validate();return book;
    }
    internal int Merge(TermBook incoming){
        incoming.Validate();int added=0;
        if(Entries.Count==0&&Groups.Count==1&&Disabled.Count==0&&incoming.Disabled.Contains("通用"))Disabled.Add("通用");
        foreach(var g in incoming.Groups)if(!Groups.Contains(g)){Groups.Add(g);if(incoming.Disabled.Contains(g))Disabled.Add(g);}
        var lookup=Entries.ToDictionary(e=>e.Key,StringComparer.OrdinalIgnoreCase);
        foreach(var e in incoming.Entries){
            TermEntry old;
            if(!lookup.TryGetValue(e.Key,out old)){Entries.Add(e);lookup.Add(e.Key,e);added+=e.Senses.Count;continue;}
            foreach(var v in e.Senses){
                var existing=old.Senses.FirstOrDefault(x=>x.Value==v.Value);
                if(existing==null){old.Senses.Add(v);added++;}
                else if(v.Context.Length>0)existing.Context=string.Join("、",TermEntry.Parts(existing.Context+"、"+v.Context));
            }
            old.Aliases=string.Join("、",TermEntry.Parts(old.Aliases+"、"+e.Aliases));
        }
        Validate();return added;
    }
    // Replace only the selected group and direction. Reuse retained metadata and
    // keyword associations, and let the caller confirm removals before publishing.
    internal int EditScope(TermBook rows,string group,string target){
        rows.Validate();var original=Entries.Where(e=>e.Group==group&&e.Source=="自动"&&e.Target==target).ToDictionary(e=>e.Word,StringComparer.OrdinalIgnoreCase);
        int removed=original.Values.Sum(e=>e.Senses.Count);
        foreach(var row in rows.Entries){
            if(row.Group!=group||row.Source!="自动"||row.Target!=target)throw new IOException("批量编辑范围不符。");
            TermEntry e;if(!original.TryGetValue(row.Word,out e)){Entries.Add(row);continue;}
            original.Remove(row.Word);e.Word=row.Word;
            foreach(var sense in row.Senses){var old=e.Senses.FirstOrDefault(x=>x.Value==sense.Value);if(old!=null){sense.Context=old.Context;removed--;}}
            e.Senses=row.Senses;
        }
        foreach(var leftover in original.Values)Entries.Remove(leftover);
        Validate();return removed;
    }
    // Each CSV record contains one sense. Preserve order and escape fields;
    // no embedded newlines are allowed in glossary fields.
    static readonly string[] Columns={"原词","译词","语境关键词","别名","源语言","目标语言","分组","策略","备注","启用","分组启用"};
    static string CsvSafe(string x){return x.Length>0&&"'=+-@".Contains(x[0])?"'"+x:x;}
    static string CsvRow(IEnumerable<string> row){return string.Join(",",row.Select(x=>"\""+CsvSafe(x).Replace("\"","\"\"")+"\""));}
    static string[] ParseRow(string row){
        var parts=new List<string>();var cell=new StringBuilder();bool quoted=false,closed=false;
        for(int i=0;i<row.Length;i++){
            char c=row[i];if(c=='"'){
                if(quoted&&i+1<row.Length&&row[i+1]=='"'){cell.Append('"');i++;}
                else if(quoted){quoted=false;closed=true;}
                else if(cell.Length==0&&!closed)quoted=true;else throw new IOException("CSV 引号不匹配。");
            }else if(c==','&&!quoted){parts.Add(cell.ToString());cell.Clear();closed=false;}
            else if(!closed)cell.Append(c);else throw new IOException("CSV 引号后存在无效字符。");
        }
        if(quoted)throw new IOException("CSV 引号未闭合。");parts.Add(cell.ToString());return parts.ToArray();
    }
    internal string Export(string ext){
        if(ext==".json")return Encode();
        var rows=new List<string>();if(ext==".csv")rows.Add(CsvRow(Columns));
        foreach(var e in Entries)foreach(var v in e.Senses)rows.Add(ext==".csv"?CsvRow(new[]{e.Word,v.Value,v.Context,e.Aliases,e.Source,e.Target,e.Group,e.Mode,e.Note,e.Enabled?"1":"0",Disabled.Contains(e.Group)?"0":"1"}):e.Word+"="+v.Value);
        return string.Join(Environment.NewLine,rows);
    }
    internal static TermBook Parse(string data,string ext,string group,string target){
        if(ext==".json")return Decode(data);
        if(ext!=".csv")return FromText(data,group,target);
        var b=new TermBook();var lookup=new Dictionary<string,TermEntry>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in data.TrimStart('\ufeff').Split('\n')){
            if(string.IsNullOrWhiteSpace(row))continue;var c=ParseRow(row.TrimEnd('\r'));
            if(c.SequenceEqual(Columns)||c.Length==2&&c[0]=="原词"&&c[1]=="译词")continue;
            if(c.Length!=2&&c.Length!=Columns.Length)throw new IOException("CSV 需为两列原词、译词，或使用译窗导出的格式。");
            if(c.Length==Columns.Length){
                if((c[9]!="0"&&c[9]!="1")||(c[10]!="0"&&c[10]!="1"))throw new IOException("CSV 启用状态必须为 0 或 1。");
                for(int i=0;i<c.Length;i++)if(c[i].Length>1&&c[i][0]=='\''&&"'=+-@".Contains(c[i][1]))c[i]=c[i].Substring(1);
            }
            var e=new TermEntry{Word=c[0],Target=target??GuessTarget(c[1]),Group=group};var v=new Sense{Value=c[1]};
            if(c.Length>2){v.Context=c[2];e.Aliases=c[3];e.Source=c[4];e.Target=c[5];e.Group=c[6];e.Mode=c[7];e.Note=c[8];e.Enabled=c[9]!="0";
                if(c[10]=="0"&&!b.Disabled.Contains(e.Group))b.Disabled.Add(e.Group);}
            if(!b.Groups.Contains(e.Group))b.Groups.Add(e.Group);
            TermEntry original;if(!lookup.TryGetValue(e.Key,out original)){b.Entries.Add(e);lookup.Add(e.Key,e);original=e;}
            if(!original.Senses.Any(x=>x.Value==v.Value))original.Senses.Add(v);
        }
        b.Validate();return b;
    }
}
}
