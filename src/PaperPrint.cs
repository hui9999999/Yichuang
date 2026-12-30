using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Text.RegularExpressions;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Passage=Yichuang.Documents.Passage;
namespace Yichuang {
internal static partial class PaperExport {
    sealed class Print:IDisposable {
        readonly PdfDocument doc=new PdfDocument();readonly CancellationToken token;
        readonly Dictionary<double,XFont> fonts=new Dictionary<double,XFont>();
        readonly XBrush ink=new XSolidBrush(XColor.FromArgb(29,43,57)),muted=new XSolidBrush(XColor.FromArgb(86,105,124));
        XGraphics g;double y,x;PaperPage left;
        internal Print(CancellationToken ct){token=ct;}
        XFont Font(double size){XFont f;if(!fonts.TryGetValue(size,out f))fonts[size]=f=new XFont("SimHei",size,XFontStyle.Regular,new XPdfFontOptions(PdfFontEncoding.Unicode));return f;}
        readonly Dictionary<double,XFont> citationFonts=new Dictionary<double,XFont>();
        void DrawCitation(string line,XFont font,double px,double baseline){
            XFont latin;
            if(!citationFonts.TryGetValue(font.Size,out latin))citationFonts[font.Size]=latin=new XFont(PaperReference.LatinFont,font.Size,XFontStyle.Regular,new XPdfFontOptions(PdfFontEncoding.Unicode));
            foreach(Match run in PaperReference.Runs.Matches(line)){
                var face=PaperReference.Latin(run.Value)?latin:font;
                g.DrawString(run.Value,face,ink,px,baseline);
                string visible=run.Value.TrimEnd(' ');
                px+=(visible.Length==0?0:g.MeasureString(visible,face).Width)+(run.Length-visible.Length)*font.Size*.25;
            }
        }
        void End(){if(g!=null){g.Dispose();g=null;}}
        public void Dispose(){End();doc.Dispose();}
        void New(double width,double height){
            token.ThrowIfCancellationRequested();End();var page=doc.AddPage();page.Width=width;page.Height=height;g=XGraphics.FromPdfPage(page);
        }
        void Image(byte[] data,double px,double py,double w,double h){
            if(data==null)return;
            using(var s=new MemoryStream(data))using(var image=XImage.FromStream(s))g.DrawImage(image,px,py,w,h);
        }
        void Next(){
            New(left==null?612:1224,792);x=left==null?48:660;y=54;
            if(left!=null){double k=Math.Min(1,792/left.Height);Image(left.Image,(612-612*k)/2,0,612*k,left.Height*k);g.DrawLine(XPens.LightGray,612,0,612,792);}
            g.DrawString("译窗   /   "+doc.PageCount,Font(9),muted,x,766);
        }
        IEnumerable<string> Lines(string s,double size,double width){
            // SimHei does not cover Unicode script digits. Use unambiguous plain
            // math notation in both layout measurement and drawing.
            s=PaperSheet.Printable(s);
            var font=Font(size);var cache=new Dictionary<string,double>();string line="";double used=0;
            foreach(Match m in Regex.Matches(s,@"[A-Za-z0-9_]+|\r?\n|[\uD800-\uDBFF][\uDC00-\uDFFF]|.")){
                string word=m.Value;if(word.EndsWith("\n")){yield return line;line="";used=0;continue;}
                double w;if(!cache.TryGetValue(word,out w))cache[word]=w=word==" "?size*.5:g.MeasureString(word,font).Width;
                if(line.Length!=0&&used+w>width){yield return line.TrimEnd();used=0;line="";}
                if(line.Length==0&&word==" ")continue;
                if(w>width&&word.Length>1){
                    foreach(char c in word){double cw=g.MeasureString(c.ToString(),font).Width;if(used+cw>width&&line.Length>0){yield return line;line="";used=0;}line+=c;used+=cw;}
                }else{line+=word;used+=w;}
            }
            if(line.Length>0)yield return line;
        }
        void Paragraph(string text,double size,bool secondary=false){
            if(size>12&&y>677)Next();
            foreach(string line in Lines(text,size,512)){
                if(y+size*1.5>742)Next();if(line.Length>0)g.DrawString(line,Font(size),secondary?muted:ink,x,y+size);y+=size*1.52;
            }
            y+=secondary?5:12;
        }
        void Flow(Passage t,bool both){
            token.ThrowIfCancellationRequested();var b=t.Block;
            if(Graphic(t)){
                double k=Math.Min(512/b.Width,680/b.Height);if(b.Kind=="公式")k=Math.Min(k,1.45);
                double h=b.Height*k;if(y+h>742)Next();Image(Picture(t),x+(512-b.Width*k)/2,y,b.Width*k,h);y+=h+8;return;
            }
            if(t.Warning!=null)Paragraph("第 "+t.Page.Number+" 页 · "+t.Warning,10,true);
            string val=Result(t);if(both&&t.Source!=val)Paragraph(t.Source,10,true);
            Paragraph(val,b.Kind=="标题"?16:b.Kind=="正文"?12:10);
        }
        void Original(PaperPage p){New(612,p.Height);Image(p.Image,0,0,612,p.Height);}
        void Facsimile(List<PaperPage> pages,bool spread){
            // All page pairs stay aligned; overflow follows the last source page.
            var notes=new List<KeyValuePair<int,List<PaperBlock>>>();
            foreach(var p in pages){
                token.ThrowIfCancellationRequested();var sheet=PaperSheet.Layout(p,token);
                double dx=spread?p.Width:0;New(p.Width+dx,p.Height);
                if(p.Image!=null)using(var s=new MemoryStream(p.Image))using(var image=XImage.FromStream(s)){
                    if(spread)g.DrawImage(image,0,0,p.Width,p.Height);
                    g.DrawImage(image,dx,0,p.Width,p.Height);
                }
                foreach(var a in sheet.Areas){
                    var b=a.Block;if(a.Note!=0)continue;
                    g.DrawRectangle(XBrushes.White,dx+a.Left,a.Top,a.Right-a.Left,a.Bottom-a.Top);
                }
                foreach(var a in sheet.Areas){
                    var b=a.Block;
                    if(a.Note!=0){
                        string id="["+a.Note+"]";var tiny=Font(7);double width=g.MeasureString(id,tiny).Width;
                        double beside=b.X-width-2;
                        if(beside<0||p.Blocks.Any(o=>o!=b&&o.X<b.X&&o.R>beside&&o.Y<b.Y+8&&o.B>b.Y))beside=p.Width-width-1;
                        g.DrawString(id,tiny,XBrushes.Blue,dx+beside,b.Y+7);continue;
                    }
                    var font=Font(a.Size);double y=b.Y+a.Size*.89;
                    if(a.Lines.Count==1&&b.Kind=="标题")y+=Math.Max(0,(b.Height-a.Size*1.05)/2);
                    for(int i=0;i<a.Lines.Count;i++){
                        string line=a.Lines[i];double offset=a.Center?Math.Max(0,(b.Width-g.MeasureString(line,font).Width)/2):i==0?a.Indent:0;
                        if(b.Kind=="参考文献")DrawCitation(line,font,dx+b.X+offset,y+i*a.Step);
                        else if(line.Length>0)g.DrawString(line,font,ink,dx+b.X+offset,y+i*a.Step);
                    }
                }
                if(spread)g.DrawLine(XPens.LightGray,dx,0,dx,p.Height);
                p.Overflow=sheet.Notes.Count;
                if(sheet.Notes.Count>0)notes.Add(new KeyValuePair<int,List<PaperBlock>>(p.Number,sheet.Notes));
            }
            if(notes.Count==0)return;
            Next();foreach(var entry in notes){
                int n=0;foreach(var b in entry.Value){
                    token.ThrowIfCancellationRequested();Paragraph("原文第 "+entry.Key+" 页   ["+(++n)+"]   "+b.Kind,14);
                    Paragraph(b.Value,11);
                }
            }
        }
        internal void Run(string path,List<PaperPage> pages,List<Passage> plan,int mode,bool both){
            if(mode==1||mode==PaperSettings.Spread)Facsimile(pages,mode==PaperSettings.Spread);
            else if(mode==0){Next();foreach(var item in plan)Flow(item,both);}
            else foreach(var page in pages){
                if(mode==3)Original(page);left=mode==2?page:null;Next();Paragraph("第 "+page.Number+" 页",9,true);
                foreach(var item in plan.Where(t=>t.Page==page))Flow(item,false);
            }
            End();token.ThrowIfCancellationRequested();doc.Save(path);
        }
    }
}
}
