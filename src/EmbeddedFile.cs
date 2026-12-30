using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
namespace Yichuang {
// Shared by Setup and the desktop. Only the published, pinned GGUF files are accepted.
internal sealed class EmbeddedFile {
    internal static readonly EmbeddedFile Q4=new EmbeddedFile("Q4_K_M",1348432160,"bae6e591103654ff43ef0de7d1492f6e6df1f955505f6bb2cc52e86fc399a942");
    internal static readonly EmbeddedFile Q8=new EmbeddedFile("Q8_0",1908528448,"03e246991a57d31fe01ac203331e032eabd327ffd0098e570411b811f6119af8");
    internal const string Source="https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF/resolve/02969629feae5b30a9c084179517a5de188f8862/";
    internal readonly string Name,Hash;
    internal readonly long Size;
    EmbeddedFile(string quant,long size,string hash){Name="Hy-MT3-1.8B-"+quant+".gguf";Size=size;Hash=hash;}
    internal string Title{get{return this==Q4?"混元翻译 · 轻量版":"混元翻译 · 高精度版";}}
    internal string Volume{get{return this==Q4?"1.35 GB":"1.91 GB";}}
    internal static string DefaultFolder{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Yichuang","Models");}}
    internal string Find(string folder){
        foreach(string dir in new[]{folder,DefaultFolder,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"models")}){
            if(string.IsNullOrEmpty(dir))continue;
            var f=new FileInfo(Path.Combine(dir,Name));if(f.Exists&&f.Length==Size)return f.FullName;
        }
        return null;
    }
    internal bool Verify(string file,CancellationToken ct){
        return ModelDownload.Verify(file,Size,Hash,ct);
    }
    internal void Commit(string temp,string target,CancellationToken ct){
        if(!Verify(temp,ct))throw new InvalidDataException("模型校验失败，请重新下载或导入对应版本的官方 GGUF 文件。");
        ModelDownload.Publish(temp,target,ct);
    }
    internal async Task Install(string folder,string source,IProgress<string> progress,CancellationToken ct,int choice=0,IProgress<int> percent=null){
        Directory.CreateDirectory(folder);string target=Path.Combine(folder,Name);
        if(source!=null){
            progress.Report("正在校验导入文件…");
            if(string.Equals(source,target,StringComparison.OrdinalIgnoreCase)){
                if(!Verify(source,ct))throw new InvalidDataException("文件与官方版本不匹配。");return;
            }
            if(new FileInfo(source).Length!=Size)throw new InvalidDataException("请选择 "+Name+"。 ");
            string tmp=target+Guid.NewGuid().ToString("N")+".import";
            try{
                using(var src=File.OpenRead(source))using(var dest=File.Create(tmp))await src.CopyToAsync(dest,262144,ct).ConfigureAwait(false);
                Commit(tmp,target,ct);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}return;
        }
        var revision=this==Q4?"d90a5d2b61c8598c9cc313464bd74930f526fb2b":"a2c3e748242e1def856ded3028f7f4acbef7fe3f";
        string magic="https://modelscope.cn/models/Tencent-Hunyuan/Hy-MT3-1.8B-GGUF/resolve/"+revision+"/"+Name;
        var download=new ModelDownload(Source+Name,magic,Size,Hash,(bytes,text)=>{
            progress.Report(text);if(percent!=null)percent.Report((int)(bytes*100/Size));
        });
        await download.Install(target,choice,ct).ConfigureAwait(false);
    }
}
}
