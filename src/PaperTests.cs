#if TESTING
using System;using System.IO;using System.Collections.Generic;using System.Linq;using System.Threading;using System.Threading.Tasks;
namespace Yichuang {static class PaperTests {
 static void Verify(bool ok,string test){if(!ok)throw new Exception(test);}
 internal static async Task Run(string[] args){
 var opt=new PaperSettings();var pages=await PaperPage.Read(args[1],opt,x=>{},CancellationToken.None);
 using(var f=new StreamWriter("layout.txt"))foreach(var p in pages){f.WriteLine("page {0} cols {1} OCR {2} font {3}",p.Number,p.Columns,p.Ocr,p.Font);foreach(var b in p.Blocks)f.WriteLine("{0} {1:0},{2:0}-{3:0},{4:0} {5}",b.Column,b.X,b.Y,b.R,b.B,b);}
 foreach(var p in pages.Take(3))File.WriteAllBytes("first"+p.Number+".png",p.Image);
 if(Path.GetFileName(args[1])=="pearl.pdf"){
 var grouped=pages[7].Clone();grouped.Miner=true;
 var column=grouped.Blocks.Where(b=>b.Column==0).ToList();var merged=column[0];merged.Kind="参考文献";
 foreach(var row in column.Skip(1)){merged.Include(row);merged.Raw+=" "+row.Raw;grouped.Blocks.Remove(row);}
 var repaired=MinerLayout.Complete(pages[7],grouped);
 Verify(Documents.Plan(new List<PaperPage>{pages[6].Clone(),repaired},opt).Count(t=>t.Citation!=null)==28,"merged column starting with author continuation");
 }
 var plan=Documents.Plan(pages,opt);
 if(Path.GetFileName(args[1])=="pearl.pdf"){
 Verify(Documents.Risk("There are models for which |B₀| > |Bz|.","存在模型并不符合|B₀| > |Bz|。","简体中文"),"meaning reversal");
 const string condition="with strict inequality holding whenever X > 0 and Y > 0.";
 Verify(Documents.Risk(condition,"只要严格不等关系成立，X > 0 和 Y > 0 就成立。","简体中文")&&!Documents.Risk(condition,"只要 X > 0 且 Y > 0，严格不等式就成立。","简体中文"),"strict inequality direction");
 Verify(!Documents.Intact("X < 5","X > 5")&&!Documents.Intact("X + Y = 2","X - Y = 2")&&!Documents.Intact("X = 1 and Y = 2","X = 2，Y = 1")&&!Documents.Intact("A₁ > B₂","A₂ > B₁"),"math structure");
 Verify(Documents.Intact("Given X < 5 and Y = 2","给定 X＜5，Y=2")&&Documents.Intact("c₃² − 1","c₃² - 1"),"math spacing");
 Verify(plan.Any(t=>t.Source.Contains("relative values of c₃ and c₄"))&&plan.Any(t=>t.Source.Contains("amounts to conditioning on S")),"figure flow");
 Verify(plan.Any(t=>t.Source.Contains("1 − c₃²")&&t.Warning!=null),"stacked scripts");
 Verify(Documents.Intact("X = 0, the difference is of course unity", "X = 0，差值为1")&&!Documents.Intact("X = 0", "X = 0，差值为1"),"unit value");
 Verify(Documents.Intact("(2006, 2010)","（2006、2010）")&&!Documents.Intact("x²", "x2")&&!Documents.Intact("2.31", "2.32"),"citations / exponents / decimals");
 Verify(plan.Any(t=>t.Block.Kind=="公式"&&t.Source.Contains("(11)")),"equation continuation");
 Verify(pages.Count==8&&pages.All(z=>z.Columns==2),"Pearl columns");
 Verify(plan.Any(t=>t.Block.Kind=="脚注"&&!t.Block.Keep&&t.Warning!=null&&t.Source.StartsWith("The condition g(x)")),"flag and translate damaged footnote");
 const string leaked="指标与条件指标各自修饰的对象，区分模型结构、数据集和实验结果。";
 Verify(Documents.Risk("INSTRUMENTS AND CONFOUNDERS",leaked,"简体中文")&&Engine.QualityIssue("Some title",leaked,"简体中文")!=null,"academic instruction echo");
 Verify(PaperSheet.Printable(@"\beta_{1} \geq \frac{1}{1 - c_{3}^{2}}") == "β_1 ≥ (1)/(1 - c_3^2)","inline formula notation");
 Verify(PaperSheet.Printable("https://example.org/∼test") == "https://example.org/~test","URL tilde");
 // Reproduce a split paragraph containing inline TeX and a superscript footnote.
 var last=pages[4].Clone();last.Miner=true;
 var spill=last.Blocks.First(b=>b.Raw.StartsWith("to conditioning on S,"));
 string before=spill.Raw.Replace("UY",@"U_{Y}");
 spill.Raw=before+" "+pages[5].Blocks.First().Raw.Replace("β₁",@"\beta_{1}").Replace("β₂",@"\beta_{2}").Replace("⁸","^{8}");
 var clean=MinerLayout.Complete(pages[4],last,pages[5]);
 Verify(clean.Blocks.Any(b=>b.Raw==before)&&spill.Raw!=before,"cross-page OCR overlap with subscript");
 var bibliography=plan.Where(t=>t.Block.Kind=="参考文献").ToList();
 File.WriteAllLines("pearl-refs.txt",bibliography.Select(t=>t.Page.Number+"\t"+(t.Citation==null?"?\t"+t.Source:t.Citation.Before+"\t"+t.Citation.Title+"\t"+t.Citation.After)));
 Verify(bibliography.Count==28&&bibliography.All(t=>t.Citation!=null&&!t.Block.Keep&&t.Restore(t.ModelText)==t.Source),"author/year titles: "+bibliography.Count(t=>t.Citation!=null)+" of "+bibliography.Count);
 Verify(bibliography[2].Parts.Count==2&&bibliography[2].ModelText=="Variable selection for propensity score models"&&bibliography[2].Citation.Before.Contains("Stürmer"),"split authors");
 Verify(bibliography[1].Restore("应纳入吗？").Contains("应纳入吗？ Tech. Rep.")&&bibliography[16].Citation.After.Contains("1415–1416."),"question and page range");
 Verify(bibliography[9].Citation.Before.Contains("Hernández-Díaz"),"author accents");
 var divided=bibliography[2];divided.Set(divided.Restore("倾向评分模型的变量选择"));
 Verify(divided.Parts[0].Original&&divided.Value==divided.Restore("倾向评分模型的变量选择")&&divided.Parts[1].Value.StartsWith("K., Glynn"),"fixed author boundary");
 var changed="Corrected author. A new title. Journal of Epidemiology, 2006.";
 divided.Set(changed);Verify(divided.Value==changed,"manual edit on split citation");divided.Set(divided.Source);
 var writing=plan.Single(t=>t.Source=="Writing");writing.Set("记为：");
 Verify(!PaperSheet.Layout(pages[5],CancellationToken.None).Notes.Contains(writing.Block),"short formula lead overflows");
 Verify(Documents.Plan(pages.Select(p=>p.Clone()).ToList(),new PaperSettings{References=false}).Where(t=>t.Block.Kind=="参考文献").All(t=>t.Block.Keep),"author/year opt out");
 if(args.Length>2&&args[2]=="spot"){
    var sample=pages[3].Clone();sample.Blocks=sample.Blocks.Where(b=>b.Raw.Contains("INSTRUMENTS AND CONFOUNDERS")).ToList();
    using(var engine=new Engine(52628)){
        var docs=new Documents(engine,"简体中文",false,x=>{},CancellationToken.None){Reviewed=new List<PaperPage>{sample}};
        docs.Paper.Format=1;docs.Paper.Translator=ModelProfile.Builtin;
        await docs.TranslatePaper(args[1],"spot.pdf");
        var title=docs.Results.Single();File.WriteAllText("spot.txt",title.Value);
        Verify(title.Value.Contains("工具变量")&&title.Value.Contains("混杂")&&!title.Value.Contains("各自修饰"),"translated heading");
    }return;
 }
 if(args.Length>2&&args[2]=="bibliography"){
    var subsetPages=pages.Skip(6).Select(p=>p.Clone()).ToList();
    subsetPages[0].Blocks=subsetPages[0].Blocks.SkipWhile(b=>b.Raw!="References").ToList();
    using(var engine=new Engine(52628)){
        var docs=new Documents(engine,"简体中文",false,x=>File.WriteAllText("progress.txt",x),CancellationToken.None){Reviewed=subsetPages};
        docs.Paper.Format=1;docs.Paper.Translator=ModelProfile.Builtin;
        await docs.TranslatePaper(args[1],"bibliography.pdf");
        File.WriteAllLines("bibliography.txt",new[]{docs.PaperNotice}.Concat(docs.Results.Select(t=>t.Warning+" | "+t.Value)));
        Verify(docs.Results.Count(t=>t.Citation!=null)==28&&docs.Results.Where(t=>t.Citation!=null).All(t=>t.Value.StartsWith(t.Citation.Before)&&(t.Source!=t.Value||t.Warning!=null)),"all entries accounted for");
    }return;
 }
 Verify(plan.Any(t=>t.Source.StartsWith("On a Class")&&t.Source.EndsWith("Effect Estimates")),"title");
 Verify(plan.Any(t=>t.Source.StartsWith("This note deals")&&t.Source.Contains("confounding bias")&&t.Source.Contains("Bhattacharya")&&t.Source.Contains("treatment selection")&&t.Source.EndsWith("show that:")),"abstract");
 Verify(plan.Count(t=>t.Page.Number==1&&t.Block.Kind=="列表"&&t.Source.Contains("instrumental variables"))==3,"numbered findings");
 Verify(plan.Any(t=>t.Source.Contains("may actually increase bias")&&!t.Source.Contains("sometimes referred")),"footnote isolation");
 Verify(plan.Any(t=>t.Source.Contains("upon adjustment, the treatment is said")),"footnote join");
 Verify(plan.Any(t=>t.Block.Kind=="公式"&&t.Source.Contains("∂")&&t.Source.Contains("(3)")),"fraction crop");
 Verify(plan.Any(t=>t.Warning!=null&&t.Source.Contains("cov(□, x)")&&t.Source.Contains("²")),"inline fallback");
 Verify(plan.Any(t=>t.Source.Contains("pure” confounding bias")),"hyphen around figure");
 Verify(plan.Any(t=>t.Source.Contains("by a factor □")),"inline fraction");
 Verify(plan.Any(t=>t.Source.Contains("INSTRUMENTS AND CONFOUNDERS")),"section title");
 Verify(plan.All(t=>!t.Source.Contains("= z) E(Y |x, z, u)")),"gutter");
 if(args.Length>2&&args[2]=="full"){
 using(var engine=new Engine{AutoStart=false}){
 var docs=new Documents(engine,"简体中文",true,x=>File.WriteAllText("progress.txt",x),CancellationToken.None){Reviewed=pages};docs.Paper.Format=6;
 await docs.TranslatePaper(args[1],"Pearl.html");
 File.WriteAllText("status.txt",docs.PaperNotice??"OK");
 }return;}
 if(args.Length>2&&(args[2]=="abstract"||args[2]=="review")){
 using(var engine=new Engine{AutoStart=false}){
 var page=pages[0].Clone();page.Blocks=page.Blocks.Where(b=>b.Raw.StartsWith("On a Class")||b.Raw=="Abstract"||b.Raw.StartsWith("This note deals")||b.Column==0&&b.Kind=="列表").ToList();
 var docs=new Documents(engine,"简体中文",true,x=>File.WriteAllText("progress.txt",x),CancellationToken.None){Reviewed=new[]{page}.ToList()};docs.Paper.Format=6;
 if(args[2]=="review"){docs.Paper.Review=1;docs.Paper.Reviewer=engine.Active;}
 await docs.TranslatePaper(args[1],"abstract.html");
 var html=File.ReadAllText("abstract.html");
 Verify(html.Contains("工具变量")&&!html.Contains("心理变量")&&!html.Contains("本注文"),"term hints");
 Verify(!System.Text.RegularExpressions.Regex.IsMatch(html,@"class='dst'>[^<]+\n"),"duplicate review");
 }return;}
 }
 if(Path.GetFileName(args[1])=="resnet.pdf"){
 Verify(pages.Count==12&&pages.All(p=>p.Columns==2&&!p.Ocr),"layout");
 Verify(plan.Any(t=>t.Source.Contains("have also greatly benefited")),"column join");
 Verify(plan.Any(t=>t.Source.Contains("solutions that are comparably")),"page join");
 Verify(plan.Any(t=>t.Source.StartsWith("Deeper neural")&&!t.Source.Contains("Figure")&&t.Source.Contains("learning")),"abstract");
 var titles=plan.Where(t=>t.Page.Number==9&&t.Citation!=null).ToList();
 Verify(titles.Count==50&&plan.Count(t=>t.Page.Number==9)==51&&titles.All(t=>!t.Block.Keep),"50 titles and one heading: "+titles.Count);
 for(int n=0;n<titles.Count;n++){
    var t=titles[n];Verify(t.Source.StartsWith("["+(n+1)+"] ")&&t.Restore(t.ModelText)==t.Source,"citation round-trip "+n);
 }
 Verify(titles[12].ModelText.EndsWith("imagenet classification")&&titles[22].ModelText=="Efficient backprop"&&titles[41].ModelText=="Highway networks"&&titles[48].ModelText.EndsWith("s-plus"),"continued citations");
 Verify(titles[22].Source.Contains("Müller")&&titles[25].Source.Contains("Dollár")&&titles[27].Source.Contains("Montúfar"),"compose author accents");
 Verify(titles[47].Restore("算法库。")=="[48] A. Vedaldi and B. Fulkerson. 算法库, 2008.","keep publication details");
 var disabled=Documents.Plan(pages,new PaperSettings{References=false});
 Verify(disabled.Where(t=>t.Page.Number==9).All(t=>t.Block.Keep)&&disabled.Any(t=>t.Page.Number==10&&!t.Block.Keep),"references off and appendix on");
 Verify(Documents.Plan(pages,opt).Count(t=>t.Citation!=null&&t.Page.Number==9)==50,"reference switch reversible");
 var manual=pages[8].Clone();manual.Blocks[1].Keep=true;manual.Blocks[2].Exclude=true;manual.Blocks[3].Raw="[3] Unknown metadata.";
 var check=Documents.Plan(new List<PaperPage>{manual},opt);
 Verify(check.Count==50&&check[1].Block.Keep&&check[2].Block.Keep&&check[2].Warning!=null,"manual overrides and ambiguous citation");
 Verify(plan.Any(t=>t.Block.Kind=="图注"&&t.Source.Contains("validation set (except † reported")),"table note");
 Verify(plan.Any(t=>t.Source.Contains("CIFAR-10. The responses"))&&plan.Any(t=>t.Source.Contains("as in Fig. 3 for ResNet-34.")),"wrapped captions");
 Verify(plan.Any(t=>t.Source.Contains("block in the 34-layer net"))&&plan.Any(t=>t.Source.Contains("other deep and thin networks such as")),"numeric page breaks");
 Verify(plan.Any(t=>!t.Block.Keep&&t.Source.StartsWith("This hypothesis,")),"translate descriptive footnotes");
 Verify(pages[10].Blocks.Count(b=>b.Kind=="插图")==4,"tables");
 Verify(PaperPage.JoinText("learn-","ing")=="learning"&&PaperPage.JoinText("end-","to-end")=="end-to-end","hyphen");
 }
 if(Path.GetFileName(args[1])=="fixtures.pdf"){
 Verify(pages.Select(p=>p.Columns).SequenceEqual(new[]{1,2,3,2})&&pages.Last().Ocr,"scan / 1-3 columns");
 Verify(pages[2].Blocks.Any(b=>b.Column==2&&b.Raw.StartsWith("Rightside")),"third column");
 }
 Verify(Documents.Sentences("See Fig. 2. Test 3.57% in Eq. (1). See [1, 2].").Count==3,"safe sentence boundaries");
 Verify(Documents.Intact("some competitions¹.","部分比赛¹。")&&!Documents.Intact("some competitions¹.","部分比赛。")&&!Documents.Intact("x²","y²"),"footnote vs exponent");
 Verify(Documents.Intact("H(x) − x (same dimensions)","H(x) − x（维度相同）")&&!Documents.Intact("H(x) − x (same dimensions)","H(x) + x（维度相同）"),"math next to translated prose");
 Verify(PaperSheet.Printable("标有 † 的数据")=="标有 单剑号 的数据","printable symbol");
 Verify(Documents.Risk("Results (except † reported on the test set).","结果（除 † 外，其余数据均报告于测试集）。","简体中文"),"reversed caption exception");
 Verify(Documents.Intact("1st place, surpassing the second place by 8.5 points.","第一名，超过第二名8.5个百分点。"),"ordinals");
 Verify(Documents.CleanPaperResult("3.6 billion operations", "3.6亿次运算")=="3.6 十亿次运算","magnitude");
 Verify(Documents.Untranslated("A useful model.","请严格按以下术语表翻译。模型。","简体中文"),"reject leaked instructions");
 Verify(Documents.CleanPaperResult("An ensemble of models", "将「ensemble」译为「集成」：\n\n模型集成") == "模型集成","prompt echo");
 Verify(Documents.AttachmentRisk("analysis on CIFAR-10 with 100 and 1000 layers.","包含100层和1000层的CIFAR-10"),"attachment risk");
 Verify(!Documents.AttachmentRisk("analysis on CIFAR-10 with 100 and 1000 layers.","在CIFAR-10上分析100层和1000层的网络"),"attachment safe");
 var cross=new Documents.Passage{Source="english"};cross.Parts.Add(new PaperBlock{R=100,B=50});cross.Parts.Add(new PaperBlock{R=100,B=50});
 string joined="结果如下。ResNet-101 在测试集上的准确率。";cross.Set(joined);
 Verify(cross.Value==joined&&cross.Parts.Any(b=>b.Value.Contains("ResNet-101")),"do not split model ID");
 cross.Set("测试完成，下一段开始。");Verify(cross.Parts[0].Value.EndsWith("，"),"prefer clause boundary");
 var over=new PaperBlock{Raw="a",Value=new string('文',100),X=4,Y=5,R=30,B=13};
 var safePage=new PaperPage{Height=792,Font=10,Blocks=new List<PaperBlock>{over}};
 Verify(PaperSheet.Layout(safePage,CancellationToken.None).Notes.Count==1,"long block overflow");
 over.Value="字";over.B=30;safePage.Blocks.Add(new PaperBlock{X=15,Y=15,R=50,B=45,Keep=true,Kind="公式"});
 Verify(PaperSheet.Layout(safePage,CancellationToken.None).Notes.Count==1,"protect formulas");
 if(args.Length<3||args[2]=="layout")return;
 if(args[2]=="replay"||args[2]=="replay-fixed"||args[2]=="replay-retry"){
    var values=File.ReadAllLines("spread-values.txt");Verify(values.Length==plan.Count,"stored passage count");
    for(int i=0;i<plan.Count;i++)plan[i].Set(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(values[i])));
    if(args[2]=="replay-retry"){
        using(var engine=new Engine(52628)){
            foreach(var t in plan.Where(t=>!t.Block.Keep&&Documents.Untranslated(t.Source,t.Value,"简体中文"))){
                var isolated=t.Page.Clone();var copy=t.Block.Copy();copy.Raw=t.Source;isolated.Blocks=new List<PaperBlock>{copy};
                var retry=new Documents(engine,"简体中文",false,x=>{},CancellationToken.None){Reviewed=new List<PaperPage>{isolated}};
                retry.Paper.Format=7;retry.Paper.Translator=ModelProfile.Builtin;
                await retry.TranslatePaper(args[1],"retry.txt");var candidate=retry.Results.Last();
                File.AppendAllText("retry-log.txt",candidate.Warning+" | "+candidate.Value+Environment.NewLine);
                if(!candidate.Partial&&!Documents.Untranslated(t.Source,candidate.Value,"简体中文")&&Documents.Intact(t.Source,candidate.Value))t.Set(candidate.Value);
            }
        }
    }
    opt.Format=args[2]!="replay"?1:PaperSettings.Spread;
    if(args[2]!="replay"){
        foreach(var t in plan.Where(t=>!t.Block.Keep)){
            string value=Documents.CleanPaperResult(t.Source,t.Value);
            Verify(Documents.Intact(t.Source,value),"numbers: "+t.Source);
            t.Set(value);
        }
        File.WriteAllLines("replay-values.txt",plan.Select(t=>Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(t.Value))));
        File.WriteAllLines("replay-check.txt",plan.Where(t=>!t.Block.Keep).Select(t=>t.Page.Number+" "+(Documents.Untranslated(t.Source,t.Value,"简体中文")?"MISSED":Documents.Risk(t.Source,t.Value,"简体中文")?"CHECK":"OK")+" "+t.Value));
        File.WriteAllLines("replay-notes.txt",pages.SelectMany(p=>PaperSheet.Layout(p,CancellationToken.None).Notes.Select(b=>p.Number+" "+b.Raw)));
    }
    PaperExport.Save("replay.pdf",pages,plan,opt,true,CancellationToken.None);
    return;
 }
 if(args[2]=="spread-local"||args[2]=="spread-full"||args[2]=="coverage"||args[2]=="references"){

   // Force the built-in loopback profile; do not read a user's selected provider.
   using(var engine=new Engine(52628)){
     var sample=args[2]=="references"?pages.Where(p=>p.Number==9).ToList():args[2]!="spread-local"?pages:pages.Where(p=>p.Number==1||p.Number==11).ToList();
     var docs=new Documents(engine,"简体中文",true,x=>File.WriteAllText("spread-progress.txt",x),CancellationToken.None){Reviewed=sample};
     docs.Paper.Format=args[2]=="coverage"||args[2]=="references"?1:PaperSettings.Spread;docs.Paper.Translator=ModelProfile.Builtin;
     await docs.TranslatePaper(args[1],"spread-local.pdf");
     File.WriteAllLines("spread-values.txt",docs.Results.Select(t=>Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(t.Value))));
     File.WriteAllLines("spread-result.txt",docs.Results.Select(t=>t.Page.Number+" "+t.Warning+" "+t.Value));
     File.WriteAllLines("spread-notes.txt",docs.OutputPages.SelectMany(p=>PaperSheet.Layout(p,CancellationToken.None).Notes.Select(b=>p.Number+" "+b.Kind+" "+b.Raw)));
     File.WriteAllLines("coverage.txt",new[]{docs.PaperNotice}.Concat(docs.Results.Where(t=>!t.Block.Keep&&(t.Warning!=null||t.Value==t.Source)).Select(t=>t.Page.Number+" "+t.Warning+" "+t.Source+" => "+t.Value)));
     if(args[2]=="references"){
        Verify(docs.Results.First().Value=="参考文献"&&docs.Results.Count==51,"heading and citation count");
        Verify(docs.Results.Skip(1).All(t=>t.Value.StartsWith(t.Citation.Before)&&t.Value.EndsWith(t.Citation.After)&&(t.Value!=t.Source||t.Warning!=null)),"metadata and no silent skips");
     }else Verify(docs.Results.Any(t=>t.Value.Contains("残差")),"spread local model");
   }return;
 }
 if(args[2]=="firstpage"){
 using(var engine=new Engine{AutoStart=false}){
 var docs=new Documents(engine,"简体中文",true,x=>File.WriteAllText("first-progress.txt",x),CancellationToken.None){Reviewed=pages.Take(1).ToList()};
 docs.Paper.Terms="residual learning=残差学习\nresidual network=残差网络";
 var folderName=Directory.CreateDirectory("real-"+DateTime.Now.ToString("HHmmssfff")).FullName;
 await docs.Run(Path.GetFullPath(args[1]),Path.Combine(folderName,"first.pdf"));
 docs.Paper.Format=6;await docs.Run(Path.GetFullPath(args[1]),Path.Combine(folderName,"first.html"));
 }return;
 }
 if(args[2]=="model"){
 using(var engine=new Engine{AutoStart=false}){
 var page=pages.First().Clone();page.Blocks=page.Blocks.Where(b=>b.Kind=="标题"||b.Kind=="正文").Take(3).ToList();
 var docs=new Documents(engine,"简体中文",true,x=>{},CancellationToken.None){Reviewed=new[]{page}.ToList()};docs.Paper.Format=7;docs.Paper.Terms="residual learning=残差学习";
 await docs.TranslatePaper(args[1],"paper-model.txt");Verify(File.ReadAllText("paper-model.txt").Contains("残差"),"local translation");}return;
 }
 var subset=pages.Take(3).ToList();plan=Documents.Plan(subset,opt);
 foreach(var t in plan)t.Set(t.Block.Keep?t.Source:t.Block.Kind=="标题"?"深度残差学习与图像识别":string.Concat(Enumerable.Repeat("深度神经网络的训练更为困难。为此，我们提出了残差学习框架。",Math.Max(1,t.Source.Length/60))));
 var folder=Directory.CreateDirectory("samples-"+DateTime.Now.ToString("HHmmssfff"));
 for(int i=0;i<PaperSettings.Formats.Length;i++){opt.Format=i;PaperExport.Save(Path.Combine(folder.FullName,"check"+i+PaperSettings.Extensions[i]),subset,plan,opt,true,CancellationToken.None);}
 }
}}
#endif

