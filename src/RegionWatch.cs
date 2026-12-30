using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Yichuang {
// Compare a bounded luma/edge map instead of encoding every captured frame as PNG.
// No image similarity test is authoritative: a periodic OCR pass catches small edits.
internal sealed class RegionFrame {
    internal byte[] Map,Png;
    internal bool Quiet;
    internal static byte[] Fingerprint(Bitmap bitmap){
        int width=bitmap.Width,height=bitmap.Height;
        int dx=Math.Max(1,(width+639)/640),dy=Math.Max(1,(height+239)/240);
        int stride=(width+dx-1)/dx;
        var result=new byte[stride*((height+dy-1)/dy)];
        var data=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
        try{
            var row=new byte[width*4];int k=0;
            for(int y=0;y<height;y+=dy){
                Marshal.Copy(IntPtr.Add(data.Scan0,data.Stride*y),row,0,row.Length);
                for(int x=0;x<row.Length;x+=dx*4)result[k++]=(byte)((row[x]*29+row[x+1]*150+row[x+2]*77)>>8);
            }
        }finally{bitmap.UnlockBits(data);}
        for(int i=result.Length-1;i>=0;i--){
            int level=result[i],edge=Math.Max(i%stride==0?0:Math.Abs(level-result[i-1]),i<stride?0:Math.Abs(level-result[i-stride]));
            result[i]=(byte)((level>>4)|(Math.Min(15,edge/12)<<4));
        }
        return result;
    }
    internal static bool Changed(byte[] before,byte[] after){
        if(before==null||before.Length!=after.Length)return true;
        int edges=0,light=0,brightStrokes=0;
        for(int i=0;i<after.Length;i++){
            int a=before[i],b=after[i];
            if(Math.Abs((a>>4)-(b>>4))>=4)edges++;
            if(Math.Abs((a&15)-(b&15))>=3)light++;
            // White subtitle strokes on a dark outline often stay fixed even
            // when the background moves. Changed strokes get priority.
            bool was=(a&15)>=13&&(a>>4)>=7,now=(b&15)>=13&&(b>>4)>=7;
            if(was!=now&&++brightStrokes>=4)return true;
        }
        return edges>=Math.Max(5,after.Length/3500)||light>=Math.Max(8,after.Length/100);
    }
    internal static RegionFrame Sample(Rectangle area,byte[] last,bool force,CancellationToken token){
        token.ThrowIfCancellationRequested();
        using(var image=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb)){
            using(var g=Graphics.FromImage(image))g.CopyFromScreen(area.Location,Point.Empty,area.Size);
            var frame=new RegionFrame{Map=Fingerprint(image)};
            frame.Quiet=!Changed(last,frame.Map);
            if(force||!frame.Quiet){
                token.ThrowIfCancellationRequested();
                using(var mem=new MemoryStream()){image.Save(mem,ImageFormat.Png);frame.Png=mem.ToArray();}
            }
            return frame;
        }
    }
}
public partial class Desktop {
    // Each stage runs on the dispatcher except for expensive capture, OCR and
    // inference. Each has only ONE replaceable pending item, never a growing queue.
    sealed class WatchRun {
        internal Rectangle Area;
        internal CancellationTokenSource Life;
        internal CancellationToken Token;
        internal int Period,Revision,Misses,Idle;
        internal bool OcrBusy,Translating,Recheck,VisibleValid;
        internal string Language,Target,Previous,Current,Queued,VisibleRaw,VisibleText;
        internal RegionFrame Pending;
        internal Task Recognition=Task.FromResult(0),Translation=Task.FromResult(0);
        internal DateTime LastGood=DateTime.UtcNow,LastEnhance=DateTime.MinValue;
        internal ModelProfile Model;
#if TESTING
        internal Func<string,Task<string>> SimulatedTranslation;
#endif
    }
    WatchRun watchRun;
    bool watchingPaused,watchLocked,watchValid;
    Rectangle watchArea;
    string watchRaw,watchText,watchPrevious,watchPreviousRaw;
    bool ActiveWatch(WatchRun run){return run==watchRun&&!run.Token.IsCancellationRequested&&!quitting;}
    static string WatchKeyText(string text){return Regex.Replace(text.Trim(),@"\s+"," ");}
    void CancelWatchRun(){
        var run=watchRun;watchRun=null;
        if(run!=null)run.Life.Cancel();
    }
    void RestartWatch(){
        CancelWatchRun();
        if(region==null||watchingPaused||selecting||quitting)return;
        var life=CancellationTokenSource.CreateLinkedTokenSource(region.Token);
        var run=watchRun=new WatchRun{Area=watchArea,Life=life,Token=life.Token,Model=Scene(WatchScene),Language=Vision.Language,Target=Target,Period=(int)Get<System.Windows.Controls.Slider>("Interval").Value};
        RunWatch(run);
    }
    async void RunWatch(WatchRun run){
        byte[] last=null;var clock=Stopwatch.StartNew();long checkedAt=-10000;
        try{
            while(ActiveWatch(run)){
                if(!MatchesScreen(currentArea))throw new IOException("屏幕布局已变化，请重新框选。");
                long start=clock.ElapsedMilliseconds;
                bool force=run.Recheck||start-checkedAt>=Math.Max(1400,run.Period*2);
                run.Recheck=false;
                var frame=await Task.Run(()=>RegionFrame.Sample(run.Area,last,force,run.Token),run.Token);
                if(!ActiveWatch(run))break;
                run.Idle=frame.Quiet?Math.Min(16,run.Idle+1):0;
                if(frame.Png!=null){
                    last=frame.Map;checkedAt=start;run.Pending=frame;
                    if(!run.OcrBusy)run.Recognition=RecognizeWatch(run);
                }
                int interval=run.Idle<4?run.Period:Math.Max(run.Period,Math.Min(1200,run.Period*(1+run.Idle/4)));
                await Task.Delay((int)Math.Max(20,interval-(clock.ElapsedMilliseconds-start)),run.Token);
            }
        }catch(OperationCanceledException){}catch(Exception ex){FailWatch(run,ex);}
        try{await run.Recognition;await run.Translation;}finally{run.Life.Dispose();}
    }
    void FailWatch(WatchRun run,Exception ex){
        if(!ActiveWatch(run))return;
        StopWatch();Notice("区域翻译已停止："+ex.Message);
    }
    async Task RecognizeWatch(WatchRun run){
        run.OcrBusy=true;
        try{
            while(ActiveWatch(run)&&run.Pending!=null){
                var frame=run.Pending;run.Pending=null;
                bool retry=frame.Quiet&&run.Period>=300&&(DateTime.UtcNow-run.LastEnhance).TotalSeconds>=4;
                var result=await LocalOcr.Read(frame.Png,run.Language,false,retry,run.Token,true);
                if(!ActiveWatch(run))return;
                if(retry)run.LastEnhance=DateTime.UtcNow;
                string raw=WatchKeyText(Vision.JoinLines(result.Text));
                if(raw.Length==0||result.Uncertain){
                    run.Previous=null;
                    if(++run.Misses==1){run.Recheck=true;continue;}
                    if((DateTime.UtcNow-run.LastGood).TotalMilliseconds<750){run.Recheck=true;continue;}
                    run.Queued=run.Current=run.Previous=null;run.Revision++;
                    PublishWatch(run,raw,raw.Length==0?"":"待核对 · "+raw,false);continue;
                }
                run.Misses=0;run.LastGood=DateTime.UtcNow;
                // Ignore whitespace noise only. Never merge numbers, negations or punctuation.
                if(run.Current==raw){run.Previous=raw;continue;}
                if(run.Period>=600&&run.Previous!=raw){run.Previous=raw;run.Recheck=true;run.Idle=0;continue;}
                run.Previous=run.Current=raw;run.Revision++;
                if(watchStyle.Display==2){PublishWatch(run,raw,null,true);continue;}
                run.Queued=raw;
                if(!run.Translating)run.Translation=TranslateWatch(run);
            }
        }catch(OperationCanceledException){}catch(Exception ex){FailWatch(run,ex);}
        finally{run.OcrBusy=false;}
    }
    async Task TranslateWatch(WatchRun run){
        run.Translating=true;
        try{
            while(ActiveWatch(run)&&run.Queued!=null){
                string raw=run.Queued;int revision=run.Revision;run.Queued=null;
                string result;bool ok=true;
                try{
#if TESTING
                    if(run.SimulatedTranslation!=null)result=await run.SimulatedTranslation(raw);else
#endif
                    result=await engine.Translate(raw,run.Target,1,run.Token,profile:run.Model,scoped:true);
                }
                catch(Engine.QualityWarning){result="待核对 · "+raw;ok=false;}
                catch(Engine.IncompleteLocalTranslation){result="待核对 · "+raw;ok=false;}
                if(ActiveWatch(run)&&run.Revision==revision)PublishWatch(run,raw,result,ok);
            }
        }catch(OperationCanceledException){}catch(Exception ex){FailWatch(run,ex);}
        finally{run.Translating=false;}
    }
    void PublishWatch(WatchRun run,string raw,string text,bool ok){
        if(!ActiveWatch(run))return;
        if(run.VisibleRaw==raw&&run.VisibleText==text)return;
        run.VisibleRaw=raw;run.VisibleText=text;
        run.VisibleValid=ok;
        if(!watchLocked)DisplayWatch(raw,text,ok);
    }
    void DisplayWatch(string raw,string text,bool ok){
        if(watchValid&&watchRaw!=raw){
            watchPrevious=watchText;watchPreviousRaw=watchRaw;
        }
        watchRaw=raw;watchText=text;watchValid=ok;RenderWatch();
    }
    void PauseWatch(){
        if(region==null)return;
        watchingPaused=!watchingPaused;RestartWatch();RenderWatch();UpdateScreenActions();
    }
    void LockWatch(){
        watchLocked=!watchLocked;
        if(!watchLocked&&watchRun!=null&&watchRun.VisibleRaw!=null)DisplayWatch(watchRun.VisibleRaw,watchRun.VisibleText,watchRun.VisibleValid);
        else RenderWatch();
    }
    void StopWatch(){
        CancelWatchRun();
        if(region!=null){region.Cancel();region.Dispose();region=null;}
        CloseWatchOverlay();watchingPaused=watchLocked=watchValid=false;watchRaw=watchText=watchPrevious=watchPreviousRaw=null;
        UpdateScreenActions();
    }
    bool WatchAllowed(int display){return display==2||AllowCloud(Scene(WatchScene),"实时字幕");}
    void BeginWatch(Rectangle area){
        if(quitting||!ValidArea(area)){Notice("原选区已超出可用屏幕，请重新框选。");return;}
        if(!WatchAllowed(watchStyle.Display))return;
        if(region!=null)StopWatch();
        if(w.IsVisible)w.Hide();
        watchArea=area;RememberArea(area);region=new CancellationTokenSource();
        try{CreateWatchOverlay();UpdateScreenActions();RestartWatch();}
        catch(Exception ex){StopWatch();Notice(ex.Message);}
    }
}
}
