#if TESTING
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
namespace Yichuang {
internal static class MarkdownTests {
    static void Require(bool ok,string message){if(!ok)throw new Exception(message);}
    internal static async Task Run(){
        const string cn="简体中文";
        Require(Engine.QualityIssue("2 days", "2025 年的两天",cn)!=null,"invented year");
        Require(Engine.QualityIssue("A simple test", "注意只需要输出翻译后的结果：测试",cn)!=null,"instruction echo");
        await RichTests.Run();
        Require(Engine.QualityIssue("Use 3 samples", "使用 5 个样本",cn)!=null,"small count");
        Require(Engine.QualityIssue("It fell by -3.5%", "变化 3.5%",cn)!=null,"lost sign");
        Require(Engine.QualityIssue("In 2024 it was 12.5%.","2024 年为 12.6%。",cn)!=null,"percentage changed");
        Require(Engine.QualityIssue("Version 2.1.3", "版本 2.1.2",cn)!=null,"version changed");
        Require(Engine.QualityIssue("It was 1,250 in 2024.","２０２４ 年为 1250。",cn)==null,"localized number");
        Require(Engine.QualityIssue("In 2023 and 2023", "在 2023 年",cn)!=null,"lost repeated year");
        Require(Engine.QualityIssue("It takes 2 days.","需要两天。",cn)==null,"spelled number");
        Require(Engine.QualityIssue("This evening the streets looked empty. We opened the door and walked across the road to the railway station.","夜晚。",cn)!=null,"omission");
        const string echo="The driver was waiting outside the building.";
        Require(Engine.QualityIssue(echo,echo,cn)!=null&&Engine.QualityIssue(echo,echo,"英语")==null,"source echo");
        Require(Documents.HasTerm("AI技术","AI")&&!Documents.HasTerm("train","AI"),"term boundaries");
        string input=string.Join("\r\n",new[]{"---","title: SECRET","---","# Hello ##","","- [x] **Alpha** and _Beta_  ","    2. [Manual](dir/a(b).md \"SECRET\")","> > Hello","","````mermaid","```","SECRET","````","~~~py","SECRET","~~~","    SECRET()","","| Name | Value |","| :--- | ---: |","| Rate | `SECRET|1` |","| Value | $a|b$ |","| Left \\| Right | 42 |","","$$","SECRET + x","$$","\\[","SECRET","\\]","\\begin{align*}","SECRET","\\end{align*}","![Alt](img/a(1).png)","[id]: https://test/SECRET","Read [Manual][id] now.","Text [^note]","[^note]: Definition","See [[SECRET|alias]] and `SECRET`.","Click <code>SECRET</code> now.","<!-- SECRET -->","<pre>","SECRET","</pre>","Title","=====","After the storm.","Morning sunshine fills the room.",""});
        foreach(bool bilingual in new[]{false,true})foreach(bool drop in new[]{false,true}){
            var calls=new List<string>();bool context=false;
            var reader=new MarkdownReader(bilingual,CancellationToken.None,(raw,previous)=>{
                Require(!raw.Contains("SECRET")&&!previous.Contains("SECRET")&&!raw.Contains(".png")&&!raw.Contains("dir/"),"protected data sent: "+raw);
                if(raw=="Morning sunshine fills the room.")context=previous.Contains("译");
                calls.Add(raw);
                if(drop&&raw.Contains("⟦"))return Task.FromResult("标记丢失");
                return Task.FromResult(Regex.Replace(raw,"[A-Za-z]+",m=>"译"+m.Value));
            });
            string output=await reader.Run(input,(n,t)=>{});
            Require(reader.Review.Count==0&&context,"review or context");
            foreach(string p in new[]{"title: SECRET","````mermaid\r\n```\r\nSECRET\r\n````","![Alt](img/a(1).png)","[[SECRET|alias]]","<code>SECRET</code>","`SECRET|1`","$a|b$","| :--- | ---: |","(dir/a(b).md \"SECRET\")","[id]: https://test/SECRET","[^note]: ","\\|"}){
                Require(output.Split(new[]{p},StringSplitOptions.None).Length==2,"lost/duplicated: "+p+" in "+output);
            }
            Require(output.Contains(bilingual?"| Name<br>译Name | Value<br>译Value |":"| 译Name | 译Value |"),"table");
            Require(output.Contains(bilingual?"# Hello<br>译Hello ##":"# 译Hello ##"),"heading");
            Require(output.Contains("- [x] **")&&output.Contains("    2. [")&&output.Contains("][id]")&&output.Contains("译Manual")&&output.Contains("译Definition"),"nested structure");
            Require(!output.Replace("\r\n","").Contains("\n")&&output.EndsWith("\r\n"),"newline");
        }
        var headers=new MarkdownReader(false,CancellationToken.None,(raw,prev)=>Task.FromResult("个人术语"),cn,"Value=个人术语");
        Require(await headers.Run("| Name | Type | Value |\n| --- | --- | --- |",(i,t)=>{})=="| 名称 | 类型 | 个人术语 |\n| --- | --- | --- |","header label and glossary precedence");
        var terms=TermBook.FromText("Type=种类","通用",cn);var vocabulary=new TermIndex(terms);
        var scoped=new MarkdownReader(false,CancellationToken.None,(raw,prev)=>Task.FromResult("种类"),cn);
        scoped.HasPersonal=raw=>vocabulary.Resolve(raw,cn).Hints.Count>0;
        Require((await scoped.Run("| Name | Type |\n| --- | --- |",(i,t)=>{})).StartsWith("| 名称 | 种类 |"),"personal header precedence");
        var reordered=new MarkdownReader(false,CancellationToken.None,(raw,prev)=>Task.FromResult("调用⟦3⟧时返回⟦1⟧三个结果⟦2⟧。"));
        Require(await reordered.Run("The API returns **three results** when calling `f()`.",(i,t)=>{})=="调用`f()`时返回**三个结果**。","clause reorder");
        Require(Engine.QualityIssue("The result is", "仅供衔接的上文：测试", cn)!=null,"prompt leak");
        var problem=new MarkdownReader(false,CancellationToken.None,(raw,prev)=>{
            if(raw=="Risk")throw new Engine.QualityWarning("数字");
            return Task.FromResult("译文");
        });
        Require(await problem.Run("Start\nRisk\nEnd",(i,t)=>{})=="译文\nRisk\n译文"&&problem.Review.SetEquals(new[]{2}),"failed paragraph isolation");
        var canceled=new MarkdownReader(false,new CancellationToken(true),(a,b)=>Task.FromResult(a));
        try{await canceled.Run("abc",(i,t)=>{});throw new Exception("uncancelled");}catch(OperationCanceledException){}
    }
}
}
#endif
