using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
namespace Yichuang {
// SentencePiece BPE for the pinned Nano tokenizer: normal pieces are ordered
// by merge rank, 15..270 are UTF-8 byte fallback, 0..14 are reserved.
internal sealed class NanoTokenizer {
    readonly Dictionary<string,int> ids=new Dictionary<string,int>(StringComparer.Ordinal);
    static int Varint(BinaryReader r){
        int x=0;for(int n=0;n<32;n+=7){int b=r.ReadByte();x|=(b&127)<<n;if(b<128)return x;}
        throw new InvalidDataException("分词文件损坏");
    }
    internal NanoTokenizer(string path){
        using(var r=new BinaryReader(File.OpenRead(path))){
            for(int i=0;i<16384;i++){
                if(Varint(r)!=10)throw new InvalidDataException("不兼容的朗读词表");
                int count=Varint(r);long end=r.BaseStream.Position+count;
                if(Varint(r)!=10)throw new InvalidDataException();
                string word=Encoding.UTF8.GetString(r.ReadBytes(Varint(r)));
                if(i>=271)ids.Add(word,i);r.BaseStream.Position=end;
            }
        }
    }
    internal int[] Encode(string text){
        string value="▁"+Regex.Replace(text.Normalize(NormalizationForm.FormKC).Trim(),@"\s+","▁");
        var tokens=new List<string>();
        for(int i=0;i<value.Length;i++){
            if(char.IsSurrogatePair(value,i)){tokens.Add(value.Substring(i,2));i++;}
            else tokens.Add(value[i].ToString());
        }
        for(;;){
            int best=int.MaxValue,index=-1;
            for(int i=0;i+1<tokens.Count;i++){
                int rank;if(ids.TryGetValue(tokens[i]+tokens[i+1],out rank)&&rank<best){index=i;best=rank;}
            }
            if(index<0)break;
            tokens[index]+=tokens[index+1];tokens.RemoveAt(index+1);
        }
        var result=new List<int>();
        foreach(var token in tokens){int id;if(ids.TryGetValue(token,out id))result.Add(id);else foreach(byte b in Encoding.UTF8.GetBytes(token))result.Add(15+b);}
        return result.ToArray();
    }
    internal sealed class Sentence {internal string Text;internal int[] Tokens;}
    internal IEnumerable<Sentence> Split(string raw,CancellationToken ct){
        var text=Regex.Replace(raw.Trim(),@"[\r\n]+","\n");int pos=0;
        while(pos<text.Length){
            ct.ThrowIfCancellationRequested();int end=Math.Min(text.Length,pos+144);int eastAsian=0;
            for(int i=pos;i<end;i++){
                // Bound speech duration as well as token count. A single BPE piece may
                // contain several Chinese characters, each spoken as its own syllable.
                if(text[i]>='\u3040'&&text[i]<='\ud7af'&&++eastAsian>=44){
                    end=i+1;
                    for(int k=end;k>pos+(end-pos)/2;k--)if("，、；：,".Contains(text[k-1])){end=k;break;}
                    break;
                }
                if("。！？!?\n".Contains(text[i])||text[i]=='.'&&(i+1==text.Length||char.IsWhiteSpace(text[i+1]))){end=i+1;break;}
            }
            if(end==pos+144&&end<text.Length&&char.IsLetterOrDigit(text[end-1])&&char.IsLetterOrDigit(text[end])){
                for(int k=end;k>pos+72;k--)if(char.IsWhiteSpace(text[k-1])){end=k;break;}
            }
            for(;;){
                if(end<text.Length&&char.IsLowSurrogate(text[end]))end--;
                string part=text.Substring(pos,end-pos).Trim();if(!part.Any(char.IsLetterOrDigit))break;
                if(char.IsLetterOrDigit(part.Last()))part+=Regex.IsMatch(part,@"[\u3040-\u9fff]")?"。":".";
                int[] ids=Encode(part);
                if(ids.Length<=72||end-pos<=4){yield return new Sentence{Text=part,Tokens=ids};break;}
                end=pos+(end-pos)*2/3;
                for(int k=end;k>pos+(end-pos)/2;k--)if(" ,，、;；".Contains(text[k-1])){end=k;break;}
            }
            pos=end;
        }
    }
}
internal sealed class MossNano : IDisposable {
    // Only precomputed preset codes from the pinned manifest are used. No audio upload or recording.
    public sealed class Voice {public string voice{get;set;} public int[][] prompt_audio_codes{get;set;}}
    public sealed class Sample {public string text{get;set;} public int[] text_token_ids{get;set;}}
    public sealed class Manifest {
        public Voice[] builtin_voices{get;set;}
        public Dictionary<string,int[]> prompt_templates{get;set;}
        public Sample[] text_samples{get;set;}
    }
    readonly Manifest config;
    readonly NanoTokenizer tokenizer;
    readonly InferenceSession prefill,step,frame,codec;
    const int Width=17,Vq=16,Hidden=768;
    internal MossNano(string folder,CancellationToken ct){
        ReadPack.Moss.Verify(folder,ct);
        tokenizer=new NanoTokenizer(Path.Combine(folder,"tokenizer.model"));
        config=new JavaScriptSerializer().Deserialize<Manifest>(File.ReadAllText(Path.Combine(folder,"browser_poc_manifest.json")));
        foreach(var s in config.text_samples)if(!tokenizer.Encode(s.text).SequenceEqual(s.text_token_ids))throw new InvalidDataException("朗读分词自检未通过");
        LocalOnnx.Load();OrtEnv.Instance().DisableTelemetryEvents();
        try{
            using(var opts=new SessionOptions{IntraOpNumThreads=Math.Max(1,Math.Min(4,Environment.ProcessorCount/2)),InterOpNumThreads=1,EnableCpuMemArena=false,EnableMemoryPattern=false}){
                opts.AddSessionConfigEntry("session.intra_op.allow_spinning","0");
                Func<string,InferenceSession> load=name=>{ct.ThrowIfCancellationRequested();return new InferenceSession(Path.Combine(folder,name+".onnx"),opts);};
                prefill=load("moss_tts_prefill");step=load("moss_tts_decode_step");frame=load("moss_tts_local_fixed_sampled_frame");codec=load("moss_audio_tokenizer_decode_full");
            }
        }catch{Dispose();throw;}
    }
    public void Dispose(){foreach(var m in new[]{codec,frame,step,prefill})if(m!=null)m.Dispose();}
    static NamedOnnxValue Tensor<T>(string name,T[] buf,params int[] shape){return NamedOnnxValue.CreateFromTensor(name,new DenseTensor<T>(buf,shape));}
    int[] Request(string voice,int[] ids){
        var rows=new List<int>();var prompt=config.prompt_templates;
        Action<int> text=id=>{rows.Add(id);for(int i=0;i<Vq;i++)rows.Add(1024);};
        foreach(int id in prompt["user_prompt_prefix_token_ids"])text(id);text(6);
        foreach(var codes in config.builtin_voices.First(v=>v.voice==voice).prompt_audio_codes){rows.Add(8);rows.AddRange(codes);}
        text(7);foreach(int id in prompt["user_prompt_after_reference_token_ids"])text(id);
        foreach(int id in ids)text(id);foreach(int id in prompt["assistant_prompt_prefix_token_ids"])text(id);text(6);
        return rows.ToArray();
    }
    internal IEnumerable<byte[]> Generate(string raw,string voice,CancellationToken ct){
        foreach(var part in tokenizer.Split(raw,ct)){
            // Stop runaways before decoding or playback. A capped attempt is never
            // played as a truncated sentence. Preserve repetitions in the input.
            int han=Regex.Matches(part.Text,@"[\u3400-\u9fff]").Count;
            int other=part.Text.Count(char.IsLetterOrDigit)-han;
            int pauses=Regex.Matches(part.Text,@"[,，、;；:：]").Count;
            int limit=han>0?Math.Min(375,12+han*5+other*6+pauses*5):Math.Min(375,30+part.Tokens.Length*9);
            byte[] wav=null;
            foreach(int seed in new[]{42,173,907}){
                ct.ThrowIfCancellationRequested();wav=Synthesize(part.Tokens,voice,seed,limit,ct);
                if(wav!=null)break;
            }
            if(wav==null)throw new IOException("合成时长异常，已拦截可能的重复朗读。请缩短选区或切换音色。");
            yield return wav;
        }
    }
    byte[] Synthesize(int[] ids,string voice,int seed,int limit,CancellationToken ct){
        var input=Request(voice,ids);int length=input.Length/Width;
        var state=prefill.Run(new[]{Tensor("input_ids",input,1,length,Width),Tensor("attention_mask",Enumerable.Repeat(1,length).ToArray(),1,length)});
        var hidden=new float[Hidden];var seen=new int[Vq*1024];var audio=new List<int>();var rng=new Random(seed);
        try{
            for(int i=0;i<limit;i++){
                ct.ThrowIfCancellationRequested();
                var h=state.First(x=>x.Name=="global_hidden").AsTensor<float>();int offset=(int)h.Length-Hidden;
                for(int j=0;j<Hidden;j++)hidden[j]=h.GetValue(offset+j);
                var random=new float[Vq];float u=(float)rng.NextDouble();for(int j=0;j<Vq;j++)random[j]=(float)rng.NextDouble();
                var row=new int[Width];row[0]=9;
                using(var sampled=frame.Run(new[]{Tensor("global_hidden",hidden,1,Hidden),Tensor("repetition_seen_mask",seen,1,Vq,1024),Tensor("assistant_random_u",new[]{u},1),Tensor("audio_random_u",random,1,Vq)})){
                    if(sampled.First(x=>x.Name=="should_continue").AsTensor<int>().GetValue(0)==0)break;
                    var codes=sampled.First(x=>x.Name=="frame_token_ids").AsTensor<int>();
                    for(int j=0;j<Vq;j++){int n=codes.GetValue(j);row[j+1]=n;audio.Add(n);seen[j*1024+n]=1;}
                }
                var next=new List<NamedOnnxValue>{Tensor("input_ids",row,1,1,Width),Tensor("past_valid_lengths",new[]{length++},1)};
                foreach(var v in state)if(v.Name.StartsWith("present_"))next.Add(NamedOnnxValue.CreateFromTensor("past_"+v.Name.Substring(8),v.AsTensor<float>()));
                var previous=state;state=step.Run(next);previous.Dispose();
            }
        }finally{state.Dispose();}
        ct.ThrowIfCancellationRequested();int count=audio.Count/Vq;
        if(count==0||count>=limit)return null;
        using(var decoded=codec.Run(new[]{Tensor("audio_codes",audio.ToArray(),1,count,Vq),Tensor("audio_code_lengths",new[]{count},1)})){
            var samples=decoded.First(x=>x.Name=="audio").AsTensor<float>();int n=decoded.First(x=>x.Name=="audio_lengths").AsTensor<int>().GetValue(0);
            int stride=(int)samples.Length/2;if(n<=0||n>stride)throw new InvalidDataException("音频长度异常。");
            using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream)){
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+4*n);writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                writer.Write(16);writer.Write((short)1);writer.Write((short)2);writer.Write(48000);writer.Write(192000);writer.Write((short)4);writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));writer.Write(n*4);int peak=0;
                for(int i=0;i<n;i++)for(int c=0;c<2;c++){
                    int v=(int)(Math.Max(-1f,Math.Min(1f,samples.GetValue(i+c*stride)))*32767);peak=Math.Max(peak,Math.Abs(v));writer.Write((short)v);
                }
                if(peak<64)throw new IOException("模型返回了静音，请尝试其他音色。");
                return stream.ToArray();
            }
        }
    }
}
}
