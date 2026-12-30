using System;
using System.Diagnostics;
class NoiseCheck {
    static int Main(string[] args){
        const int rate=16000;
        using(var filter=new NoiseFilter(1,true)){
            var data=new float[rate];var r=new Random(17);int hits=0;
            var sw=new Stopwatch();long worst=0;
            var proc=Process.GetCurrentProcess();var cpu=proc.TotalProcessorTime;
            filter.Reset(rate,0,false);
            for(int test=0;test<100;test++){
                double hz=100+test*9,tau=.014+.012*(test%6);
                for(int i=0;i<data.Length;i++){
                    double t=(i-3680-test%157)/(double)rate;
                    data[i]=(float)((r.NextDouble()-.5)*.0004+(t<0?0:Math.Exp(-t/tau)*(.31*Math.Sin(hz*6.283*t)+.125*Math.Sin(hz*13*t)+.09*Math.Sin(hz*22*t))));
                }
                for(int i=0;i<rate;i+=640){
                    long before=sw.ElapsedTicks;sw.Start();filter.Feed(data,i,640,test*rate+i,false);sw.Stop();
                    worst=Math.Max(worst,sw.ElapsedTicks-before);
                }
                int selection=filter.Select(data,test*rate,rate,false);
                if(selection==-1)hits++;
            }
            Console.WriteLine("100s, 100 isolated impulse windows, {0} rejected, CPU {1}ms, filter elapsed {2}ms, max/40ms {3:F2}ms",hits,(proc.TotalProcessorTime-cpu).TotalMilliseconds,sw.ElapsedMilliseconds,worst*1000.0/Stopwatch.Frequency);
            if(!filter.Active||hits<40)return 1;
            filter.Feed(data,0,rate,rate*100,true);
            if(filter.Active||filter.Select(data,rate*100,rate,false)!=0)return 2;
            filter.Feed(data,0,rate,rate*101,false);
            if(!filter.Active||filter.Select(data,rate*100,rate,false)!=0)return 3;
        }
        return 0;
    }
}
