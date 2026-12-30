#if TESTING
using System;
using System.Linq;
using System.IO;
using System.Web.Script.Serialization;

namespace Yichuang {
public partial class Desktop {
    // Test-only, headless adapter. No Desktop instance, settings, glossary or history.
    internal sealed class ReplayTurn {
        public long Start{get;set;}
        public long End{get;set;}
        public string Raw{get;set;}
        public string Original{get;set;}
        public string Clean{get;set;}
        public string Second{get;set;}
        public bool Reset{get;set;}
    }
    static SpeechLine ReplayRank(ReviewWindow window,ReplayTurn t,bool context){
        if(t.Reset)window.Clear();
        var x=new SpeechLine{Raw=t.Raw,Start=t.Start,End=t.End,WordPrivate=true,Transcript=true};
        window.Observe(x,1,context);
        if(x.WordSource!=null){
            x.SecondPass=ShortWords.Token(t.Second);
            SetAcousticChoices(x,t.Original,t.Clean);
            RankChoices(x,null,new WordHints(),null,context);
        }
        return x;
    }
    internal static void QualityRank(string input,string output){
        ContextChecks();
        var json=new JavaScriptSerializer();var on=new ReviewWindow();var off=new ReviewWindow();
        var results=json.Deserialize<ReplayTurn[]>(File.ReadAllText(input)).Select(t=>{
            var row=ReplayRank(on,t,true);var baseline=ReplayRank(off,t,false);
            return new {Raw=row.Raw,Choices=(row.Choices??new WordOption[0]).Select(c=>new {c.Text,c.Hint}),
                Without=(baseline.Choices??new WordOption[0]).Select(c=>c.Text)};
        }).ToArray();
        File.WriteAllText(output,json.Serialize(results));
    }
    static void ContextChecks(){
        var lane=new ReviewWindow();long time=0;
        Func<string,string,SpeechLine> hear=(text,other)=>ReplayRank(lane,new ReplayTurn{Raw=text,Original=other,Start=time+=1500,End=time+700},true);
        hear("Open Excel.",null);hear("Open PowerPoint.",null);
        var row=hear("Open order.","Open border");
        VerifyVoice(row.Raw=="Open order."&&row.ChoiceLabel=="上下文建议"&&row.Choices[0].Text=="Open Word"&&row.Choices[0].Hint.Contains("非语音"),"office ranking");
        var agreed=hear("Open out.",null);
        SetAcousticChoices(agreed,"Open out.","OPEN OUT");RankChoices(agreed,null,new WordHints(),null,true);
        VerifyVoice(agreed.ChoiceLabel=="其他可能"&&agreed.Choices.Single().Text=="Open Word","agreement guard");
        VerifyVoice(hear("What?",null).ChoiceLabel=="其他可能","no semantic promotion for questions");
        hear("Check the shipping invoice.",null);
        var purchase=hear("Open order.",null);
        VerifyVoice(!purchase.Choices.Any(),"legitimate order");
        SetAcousticChoices(row,"Open Word",null);RankChoices(row,null,new WordHints(),null,true);
        VerifyVoice(row.Choices[0].Hint.Contains("Whisper")&&row.ChoiceLabel=="上下文建议","late review must use original snapshot");
        var hints=new WordHints();hints.Add("Open order","Open folder");
        RankChoices(row,null,hints,null,true);VerifyVoice(row.Choices[0].Text=="Open Word","private");
        row.WordPrivate=false;RankChoices(row,null,hints,null,true);VerifyVoice(row.Choices[0].Text=="Open folder","memory first");
        lane.Clear();hear("We use PyTorch.",null);
        var term=hear("Pytorrch", "Pytork");
        var glossary=TermBook.FromText("PyTorch=框架","通用","简体中文");
        RankChoices(term,null,hints,glossary,true);
        VerifyVoice(term.Choices[0].Text=="PyTorch"&&term.Choices[0].Hint.Contains("个人术语库"),"glossary and context");
        lane.Clear();hear("Open Codex",null);
        var similar=hear("Open Codix",null);
        VerifyVoice(similar.Choices.Single().Text=="Open Codex"&&similar.Raw=="Open Codix","reuse similar command");
        var solo=new ReplayTurn{Raw="Open Codix",Start=time+800,End=time+1450};
        VerifyVoice(!ReplayRank(new ReviewWindow(),solo,true).Choices.Any(),"lane isolation");
        VerifyVoice(!ReplayRank(lane,solo,false).Choices.Any(),"disabled");
        hear("Open Codex",null);lane.Clear();VerifyVoice(!hear("Open Codix",null).Choices.Any(),"pause");
        hear("Open Codex",null);time+=21000;VerifyVoice(!hear("Open Codix",null).Choices.Any(),"expiry");
        hear("Open Codex",null);for(int i=0;i<3;i++)hear("Good morning.",null);
        VerifyVoice(!hear("Open Codix",null).Choices.Any(),"bounded history");
        hear("刚才在用办公软件",null);
        var mixed=hear("Open 我的", "Open wrong");
        VerifyVoice(mixed.Choices[0].Text=="Open Word"&&mixed.Raw=="Open 我的"&&hear("打开 Word",null).Choices==null,"mixed guard");
        VerifyVoice(hear("What time is it?",null).Choices==null,"question");
    }
}
}
#endif
