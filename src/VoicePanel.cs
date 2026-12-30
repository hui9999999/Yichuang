using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Data;

namespace Yichuang {
public partial class Desktop {
    VoicePanel voiceSettings,quickPanel;
    Popup voiceFlyout;
    bool VoiceFlyoutOpen {get{return voiceFlyout!=null&&voiceFlyout.IsOpen;}}
    bool VoiceEscape(KeyEventArgs e){
        if(VoiceFlyoutOpen){
            if(!quickPanel.MenuOpen){voiceFlyout.IsOpen=false;e.Handled=true;}
            return true;
        }
        return voiceSettings!=null&&voiceSettings.MenuOpen;
    }
    void SetupVoicePanel(){
        voiceSettings=new VoicePanel(this,null,null,null);
        Get<ContentControl>("VoiceHost").Content=voiceSettings.Root;
        var section=Get<StackPanel>("PrefBody4");
        section.IsVisibleChanged+=(o,e)=>{
            if(section.IsVisible)voiceSettings.Load(voiceSettings.Code);
            else voiceSettings.Stop();
        };
        On("EditVoice",()=>{
            OpenVoices("");voiceSettings.Find<ComboBox>("EngineChoice").SelectedIndex=managed==ReadPack.Moss?1:0;
        });
        On("VoiceModels",()=>OpenReadPage(voiceSettings.Pack));
    }
    void OpenVoices(string code){
        if(VoiceFlyoutOpen)voiceFlyout.IsOpen=false;
        Show();Page(5);Get<RadioButton>("PrefTab4").IsChecked=true;voiceSettings.Load(code);
    }
    static string ReadText(TextBox box){return box.SelectionLength>0?box.SelectedText:box.Text;}
    void QuickVoice(Button anchor,TextBox box,string language){
        if(VoiceFlyoutOpen)voiceFlyout.IsOpen=false;
        string text=ReadText(box);
        var line=Plan(text,language,false).FirstOrDefault();
        int languageIndex=Array.IndexOf(Supertonic.Languages,language);
        string code=line!=null?line.Lang:languageIndex>0?Supertonic.Codes[languageIndex]:language!=null&&language.Contains("中文")?"zh":"en";
        var panel=quickPanel=new VoicePanel(this,anchor,box,language);
        panel.Load(code);
        var frame=new Border{Style=(Style)w.Resources["Sheet"],Width=422,Padding=new Thickness(18,14,18,16),Child=panel.Root};
        frame.Resources.MergedDictionaries.Add(w.Resources);
        // Nested ComboBox popups and slider thumbs both take mouse capture.
        // Let the owner dismiss this panel instead of closing on LostMouseCapture.
        var host=Window.GetWindow(anchor);
        var fly=voiceFlyout=new Popup{PlacementTarget=anchor,Placement=PlacementMode.Top,AllowsTransparency=true,StaysOpen=true,Child=frame};
        MouseButtonEventHandler outside=(o,e)=>{if(!frame.IsMouseOver&&!panel.MenuOpen)fly.IsOpen=false;};
        EventHandler dismiss=(o,e)=>fly.IsOpen=false;
        SizeChangedEventHandler resize=(o,e)=>fly.IsOpen=false;
        host.PreviewMouseDown+=outside;host.Deactivated+=dismiss;host.LocationChanged+=dismiss;host.SizeChanged+=resize;
        frame.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)VoiceEscape(e);};
        fly.Closed+=(s,e)=>{
            host.PreviewMouseDown-=outside;host.Deactivated-=dismiss;host.LocationChanged-=dismiss;host.SizeChanged-=resize;
            panel.Stop();if(voiceFlyout==fly){voiceFlyout=null;quickPanel=null;}
        };
        fly.IsOpen=true;Reveal(frame);
    }
    void WireCardVoice(TranslationCard card){
        WireCardVoiceSide(card,card.OriginalListen,card.Original,true);
        WireCardVoiceSide(card,card.Listen,card.Body,false);
    }
    void WireCardVoiceSide(TranslationCard card,Button b,TextBox box,bool sourceSide){
        b.Name=sourceSide?"CardSourceListen":"CardListen";
        if(!sourceSide)b.SetBinding(UIElement.IsEnabledProperty,new Binding("IsEnabled"){Source=card.Copy});
        Func<string> language=()=>sourceSide?null:card.Direction;
        b.Click+=(o,e)=>ReadAloud(b,ReadText(box),language());
        b.PreviewMouseRightButtonUp+=(o,e)=>{e.Handled=true;QuickVoice(b,box,language());};
        Action stop=()=>{
            if(readButton==b)StopReading();
            if(VoiceFlyoutOpen&&voiceFlyout.PlacementTarget==b)voiceFlyout.IsOpen=false;
        };
        box.TextChanged+=(o,e)=>stop();
        b.IsVisibleChanged+=(o,e)=>{if(!b.IsVisible)stop();};
        card.Window.Closed+=(o,e)=>stop();
    }
    bool CardPlaying {get{return readButton!=null&&(readButton.Name=="CardListen"||readButton.Name=="CardSourceListen");}}
    void PaintCardVoice(bool playing){
        if(!CardPlaying)return;
        string side=readButton.Name=="CardListen"?"译文":"原文";
        readButton.Content=playing?"\uE71A":"\uE767";
        readButton.ToolTip=playing?"停止朗读"+side:"朗读"+side+" · 右键调整声音";
        System.Windows.Automation.AutomationProperties.SetName(readButton,(string)readButton.ToolTip);
        if(playing){readButton.SetResourceReference(Control.ForegroundProperty,"Accent");readButton.SetResourceReference(Control.BackgroundProperty,"Selected");}
        else{readButton.ClearValue(Control.ForegroundProperty);readButton.ClearValue(Control.BackgroundProperty);}
    }
    void ClearVoiceButton(){PaintCardVoice(false);}
    void RefreshVoiceButtons(){
        PaintCardVoice(true);
        if(voiceSettings!=null)voiceSettings.RefreshPlay();
        if(quickPanel!=null)quickPanel.RefreshPlay();
    }
    void VoiceMessage(Button b,string message,bool ok){
        if(b==webReadButton){if(!ok)b.ToolTip=message;return;}
        if(b.Name=="InputListen"&&!ok){b.ToolTip=message;var hint=b.DataContext as TextBlock;if(hint!=null)hint.Text=message;return;}
        Status(message,ok);
        if(b==Btn("StopVoiceLine")&&!ok)SpeechProblem(message);
        else if(voiceSettings.Owns(b))voiceSettings.Note(message);
        else if(quickPanel!=null&&quickPanel.Owns(b))quickPanel.Note(message);
        else if(b.Name=="CardListen"||b.Name=="CardSourceListen"){
            if(!ok)b.ToolTip=message;
            if(!ok&&b.IsVisible){var info=Prompt(Window.GetWindow(b),"暂时无法朗读",message,"知道了");info.Inform();}
        }
    }
    // A panel edits a private snapshot. Neither changing controls nor auditioning
    // a voice may change the live routing table before the user confirms it.
    sealed class VoicePanel {
        readonly Desktop app;
        internal readonly FrameworkElement Root;
        readonly ComboBox scope,engine,voices,filter,style;
        readonly Slider speed,gap,level;
        readonly Button sample,current,save,reset,star;
        readonly bool quick;
        readonly TextBox box;
        readonly string targetLanguage;
        bool updating,inherit;
        int[] available;
        VoiceProfile draft;
        internal string Code="";
        internal ReadPack Pack;
        bool Global {get{return Code=="";}}
        bool Super {get{return Pack==ReadPack.Super;}}
        int Index {get{return Super?draft.Super:draft.Moss;}}
        string FavoriteKey(int i){return Super?"super:"+Supertonic.Names[i-1]:"moss:"+ReadEngine.Voices[i];}
        internal T Find<T>(string name) where T:FrameworkElement{return (T)Root.FindName(name);}
        internal bool MenuOpen {get{return new[]{scope,engine,voices,filter,style}.Any(x=>x.IsDropDownOpen);}}
        internal bool Owns(Button b){return b==sample||b==current;}
        internal void Stop(){if(Owns(app.readButton))app.StopReading();}
        internal void Note(string text){var t=Find<TextBlock>("Feedback");t.Text=text;t.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;}
        internal VoicePanel(Desktop owner,Button anchor,TextBox text,string language){
            app=owner;quick=anchor!=null;box=text??app.output;targetLanguage=language;
            Root=(FrameworkElement)((DataTemplate)app.w.Resources["VoiceEditor"]).LoadContent();
            scope=Find<ComboBox>("Scope");engine=Find<ComboBox>("EngineChoice");voices=Find<ComboBox>("VoiceChoice");
            filter=Find<ComboBox>("Filter");style=Find<ComboBox>("Rhythm");
            speed=Find<Slider>("Speed");gap=Find<Slider>("Gap");level=Find<Slider>("Level");
            save=Find<Button>("ApplyVoice");star=Find<Button>("Star");reset=Find<Button>("ResetVoice");
            sample=Find<Button>("TryVoice");current=Find<Button>("TryText");
            foreach(var combo in new[]{scope,engine,voices,filter,style})app.PrepareMenu(combo);
            scope.ItemsSource=VoiceLanguages;filter.ItemsSource=new[]{"全部","女声","男声","收藏"};style.ItemsSource=Styles;
            scope.Visibility=quick?Visibility.Collapsed:Visibility.Visible;
            Find<Button>("More").Visibility=quick?Visibility.Visible:Visibility.Collapsed;
            if(quick){
                foreach(string name in new[]{"Rates","LevelRow","GapRow"})Find<FrameworkElement>(name).Visibility=Visibility.Collapsed;
                current.Visibility=Visibility.Collapsed;filter.Width=82;
            }
            scope.SelectionChanged+=(s,e)=>{if(!updating&&scope.SelectedIndex>=0)Load(VoiceCodes[scope.SelectedIndex]);};
            engine.SelectionChanged+=(s,e)=>{
                if(updating||engine.SelectedIndex<0)return;
                Stop();updating=true;
                if(Global)Pack=engine.SelectedIndex==0?ReadPack.Super:ReadPack.Moss;
                else {draft.Engine=engine.SelectedIndex==0?0:Code=="zh"?2:engine.SelectedIndex;Pack=app.Route(Code,draft);Changed();}
                filter.SelectedIndex=0;UpdateVoices();updating=false;UpdateHint();
            };
            filter.SelectionChanged+=(s,e)=>{if(!updating){updating=true;UpdateVoices();updating=false;}};
            voices.SelectionChanged+=(s,e)=>{
                if(updating||voices.SelectedIndex<0)return;
                int i=available[voices.SelectedIndex];if(Super)draft.Super=i;else draft.Moss=i;
                RefreshStar();Changed();
            };
            star.Click+=(s,e)=>{
                if(Index<=0)return;
                var favorites=app.voiceBook.Favorites;string key=FavoriteKey(Index);
                var list=favorites.ToList();if(!list.Remove(key))list.Add(key);
                if(!app.SavePreference(p=>VoiceBookFor(p).Favorites=list))return;
                app.voiceBook.Favorites=list;RefreshStar();
                if(filter.SelectedIndex==3)filter.SelectedIndex=0;
            };
            style.SelectionChanged+=(s,e)=>{
                if(updating||style.SelectedIndex<0)return;
                int i=draft.Style=style.SelectedIndex;
                if(i<StyleSpeeds.Length){updating=true;speed.Value=StyleSpeeds[i];gap.Value=StylePauses[i];updating=false;}
                Values();Changed();
            };
            foreach(var slider in new[]{speed,gap,level}){
                slider.ValueChanged+=(s,e)=>{
                    if(updating)return;
                    if(slider!=level){updating=true;style.SelectedIndex=draft.Style=Styles.Length-1;updating=false;}
                    Values();Changed();
                };
                slider.PreviewMouseWheel+=(s,e)=>{slider.Value+=Math.Sign(e.Delta)*slider.SmallChange;e.Handled=true;};
            }
            speed.PreviewMouseDoubleClick+=(s,e)=>{speed.Value=100;e.Handled=true;};
            foreach(int rate in new[]{75,100,125,150,200}){
                var shortcut=new Button{Content=Rate(rate),Style=(Style)app.w.Resources["Flat"],FontSize=12,Padding=new Thickness(2),MinHeight=26};
                shortcut.Click+=(s,e)=>speed.Value=rate;Find<UniformGrid>("Rates").Children.Add(shortcut);
            }
            sample.Click+=(s,e)=>Preview(sample,quick);current.Click+=(s,e)=>Preview(current,true);
            reset.Click+=(s,e)=>{Load(Code,true);Changed();inherit=!Global;Note(Global?"保存后恢复初始声音。":"保存后将跟随全局设置。");};
            save.Click+=(s,e)=>Apply();
            Find<Button>("More").Click+=(s,e)=>{
                app.OpenVoices(Code);
                if(save.IsEnabled)app.voiceSettings.Load(Code,false,draft,inherit);
            };
        }
        static VoiceBook VoiceBookFor(Preferences p){return p.Reader=VoiceBook.Load(p);}
        static string Rate(int value){return (value/100.0).ToString("0.0#")+"×";}
        void Values(){
            draft.Speed=(int)speed.Value;draft.Pause=(int)gap.Value;draft.Volume=(int)level.Value;
            Find<TextBlock>("SpeedText").Text=Rate(draft.Speed);
            Find<TextBlock>("GapText").Text=draft.Pause+" ms";
            Find<TextBlock>("LevelText").Text=draft.Volume+"%";
        }
        void Changed(){Stop();save.IsEnabled=true;inherit=false;Note("");}
        void UpdateHint(){
            string hint=Global?"未单独设置的语言使用此配置。两套模型分别选音色，语速和停顿共用。":
                (app.voiceBook.Overrides.ContainsKey(Code)?"已单独设置":"当前跟随全局")+" · 保存仅对"+VoiceLanguages[scope.SelectedIndex]+"生效";
            if(Code=="zh"&&Super)hint="默认引擎不支持中文，请在下方选择 MOSS。";
            else if(!Pack.Installed(app.FolderFor(Pack)))hint+=" · 模型未安装";
            Find<TextBlock>("Hint").Text=hint;
            if(!Global)engine.ToolTip="语言设置优先于模型管理中的默认引擎";
        }
        internal void Load(string code,bool resetDraft=false,VoiceProfile pending=null,bool resetPending=false){
            Stop();updating=true;Code=code;scope.SelectedIndex=Array.IndexOf(VoiceCodes,Code);
            draft=pending!=null?pending.Copy():resetDraft?(Global?new VoiceProfile():app.voiceBook.Default.Copy()):app.voiceBook.For(code).Copy();
            Find<TextBlock>("HeadingVoice").Text=quick?VoiceLanguages[scope.SelectedIndex]+"朗读":"朗读声音";
            Find<TextBlock>("EngineLabel").Text=Global?"音色库":"引擎";
            var route=app.Route(Global?"en":code,app.voiceBook.Default);
            Pack=Global?route:app.Route(code,draft);
            string follow=Code=="zh"&&route==ReadPack.Super?"跟随默认 · 不支持中文":"跟随默认 · "+route.Name;
            engine.ItemsSource=Global?new[]{"Supertonic 3","MOSS-TTS Nano"}:code=="zh"?new[]{follow,"MOSS-TTS Nano"}:new[]{follow,"Supertonic 3","MOSS-TTS Nano"};
            engine.SelectedIndex=Global?(Super?0:1):code=="zh"&&draft.Engine==2?1:draft.Engine;
            style.SelectedIndex=draft.Style;speed.Value=draft.Speed;gap.Value=draft.Pause;level.Value=draft.Volume;
            Values();filter.SelectedIndex=0;UpdateVoices();UpdateHint();
            current.IsEnabled=!string.IsNullOrWhiteSpace(box.Text);reset.Content=Global?"重置":"跟随全局";
            save.IsEnabled=pending!=null;inherit=resetPending;Note(pending==null?"":"已带入快捷面板的调整，保存后生效。");RefreshPlay();updating=false;
        }
        string VoiceLabel(int i){
            if(i==0)return "自动匹配";
            if(!Super)return ReadEngine.Labels[i];
            var id=Supertonic.Names[i-1];return (id[0]=='F'?"女声 ":"男声 ")+id[1]+"  ·  "+id;
        }
        void UpdateVoices(){
            int group=filter.SelectedIndex;
            available=Enumerable.Range(0,Super?Supertonic.Names.Length+1:ReadEngine.Voices.Length).Where(i=>group==0||i>0&&(group==3?app.voiceBook.Favorites.Contains(FavoriteKey(i)):VoiceLabel(i).Contains(group==1?"女声":"男声"))).ToArray();
            int selected=Array.IndexOf(available,Index);
            if(selected>=0){voices.ItemsSource=available.Select(i=>VoiceLabel(i)).ToArray();voices.SelectedIndex=selected;}
            else {
                // Keep the active voice visible when browsing a different group.
                voices.ItemsSource=new[]{VoiceLabel(Index)+"（当前）"}.Concat(available.Select(i=>VoiceLabel(i))).ToArray();
                available=new[]{Index}.Concat(available).ToArray();voices.SelectedIndex=0;
            }
            bool empty=group==3&&!available.Any(i=>i>0&&app.voiceBook.Favorites.Contains(FavoriteKey(i)));
            if(empty)Note("这个音色库还没有收藏。选择音色后点击星标即可收藏。");
            else if(Find<TextBlock>("Feedback").Text.StartsWith("这个音色库"))Note("");
            voices.IsEnabled=!empty;RefreshStar();
        }
        void RefreshStar(){
            star.IsEnabled=Index>0&&voices.SelectedIndex>=0;
            bool saved=star.IsEnabled&&app.voiceBook.Favorites.Contains(FavoriteKey(Index));
            star.Content=saved?"\uE735":"\uE734";star.ToolTip=saved?"取消收藏":"收藏音色";
        }
        internal void RefreshPlay(){
            bool playing=app.readButton==sample;
            sample.Content=playing?"停止":quick&&!string.IsNullOrWhiteSpace(box.Text)?"试听当前文字":"试听示例";
            sample.Tag=playing?"\uE71A":"\uE768";current.Content=app.readButton==current?"停止":"试听译文";
        }
        void Preview(Button button,bool useText){
            if(app.readButton==button){Stop();return;}
            string text=useText?ReadText(box):"";
            string code=Global?(Super?"en":"zh"):Code;
            if(string.IsNullOrWhiteSpace(text)){
                int index=Array.IndexOf(Supertonic.Codes,code);
                text=index>0?Supertonic.Examples[index]:"你好，欢迎使用译窗。这是一段本地朗读示例。";
            }else{
                var match=app.Plan(text,quick?targetLanguage:app.Target,false).FirstOrDefault(l=>Global?(l.Lang!="zh"||!Super):l.Lang==Code);
                if(match==null){Note("没有匹配的文字，请切换语言或试听示例。");return;}
                code=match.Lang;text=match.Text;
            }
            app.PlayLines(button,Supertonic.Chunks(text,code).Select(t=>app.MakeLine(t,code,draft,Pack)).ToArray());
        }
        void Apply(){
            Stop();var value=draft.Copy();
            Action<VoiceBook> update=book=>{
                if(Global)book.Default=value;
                else if(inherit)book.Overrides.Remove(Code);
                else book.Overrides[Code]=value;
            };
            if(!app.SavePreference(p=>update(VoiceBookFor(p)))){Note("无法保存，请重试。");return;}
            update(app.voiceBook);save.IsEnabled=false;UpdateHint();Note("已保存，下次朗读生效。");
            if(quick&&app.VoiceFlyoutOpen){
                if(app.voiceSettings.Root.IsVisible&&app.voiceSettings.Code==Code)app.voiceSettings.Load(Code);
                app.voiceFlyout.IsOpen=false;
            }
        }
    }
}
}
