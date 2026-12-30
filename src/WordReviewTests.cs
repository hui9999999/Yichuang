#if TESTING
using System;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Yichuang {
public partial class Desktop {
    static Button FindWordButton(DependencyObject root,string text){
        var button=root as Button;
        if(button!=null&&button.DataContext is WordOption&&(string)button.Content==text)return button;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var result=FindWordButton(VisualTreeHelper.GetChild(root,i),text);if(result!=null)return result;
        }
        return null;
    }
    internal void WordTest(string[] args){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-5000;w.Top=-5000;
        w.Loaded+=async(o,e)=>{
            const string log="word-test.txt";File.WriteAllText(log,"");
            try{
                Page(8);w.Width=1080;w.Height=900;Theme(1);
                voiceFile=Path.GetFullPath("words-"+Guid.NewGuid().ToString("N")+".db");
                engine.Embedded.Folder=Path.GetFullPath(args[1]);engine.Active=ModelProfile.Light;
                liveSample=Path.GetFullPath(args[2]);Get<RadioButton>("SpeechMic").IsChecked=true;
                VerifyVoice(speech.ReviewWords&&ShortWords.Token("What time is it?")==null&&ShortWords.Token("中文")==null,"short guard");
                VerifyVoice(ShortWords.EchoCandidate("wordd")=="word"&&ShortWords.EchoCandidate("Whatat")=="What"&&ShortWords.EchoCandidate("good")==null,"suffix repairs");
                VerifyVoice(ConversationLanguage.Target("Word.","法语","英语",null,true)=="法语","language tie");
                VerifyVoice(ShortWords.Token("Open 我的。") == "Open 我的"&&ShortWords.Token("打开 Word")==null&&ShortWords.Token("这是 Word") == null,"mixed command guard");
                VerifyVoice(ReviewPolicy.Eligible("Open Microsoft Word",2350,1,false)&&!ReviewPolicy.Eligible("Open Word",1000,0,true)&&!ReviewPolicy.Eligible("Open Word",3500,1,true)&&ReviewPolicy.Eligible("Open Word",3500,2,false),"mode limits");
                VerifyVoice(ReviewPolicy.Candidate("Open order","Open word.")=="Open word"&&ReviewPolicy.Candidate("Open Word","Stop it.")==null&&ReviewPolicy.Candidate("What","What?")==null,"candidate validation");
                VerifyVoice(ReviewPolicy.Eligible("Try this again",2400,1,true)&&!ReviewPolicy.Eligible("Try this again",2400,1,false),"context limits");
                ContextChecks();File.AppendAllText(log,"PASS topic ranking, recent names, isolation, pause, privacy, expiry and opt-out\n");
                var testLane=new AudioLane{Mic=true,Review=true};
                foreach(string heard in new[]{"Open order","Open 我的","Open out"}){
                    var mixed=new SpeechLine{Raw=heard,WordSource=heard,Transcript=true,WordPrivate=true};
                    speechRows.Add(mixed);testLane.ReviewRows[42]=mixed;
                    ReviewChoices(mixed);VerifyVoice(mixed.Choices.Any(c=>c.Text=="Open Word"&&c.Hint.Contains("易混词表")),"fallback provenance");
                    var packet=new[]{"review","42",SpeechArg(heard),SpeechArg("Open word."),SpeechArg("Open Word")};
                    AcceptEnglish(testLane,packet);
                    VerifyVoice(mixed.Raw==heard&&mixed.Choices.Length==1&&mixed.Choices[0].Text=="Open Word"&&mixed.Choices[0].Hint.Contains("Whisper"),"mixed suggestion");
                    testLane.ReviewRows[42]=mixed;mixed.Raw="Edited";AcceptEnglish(testLane,packet);
                    VerifyVoice(mixed.Raw=="Edited"&&testLane.ReviewRows.Count==0,"stale review");speechRows.Remove(mixed);
                }
                var hints=new WordHints();hints.Add("Open 我的","Open Word");VerifyVoice(WordHints.Open(hints.Seal()).For("Open 我的").Single()=="Open Word","mixed correction memory");
                File.AppendAllText(log,"PASS mixed English, strategies, context, stale result, provenance, encrypted mixed correction\n");
                var glossary=TermBook.FromText("Word=文档","通用","简体中文");
                VerifyVoice(ShortWords.Terms(glossary,"What","简体中文").Single()=="Word"&&!ShortWords.Terms(glossary,"What","日语").Any(),"term target");
                glossary.Disabled.Add("通用");VerifyVoice(!ShortWords.Terms(glossary,"What",null).Any(),"disabled term");
                var merged=new SpokenBuffer();var half=new SpeechLine{Raw="I want to",Target="简体中文",Start=0,End=600};
                var tail=new SpeechLine{Raw="Word",WordSource="Word",SecondPass="What",Target="简体中文",Start=650,End=1300};
                merged.Push(half,1,x=>{});merged.Push(tail,1,x=>{});
                VerifyVoice(tail.Raw!="Word"&&tail.WordSource==null&&tail.SecondPass==null,"merged choice");
                File.AppendAllText(log,"PASS language, glossary, repeated suffix, long phrase and merge guards\n");
                Get<ComboBox>("SpeechTask").SelectedIndex=2;CreateSpeechOverlay();speechOverlay.Opacity=0;SetSpeechFloat(true);
                keepVoice=true;StartSpeech();await WaitConversation();
                if(EnglishModel.Installed){
                    VerifyVoice(speechRows.Any(x=>x.WordSource=="wordd"&&x.Choices.Any(y=>y.Hint.Contains("Whisper"))),"background Whisper candidate");
                    File.AppendAllText(log,"PASS real Whisper Base background result in WPF\n");
                }
                var what=speechRows.First(x=>x.WordSource=="What");
                VerifyVoice(what.Raw.StartsWith("What")&&what.Choices.Any(y=>y.Text=="Word")&&speechRows.Any(x=>x.Raw.StartsWith("What time")&&x.Choices==null),"question preservation");
                VerifyVoice(speechRows.Any(x=>x.WordSource=="wordd"&&x.Choices.Any(y=>y.Text=="word")),"echo candidate");
                var stamp=what.Start;var key=what.ArchiveKey;
                var list=Get<ListBox>("SpeechLines");list.ScrollIntoView(what);Get<ScrollViewer>("Page8").ScrollToBottom();await Task.Delay(300);w.UpdateLayout();
                var button=FindWordButton(list,"Word");VerifyVoice(button!=null,"real candidate button");
                var option=what.Choices.First(y=>y.Text=="Word");button=FindWordButton(list.ItemContainerGenerator.ContainerFromItem(what),"Word");
                VerifyVoice(button!=null&&button.DataContext==option,"button owner");
                SaveSelectionPreview((FrameworkElement)w.Content,"word-options.png");
                what.RememberWord=true;button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await writeTurns;
                VerifyVoice(what.Raw=="Word"&&what.Start==stamp&&what.Translation==null&&what.Choices.Any(y=>y.Text=="What"),"one click transcription");
                VerifyVoice(WordHints.Open(speech.WordMemory).For("what").Single()=="Word"&&!speech.WordMemory.Contains("Word"),"protected memory");
                using(var db=new VoiceDb(voiceFile))VerifyVoice(db.Lines(recentVoice).Single(x=>x.ArchiveKey==key).Raw=="Word","persisted correction");
                await ApplyWordAsync(option);VerifyVoice(what.Raw=="Word","stale button");
                File.AppendAllText(log,"PASS real replay, What untouched, candidate click, history write, protected hints and undo\n");
                speechRows.Clear();recentVoice=0;Get<ComboBox>("SpeechTask").SelectedIndex=0;
                var row=new SpeechLine{Raw="What?",WordSource="What",Translation="什么？",Target="简体中文",End=500};
                ReviewChoices(row);AddSpeechLine(row);SetSpeechFloat(true);ShowSpeechLine(row);
                VerifyVoice(row.Choices[0].Hint.StartsWith("已记住")&&row.Raw=="What?","hint only");
                w.Width=810;w.Height=735;Theme(2);await Task.Delay(280);Get<ScrollViewer>("Page8").ScrollToBottom();w.UpdateLayout();
                SaveSelectionPreview((FrameworkElement)w.Content,"word-dark.png");
                await ApplyWordAsync(row.Choices[0]);
                VerifyVoice(captions.Original.Text=="Word"&&captions.Translated.Text==row.Translation,"floating caption correction: "+(speechShown==row)+" / "+captions.Original.Text+" / "+captions.Translated.Text+" / "+row.Translation);
                VerifyVoice(row.Raw=="Word"&&!string.IsNullOrWhiteSpace(row.Translation)&&row.Translation!="什么？"&&SpeechLine.Export(new[]{row},".srt").Contains("Word"),"local retranslation: "+Get<TextBlock>("SpeechProblem").Text);
                File.AppendAllText(log,"PASS local retranslation and export: "+row.Pair+"\n");
                var manual=new SpeechLine{Raw="Watt.",WordSource="Watt",Transcript=true};
                var edit=w.Dispatcher.BeginInvoke(new Action(()=>{
                    var host=Application.Current.Windows.OfType<Window>().First(v=>v.Title.StartsWith("校正字幕"));host.Opacity=0;
                    var body=(StackPanel)host.FindName("Body");body.Children.OfType<TextBox>().First().Text="Word";
                    body.Children.OfType<CheckBox>().Single().IsChecked=true;
                    ((Button)host.FindName("AcceptAction")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }));
                CorrectSpeech(manual);await edit.Task;
                VerifyVoice(manual.Raw=="Word"&&wordHints.For("Watt").Single()=="Word","manual remember");
                var hidden=new SpeechLine{Raw="World.",WordSource="World",SecondPass="Word",WordPrivate=true,Transcript=true};ReviewChoices(hidden);AddSpeechLine(hidden);
                hidden.RememberWord=true;await ApplyWordAsync(hidden.Choices.First(y=>y.Text=="Word"));
                VerifyVoice(hidden.RememberVisible==Visibility.Collapsed&&!wordHints.For("World").Any(),"private hint leak");
                StoreWordHints(new WordHints());VerifyVoice(speech.WordMemory==null&&!Btn("ForgetWords").IsEnabled,"forget all");
                File.AppendAllText(log,"PASS private mode, forget hints\n");
            }catch(Exception ex){File.AppendAllText(log,ex.ToString());Environment.ExitCode=1;}finally{Quit();}
        };Run();
    }
}
}
#endif
