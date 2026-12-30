using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Text;
using System.Text.RegularExpressions;
using System.IO.Compression;
using System.Xml.Linq;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Passage=Yichuang.Documents.Passage;
namespace Yichuang {
internal static partial class PaperExport {
    static string Result(Passage t){return string.Concat(t.Parts.Select(x=>x.Value));}
    static bool Graphic(Passage t){return t.Block.Kind=="插图"||t.Block.Kind=="公式"&&t.Block.Keep;}
    static byte[] Picture(Passage t){return t.Page.Crop(t.Block);}
    static string H(string s){return System.Net.WebUtility.HtmlEncode(s);}
    internal static void Save(string path,List<PaperPage> pages,List<Passage> plan,PaperSettings opt,bool both,CancellationToken ct){
        if(opt.Format<4||opt.FixedLayout){using(var pdf=new Print(ct)){pdf.Run(path,pages,plan,opt.Format,both);}return;}
        if(opt.Format==4){Word(path,plan,both,ct);return;}
        bool html=opt.Format==6,md=opt.Format==5;
        using(var file=new StreamWriter(path,false,new UTF8Encoding(false))){
            if(html){
                file.WriteLine(@"<!doctype html><html lang='zh'><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><meta http-equiv='Content-Security-Policy' content=""default-src 'none'; img-src data:; script-src 'unsafe-inline'; style-src 'unsafe-inline'""><title>译窗 · 论文阅读</title>
<style>body{--bg:#fafbf9;--fg:#182832;--muted:#526570;--accent:#087467;margin:auto;background:var(--bg);color:var(--fg);font:18px/1.85 system-ui;overflow-wrap:anywhere}body.dark{--bg:#171e25;--fg:#e4ebef;--muted:#9faebd;--accent:#65d6c2}header{position:sticky;top:0;padding:.7rem 4vw;background:var(--bg);border-bottom:1px solid #8884}button,a{color:var(--accent);text-decoration:none;background:none;border:none;cursor:pointer;padding:.5em}nav{position:fixed;width:19%;top:5rem;left:3%;bottom:2rem;overflow:auto;font-size:14px}nav a{display:block}main{margin:2rem 7% 5rem 25%;max-width:48em}section{padding:.6em;scroll-margin-top:6rem;border-radius:8px;white-space:pre-wrap}section:hover,section:target{background:#57989418}.warn{color:#a04a13;background:#fff4dc;padding:.35rem .7rem;font-size:.8em;border-radius:6px}section[data-kind=脚注]{font-size:.82em;color:var(--muted);border-left:2px solid #8885}section[data-kind=列表]{padding-left:2em;text-indent:-1.2em}section[data-kind=列表] .warn{text-indent:0}.side .pair{display:grid;grid-template-columns:1fr 1fr;gap:1.5em}.side .src{font-size:1em}@media(max-width:800px){.side .pair{display:block}}section:hover .src{color:var(--accent)}.src{color:var(--muted);font-size:.88em;margin-bottom:.5em}h2{font-size:1.3em;line-height:1.4}img{display:block;margin:auto;max-width:100%;cursor:zoom-in}.zoom{position:fixed;inset:0;max-height:96vh;z-index:2;cursor:zoom-out;box-shadow:0 0 0 100vmax #000a}.translated .src,.source .dst{display:none}@media(max-width:800px){nav{position:static;width:90%;margin:auto;max-height:10rem}main{margin:1rem}}</style><body><header><b>译窗</b> ");
                if(both)file.Write("<button onclick='mode(0)'>双语</button><button onclick='mode(3)'>左右对照</button><button onclick='mode(1)'>译文</button><button onclick='mode(2)'>原文</button>");
                file.WriteLine(@"<button onclick='size(-1)'>A−</button><button onclick='size(1)'>A+</button><button onclick=""document.body.classList.toggle('dark')"">深浅色</button></header><nav>");
                for(int i=0;i<plan.Count;i++)if(plan[i].Block.Kind=="标题")file.WriteLine("<a href='#b"+i+"'>"+H(Result(plan[i]))+"</a>");
                for(int i=0;i<plan.Count;i++)if(plan[i].Warning!=null)file.WriteLine("<a href='#b"+i+"'>核对 · 第 "+plan[i].Page.Number+" 页</a>");
                file.Write("</nav><main><section style='color:var(--accent);font-size:.85em'>"+Documents.Summary(plan)+"</section>");
            }
            int id=0;
            foreach(var t in plan){
                ct.ThrowIfCancellationRequested();var val=Result(t);bool title=t.Block.Kind=="标题";bool pair=both&&val!=t.Source;
                if(html)file.Write("<section id='b"+(id++)+"' data-kind='"+H(t.Block.Kind)+"'>");
                if(t.Warning!=null)file.WriteLine(html?"<div class='warn'>第 "+t.Page.Number+" 页 · "+H(t.Warning)+"</div>":"[第 "+t.Page.Number+" 页 · "+t.Warning+"]");
                if(Graphic(t)&&(md||html)){
                    var bytes=Picture(t);if(bytes!=null){var uri="data:image/png;base64,"+Convert.ToBase64String(bytes);
                        file.WriteLine(md?"!["+t.Block.Kind+"]("+uri+")":"<img loading='lazy' alt='"+t.Block.Kind+"' src='"+uri+"'>");}
                }else if(html){
                    if(pair)file.Write("<div class='pair'><div class='src'>"+H(t.Source)+"</div>");
                    file.Write("<div"+(pair?" class='dst'":"")+">"+(title?"<h2>"+H(val)+"</h2>":H(val))+"</div>");if(pair)file.Write("</div>");
                }else{
                    if(pair)file.WriteLine((md?"> "+Markdown(t.Source):t.Source)+"\n");
                    file.WriteLine(Graphic(t)&&!md?"["+t.Block.Kind+" · 原文第 "+t.Page.Number+" 页]":t.Block.Kind=="插图"?"[图表 · 原文第 "+t.Page.Number+" 页]":md?(title?"## ":"")+Markdown(val):val);
                }
                file.WriteLine(html?"</section>":"");
            }
            if(html)file.WriteLine(@"</main><script>let n=18;function size(d){n=Math.min(35,Math.max(13,n+d));document.body.style.fontSize=n+'px'}function mode(n){let b=document.body;b.classList.toggle('side',n===3);b.classList.toggle('translated',n===1);b.classList.toggle('source',n===2)}document.querySelectorAll('img').forEach(i=>i.onclick=()=>i.classList.toggle('zoom'));document.onkeydown=e=>{if(e.key==='Escape')document.querySelectorAll('.zoom').forEach(i=>i.classList.remove('zoom'))}</script></body></html>");
        }
    }
    static string Markdown(string s){return Regex.Replace(s,@"([\\`*_{}\[\]<>#!|~])",@"\$1");}
    static void Put(ZipArchive zip,string name,XElement xml){using(var s=zip.CreateEntry(name).Open())xml.Save(s);}
    static void Word(string path,List<Passage> plan,bool both,CancellationToken ct){
        XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main",r="http://schemas.openxmlformats.org/officeDocument/2006/relationships",rel="http://schemas.openxmlformats.org/package/2006/relationships",types="http://schemas.openxmlformats.org/package/2006/content-types";
        using(var zip=ZipFile.Open(path,ZipArchiveMode.Create)){
            Put(zip,"[Content_Types].xml",new XElement(types+"Types",new XElement(types+"Default",new XAttribute("Extension","rels"),new XAttribute("ContentType","application/vnd.openxmlformats-package.relationships+xml")),new XElement(types+"Default",new XAttribute("Extension","png"),new XAttribute("ContentType","image/png")),new XElement(types+"Override",new XAttribute("PartName","/word/document.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"))));
            Put(zip,"_rels/.rels",new XElement(rel+"Relationships",new XElement(rel+"Relationship",new XAttribute("Id","rId1"),new XAttribute("Type",r.NamespaceName+"/officeDocument"),new XAttribute("Target","word/document.xml"))));
            var links=new XElement(rel+"Relationships");var body=new XElement(w+"body");int index=0;
            Action<string,bool,bool> paragraph=(s,heading,original)=>body.Add(new XElement(w+"p",new XElement(w+"pPr",new XElement(w+"spacing",new XAttribute(w+"after",170)),heading?new XElement(w+"outlineLvl",new XAttribute(w+"val",1)):null),new XElement(w+"r",new XElement(w+"rPr",new XElement(w+"rFonts",new XAttribute(w+"eastAsia","Microsoft YaHei")),heading?new XElement(w+"b"):null,new XElement(w+"color",new XAttribute(w+"val",original?"617380":"182832")),new XElement(w+"sz",new XAttribute(w+"val",heading?32:original?20:23))),new XElement(w+"t",s))));
            foreach(var t in plan){
                ct.ThrowIfCancellationRequested();if(t.Warning!=null)paragraph("第 "+t.Page.Number+" 页 · "+t.Warning,false,true);if(!Graphic(t)){
                    string val=Result(t);if(both&&val!=t.Source)paragraph(t.Source,false,true);paragraph(val,t.Block.Kind=="标题",false);continue;
                }
                var data=Picture(t);if(data==null)continue;int i=++index;string name="media/image"+i+".png";
                using(var s=zip.CreateEntry("word/"+name).Open())s.Write(data,0,data.Length);
                links.Add(new XElement(rel+"Relationship",new XAttribute("Id","rId"+i),new XAttribute("Type",r.NamespaceName+"/image"),new XAttribute("Target",name)));
                double scale=Math.Min(12700,Math.Min(5400000/t.Block.Width,7800000/t.Block.Height));
                body.Add(XElement.Parse(string.Format(@"<w:p xmlns:w='{0}' xmlns:r='{1}' xmlns:wp='http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing' xmlns:a='http://schemas.openxmlformats.org/drawingml/2006/main' xmlns:pic='http://schemas.openxmlformats.org/drawingml/2006/picture'><w:r><w:drawing><wp:inline><wp:extent cx='{3}' cy='{4}'/><wp:docPr id='{2}' name='Figure {2}'/><a:graphic><a:graphicData uri='http://schemas.openxmlformats.org/drawingml/2006/picture'><pic:pic><pic:nvPicPr><pic:cNvPr id='{2}' name='Figure {2}'/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill><a:blip r:embed='rId{2}'/><a:stretch><a:fillRect/></a:stretch></pic:blipFill><pic:spPr><a:xfrm><a:off x='0' y='0'/><a:ext cx='{3}' cy='{4}'/></a:xfrm><a:prstGeom prst='rect'><a:avLst/></a:prstGeom></pic:spPr></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>",w,r,i,(int)(t.Block.Width*scale),(int)(t.Block.Height*scale))));
            }
            body.Add(new XElement(w+"sectPr",new XElement(w+"pgMar",new XAttribute(w+"left",1100),new XAttribute(w+"right",1100),new XAttribute(w+"top",1100),new XAttribute(w+"bottom",1100),new XAttribute(w+"header",500),new XAttribute(w+"footer",500),new XAttribute(w+"gutter",0))));
            Put(zip,"word/_rels/document.xml.rels",links);Put(zip,"word/document.xml",new XElement(w+"document",new XAttribute(XNamespace.Xmlns+"w",w),body));
        }
    }
}
}
