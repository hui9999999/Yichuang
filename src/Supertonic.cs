// Supertonic 3 inference, adapted for single-utterance .NET Framework ONNX sessions.
// Based on Supertone Inc.'s MIT example (voice/Supertonic-MIT.txt).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
namespace Yichuang {
internal sealed class Supertonic : IDisposable {
    internal static readonly string[] Names={"F1","F2","F3","F4","F5","M1","M2","M3","M4","M5"};
    internal static string VoiceFor(int choice,string lang){
        return choice>0&&choice<=Names.Length?Names[choice-1]:lang=="ko"?"F2":"F1";
    }
    internal static readonly float[] Speeds={0.9f,1f,1.1f,1.2f,1.3f,1.5f};
    internal static readonly string[] Codes="auto en ja ko ru fr de es it pt ar bg cs da el et fi hi hr hu id lt lv nl pl ro sk sl sv tr uk vi".Split(' ');
    internal static readonly string[] Languages="自动判断 英语 日语 韩语 俄语 法语 德语 西班牙语 意大利语 葡萄牙语 阿拉伯语 保加利亚语 捷克语 丹麦语 希腊语 爱沙尼亚语 芬兰语 印地语 克罗地亚语 匈牙利语 印度尼西亚语 立陶宛语 拉脱维亚语 荷兰语 波兰语 罗马尼亚语 斯洛伐克语 斯洛文尼亚语 瑞典语 土耳其语 乌克兰语 越南语".Split(' ');
    internal static readonly string[] Examples={"Hello, this is a local voice preview.","Hello, this is a local voice preview.","こんにちは、今日はいい天気ですね。","안녕하세요, 만나서 반갑습니다.","Здравствуйте, как ваши дела?","Bonjour, comment allez-vous ?","Guten Morgen!","Hola, buenos días.","Ciao, come stai?","Olá, como vai?","مرحبا، كيف حالك؟","Здравейте, как сте?","Dobrý den, jak se máte?","Hej, hvordan går det?","Γεια σας, τι κάνετε;","Tere, kuidas läheb?","Hei, mitä kuuluu?","नमस्ते, आप कैसे हैं?","Dobar dan, kako ste?","Jó napot, hogy van?","Halo, apa kabar?","Sveiki, kaip sekasi?","Labdien, kā jums klājas?","Hallo, hoe gaat het?","Dzień dobry, jak się masz?","Bună ziua, ce mai faceți?","Dobrý deň, ako sa máte?","Dober dan, kako ste?","Hej, hur mår du?","Merhaba, nasılsınız?","Добрий день, як справи?","Xin chào, bạn khỏe không?"};
    // Target is only supplied for translated text. Script wins over a stale target;
    // plain Han characters can also be Japanese when the target is Japanese.
    internal static string Detect(string text,string target,int manual){
        if(Regex.IsMatch(text,@"[\u3040-\u30ff]"))return "ja";
        if(Regex.IsMatch(text,@"[\uac00-\ud7af\u1100-\u11ff]"))return "ko";
        if(Regex.IsMatch(text,@"[\u3400-\u9fff]"))return target=="日语"||(target==null&&manual==2)?"ja":"zh";
        if(target==null&&manual>0&&manual<Codes.Length)return Codes[manual];
        if(target=="保加利亚语")return "bg";
        if(target=="乌克兰语")return "uk";
        if(Regex.IsMatch(text,@"[\u0400-\u04ff]"))return Regex.IsMatch(text,"[іІїЇєЄґҐ]")?"uk":"ru";
        int idx=Array.IndexOf(Languages,target);if(idx>0)return Codes[idx];
        if(Regex.IsMatch(text,@"[\u0600-\u06ff]"))return "ar";
        if(Regex.IsMatch(text,@"[\u0900-\u097f]"))return "hi";
        if(Regex.IsMatch(text,@"[\u0370-\u03ff]"))return "el";
        string t=text.ToLowerInvariant();
        if(Regex.IsMatch(t,@"[¿¡ñ]|\b(hola|gracias|buenos|buenas|usted|español)\b"))return "es";
        if(Regex.IsMatch(t,@"[ß]|\b(hallo|danke|guten|ich|nicht|deutsch|ist|und)\b"))return "de";
        if(Regex.IsMatch(t,@"[œèà]|\b(bonjour|bonsoir|merci|vous|nous|je|une|français)\b"))return "fr";
        if(Regex.IsMatch(t,@"[ãõ]|\b(olá|obrigad[oa]|você|português)\b"))return "pt";
        if(Regex.IsMatch(t,@"\b(ciao|grazie|buongiorno|italiano)\b"))return "it";
        return "en";
    }
    public sealed class Matrix {public int[] dims{get;set;} public float[][][] data{get;set;}}
    public sealed class Voice {public Matrix style_dp{get;set;} public Matrix style_ttl{get;set;}}
    const int Rate=44100,Hop=512*6,Channels=24*6,Steps=8;
    readonly InferenceSession duration,encoder,estimator,vocoder;
    readonly int[] index;
    readonly string folder;
    string selected;
    NamedOnnxValue dp,ttl;
    internal Supertonic(string path,CancellationToken ct){
        ReadPack.Super.Verify(path,ct);folder=path;
        index=new JavaScriptSerializer().Deserialize<int[]>(File.ReadAllText(Path.Combine(path,"unicode_indexer.json")));
        LocalOnnx.Load();OrtEnv.Instance().DisableTelemetryEvents();
        try{
            using(var options=new SessionOptions{IntraOpNumThreads=Math.Min(4,Math.Max(1,Environment.ProcessorCount/2)),InterOpNumThreads=1,EnableCpuMemArena=false,EnableMemoryPattern=false}){
                options.AddSessionConfigEntry("session.intra_op.allow_spinning","0");
                Func<string,InferenceSession> load=name=>{ct.ThrowIfCancellationRequested();return new InferenceSession(Path.Combine(path,name+".onnx"),options);};
                duration=load("duration_predictor");encoder=load("text_encoder");estimator=load("vector_estimator");vocoder=load("vocoder");ct.ThrowIfCancellationRequested();
            }
        }catch{Dispose();throw;}
    }
    public void Dispose(){foreach(var s in new[]{vocoder,estimator,encoder,duration})if(s!=null)s.Dispose();}
    static NamedOnnxValue Input<T>(string name,T[] values,params int[] dims){return NamedOnnxValue.CreateFromTensor(name,new DenseTensor<T>(values,dims));}
    static NamedOnnxValue Style(string name,Matrix m){return Input(name,m.data.SelectMany(a=>a.SelectMany(b=>b)).ToArray(),m.dims);}
    void SelectVoice(string voice){
        if(selected==voice)return;
        if(!Names.Contains(voice))throw new InvalidDataException("未知的 Supertonic 音色。");
        var data=new JavaScriptSerializer().Deserialize<Voice>(File.ReadAllText(Path.Combine(folder,voice+".json")));
        var d=Style("style_dp",data.style_dp);ttl=Style("style_ttl",data.style_ttl);dp=d;selected=voice;
    }
    internal static IEnumerable<string> Chunks(string raw,string lang){
        int cap=lang=="ko"||lang=="ja"?96:210;
        for(int start=0;start<raw.Length;){
            int end=Math.Min(start+cap,raw.Length),soft=0;
            for(int i=start;i<end;i++){
                char c=raw[i];if(char.IsWhiteSpace(c)||",，、;；".Contains(c))soft=i+1;
                if("。！？!?\r\n".Contains(c)||c=='.'&&(i+1==raw.Length||char.IsWhiteSpace(raw[i+1]))){end=i+1;break;}
            }
            if(end==start+cap&&end<raw.Length&&soft>start+cap/2&&char.IsLetterOrDigit(raw[end-1]))end=soft;
            if(end<raw.Length&&char.IsSurrogatePair(raw,end-1))end--;
            string part=raw.Substring(start,end-start).Trim();start=end;if(part.Any(char.IsLetterOrDigit))yield return part;
        }
    }
    internal IEnumerable<byte[]> Generate(string text,string lang,string voice,float speed,CancellationToken ct){
        if(lang=="auto"||!Codes.Contains(lang))throw new IOException("Supertonic 不支持该语言，请改用智能选择。");
        SelectVoice(voice);
        foreach(var sentence in Chunks(text,lang)){
            ct.ThrowIfCancellationRequested();yield return Synthesize(sentence,lang,speed,ct);
        }
    }
    long[] Encode(string raw,string code){
        string s=Regex.Replace(raw,@"[\ud800-\udfff\u2600-\u27bf♥♡©]","").Normalize(NormalizationForm.FormKD);
        s=Regex.Replace(s,@"[\[\]_<>|/#→←\\]"," ");s=Regex.Replace(s,"[–—‑]","-");
        s=Regex.Replace(s,"[‘’`]","'").Replace('“','"').Replace('”','"').Replace("@"," at ");
        s=Regex.Replace(Regex.Replace(s,@"\s+"," "),@" +([,.!?;:])","$1").Trim();
        if(s.Length==0)throw new IOException("没有可以朗读的内容。");
        if(!".!?;:,'\")…。』」】".Contains(s.Last()))s+=".";
        string tagged="<"+code+">"+s+"</"+code+">";
        return tagged.Select(c=>(long)(index[c]<0?index[' ']:index[c])).ToArray();
    }
    byte[] Synthesize(string sentence,string lang,float speed,CancellationToken ct){
        long[] tokens=Encode(sentence,lang);
        var ids=Input("text_ids",tokens,1,tokens.Length);
        var mask=Input("text_mask",Enumerable.Repeat(1f,tokens.Length).ToArray(),1,1,tokens.Length);
        float seconds;
        using(var d=duration.Run(new[]{ids,mask,dp}))seconds=d.First().AsTensor<float>().GetValue(0)/speed;
        if(!(seconds>0&&seconds<=60))throw new IOException("语音时长异常，请缩短选区后重试。");
        int count=(int)(seconds*Rate),frames=(count+Hop-1)/Hop;
        ct.ThrowIfCancellationRequested();
        using(var enc=encoder.Run(new[]{ids,mask,ttl})){
            var emb=NamedOnnxValue.CreateFromTensor("text_emb",enc.First().AsTensor<float>());
            var latentMask=Input("latent_mask",Enumerable.Repeat(1f,frames).ToArray(),1,1,frames);
            var steps=Input("total_step",new[]{(float)Steps},1);
            var rng=new Random(71);var data=new float[Channels*frames];
            for(int i=0;i<data.Length;i++)data[i]=(float)(Math.Sqrt(-2*Math.Log(1-rng.NextDouble()))*Math.Cos(2*Math.PI*rng.NextDouble()));
            for(int i=0;i<Steps;i++){
                ct.ThrowIfCancellationRequested();
                using(var y=estimator.Run(new[]{Input("noisy_latent",data,1,Channels,frames),emb,ttl,mask,latentMask,steps,Input("current_step",new[]{(float)i},1)})){
                    var values=y.First().AsTensor<float>();for(int j=0;j<data.Length;j++)data[j]=values.GetValue(j);
                }
            }
            ct.ThrowIfCancellationRequested();
            using(var result=vocoder.Run(new[]{Input("latent",data,1,Channels,frames)})){
                ct.ThrowIfCancellationRequested();var wav=result.First().AsTensor<float>();
                int length=Math.Min(count,(int)wav.Length);
                using(var ms=new MemoryStream())using(var w=new BinaryWriter(ms)){
                    w.Write(Encoding.ASCII.GetBytes("RIFF"));w.Write(36+length*2);w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                    w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(Rate);w.Write(Rate*2);w.Write((short)2);w.Write((short)16);
                    w.Write(Encoding.ASCII.GetBytes("data"));w.Write(length*2);int peak=0;
                    for(int i=0;i<length;i++){int sample=(int)(Math.Max(-1f,Math.Min(1f,wav.GetValue(i)))*32767);w.Write((short)sample);peak=Math.Max(peak,Math.Abs(sample));}
                    if(peak<64)throw new IOException("没有生成可播放的语音，请更换音色。");return ms.ToArray();
                }
            }
        }
    }
}
}
