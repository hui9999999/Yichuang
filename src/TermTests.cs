#if TESTING
using System;
using System.IO;
using System.Linq;
namespace Yichuang {
internal static class TermTests {
    static void Check(bool ok,string name){if(!ok)throw new Exception("术语库："+name);}
    internal static async System.Threading.Tasks.Task Local(){
        Run();const string zh="简体中文";var token=System.Threading.CancellationToken.None;
        using(var e=new Engine{AutoStart=false}){
            var b=TermBook.FromText("bank=银行\nbank=河岸","通用",zh);
            b.Entries[0].Senses[0].Context="loan,deposit";b.Entries[0].Senses[1].Context="river,shore";e.SetVocabulary(b);
            const string a="I went to the bank to apply for a loan.",r="We sat on the bank of the river.";
            Check(await e.WebBatch(new[]{a,r},zh,3,ModelProfile.Builtin,null,false,token)==null,"网页同词分段");
            var loan=await e.Translate(a,zh,2,token);var river=await e.Translate(r,zh,2,token);
            var docs=new Documents(e,zh,false,x=>{},token);docs.Paper.DocumentTerms="bank=金融机构";
            var special=await docs.Lines(a,".txt");
            Check((await docs.Lines(a,".md")).Contains("金融机构"),"Markdown 独立术语");
            File.WriteAllText("term-test.txt",loan+"\n"+river+"\n"+special);
            Check(loan.Contains("银行")&&river.Contains("河岸"),"本地语境");Check(special.Contains("金融机构"),"本地文件词");
            string cached;Check(e.CachedLine(a,zh,out cached)&&cached==loan,"文件缓存隔离");
            e.SetVocabulary(new TermBook());Check(!e.CachedLine(a,zh,out cached),"变更后清理缓存");
        }
    }
    internal static void Run(){
        const string zh="简体中文";
        var b=TermBook.FromText("bank=银行\nbank=河岸\nAI=人工智能\nLLM=大语言模型\nlarge language model=大语言模型\nmodel=模型","通用",zh);
        Check(TermIndex.SourceOf("軟體開發與銀行") == "繁体中文"&&TermIndex.SourceOf("软件开发与银行")==zh,"中文来源");
        Check(Documents.HasTerm("мир, мир!","мир")&&!Documents.HasTerm("кумир","мир"),"西里尔词界");
        Check(b.Entries.Count==5,"合并");var bank=b.Entries[0];bank.Senses[0].Context="loan, deposit";bank.Senses[1].Context="river, shore";bank.Note="=a,b \"c\"";
        b.Entries[2].Aliases="LLMs";b.Entries[2].Mode="固定译法";
        b.Merge(TermBook.FromText("bank=銀行","通用","日语"));
        b.Merge(TermBook.FromText("treatment=治疗","医学",zh));b.Merge(TermBook.FromText("treatment=处理","因果推断",zh));
        var v=new TermIndex(b.Copy());
        Check(v.Resolve("A river bank",zh).Prompt=="bank=河岸"&&v.Resolve("loan from a bank",zh).Prompt=="bank=银行","语境");
        Check(v.Resolve("bank",zh).Prompt.Contains(" / ")&&v.Resolve("bank",zh,"a river").Prompt=="bank=河岸","候选");
        Check(v.Resolve("bank","日语").Prompt=="bank=銀行"&&v.Resolve("bank","俄语").Prompt=="","译向");
        Check(v.Resolve("train",zh).Prompt==""&&v.Resolve("LLMs",zh).Missing("失败")=="大语言模型","边界与别名");
        Check(v.Resolve("large language model",zh).Pairs.Count==1&&v.Resolve("large language model or model",zh).Pairs.Count==2,"长词");
        Check(v.Resolve("treatment",zh,domain:"因果推断").Prompt=="treatment=处理","领域");
        Check(v.Resolve("LLM",zh,extra:"LLM=文件优先").Prompt=="将「LLM」译为「文件优先」","文件优先");
        b.Disabled.Add("医学");bank.Enabled=false;b.Entries[1].Source="日语";v=new TermIndex(b);
        Check(v.Resolve("bank AI treatment",zh).Prompt=="treatment=处理","分组、词条停用与源语言");
        foreach(string fmt in new[]{".json",".csv"}){
            var copy=TermBook.Parse(b.Export(fmt),fmt,"通用",zh);
            Check(copy.Encode()==b.Encode(),fmt+" 往返");
        }
        var bulk=b.Copy();Check(bulk.EditScope(TermBook.FromText("bank=河岸\nbank=堤岸","通用",zh),"通用",zh)==4,"批量移除");
        Check(bulk.Entries[0].Senses[0].Context=="river, shore"&&!bulk.Entries[0].Enabled&&bulk.Entries.Any(x=>x.Target=="日语")&&bulk.Entries.Any(x=>x.Source=="日语"),"批量保留");
        try{TermBook.Decode("{}");throw new Exception("bad json");}catch(IOException){}
        var path=Path.Combine(Path.GetTempPath(),"term-test-"+Guid.NewGuid().ToString("N")+".json");
        try{
            var old=string.Join("\n",Enumerable.Range(0,700).Select(i=>"word"+i+"=词"+i));var data=TermBook.Load(path,old);
            Check(data.Entries.Count==700,"迁移");new TermBook().Save(path);
            Check(TermBook.Load(path,old).Entries.Count==0&&TermBook.Load(path+".bak",null).Entries.Count==700,"清空与备份");
        }finally{File.Delete(path);File.Delete(path+".bak");}
        try{TermBook.Parse("bank,银行\n\"bad", ".csv","通用",zh);throw new Exception("bad csv");}catch(IOException){}
    }
}
}
#endif
