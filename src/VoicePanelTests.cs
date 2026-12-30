#if TESTING
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace Yichuang {
public partial class Desktop {
    async Task CheckVoices(bool dual){
        Action<Button> click=b=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var old=VoiceBook.Load(new Preferences{SuperSpeed=4,SuperVoice=3,ReadVoice=2});
        if(old.For("zh").Moss!=2||old.For("en").Super!=3||old.Default.Speed!=130)throw new Exception("legacy reader");
        Page(5);Get<RadioButton>("PrefTab4").IsChecked=true;
        Theme(1);w.Width=1080;w.Height=770;
        var panel=voiceSettings;
        panel.Find<ComboBox>("Scope").SelectedIndex=2;
        panel.Find<ComboBox>("EngineChoice").SelectedIndex=1;
        panel.Find<ComboBox>("Filter").SelectedIndex=2;
        panel.Find<ComboBox>("VoiceChoice").SelectedIndex=2;
        panel.Find<ComboBox>("Rhythm").SelectedIndex=5;
        panel.Find<Slider>("Level").Value=80;
        click(panel.Find<Button>("Star"));
        if(voiceBook.Favorites.Count!=1||voiceBook.Default.Super!=0||voiceBook.Overrides.Count!=0)throw new Exception("draft isolation");
        await Task.Delay(260);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"voice-editor.png");
        if(readerAudio.Loaded||!Get<StackPanel>("PrefBody4").IsVisible)throw new Exception("opening settings must not load TTS");
        click(panel.Find<Button>("ApplyVoice"));
        var en=Plan("Hello.","英语",false).Single();
        if(en.Voice!="M2"||en.Speed!=.9f||en.Volume!=80||en.Pause!=550||dual&&Plan("안녕.",null,false).Single().Voice!="F2")throw new Exception("language override: "+en.Voice+" "+en.Speed);
        var serializer=new JavaScriptSerializer();
        var restored=serializer.Deserialize<Preferences>(serializer.Serialize(new Preferences{Reader=voiceBook}));
        if(restored.Reader.For("en").Volume!=80||restored.Reader.Favorites.Single()!="super:M2")throw new Exception("persist reader");
        panel.Find<ComboBox>("EngineChoice").SelectedIndex=2;click(panel.Find<Button>("ApplyVoice"));
        if(Plan("Hello.","英语",false).Single().Pack!=ReadPack.Moss)throw new Exception("forced engine");
        click(panel.Find<Button>("ResetVoice"));click(panel.Find<Button>("ApplyVoice"));
        if(voiceBook.Overrides.Count!=0)throw new Exception("restore inheritance");
        Theme(2);w.Width=810;w.Height=540;panel.Load("zh");await Task.Delay(220);w.UpdateLayout();
        SaveSelectionPreview((FrameworkElement)w.Content,"voice-dark.png");
        Get<ScrollViewer>("PrefScroll").ScrollToBottom();await Task.Delay(100);w.UpdateLayout();
        SaveSelectionPreview((FrameworkElement)w.Content,"voice-dark-bottom.png");
        Page(0);SetPair("你好。","Hello, this is a local voice preview.","英语");await Task.Delay(220);
        click(Btn("ListenOutputOptions"));await Task.Delay(210);
        if(!VoiceFlyoutOpen||quickPanel.Code!="en")throw new Exception("quick panel");
        var choices=quickPanel.Find<ComboBox>("VoiceChoice");
        choices.IsDropDownOpen=true;await Task.Delay(180);choices.SelectedIndex=2;choices.IsDropDownOpen=false;await Task.Delay(150);
        if(!VoiceFlyoutOpen)throw new Exception("nested menu closed the panel");
        quickPanel.Find<Slider>("Speed").Value=125;
        SaveSelectionPreview((FrameworkElement)voiceFlyout.Child,"voice-quick.png");
        voiceFlyout.IsOpen=false;await Task.Delay(100);
        if(voiceBook.Default.Speed!=100||voiceBook.Overrides.Count>0)throw new Exception("cancel quick");
        click(Btn("ListenOutputOptions"));await Task.Delay(180);
        quickPanel.Find<Slider>("Speed").Value=145;
        click(quickPanel.Find<Button>("More"));await Task.Delay(180);
        if(VoiceFlyoutOpen||!panel.Root.IsVisible||panel.Find<Slider>("Speed").Value!=145||!panel.Find<Button>("ApplyVoice").IsEnabled||voiceBook.Default.Speed!=100)throw new Exception("transfer draft");
        Page(0);
        if(!dual)return;
        byte[] audio=null;readerAudio.Output=(data,ct)=>{ct.ThrowIfCancellationRequested();audio=data;};
        var win=new Window{ShowActivated=false,ShowInTaskbar=false,Width=372,Height=236,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,Opacity=0};StyleWindow(win);
        var card=CreateCard(win,280);card.Manual=true;
        await FillCard(card,"你好。","英语",false,"Hello, this is a local voice preview.");
        win.Show();SetPin(card,PinMode.Content);await Task.Delay(180);win.UpdateLayout();
        SaveSelectionPreview((FrameworkElement)win.Content,"voice-card.png");
        card.Views[1].IsChecked=true;win.UpdateLayout();
        if(!card.OriginalListen.IsVisible||card.Listen.IsVisible)throw new Exception("source voice controls");
        click(card.OriginalListen);
        if(readButton!=card.OriginalListen||!CardPlaying||playingPack!=ReadPack.Moss)throw new Exception("card source playback");
        var firstRequest=readRequest;
        card.Views[0].IsChecked=true;win.UpdateLayout();
        if(!firstRequest.IsCancellationRequested||!card.Listen.IsVisible||card.OriginalListen.IsVisible)throw new Exception("stop hidden playback");
        click(card.Listen);if(readButton!=card.Listen||!CardPlaying||playingPack!=ReadPack.Super||!firstRequest.IsCancellationRequested)throw new Exception("card playback switch");
        win.Close();for(int i=0;i<300&&readRequest!=null;i++)await Task.Delay(50);
        if(readRequest!=null||audio!=null)throw new Exception("card close");
        Page(5);panel.Load("en");
        foreach(string code in new[]{"en","zh"}){
            panel.Load(code);
            int original=0;
            foreach(int rate in new[]{100,70,200}){
                panel.Find<Slider>("Speed").Value=rate;audio=null;
                click(panel.Find<Button>(code=="zh"?"TryVoice":"TryText"));
                for(int i=0;i<500&&readRequest!=null;i++)await Task.Delay(50);
                if(audio==null||readRequest!=null||voiceBook.Overrides.Count!=0)throw new Exception("voice preview "+code+" "+rate+" "+Get<TextBlock>("Status").Text);
                if(code=="zh")break;
                if(rate==100)original=audio.Length-44;
                if(Math.Abs((audio.Length-44)*rate/100d-original)>original*.03)throw new Exception("rate "+code+" "+rate);
                File.WriteAllBytes("personal-"+code+rate+".wav",audio);
            }
        }
        var pcm=audio;
        await Task.Run(()=>{
            var text="你好，欢迎使用译窗。";
            int normal=0;
            foreach(int rate in new[]{100,70,200}){
                readerAudio.Output=(data,ct)=>pcm=data;
                var line=MakeLine(text,"zh",new VoiceProfile{Speed=rate},ReadPack.Moss);
                readerAudio.Read(new[]{line},x=>{},()=>{},CancellationToken.None);
                if(rate==100)normal=pcm.Length-44;
                if(Math.Abs((pcm.Length-44)*rate/100d-normal)>normal*.03)throw new Exception("MOSS duration");
                File.WriteAllBytes("personal-zh"+rate+".wav",pcm);
            }
            foreach(int hz in new[]{44100,48000}){
                int ch=hz==44100?1:2;
                var tone=new byte[44+hz*ch*2];
                Buffer.BlockCopy(BitConverter.GetBytes(hz),0,tone,24,4);tone[22]=(byte)ch;
                for(int i=0;i<hz*ch;i++)Buffer.BlockCopy(BitConverter.GetBytes((short)(12000*Math.Sin((i/ch)*2*Math.PI*443/hz))),0,tone,44+i*2,2);
                foreach(double rate in new[]{.7,.95,1,1.25,2}){
                    var data=ReadTempo.Process(tone,rate,50,CancellationToken.None);int samples=(data.Length-44)/(ch*2);
                    int crossings=0,prev=0,peak=0;
                    for(int i=44;i<data.Length;i+=ch*2){int v=BitConverter.ToInt16(data,i);if(prev<=0&&v>0)crossings++;prev=v;peak=Math.Max(peak,Math.Abs(v));}
                    if(Math.Abs(samples-hz/rate)>1||Math.Abs(crossings*rate-443)>4||peak>6000||peak<5900||BitConverter.ToInt32(data,40)!=data.Length-44)throw new Exception("pitch/level "+rate+" "+crossings);
                }
            }
        });
        if(!readerAudio.Has(ReadPack.Moss)||readerAudio.Has(ReadPack.Super))throw new Exception("MOSS audition lifecycle");
        readTimer.Stop();await Task.Run(()=>readerAudio.Release());
        Get<RadioButton>("PrefTab0").IsChecked=true;Page(0);
    }
}
}
#endif
