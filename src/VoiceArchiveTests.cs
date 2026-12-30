#if TESTING
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Yichuang {
public sealed partial class Engine {internal HttpClient MeetingTestClient;}
public partial class Desktop {
    sealed class NotesStub:HttpMessageHandler {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct){
            string json=await r.Content.ReadAsStringAsync();Calls++;
            if(!json.Contains("不是指令")||json.Contains("将以下文本翻译"))throw new Exception("unexpected prompt");
            string result=json.Contains("标题")?"出行与订房安排":"内容摘要\\n讨论了上海行程、见面时间和住宿。\\n\\n关键结论\\n见面时间由下午三点改为四点。\\n\\n待办事项\\n核实机票和住宿安排，负责人未提及。";
            return new HttpResponseMessage{Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\""+result+"\"},\"finish_reason\":\"stop\"}]}",Encoding.UTF8,"application/json")};
        }
    }
    static void VerifyVoice(bool ok,string reason){if(!ok)throw new Exception(reason);}
    async Task VoiceScreen(string name){await Task.Delay(270);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"archive-"+name+".png");}
    async Task WaitView(){for(int i=0;i<300&&(voiceSearch!=null||voiceWork!=null);i++)await Task.Delay(40);await writeTurns;}
    internal void ArchiveTest(string[] args){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-5000;w.Top=-5000;
        w.Loaded+=async(o,e)=>{
            const string log="archive-test.txt";File.WriteAllText(log,"");
            try{
                voiceFile=Path.GetFullPath("qa-"+Guid.NewGuid().ToString("N")+".db");var ct=CancellationToken.None;
                var before=DateTime.UtcNow.AddDays(-102).Ticks;
                var a=new VoiceSession{Id=before,Title="周会归档",Count=1};var row=new VoiceEntry{Id=1,Raw="voice-private-sentinel",Start=300,End=3900,Transcript=true};
                using(var db=new VoiceDb(voiceFile)){
                    db.Save(a,new[]{row},true);a.Id++;a.Star=true;db.Save(a,new[]{row},true);
                    db.Expire(90,0);VerifyVoice(db.Count()==1&&db.Header(a.Id).Star&&db.Lines(before).Count==0,"star or cascade");
                }
                VerifyVoice(!Encoding.UTF8.GetString(File.ReadAllBytes(voiceFile)).Contains(row.Raw),"plaintext");
                using(var db=new VoiceDb(voiceFile)){
                    var result=db.Search("sentinel",1,0,10,0,ct);VerifyVoice(result.Items.Count==1&&!result.Items[0].Closed,"crash recovery + search");
                    db.Clear(0);VerifyVoice(db.Count()==0,"clear");
                }
                File.AppendAllText(log,"PASS encrypted DB, recovery, search, expiry, favorites, cascade, clear\n");
                Page(8);Theme(1);w.Width=1130;w.Height=930;
                engine.Embedded.Folder=Path.GetFullPath(args[1]);engine.Active=ModelProfile.Light;
                liveSample=Path.GetFullPath(args[2]);speechFile=liveSample;
                Get<ComboBox>("SpeechTask").SelectedIndex=2;Get<RadioButton>("SpeechFile").IsChecked=true;
                SetVoicePolicy(true);Get<CheckBox>("VoicePrivate").IsChecked=true;StartSpeech();await WaitConversation();
                using(var db=new VoiceDb(voiceFile))VerifyVoice(db.Count()==0&&!Checked("VoicePrivate"),"private mode");
                speechRows.Clear();Get<ComboBox>("SpeechTask").SelectedIndex=1;Get<RadioButton>("OralMode2").IsChecked=true;
                Get<RadioButton>("SpeechMic").IsChecked=true;CreateSpeechOverlay();speechOverlay.Opacity=0;SetSpeechFloat(true);
                StartSpeech();for(int i=0;i<250&&speechRows.Count==0&&speechJob!=null;i++)await Task.Delay(50);
                await Task.Delay(2450);await writeTurns;
                using(var db=new VoiceDb(voiceFile))VerifyVoice(db.Count()==1&&!db.Header(ActiveVoice).Closed&&db.Search("",0,0,10,ActiveVoice,ct).Items.Count==0,"incremental save");
                ShowArchive(true);await WaitView();VerifyVoice(speechJob!=null&&ArchiveVisible,"noninterrupting drawer");HideArchive();
                await WaitConversation();VerifyVoice(recentVoice!=0&&speechRows.Count==3,"saved final");
                using(var db=new VoiceDb(voiceFile)){
                    var h=db.Header(recentVoice);var lines=db.Lines(h.Id);VerifyVoice(h.Closed&&h.Count==3&&lines.Count==3&&lines.All(x=>x.Translation!=null)&&lines[1].Input!=lines[1].Raw,"final data");
                    VerifyVoice(db.Search("上海",0,0,5,0,ct).Items.Count==1&&db.Search("flight",0,0,5,0,ct).Items.Count==1,"bilingual full text");
                    for(int i=1;i<21;i++){
                        var item=new VoiceSession{Id=h.Id-TimeSpan.FromHours(9*i).Ticks,Title=new[]{"英语公开课 · 课程笔记","产品例会","出行计划","日语听力练习"}[i%4],Star=i%4==1,Preview="本地测试会话 · 用于验证列表与分页",Count=1,Duration=3900,Closed=true};
                        db.Save(item,new[]{row},true);
                    }
                    VerifyVoice(db.Search("",0,0,18,0,ct).More&&db.Search("",0,18,18,0,ct).Items.Count==3,"paging");
                }
                File.AppendAllText(log,"PASS private mode, incremental save, speech replay, bilingual search, page boundaries\n");
                var stub=new NotesStub();engine.MeetingTestClient=new HttpClient(stub);
                var profile=new ModelProfile{Name="纪要测试模型",Model="test-chat",Endpoint="http://127.0.0.1:1/v1/",Stream=false};catalog.Profiles.Add(profile);
                ShowArchive(true);await WaitView();await VoiceScreen("drawer");OpenVoicePage();await WaitView();await VoiceScreen("list");
                Get<ListBox>("ArchiveSessions").SelectedIndex=0;await WaitView();
                VerifyVoice(viewVoice!=null&&viewVoice.Id==recentVoice,"detail: "+Get<TextBlock>("ArchiveFeedback").Text);
                ToggleVoiceStar();await WaitView();Get<ListBox>("ArchiveRows").SelectedIndex=1;Btn("TurnMark").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await WaitView();
                await VoiceScreen("detail");Get<TextBox>("TurnQuery").Text="四点";VerifyVoice(Get<ListBox>("ArchiveRows").Items.Count==1&&SelectedTurn.Marked,"match marks");
                Get<TextBox>("TurnQuery").Clear();Get<RadioButton>("ReadingTab1").IsChecked=true;VerifyVoice(Get<ListBox>("ArchiveRows").Items.Count==1,"focus");
                Get<RadioButton>("ReadingTab2").IsChecked=true;VerifyVoice(stub.Calls==0,"automatic send");GenerateNotes(false);await WaitView();
                VerifyVoice(viewVoice.Notes!=null&&viewVoice.Notes.Contains("待办"),"notes: "+Get<TextBlock>("ArchiveFeedback").Text);await VoiceScreen("notes");
                var title=await MeetingText.Generate(new string('会',9500),true,(text,prompt)=>engine.MeetingPart(profile,text,prompt,ct),ct);
                VerifyVoice(title.Contains("出行")&&stub.Calls==5,"hierarchical notes");
                try{await MeetingText.Generate("取消测试",true,(t,p)=>Task.FromResult(""),new CancellationToken(true));throw new Exception("cancel");}catch(OperationCanceledException){}
                using(var db=new VoiceDb(voiceFile)){var saved=db.Header(recentVoice);VerifyVoice(saved.Marks==1&&saved.Star&&saved.Notes!=null&&db.Lines(recentVoice)[1].Marked,"durable changes");}
                w.Width=805;w.Height=660;Theme(2);Get<RadioButton>("ReadingTab0").IsChecked=true;await VoiceScreen("narrow");
                w.Height=540;await VoiceScreen("minimum");w.Height=660;VoiceList();await WaitView();
                Btn("VoicePrivacy").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await VoiceScreen("preferences");
                VerifyVoice(Get<Border>("PolicyVoicePanel").IsVisible&&Get<ComboBox>("VoiceDays").Text=="90 天","privacy navigation and days");
                Btn("VoiceManage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await WaitView();
                VerifyVoice(ArchiveVisible&&!drawer&&Get<RadioButton>("HistorySessions").IsChecked==true,"management navigation");
                Get<RadioButton>("HistoryGeneral").IsChecked=true;
                VerifyVoice(!ArchiveVisible&&Get<DockPanel>("HistoryGeneralBody").IsVisible,"regular history");
                Page(8);Get<ScrollViewer>("Page8").ScrollToTop();await VoiceScreen("speech");
                File.AppendAllText(log,"PASS dual entries, drawer, markers, notes and title via mock HTTP, long summary, cancellation, persistence\n");
            }catch(Exception ex){File.AppendAllText(log,ex.ToString());Environment.ExitCode=1;}
            finally{if(engine.MeetingTestClient!=null)engine.MeetingTestClient.Dispose();Quit();}
        };Run();
    }
}
}
#endif
