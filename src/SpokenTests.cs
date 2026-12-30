#if TESTING
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Yichuang {
public partial class Desktop {
    static void SpokenRules(){
        Action<bool,string> check=(ok,name)=>{if(!ok)throw new Exception("oral: "+name);};
        Action<string,string,int> expect=(raw,want,mode)=>{
            string got=SpokenText.Clean(raw,mode);check(got==want,raw+" => "+got+" expected "+want);
        };
        foreach(var raw in new[]{"我我想回家","嗯，那个，我想去上海。","I I think so."})expect(raw,raw,0);
        foreach(var raw in new[]{"非常非常重要","不不不，我不同意","快快快！","你再想想","密码是 112233","I had had enough.","嗯。","对。","No, no, no!","药物剂量是三点，不对，四点。","电话号码 112233。","价格是 300，不对，400 元。","我不是说周一，我是说不同意。","I mean it!","他告诉我我应该回家。","你帮我，我帮你。","可以可以，很好！","I told you you could stay.","不是三点，不对，四点。","Not Monday, I mean Tuesday."})expect(raw,raw,2);
        expect("我……我我想问一下","我想问一下",1);expect("这个这个产品","这个产品",1);
        expect("嗯，就是说，那个，我觉得这个方案不错。","我觉得这个方案不错。",1);
        expect("I, um, think we should leave.","I think we should leave.",1);
        expect("I I I think we should leave.","I think we should leave.",1);
        expect("Can you can you help me?","Can you help me?",1);
        expect("I would like to uh book a room.","I would like to book a room.",1);
        expect("我们明天下午三点，不对，四点见面吧。","我们明天下午三点，不对，四点见面吧。",1);
        expect("我们明天下午三点，不对，四点见面吧。","我们明天下午四点见面吧。",2);
        expect("我需要订两间，不对，三间房。","我需要订三间房。",2);
        expect("Let's meet on Monday, sorry, I mean Tuesday.","Let's meet on Tuesday.",2);
        var results=new List<SpeechLine>();var a=new SpokenBuffer();var b=new SpokenBuffer();
        Func<string,long,SpeechLine> segment=(s,t)=>new SpeechLine{Raw=s,Start=t,End=t+1000,Target="英语"};
        a.Push(segment("我想预订一张。",0),1,results.Add);check(a.Pending!=null&&results.Count==0,"no premature final/TTS");
        b.Push(segment("好。",600),1,results.Add);check(results.Count==1&&a.Pending!=null,"independent speakers");
        check(a.Advance(2100,true)==null&&a.Advance(4100,false)==null,"wait for decoding");
        a.Push(segment("明天去上海的机票。",2000),1,results.Add);
        var row=results.Last();check(results.Count==2&&row.Start==0&&row.End==3000&&row.Input=="我想预订一张明天去上海的机票。"&&row.Raw=="我想预订一张。 明天去上海的机票。","joined raw and timeline");
        check(SpeechLine.Export(results,".srt").Contains(row.Raw),"original export");
        a.Push(segment("我觉得",4000),1,results.Add);check(a.Advance(6900,false)!=null&&a.Take()==null,"timeout only once");
        a.Push(segment("我想",7000),1,results.Add);var reply=segment("Yes.",8400);reply.Target="简体中文";
        a.Push(reply,1,results.Add);check(results.Count==4&&results.Last()==reply,"direction change");
        a.Push(segment("下午三点。",10000),2,results.Add);a.Push(segment("不对，四点见。",11600),2,results.Add);
        check(results.Count==5&&SpokenText.Clean(results.Last().Input,2)=="下午四点见。","repair across cuts");
        a.Push(segment("I want to book a.",14000),1,results.Add);a.Push(segment("room.",15900),1,results.Add);
        check(results.Last().Input=="I want to book a room.","English spacing");
        a.Push(segment("我想要",18000),1,results.Add);a.Push(segment("不是。",19700),1,results.Add);
        check(results.Count==8,"short answer");
        a.Push(segment("我想要",21000),1,results.Add);a.Push(segment("换个话题。",24400),1,results.Add);
        check(results.Count==10,"long silence");
        a.Push(segment("呃。",26000),1,results.Add);a.Push(segment("我需要帮助。",27500),1,results.Add);
        check(results.Count==11&&SpokenText.Clean(results.Last().Input,1)=="我需要帮助。","separate hesitation");
        a.Push(segment("我想。",30000),1,results.Add);a.Push(segment("我想问一下。",31400),1,results.Add);
        var pending=a.Take();check(pending!=null&&SpokenText.Clean(pending.Input,1)=="我想问一下。"&&a.Take()==null,"restart and flush");
    }
    internal void OralTest(string[] args){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-5000;w.Top=-5000;
        w.Loaded+=async(o,e)=>{
            const string log="oral-test.txt";
            try{
                File.WriteAllText(log,"");SpokenRules();File.AppendAllText(log,"PASS cleanup, corrections, protections, pause/timeout, lane isolation, timing, export\n");
                Page(8);Theme(1);w.Width=1080;w.Height=930;
                engine.Embedded.Folder=Path.GetFullPath(args[1]);engine.Active=ModelProfile.Light;
                Get<ComboBox>("SpeechTask").SelectedIndex=1;Get<RadioButton>("SpeechMic").IsChecked=true;
                if(speech.OralMode!=1||!speech.KeepRaw||!speech.SmartPause)throw new Exception("defaults");
                engine.SetVocabulary(TermBook.FromText("This This=专名","通用","简体中文"));
                if(PrepareSpoken("This This works.","简体中文")!="This This works.")throw new Exception("glossary protection");
                engine.SetVocabulary(new TermBook());
                OpenSpeechGroup(2);
                await Task.Delay(300);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"oral-settings.png");
                Get<RadioButton>("OralMode2").IsChecked=true;Theme(2);w.Width=810;w.Height=700;await Task.Delay(230);
                w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"oral-dark.png");
                CloseSpeechGroup();
                Theme(1);w.Width=1080;w.Height=1080;CreateSpeechOverlay();speechOverlay.Opacity=0;SetSpeechFloat(true);
                liveSample=Path.GetFullPath(args[2]);StartSpeech();try{await WaitConversation();}finally{
                foreach(var line in speechRows)File.AppendAllText(log,line.Start+"-"+line.End+" "+line.Raw+" => "+line.Input+" => "+line.Translation+line.Problem+"\n");}
                Get<ScrollViewer>("Page8").ScrollToBottom();await Task.Delay(240);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"oral-result.png");
                if(speechRows.Any(x=>x.Translation==null||x.Draft!=null)||!speechRows.Any(x=>x.Input!=x.Raw))throw new Exception("expected final and comparison");
                if(speechRows.Count!=3||!speechRows[0].Input.Contains("上海")||!speechRows[0].Input.Contains("一张")||
                    !speechRows[1].Input.Contains("四点")||speechRows[1].Input.Contains("3点")||!speechRows[1].Raw.Contains("不对")||
                    !speechRows[2].Input.Contains("a room for two nights")||speechRows[2].Translation.Contains("双人"))throw new Exception("lost continuation, wrong repair or spurious room type");
                File.AppendAllText(log,"PASS oral replay, two continuations and three-part repair\n");
                speechRows.Clear();Get<RadioButton>("SpeechFile").IsChecked=true;speechFile=liveSample;
                Get<ComboBox>("SpeechTask").SelectedIndex=2;
                if(Get<Border>("OralModes").IsEnabled)throw new Exception("transcription controls");
                StartSpeech();await WaitConversation();
                if(speechRows.Count<=3||speechRows.Any(x=>x.Input!=x.Raw||!x.Transcript||x.Translation!=null))throw new Exception("transcription bypass");
                File.AppendAllText(log,"PASS untouched transcript ("+speechRows.Count+" segments)\n");
                speechRows.Clear();Get<ComboBox>("SpeechTask").SelectedIndex=1;speech.KeepRaw=false;
                StartSpeech();await WaitConversation();
                if(speechRows.Count!=3||speechRows.Any(x=>x.Input!=x.Raw||x.CompareVisible!=Visibility.Collapsed)||speechRows[1].Raw.Contains("不对"))throw new Exception("clean-only file export");
                File.AppendAllText(log,"PASS optional clean-only file translation\n");
            }catch(Exception ex){File.AppendAllText(log,ex.ToString());Environment.ExitCode=1;}finally{Quit();}
        };Run();
    }
}
}
#endif
