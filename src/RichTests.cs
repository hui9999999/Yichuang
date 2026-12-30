#if TESTING
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
namespace Yichuang {
internal static class RichTests {
    internal static async Task Run(){
        var book=XDocument.Parse("<html><body><p>Read <a href='keep'><strong>more</strong></a><code>hidden</code> today</p><p translate='no'>private</p></body></html>");
        var groups=RichParagraphs.Read(book,false);var ct=CancellationToken.None;
        if(groups.Count!=2||groups[1].Single().Value!=" today")throw new Exception("book boundary");
        await RichParagraphs.Apply(groups[0],false,s=>{if(s!="Read ⟦1⟧more")throw new Exception(s);return Task.FromResult("阅读⟦1⟧更多");},ct);
        if(!book.ToString().Contains("href=\"keep\"")||book.Descendants("strong").Single().Value!="更多"||!book.Root.Value.Contains("hidden todayprivate"))throw new Exception("book markup");
        var dual=XDocument.Parse("<html><body><p>See <a href='chapter.xhtml'>details</a></p></body></html>");
        await RichParagraphs.Apply(RichParagraphs.Read(dual,false)[0],true,s=>Task.FromResult("查看⟦1⟧详情"),ct);
        if(dual.Descendants("br").Count()!=1||dual.Descendants("a").Count()!=2||!dual.Root.Value.StartsWith("See details查看"))throw new Exception("bilingual paragraph order");
        var word=XDocument.Parse("<w:document xmlns:w='urn:w'><w:p><w:r><w:t>New </w:t></w:r><w:r><w:rPr><w:b/></w:rPr><w:t>word</w:t><w:tab/><w:t>Next</w:t></w:r><w:fldSimple><w:r><w:t>secret</w:t></w:r></w:fldSimple></w:p></w:document>");
        groups=RichParagraphs.Read(word,true);int calls=0;
        await RichParagraphs.Apply(groups[0],true,s=>{calls++;return Task.FromResult(s=="New"?"新":s=="word"?"词":"缺失标记");},ct);
        if(calls!=3||groups.Count!=2||groups[0][1].Value!="word  词"||!word.Root.Value.EndsWith("Nextsecret"))throw new Exception("word fallback");
    }
}
}
#endif
