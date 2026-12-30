#if TESTING
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
namespace Yichuang {
public partial class Desktop {
    async Task WaitConversation(){
        for(int i=0;i<1200&&speechJob!=null;i++)await Task.Delay(50);
        if(speechJob!=null||speechRows.Count==0||speechRows.Any(x=>x.Problem!=null))throw new Exception("session: "+Get<TextBlock>("SpeechState").Text+Get<TextBlock>("SpeechProblem").Text);
    }
    internal void ConversationTest(string[] args){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-5000;w.Top=-5000;
        w.Loaded+=async(o,e)=>{
            try{
                Page(8);Theme(1);w.Width=1080;w.Height=810;
                engine.Embedded.Folder=Path.GetFullPath(args[1]);engine.Active=ModelProfile.Light;
                Get<ComboBox>("SpeechTask").SelectedIndex=1;
                if(DirectionForSpeech("Ladies and dream.",null)!="简体中文"||DirectionForSpeech("嗯。",null)!="英语"||DirectionForSpeech("今天用 AI 做翻译",null)!="英语")throw new Exception("zh/en");
                if(ConversationLanguage.Target("Bonjour, merci !","英语","法语",null)!="英语"||ConversationLanguage.Target("こんにちは","简体中文","日语",null)!="简体中文"||ConversationLanguage.Target("Спасибо","俄语","英语",null)!="英语")throw new Exception("pair routing");
                Get<ComboBox>("SpeechLeft").SelectedIndex=1;
                if(speech.RightLanguage!="简体中文"||speech.LeftLanguage!="英语")throw new Exception("swap");
                Btn("SpeechSwap").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(Get<ComboBox>("SpeechRight").Items.Contains("日语")||Get<ComboBox>("SpeechRight").Items.Contains("俄语"))throw new Exception("Paraformer pair limits");
                Get<ComboBox>("SpeechEngine").SelectedIndex=1;
                if(!Get<ComboBox>("SpeechRight").Items.Contains("日语")||Get<ComboBox>("SpeechRight").Items.Contains("俄语"))throw new Exception("SenseVoice pair limits");
                Get<ComboBox>("SpeechEngine").SelectedIndex=2;
                if(!Get<ComboBox>("SpeechRight").Items.Contains("俄语"))throw new Exception("Whisper pair limits");
                Get<ComboBox>("SpeechEngine").SelectedIndex=0;
                CreateSpeechOverlay();speechOverlay.Opacity=0;SetSpeechFloat(true);
                liveSample=Path.GetFullPath(args[2]);Get<RadioButton>("SpeechMic").IsChecked=true;
                SetSpeechAway(true);StartSpeech();var activeJob=speechJob;
                for(int i=0;i<300&&speechJob!=null&&(miniLine==null||miniLine.Translation==null);i++)await Task.Delay(50);
                if(speechMini==null||miniCollapsed||miniLine==null||miniLine.Translation==null||miniTranslation.Text!=miniLine.Translation)throw new Exception("live desktop translation");
                var channel=audioLanes.Single();SetSpeechAway(false);
                if(speechMini!=null||speechOverlay.IsVisible||activeJob!=speechJob||audioLanes.Single()!=channel)throw new Exception("returning to app restarted capture");
                SetSpeechAway(true);if(speechMini==null||!miniCollapsed||activeJob!=speechJob||audioLanes.Single()!=channel)throw new Exception("leaving app restarted capture");
                await WaitConversation();
                File.WriteAllText("conversation-test.txt",SpeechLine.Export(speechRows,".txt"));
                if(!speechRows.Any(x=>x.Target=="英语"&&x.Translation.Any(c=>c>='a'&&c<='z'))||!speechRows.Any(x=>x.Target=="简体中文"&&x.Translation.Any(c=>c>='\u3400'&&c<='\u9fff')))throw new Exception("missing direction");
                w.Height=975;Get<ScrollViewer>("Page8").ScrollToTop();await Task.Delay(200);
                w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"dialogue.png");
                speechRows.Clear();Get<ComboBox>("SpeechTask").SelectedIndex=2;
                Get<RadioButton>("SpeechFile").IsChecked=true;speechFile=liveSample;StartSpeech();await WaitConversation();
                if(speechRows.Any(x=>x.Translation!=null||x.Draft!=null||x.Pair!=x.Raw||x.Display!=x.Raw||!x.Transcript))throw new Exception("transcript");
                Theme(2);w.Width=810;w.Height=650;await Task.Delay(210);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"transcription.png");
                File.AppendAllText("conversation-test.txt","PASS transcript, pairs, bidirectional replay\n");
                speechRows.Clear();Get<ComboBox>("SpeechTask").SelectedIndex=1;
                Get<RadioButton>("SpeechBoth").IsChecked=true;Theme(1);w.Width=1080;w.Height=950;
                if(!AudioBoth||!Dialogue||LiveMode!=2)throw new Exception("two-lane controls");
                StartSpeech();for(int i=0;i<150&&!speechReady&&speechJob!=null;i++)await Task.Delay(50);
                if(speechMini==null||miniCollapsed||speech.Float)throw new Exception("dual desktop");
                if(!speechReady||audioLanes.Count!=2)throw new Exception("not ready "+Get<TextBlock>("SpeechProblem").Text);
                PauseSpeech();await Task.Delay(200);if(!speechPaused)throw new Exception("pause");PauseSpeech();
                await WaitConversation();
                var mine=speechRows.FirstOrDefault(x=>x.Role=="我方");var theirs=speechRows.FirstOrDefault(x=>x.Role=="对方");
                File.AppendAllText("conversation-test.txt",SpeechLine.Export(speechRows,".srt"));
                if(mine==null||theirs==null||mine.Target!="英语"||theirs.Target!="简体中文"||audioLanes.Count!=0||!speechRows.SequenceEqual(speechRows.OrderBy(x=>x.Start)))throw new Exception("roles/order/cleanup");
                if(!speechRows.Any(x=>x.Role=="对方"&&(x.Translation.Contains("50")||x.Translation.Contains("五十"))))throw new Exception("dual lost quantity");
                File.AppendAllText("conversation-test.txt","Dual first translation (ms): "+string.Join(", ",speechRows.Select(x=>x.Role+":"+x.FirstMs))+"\n");
                SetSpeechFloat(true);ShowSpeechLine(theirs);speechOverlay.UpdateLayout();await Task.Delay(220);
                if(!captions.Original.Text.Contains("对方"))throw new Exception("caption attribution");
                SaveSelectionPreview((FrameworkElement)speechOverlay.Content,"dual-caption.png");
                Get<ScrollViewer>("Page8").ScrollToTop();await Task.Delay(220);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"dual-voice.png");
                w.Width=810;w.Height=650;Theme(2);await Task.Delay(200);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"dual-narrow.png");
                Get<ScrollViewer>("Page8").ScrollToBottom();await Task.Delay(180);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"dual-bottom.png");
                int played=0;superTerms=true;readerAudio.Output=(data,ct)=>{ct.ThrowIfCancellationRequested();if(data.Length>10000)System.Threading.Interlocked.Increment(ref played);};
                if(ReadPack.Super.Installed(superFolder)){
                    int originals=Plan(theirs.Raw,theirs.Other,false).Count();ReadSentence(theirs,true);
                    if(!theirs.ReadingSource||!theirs.Reading)throw new Exception("manual source playback");
                    for(int i=0;i<400&&readingSentence!=null;i++)await Task.Delay(50);
                    if(played!=originals||theirs.Reading||readingSentence!=null)throw new Exception("source count");played=0;
                    int clips=Plan(mine.Translation,mine.Target,false).Count();
                    ReadSentence(mine);for(int i=0;i<400&&readingSentence!=null;i++)await Task.Delay(50);
                    if(played!=clips||mine.Reading||readingSentence!=null)throw new Exception("manual read "+played+" / "+clips+" "+Get<TextBlock>("Status").Text);
                    Get<ComboBox>("SpeakSide").SelectedIndex=1;Get<CheckBox>("SpeakFinal").IsChecked=true;
                    speechJob=new System.Threading.CancellationTokenSource();
                    QueueSentence(theirs);if(readingSentence!=null)throw new Exception("side filter");
                    QueueSentence(mine);if(readingSentence!=mine)throw new Exception("automatic read");
                    for(int i=0;i<400&&readingSentence!=null;i++)await Task.Delay(50);
                    if(played!=2*clips||pendingSpeechAudio.Count!=0)throw new Exception("automatic play count");
                    QueueSentence(mine);QueueSentence(mine);StopSentences();
                    for(int i=0;i<200&&readRequest!=null;i++)await Task.Delay(50);
                    if(played!=2*clips||pendingSpeechAudio.Count!=0||mine.Reading)throw new Exception("stop auto");
                    speechJob.Dispose();speechJob=null;Get<CheckBox>("SpeakFinal").IsChecked=false;
                    File.AppendAllText("conversation-test.txt","PASS manual and role-filtered automatic TTS, cancellation\n");
                    speechRows.Clear();played=0;Get<RadioButton>("SpeechMic").IsChecked=true;
                    Get<CheckBox>("SpeakFinal").IsChecked=true;
                    StartSpeech();for(int i=0;i<350&&speechJob!=null&&played<clips;i++)await Task.Delay(50);
                    if(played!=clips||speechRows.Count==0||speechRows[0].Translation==null||speechRows[0].Target!="英语")throw new Exception("automatic final handoff "+played+" / "+clips);
                    if(speechJob!=null)StartSpeech();await WaitConversation();
                    Get<CheckBox>("SpeakFinal").IsChecked=false;Get<RadioButton>("SpeechBoth").IsChecked=true;
                    File.AppendAllText("conversation-test.txt","PASS live final to TTS handoff\n");
                }
                speechRows.Clear();playbackGate.Set();StartSpeech();
                for(int i=0;i<400&&speechJob!=null;i++)await Task.Delay(50);
                playbackGate.Reset();
                if(speechJob!=null||speechRows.Count!=0||Get<TextBlock>("SpeechProblem").Text.Length!=0||!Get<TextBlock>("SpeechState").Text.Contains("未检测到人声"))throw new Exception("playback guard "+Get<TextBlock>("SpeechProblem").Text);
                StartSpeech();for(int i=0;i<150&&!speechReady&&speechJob!=null;i++)await Task.Delay(50);
                if(!speechReady)throw new Exception("stop test ready");StartSpeech();
                for(int i=0;i<250&&speechJob!=null;i++)await Task.Delay(50);
                if(speechJob!=null||audioLanes.Count!=0)throw new Exception("stop both");
                File.AppendAllText("conversation-test.txt","PASS simultaneous audio replay, pause/stop, roles, captions, playback suppression, ordered export\n");
            }catch(Exception ex){File.AppendAllText("conversation-test.txt",ex.ToString());Environment.ExitCode=1;}finally{Quit();}
        };Run();
    }
}
}
#endif
