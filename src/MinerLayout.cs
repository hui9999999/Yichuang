using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Threading;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace Yichuang {
internal static class MinerLayout {
    const int MaxJson=32*1024*1024;
    static object Get(Map m,string key){object o;return m!=null&&m.TryGetValue(key,out o)?o:null;}
    internal static string Str(Map m,string key){return Convert.ToString(Get(m,key),CultureInfo.InvariantCulture)??"";}
    internal static int Int(Map m,string key){int n;return int.TryParse(Str(m,key),out n)?n:-1;}
    static readonly object[] Empty=new object[0];
    internal static object[] Arr(Map m,string key){return Get(m,key) as object[]??Empty;}
    static double Num(object o){double n;return double.TryParse(Convert.ToString(o,CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out n)&&n>=0&&n<=100000?n:-1;}
    static string Text(Map b){
        if(b==null)return "";
        foreach(var k in new[]{"text","content","latex"})if(Get(b,k) is string)return Str(b,k);
        if(Get(b,"content") is Map)return Text((Map)Get(b,"content"));
        foreach(string k in new[]{"lines","spans","content","list_items","items","title_content","paragraph_content","list_content","text","abstract_content","reference_content","ref_text"}){
            var parts=Arr(b,k);if(parts.Length==0)continue;
            var buf=new StringBuilder();
            foreach(var part in parts){var s=part as string??Text(part as Map);if(s.Length==0)continue;
                if(buf.Length>0&&k=="lines"&&buf[buf.Length-1]=='-'&&char.IsLower(s[0])){
                    var joined=PaperPage.JoinText(buf.ToString(),s);buf.Clear();buf.Append(joined);continue;
                }
                if(buf.Length>0&&k!="spans"&&k!="content"&&!k.EndsWith("_content")&&buf[buf.Length-1]<0x3400&&s[0]<0x3400)buf.Append(' ');
                buf.Append(s);
            }return buf.ToString();
        }return "";
    }
    internal static bool Complex(PaperPage p){
        var b=p.Blocks.Where(x=>!x.Exclude).ToList();
        return p.Ocr||p.Columns>2||b.Any(x=>x.Raw.Contains("�")||x.Kind=="插图"&&x.Column<0)||b.Count(x=>x.Kind=="公式"||x.Kind=="插图")>=2||b.Count(x=>x.Kind=="图内文字")>=4;
    }
    internal static int[] Range(string s,int count){
        var pages=new SortedSet<int>();
        foreach(string piece in s.Replace('，',',').Split(',')){
            var pair=piece.Split('-');int a,b;
            if(pair.Length>2||!int.TryParse(pair[0],out a)||!int.TryParse(pair.Last(),out b)||a<1||a>b||b>count)throw new IOException("页码无效，请输入 1 到 "+count+" 之间的页码，例如 1,3-5。");
            for(int j=a;j<=b;j++)pages.Add(j);
        }
        return pages.ToArray();
    }
    internal static string Ranges(int[] ids){
        var parts=new List<string>();for(int i=0;i<ids.Length;i++){int first=ids[i];while(i+1<ids.Length&&ids[i+1]==ids[i]+1)i++;parts.Add(first==ids[i]?first.ToString():first+"-"+ids[i]);}return string.Join(",",parts);
    }
    static void Block(Map b,PaperPage p,double w,double h,List<PaperBlock> blocks,bool citation=false){
        var type=Str(b,"type").ToLowerInvariant();
        if(type=="header"||type=="footer"||type=="page_number"||type=="page_header"||type=="page_footer"||type=="discarded")return;
        citation=citation||type=="reference"||type=="ref_text"||type=="reference_item"||type=="reference_list";
        var children=Arr(b,"blocks");
        if(children.Length>0&&children.OfType<Map>().All(c=>Arr(c,"bbox").Length==4)){
            foreach(var child in children.OfType<Map>())Block(child,p,w,h,blocks,citation);return;
        }
        var rect=Arr(b,"bbox");if(rect.Length!=4)return;
        double x=Num(rect[0]),y=Num(rect[1]),r=Num(rect[2]),bot=Num(rect[3]);
        if(x<0||y<0||x>=r||y>=bot||r>w*1.015||bot>h*1.015)return;
        var area=new PaperBlock{X=x*p.Width/w,Y=y*p.Height/h,R=Math.Min(p.Width,r*p.Width/w),B=Math.Min(p.Height,bot*p.Height/h)};
        if(area.Width<1||area.Height<1)return;
        area.Column=area.Width>p.Width*.6?-1:Math.Min(p.Columns-1,(int)((area.X+area.R)*.5*p.Columns/p.Width));
        if(type.Contains("caption"))area.Kind="图注";
        else if(type.Contains("footnote"))area.Kind="脚注";
        else if(type.Contains("equation")||type=="formula"||type=="interline_equation"){area.Kind="公式";area.Keep=true;}
        else if(type.StartsWith("table")||type.StartsWith("image")||type.StartsWith("chart")||type.StartsWith("figure")){area.Kind="插图";area.Keep=true;}
        else if(type.Contains("title")||type=="heading"||Int(b,"text_level")>0)area.Kind="标题";
        else if(type=="code"){area.Kind="代码";area.Keep=true;}
        else if(citation)area.Kind="参考文献";
        else if(type=="list"||type=="list_item")area.Kind="列表";
        if(area.Kind!="插图")area.Raw=Text(b).Trim();
        if(area.Raw.Length==0&&!area.Keep)return;
        if(area.Raw.Length>100000||blocks.Count>=2000)throw new IOException("解析区块过大，请改用本地解析。");
        if(area.Raw.Contains("@")&&area.Y<p.Height*.33){area.Kind="署名";area.Keep=true;}
        blocks.Add(area);
    }
    static double Intersection(PaperBlock a,PaperBlock b){
        return Math.Max(0,Math.Min(a.R,b.R)-Math.Max(a.X,b.X))*Math.Max(0,Math.Min(a.B,b.B)-Math.Max(a.Y,b.Y));
    }
    static string KeyText(string s){return Regex.Replace(s,@"\s+","");}
    static string PlainMath(string source){
        // Only substitute typographic wrappers with an unambiguous text equivalent.
        // Never flatten fractions, roots, superscripts, subscripts or display formulas.
        string s=Regex.Replace(source,@"\\(?:mathbf|mathcal|mathrm|mathit|boldsymbol)\s*\{([a-zA-Z])\}","$1");
        s=Regex.Replace(s,@"\\times\b","×");s=Regex.Replace(s,@"\\sigma\b","σ");
        return s.Replace("$","").Replace('−','-');
    }
    // OCR and PDF text runs often disagree on TeX vs. Unicode. This key is for
    // comparing duplicated prose only; never substitute it for the model input.
    static string ProseKey(string text){
        string s=PaperSheet.InlineSymbols(PlainMath(text));
        s=Regex.Replace(s,@"[⁰¹²³⁴⁵⁶⁷⁸⁹]+|[₀₁₂₃₄₅₆₇₈₉]+",m=>("₀₁₂₃₄₅₆₇₈₉".Contains(m.Value[0])?"_":"^")+m.Value.Normalize(NormalizationForm.FormKC));
        return KeyText(s.Replace('“','"').Replace('”','"').Replace('’','\''));
    }
    static void TrimSpill(PaperPage page,PaperPage local,PaperPage following){
        var prose=local.Blocks.Where(b=>b.Kind=="正文"&&!b.Keep&&!b.Exclude).ToList();
        var across=following==null||following.Ocr?null:following.Blocks.FirstOrDefault(b=>b.Kind=="正文"&&!b.Keep&&!b.Exclude);
        for(int i=0;i<prose.Count;i++){
            var b=prose[i];var next=i+1<prose.Count?prose[i+1]:across;
            if(next==null||next!=across&&next.Column==b.Column||next.Raw.Contains("�")||next.Raw.Length<32||b.Raw.Length<40)continue;
            var hits=page.Blocks.Where(o=>Intersection(b,o)>.12*Math.Min(b.Width*b.Height,o.Width*o.Height)).ToArray();
            if(hits.Length!=1)continue;
            var other=hits[0];
            if(other.Kind!="正文"||other.Keep||other.Exclude||other.Raw.Length<=b.Raw.Length||Intersection(b,other)<.62*b.Width*b.Height)continue;
            string suffix=ProseKey(next.Raw),whole=ProseKey(other.Raw);
            if(!whole.EndsWith(suffix,StringComparison.Ordinal)||whole.Length<=suffix.Length+24)continue;
            // Verify the entire first block too. A damaged font map may lose a
            // math glyph, but the surrounding words must still agree in order.
            string prefix=whole.Substring(0,whole.Length-suffix.Length);
            // A letter subscript is often extracted on the baseline by PDF fonts.
            if(prefix!=ProseKey(b.Raw)&&Regex.Replace(prefix,@"(?<=[A-Z])_(?=[A-Za-z])","")!=ProseKey(b.Raw)){
                if(!b.Raw.Contains("�"))continue;
                Func<string,string> words=s=>string.Join(" ",Regex.Matches(PaperSheet.InlineSymbols(s),@"[a-zA-Z]{3,}").Cast<Match>().Select(m=>m.Value));
                string lead=words(b.Raw);
                if(lead.Length<30||words(other.Raw)!=lead+" "+words(next.Raw))continue;
            }
            // Keep the original MinerU spelling and intact math in the prefix.
            // Only cut at a token boundary whose entire tail matches the next box.
            var tokens=Regex.Matches(other.Raw,@"\S+");int low=1,high=tokens.Count-1;
            while(low<=high){
                int mid=(low+high)/2,start=tokens[mid].Index;
                string tail=ProseKey(other.Raw.Substring(start));
                if(tail==suffix){
                    string head=other.Raw.Substring(0,start).TrimEnd();
                    if(ProseKey(head)==prefix){other.Raw=head;page.Restored++;}
                    break;
                }
                if(tail.Length>suffix.Length)low=mid+1;else high=mid-1;
            }
        }
    }
    // Apply after cache lookup as well as after import. Never modify the cached extraction.
    // Restore native prose only in empty regions; do not paint over tables, code or displays.
    internal static PaperPage Complete(PaperPage local,PaperPage parsed,PaperPage following=null){
        if(!parsed.Miner||local.Ocr||local.Blocks.Count==0)return parsed;
        var page=parsed.Clone();var blocks=page.Blocks;
        var native=local.Blocks.Where(b=>!b.Keep&&!b.Exclude&&!b.Raw.Contains("�")&&b.Raw.Length>=3&&
            (b.Kind=="正文"||b.Kind=="标题"||b.Kind=="图注"||b.Kind=="脚注"||b.Kind=="列表"||b.Kind=="机构")).ToList();
        // MinerU may return an entire bibliography column as one list. Restore
        // per-entry geometry only when every character agrees with the local text.
        foreach(var group in blocks.Where(b=>!b.Exclude&&!b.Keep&&(b.Kind=="参考文献"||PaperReference.StartsEntry(b.Raw))&&
            (Regex.Matches(b.Raw,@"\[\d+\]").Count>1||PaperReference.AuthorYear.Matches(b.Raw).Count>1)).ToArray()){
            var rows=native.Where(b=>Intersection(b,group)>.6*b.Width*b.Height).ToList();
            if(rows.Count(b=>PaperReference.StartsEntry(b.Raw))<2||
                KeyText(PaperReference.ComposeAccents(string.Concat(rows.Select(b=>b.Raw))))!=KeyText(PaperReference.ComposeAccents(group.Raw))||
                rows.Any(b=>blocks.Any(o=>o!=group&&Intersection(b,o)>.1*b.Width*b.Height)))continue;
            int at=blocks.IndexOf(group);blocks.RemoveAt(at);
            foreach(var row in rows){
                var entry=row.Copy();if(group.Kind=="参考文献")entry.Kind=group.Kind;
                blocks.Insert(at++,entry);
            }
            page.Restored+=rows.Count;
        }
        TrimSpill(page,local,following);
        var adjacent=native.Concat(following==null||following.Ocr?Enumerable.Empty<PaperBlock>():following.Blocks.Where(b=>!b.Keep&&!b.Exclude)).ToList();
        // Use local geometry when both parsers agree. This also puts an overlong OCR
        // paragraph spanning two columns back inside its own column before Plan joins it.
        foreach(var b in native){
            var hits=blocks.Where(o=>Intersection(b,o)>.12*Math.Min(b.Width*b.Height,o.Width*o.Height)).ToArray();
            if(hits.Length!=1||hits[0].Keep||hits[0].Exclude)continue;
            var other=hits[0];if(native.Any(x=>x!=b&&Intersection(x,other)>.2*x.Width*x.Height))continue;
            string key=KeyText(b.Raw),remote=KeyText(other.Raw);
            bool clipped=key.Length>=40&&remote.Length>=24&&key.StartsWith(remote,StringComparison.Ordinal)&&
                Intersection(b,other)>.65*other.Width*other.Height;
            if(!clipped&&Intersection(b,other)<.62*b.Width*b.Height)continue;
            bool joined=false;
            if(key.Length>=24&&remote.Length>key.Length+12&&remote.StartsWith(key,StringComparison.Ordinal)){
                // Only remove spillover after proving the full suffix exists in the next
                // native block. Otherwise a shortened local text layer would lose words.
                var next=adjacent.SkipWhile(x=>x!=b).Skip(1).FirstOrDefault(x=>x.Kind==b.Kind);
                joined=next!=null&&KeyText(next.Raw)==remote.Substring(key.Length);
            }
            bool math=other.Raw.Contains("\\")&&KeyText(PlainMath(other.Raw))==KeyText(PlainMath(b.Raw));
            if(key!=remote&&!clipped&&!joined&&!math)continue;
            if(blocks.Any(o=>o!=other&&Math.Min(b.B,o.B)-Math.Max(b.Y,o.Y)>1.25&&Math.Min(b.R,o.R)-Math.Max(b.X,o.X)>1))continue;
            if(key!=remote)page.Restored++;
            var replacement=b.Copy();
            if(other.Kind=="参考文献")replacement.Kind=other.Kind;
            blocks[blocks.IndexOf(other)]=replacement;
        }
        // Follow the nearest same-column neighbour without re-sorting MinerU's reading order.
        var known=blocks.Where(o=>o.Raw.Length>24).Select(o=>KeyText(o.Raw)).ToList();
        foreach(var b in native){
            if(blocks.Any(o=>Math.Min(b.B,o.B)-Math.Max(b.Y,o.Y)>1.25&&Math.Min(b.R,o.R)-Math.Max(b.X,o.X)>1))continue;
            var key=KeyText(b.Raw);if(key.Length<3||key.Length>24&&known.Any(o=>o.Contains(key)))continue;
            var next=blocks.Where(o=>o.Column==b.Column&&o.Y>=b.B-1).OrderBy(o=>o.Y).FirstOrDefault();
            var prev=blocks.Where(o=>o.Column==b.Column&&o.B<=b.Y+1).OrderByDescending(o=>o.B).FirstOrDefault();
            int pos=next!=null?blocks.IndexOf(next):prev!=null?blocks.IndexOf(prev)+1:
                blocks.FindIndex(o=>o.Y>=b.B&&(b.Column<0||o.Column<0)||o.Column>b.Column&&b.Column>=0);
            blocks.Insert(pos<0?blocks.Count:pos,b.Copy());page.Restored++;
        }
        return page;
    }
    static List<PaperPage> MapPages(object root,List<PaperPage> input,CancellationToken ct){
        var map=root as Map;var pages=Arr(map,"pdf_info");bool legacy=pages.Length!=0;
        if(Str(map,"schema")=="docvortex.model")throw new IOException("请选择处理后的版面 JSON，而不是模型推理结果。");
        var geometry=Get(Get(map,"extensions") as Map,"docvortex_layout") as Map;
        var sizes=new Dictionary<int,object[]>();
        foreach(var g in Arr(geometry,"pages").OfType<Map>())sizes[Int(g,"page_idx")]=new object[]{Get(g,"width_pt"),Get(g,"height_pt")};
        if(!legacy)pages=Arr(map,"pages");
        var flat=root as object[];var byPage=new Dictionary<int,Map>();
        if(flat!=null){
            if(flat.Length>0&&flat[0] is object[]){for(int i=0;i<flat.Length;i++)byPage[i]=new Map{{"blocks",flat[i]}};}
            else foreach(var group in flat.OfType<Map>().GroupBy(m=>Int(m,"page_idx")))byPage[group.Key]=new Map{{"blocks",group.ToArray()}};
        }else foreach(var row in pages.OfType<Map>()){
            int idx=Int(row,"page_idx");if(idx<0&&legacy)idx=byPage.Count;
            if(byPage.ContainsKey(idx))throw new IOException("重复的页码。");byPage[idx]=row;
        }
        if(byPage.Count!=input.Count||byPage.Keys.Any(i=>i<0||i>=input.Count))throw new IOException("解析结果页数或页码不符，请选择与原 PDF 对应的完整结果。");
        var result=new List<PaperPage>();
        for(int i=0;i<input.Count;i++){
            ct.ThrowIfCancellationRequested();var p=input[i].Clone();var row=byPage[i];var size=Arr(row,"page_size");
            double w=1000,h=1000;
            if(size.Length==0&&sizes.ContainsKey(i)){
                var points=sizes[i];double pw=Num(points[0]),ph=Num(points[1]);
                if(pw<=0||ph<=0||Math.Abs(pw/ph*p.Height/p.Width-1)>.06)throw new IOException("解析页面比例与原文不符。");
            }
            if(size.Length==2){w=Num(size[0]);h=Num(size[1]);if(w<=0||h<=0||Math.Abs(w/h*p.Height/p.Width-1)>.06)throw new IOException("解析页面比例与原文不符。");}
            var all=Arr(row,"para_blocks");if(all.Length==0)all=Arr(row,"blocks");if(all.Length==0)all=Arr(row,"preproc_blocks");
            var blocks=new List<PaperBlock>();foreach(var block in all.OfType<Map>())Block(block,p,w,h,blocks);
            if(blocks.Count>0&&blocks.All(b=>b.R<=1&&b.B<=1))throw new IOException("无法确定解析结果坐标单位。");
            // Don't silently replace an entire page of local text with just an image or a title.
            int local=p.Blocks.Where(b=>!b.Keep&&!b.Exclude).Sum(b=>b.Raw.Length);
            if(blocks.Count>0&&(local<100||blocks.Where(b=>!b.Keep).Sum(b=>b.Raw.Length)>=local*.25)){
                foreach(var b in blocks.Where(b=>!b.Keep)){
                    // Ignore obvious running headers and protect original authors, even if tagged as text.
                    var matched=p.Blocks.FirstOrDefault(o=>(o.Kind=="署名"||o.Kind=="页眉页脚")&&
                        Math.Max(0,Math.Min(o.R,b.R)-Math.Max(o.X,b.X))*Math.Max(0,Math.Min(o.B,b.B)-Math.Max(o.Y,b.Y))>b.Width*b.Height*.55);
                    if(matched!=null){b.Kind=matched.Kind;b.Keep=true;b.Exclude=matched.Exclude;}
                }
                p.Blocks=blocks;p.Miner=true;p.Uncertain=true;
            }
            result.Add(p);
        }
        if(!result.Any(p=>p.Miner))throw new IOException("没有可用的文字坐标。仅有 Markdown 时，请将 .md 作为独立文件翻译。");
        return result;
    }
    internal static List<PaperPage> Read(byte[] file,List<PaperPage> pages,CancellationToken ct){
        var js=new JavaScriptSerializer{MaxJsonLength=MaxJson,RecursionLimit=64};
        Func<byte[],List<PaperPage>> parse=data=>{
            ct.ThrowIfCancellationRequested();if(data.Length>MaxJson)throw new IOException("解析 JSON 过大。");
            return MapPages(js.DeserializeObject(new UTF8Encoding(false,true).GetString(data).TrimStart('\ufeff')),pages,ct);
        };
        if(file.Length<2||file[0]!=80||file[1]!=75)return parse(file);
        // Only read a known structural member in memory. Never extract paths or open linked assets.
        using(var zip=new ZipArchive(new MemoryStream(file),ZipArchiveMode.Read)){
            string[] priority={"middle_json.json","middle.json","layout.json","structured_content.json","content_list.json","content_list_v2.json"};
            IOException failure=null;
            foreach(var name in priority){
                var matches=zip.Entries.Where(e=>e.Name.Equals(name,StringComparison.OrdinalIgnoreCase)||e.Name.EndsWith("_"+name,StringComparison.OrdinalIgnoreCase)).ToList();
                if(matches.Count>1)throw new IOException("压缩包包含多份解析结果，请单独导入对应的 JSON。");
                if(matches.Count==0)continue;var entry=matches[0];if(entry.Length>MaxJson)continue;
                using(var stream=entry.Open())using(var memory=new MemoryStream()){
                    var buf=new byte[65536];int n;while((n=stream.Read(buf,0,buf.Length))>0){ct.ThrowIfCancellationRequested();if(memory.Length+n>MaxJson)throw new IOException("解析结果过大。");memory.Write(buf,0,n);}
                    try{return parse(memory.ToArray());}catch(IOException ex){failure=ex;}catch(ArgumentException){failure=new IOException("JSON 解析失败。");}
                }
            }
            throw failure??new IOException("未找到带坐标的 MinerU JSON。只有 Markdown 时，请直接翻译 .md 文件。");
        }
    }
}
}
