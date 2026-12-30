using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
namespace Yichuang {
// Keep WinRT rendering out of WPF's graphics lifetime. No page files or model settings on disk.
internal static class PaperReader {
    internal static void Worker(){
        using(var input=new BinaryReader(Console.OpenStandardInput()))using(var output=new BinaryWriter(new BufferedStream(Console.OpenStandardOutput(),65536))){
            try{
                string path=input.ReadString();Vision.Language=input.ReadString();if(Vision.Language=="")Vision.Language=null;
                var opt=new PaperSettings{Scan=input.ReadBoolean()};
                PaperPage.Extract(path,opt,(s)=>{output.Write(1);output.Write(s);output.Flush();},p=>{
                    output.Write(2);output.Write(p.Number);output.Write(p.Height);output.Write(p.Ocr);
                    output.Write(p.Image.Length);output.Write(p.Image);output.Write(p.Glyphs.Count);
                    foreach(var c in p.Glyphs){output.Write(c.X);output.Write(c.R);output.Write(c.Base);output.Write(c.Size);output.Write(c.Text);}output.Flush();
                }).GetAwaiter().GetResult();output.Write(0);output.Flush();
            }catch(Exception e){try{output.Write(-1);output.Write(e.Message);output.Flush();}catch(IOException){}}
        }
    }
    static void Stop(Process p){try{if(!p.HasExited)p.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}}
    internal static Task<List<PaperPage>> Load(string path,PaperSettings opt,Action<string> progress,CancellationToken ct,bool editable){
        var language=Vision.Language??"";
        return Task.Run(()=>{
            var pages=new List<PaperPage>();
            var start=new ProcessStartInfo(typeof(PaperReader).Assembly.Location,"--read-pdf"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,WindowStyle=ProcessWindowStyle.Hidden};
            using(var proc=Process.Start(start))using(ct.Register(()=>Stop(proc))){
                try{
                    using(var writer=new BinaryWriter(proc.StandardInput.BaseStream)){writer.Write(Path.GetFullPath(path));writer.Write(language);writer.Write(opt.Scan);writer.Flush();}
                    using(var r=new BinaryReader(new BufferedStream(proc.StandardOutput.BaseStream,65536))){
                        while(true){
                            ct.ThrowIfCancellationRequested();int message=r.ReadInt32();if(message==0)break;
                            if(message==1){progress(r.ReadString());continue;}
                            if(message==-1)throw new IOException(r.ReadString());
                            if(message!=2)throw new InvalidDataException("PDF 页面数据不完整。");
                            var p=new PaperPage{Number=r.ReadInt32(),Height=r.ReadDouble(),Ocr=r.ReadBoolean()};
                            int bytes=r.ReadInt32();p.Image=r.ReadBytes(bytes);if(p.Image.Length!=bytes)throw new EndOfStreamException();
                            int count=r.ReadInt32();for(int i=0;i<count;i++)p.Glyphs.Add(new PaperPage.Glyph{X=r.ReadDouble(),R=r.ReadDouble(),Base=r.ReadDouble(),Size=r.ReadDouble(),Text=r.ReadString()});
                            p.Analyze(opt.Columns);if(!editable)p.Glyphs=new List<PaperPage.Glyph>();pages.Add(p);
                        }
                    }
                    if(!proc.WaitForExit(3000))Stop(proc);
                }catch(EndOfStreamException){ct.ThrowIfCancellationRequested();throw new IOException("PDF 解析中断，可尝试强制 OCR 或分段导入。");}
                finally{Stop(proc);}
            }
            ct.ThrowIfCancellationRequested();return pages;
        },ct);
    }
}
}
