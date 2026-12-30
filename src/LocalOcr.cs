using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Yichuang {
// Shared native runtime, independent model lifetimes and locks for OCR and TTS.
internal static class LocalOnnx {
    static readonly object Gate=new object();
    static IntPtr runtime;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr LoadLibraryEx(string path,IntPtr file,int flags);
    internal static void Load(){
        lock(Gate){
            if(runtime!=IntPtr.Zero)return;
            var dll=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ocr","onnxruntime.dll");
            if(!File.Exists(dll))throw new IOException("缺少本地推理组件，请解压完整便携包或重新安装译窗。请勿单独移动 EXE。");
            runtime=LoadLibraryEx(dll,IntPtr.Zero,0x100|0x800);
            if(runtime==IntPtr.Zero)throw new IOException("本地推理组件无法加载，请检查 x64 版 Visual C++ 运行库。错误码："+Marshal.GetLastWin32Error());
        }
    }
}
// One serialized CPU pipeline for screenshots/subtitles. PDF extraction runs in its own process.
internal static class LocalOcr {
    static readonly string Folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ocr");
    static readonly string[] Files={"PP-OCRv6_det_small.onnx","PP-OCRv6_rec_small.onnx","korean_PP-OCRv5_rec_mobile.onnx","eslav_PP-OCRv5_rec_mobile.onnx"};
    static readonly object Gate=new object();
    static readonly Model[] Models=new Model[Files.Length];
    static readonly Timer Cleanup=new Timer(_=>Release(false),null,Timeout.Infinite,Timeout.Infinite);
    static readonly System.Diagnostics.Stopwatch Idle=System.Diagnostics.Stopwatch.StartNew();
    const int IdleMs=300000;
    static void EnsureRuntime(){
        if(Files.Any(name=>!File.Exists(Path.Combine(Folder,name))))throw new IOException("内置 OCR 组件不完整，请解压完整便携包或重新安装译窗。请勿单独移动 EXE。");
        LocalOnnx.Load();
    }
    // The timer and inference share the same gate: an old timeout must never
    // release a session while a new capture is using it.
    internal static void Release(bool force){
        lock(Gate){
            if(!force&&Idle.ElapsedMilliseconds<IdleMs){Cleanup.Change(Math.Max(1,IdleMs-(int)Idle.ElapsedMilliseconds),Timeout.Infinite);return;}
            for(int i=0;i<Models.Length;i++)if(Models[i]!=null){Models[i].Session.Dispose();Models[i]=null;}
            recent=1;
        }
    }
    static int recent=1;
    sealed class Model {
        internal readonly InferenceSession Session;
        internal readonly string[] Keys;
        internal Model(int index){
            OrtEnv.Instance().DisableTelemetryEvents();
            using(var options=new SessionOptions{IntraOpNumThreads=Math.Max(1,Math.Min(4,Environment.ProcessorCount/2)),InterOpNumThreads=1,EnableCpuMemArena=false,EnableMemoryPattern=false}){
                options.AddSessionConfigEntry("session.intra_op.allow_spinning","0");
                Session=new InferenceSession(Path.Combine(Folder,Files[index]),options);
            }
            try{
                if(index!=0){
                    string chars=Session.ModelMetadata.CustomMetadataMap["character"].TrimEnd('\r','\n');
                    Keys=new[]{""}.Concat(chars.Split('\n')).Concat(new[]{" "}).ToArray();
                }
            }catch{Session.Dispose();throw;}
        }
        internal float[] Run(float[] data,int width,int height){
            var input=new DenseTensor<float>(data,new[]{1,3,height,width});
            using(var outputs=Session.Run(new[]{NamedOnnxValue.CreateFromTensor("x",input)})){
                var tensor=(DenseTensor<float>)outputs.First().AsTensor<float>();
                return tensor.Buffer.ToArray();
            }
        }
    }
    static Model Load(int id){return Models[id]??(Models[id]=new Model(id));}
    // Resize into BGR planes, normalize to [-1,1], keep zero padding outside content.
    static float[] Input(Bitmap src,Rectangle crop,int w,int h,int width,int height,int x0,int y0){
        int area=width*height;var data=new float[area*3];
        using(var image=new Bitmap(w,h,PixelFormat.Format24bppRgb)){
            using(var g=Graphics.FromImage(image))using(var attr=new ImageAttributes()){
                attr.SetWrapMode(WrapMode.TileFlipXY);g.Clear(Color.White);
                g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.PixelOffsetMode=PixelOffsetMode.Half;
                g.DrawImage(src,new Rectangle(0,0,w,h),crop.X,crop.Y,crop.Width,crop.Height,GraphicsUnit.Pixel,attr);
            }
            var bits=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
            try{
                var row=new byte[w*3];
                for(int y=0;y<h;y++){
                    Marshal.Copy(IntPtr.Add(bits.Scan0,y*bits.Stride),row,0,row.Length);
                    for(int x=0,i=(y+y0)*width+x0;x<w;x++,i++){
                        data[i]=row[3*x]/127.5f-1;data[i+area]=row[3*x+1]/127.5f-1;data[i+2*area]=row[3*x+2]/127.5f-1;
                    }
                }
            }finally{image.UnlockBits(bits);}
        }
        return data;
    }
    internal sealed class Line {
        internal Rectangle Box;
        internal string Text;
        internal double Score;
        internal int ModelId;
    }
    static Line Decode(float[] input,int width,int id,Rectangle box){
        var m=Load(id);var output=m.Run(input,width,48);int count=m.Keys.Length;
        if(output.Length%count!=0)throw new InvalidDataException("OCR 字典与识别模型不匹配。");
        var text=new StringBuilder();int prev=-1,n=0;double score=0;
        for(int step=0;step<output.Length;step+=count){
            int k=0;float best=output[step];
            for(int i=1;i<count;i++)if(output[step+i]>best){best=output[step+i];k=i;}
            if(k!=0&&k!=prev){text.Append(m.Keys[k]);n++;score+=best;}
            prev=k;
        }
        return new Line{Box=box,Text=text.ToString().Trim(),Score=score/Math.Max(n,1),ModelId=id};
    }
    // DB predicts a shrunken foreground map. Recover horizontal line boxes in
    // source coordinates; use the same geometry for scanned PDF pages.
    static List<Rectangle> Detect(Bitmap image,bool page,CancellationToken token){
        var bounds=new Rectangle(0,0,image.Width,image.Height);
        double scale=Math.Min(page?1.0:Math.Min(2.5,Math.Max(1,160.0/image.Height)),(page?2048.0:1536.0)/Math.Max(image.Width,image.Height));
        int w=Math.Max(1,(int)Math.Round(image.Width*scale)),h=Math.Max(1,(int)Math.Round(image.Height*scale));
        int width=(w+63)/32*32,height=(h+63)/32*32,left=(width-w)/2,top=(height-h)/2;
        var heat=Load(0).Run(Input(image,bounds,w,h,width,height,left,top),width,height);
        if(heat.Length!=width*height)throw new InvalidDataException("文字检测模型输出尺寸异常。");
        var boxes=new List<Rectangle>();var queue=new int[heat.Length];
        for(int start=0;start<heat.Length;start++){
            if(heat[start]<.30f)continue;
            token.ThrowIfCancellationRequested();
            int x0=width,x1=0,y0=height,y1=0,end=1;double sum=heat[start];queue[0]=start;heat[start]=0;
            for(int p=0;p<end;p++){
                int pos=queue[p],x=pos%width,y=pos/width;
                x0=Math.Min(x,x0);x1=Math.Max(x,x1);y0=Math.Min(y,y0);y1=Math.Max(y,y1);
                for(int j=Math.Max(0,y-1);j<=Math.Min(height-1,y+1);j++)
                    for(int k=Math.Max(0,x-1);k<=Math.Min(width-1,x+1);k++){
                        int at=j*width+k;if(heat[at]<.30f)continue;
                        sum+=heat[at];heat[at]=0;queue[end++]=at;
                    }
            }
            if(end<12||sum/end<.5||y1-y0<2||x1-x0<2)continue;
            double pad=.78*(x1-x0+1)*(y1-y0+1)/(x1-x0+y1-y0+2);
            var box=Rectangle.Intersect(bounds,Rectangle.FromLTRB((int)Math.Floor((x0-left-pad)/scale),(int)Math.Floor((y0-top-pad)/scale),
                (int)Math.Ceiling((x1+1-left+pad)/scale),(int)Math.Ceiling((y1+1-top+pad)/scale)));
            if(box.Width<4||box.Height<4)continue;
            boxes.Add(box);
            if(boxes.Count>1000)throw new IOException("文字区域过多，请缩小识别范围。");
        }
        var sorted=boxes.OrderBy(b=>b.Top+b.Height/2).ToList();
        var ordered=new List<Rectangle>();
        for(int i=0;i<sorted.Count;){
            var first=sorted[i];int j=i+1;
            while(j<sorted.Count&&sorted[j].Top+sorted[j].Height*.5-first.Top-first.Height*.5<Math.Min(first.Height,sorted[j].Height)*.45)j++;
            ordered.AddRange(sorted.GetRange(i,j-i).OrderBy(b=>b.Left));i=j;
        }
        return ordered;
    }
    static readonly Regex Korean=new Regex(@"[\uac00-\ud7a3\u1100-\u11ff\u3130-\u318f]");
    static readonly Regex Cyrillic=new Regex(@"[\u0400-\u052f]");
    static readonly Regex Phonetic=new Regex(@"^[\u3041-\u3096\u30a1-\u30feー]+$");
    static bool Plausible(Line line){
        if(line.Text.Length==0||!line.Text.Any(char.IsLetterOrDigit))return false;
        double units=0;
        foreach(char c in line.Text)units+=c>=0x3000?1:.55;
        return units*line.Box.Height*3.3>=line.Box.Width;
    }
    static bool NativeScript(Line line){return (line.ModelId==2?Korean:Cyrillic).IsMatch(line.Text);}
    static Line Recognize(Bitmap image,Rectangle box,int manual){
        int w=Math.Min(1536,(int)Math.Ceiling(48.0*box.Width/box.Height)),width=Math.Max(320,(w+7)/8*8);
        var input=Input(image,box,w,48,width,48,0,0);
        if(manual>0)return Decode(input,width,manual,box);
        // Reuse a strong Hangul/Cyrillic match across adjacent lines, never
        // accept Latin-only lookalikes from a specialist as a language signal.
        Line prior=recent==1?null:Decode(input,width,recent,box);
        if(prior!=null&&NativeScript(prior)&&Plausible(prior)&&prior.Score>=.92)return prior;
        var best=Decode(input,width,1,box);
        if(Plausible(best)&&best.Score>=.91){recent=1;return best;}
        for(int id=2;id<=3;id++){
            var line=id==recent?prior:Decode(input,width,id,box);
            if(!NativeScript(line)||line.Score<.55||!Plausible(line))continue;
            if(!Plausible(best)||line.Score>best.Score)best=line;
            if(best==line&&line.Score>.94)break;
        }
        if(best.Score>.86)recent=best.ModelId;
        return best;
    }
    static bool MixedAlphabet(Line line){
        return line.ModelId==3&&Regex.IsMatch(line.Text,@"[а-яА-ЯёЁ][a-zA-Z]|[a-zA-Z][а-яА-ЯёЁ]");
    }
    static Line RecheckAlphabet(Bitmap image,Line line){
        // Some Cyrillic shapes are ambiguous in a loosely padded crop. Retry
        // with different line heights, never rewrite letters with a lookup table.
        if(!MixedAlphabet(line))return line;
        var box=line.Box;
        foreach(double ratio in new[]{-.13,.18}){
            var crop=Rectangle.Intersect(new Rectangle(0,0,image.Width,image.Height),Rectangle.Inflate(box,0,(int)Math.Round(ratio*box.Height)));
            var candidate=Recognize(image,crop,3);
            if(!MixedAlphabet(candidate)&&NativeScript(candidate)&&candidate.Score>line.Score&&candidate.Text.Length>=line.Text.Length*.85){
                candidate.Box=box;return candidate;
            }
        }
        return line;
    }
    static bool Ruby(Line small,List<Line> lines){
        if(!Phonetic.IsMatch(small.Text)||small.Text.Length>12)return false;
        return lines.Any(main=>small.Box.Height<main.Box.Height*.78&&small.Box.Left>=main.Box.Left-3&&small.Box.Right<=main.Box.Right+3&&
            small.Box.Bottom>=main.Box.Top-main.Box.Height*.25&&small.Box.Bottom<=main.Box.Top+main.Box.Height*.35&&
            Regex.IsMatch(main.Text,@"[\u3400-\u9fff]")&&Regex.IsMatch(main.Text,@"[\u3040-\u30ff]"));
    }
    internal sealed class Result {
        internal List<Line> Lines=new List<Line>();
        internal bool Uncertain;
        internal string Text {get{return string.Join("\n",Lines.Select(l=>l.Text));}}
    }
    static Result ReadCore(byte[] bytes,int manual,bool page,CancellationToken token,bool draftLine=false){
        using(var stream=new MemoryStream(bytes))using(var image=new Bitmap(stream)){
            var result=new Result();
            // The composer already isolated one line. Decode it as a unit so
            // short words and mixed-script runs aren't split by detection.
            if(draftLine&&image.Width<=image.Height*28){
                var whole=Recognize(image,new Rectangle(0,0,image.Width,image.Height),manual);
                if(whole.Score>=.90&&Plausible(whole)&&!MixedAlphabet(whole)){
                    result.Lines.Add(whole);return result;
                }
                token.ThrowIfCancellationRequested();
            }
            var boxes=Detect(image,page,token);
            if(!page&&boxes.Count==0&&image.Height<=120&&image.Width<=2000)
                boxes.Add(new Rectangle(0,0,image.Width,image.Height));
            foreach(var box in boxes){
                token.ThrowIfCancellationRequested();
                var line=RecheckAlphabet(image,Recognize(image,box,manual));
                if(line.Score<.50||!line.Text.Any(char.IsLetterOrDigit))continue;
                result.Lines.Add(line);
            }
            var lines=result.Lines;
            result.Lines=lines.Where(l=>!Ruby(l,lines)).ToList();
            result.Uncertain=result.Lines.Any(l=>l.Score<.72||MixedAlphabet(l));
            return result;
        }
    }
    internal static Task<Result> Read(byte[] bytes,string language,bool page,bool retry,CancellationToken token,bool subtitles=false,bool draftLine=false){
        int manual=Math.Max(0,Array.IndexOf(Vision.Languages,language));
        return Task.Run(()=>{
            lock(Gate){
                token.ThrowIfCancellationRequested();EnsureRuntime();
                try{
                    var result=ReadCore(bytes,manual,page,token,draftLine);
                    if(retry&&(result.Lines.Count==0||result.Uncertain)){
                        token.ThrowIfCancellationRequested();var improved=Vision.EnhanceScreenshot(bytes,subtitles);
                        if(improved!=null){
                            var second=ReadCore(improved,manual,false,token);
                            if(second.Lines.Count>0&&(result.Lines.Count==0||!second.Uncertain&&second.Text.Length>=result.Text.Length*.85))result=second;
                        }
                    }
                    return result;
                }catch(OnnxRuntimeException ex){throw new IOException("内置 OCR 推理失败，请检查模型文件或缩小截图范围。",ex);}
                finally{Idle.Restart();Cleanup.Change(IdleMs,Timeout.Infinite);}
            }
        },token);
    }
#if TESTING
    internal static int Loaded { get{lock(Gate)return Models.Count(model=>model!=null);} }
    internal static void Probe(string[] args){
        using(var log=new StreamWriter("ocr-probe.txt"))foreach(var file in args.Skip(1)){
            var sw=System.Diagnostics.Stopwatch.StartNew();
            var result=Read(File.ReadAllBytes(file),"auto",false,true,CancellationToken.None).GetAwaiter().GetResult();
            log.WriteLine("{0} {1}ms {2}",Path.GetFileName(file),sw.ElapsedMilliseconds,string.Join(" / ",result.Lines.Select(l=>l.ModelId+":"+l.Score.ToString("F2")+" "+l.Text+" "+l.Box)));log.Flush();
        }
    }
#endif
}
}
