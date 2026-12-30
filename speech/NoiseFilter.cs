using System;
using System.Runtime.InteropServices;
using NAudio.Dsp;

// Side chain only: never delay the raw 16 kHz detector clock to wait for RNNoise.
// Timestamps index the same 20 s rolling window as SpeechWorker.recent.
internal sealed class NoiseFilter : IDisposable {
    const int Block=480, Step=160, Capacity=16000*20;
    const string Library="rnnoise.dll";
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr rnnoise_create(IntPtr model);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern int rnnoise_get_frame_size();
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern float rnnoise_process_frame(IntPtr state,[Out] float[] output,[In] float[] input);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern void rnnoise_destroy(IntPtr state);
    readonly WdlResampler up=new WdlResampler(),down=new WdlResampler();
    readonly float[] input=new float[Block],output=new float[Block],mono=new float[Step+8];
    readonly float[] clean=new float[Capacity],confidence=new float[Capacity/Step];
    float[] converted=new float[0];
    readonly int mode;
    readonly bool protect;
    IntPtr state;
    int used,sourceRate;
    long begin,ready;
    bool muted,failed;
    internal bool Active { get { return state!=IntPtr.Zero; } }
    internal int Before=-100,After=-100,Probability;
    internal NoiseFilter(int mode,bool protect){this.mode=mode;this.protect=protect;}
    public void Dispose(){
        if(!Active)return;
        try{rnnoise_destroy(state);}catch(EntryPointNotFoundException){failed=true;}
        state=IntPtr.Zero;
    }
    static void Init(WdlResampler filter,int from,int to){
        filter.Reset();filter.SetMode(true,2,false);filter.SetFilterParms();filter.SetFeedMode(true);filter.SetRates(from,to);
    }
    internal void Reset(int rate,long position,bool mute){
        Dispose();sourceRate=rate;muted=mute;used=0;begin=position;
        // v0.2: one delayed spectrum and one overlap-add frame. Skip both.
        ready=begin-2*Step;Before=After=-100;Probability=0;
        if(failed||mute)return;
        if(!System.IO.File.Exists(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Library))){failed=true;return;}
        Init(up,rate,48000);Init(down,48000,16000);
        try{
            state=rnnoise_create(IntPtr.Zero);
            if(!Active||rnnoise_get_frame_size()!=Block){Dispose();failed=true;}
        }catch(DllNotFoundException){failed=true;}
        catch(BadImageFormatException){failed=true;}
        catch(EntryPointNotFoundException){failed=true;Dispose();}
    }
    internal void Feed(float[] data,int offset,int count,long position,bool mute){
        if(mute!=muted)Reset(sourceRate,position,mute);
        if(!Active)return;
        if(sourceRate!=48000){
            float[] buffer;int at;up.ResamplePrepare(count,1,out buffer,out at);
            Array.Copy(data,offset,buffer,at,count);
            int need=(int)Math.Ceiling(count*48000.0/sourceRate)+64;
            if(converted.Length<need)converted=new float[need];
            count=up.ResampleOut(converted,0,count,converted.Length,1);data=converted;offset=0;
        }
        for(int i=0;i<count;i++){
            float x=data[offset+i];input[used++]=float.IsNaN(x)?0:Math.Max(-32768,Math.Min(32767,x*32768));
            if(used<Block)continue;
            used=0;
            float prob;
            try{prob=rnnoise_process_frame(state,output,input);}
            catch(EntryPointNotFoundException){failed=true;Dispose();return;}
            float[] dst;int start;down.ResamplePrepare(Block,1,out dst,out start);
            for(int j=0;j<Block;j++)dst[start+j]=output[j]/32768f;
            int n=down.ResampleOut(mono,0,Block,mono.Length,1);
            for(int j=0;j<n;j++,ready++){
                if(ready<begin)continue;
                if(float.IsNaN(mono[j])||float.IsInfinity(mono[j])){failed=true;Dispose();return;}
                clean[ready%Capacity]=Math.Max(-1,Math.Min(1,mono[j]));
                confidence[(ready%Capacity)/Step]=prob;
            }
        }
    }
    static int Db(double energy,int n){return (int)Math.Round(10*Math.Log10(Math.Max(1e-10,energy/n)));}
    internal void Measure(float[] raw,long end){
        end=Math.Min(end,ready);long start=Math.Max(begin,end-1600);
        if(!Active||end<=start)return;
        double a=0,b=0;float p=0;
        for(long t=start;t<end;t++){
            int i=(int)(t%Capacity);a+=raw[i]*raw[i];b+=clean[i]*clean[i];p=Math.Max(p,confidence[i/Step]);
        }
        Before=Db(a,(int)(end-start));After=Db(b,(int)(end-start));Probability=(int)Math.Round(p*100);
    }
    // Preserve original padding and the aligned tail if RNNoise is still
    // waiting for lookahead. Diagnostics compare the fully wet branch.
    internal float[] CleanCopy(float[] audio,long start){
        if(!Active||start<begin||start<ready-Capacity||ready<=start)return null;
        var copy=(float[])audio.Clone();
        for(int j=0;j<copy.Length&&start+j<ready;j++)copy[j]=clean[(start+j)%Capacity];
        return copy;
    }
    // A ringing case can sound pitched enough to fool both neural detectors.
    // Require a steep attack, monotone decay and no second syllable, including
    // quiet activity outside the decay. Never cut a fixed interval after a hit.
    readonly double[] energy=new double[200];
    bool IsolatedDecay(int top,int size,bool suppressed){
        if(top<3||size-top<18)return false;
        double max=energy[top],prior=Math.Max(energy[top-3],energy[top-2]);
        if(prior>max*.004||energy[top-1]>max*.7)return false;
        double floor=Math.Max(0.000001,Math.Min(max*.0008,prior*6));
        for(int i=0;i<top-1;i++)if(energy[i]>floor)return false;
        int falling=0;double last=max;
        for(int i=top+1;i<size;i++){
            double current=energy[i];
            if(current<=floor){
                for(int j=i+1;j<size;j++)if(energy[j]>floor)return false;
                break;
            }
            if(current>last*1.35)return false;
            if(current<last*.90)falling++;
            last=current;
        }
        if(suppressed)return true;
        return falling>=4&&energy[top+3]<max*.58&&energy[top+8]<max*.14&&energy[top+16]<max*.025;
    }
    // Evaluate a whole utterance, not a single noisy frame.
    // Return -1 for an impact, 0 for the original, 1 for a protected wet/dry mix.
    internal int Select(float[] audio,long start,int count,bool alternative){
        if(!Active||start<begin||start<ready-Capacity)return 0;
        int n=(int)Math.Min(count,ready-start);
        if(n<Step*6)return 0;
        double raw=0,wet=0,peak=0,peakEnergy=0;
        int noise=0,voice=0,top=0;
        for(int k=0;k+Step<=n;k+=Step){
            double a=0,b=0;
            for(int j=k;j<k+Step;j++){
                double x=audio[j],y=clean[(start+j)%Capacity];
                peak=Math.Max(peak,Math.Abs(x));a+=x*x;b+=y*y;
            }
            raw+=a;wet+=b;
            if(k/Step<energy.Length)energy[k/Step]=a;
            if(a>peakEnergy){top=k/Step;peakEnergy=a;}
            float p=confidence[((start+k+Step/2)%Capacity)/Step];
            if(p>.35f)voice++;
            if(a>Step*.000001&&p<.18f&&b<a*.12)noise++;
        }
        if(peak<.0001||raw<=0)return 0;
        bool suppressed=voice<2&&wet<raw*.035;
        if(n/Step<=energy.Length&&peak>.009&&peakEnergy>raw*(suppressed?.17:.22)&&IsolatedDecay(top,n/Step,suppressed))return -1;
        // Auto stays bit-identical to the original in quiet conditions. A short
        // second pass can still consult the other channel without replacing text.
        bool quiet=noise<10||noise*Step<n*.08;
        if(quiet&&!alternative&&(mode==1||protect))return 0;
        if(wet<raw*.0001&&protect)return 0;
        double weight=mode==3?.96:mode==2?.78:.66;
        if(protect&&(peak<.035||voice<5||wet<raw*.05))weight=Math.Min(weight,.28);
        for(int j=0;j<n;j++){
            double fade=Math.Min(1,Math.Min(j,n-1-j)/160.0);
            audio[j]+=(float)(fade*weight*(clean[(start+j)%Capacity]-audio[j]));
        }
        return 1;
    }
}
