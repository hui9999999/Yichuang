using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace Yichuang {
internal sealed class ReadPack {
    internal readonly string Folder,Name;
    internal readonly long Total;
    readonly Asset[] Files;
    ReadPack(string name,string key,Asset[] files){Name=name;Folder=Path.Combine(Bridge.Folder,"SpeechModels",key);Files=files;Total=files.Sum(f=>f.Size);}
    internal string SizeLabel {get{return "约 "+Math.Round(Total/1e6)+" MB";}}
    sealed class Asset {
        internal readonly string Name,Hash,Repo,Url;
        internal readonly long Size;
        internal Asset(string name,long size,string hash){
            Size=size;Hash=hash;
            if(name.Contains("/")){
                Repo=name.Split('/')[0];Name=Path.GetFileName(name);
                Url="https://huggingface.co/supertone-oss-archive/supertonic-3/resolve/aafc6e32416a594460b32413efc49d7fe4ce6d46/"+name;
                return;
            }
            Name=name;bool audio=name.StartsWith("moss_audio_");
            Repo=audio?"MOSS-Audio-Tokenizer-Nano-ONNX":"MOSS-TTS-Nano-100M-ONNX";
            string rev=audio?"ceff0d0749bfb3fa2d61149794ec6feef0d1e1ae":"1a901c370ea95b087bb36ed0b6e227c51c9801ef";
            Url="https://huggingface.co/OpenMOSS-Team/"+Repo+"/resolve/"+rev+"/"+name;
        }
        internal bool Valid(string path,CancellationToken ct){return File.Exists(path)&&ModelDownload.Verify(path,Size,Hash,ct);}
    }
    internal static readonly ReadPack Super=new ReadPack("Supertonic 3","Supertonic-3",new Asset[]{
        new Asset("onnx/duration_predictor.onnx",3700147,"c3eb91414d5ff8a7a239b7fe9e34e7e2bf8a8140d8375ffb14718b1c639325db"),
        new Asset("onnx/text_encoder.onnx",36416150,"c7befd5ea8c3119769e8a6c1486c4edc6a3bc8365c67621c881bbb774b9902ff"),
        new Asset("onnx/tts.json",8253,"42078d3aef1cd43ab43021f3c54f47d2d75ceb4e75f627f118890128b06a0d09"),
        new Asset("onnx/unicode_indexer.json",277676,"9bf7346e43883a81f8645c81224f786d43c5b57f3641f6e7671a7d6c493cb24f"),
        new Asset("onnx/vector_estimator.onnx",256534781,"883ac868ea0275ef0e991524dc64f16b3c0376efd7c320af6b53f5b780d7c61c"),
        new Asset("onnx/vocoder.onnx",101424195,"085de76dd8e8d5836d6ca66826601f615939218f90e519f70ee8a36ed2a4c4ba"),
        new Asset("voice_styles/F1.json",292046,"bbdec6ee00231c2c742ad05483df5334cab3b52fda3ba38e6a07059c4563dbc2"),
        new Asset("voice_styles/F2.json",292423,"7c722c6a72707b1a77f035d67f0d1351ba187738e06f7683e8c72b1df3477fc6"),
        new Asset("voice_styles/F3.json",290794,"12f6ef2573baa2defa1128069cb59f203e3ab67c92af77b42df8a0e3a2f7c6ab"),
        new Asset("voice_styles/F4.json",291808,"c2fa764c1225a76dfc3e2c73e8aa4f70d9ee48793860eb34c295fff01c2e032b"),
        new Asset("voice_styles/F5.json",291479,"45966e73316415626cf41a7d1c6f3b4c70dbc1ba2bee5c1978ef0ce33244fc8d"),
        new Asset("voice_styles/M1.json",291748,"e35604687f5d23694b8e91593a93eec0e4eca6c0b02bb8ed69139ab2ea6b0a5b"),
        new Asset("voice_styles/M2.json",292055,"b76cbf62bac707c710cf0ae5aba5e31eea1a6339a9734bfae33ab98499534a50"),
        new Asset("voice_styles/M3.json",290198,"ea1ac35ccb91b0d7ecad533a2fbd0eec10c91513d8951e3b25fbba99954e159b"),
        new Asset("voice_styles/M4.json",291522,"ca8eefad4fcd989c9379032ff3e50738adc547eeb5e221b82593a6d7b3bac303"),
        new Asset("voice_styles/M5.json",291469,"dd22b92740314321f8ae11c5e87f8dd60d060f15dd3a632b5adf77f471f77af2"),
    });
    internal static readonly ReadPack Moss=new ReadPack("MOSS-TTS Nano","MOSS-TTS-Nano",new Asset[]{
        new Asset("moss_audio_tokenizer_decode_full.onnx",681902,"0fbbafe3fd4afa2a019af5c5ced204af6e2d1db044fa40f021525d2aee95b4ac"),
        new Asset("browser_poc_manifest.json",503354,"097d80e993dc29f0bae427590b4f77084a161cb578b50d82c29f455d5faa9eee"),
        new Asset("moss_tts_decode_step.onnx",291483,"698cbc2fc1c2feca16e5895614ed52bbb32ded10f236c076f477b2e69abf32d8"),
        new Asset("moss_tts_local_fixed_sampled_frame.onnx",471262,"40cdb00efc171c450cf91468e01429caa41b0252222cd308e978f58fe354afa8"),
        new Asset("moss_tts_prefill.onnx",283305,"d56126dcd0574c2f15d98fc6b35eda68d0386b5bd9c5e38e28548d6f2ea8f3db"),
        new Asset("tokenizer.model",470897,"c353ee1479b536bf414c1b247f5542b6607fb8ae91320e5af1781fee200fddff"),
        new Asset("moss_audio_tokenizer_decode_shared.data",44198912,"e69d52e0f4e84ca27850557ee54face46632d3a5a16c89bd246c7c408466dcad"),
        new Asset("moss_tts_global_shared.data",440813568,"bce8312c3df6a44545302cae229b61054fe0672e0b252ba59cba47adeed831dc"),
        new Asset("moss_tts_local_shared.data",229678080,"bae7782032c0fb12490ab42afe009f87ae6c75a0f0596fc7b5c08e4d5ee93916"),
    });
    internal bool Installed(string dir){return Files.All(f=>{var info=new FileInfo(Path.Combine(dir,f.Name));return info.Exists&&info.Length==f.Size;});}
    internal bool HasFiles(string dir){return Files.Any(f=>File.Exists(Path.Combine(dir,f.Name))||File.Exists(Path.Combine(dir,f.Name+".part")));}
    internal void Verify(string dir,CancellationToken ct){
        foreach(var file in Files)if(!file.Valid(Path.Combine(dir,file.Name),ct))throw new InvalidDataException("朗读模型不完整，请到模型管理中修复："+file.Name);
    }
    internal void Remove(string dir){
        foreach(var file in Files)foreach(string suffix in new[]{"",".part"}){
            string path=Path.Combine(dir,file.Name+suffix);if(File.Exists(path))File.Delete(path);
        }
    }
    internal async Task Install(string dir,string import,int source,Action<long,string> progress,CancellationToken ct){
        Directory.CreateDirectory(dir);long prior=0;
        foreach(var f in Files){
            ct.ThrowIfCancellationRequested();string dest=Path.Combine(dir,f.Name);
            progress(prior,"正在检查 "+f.Name);
            if(!f.Valid(dest,ct)){
                if(import!=null){
                    string from=Path.Combine(import,f.Name);if(!File.Exists(from))from=Path.Combine(import,f.Repo,f.Name);
                    if(!f.Valid(from,ct))throw new IOException("请选择完整的 "+Name+" 目录，文件缺失或校验不符："+f.Name);
                    string part=dest+".part";
                    using(var input=File.OpenRead(from))using(var output=File.Create(part)){
                        byte[] buffer=new byte[1024*1024];int n;
                        while((n=input.Read(buffer,0,buffer.Length))>0){ct.ThrowIfCancellationRequested();output.Write(buffer,0,n);if(output.Length%(16*1024*1024)==0)progress(prior+output.Length,"正在导入 "+f.Name);}
                    }
                    if(!f.Valid(part,ct))throw new InvalidDataException("模型文件导入失败，请重新导入。");
                    ModelDownload.Publish(part,dest,ct);
                }else{
                    var download=new ModelDownload(f.Url,null,f.Size,f.Hash,(n,s)=>progress(prior+n,s),prior,Total);
                    await download.Install(dest,source,ct).ConfigureAwait(false);
                }
            }
            prior+=f.Size;
        }
        progress(Total,"朗读模型已就绪");
    }
}
}
