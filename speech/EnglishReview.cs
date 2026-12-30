using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using SherpaOnnx;

// One private inference thread per microphone worker. No capture, UI, or
// translation callback ever waits for a Whisper load or a second decode.
partial class SpeechWorker {
    sealed class ReviewJob {
        internal int Id;
        internal string Heard;
        internal float[] Original,Filtered;
    }
    readonly BlockingCollection<ReviewJob> requests=new BlockingCollection<ReviewJob>(2);
    Thread reviewer;
    string reviewerId;
    volatile bool reviewFailed;
    int strategy;
    bool compare,contextEnabled;
    long englishUntil;
    float[] comparisonRaw,comparisonClean;
    void SetupReview(bool sense,bool diagnostic){
        compare=diagnostic;
        strategy=MicrophoneInput.Option("YICHUANG_REVIEW_MODE",1,2);
        contextEnabled=MicrophoneInput.Option("YICHUANG_REVIEW_CONTEXT",1,1)==1;
        if(!sense||!compare&&(!reviewWords||strategy==0))return;
        var id=Environment.GetEnvironmentVariable("YICHUANG_REVIEW_MODEL");
        var folder=Environment.GetEnvironmentVariable("YICHUANG_REVIEW_FOLDER");
        if((id!="base"&&id!="small")||string.IsNullOrEmpty(folder))return;
        try{
            // SenseVoice and Silero are already loaded. This private child uses
            // relative model names to support non-ASCII Windows profile paths.
            foreach(string suffix in new[]{"-encoder.int8.onnx","-decoder.int8.onnx","-tokens.txt"})
                if(!File.Exists(Path.Combine(folder,id+suffix)))throw new IOException();
            Directory.SetCurrentDirectory(folder);reviewerId=id;
        }catch(Exception){Console.WriteLine("review-unavailable");}
    }
    OfflineRecognizer LoadEnglish(){
        var c=new OfflineRecognizerConfig();
        c.ModelConfig.NumThreads=Math.Max(1,Math.Min(2,Environment.ProcessorCount/4));
        c.ModelConfig.Provider="cpu";
        c.ModelConfig.Whisper.Encoder=reviewerId+"-encoder.int8.onnx";
        c.ModelConfig.Whisper.Decoder=reviewerId+"-decoder.int8.onnx";
        c.ModelConfig.Whisper.Language="en";c.ModelConfig.Whisper.Task="transcribe";
        c.ModelConfig.Tokens=reviewerId+"-tokens.txt";
        return new OfflineRecognizer(c);
    }
    void RunReviews(){
        OfflineRecognizer english=null;
        try{
            int idle=90000;
#if TESTING
            if(Environment.GetEnvironmentVariable("YICHUANG_TEST_IDLE")=="1")idle=350;
#endif
            while(!requests.IsCompleted){
                ReviewJob job;
                if(!requests.TryTake(out job,idle)){
                    if(english!=null){
                        english.Dispose();english=null;
#if TESTING
                        if(!requests.IsCompleted&&idle==350)Console.WriteLine("review-idle");
#endif
                    }
                    continue;
                }
                if(english==null)english=LoadEnglish();
                string a=DecodeWith(english,job.Original);
                string b=job.Filtered==null?"":DecodeWith(english,job.Filtered);
                Console.WriteLine("review "+job.Id+" "+Encode(job.Heard)+" "+Encode(a)+" "+Encode(b));
                job=null;
            }
        }catch(Exception){reviewFailed=true;Console.WriteLine("review-unavailable");}
        finally{if(english!=null)english.Dispose();}
    }
    void QueueReview(int id,string text,float[] raw,float[] filtered){
        if(reviewer==null){reviewer=new Thread(RunReviews){IsBackground=true,Priority=ThreadPriority.BelowNormal};reviewer.Start();}
        // Prefer a recent completed phrase over an accumulating audio backlog.
        var job=new ReviewJob{Id=id,Heard=text,Original=raw,Filtered=filtered};
        if(!requests.TryAdd(job)){ReviewJob stale;requests.TryTake(out stale);requests.TryAdd(job);}
    }
    void CompleteReviews(){
        if(reviewer!=null){requests.CompleteAdding();reviewer.Join(fastReplay?30000:2500);}
        if(!compare||comparisonRaw==null)return;
        // Capture is closed before diagnostic inference begins. Never emit a
        // normal transcript packet; no translation, history or speech playback.
        var original=microphone.PadShort(comparisonRaw);
        var clean=comparisonClean==null?null:microphone.PadShort(comparisonClean);
        string a=Decode(original),b=clean==null?"":Decode(clean),c="",d="";
        if(reviewerId!=null){
            try{using(var english=LoadEnglish()){
                // PadShort can return a new array: normalize the unpadded Whisper input too.
                if(original!=comparisonRaw)microphone.PrepareSpeech(comparisonRaw);
                if(clean!=comparisonClean)microphone.PrepareSpeech(comparisonClean);
                c=DecodeWith(english,comparisonRaw);
                if(comparisonClean!=null)d=DecodeWith(english,comparisonClean);
            }}catch(Exception){Console.WriteLine("review-unavailable");}
        }
        Console.WriteLine("comparison "+Encode(a)+" "+Encode(b)+" "+Encode(c)+" "+Encode(d));
    }
}
