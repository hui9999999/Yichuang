using System;
using System.IO;
using NAudio.CoreAudioApi;
using SherpaOnnx;

// One instance per microphone stream. Never applied to file/loopback samples.
internal sealed class MicrophoneInput {
    readonly int profile;
    readonly double maxBoost;
    readonly string endpoint;
    internal bool Enhanced { get { return profile!=3; } }
    internal readonly int PreRoll;
    internal int RawDb,OutputDb,Boost;
    internal bool NoInput,Weak;
    double floor,minimum,envelope,gain;
    int frames,quiet,rest;
    bool initialized;
    internal static int Option(string name,int fallback,int max){
        int value;
        return int.TryParse(Environment.GetEnvironmentVariable(name),out value)&&value>=0&&value<=max?value:fallback;
    }
    internal MicrophoneInput(ref VadModelConfig config){
        profile=Option("YICHUANG_MIC_MODE",0,3);
        endpoint=Environment.GetEnvironmentVariable("YICHUANG_MIC_DEVICE");
        int sensitivity=Option("YICHUANG_MIC_SENS",50,100);
        maxBoost=Option("YICHUANG_MIC_AGC",1,1)==0||!Enhanced?0:profile==1?32:profile==2?12:24;
        if(Enhanced){
            config.SileroVad.Threshold=(profile==1?.34f:profile==2?.58f:.42f)+(50-sensitivity)*.003f;
            config.SileroVad.MinSpeechDuration=profile==1?.096f:profile==2?.18f:.116f;
        }
        PreRoll=(int)Math.Round(16000*(.38-config.SileroVad.MinSpeechDuration));
        Reset();
    }
    internal MMDevice OpenDevice(){
        using(var devices=new MMDeviceEnumerator()){
            if(string.IsNullOrEmpty(endpoint))return devices.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Console);
            foreach(var device in devices.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active)){
                if(string.Equals(device.ID,endpoint,StringComparison.OrdinalIgnoreCase))return device;
                device.Dispose();
            }
        }
        throw new IOException("所选麦克风不可用，请在收音设置中重新选择设备。");
    }
    // ASR sees a single gain for the whole utterance, not frame-by-frame
    // compression. This preserves consonants relative to louder vowels.
    internal void PrepareSpeech(float[] samples){
        if(maxBoost==0)return;
        double peak=0;
        foreach(float x in samples)peak=Math.Max(peak,Math.Abs(x));
        if(peak>=.24||peak<.00004)return;
        double scale=Math.Min(.48/peak,Math.Pow(10,maxBoost/20));
        for(int i=0;i<samples.Length;i++)samples[i]=(float)(samples[i]*scale);
    }
    // A detector may start at the loud vowel of the second syllable. Look
    // back only through connected activity in the unmodified 16 kHz ring.
    // Never use this to create a turn: Silero must already have found speech.
    internal long RecoverStart(float[] ring,long start,long limit,long normal){
        if(profile>=2||normal<=limit)return normal;
        const int step=320; // 20 ms
        long oldest=Math.Max(limit,start-12800),first=start;
        // The room tone before a quiet consonant may be much lower than
        // the AGC estimate by the time a whole sentence has finished.
        double baseline=double.MaxValue;
        for(long at=start-4*step;at>=oldest;at-=4*step){
            double sum=0;
            for(int j=0;j<4*step;j++){
                double x=ring[(at+j)%ring.Length];sum+=x*x;
            }
            baseline=Math.Min(baseline,sum/4);
        }
        double gate=Math.Max(1.6e-9*step,baseline*4); // -88 dBFS or 6 dB above local floor
        int gap=0,run=0;
        for(long at=start-step;at>=oldest;at-=step){
            double sum=0,peak=0;
            for(int j=0;j<step;j++){
                double x=ring[(at+j)%ring.Length];sum+=x*x;peak=Math.Max(peak,Math.Abs(x));
            }
            // An isolated spike or loud preceding event is not a quiet lead-in.
            if(peak>.12||(peak*peak*step>sum*70&&peak>.009))break;
            if(sum<gate){run=0;if(++gap>=10)break;continue;}
            gap=0;
            if(++run>=3)first=at;
        }
        return first==start?normal:Math.Min(normal,Math.Max(oldest,first-1600));
    }
    // VAD has already buffered its end-of-speech confirmation. Keep the
    // quiet tail if it runs into the 250 ms cut, without delaying delivery.
    internal int RecoverTail(float[] ring,long end,int post,long available){
        if(profile>=2||available<=post||post<4000)return post;
        int limit=(int)Math.Min(available,6400);
        double energy=0,peak=0,last=0;
        for(int i=post-960;i<post;i++){
            double x=ring[(end+i)%ring.Length];energy+=x*x;peak=Math.Max(peak,Math.Abs(x));
            if(i>=post-320)last+=x*x;
        }
        if(peak>=.12||energy<960*1.6e-9||last*6>=energy)return post;
        // Do not pull in a separate loud onset after the quiet consonant.
        double ceiling=Math.Min(.12,Math.Max(.002,peak*5));
        double after=0;
        for(int i=post;i<limit;i++){
            double x=ring[(end+i)%ring.Length];
            if(Math.Abs(x)>ceiling)return post;
            after+=x*x;
        }
        // Steady room noise without a decaying tail is not extra speech.
        return energy*(limit-post)>after*960*1.5?limit:post;
    }
    // Short recognizer inputs are sensitive to the arbitrary phase of the
    // 32 ms VAD frames. Supply stable context without waiting, trimming raw
    // samples, changing timestamps or feeding synthetic silence to the VAD.
    internal float[] PadShort(float[] audio){
        if(profile>=2||audio.Length>16000*2)return audio;
        double peak=0;
        foreach(float x in audio)peak=Math.Max(peak,Math.Abs(x));
        // Leave normal-volume utterances on their existing decoding path.
        if(peak<.0001||peak>=.12)return audio;
        double edge=Math.Max(1.0/32768,peak*.006);
        int a=0,b=audio.Length;
        while(a<b&&Math.Abs(audio[a])<=edge)a++;
        while(b>a&&Math.Abs(audio[b-1])<=edge)b--;
        if(b-a>16000||b<=a)return audio;
        int left=Math.Max(0,6400-a),right=Math.Max(0,5760-(audio.Length-b));
        if(left+right==0)return audio;
        var result=new float[audio.Length+left+right];
        Array.Copy(audio,0,result,left,audio.Length);
        return result;
    }
    internal void Reset(){
        initialized=false;floor=-66;minimum=0;frames=quiet=rest=0;envelope=-100;gain=1;Weak=NoInput=false;
    }
    static double Db(double energy,int length){return 10*Math.Log10(Math.Max(1e-10,energy/length));}
    // 32 ms frames. The floor follows quiet intervals, not a running speech average.
    // Cap gain on stationary noise and never learn from playback suppression zeros.
    internal void Process(float[] frame,bool speaking,bool blocked,bool guard){
        double energy=0,peak=0;
        foreach(double x in frame){energy+=x*x;peak=Math.Max(peak,Math.Abs(x));}
        double db=Db(energy,frame.Length);
        RawDb=OutputDb=(int)Math.Round(db);Boost=0;
        if(blocked){quiet=rest=0;NoInput=Weak=false;return;}
        quiet=peak<.00004?quiet+1:0;NoInput=quiet>=47;
        // An isolated high-crest click should not raise the gain or change
        // the learned floor. Keep the actual samples for Silero and ASR.
        if(guard&&!speaking&&peak>.009&&peak*peak*frame.Length>energy*70&&db>floor+10){Weak=false;return;}
        // A gated microphone may return exact digital silence. Ignoring every
        // such frame lets the last loud syllable become the estimated floor.
        // Re-arm only after sustained quiet; playback suppression exited above.
        if(profile<2){
            rest=(db<=floor+3||db<-85)?rest+1:0;
            if(rest>=6)envelope=db;
            if(rest==12&&db<-60&&quiet==0){
                // Include very quiet non-zero room tone as well as hard gates.
                // Never raise the gain limit or change the Silero threshold.
                floor=Math.Min(floor,Math.Max(-78,db));
            }
            if(quiet==12){
                // Silence is not a measurement of the next room's noise.
                // Cap the stale floor, but do not assume a noiseless room.
                initialized=true;floor=-74;minimum=0;frames=0;
            }
        }
        if(!initialized&&db>-90){floor=Math.Max(-84,Math.Min(-56,db-1));initialized=true;}
        if(!speaking&&db>-94)minimum=Math.Min(minimum,db);
        if(++frames==16){
            if(minimum<0){
                double estimate=Math.Min(-34,minimum);
                floor+=Math.Min(8,(estimate-floor)*(estimate<floor?.75:.45));
            }
            minimum=0;frames=0;
        }
        envelope=Math.Max(db,envelope-.9);
        Weak=envelope<-42&&envelope>floor+4&&envelope>-84;
        if(maxBoost==0)return;
        // Keep natural loudness above -24 dBFS. A sustained floor must not get
        // the same boost as a syllable, even in the high sensitivity preset.
        double contrast=Math.Max(0,Math.Min(1,(envelope-floor-(profile==2?6:2))/10));
        double target=Math.Max(0,Math.Min(maxBoost,-24-envelope))*contrast;
        if(envelope<-84||quiet>=6)target=0;
        double wanted=Math.Pow(10,target/20);
        double next=gain+(wanted-gain)*(wanted<gain?.76:.48);
        // Apply a peak ceiling immediately on a sudden shout; interpolate other
        // gain changes to avoid discontinuities between adjacent frames.
        double ceiling=peak>0?Math.Max(1,.92/peak):double.MaxValue;
        double start=Math.Min(gain,ceiling);next=Math.Min(next,ceiling);
        energy=0;
        for(int i=0;i<frame.Length;i++){
            double x=frame[i]*(start+(next-start)*(i+1)/frame.Length);
            if(Math.Abs(x)>.92)x=Math.Sign(x)*(.92+.08*Math.Tanh((Math.Abs(x)-.92)/.08));
            frame[i]=(float)x;energy+=x*x;
        }
        gain=next;OutputDb=(int)Math.Round(Db(energy,frame.Length));Boost=Math.Max(0,OutputDb-RawDb);
    }
}
