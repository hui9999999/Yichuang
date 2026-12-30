using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;

namespace Yichuang {
public partial class Desktop {
    bool archiveReady,drawer;
    VoiceSession viewVoice;
    List<SpeechLine> viewLines=new List<SpeechLine>();
    CancellationTokenSource voiceSearch,voiceWork;
    int voicePage,voiceFilter,readingTab;
    const int VoicePageSize=18;
    bool ArchiveVisible{get{return archiveReady&&Get<Grid>("ArchiveLayer").Visibility==Visibility.Visible;}}
    SpeechLine SelectedTurn{get{return Get<ListBox>("ArchiveRows").SelectedItem as SpeechLine;}}
    static Visibility ShowIf(bool enabled){return enabled?Visibility.Visible:Visibility.Collapsed;}
    void VoiceNote(string s){
        var t=Get<TextBlock>("ArchiveFeedback");t.Text=s;t.ToolTip=s;t.Visibility=ShowIf(!string.IsNullOrEmpty(s));
    }
    void SetupVoiceBrowse(){
        archiveReady=true;
        Get<Grid>("ArchiveLayer").SizeChanged+=(o,e)=>{if(ArchiveVisible)FitArchive();};
        Get<ScrollViewer>("Page8").SizeChanged+=(o,e)=>{
            bool compact=Get<ScrollViewer>("Page8").ActualWidth<655;
            Btn("OpenSessions").Content=compact?"历史":"历史会话";Btn("SpeechOptionsButton").Content=compact?"设置":"语音设置";
        };
        On("OpenSessions",()=>ShowArchive(true));On("ArchiveClose",()=>HideArchive());
        On("ArchiveFull",OpenVoicePage);On("ArchiveBack",()=>VoiceList());
        Get<Border>("ArchiveShade").MouseLeftButtonDown+=(o,e)=>HideArchive();
        Get<RadioButton>("HistorySessions").Checked+=(o,e)=>ShowArchive(false);
        Get<RadioButton>("HistoryGeneral").Checked+=(o,e)=>{if(ArchiveVisible)HideArchive();};
        Get<TextBox>("ArchiveQuery").TextChanged+=(o,e)=>{voicePage=0;SearchVoices(true);};
        for(int i=0;i<3;i++){
            int k=i;
            Get<RadioButton>("SessionFilter"+k).Checked+=(o,e)=>{voiceFilter=k;voicePage=0;SearchVoices();};
            Get<RadioButton>("ReadingTab"+k).Checked+=(o,e)=>{readingTab=k;ShowReading();};
        }
        On("ArchivePrev",()=>{voicePage=Math.Max(0,voicePage-1);SearchVoices();});
        On("ArchiveNext",()=>{voicePage++;SearchVoices();});
        var sessions=Get<ListBox>("ArchiveSessions");
        sessions.SelectionChanged+=(o,e)=>{var h=sessions.SelectedItem as VoiceSession;if(h!=null)OpenSession(h);};
        On("ArchiveClear",()=>DeleteSessions(true));
        var more=TermMenu();
        TermCommand(more,"重命名",()=>RenameVoice(viewVoice.Title));
        TermCommand(more,"复制全文",()=>CopySpeech(string.Join("\r\n\r\n",viewLines.Select(x=>x.Pair))));
        TermCommand(more,"删除会话",()=>DeleteSessions(false));
        On("SessionMore",()=>OpenTermMenu(Btn("SessionMore"),more));
        On("SessionStar",ToggleVoiceStar);
        On("SessionExport",()=>ExportSpeechRows(viewLines));
        foreach(var key in new[]{"ReadLayout","MeetingModel"})PrepareMenu(Get<ComboBox>(key));
        SelectSpeech("ReadLayout",new[]{"双语对照","仅译文","仅原文"},0);
        Get<ComboBox>("ReadLayout").SelectionChanged+=(o,e)=>FilterTurns();
        Get<TextBox>("TurnQuery").TextChanged+=(o,e)=>FilterTurns();
        Get<ListBox>("ArchiveRows").SelectionChanged+=(o,e)=>TurnButtons();
        On("TurnMark",()=>{
            var x=SelectedTurn;if(x==null)return;x.Marked=!x.Marked;x.Refresh();viewVoice.Marks+=x.Marked?1:-1;SaveDetail(x);FilterTurns();
        });
        On("TurnEdit",()=>{
            var x=SelectedTurn;if(x==null)return;string raw=x.Raw,input=x.Input,translated=x.Translation;
            CorrectSpeech(x);if(x.Raw!=raw||x.Input!=input||x.Translation!=translated)SaveDetail(x);
        });
        On("TurnTerm",()=>{var x=SelectedTurn;if(x!=null)QuickTerm(x.Input,x.Translation,x.Target,()=>{if(SelectedTurn==x&&voiceWork==null)RetranslateTurn(Scene(VoiceSceneKey));});});
        On("TurnCopy",()=>{var x=SelectedTurn;if(x!=null)CopySpeech(x.ReadingMode==2||x.Transcript?x.Raw:x.ReadingMode==1?x.Translation??x.Raw:x.Pair);});
        On("TurnReadSource",()=>{var x=SelectedTurn;if(x!=null)ReadSentence(x,true);});
        On("TurnRead",()=>{var x=SelectedTurn;if(x!=null)ReadSentence(x);});
        On("TurnRetry",()=>{
            if(voiceWork!=null){voiceWork.Cancel();return;}
            var menu=TermMenu();
            foreach(var item in Models){var model=item;TermCommand(menu,model.Label,()=>RetranslateTurn(model));}
            OpenTermMenu(Btn("TurnRetry"),menu);
        });SetupNotes();
    }
    bool ArchiveEscape(KeyEventArgs e){
        if(!ArchiveVisible)return false;
        if(new[]{"ReadLayout","MeetingModel","GlobalModel"}.Any(k=>Get<ComboBox>(k).IsDropDownOpen))return true;
        if(viewVoice!=null)VoiceList();else HideArchive();e.Handled=true;return true;
    }
    void ArchiveNavigation(int page){
        if(ArchiveVisible)HideArchive();
    }
    void OpenVoicePage(){Page(4);Get<RadioButton>("HistorySessions").IsChecked=true;}
    void CancelVoiceTasks(){
        if(voiceSearch!=null){voiceSearch.Cancel();voiceSearch=null;}
        if(voiceWork!=null){voiceWork.Cancel();voiceWork=null;Btn("TurnRetry").Content="重译 ▾";}
        if(readingSentence!=null&&viewLines.Contains(readingSentence))StopSentences();
    }
    void HideArchive(){
        CancelVoiceTasks();Get<Grid>("ArchiveLayer").Visibility=Visibility.Collapsed;
        Get<DockPanel>("HistoryGeneralBody").Visibility=Visibility.Visible;
        Get<RadioButton>("HistoryGeneral").IsChecked=true;
        Get<ListBox>("ArchiveRows").ItemsSource=null;Get<ListBox>("ArchiveSessions").ItemsSource=null;
        viewVoice=null;viewLines.Clear();Get<TextBox>("MeetingText").Clear();Get<TextBox>("ArchiveQuery").Clear();Get<RadioButton>("SessionFilter0").IsChecked=true;
    }
    void ShowArchive(bool compact){
        drawer=compact;voicePage=0;
        var layer=Get<Grid>("ArchiveLayer");layer.Margin=new Thickness(0,compact?0:48,0,0);layer.Visibility=Visibility.Visible;
        Get<DockPanel>("HistoryGeneralBody").Visibility=ShowIf(compact);
        Get<Border>("ArchiveShade").Visibility=ShowIf(compact);
        Btn("ArchiveFull").Visibility=ShowIf(compact);Btn("ArchiveClear").Visibility=ShowIf(!compact);
        Btn("ArchiveClose").Visibility=ShowIf(compact);
        VoiceList();
        if(Motion&&compact){var move=new TranslateTransform();Get<Border>("ArchivePanel").RenderTransform=move;Animate(move,TranslateTransform.XProperty,72,0,190);}
    }
    void SizeArchive(){
        var card=Get<Border>("ArchivePanel");card.HorizontalAlignment=drawer?HorizontalAlignment.Right:HorizontalAlignment.Stretch;
        card.Width=drawer&&viewVoice==null?Math.Min(425,Math.Max(300,Get<Grid>("ArchiveLayer").ActualWidth>0?Get<Grid>("ArchiveLayer").ActualWidth:425)):double.NaN;
        if(viewVoice!=null)card.HorizontalAlignment=HorizontalAlignment.Stretch;
        Btn("ArchiveBack").Visibility=Get<StackPanel>("SessionCommands").Visibility=ShowIf(viewVoice!=null);
        Btn("VoicePrivacy").Visibility=ShowIf(viewVoice==null);FitArchive();
        Get<DockPanel>("ArchiveDetail").Visibility=ShowIf(viewVoice!=null);Get<DockPanel>("ArchiveList").Visibility=ShowIf(viewVoice==null);
    }
    void FitArchive(){
        var layer=Get<Grid>("ArchiveLayer");bool compact=layer.ActualHeight<510;
        Get<TextBlock>("SessionInfo").Visibility=ShowIf(!compact);
        Get<TextBlock>("TurnCount").Visibility=ShowIf(!compact||SelectedTurn==null);
        Get<Border>("ArchivePanel").Padding=compact?new Thickness(10,5,10,5):new Thickness(16,12,16,12);
        foreach(Button b in Get<WrapPanel>("TurnTools").Children)b.Padding=new Thickness(7,3,7,3);
    }
    void VoiceList(){
        CancelVoiceTasks();viewVoice=null;viewLines.Clear();Get<ListBox>("ArchiveRows").ItemsSource=null;Get<ListBox>("ArchiveSessions").SelectedIndex=-1;
        Get<TextBlock>("ArchiveHeading").ToolTip=null;Get<TextBox>("MeetingText").Clear();SizeArchive();Label("ArchiveHeading",drawer?"历史会话":"语音会话");SearchVoices();
    }
    async void SearchVoices(bool delay=false){
        if(!ArchiveVisible||viewVoice!=null)return;
        if(voiceSearch!=null)voiceSearch.Cancel();var cancel=voiceSearch=new CancellationTokenSource();var ct=cancel.Token;
        string q=Get<TextBox>("ArchiveQuery").Text.Trim();int filter=voiceFilter,page=voicePage;long exclude=ActiveVoice;
        Get<TextBlock>("ArchiveHint").Visibility=ShowIf(q.Length==0);Btn("ArchivePrev").IsEnabled=Btn("ArchiveNext").IsEnabled=false;
        try{
            if(delay)await Task.Delay(240,ct);
            VoiceNote("正在读取本机记录…");
            var pending=writeTurns;
            try{await pending;}catch{ct.ThrowIfCancellationRequested();}
            ct.ThrowIfCancellationRequested();
            var hits=await Task.Run(()=>{
                if(!File.Exists(voiceFile))return new VoicePage();
                using(var db=new VoiceDb(voiceFile))return db.Search(q,filter,page*VoicePageSize,VoicePageSize,exclude,ct);
            },ct);
            if(ct.IsCancellationRequested)return;
            if(hits.Items.Count==0&&page>0){voicePage--;SearchVoices();return;}
            var list=Get<ListBox>("ArchiveSessions");list.ItemsSource=hits.Items;
            if(hits.Items.Count>0)list.ScrollIntoView(hits.Items[0]);
            Label("ArchiveEmpty",hits.Items.Count>0?"":q!=""||filter!=0?"没有匹配的会话":keepVoice==true?"完成语音翻译后，会话会显示在这里。":"还没有会话。可在保存设置中开启文字历史。");
            Btn("ArchiveNext").IsEnabled=hits.More;Btn("ArchivePrev").IsEnabled=page>0;
            VoiceNote(hits.Damaged>0?"部分记录无法解密，已保留原数据。":exclude!=0?"正在进行的会话结束后显示。":(page>0||hits.More?"第 "+(page+1)+" 页   ·   ":"")+"仅本机文字记录，不保存录音。");
        }catch(OperationCanceledException){}catch(Exception ex){if(!ct.IsCancellationRequested)VoiceNote(ex.Message);}
        finally{if(cancel==voiceSearch)voiceSearch=null;cancel.Dispose();}
    }
    async void OpenSession(VoiceSession selected){
        CancelVoiceTasks();var cancel=voiceSearch=new CancellationTokenSource();var ct=cancel.Token;
        try{
            VoiceNote("正在打开…");VoiceSession h=null;
            try{await writeTurns;}catch{ct.ThrowIfCancellationRequested();}ct.ThrowIfCancellationRequested();
            var lines=await Task.Run(()=>{using(var db=new VoiceDb(voiceFile)){h=db.Header(selected.Id);return db.Lines(selected.Id,ct);}},ct);
            if(ct.IsCancellationRequested)return;
            if(h==null||lines.Count==0)throw new IOException("会话不存在或无法读取。");
            viewLines=lines;viewVoice=h;SizeArchive();VoiceNote("");

            Get<ComboBox>("ReadLayout").Visibility=ShowIf(!lines[0].Transcript);
            Get<ComboBox>("ReadLayout").SelectedIndex=0;
            string q=Get<TextBox>("ArchiveQuery").Text.Trim();Get<TextBox>("TurnQuery").Text=q!=""&&lines.Any(x=>MatchTurn(x,q))?q:"";
            Get<RadioButton>("ReadingTab"+(voiceFilter==2?1:0)).IsChecked=true;
            UpdateVoiceHeader();SetupMeetingModels();ShowReading();Reveal(Get<DockPanel>("ArchiveDetail"));
        }catch(OperationCanceledException){}catch(Exception ex){if(!ct.IsCancellationRequested)VoiceNote("无法打开："+ex.Message);}
        finally{if(voiceSearch==cancel)voiceSearch=null;cancel.Dispose();}
    }
    void UpdateVoiceHeader(){
        var h=viewVoice;Label("ArchiveHeading",h.Title);Get<TextBlock>("ArchiveHeading").ToolTip=h.Title+"\n"+h.Info+"   ·   "+h.Description+"\n"+h.Recognizer+"   ·   "+h.Model;
        Label("SessionInfo",h.Info+"   ·   "+h.Description+"   ·   "+h.Recognizer+"   ·   "+h.Model);
        Btn("SessionStar").SetResourceReference(Control.ForegroundProperty,h.Star?"Accent":"Muted");
        Btn("SessionStar").Content=h.Star?"★ 已收藏":"☆ 收藏";
    }
    void ShowReading(){
        if(viewVoice==null)return;
        if(voiceWork!=null)voiceWork.Cancel();
        Get<DockPanel>("SessionNotes").Visibility=ShowIf(readingTab==2);Get<DockPanel>("SessionReading").Visibility=ShowIf(readingTab!=2);
        if(readingTab==2)RefreshNotes();else FilterTurns();
    }
    static bool MatchTurn(SpeechLine x,string q){return q==""||VoiceSession.Has(x.Raw,q)||VoiceSession.Has(x.Input,q)||VoiceSession.Has(x.Translation,q);}
    void FilterTurns(){
        if(viewVoice==null)return;
        var list=Get<ListBox>("ArchiveRows");var current=SelectedTurn;var q=Get<TextBox>("TurnQuery").Text.Trim();
        Get<TextBlock>("TurnHint").Visibility=ShowIf(q.Length==0);
        int mode=Get<ComboBox>("ReadLayout").SelectedIndex;
        var hits=viewLines.Where(x=>(readingTab!=1||x.Marked)&&MatchTurn(x,q)).ToList();
        foreach(var x in hits)if(x.ReadingMode!=mode){x.ReadingMode=mode;x.Refresh();}
        list.ItemsSource=hits;list.SelectedItem=current!=null&&hits.Contains(current)?current:hits.FirstOrDefault();
        if(SelectedTurn!=null)list.ScrollIntoView(SelectedTurn);
        Label("TurnCount",hits.Count==0?readingTab==1&&q==""?"在对话记录中选中一句，点击“标重点”。":"没有匹配的句子":hits.Count+" 句   ·   选中一句进行操作");TurnButtons();
    }
    void TurnButtons(){
        var x=SelectedTurn;bool has=x!=null;
        Get<WrapPanel>("TurnTools").Visibility=ShowIf(has);Btn("TurnRetry").Visibility=Btn("TurnRead").Visibility=Btn("TurnTerm").Visibility=ShowIf(has&&!x.Transcript);
        Get<TextBlock>("TurnCount").Visibility=ShowIf(!has||Get<Grid>("ArchiveLayer").ActualHeight>=510);
        Btn("TurnMark").Content=has&&x.Marked?"★ 取消重点":"☆ 标重点";
        Btn("TurnRead").IsEnabled=has&&x.CanRead&&speechJob==null;Btn("TurnTerm").IsEnabled=has&&x.CanRead;
        Btn("TurnReadSource").IsEnabled=has&&x.CanReadSource&&speechJob==null;
        Btn("TurnReadSource").Content=has&&x.Reading&&x.ReadingSource?"停止朗读":"朗读原文";
        Btn("TurnRead").Content=has&&x.Reading&&!x.ReadingSource?"停止朗读":"朗读译文";
    }
    void RenameVoice(string initial){
        var d=Prompt(w,"会话标题","修改标题不会改变对话内容。","保存");
        var edit=new TextBox{Text=initial,MaxLength=100,Margin=new Thickness(0,12,0,0),AcceptsReturn=false};
        ((StackPanel)d.Host.FindName("Body")).Children.Add(edit);d.Host.Loaded+=(o,e)=>{edit.Focus();edit.SelectAll();};
        if(d.Show()!=DialogChoice.Primary||string.IsNullOrWhiteSpace(edit.Text))return;
        viewVoice.Title=edit.Text.Trim();SaveDetail(null);
    }
    void ToggleVoiceStar(){
        if(viewVoice.Star&&daysVoice>0&&viewVoice.Id<DateTime.UtcNow.AddDays(-daysVoice).Ticks){DeleteSessions(false,true);return;}
        viewVoice.Star=!viewVoice.Star;SaveDetail(null);
    }
    async void DeleteSessions(bool all,bool expired=false){
        var id=all?0:viewVoice.Id;long exclude=ActiveVoice;
        if(!ConfirmDialog(all?"清空语音历史？":expired?"取消收藏并删除？":"删除这场会话？",all?"包括已收藏的会话和纪要。正在进行的会话与常规历史不受影响。此操作无法撤销。":expired?"这场会话已超过保留期限，取消收藏会立即删除。":"将删除本次会话的全部文字、标记和纪要，此操作无法撤销。","确认删除",destructive:true))return;
        try{
            CancelVoiceTasks();long previous=recentVoice;
            await WriteVoice(db=>{if(all)db.Clear(exclude);else db.Delete(id);});
            if(previous!=0&&recentVoice==previous&&(all||id==recentVoice)){recentVoice=0;Label("VoiceSaved","");}
            if(ArchiveVisible&&(viewVoice==null||viewVoice.Id==id))VoiceList();
        }catch(Exception ex){VoiceNote("删除失败："+ex.Message);}
    }
    async void SaveDetail(SpeechLine changed){
        var h=viewVoice;
        if(changed!=null&&changed==viewLines[0])h.Preview=changed.Raw;
        var snapshot=h.Copy();var rows=changed==null?new VoiceEntry[0]:new[]{new VoiceEntry(changed)};
        UpdateVoiceHeader();VoiceNote("正在保存…");
        try{
            await WriteVoice(db=>db.Save(snapshot,rows,false));
            if(changed!=null&&h.Id==recentVoice){
                var x=speechRows.FirstOrDefault(v=>v.ArchiveKey==changed.ArchiveKey);
                if(x!=null){x.Marked=changed.Marked;x.Raw=changed.Raw;x.Prepared=changed.Prepared;x.Translation=changed.Translation;x.Problem=changed.Problem;
                    if(x.WordSource!=null){x.WordSource=ShortWords.Token(x.Raw);x.SecondPass=null;ReviewChoices(x);}
                    x.Refresh();if(x==speechShown)UpdateSpeechText(true);}
            }
            if(h==viewVoice)VoiceNote("");
        }catch(Exception ex){if(viewVoice==h)VoiceNote("未保存："+ex.Message);}
    }
    async void RetranslateTurn(ModelProfile p){
        if(voiceWork!=null){voiceWork.Cancel();return;}
        var x=SelectedTurn;
        if(x==null||p==null||!AllowCloud(p,"语音历史 · 单句重译"))return;
        var cancel=voiceWork=new CancellationTokenSource();Btn("TurnRetry").Content="取消重译";VoiceNote("正在重译 "+x.Stamp+"…");
        try{
            var input=x.Input;var prior=x.Translation;
            var text=await engine.Translate(input,x.Target,2,cancel.Token,profile:p,scoped:true,fresh:true);
            if(x.Input!=input||x.Translation!=prior){VoiceNote("本句已修改，未覆盖新的内容。");return;}
            cancel.Token.ThrowIfCancellationRequested();if(string.IsNullOrWhiteSpace(text))throw new IOException("模型未返回译文");
            x.Translation=text;x.Problem=null;x.Refresh();SaveDetail(x);TurnButtons();
        }catch(OperationCanceledException){if(voiceWork==cancel)VoiceNote("已取消");}catch(Exception ex){if(voiceWork==cancel)VoiceNote(ex.Message);}
        finally{if(voiceWork==cancel){voiceWork=null;Btn("TurnRetry").Content="重译 ▾";if(readingTab==2)RefreshNotes();}cancel.Dispose();}
    }
}
}
