using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
namespace Yichuang {
// Shared by Setup and the desktop. Only the published, pinned GGUF files are accepted.
internal sealed class EmbeddedFile {
    internal static readonly EmbeddedFile Q4=new EmbeddedFile("Q4_K_M",1348432160,"bae6e591103654ff43ef0de7d1492f6e6df1f955505f6bb2cc52e86fc399a942");
    internal static readonly EmbeddedFile Q8=new EmbeddedFile("Q8_0",1908528448,"03e246991a57d31fe01ac203331e032eabd327ffd0098e570411b811f6119af8");
    internal static readonly EmbeddedFile Haidass=new EmbeddedFile(
        "haidass-translate-2.0-143m-q8_0.gguf",160207840L,"da2ed82429d3e39ff3e4de6ab1f974c2cec6d53910fc0192e7412e193487135a",
        "https://huggingface.co/saltpi/iplay-translation-models/resolve/main/",null,
        "极速轻量（仅中英）","153 MB","Haidass 2.0 143M · 仅中英",true);
    internal const string Source="https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF/resolve/02969629feae5b30a9c084179517a5de188f8862/";
    internal readonly string Name,Hash,RuntimeTag;
    internal readonly long Size;
    internal readonly bool IsHaidass;
    readonly string officialBase,magicUrl,customTitle,customVolume;
    EmbeddedFile(string quant,long size,string hash){
        Name="Hy-MT3-1.8B-"+quant+".gguf";Size=size;Hash=hash;officialBase=Source;
        var revision=quant=="Q4_K_M"?"d90a5d2b61c8598c9cc313464bd74930f526fb2b":"a2c3e748242e1def856ded3028f7f4acbef7fe3f";
        magicUrl="https://modelscope.cn/models/Tencent-Hunyuan/Hy-MT3-1.8B-GGUF/resolve/"+revision+"/"+Name;
        RuntimeTag="Hy-MT3 1.8B";
    }
    EmbeddedFile(string fileName,long size,string hash,string baseUrl,string magic,string title,string volume,string tag,bool haidass){
        Name=fileName;Size=size;Hash=hash;officialBase=baseUrl;magicUrl=magic;
        customTitle=title;customVolume=volume;RuntimeTag=tag;IsHaidass=haidass;
    }
    internal string Title{get{return customTitle??(this==Q4?"混元翻译 · 轻量版":"混元翻译 · 高精度版");}}
    internal string Volume{get{return customVolume??(this==Q4?"1.35 GB":"1.91 GB");}}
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
        int resolvedChoice=magicUrl==null&&choice==ModelDownload.Magic?ModelDownload.Auto:choice;
        var download=new ModelDownload(officialBase+Name,magicUrl,Size,Hash,(bytes,text)=>{
            progress.Report(text);if(percent!=null)percent.Report((int)(bytes*100/Size));
        });
        await download.Install(target,resolvedChoice,ct).ConfigureAwait(false);
    }
}
}
