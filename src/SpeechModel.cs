using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace Yichuang {
// Model files are pinned to a revision and verified before an atomic directory rename.
internal sealed class SpeechModel {
    internal readonly string Id,Title,Url;
    readonly Asset[] files;
    internal sealed class Asset {
        internal readonly string Name,Hash;internal readonly long Size;
        internal Asset(string name,long size,string hash){Name=name;Size=size;Hash=hash;}
    }
    SpeechModel(string id,string title,string url,params Asset[] entries){Id=id;Title=title;Url=url;files=entries;}
    internal static readonly SpeechModel[] All={
        new SpeechModel("paraformer","Paraformer 中英轻量","",new Asset("model.int8.onnx",81828675,""),new Asset("tokens.txt",75352,"")),
        new SpeechModel("sense","SenseVoice Small","https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17/resolve/2365baeacb507f821a0c8120fcee3d484dba7a07/",
            new Asset("model.int8.onnx",239233841,"c71f0ce00bec95b07744e116345e33d8cbbe08cef896382cf907bf4b51a2cd51"),
            new Asset("tokens.txt",315894,"f449eb28dc567533d7fa59be34e2abca8784f771850c78a47fb731a31429a1dc")),
        new SpeechModel("base","Whisper Base","https://huggingface.co/csukuangfj/sherpa-onnx-whisper-base/resolve/bb53ee204431c90d314c1cc08d28d23e5b7927cc/",
            new Asset("base-decoder.int8.onnx",130672026,"9759d217388a01b3a4c7c15533201067b48ae819c4daafc8624e64b9409dc02d"),
            new Asset("base-encoder.int8.onnx",29120534,"0b8fb1304b6109976038efff5ace81720e00386f3ff6b54ee8c75291ca0a1e11"),
            new Asset("base-tokens.txt",816730,"b34b360dbb493e781e479794586d661700670d65564001f23024971d1f2fa126")),
        new SpeechModel("small","Whisper Small","https://huggingface.co/csukuangfj/sherpa-onnx-whisper-small/resolve/8f3c18b358db4d1f2fc1eae49d75cd20989e4309/",
            new Asset("small-decoder.int8.onnx",262226114,"acad50b5c782696e91b55914cc5ab4f756f1532f76e22aa6fc615f39fb69a8ee"),
            new Asset("small-encoder.int8.onnx",112442483,"4cbe7b22fa9026b843b60a68640c747de05bafb1a11b57edc0e66c232d9f33a9"),
            new Asset("small-tokens.txt",816730,"b34b360dbb493e781e479794586d661700670d65564001f23024971d1f2fa126")),
    };
    internal static SpeechModel ById(string id){return All.FirstOrDefault(m=>m.Id==id)??All[0];}
    internal static string Root{get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"voice");}}
    internal bool Builtin{get{return Id=="paraformer";}}
    internal bool FastLive{get{return Id=="paraformer"||Id=="sense";}}
    internal string Folder{get{
        if(Builtin)return Root;
#if TESTING
        return Path.Combine(Environment.CurrentDirectory,"SpeechModels",Id);
#else
        return Path.Combine(Bridge.Folder,"SpeechModels",Id);
#endif
    }}
    internal int SizeMB{get{return (int)Math.Ceiling(files.Sum(f=>f.Size)/1000000.0);}}
    internal bool Installed{get{return files.All(f=>{var info=new FileInfo(Path.Combine(Folder,f.Name));return info.Exists&&info.Length==f.Size;});}}
    internal void Remove(){
        if(Builtin)throw new InvalidOperationException("内置模型不可移除。");
        foreach(var f in files)File.Delete(Path.Combine(Folder,f.Name));
        if(Directory.Exists(Folder)&&!Directory.EnumerateFileSystemEntries(Folder).Any())Directory.Delete(Folder);
    }
    internal bool Resumable{get{return !Builtin&&Directory.Exists(Folder+".partial");}}
    string MagicUrl(Asset f){
        // Same size but a different SHA-256 on ModelScope: never mix these encoder builds.
        if(Id=="sense"||f.Name=="base-encoder.int8.onnx")return null;
        string rev=Id=="base"?"71ac65b58bb313dcffb52d91b30561b9f50f37c3":"893b50bd57565edb13eb1dfe84d33bfef77b0102";
        return "https://modelscope.cn/models/pengzhendong/sherpa-onnx-whisper-"+Id+"/resolve/"+rev+"/"+f.Name;
    }
    internal async Task Install(IProgress<int> progress,CancellationToken ct,int choice=0,IProgress<string> status=null){
        if(Builtin||Installed)return;
        if(choice==ModelDownload.Magic&&(Id=="base"||Id=="sense"))throw new InvalidOperationException("魔搭缺少匹配的该模型文件，请改用自动选择。");
        string stage=Folder+".partial";Directory.CreateDirectory(stage);
        using(var lease=new FileStream(stage+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){
            long done=0,total=files.Sum(f=>f.Size);int last=-1;
            foreach(var f in files){
                ct.ThrowIfCancellationRequested();string path=Path.Combine(stage,f.Name);
                if(!File.Exists(path)||!ModelDownload.Verify(path,f.Size,f.Hash,ct)){
                    var download=new ModelDownload(Url+f.Name,MagicUrl(f),f.Size,f.Hash,(bytes,text)=>{
                        int percent=(int)((done+bytes)*100/total);
                        if(last!=percent)progress.Report(last=percent);
                        if(status!=null)status.Report(text);
                    },done,total);
                    await download.Install(path,choice,ct).ConfigureAwait(false);
                }
                done+=f.Size;
            }
            ct.ThrowIfCancellationRequested();if(Directory.Exists(Folder))Remove();Directory.Move(stage,Folder);
            progress.Report(100);
        }
    }
}
}
