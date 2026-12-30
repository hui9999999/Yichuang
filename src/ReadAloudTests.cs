#if TESTING
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
namespace Yichuang {
public partial class Desktop {
    internal void ReadUiTest(string path){
        w.ShowInTaskbar=false;w.ShowActivated=false;w.Opacity=0;w.Left=-5000;w.Top=-5000;w.WindowStartupLocation=WindowStartupLocation.Manual;
        w.Loaded+=async(o,e)=>{
            try{
                superTerms=true;readFolder=Path.GetFullPath(path);
                if(Directory.Exists(Path.Combine(readFolder,"Supertonic-3"))){superFolder=Path.Combine(readFolder,"Supertonic-3");readFolder=Path.Combine(readFolder,"MOSS-TTS-Nano");}Label("ReadMessage","");ReadControls();
                var t=new NanoTokenizer(Path.Combine(readFolder,"tokenizer.model"));
                var config=new JavaScriptSerializer().Deserialize<MossNano.Manifest>(File.ReadAllText(Path.Combine(readFolder,"browser_poc_manifest.json")));
                foreach(var sample in config.text_samples)if(!sample.text_token_ids.SequenceEqual(t.Encode(sample.text)))throw new Exception("BPE: "+string.Join(",",t.Encode(sample.text)));
                foreach(var v in ReadEngine.Voices.Skip(1))if(!config.builtin_voices.Any(a=>a.voice==v))throw new Exception("voice: "+v);
                if(t.Split(new string('测',240)+"。こんにちは！",CancellationToken.None).Any(x=>x.Tokens.Length>72))throw new Exception("chunk length");
                if(ReadEngine.PickVoice("Здравствуйте",null,0)!="Bella"||ReadEngine.PickVoice("今日","日语",0)!="Saki"||ReadEngine.PickVoice("你好",null,0)!="Yuewen"||ReadEngine.PickVoice("Hi",null,2)!="Junhao")throw new Exception("voice mapping");
                Theme(1);Page(0);SetPair("你好","こんにちは","日语");w.Width=1080;w.Height=690;
                await Task.Delay(230);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"listen-main.png");
                if(!Btn("ListenSource").IsEnabled||!Btn("ListenOutput").IsEnabled)throw new Exception("missing action");
                if(Pick("ReadMode")!=0||Get<CheckBox>("SuperWarm").IsChecked!=true)throw new Exception("default mode");
                var plan=Plan("Hello. 你好。こんにちは。",null,false).ToArray();
                if(plan.Length!=3||plan[0].Pack!=(UseMossFallback()?ReadPack.Moss:ReadPack.Super)||plan[1].Pack!=ReadPack.Moss||plan[2].Lang!="ja")throw new Exception("mixed routing");
                OpenReadPage(ReadPack.Super);await Task.Delay(250);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"listen-settings.png");
                Theme(2);w.Width=810;w.Height=540;await Task.Delay(150);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"listen-dark.png");
                Page(0);await Task.Delay(180);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"listen-narrow.png");
                if(Btn("Copy").TranslatePoint(new Point(Btn("Copy").ActualWidth,0),w).X>w.ActualWidth-15)throw new Exception("copy clipped");
                bool dual=readReady&&ReadPack.Moss.Installed(readFolder);
                if(Directory.Exists(Path.Combine(Path.GetFullPath(path),"Supertonic-3"))&&!dual)throw new Exception("expected both models installed");
                await CheckVoices(dual);
                if(dual){
                    WarmReader();for(int i=0;i<500&&readWarm!=null;i++)await Task.Delay(50);
                    if(!readerAudio.Has(ReadPack.Super)||readerAudio.Has(ReadPack.Moss)||!readTimer.IsEnabled)throw new Exception("preload");
                    OpenReadPage(ReadPack.Super);Theme(1);w.Width=1080;w.Height=830;
                    await Task.Delay(230);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"listen-super.png");
                    Get<RadioButton>("ManageMoss").IsChecked=true;
                    if(!readerAudio.Has(ReadPack.Super)||readerAudio.Has(ReadPack.Moss))throw new Exception("browsing should not load MOSS");
                    Get<RadioButton>("ManageSuper").IsChecked=true;
                    Page(0);await Task.Delay(140);
                    int calls=0;byte[] selected=null;
                    readerAudio.Output=(wav,token)=>{token.ThrowIfCancellationRequested();selected=wav;Interlocked.Increment(ref calls);};
                    output.Select(0,3);Btn("ListenOutput").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));var old=readRequest;
                    if(old==null||readButton!=Btn("ListenOutput"))throw new Exception("start");
                    Btn("ListenSource").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(!old.IsCancellationRequested||readButton!=Btn("ListenSource"))throw new Exception("replace");
                    Btn("ListenSource").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    for(int i=0;i<200&&readRequest!=null;i++)await Task.Delay(50);
                    if(readRequest!=null||readButton!=null||calls!=0)throw new Exception("stop");
                    SetPair("原文。第二句。","Hello. Good morning.","英语");
                    output.Select(7,13);Btn("ListenOutput").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    for(int i=0;i<500&&readRequest!=null;i++)await Task.Delay(50);
                    if(readRequest!=null||calls!=1||!readerAudio.Loaded||!readTimer.IsEnabled)throw new Exception("selection or idle timer");
                    File.WriteAllBytes("read-selection.wav",selected);
                    calls=0;Btn("ListenSource").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    for(int i=0;i<500&&readRequest!=null;i++)await Task.Delay(50);
                    if(readRequest!=null||calls!=2||readerAudio.Has(ReadPack.Super)||!readerAudio.Has(ReadPack.Moss))throw new Exception("multi-sentence playback");
                    calls=0;SetPair("你好。Hello.","",null);
                    Btn("ListenSource").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    for(int i=0;i<500&&readRequest!=null;i++)await Task.Delay(50);
                    if(readRequest!=null||calls!=2||!readerAudio.Has(ReadPack.Super)||readerAudio.Has(ReadPack.Moss))throw new Exception("mixed-language switch back");
                    Get<ComboBox>("ReadIdle").SelectedIndex=0;
                    for(int i=0;i<200&&readUnloading;i++)await Task.Delay(50);
                    if(readerAudio.Loaded||readUnloading||readTimer.IsEnabled)throw new Exception("immediate release");
                    WarmReader();if(readWarm!=null)throw new Exception("warm when immediate release enabled");
                    Get<ComboBox>("ReadMode").SelectedIndex=2;
                    if(Plan("Hello.",null,false).Single().Pack!=ReadPack.Moss||readWarm!=null)throw new Exception("MOSS override");
                }
                File.WriteAllText("read-ui.txt","PASS · voice profiles, audition, pitch, volume, compact panel, card cancellation, tokenizer, language selection, presets, text buttons, settings, narrow and dark · installed="+dual+(dual?" · rapid switching, selection, multi-sentence playback, stop, idle timer and release":""));
            }catch(Exception ex){Environment.ExitCode=1;File.WriteAllText("read-ui.txt",ex.ToString());}finally{Quit();}
        };Run();
    }
    internal static void SuperTest(string folder){
        var ct=CancellationToken.None;var clock=Stopwatch.StartNew();
        Action<string> log=m=>File.AppendAllText("super-test.txt",m+Environment.NewLine);
        File.WriteAllText("super-test.txt","");
        var samples=new[]{"Hello, it is a beautiful day.","こんにちは、今日はいい天気ですね。","안녕하세요, 만나서 반갑습니다.","Здравствуйте, как ваши дела?","hello","apple","translation","Bonjour, comment allez-vous ?","Guten Morgen!","Hola, buenos días."};
        var codes=new[]{"en","ja","ko","ru","en","en","en","fr","de","es"};
        using(var model=new Supertonic(folder,ct)){
            log("load "+clock.ElapsedMilliseconds+" ms");
            for(int i=0;i<samples.Length;i++){
                string code=Supertonic.Detect(samples[i],null,0);if(code!=codes[i])throw new Exception("language "+i+" "+code);
                clock.Restart();var wav=model.Generate(samples[i],code,Supertonic.VoiceFor(0,code),1f,ct).Single();
                if(wav.Length<12000||wav.Length>882000)throw new Exception("duration: "+samples[i]);
                log(code+" "+samples[i]+" "+clock.ElapsedMilliseconds+"ms / "+((wav.Length-44)/88200d).ToString("0.00")+"s");
                File.WriteAllBytes("super-"+code+i+".wav",wav);
            }
            if(Supertonic.Codes.Length!=Supertonic.Examples.Length||Supertonic.Codes.Length!=Supertonic.Languages.Length)throw new Exception("language menu");
            for(int i=1;i<Supertonic.Codes.Length;i++){
                var code=Supertonic.Codes[i];var example=Supertonic.Examples[i];
                if(Supertonic.Detect(example,Supertonic.Languages[i],0)!=code)throw new Exception("preview routing: "+code);
                if(!model.Generate(example,code,Supertonic.VoiceFor(0,code),1f,ct).Any(x=>x.Length>10000))throw new Exception("preview: "+code);
            }
            log("PASS 31 language previews");
            foreach(string name in Supertonic.Names){
                var korean=model.Generate(samples[2],"ko",name,1f,ct).Single();
                if(korean.Length<10000)throw new Exception("voice "+name);
                File.WriteAllBytes("super-ko-"+name+".wav",korean);
            }
            int slow=model.Generate(samples[0],"en","M1",.9f,ct).Single().Length,fast=model.Generate(samples[0],"en","M1",1.5f,ct).Single().Length;
            if(fast>=slow)throw new Exception("speed");
            using(var cancel=new CancellationTokenSource(20)){
                try{model.Generate(samples[0],"en","M1",1f,cancel.Token).First();throw new Exception("cancel");}catch(OperationCanceledException){}
            }
            log("PASS 10 voices, speed and cancellation; peak "+Process.GetCurrentProcess().PeakWorkingSet64/1048576+" MiB");
        }
        var silence=File.ReadAllBytes("super-en0.wav");Array.Clear(silence,44,silence.Length-44);
        try{using(var stop=new CancellationTokenSource(200))ReadEngine.Play(silence,stop.Token);}
        catch(OperationCanceledException){log("WASAPI silent 44.1 kHz mono OK");}
    }
    internal static void NanoTest(string folder){
        var clock=Stopwatch.StartNew();var process=Process.GetCurrentProcess();var ct=CancellationToken.None;
        Action<string> report=s=>File.AppendAllText("read-test.txt",s+Environment.NewLine);
        File.WriteAllText("read-test.txt","");
        using(var model=new MossNano(folder,ct)){
            report("load "+clock.ElapsedMilliseconds+" ms");
            string[] texts={"你好，欢迎使用译窗。","Hello, it is a beautiful day.","こんにちは。","안녕하세요, 만나서 반갑습니다.","Здравствуйте, как ваши дела?"};
            string[] names={"zh","en","ja","ko","ru"};
            for(int i=0;i<texts.Length;i++){
                string voice=ReadEngine.PickVoice(texts[i],null,0);clock.Restart();var cpu=process.TotalProcessorTime;
                var wav=model.Generate(texts[i],voice,ct).Single();var elapsed=clock.ElapsedMilliseconds;
                var seconds=(wav.Length-44)/192000d;
                if(seconds<0.24||seconds>15)throw new Exception("duration: "+seconds);
                report(names[i]+" "+voice+" "+elapsed+" ms / "+seconds.ToString("0.00")+"s audio · CPU "+(process.TotalProcessorTime-cpu).TotalMilliseconds.ToString("0")+" ms");
                File.WriteAllBytes("read-"+names[i]+".wav",wav);
            }
            int seq=0;
            foreach(string shortText in new[]{"你好","翻译","学习","今天天气很好。","这是一段本地朗读示例。","谢谢","你好，你好。","你好。你好。"}){
                var generated=model.Generate(shortText,"Yuewen",ct).ToArray();
                if(generated.Length!=(shortText=="你好。你好。"?2:1))throw new Exception("repeated source");
                report(shortText+" "+generated.Length+" / "+((generated[0].Length-44)/192000.0)+"s");
                File.WriteAllBytes("moss-short-"+(++seq)+".wav",generated[0]);
            }
            if(Environment.GetEnvironmentVariable("YICHUANG_TEST_VOICES")=="1"){
                foreach(var voice in ReadEngine.Voices.Skip(1)){
                    File.WriteAllBytes("read-ru-"+voice+".wav",model.Generate(texts[4],voice,ct).Single());
                    File.WriteAllBytes("read-ru2-"+voice+".wav",model.Generate("Сегодня хорошая погода, давайте пойдём гулять.",voice,ct).Single());
                }
            }
            process.Refresh();report("peak resident "+(process.PeakWorkingSet64/1048576)+" MiB");
            using(var cancel=new CancellationTokenSource()){
                cancel.CancelAfter(80);
                try{model.Generate("This text should be cancelled before completion.","Ava",cancel.Token).First();throw new Exception("expected cancellation");}catch(OperationCanceledException){}
            }
        }
        report("PASS five languages, interruption and disposal");
        var silence=File.ReadAllBytes("read-ja.wav");Array.Clear(silence,44,silence.Length-44);
        try{
            using(var cancel=new CancellationTokenSource(200))ReadEngine.Play(silence,cancel.Token);
            report("WASAPI silent output complete");
        }catch(OperationCanceledException){report("WASAPI silent output and cancellation OK");}
        catch(Exception ex){report("WASAPI not verified: "+ex.ToString());}
    }
}
}
#endif
