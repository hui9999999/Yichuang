using System;
using System.Threading;

namespace Yichuang {
// The two local renderers both produce PCM16 with a fixed 44-byte WAV header.
// Keep the sample clock and stereo phase intact: choose one splice for all channels.
internal static class ReadTempo {
    internal static byte[] Process(byte[] wav,double speed,int volume,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        if(Math.Abs(speed-1)<0.0001&&volume==100)return wav;
        int channels=BitConverter.ToInt16(wav,22),rate=BitConverter.ToInt32(wav,24);
        int frames=(wav.Length-44)/(channels*2);
        var samples=new short[frames*channels];Buffer.BlockCopy(wav,44,samples,0,samples.Length*2);
        if(Math.Abs(speed-1)>=0.0001)samples=Stretch(samples,channels,rate,speed,ct);
        if(volume!=100)for(int i=0;i<samples.Length;i++)samples[i]=(short)(samples[i]*volume/100);
        int bytes=samples.Length*2;
        var result=new byte[44+bytes];Buffer.BlockCopy(wav,0,result,0,44);
        Buffer.BlockCopy(BitConverter.GetBytes(bytes+36),0,result,4,4);
        Buffer.BlockCopy(BitConverter.GetBytes(bytes),0,result,40,4);
        Buffer.BlockCopy(samples,0,result,44,bytes);return result;
    }
    // Waveform similarity overlap-add. Search around an absolute time grid, not
    // the last winning offset, so that periodic sounds can't accumulate drift.
    static short[] Stretch(short[] input,int channels,int rate,double speed,CancellationToken ct){
        int n=input.Length/channels, count=(int)Math.Round(n/speed);
        int hop=rate/50, blend=rate/100, radius=rate*8/1000;
        if(Math.Min(count,n)<2*hop+blend)return input;
        var output=new short[count*channels];
        Array.Copy(input,output,(hop+blend)*channels);
        for(int pos=hop;pos<count-blend;pos+=hop){
            ct.ThrowIfCancellationRequested();
            int length=Math.Min(count-pos,hop+blend);
            int center=Math.Min(n-length,(int)Math.Round(pos*speed));
            int lo=Math.Max(0,center-radius),hi=Math.Min(n-length,center+radius);
            int start=center;double best=double.NegativeInfinity;
            for(int pass=0;pass<2;pass++){
                int step=pass==0?5:1;
                if(pass==1){lo=Math.Max(lo,start-4);hi=Math.Min(hi,start+4);}
                for(int offset=lo;offset<=hi;offset+=step){
                    double cross=0,power=0;
                    for(int j=0;j<blend;j+=4){
                        double x=input[(offset+j)*channels];
                        cross+=x*output[(pos+j)*channels];power+=x*x;
                    }
                    double score=cross/Math.Sqrt(1+power);
                    if(score>best||score==best&&Math.Abs(offset-center)<Math.Abs(start-center)){best=score;start=offset;}
                }
            }
            for(int j=0;j<blend*channels;j++){
                int a=pos*channels+j,weight=j/channels;
                output[a]=(short)((output[a]*(blend-weight)+input[start*channels+j]*weight)/blend);
            }
            Array.Copy(input,(start+blend)*channels,output,(pos+blend)*channels,(length-blend)*channels);
        }
        return output;
    }
}
}
