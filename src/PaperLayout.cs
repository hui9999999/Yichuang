using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Pdf;
using Windows.Storage.Streams;
using Drawing=System.Drawing;
using NativePdf=UglyToad.PdfPig.PdfDocument;
namespace Yichuang {
internal class PaperSettings {
    internal const int Spread=8;
    internal bool FixedLayout {get{return Format==1||Format==Spread;}}
    internal int Columns,Format,Review,Subject,Parser;
    internal string DocumentTerms="";
    internal PaperSettings Copy(){return (PaperSettings)MemberwiseClone();}
    internal ModelProfile Reviewer,Translator;
    internal bool Hybrid,Scan,References=true,Academic=true,Illustrations=true,Join=true,OriginalTerm=true;
    internal string Terms="";
    internal static readonly string[] Formats={"单栏阅读 PDF","原版式 PDF","左右重排 PDF","交替对照 PDF","Word 文档","Markdown","交互式 HTML","纯文本 TXT","原版双页对照 PDF"};
    internal static readonly string[] Extensions={".pdf",".pdf",".pdf",".pdf",".docx",".md",".html",".txt",".pdf"};
}
internal class PaperRect {
    public double X,Y,R,B;
    public double Width{get{return R-X;}}public double Height{get{return B-Y;}}
    public void Include(PaperRect o){X=Math.Min(X,o.X);Y=Math.Min(Y,o.Y);R=Math.Max(R,o.R);B=Math.Max(B,o.B);}
}
internal class PaperBlock:PaperRect {
    public string Raw="",Value,Kind="正文";
    public int Column;
    public bool Exclude,Keep;
    internal bool Original,Continuation;
    public PaperBlock Copy(){return (PaperBlock)MemberwiseClone();}
    public override string ToString(){return (Exclude?"[跳过] ":Keep?"[原样] ":"")+Kind+"   "+Raw;}
}
internal class PaperPage {
    internal int Number,Columns,Restored,Overflow;
    internal double Width=612,Height,Font;
    internal bool Ocr,Uncertain,Miner;
    internal byte[] Image;
    internal List<PaperBlock> Blocks=new List<PaperBlock>();
    internal List<Glyph> Glyphs=new List<Glyph>();
    internal class Glyph {public double X,R,Base,Size; public string Text;}
    internal PaperPage Clone(){var p=(PaperPage)MemberwiseClone();p.Blocks=Blocks.Select(b=>b.Copy()).ToList();return p;}
    internal byte[] Crop(PaperRect box){
        if(box==null)return Image;
        using(var stream=new MemoryStream(Image))using(var img=new Drawing.Bitmap(stream)){
            int x=Math.Max(0,(int)(box.X*img.Width/Width)),y=Math.Max(0,(int)(box.Y*img.Height/Height));
            int r=Math.Min(img.Width,(int)Math.Ceiling(box.R*img.Width/Width)),b=Math.Min(img.Height,(int)Math.Ceiling(box.B*img.Height/Height));
            if(x>=r||y>=b)return null;
            using(var crop=img.Clone(new Drawing.Rectangle(x,y,r-x,b-y),Drawing.Imaging.PixelFormat.Format24bppRgb))using(var buf=new MemoryStream()){
                crop.Save(buf,Drawing.Imaging.ImageFormat.Png);return buf.ToArray();
            }
        }
    }
    bool Native(NativePdf doc){
        if(doc==null)return false;
        try{
            var p=doc.GetPage(Number);double scale=Width/p.Width;
            if(Math.Abs(p.Height*scale-Height)>8)return false;
            foreach(var c in p.Letters){
                var a=c.StartBaseLine;var b=c.EndBaseLine;
                if(Math.Abs(a.Y-b.Y)>0.5||string.IsNullOrWhiteSpace(c.Value)||a.X<0||a.Y<0||a.Y>p.Height)continue;
                double size=c.PointSize*scale;
                if(size<=0||size>Height)size=c.GlyphRectangle.Height*scale*1.3;
                Glyphs.Add(new Glyph{X=a.X*scale,R=b.X*scale,Base=Height-a.Y*scale,Size=Math.Max(2,size),Text=Regex.Replace(c.Value,@"[\p{Cc}\uE000-\uF8FF]","�")});
            }
            int valid=Glyphs.Count(g=>g.Text.Any(char.IsLetterOrDigit));
            return valid>0&&!(valid<35&&p.NumberOfImages>0)&&Glyphs.Count(g=>g.Text.Any(c=>c=='\ufffd'||char.IsControl(c)||c>='\ue000'&&c<='\uf8ff'))*12<Glyphs.Count;
        }catch(OperationCanceledException){throw;}catch(Exception){return false;}
    }
    internal static async Task Extract(string path,PaperSettings opt,Action<string> progress,Action<PaperPage> send){
        var token=CancellationToken.None;
        var file=await Vision.Wait(Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)));
        var pdf=await Vision.Wait(PdfDocument.LoadFromFileAsync(file));
        NativePdf native=null;
        if(!opt.Scan)try{native=NativePdf.Open(path);}catch(Exception){/* Windows can still render for OCR. */}
        double dpi=1;
        using(native)for(uint i=0;i<pdf.PageCount;i++){
            token.ThrowIfCancellationRequested();progress("解析版面  "+(i+1)+" / "+pdf.PageCount);
            using(var page=pdf.GetPage(i))using(var stream=new InMemoryRandomAccessStream()){
                var p=new PaperPage{Number=(int)i+1,Height=612*page.Size.Height/page.Size.Width};
                p.Ocr=!p.Native(native);
                uint w=(uint)Math.Max(1,Math.Min(p.Ocr?2100:1440,(p.Ocr?3000:2200)*612/p.Height));
                await Vision.Wait(page.RenderToStreamAsync(stream,new PdfPageRenderOptions{DestinationWidth=(uint)Math.Max(1,w/dpi)}));stream.Seek(0);
                var decoder=await Vision.Wait(Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream));stream.Seek(0);
                if(i==0){
                    dpi=(double)decoder.PixelWidth/w;
                    if(dpi>1.1){stream.Size=0;await Vision.Wait(page.RenderToStreamAsync(stream,new PdfPageRenderOptions{DestinationWidth=(uint)(w/dpi)}));stream.Seek(0);
                        decoder=await Vision.Wait(Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream));stream.Seek(0);}
                }
                stream.Seek(0);using(var reader=new DataReader(stream.GetInputStreamAt(0))){
                    p.Image=new byte[stream.Size];var read=reader.LoadAsync((uint)stream.Size);while(read.Status==Windows.Foundation.AsyncStatus.Started)await Task.Delay(5,token);
                    read.GetResults();reader.ReadBytes(p.Image);
                }
                if(p.Ocr){
                    p.Glyphs.Clear();double k=612.0/decoder.PixelWidth;
                    var result=await LocalOcr.Read(p.Image,Vision.Language,true,false,token);
                    foreach(var line in result.Lines){
                        var b=line.Box;
                        p.Glyphs.Add(new Glyph{X=b.Left*k,R=b.Right*k,Base=(b.Bottom-.12*b.Height)*k,Size=Math.Max(3,b.Height*k*.9),Text=line.Text});
                    }
                }
                send(p);
            }
        }
    }
    internal static async Task<List<PaperPage>> Read(string path,PaperSettings opt,Action<string> progress,CancellationToken token,bool editable=true){
        var pages=await PaperReader.Load(path,opt,progress,token,editable).ConfigureAwait(false);
        if(pages.Count==0)throw new IOException("PDF 没有可读页面。");
        // Only suppress repeated short text near physical page edges.
        var repeated=pages.SelectMany(p=>p.Blocks.Where(b=>b.Raw.Length>2&&b.Raw.Length<110&&(b.B<p.Height*.08||b.Y>p.Height*.92)).Select(b=>new{p.Number,Block=b,Key=Regex.Replace(b.Raw,@"\d+","#")})).GroupBy(v=>v.Key);
        foreach(var g in repeated.Where(g=>g.Select(v=>v.Number).Distinct().Count()>=Math.Max(2,pages.Count*.45)))foreach(var v in g){v.Block.Exclude=true;v.Block.Kind="页眉页脚";}
        return pages;
    }
    class Row:PaperRect {public string Text;public double Size,Base;public int Col;}
    // All page geometry is in a fixed 612-unit coordinate space, with origin at top left.
    List<List<Glyph>> Baselines(){
        var lines=new List<List<Glyph>>();
        // Reattach small superscripts to their baseline before detecting gutters.
        // Use copies so preview re-analysis never mutates the original glyphs.
        var glyphs=Glyphs.OrderBy(g=>g.Base).ToList();
        if(!Ocr){
            var bases=glyphs.Where(g=>g.Size>=Font*.86).ToLookup(g=>(int)Math.Floor(g.X/Font));
            for(int i=0;i<glyphs.Count;i++){
                var g=glyphs[i];
                if(g.Text=="†"||g.Text=="‡"){
                    int k=(int)Math.Floor(g.X/Font);
                    var host=bases[k].Concat(bases[k+1]).Concat(bases[k-1]).FirstOrDefault(ch=>ch.Base-g.Base>Font*.21&&ch.Base-g.Base<Font*.58&&Math.Min(Math.Abs(ch.R-g.X),Math.Abs(ch.X-g.R))<Font*.48);
                    if(host!=null)glyphs[i]=new Glyph{X=g.X,R=g.R,Size=g.Size,Base=host.Base,Text=g.Text};
                    continue;
                }
                if(g.Size>Font*.81||g.Text.Length!=1||g.Text[0]<'0'||g.Text[0]>'9')continue;
                int bin=(int)Math.Floor(g.X/Font);
                var prior=bases[bin].Concat(bases[bin-1]).Concat(bases[bin-2]).FirstOrDefault(b=>(b.Base-g.Base>Font*.25&&b.Base-g.Base<Font*.51||g.Base-b.Base>Font*.09&&g.Base-b.Base<Font*.30)&&Math.Abs(b.R-g.X)<Font*.14);
                if(prior!=null)glyphs[i]=new Glyph{X=g.X,R=g.R,Size=g.Size,Base=prior.Base,Text=(prior.Base>g.Base?"⁰¹²³⁴⁵⁶⁷⁸⁹":"₀₁₂₃₄₅₆₇₈₉")[g.Text[0]-'0'].ToString()};
            }
            // Preserve multi-digit notes. A small denominator below a prose line
            // indicates an inline fraction, not a normal baseline value.
            for(int i=1;i<glyphs.Count;i++){
                var g=glyphs[i];var prev=glyphs[i-1];
                if(g.Size<Font*.81&&g.Text.Length==1&&g.Text[0]>='0'&&g.Text[0]<='9'&&prev.Text.Length==1&&
                    "⁰¹²³⁴⁵⁶⁷⁸⁹".Contains(prev.Text)&&Math.Abs(g.X-prev.R)<Font*.14&&prev.Base-g.Base>Font*.25&&prev.Base-g.Base<Font*.51)
                    glyphs[i]=new Glyph{X=g.X,R=g.R,Size=g.Size,Base=prev.Base,Text="⁰¹²³⁴⁵⁶⁷⁸⁹"[g.Text[0]-'0'].ToString()};
            }
            glyphs=glyphs.OrderBy(g=>g.Base).ToList();
        }
        foreach(var g in glyphs){
            if(lines.Count==0||g.Base-lines.Last()[0].Base>Font*(Ocr?.34:.24))lines.Add(new List<Glyph>());
            lines.Last().Add(g);
        }
        foreach(var line in lines)line.Sort((a,b)=>{
            int byX=a.X.CompareTo(b.X);if(byX!=0)return byX;
            return "₀₁₂₃₄₅₆₇₈₉".Contains(b.Text).CompareTo("₀₁₂₃₄₅₆₇₈₉".Contains(a.Text));
        });return lines;
    }
    double Gutter(List<List<Glyph>> rows,double center,double radius,out double score){
        // Find a sustained empty strip between two populated columns, not a word space.
        double best=center;score=0;int supported=0;
        // Count one vote per baseline on either side, even for staggered columns.
        var spans=rows.Where(l=>l.Last().R-l[0].X>Width*.12).ToArray();
        for(double x=center-radius;x<=center+radius;x+=2){
            int blocked=0;double clearance=0;
            var lhs=new HashSet<int>();var rhs=new HashSet<int>();
            foreach(var line in spans){
                int k=line.FindIndex(g=>g.R>x);if(k<0)k=line.Count;
                double gap=Math.Min(k==0?100:x-line[k-1].R,k==line.Count?100:line[k].X-x);
                if(gap<Math.Max(3,Font*.34)){blocked++;continue;}
                int band=(int)(line[0].Base/(Font*3));
                if(line[0].X<x-32)lhs.Add(band);
                if(line.Last().R>x+32)rhs.Add(band);
                clearance+=Math.Min(12,gap);
            }
            int votes=lhs.Count(rhs.Contains);
            double s=(votes*2.5+.012*clearance-1.3*blocked)/Math.Max(1,spans.Length)-Math.Abs(x-center)/Width*1.4;
            if(s>score){score=s;best=x;supported=votes;}
        }
        if(supported<2)score=0;return best;
    }
    Row MakeRow(List<Glyph> group,int col){
        var sb=new StringBuilder();Glyph prev=null;
        double size=group.Select(g=>g.Size).OrderBy(s=>s).ElementAt(group.Count/2);
        foreach(var g in group){
            if(prev!=null){double gap=g.X-prev.R;
                if(gap>size*.115||Ocr&&gap>=0&&g.Text[0]<128&&prev.Text[0]<128)sb.Append(' ');
            }
            sb.Append(g.Text.Length==1&&"⁰¹²³⁴⁵⁶⁷⁸⁹₀₁₂₃₄₅₆₇₈₉".Contains(g.Text)?g.Text:g.Text.Normalize(NormalizationForm.FormKC));prev=g;
        }
        string text=Regex.Replace(sb.ToString(),@"[\p{Cc}\u00ad]","").Trim();
        return new Row{Text=text,X=group[0].X,R=group.Last().R,Y=group[0].Base-size*.88,B=group[0].Base+size*.21,Base=group[0].Base,Size=size,Col=col};
    }
    internal void Analyze(int mode,double custom=.5){
        Blocks.Clear();Uncertain=false;
        if(Glyphs.Count==0){Columns=1;Uncertain=true;Blocks.Add(new PaperBlock{Kind="插图",Keep=true,R=Width,B=Height});return;}
        Font=Glyphs.OrderBy(x=>x.Size).ElementAt(Glyphs.Count/2).Size;
        var rows=Baselines();
        if(Ocr&&rows.Count>10){
            foreach(var line in rows)line.RemoveAll(t=>(t.R<Width*.06||t.X>Width*.94)&&t.Text.Length<4&&t.Size>Font*1.22);
            rows.RemoveAll(line=>line.Count==0);
        }double a,b,c;
        double mid=Gutter(rows,Width*.5,Width*.115,out a),left=Gutter(rows,Width/3,Width*.072,out b),right=Gutter(rows,Width*2/3,Width*.072,out c);
        Columns=mode==4?2:mode>0?mode:Math.Min(b,c)>.29&&Math.Min(b,c)>a?3:a>.17?2:1;
        Uncertain=Ocr||Columns==3||mode==0&&(a>.07&&a<.4||Glyphs.Count<25);
        if(mode==4)mid=Width*custom;
        var cuts=Columns==3?new[]{left,right}:Columns==2?new[]{mid}:new double[0];
        var bands=new List<Row>();
        foreach(var line in rows){
            var groups=new List<List<Glyph>>{new List<Glyph>()};int col=0;bool span=false;
            foreach(double cut in cuts){
                if(line[0].X>=cut||line.Last().R<=cut)continue;
                int k=line.FindIndex(g=>g.R>cut);
                // A long equation may project a few points into the gutter.
                if(cuts.Length==1&&line.Any(g=>g.Text=="=")&&line[0].X<cut-Font*4){
                    int split=line.FindIndex(g=>g.X>=cut+Font*.55);
                    if(line.Last().R<cut+Font*1.5){groups[0].AddRange(line);break;}
                    if(split>0&&line[split].X-line[split-1].R>Font*.38&&line[split].X<cut+Font*2){
                        groups[0].AddRange(line.Take(split));groups.Add(line.Skip(split).ToList());break;
                    }
                }
                if(k<=0||line[k].X-line[k-1].R<Font*.8||line[k].X<cut)span=true;
            }
            if(Number==1&&line[0].Base<Height*.26&&line[0].Size>Font*1.13&&line.Last().Size>Font*1.13&&line[0].X<Width*.42&&line.Last().R>Width*.58)span=true;
            if(groups[0].Count==0)foreach(var g in line){
                int n=span?0:cuts.Count(x=>x<g.X);
                if(n!=col&&groups.Last().Count>0)groups.Add(new List<Glyph>());
                col=n;groups.Last().Add(g);
            }
            foreach(var g in groups){var row=MakeRow(g,span?-1:cuts.Count(x=>x<g[0].X));
                if(row.Text.Length==0||Regex.IsMatch(row.Text,@"^\d{1,4}$")&&(row.Y>Height*.9||row.Y<Height*.06))continue;
                if(row.Size<Font*.82&&row.Text.Length<=3&&row.Text.All(char.IsDigit))continue;
                bands.Add(row);
            }
        }
        // Keep undecodable inline glyphs attached to their paragraph. The export
        // includes its original image for verification, without guessing the symbol.
        foreach(var mark in bands.Where(r=>r.Text=="�"&&r.Size<Font*.8).ToArray()){
            var host=bands.FirstOrDefault(r=>r.Col==mark.Col&&r.Size>=Font*.8&&mark.X>=r.X&&mark.X<=r.R&&Math.Abs(r.Base-mark.Base)<Font*.5);
            if(host!=null){host.Text+=" �";bands.Remove(mark);}
        }
        foreach(var fraction in bands.Where(r=>r.Size<Font*.8&&Regex.IsMatch(r.Text,@"[−+=]")).ToArray()){
            var host=bands.FirstOrDefault(r=>r.Col==fraction.Col&&r.Size>=Font*.86&&fraction.X>=r.X&&fraction.R<=r.R+Font&&fraction.Base>r.Base&&fraction.Base-r.Base<Font*.8&&Regex.Matches(r.Text,@"[a-zA-Z]{3,}").Count>=2);
            if(host==null)continue;
            host.Text=Regex.Replace(host.Text,@"\s+\d+\s*([.,;]?)$"," �$1");
            if(!host.Text.Contains("�"))host.Text+=" �";
            host.Include(fraction);bands.Remove(fraction);
        }
        var pending=new List<Row>();
        foreach(var row in bands){
            if(row.Col!=-1){pending.Add(row);continue;}
            Flush(pending,cuts);pending.Clear();Paragraphs(new List<Row>{row},0,Width);
        }
        Flush(pending,cuts);
        for(int i=1;i<Blocks.Count;i++){
            var t=Blocks[i];var prior=Blocks[i-1];
            if(prior.Kind=="标题"&&t.Kind=="标题"&&prior.Column==t.Column&&t.Y-prior.B<Font*.53&&t.Y>=prior.Y&&!Regex.IsMatch(t.Raw,@"^\d|^(?:Abstract|References|摘要|参考文献)$",RegexOptions.IgnoreCase)){
                prior.Raw=JoinText(prior.Raw,t.Raw);prior.Include(t);Blocks.RemoveAt(i--);continue;
            }
            if((t.Column<0||prior.Kind=="图注"&&t.Column==0&&t.X<Width*.2)&&prior.Column<0&&t.Kind=="正文"&&(prior.Kind=="正文"||prior.Kind=="图注")&&t.Y-prior.B<Font*.45){
                prior.Raw=JoinText(prior.Raw,t.Raw);prior.Include(t);Blocks.RemoveAt(i--);
            }
        }
        // Footnotes with prose are translatable. Keep URLs, tiny table rows and labels verbatim.
        // A single unresolved glyph after a complete sentence need not silence the
        // whole footnote. Plan flags it and PaperSheet keeps the original crop.
        foreach(var noteBlock in Blocks.Where(x=>x.Kind=="脚注"&&x.Keep)){
            if(noteBlock.Raw.Contains("�")&&!Regex.IsMatch(noteBlock.Raw,@"^[^�]+[.!?。！？]\s*�$"))continue;
            if(!Regex.IsMatch(noteBlock.Raw,@"https?://|@|^#")&&(Regex.Matches(noteBlock.Raw,@"\b[a-zA-Z]{3,}\b").Count>=6||Regex.Matches(noteBlock.Raw,@"[\u3400-\u9fff]").Count>=12))noteBlock.Keep=false;
        }
        DetectFigures(cuts);
        foreach(var box in Blocks.Where(t=>t.Kind=="公式")){
            box.X=Math.Max(0,box.X-2);box.R=Math.Min(Width,box.R+2);
            box.Y=Math.Max(0,box.Y-1.4);box.B=Math.Min(Height,box.B+2);
        }
        Uncertain|=Blocks.Any(t=>t.Raw.Contains("�"));
    }
    void Flush(List<Row> pending,double[] cuts){
        for(int col=0;col<Columns;col++){
            var lines=pending.Where(l=>l.Col==col).ToList();if(lines.Count==0)continue;
            Paragraphs(lines,col==0?0:cuts[col-1],col==cuts.Length?Width:cuts[col]);
        }
    }
    static readonly Regex Heading=new Regex(@"^(abstract|摘要|references|参考文献|acknowledg(e)?ments?|introduction|conclusions?|(?:[A-Z]\.|\d+(?:\.\d+)*\.?)\s+[A-Z\u3400-\u9fff][^.!?]{0,85})$",RegexOptions.IgnoreCase);
    static readonly Regex Caption=new Regex(@"^(?:Fig(?:ure)?\.?|Table|图|表)\s*\d+[.:：](?:\s|$)",RegexOptions.IgnoreCase);
    static readonly Regex MathLine=new Regex(@"(?:[=∑∫∏√≈∈≤≥±∞]|\(\d+\)$)");
    internal static string JoinText(string a,string b){
        if(a.Length==0||b.Length==0)return a+b;
        if(a.EndsWith("-")&&(char.IsUpper(b[0])||char.IsDigit(b[0])))return a+b;
        if(a.EndsWith("-")&&char.IsLower(b[0])){
            if(Regex.IsMatch(a,@"\b[A-Z]-$")||Regex.IsMatch(b,@"(?i)^(?:induced|amplifying|amplification|reducing|reducer|amplifier|based|dependent|independent|specific|related|driven|controlled|dimensional|sensitive|adjusted|level|order|free|wise|scale|trained|term|fold|shaped|like)\b"))return a+b;
            if(Regex.IsMatch(a,@"(?i)\bpre-$")&&b.StartsWith("vent")||!Regex.IsMatch(a,@"(?i)(?:\b(?:end|state|of|the|non|high|low|mid|well|pre|post|self|fine|real|cross|multi|long|short)|\d+)-$"))a=a.Substring(0,a.Length-1);
            return a+b;
        }
        return a+(a.Last()>=0x3400&&b[0]>=0x3400?"":" ")+b;
    }
    void Paragraphs(List<Row> lines,double edge,double end){
        double right=lines.Max(l=>l.R);Row prev=null;PaperBlock cur=null;
        // Classify complete displays together with the numerator, denominator and
        // limits on nearby baselines. Do not turn sentences with inline math into images.
        var math=new HashSet<Row>(lines.Where(l=>(MathLine.IsMatch(l.Text)||Regex.IsMatch(l.Text,@"^[−+=-].*\(\d+[a-z]?\)\s*�?$"))&&!l.Text.Contains("@")&&
            Regex.Matches(l.Text,@"[a-zA-Z]{3,}|[\u3400-\u9fff]{2,}").Count<2));
        foreach(var sequence in new IEnumerable<Row>[]{lines,lines.AsEnumerable().Reverse()}){
            Row last=null;
            foreach(var l in sequence){
                if(last!=null&&math.Contains(last)&&Math.Abs(l.Base-last.Base)<Font*1.18&&l.Text.Length<46&&
                    !Regex.IsMatch(l.Text,@"[a-zA-Z]{3,}|[\u3400-\u9fff]{2,}|[?!:]"))math.Add(l);
                last=l;
            }
        }
        foreach(var l in lines){
            if(Ocr&&l.Size>=Font*.78&&l.Size<=Font*1.31)l.Size=Font;
            var text=l.Text;bool meta=Number==1&&l.Y<Height*.30&&l.Size<Font*1.4&&(l.Col<0||text.Contains("@"))&&l.Y>Height*.08;
            bool item=Regex.IsMatch(text,@"^(?:\d+[.)]|[•▪])\s+")&&l.Size<Font*1.09;
            bool foot=l.Y>Height*.62&&l.Size<Font*.935&&l.Size>=Font*.76;
            bool heading=!item&&!Regex.IsMatch(text,@"^0\.\d+\s")&&(l.Size>Font*1.14||l.Size>=Font*.97&&Heading.IsMatch(text)&&!Regex.IsMatch(text,@"^[A-Z]\. [A-Z][a-z]+ .*\b[a-z]{3,}\b"));
            string kind=Caption.IsMatch(text)&&!(text.StartsWith("Fig.")&&l.Size>=Font*.97&&prev!=null&&l.Base-prev.Base<Font*1.4)?"图注":meta?"署名":heading?"标题":
                math.Contains(l)?"公式":foot?"脚注":l.Size<Font*.76?"图内文字":item?"列表":"正文";
            double gap=prev==null?0:l.Base-prev.Base;
            // Keep names and addresses verbatim; translate standalone affiliation lines.
            if(meta&&!text.Contains("@")&&!text.Contains("://")&&Regex.IsMatch(text,@"(?i)\b(university|institute|research|laboratory|college|department)\b"))kind="机构";
            // Small type near the bottom is often the continuation of a caption,
            // not a footnote. A model name can also wrap just before a numbered line.
            if(cur!=null&&cur.Kind=="图注"&&gap>0&&gap<Font*1.4&&Math.Abs(prev.Size-l.Size)<Font*.1&&
                (kind=="脚注"||kind=="列表"&&prev.Text.EndsWith("-"))&&(!Regex.IsMatch(prev.Text,@"[。.!?]$")||prev.R>right-Font*1.5&&Math.Abs(l.X-prev.X)<Font*.6))kind="正文";
            bool start=prev==null||gap>Font*1.63||l.Col<0||kind=="标题"||kind=="列表"||kind=="图注"||kind=="署名";
            if(!start){
                bool continuation=kind=="正文"&&(cur.Kind=="图注"||cur.Kind=="列表");
                start=kind!=cur.Kind&&!continuation;
                if(kind=="公式"&&!start)start=gap>Font*1.58;
                else if(!start){
                    bool ended=Regex.IsMatch(prev.Text,@"[。.!?:;][”’""']?[⁰¹²³⁴⁵⁶⁷⁸⁹]*$");
                    bool indent=l.X-prev.X>Font*.72&&prev.R-l.X>Font*4;
                    start=Math.Abs(l.Size-prev.Size)>Font*.18||gap>Font*1.45&&ended||
                        ended&&(prev.R<right-Font*2.1||indent||prev.X-l.X>Font*.7)||
                        cur.Kind=="列表"&&l.X<cur.X-Font*.5||cur.Kind=="图注"&&(gap>Font*1.4||l.Size>prev.Size*1.08)||
                        kind=="脚注"&&l.X-prev.X>Font*.7;
                    if(prev.Text.EndsWith("-")&&char.IsLower(text[0])&&gap<Font*1.5)start=false;
                }
            }
            if(start){cur=new PaperBlock{Kind=kind,Raw=text,Keep=kind=="署名"||kind=="图内文字"||kind=="公式"||kind=="脚注",X=l.X,Y=l.Y,R=l.R,B=l.B,Column=l.Col};Blocks.Add(cur);}
            else{cur.Include(l);cur.Raw=kind=="公式"?cur.Raw+"\n"+text:JoinText(cur.Raw,text);}prev=l;
        }
    }
    void DetectFigures(double[] cuts){
        foreach(var caption in Blocks.Where(b=>b.Kind=="图注").ToArray()){
            int col=caption.Column;double x=col<=0?0:cuts[col-1],r=col<0||col>=cuts.Length?Width:cuts[col];
            var candidates=Blocks.Where(b=>b.B<=caption.Y+1&&b.R>x&&b.X<r).OrderByDescending(b=>b.B).ToList();
            bool table=Regex.IsMatch(caption.Raw,@"^(?:Table|表)",RegexOptions.IgnoreCase);
            var above=candidates.FirstOrDefault(t=>t.Kind=="署名"||t.Kind=="标题"||t.Kind=="列表"||t.Kind=="图注"||t.Kind=="正文"&&(!table||Regex.Matches(t.Raw,@"\d+\.\d+").Count<3)&&Regex.Matches(t.Raw,@"[A-Za-z]{3,}|[\u3400-\u9fff]{3,}").Count>=7 && t.Width>(r-x)*.53);
            if(col<0&&above!=null&&above.Column>=0&&caption.Y-above.B<Font*3)continue;
            double y=above==null?Math.Max(0,Blocks.Min(t=>t.Y)-9):above.B+2;
            if(caption.Y-y<Font*3)continue;
            var figure=new PaperBlock{Kind="插图",Keep=true,Column=col,X=x+1,R=r-1,Y=y,B=caption.Y-1};
            var inside=candidates.Where(t=>t.Y>=y-2&&(col<0||t.Column==col)).ToList();
            if(inside.Any(t=>t.Kind=="正文"&&t.Raw.Length>140&&Regex.Matches(t.Raw,@"[a-z]{4,}").Count>12&&
                !(table&&inside.Any(other=>other.B>=t.Y&&other.Y<=t.B&&Regex.Matches(other.Raw,@"\d+\.\d+").Count>=3))))continue;
            Blocks.RemoveAll(inside.Contains);
            Blocks.Insert(Blocks.IndexOf(caption),figure);
        }
        Uncertain|=Blocks.Any(b=>b.Kind=="图内文字"||b.Kind=="公式"||b.Kind=="插图"||b.Kind=="图注");
    }
}
}
