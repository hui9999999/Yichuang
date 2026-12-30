using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using System.Security.Cryptography;
using Windows.Foundation;

namespace Yichuang {
public static class Vision {
    public static async Task<T> Wait<T>(IAsyncOperation<T> op){
        while(op.Status==AsyncStatus.Started)await Task.Delay(12);
        return op.GetResults();
    }
    public static async Task Wait(IAsyncAction op){
        while(op.Status==AsyncStatus.Started)await Task.Delay(12);
        op.GetResults();
    }
    // Stable identifiers are intentionally different from Windows language tags.
    public static readonly string[] Languages={"auto","universal","korean","eslav"};
    public static string Language="auto";
    const string Cjk=@"\u3040-\u30ff\u3400-\u9fff\uff66-\uff9f";
    public static async Task<string> Image(byte[] png,bool screenshot=false){
        var result=await LocalOcr.Read(png,Language,false,screenshot,CancellationToken.None);
        return result.Text;
    }
    internal static byte[] EnhanceScreenshot(byte[] png,bool subtitles=false){
        using(var input=new MemoryStream(png))using(var image=new System.Drawing.Bitmap(input)){
            if((long)image.Width*image.Height>3500000)return null;
            int step=Math.Max(1,(int)Math.Sqrt(image.Width*image.Height/16000.0));
            int low=255,high=0,count=0;long sum=0;
            for(int y=0;y<image.Height;y+=step)for(int x=0;x<image.Width;x+=step){
                var pixel=image.GetPixel(x,y);int level=(pixel.R*30+pixel.G*59+pixel.B*11)/100;
                low=Math.Min(low,level);high=Math.Max(high,level);sum+=level;count++;
            }
            if(high-low<8)return null;
            bool dark=sum/(double)count<(high+low)*.5;
            // Suppress midtone video texture behind bright subtitle strokes.
            if(subtitles&&high>200&&sum/(double)count<160){low=Math.Max(low,Math.Min(170,high-42));dark=true;}
            float scale=(dark?-255f:255f)/(high-low),offset=-(dark?high:low)*scale/255f;
            var matrix=new System.Drawing.Imaging.ColorMatrix(new[]{
                new[]{.30f*scale,.30f*scale,.30f*scale,0,0},new[]{.59f*scale,.59f*scale,.59f*scale,0,0},
                new[]{.11f*scale,.11f*scale,.11f*scale,0,0},new[]{0f,0,0,1,0},new[]{offset,offset,offset,0,1}});
            int zoom=image.Width<=1800&&image.Height<=900?2:1;
            using(var result=new System.Drawing.Bitmap(image.Width*zoom,image.Height*zoom))
            using(var g=System.Drawing.Graphics.FromImage(result))using(var attr=new System.Drawing.Imaging.ImageAttributes())
            using(var output=new MemoryStream()){
                attr.SetColorMatrix(matrix);attr.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
                g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(image,new System.Drawing.Rectangle(0,0,result.Width,result.Height),0,0,image.Width,image.Height,System.Drawing.GraphicsUnit.Pixel,attr);
                result.Save(output,System.Drawing.Imaging.ImageFormat.Png);return output.ToArray();
            }
        }
    }
    public static string JoinLines(string input){
        var joined=Regex.Replace(input.Trim().Replace("\r\n","\n"),@"([A-Za-z]+-)\n[ \t]*(?=([a-z]+))",m=>{
            var rest=m.Groups[2].Value;
            var word=PaperPage.JoinText(m.Groups[1].Value,rest);
            return word.Substring(0,word.Length-rest.Length);
        });
        joined=Regex.Replace(joined,@"(?<=["+Cjk+@"])\n(?=["+Cjk+@"])","");
        return Regex.Replace(joined,@"(?<![。！？.!?\n])\n(?!\n)"," ");
    }
}
public partial class Documents {
    public static readonly string[] Extensions={".txt",".md",".srt",".ass",".vtt",".pdf",".docx",".epub"};
    readonly Engine engine;readonly string target;readonly CancellationToken token;readonly bool parallel;
    readonly Action<string> report;
    public Documents(Engine e,string lang,bool bilingual,Action<string> progress,CancellationToken ct){engine=e;target=lang;parallel=bilingual;report=progress;token=ct;}
    // Optional recovery journal: no source strings, per-user protected output, one record per completed segment.
    readonly Dictionary<string,string> recovered=new Dictionary<string,string>();
    string journal;
    internal string RecoveryDirectory=Path.Combine(Bridge.Folder,"Recovery");
    internal static string Digest(string input){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(input))).Replace("-","");}
    void OpenJournal(string path,string output){
        var folder=RecoveryDirectory;Directory.CreateDirectory(folder);
        var stat=new FileInfo(path);var model=Paper.Translator??engine.Active;
        journal=Path.Combine(folder,Digest(path+"|"+output+"|"+stat.Length+"|"+stat.LastWriteTimeUtc.Ticks+"|"+target+"|"+engine.Vocabulary.Revision+"|"+Paper.DocumentTerms+"|"+Paper.Terms+"|"+Paper.Subject+"|"+Vision.Language+"|"+model.Identity+"|"+engine.StyleOf(model)+"\0"+engine.CustomOf(model))+".resume");
        if(!File.Exists(journal))return;
        foreach(var line in File.ReadLines(journal)){
            var fields=line.Split(' ');if(fields.Length!=2)continue;
            try{recovered[fields[0]]=Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(fields[1]),Encoding.UTF8.GetBytes(fields[0]),DataProtectionScope.CurrentUser));}
            catch(FormatException){}catch(CryptographicException){}
        }
    }
    async Task<string> Segment(string text,bool paper=false){
        token.ThrowIfCancellationRequested();
        if(journal==null||string.IsNullOrWhiteSpace(text))return await engine.Translate(text,target,5,token,profile:Paper.Translator,scoped:true,style:paper&&Paper.Academic?"学术论文":null,paperTerms:paper?paperHints:null,paperContext:paper?paperContext:null,fileTerms:paper?null:Paper.DocumentTerms,domain:paper?PaperDomain:"");
        var key=Digest(paper?"paper-v4|"+Paper.Academic+"|"+paperHints+"|"+paperContext+"|"+text:text);string saved;if(recovered.TryGetValue(key,out saved))return saved;
        var translated=await engine.Translate(text,target,5,token,profile:Paper.Translator,scoped:true,style:paper&&Paper.Academic?"学术论文":null,paperTerms:paper?paperHints:null,paperContext:paper?paperContext:null,fileTerms:paper?null:Paper.DocumentTerms,domain:paper?PaperDomain:"");
        return SaveProgress(key,translated);
    }
    string SaveProgress(string key,string translated){
        if(journal==null)return translated;
        var record=ProtectedData.Protect(Encoding.UTF8.GetBytes(translated),Encoding.UTF8.GetBytes(key),DataProtectionScope.CurrentUser);
        File.AppendAllText(journal,key+" "+Convert.ToBase64String(record)+Environment.NewLine);
        recovered[key]=translated;return translated;
    }
    async Task<string> Translate(string s,bool rich=false){
        if(string.IsNullOrWhiteSpace(s))return s;
        if(!rich){
            try{return await Segment(s);}
            catch(Engine.QualityWarning){return s;}
            catch(Engine.IncompleteLocalTranslation){return s;}
        }
        var b=new StringBuilder();
        string[] split=Regex.Split(s,@"(<[^>]+>|\{[^}]+\}|\\[Nnh]|\]\([^)]*\)|\*\*|__|~~)");
        for(int j=0;j<split.Length;j++){
            if(j%2==1){b.Append(split[j]);continue;}
            try{b.Append(await Segment(split[j]));}
            catch(Engine.QualityWarning){b.Append(split[j]);}
            catch(Engine.IncompleteLocalTranslation){b.Append(split[j]);}
        }
        return b.ToString();
    }
    public async Task<string> Lines(string input,string ext){
        if(ext==".md")return await MarkdownDocument(input).ConfigureAwait(false);
        string[] lines=Regex.Split(input,"\r\n|\n|\r");bool cue=false;
        var output=new List<string>();string nl=input.Contains("\r\n")?"\r\n":"\n";
        for(int i=0;i<lines.Length;i++){
            token.ThrowIfCancellationRequested();string line=lines[i],body=line,start="";
            if(Fraction!=null)Fraction((double)i/lines.Length);
            report(string.Format("第 {0} / {1} 行",i+1,lines.Length));
            if(ext==".srt"||ext==".vtt"){
                if(line.Contains("-->")){cue=true;output.Add(line);continue;}
                if(string.IsNullOrWhiteSpace(line))cue=false;
                if(!cue){output.Add(line);continue;}
            }else if(ext==".ass"){
                var columns=line.Split(new[]{','},10);
                if(!line.StartsWith("Dialogue:")||columns.Length!=10){output.Add(line);continue;}
                body=columns[9];start=line.Substring(0,line.Length-body.Length);
            }
            if(ext==".txt"&&!parallel&&journal==null){
                while(i+1<lines.Length&&body.Length+nl.Length+lines[i+1].Length<=3400)body+=nl+lines[++i];
            }
            var translated=await Translate(body,ext!=".txt");
            if(parallel && translated!=body)translated=body+(ext==".ass"?"\\N":nl+start)+translated;
            output.Add(start+translated);
        }
        return string.Join(nl,output);
    }
    static string NormalizeHtmlEntities(string xml){
        return Regex.Replace(xml,@"<!\[CDATA\[[\s\S]*?\]\]>|&([A-Za-z][A-Za-z0-9]+);",m=>{
            if(!m.Groups[1].Success)return m.Value;
            string name=m.Groups[1].Value;
            if(name=="amp"||name=="lt"||name=="gt"||name=="quot"||name=="apos")return m.Value;
            string decoded=System.Net.WebUtility.HtmlDecode(m.Value);
            if(decoded==m.Value)return m.Value;
            var sb=new StringBuilder();
            for(int i=0;i<decoded.Length;i++){
                int code;
                if(char.IsHighSurrogate(decoded[i])&&i+1<decoded.Length&&char.IsLowSurrogate(decoded[i+1])){
                    code=char.ConvertToUtf32(decoded[i],decoded[i+1]);i++;
                }else code=decoded[i];
                if(code<0x20&&code!=9&&code!=10&&code!=13)continue;
                sb.Append("&#").Append(code).Append(';');
            }
            return sb.ToString();
        });
    }
    static bool IsPackageEntry(ZipArchiveEntry x,string ext){
        return ext==".docx"?Regex.IsMatch(x.FullName,@"^word/(?:document|header\d+|footer\d+|footnotes|endnotes)\.xml$"):Regex.IsMatch(x.Name,@"\.x?html?$",RegexOptions.IgnoreCase);
    }
    async Task Package(string path,string temp,string ext){
        using(var probe=ZipFile.OpenRead(path)){
            if(probe.Entries.Count>4000)throw new IOException("文档包含过多文件。");
            var probeEntries=probe.Entries.Where(x=>IsPackageEntry(x,ext)).ToArray();
            if(probeEntries.Length==0)throw new IOException("未找到文档正文。");
            long totalBytes=0;byte[] buf=new byte[65536];
            foreach(var entry in probeEntries){
                long entryBytes=0;
                using(var stream=entry.Open()){
                    int n;
                    while((n=stream.Read(buf,0,buf.Length))>0){
                        token.ThrowIfCancellationRequested();
                        entryBytes+=n;totalBytes+=n;
                        if(entryBytes>32000000||totalBytes>128000000)throw new IOException("文档内容过大，无法安全处理。");
                    }
                }
            }
        }
        File.Copy(path,temp);using(var zip=ZipFile.Open(temp,ZipArchiveMode.Update)){
            var entries=zip.Entries.Where(x=>IsPackageEntry(x,ext)).ToArray();
            if(entries.Length==0)throw new IOException("未找到文档正文。");
            int chapter=0;
            foreach(var entry in entries){
                ++chapter;
                token.ThrowIfCancellationRequested();
                XDocument doc;
                var xmlSettings=new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Ignore,CloseInput=true,MaxCharactersInDocument=32000000};
                if(ext==".epub"){
                    string rawXml;
                    using(var sr=new StreamReader(entry.Open(),Encoding.UTF8,true))rawXml=sr.ReadToEnd();
                    using(var reader=XmlReader.Create(new StringReader(NormalizeHtmlEntities(rawXml)),xmlSettings))doc=XDocument.Load(reader,LoadOptions.PreserveWhitespace);
                }else{
                    using(var reader=XmlReader.Create(entry.Open(),xmlSettings))doc=XDocument.Load(reader,LoadOptions.PreserveWhitespace);
                }
                var groups=RichParagraphs.Read(doc,ext==".docx");
                for(int i=0;i<groups.Count;i++){
                    if(Fraction!=null)Fraction((chapter-1+(double)i/groups.Count)/entries.Length);
                    token.ThrowIfCancellationRequested();report(entry.Name+"   "+(i+1)+" / "+groups.Count);
                    try{await RichParagraphs.Apply(groups[i],parallel,s=>Segment(s),token);}
                    catch(Engine.QualityWarning){}
                    catch(Engine.IncompleteLocalTranslation){}
                }
                using(var stream=entry.Open()){stream.SetLength(0);doc.Save(stream,SaveOptions.DisableFormatting);}
            }
        }
    }
    internal string CleanupNotice;
    internal static string CleanupJournal(string file,Action<string> remove){
        if(file==null)return null;
        try{remove(file);return null;}
        catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        return "译文已保存，续译进度未清除。可稍后在文件翻译中清除进度。";
    }
    public async Task Run(string path,string output,bool resume=false){
        CleanupNotice=null;
        string ext=Path.GetExtension(path).ToLowerInvariant();
        if(!Extensions.Contains(ext))throw new IOException("不支持这种文件。");
        if(File.Exists(output))throw new IOException("目标文件已存在，请换一个文件名。");
        journal=null;recovered.Clear();if(resume)OpenJournal(path,output);
        string temp=output+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            if(ext==".epub"||ext==".docx")await Package(path,temp,ext);
            else if(ext==".pdf")await TranslatePaper(path,temp);
            else{
                string result=await Lines(File.ReadAllText(path,new UTF8Encoding(false,true)),ext);
                File.WriteAllText(temp,result,new UTF8Encoding(false));
            }
            token.ThrowIfCancellationRequested();File.Move(temp,output);
            // The atomic move is the commit point. Cleanup must never invalidate an export.
            CleanupNotice=CleanupJournal(journal,File.Delete);
        }finally{if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}
}

