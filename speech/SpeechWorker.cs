// A separate process owns WASAPI and the ASR runtime. No raw audio crosses the pipe.
using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Dsp;
using SherpaOnnx;

partial class SpeechWorker {
    const int Rate=16000, Frame=512;
    static volatile bool paused, stopping, hold;
    static EventWaitHandle playbackGate;
    static long quietUntil;
    static bool SuppressPlayback(){
        if(playbackGate==null)return false;
        long now=Stopwatch.GetTimestamp();
        if(playbackGate.WaitOne(0))quietUntil=now+Stopwatch.Frequency/5;
        return now<quietUntil;
    }
    static readonly ManualResetEventSlim play=new ManualResetEventSlim(true);
    static string Encode(string s){return Convert.ToBase64String(Encoding.UTF8.GetBytes(s));}
    static string ReadString(){return Encoding.UTF8.GetString(Convert.FromBase64String(Console.ReadLine()));}
    static void Listen(){
        string command;
        while((command=Console.ReadLine())!=null){
            if(command=="hold")hold=true;
            if(command=="preview")hold=false;
            if(command=="pause"){paused=true;play.Reset();}
            if(command=="resume"){paused=false;play.Set();}
            if(command=="finish"){stopping=true;play.Set();}
        }
        Environment.Exit(0); // parent closed unexpectedly: do not keep recording
    }
    static int Main(string[] args){
        try{
            if((args.Length!=3&&args.Length!=4)||!Console.IsInputRedirected||!Console.IsOutputRedirected)return 2;
            bool replay=false,probe=args[0]=="meter",mic=probe||args[0]=="mic";
#if TESTING
            replay=args[0]=="replay"||args[0]=="mic-replay"||args[0]=="meter-replay";
            probe=probe||args[0]=="meter-replay";mic=mic||args[0]=="mic-replay"||probe;
#endif
            if(!probe&&!replay&&args[0]!="file"&&args[0]!="mic"&&args[0]!="system")return 2;
            if(args[1]!="paraformer"&&args[1]!="sense"&&args[1]!="base"&&args[1]!="small")return 2;
            string folder=ReadString(),file=ReadString();
            string gate=Environment.GetEnvironmentVariable("YICHUANG_PLAYBACK_GATE");
            if(args[0]!="file"&&!string.IsNullOrEmpty(gate))playbackGate=EventWaitHandle.OpenExisting(gate);
            new Thread(Listen){IsBackground=true}.Start();
            var config=new OfflineRecognizerConfig();var model=args[1];bool fast=model=="paraformer"||model=="sense";
            config.ModelConfig.NumThreads=Math.Max(1,Math.Min(4,Environment.ProcessorCount/2));
            config.ModelConfig.Provider="cpu";
            if(model=="paraformer"){
                config.ModelConfig.Paraformer.Model="model.int8.onnx";
                config.ModelConfig.Tokens="tokens.txt";
            }else if(model=="sense"){
                config.ModelConfig.SenseVoice.Model="model.int8.onnx";
                config.ModelConfig.SenseVoice.Language=args[2];
                config.ModelConfig.SenseVoice.UseInverseTextNormalization=1;
                config.ModelConfig.Tokens="tokens.txt";
            }else{
                string prefix=model+"-";
                config.ModelConfig.Whisper.Encoder=prefix+"encoder.int8.onnx";
                config.ModelConfig.Whisper.Decoder=prefix+"decoder.int8.onnx";
                config.ModelConfig.Whisper.Language=args[2]=="auto"?"":args[2];
                config.ModelConfig.Whisper.Task="transcribe";
                config.ModelConfig.Tokens=prefix+"tokens.txt";
            }
            var v=new VadModelConfig();v.SampleRate=Rate;v.NumThreads=1;
            v.SileroVad.Model="silero_vad.onnx";v.SileroVad.WindowSize=Frame;
            bool live=args[0]!="file";
            int mode=live&&fast&&args.Length==4?int.Parse(args[3]):2;
            if(mode<0||mode>2)return 2;
            bool dual=live&&Environment.GetEnvironmentVariable("YICHUANG_DUAL_INPUT")=="1";
            v.SileroVad.MinSpeechDuration=.18f;
            v.SileroVad.MinSilenceDuration=!live?.42f:!fast?.28f:mode==0?.24f:mode==1?.32f:.42f;
            v.SileroVad.MaxSpeechDuration=!live?14:!fast||mode==0?4.8f:mode==1?6:7;
            // Two speakers use independent final-only decoders. Segment near natural
            // breaks rather than waiting for the longer precision-mode timeout.
            if(dual&&fast){
                v.SileroVad.MinSilenceDuration=.30f;v.SileroVad.MaxSpeechDuration=5.5f;
                config.ModelConfig.NumThreads=Math.Max(1,Math.Min(3,Environment.ProcessorCount/4));
            }
            var microphone=mic?new MicrophoneInput(ref v):null;
            // Some native Windows builds cannot open non-ASCII absolute paths.
            // Resolve the VAD first, then load optional models relative to this child's own cwd.
            bool diagnostic=mic&&!probe&&fast&&Environment.GetEnvironmentVariable("YICHUANG_COMPARE")=="1";
            int noiseMode=diagnostic?1:mic&&microphone.Enhanced?MicrophoneInput.Option("YICHUANG_MIC_NOISE",1,3):
                !live&&MicrophoneInput.Option("YICHUANG_FILE_NOISE",0,1)==1?2:0;
            using(var noise=noiseMode==0?null:new NoiseFilter(noiseMode,!mic||MicrophoneInput.Option("YICHUANG_MIC_PROTECT",1,1)==1))
            using(var vad=new VoiceActivityDetector(v,40)){
                if(!probe&&model!="paraformer")Directory.SetCurrentDirectory(folder);
                using(var recognizer=probe?null:new OfflineRecognizer(config)){
                    var pipe=new SpeechWorker{sense=fast,noise=noise,microphone=microphone,recognizer=recognizer,vad=vad,live=live,mode=mode};
#if TESTING
                    pipe.fastReplay=replay&&Environment.GetEnvironmentVariable("YICHUANG_FAST_REPLAY")=="1";
#endif
                    pipe.reviewWords=fast&&mic&&!probe&&(args[2]=="auto"||args[2]=="en")&&Environment.GetEnvironmentVariable("YICHUANG_WORD_REVIEW")=="1";
                    pipe.SetupReview(fast,diagnostic);
                    if(args[0]=="file"||replay)pipe.FileAudio(file);else pipe.Live(mic);
                    pipe.Flush();pipe.CompleteReviews();
                }
            }
#if TESTING
            if(replay&&Environment.GetEnvironmentVariable("YICHUANG_QUALITY")=="1"){
                using(var proc=Process.GetCurrentProcess())Console.WriteLine("usage "+(long)proc.TotalProcessorTime.TotalMilliseconds+" "+proc.PeakWorkingSet64);
            }
#endif
            Console.WriteLine("done");return 0;
        }catch(Exception ex){Console.WriteLine("error "+Encode(ex.Message));return 1;}
    }
    NoiseFilter noise;
    long impactUntil;
    MicrophoneInput microphone;
    bool sense,reviewWords,blocked,fastReplay=false;
    int Lead {get{return microphone!=null&&microphone.Enhanced?Rate*32/100:Rate/5;}}
    bool live;
    int mode,sequence,decodeMs;
    long onset=-1,nextPreview,clockOrigin;
    string previous="";
    // Stopwatch uses the same monotonic counter in the two Windows processes.
    long CaptureTick(long sample){return clockOrigin+sample*Stopwatch.Frequency/Rate;}
    string Decode(float[] data){
        if(microphone!=null)microphone.PrepareSpeech(data);
        return DecodeWith(recognizer,data);
    }
    static string DecodeWith(OfflineRecognizer decoder,float[] data){
        using(var stream=decoder.CreateStream()){
            stream.AcceptWaveform(Rate,data);decoder.Decode(stream);
            return Regex.Replace(stream.Result.Text??"",@"<\|[^|>]{1,60}\|>","").Trim();
        }
    }
    void Preview(){
        if(compare||!live||!vad.IsSpeechDetected())return;
        if(onset<0){
            // Include the lead-in required for VAD to declare speech.
            onset=Math.Max(lastEnd,samples-Math.Max(Lead,Rate*28/100));
            if(microphone!=null)onset=microphone.RecoverStart(recent,samples,lastEnd,onset);
            nextPreview=onset+Rate*(mode==0?76:95)/100;
        }
        if(mode==2||paused||stopping||hold||samples<nextPreview)return;
        // Skip speculative decoding when capture is backing up. Finals are never skipped.
        if(Stopwatch.GetTimestamp()-CaptureTick(samples)>Stopwatch.Frequency/4)return;
        long begin=Math.Max(onset,samples-Rate*7);int count=(int)(samples-begin);
        var window=new float[count+Rate/8];
        int at=(int)(begin%recent.Length),n=Math.Min(recent.Length-at,count);
        Array.Copy(recent,at,window,0,n);if(n<count)Array.Copy(recent,0,window,n,count-n);
        if(noise!=null&&noise.Select(window,begin,count,false)<0){nextPreview=samples+Rate/8;return;}
        var timer=Stopwatch.StartNew();string text=Decode(window);
        decodeMs=(int)(decodeMs*.5+timer.ElapsedMilliseconds*.5);
        nextPreview=samples+Rate*Math.Max(mode==0?420:640,decodeMs*4)/1000;
        if(text.Length==0||text==previous)return;
        previous=text;
        Console.WriteLine("draft "+sequence+" "+CaptureTick(onset)+" "+Encode(text));
    }
    OfflineRecognizer recognizer;
    VoiceActivityDetector vad;
    readonly float[] frame=new float[Frame];int used;
    readonly Stopwatch meter=Stopwatch.StartNew();
    long samples;
    // Retain only a short tail for consonants around a VAD cut, not a recording.
    readonly float[] recent=new float[Rate*20];
    long lastEnd;
    float[] Padded(long start,float[] data,out int selection,out float[] raw,out long begin){
        selection=0;raw=null;
        // Keep at least the former 200 ms of context. Include the shorter
        // detector confirmation interval in the microphone pre-roll.
        int pre=(int)Math.Min(microphone==null?Rate/5:microphone.PreRoll,Math.Max(0,start-lastEnd));
        begin=start-pre;
        if(microphone!=null&&start>=0&&samples-start<=recent.Length){
            begin=microphone.RecoverStart(recent,start,Math.Max(lastEnd,samples-recent.Length),begin);
            pre=(int)(start-begin);
        }
        int post=(int)Math.Min(live?Rate/4:Rate/5,Math.Max(0,samples-start-data.Length));
        if(microphone!=null&&samples-begin<=recent.Length)
            post=microphone.RecoverTail(recent,start+data.Length,post,samples-start-data.Length);
        var result=new float[pre+data.Length+Math.Max(post,Rate/4)];
        Array.Copy(data,0,result,pre,data.Length);
        if(samples-(start-pre)<=recent.Length){
            // For a microphone, recover pre-AGC audio from the same bounded ring
            // used for previews. The VAD samples carry detector gain only.
            int count=microphone==null?pre:pre+data.Length;
            for(int i=0;i<count;i++)result[i]=recent[(start-pre+i)%recent.Length];
            for(int i=0;i<post;i++)result[pre+data.Length+i]=recent[(start+data.Length+i)%recent.Length];
            if(compare||reviewerId!=null&&!reviewFailed&&data.Length<=Rate*42/10)raw=(float[])result.Clone();
            if(noise!=null)selection=noise.Select(result,start-pre,pre+data.Length+post,false);
        }
#if TESTING
        if(Environment.GetEnvironmentVariable("YICHUANG_BOUNDARY_TEST")=="1")
            Console.WriteLine("boundary "+sequence+" "+begin+" "+start+" "+(start+data.Length)+" "+(start+data.Length+post));
#endif
        lastEnd=start+data.Length;
        return result;
    }
    void Accept(float[] data,int size){
        for(int i=0;i<size;){
            int n=Math.Min(size-i,Frame-used);Array.Copy(data,i,frame,used,n);i+=n;used+=n;
            if(used!=Frame)continue;
            used=0;
            int at=(int)(samples%recent.Length),part=Math.Min(Frame,recent.Length-at);
            Array.Copy(frame,0,recent,at,part);if(part<Frame)Array.Copy(frame,part,recent,0,Frame-part);
            if(microphone!=null)microphone.Process(frame,vad.IsSpeechDetected(),blocked,noise!=null&&noise.Active);
            samples+=Frame;vad.AcceptWaveform(frame);
            if(fastReplay?samples%(Frame*3)==0:meter.ElapsedMilliseconds>=85){
                double sum=0;foreach(float x in frame)sum+=x*x;
                int state=blocked?1:microphone==null?0:microphone.NoInput?2:microphone.Weak?3:0;
                string extra=microphone==null?"":" "+microphone.RawDb+" "+microphone.OutputDb+" "+microphone.Boost;
                if(noise!=null&&microphone!=null){
                    noise.Measure(recent,samples);
                    extra+=" "+(noise.Active?1:0)+" "+noise.Before+" "+noise.After+" "+noise.Probability;
                    if(state!=1&&samples<impactUntil&&!vad.IsSpeechDetected())state=4;
                }
                Console.WriteLine("level "+samples*1000/Rate+" "+(int)Math.Min(100,Math.Sqrt(sum/Frame)*460)+" "+(vad.IsSpeechDetected()&&!blocked?1:0)+" "+state+extra);meter.Restart();
            }
            Drain();if(recognizer!=null)Preview();
        }
    }
    void Flush(){if(used>0)Accept(new float[Frame-used],Frame-used);vad.Flush();Drain();}
    // Re-read the original ring, never the normalized first-pass buffer. Do not
    // wait for new samples, cross a previous turn or compete with queued audio.
    string ReviewWord(long start,int length,long boundary,long recovered,int paddedLength,string first,bool firstMixed){
        if(!reviewWords||hold||paused||length>Rate*42/10||length<Rate/12||ReviewPolicy.Token(first)==null)return null;
        if(!fastReplay&&Stopwatch.GetTimestamp()-CaptureTick(samples)>Stopwatch.Frequency/5)return null;
        long begin=Math.Min(recovered,Math.Max(boundary,start-Rate*2/5));
        long end=Math.Min(samples,Math.Max(recovered+paddedLength,start+length+Rate*36/100));
        if(begin<0||samples-begin>recent.Length||end<=begin)return null;
        // Anchor the second window at audible onset, leaving a consonant guard.
        double peak=0;
        for(long t=begin;t<end;t++)peak=Math.Max(peak,Math.Abs(recent[t%recent.Length]));
        long onsetAt=begin;
        while(onsetAt<end&&Math.Abs(recent[onsetAt%recent.Length])<peak*.01)onsetAt++;
        // A quiet prefix recovered beyond the standard window can be below
        // 1% of a later peak. Do not trim that prefix away on fallback.
        if(start-recovered<=microphone.PreRoll)
            begin=Math.Max(begin,Math.Min(start,onsetAt)-Rate/8);
        var audio=new float[(int)(end-begin)+Rate/3];
        for(int i=0;i<end-begin;i++)audio[i]=recent[(begin+i)%recent.Length];
        if(!firstMixed&&noise!=null)noise.Select(audio,begin,(int)(end-begin),true);
        string other=Decode(audio);
        return ReviewPolicy.Candidate(ReviewPolicy.Token(first),other);
    }
    void Drain(){
        while(!vad.IsEmpty()){

            var segment=vad.Front();var data=segment.Samples;long start=segment.Start;vad.Pop();
            long boundary=lastEnd;
            int selection;float[] raw;long begin;
            var padded=Padded(start,data,out selection,out raw,out begin);
            if(compare){
                if(comparisonRaw==null&&raw!=null&&selection>=0&&!stopping){
                    comparisonRaw=raw;comparisonClean=noise.CleanCopy(raw,begin);stopping=true;
                }
                continue;
            }
            if(selection<0)impactUntil=samples+Rate/2;
#if TESTING
            if(Environment.GetEnvironmentVariable("YICHUANG_NOISE_TEST")=="1")Console.WriteLine("selection "+selection);
#endif
            if(recognizer==null)continue;
            int paddedLength=padded.Length;
            if(selection>=0&&sense&&microphone!=null)padded=microphone.PadShort(padded);
            string text=selection<0?"":Decode(padded);
            if(text.Length>0){
                string extra=live?" "+sequence+" "+CaptureTick(start):"";
                string second=null;
                // A failed optional review must never drop a valid first pass.
                string token=reviewWords?ReviewPolicy.Token(text):null;
                bool eligible=reviewWords&&ReviewPolicy.Eligible(token,data.Length*1000L/Rate,strategy,contextEnabled&&start<englishUntil);
                if(reviewWords&&ReviewPolicy.EnglishLead(text))englishUntil=start+data.Length+Rate*8L;
                else if(!ReviewPolicy.IsMixed(token))englishUntil=0;
                bool independent=eligible&&reviewerId!=null&&!reviewFailed&&raw!=null;
                try{if(eligible&&!independent)second=ReviewWord(start,data.Length,boundary,begin,paddedLength,text,selection>0);}
                catch(InvalidOperationException){reviewWords=false;}
                if(second!=null)extra+=" "+Encode(second);
                Console.WriteLine("text "+start*1000/Rate+" "+Math.Min(samples,start+data.Length)*1000/Rate+" "+Encode(text)+extra);
                if(independent){
                    float[] wet=noise!=null&&(strategy==2||selection>0||ReviewPolicy.IsCommand(token)||string.Equals(token,"what",StringComparison.OrdinalIgnoreCase))?noise.CleanCopy(raw,begin):null;
                    microphone.PrepareSpeech(raw);if(wet!=null)microphone.PrepareSpeech(wet);
                    QueueReview(sequence,text,raw,wet);
                }
            }else if(live)Console.WriteLine("discard "+sequence+(selection<0?" impact":""));
            sequence++;previous="";onset=-1;
        }
    }
    // Keep the filter history and fractional phase across capture callbacks.
    readonly WdlResampler resampler=new WdlResampler();
    void Setup(int rate){if(noise!=null)noise.Reset(rate,samples+used,false);resampler.Reset();resampler.SetMode(true,2,false);resampler.SetFilterParms();resampler.SetFeedMode(true);resampler.SetRates(rate,Rate);}
    void ConvertRate(float[] data,int count,int channels,int rate){
        int frames=count/channels;if(frames==0)return;
        float[] buffer;int offset;resampler.ResamplePrepare(frames,1,out buffer,out offset);
        for(int i=0,k=0;i<frames;i++){
            float sum=0;for(int j=0;j<channels;j++)sum+=data[k++];buffer[offset+i]=sum/channels;
        }
        if(noise!=null)noise.Feed(buffer,offset,frames,samples+used,blocked);
        var output=new float[(int)Math.Ceiling(frames*(double)Rate/rate)+64];
        Accept(output,resampler.ResampleOut(output,0,frames,output.Length,1));
    }
    void FileAudio(string path){
        using(var reader=new MediaFoundationReader(path)){
            var audio=reader.ToSampleProvider();var f=audio.WaveFormat;Setup(f.SampleRate);
            var data=new float[(live?Math.Max(1,f.SampleRate/25):4096)*f.Channels];Console.WriteLine("ready "+(long)reader.TotalTime.TotalMilliseconds);
            long frames=0;clockOrigin=Stopwatch.GetTimestamp();
            while(!stopping){
                play.Wait();if(stopping)break;int n=audio.Read(data,0,data.Length);if(n==0)break;
                if(live&&!fastReplay){ // Test-only paced playback through the same VAD and recognizer.
                    frames+=n/f.Channels;
                    long wait=clockOrigin+frames*Stopwatch.Frequency/f.SampleRate-Stopwatch.GetTimestamp();
                    if(wait>0)Thread.Sleep((int)(wait*1000/Stopwatch.Frequency));
                }
                blocked=live&&SuppressPlayback();if(blocked)Array.Clear(data,0,n);
                ConvertRate(data,n,f.Channels,f.SampleRate);
            }
        }
    }
    static float[] ToFloat(byte[] bytes,WaveFormat f){
        var samples=new float[bytes.Length/(f.BitsPerSample/8)];
        if(f.BitsPerSample==32&&f.Encoding==WaveFormatEncoding.IeeeFloat)Buffer.BlockCopy(bytes,0,samples,0,bytes.Length);
        else if(f.BitsPerSample==16)for(int i=0;i<samples.Length;i++)samples[i]=BitConverter.ToInt16(bytes,i*2)/32768f;
        else if(f.BitsPerSample==32)for(int i=0;i<samples.Length;i++)samples[i]=BitConverter.ToInt32(bytes,i*4)/2147483648f;
        else if(f.BitsPerSample==24)for(int i=0,j=0;i<samples.Length;i++,j+=3)samples[i]=((bytes[j]<<8)|(bytes[j+1]<<16)|(bytes[j+2]<<24))/2147483648f;
        else throw new IOException("不支持该设备的采样格式，请改用 16 或 32 位音频。");
        return samples;
    }
    void Live(bool mic){
        do{
            play.Wait();if(stopping)break;
            if(mic)microphone.Reset();
            using(var chunks=new BlockingCollection<Tuple<byte[],long,bool>>(160))
            using(var device=mic?microphone.OpenDevice():null)
            using(WasapiCapture capture=mic?new WasapiCapture(device):new WasapiLoopbackCapture()){
                var f=capture.WaveFormat;Setup(f.SampleRate);Exception failure=null;
                capture.DataAvailable+=(s,e)=>{
                    if(e.BytesRecorded==0||paused||stopping)return;
                    // Keep the timeline running even when our own voice must not reach ASR.
                    bool mute=SuppressPlayback();var copy=new byte[e.BytesRecorded];if(!mute)Buffer.BlockCopy(e.Buffer,0,copy,0,e.BytesRecorded);
                    if(!chunks.TryAdd(Tuple.Create(copy,Stopwatch.GetTimestamp(),mute)))Interlocked.Exchange(ref failure,new IOException("识别速度跟不上播放，请切换到 Paraformer 后重试。"));
                };
                capture.RecordingStopped+=(s,e)=>{if(e.Exception!=null)Interlocked.Exchange(ref failure,e.Exception);chunks.CompleteAdding();};
                capture.StartRecording();Console.WriteLine("ready 0"+(mic?" "+Encode(device.FriendlyName):""));
                bool closing=false;
                var quiet=Stopwatch.StartNew();var silence=new float[Rate/10];long padded=0;
                var probeTimer=Stopwatch.StartNew();long nextWarning=1600;
                while(!chunks.IsCompleted){
                    if((recognizer==null||compare)&&probeTimer.ElapsedMilliseconds>=15000)stopping=true;
                    if((paused||stopping||failure!=null)&&!closing){closing=true;capture.StopRecording();}
                    Tuple<byte[],long,bool> chunk;
                    if(chunks.TryTake(out chunk,50)){
                        blocked=chunk.Item3;
                        var a=ToFloat(chunk.Item1,f);
                        clockOrigin=chunk.Item2-(samples+used)*Stopwatch.Frequency/Rate-(long)a.Length*Stopwatch.Frequency/f.Channels/f.SampleRate;
                        ConvertRate(a,a.Length,f.Channels,f.SampleRate);
                        quiet.Restart();padded=0;nextWarning=1600;
                    }else if(mic&&!closing&&quiet.ElapsedMilliseconds>=nextWarning){
                        // Report missing callbacks without advancing the capture clock.
                        Console.WriteLine("level "+samples*1000/Rate+" 0 0 2 -100 -100 0");
                        nextWarning=quiet.ElapsedMilliseconds+500;
                    }else if(!mic&&!closing&&quiet.ElapsedMilliseconds>=150){
                        // Some loopback devices send no silence. Wait out normal callback
                        // jitter, then catch up instead of appending a fixed delay per gap.
                        long elapsed=quiet.ElapsedMilliseconds*Rate/1000;
                        // Do not replay hours of padding after the computer wakes.
                        padded=Math.Max(padded,elapsed-Rate/2);
                        long missing=elapsed-padded;
                        while(missing>0){
                            int n=(int)Math.Min(silence.Length,missing);Accept(silence,n);padded+=n;missing-=n;
                        }
                    }
                }
                if(failure!=null)throw failure;
                if(!closing)throw new IOException("音频设备已断开，请检查所选设备后重新开始。");
                if(!stopping){Accept(new float[Rate/2],Rate/2);if(mic)lastEnd=samples;englishUntil=0;Console.WriteLine("paused");}
            }
        }while(!stopping);
    }
}
