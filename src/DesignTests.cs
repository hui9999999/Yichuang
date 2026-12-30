#if TESTING
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
namespace Yichuang {
public partial class Desktop {
    Action<Window,StackPanel,Button> testTermDialog;
    async Task CheckTranslationPages(){
        var originalWidth=w.Width;var originalHeight=w.Height;
        w.Width=1080;w.Height=690;
        Page(2);await Task.Delay(350);w.UpdateLayout();
        SaveSelectionPreview((FrameworkElement)w.Content,"screen-light.png");
        if(Get<ScrollViewer>("Page2").ScrollableHeight>1)throw new Exception("screen default layout: "+Get<ScrollViewer>("Page2").ScrollableHeight);
        if(Get<TextBlock>("CaptureKey").Text!=ShortcutName(bindings[4]))throw new Exception("capture shortcut");
        var review=new Window{ShowInTaskbar=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.Height,Width=470,Opacity=0,Left=-5000,Top=-5000};
        StyleWindow(review);
        var check=CreateCard(review,240);
        await FillCard(check,"吾輩猫 ℃。名前圭祀無 0。",Target,false,screenshot:true,shot:new ShotData{Language="auto"},review:true);
        review.Show();review.UpdateLayout();
        if(check.Job!=null||check.Switcher.IsVisible||check.Reader.IsVisible||!check.Tools.Edit.IsVisible||check.Tools.Edit.IsReadOnly||review.ActualHeight>360)throw new Exception("unexpected screenshot review state");
        SaveSelectionPreview((FrameworkElement)review.Content,"ocr-review.png");
        review.Close();if(!check.Closed||check.Job!=null)throw new Exception("cancelled screenshot was accepted");
        Get<RadioButton>("ScreenTab2").IsChecked=true;w.UpdateLayout();
        var size=Get<Slider>("CaptionSize");size.Value=38;Get<Slider>("OpacitySlider").Value=0;Get<Slider>("Interval").Value=3000;
        if(watchStyle.Size!=38||regionSample.Translated.Text!=CaptionTranslation||Get<TextBlock>("SampleInterval").Text!="3000 毫秒"||((System.Windows.Media.SolidColorBrush)regionSample.Panel.Background).Color.A!=0)throw new Exception("caption preview");
        string screenFile=Path.GetTempFileName();
        try{
            ModelSettings.Store(screenFile,new Preferences{Terms="saved term",IdleMinutes=60,Start=false});
            RememberArea(new System.Drawing.Rectangle(20,20,250,80));currentArea.Name="字幕区域";currentArea.Left=332;
            StoreScreenOptions(screenFile);
            var stored=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(screenFile));
            if(stored.Screen.Areas.Count!=1||stored.Screen.Areas[0].Name!="字幕区域"||stored.Screen.Areas[0].Left!=332||stored.Screen.Style.Size!=38)throw new Exception("watch settings roundtrip");
            if(stored.CaptionSize!=38||stored.Interval!=3000||stored.Opacity!=0||stored.Language!=Vision.Language||stored.Start||stored.IdleMinutes!=60||stored.Terms!="saved term")throw new Exception("screen preferences merge");
        }finally{File.Delete(screenFile);}
        Theme(2);w.Width=810;w.Height=540;
        region=new System.Threading.CancellationTokenSource();UpdateScreenActions();
        if((string)Btn("Watch").Content!="停止区域翻译")throw new Exception("live controls");
        await Task.Delay(190);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"screen-dark.png");
        StopWatch();Get<ScrollViewer>("Page2").ScrollToBottom();w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"screen-bottom.png");
        Btn("ResetCaption").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(size.Value!=20||Get<Slider>("Interval").Value!=400||Get<Slider>("OpacitySlider").Value!=84||screenSave.IsEnabled)throw new Exception("caption reset");
        Page(3);ShowWebRegistration(true);Get<RadioButton>("WebEdge").IsChecked=true;
        Get<RadioButton>("WebOnly").IsChecked=true;await Task.Delay(190);w.UpdateLayout();
        if(!Btn("Remove").IsVisible||Get<TextBlock>("WebAddress").Text!="edge://extensions/"||Get<TextBlock>("WebEnglish").IsVisible||!Get<TextBlock>("WebChinese").IsVisible)throw new Exception("Edge preview");
        SaveSelectionPreview((FrameworkElement)w.Content,"web-dark.png");
        ShowWebRegistration(false);Get<RadioButton>("WebChrome").IsChecked=true;Get<RadioButton>("WebOriginal").IsChecked=true;
        if(Btn("Remove").IsVisible||Get<TextBlock>("WebAddress").Text!="chrome://extensions/"||!Get<TextBlock>("WebEnglish").IsVisible||Get<TextBlock>("WebChinese").IsVisible)throw new Exception("Chrome preview");
        Get<RadioButton>("WebBoth").IsChecked=true;Theme(1);w.Width=originalWidth;w.Height=originalHeight;
        UpdateWebState();await Task.Delay(200);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"web-light.png");
        if(!Get<TextBlock>("WebEnglish").IsVisible||!Get<TextBlock>("WebChinese").IsVisible||Get<ScrollViewer>("Page3").ScrollableHeight>1)throw new Exception("web default layout: "+Get<ScrollViewer>("Page3").ScrollableHeight);
        Page(0);
    }
    async Task CheckPreferences(){
        Status("已打开偏好设置");Page(5);Get<RadioButton>("Look1").IsChecked=true;
        await Task.Delay(280);w.UpdateLayout();
        SaveSelectionPreview((FrameworkElement)w.Content,"pref-general.png");
        if(dark||Get<ScrollViewer>("PrefScroll").ScrollableHeight>1)throw new Exception("general height: "+Get<ScrollViewer>("PrefScroll").ScrollableHeight);
        var path=Path.GetTempFileName();
        try{
            ModelSettings.Store(path,new Preferences{Language="en-US",Terms="old",Retention=3,Bindings=bindings,InputEnhanced=false,InputMode=2,InputCompatible=new[]{"sample"},InputDisabled=new[]{"skip"}});
            PatchPreferences(path,p=>p.Terms="example=例子");
            var saved=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path));
            if(saved.InputEnhanced||saved.InputMode!=2||saved.InputCompatible[0]!="sample"||saved.InputDisabled[0]!="skip"||saved.Terms!="example=例子"||saved.Retention!=3||saved.Language!="en-US"||saved.Bindings[4]!=bindings[4])throw new Exception("preference merge");
        }finally{File.Delete(path);}
        Get<RadioButton>("PrefTab1").IsChecked=true;
        if(!Get<RadioButton>("Look1").IsVisible||Get<CheckBox>("AutoSelect").IsVisible)throw new Exception("appearance separation");
        Btn("GoSelection").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));w.UpdateLayout();
        var nav=Get<RadioButton>("Nav9");var hub=Get<ComboBox>("HubModel");
        if(!hub.IsVisible||Get<ComboBox>("GlobalModel").IsVisible||nav.IsChecked!=true||System.Windows.Automation.AutomationProperties.GetItemStatus(nav)!="已关闭")throw new Exception("selection navigation");
        selectionPreferred=true;UpdateSelectionHint();
        if(System.Windows.Automation.AutomationProperties.GetItemStatus(nav)!="已暂停")throw new Exception("selection pause");
        selectionPreferred=false;UpdateSelectionHint();
        string globalLanguage=Target;var lang=Get<ComboBox>("SelectionTarget");lang.SelectedItem="韩语";
        if(PopupLanguage(false,false,false)!="韩语"||PopupLanguage(true,false,false)!=globalLanguage||
            PopupLanguage(false,true,false)!=globalLanguage||PopupLanguage(false,false,true)!=globalLanguage||Target!=globalLanguage)throw new Exception("selection target");
        lang.SelectedIndex=0;if(SelectionLanguage!=globalLanguage)throw new Exception("selection language follow");
        Btn("ChangePhrase").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(Get<TextBlock>("PhraseResult").Text!="机器学习")throw new Exception("phrase sample");
        Get<TextBox>("PhraseSample").Select(0,7);
        if(Get<TextBlock>("PhraseResult").Text!="机器")throw new Exception("phrase drag");
        Btn("ChangePhrase").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        selecting=true;
        try{hub.SelectedIndex=1;if(hub.SelectedIndex!=0||selectionModelBox.SelectedIndex!=0)throw new Exception("busy scene rollback");}
        finally{selecting=false;}
        hub.SelectedIndex=1;
        if(selectionModelBox.SelectedIndex!=1||!catalog.Scenes.ContainsKey(SelectionScene)||catalog.Scenes.ContainsKey(InputScene))throw new Exception("selection model");
        RefreshModels();if(hub.SelectedIndex!=1)throw new Exception("selection scene refresh");
        hub.SelectedIndex=0;
        var icon=Get<CheckBox>("IconPrompt");icon.IsChecked=true;icon.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(220);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"pref-selection.png");
        hub.IsDropDownOpen=true;await Task.Delay(200);w.UpdateLayout();
        if(!Part<Border>(hub,"Flyout").IsVisible)throw new Exception("scene menu");
        hub.IsDropDownOpen=false;
        Page(10);w.UpdateLayout();
        if(!Get<CheckBox>("InputAuto").IsVisible||System.Windows.Automation.AutomationProperties.GetItemStatus(Get<RadioButton>("Nav10"))!="已开启"||hub.SelectedIndex!=0)throw new Exception("input navigation");
        hub.SelectedIndex=1;
        if(inputModelBox.SelectedIndex!=1||!catalog.Scenes.ContainsKey(InputScene)||catalog.Scenes.ContainsKey(SelectionScene))throw new Exception("input scene");
        hub.SelectedIndex=0;
        var draft=Get<TextBlock>("DemoDraft");string before=draft.Text;
        Btn("DemoOrb").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(220);w.UpdateLayout();
        if(!Btn("DemoReplace").IsVisible||draft.Text!=before)throw new Exception("input preview");
        SaveSelectionPreview((FrameworkElement)w.Content,"input-hub.png");
        Btn("DemoReplace").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!Btn("DemoUndo").IsVisible||draft.Text!=Get<TextBlock>("DemoTranslation").Text)throw new Exception("input demo replace");
        Btn("DemoUndo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!Btn("DemoOrb").IsVisible||draft.Text!=before)throw new Exception("input demo undo");
        Btn("InputOptions").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Btn("InputManage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(220);Get<StackPanel>("InputDetails").BringIntoView();w.UpdateLayout();
        var pref=Get<ScrollViewer>("Page10");pref.ScrollToVerticalOffset(Math.Max(0,pref.VerticalOffset-76));w.UpdateLayout();
        if(!Btn("InputPick").IsVisible||Get<StackPanel>("InputRuleList").Children.Count!=3)throw new Exception("input app management");
        SaveSelectionPreview((FrameworkElement)w.Content,"input-settings.png");
        if(!Checked("FeishuComposer")||!Btn("InputZonePick").IsEnabled)throw new Exception("visual default");
        Get<CheckBox>("FeishuComposer").IsChecked=false;
        if(CurrentInputPolicy(false).VisualAllowed("feishu"))throw new Exception("Feishu opt out");
        var fixtureZone=InputZone.Create("Editor",new System.Drawing.Rectangle(0,0,900,500),new System.Drawing.Rectangle(240,400,620,60),96);
        if(RememberZone("chrome",fixtureZone)||!RememberZone("fixture",fixtureZone)||!CurrentInputPolicy(false).VisualAllowed("fixture"))throw new Exception("remember input zone");
        Get<CheckBox>("FeishuComposer").IsChecked=true;
        if(!CurrentInputPolicy(false).VisualAllowed("feishu"))throw new Exception("Feishu opt in");
        Get<CheckBox>("FeishuComposer").BringIntoView();pref.ScrollToVerticalOffset(Math.Max(0,pref.VerticalOffset-126));await Task.Delay(230);w.UpdateLayout();
        SaveSelectionPreview((FrameworkElement)w.Content,"input-zones.png");
        Get<CheckBox>("FeishuComposer").IsChecked=false;
        ResetInputPreferences();if(!CurrentInputPolicy(false).VisualAllowed("feishu")||inputZones.Count!=0||CurrentInputPolicy(false).VisualAllowed("fixture"))throw new Exception("reset input zones");
        System.Drawing.Rectangle picked;
        PickRegion(false,null,new System.Drawing.Rectangle(0,0,840,460),out picked,true,true);
        var simulated=new DraftExchange{Stage="复制草稿",Reason="private-demo",Kind="private-demo",Visual="private-demo",Retried=true};
        for(int i=0;i<12;i++)RecordDraft(simulated,i%2==1,i%3==1,i);
        Btn("DraftShow").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(240);w.UpdateLayout();
        string recent=Get<TextBlock>("DraftRecords").Text;
        if(!Btn("DraftCopy").IsVisible||!Btn("DraftCopy").IsEnabled||recent.Split('\n').Length!=10||recent.Contains("private-demo")||
            !recent.StartsWith("撤销")||!recent.EndsWith(" · 2 ms"))throw new Exception("draft history capacity or privacy");
        SaveSelectionPreview((FrameworkElement)w.Content,"input-diagnostics.png");
        Btn("DraftClear").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(recentDrafts.Count!=0||Btn("DraftCopy").IsEnabled||Get<TextBlock>("DraftRecords").Text.Contains("ms"))throw new Exception("draft history clear");
        Btn("DraftShow").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Btn("InputManage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Btn("InputOptions").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Page(9);w.UpdateLayout();
        if(Btn("PromptPreview").Content!=null||!Btn("PromptPreview").IsVisible)throw new Exception("icon preview");
        ActivateModel(catalog.Profiles[0]);
        if((string)Btn("PromptPreview").Content!="云端翻译")throw new Exception("cloud preview warning");
        ActivateModel(ModelProfile.Builtin);
        Btn("PromptPreview").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!Get<Border>("ResultPreview").IsVisible)throw new Exception("preview click");
        Get<RadioButton>("DirectSelection").IsChecked=true;
        if(confirmSelection||icon.IsEnabled||!Get<Border>("ResultPreview").IsVisible)throw new Exception("direct preview");
        Get<RadioButton>("ConfirmSelection").IsChecked=true;icon.IsChecked=false;icon.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!confirmSelection||!icon.IsEnabled||!Btn("PromptPreview").IsVisible)throw new Exception("confirm preview");
        Page(5);Get<RadioButton>("PrefTab2").IsChecked=true;
        ChangeShortcut(keyFields[4],bindings[3]);if(bindings[4]!=256+'W'||!Get<TextBlock>("KeyStatus").Text.Contains("其他操作"))throw new Exception("duplicate shortcut");
        var handle=new System.Windows.Interop.WindowInteropHelper(w).Handle;
        const int testKey=0x7A; // Ctrl+Alt+Shift+F11, held only for the synchronous check.
        bool held=RegisterHotKey(handle,98,7,testKey);
        try{
            hwnd=handle;ChangeShortcut(keyFields[4],7*256+testKey);
            if(bindings[4]!=256+'W'||!Get<TextBlock>("KeyStatus").Text.Contains("占用"))throw new Exception("occupied shortcut");
        }finally{if(held)UnregisterHotKey(handle,98);hwnd=IntPtr.Zero;}
        ChangeShortcut(keyFields[4],0);if(Get<TextBlock>("CaptureKey").Text!="已禁用")throw new Exception("disable shortcut");
        Btn("ResetKeys").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(bindings[4]!=256+'W')throw new Exception("reset shortcuts");
        await Task.Delay(210);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"pref-keys.png");
        Status("本地模型已就绪");Page(7);await Task.Delay(250);w.UpdateLayout();
        if(!Get<Border>("TermEmpty").IsVisible||Btn("AddTerm").IsVisible)throw new Exception("empty book");
        SaveSelectionPreview((FrameworkElement)w.Content,"term-empty.png");
        TermTests.Run();
        var sample=TermBook.FromText("bank=银行\nbank=河岸\ncausal inference=因果推断\nLLM=大语言模型","通用","简体中文");
        sample.Entries[0].Senses[0].Context="loan, deposit";sample.Entries[0].Senses[1].Context="river, shore";sample.Entries[1].Mode="固定译法";sample.Entries[2].Aliases="LLMs";
        sample.Groups.Add("人工智能");sample.Entries[2].Group="人工智能";CommitTerms(sample);
        testTermDialog=(host,fields,ok)=>{
            if(host.ActualHeight>440||!ok.IsDefault)throw new Exception("simple form too tall");
            SaveSelectionPreview((FrameworkElement)host.Content,"term-new.png");
            var word=(TextBox)LogicalTreeHelper.FindLogicalNode(fields,"WordInput");
            var value=(TextBox)LogicalTreeHelper.FindLogicalNode(fields,"TranslationInput");
            word.Text="机器学习";
            if(Target==Engine.Languages[0]&&(string)((ComboBox)LogicalTreeHelper.FindLogicalNode(fields,"TermDestination")).SelectedItem!="英语")throw new Exception("auto term target");
            word.Text="machine learning";value.Text="机器学习";
            ((Button)LogicalTreeHelper.FindLogicalNode(host,"SaveAgain")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(word.Text!=""||value.Text!=""||book.Entries.Count!=4)throw new Exception("repeat term");
            word.Text="treatment";value.Text="处理";
            ((Button)LogicalTreeHelper.FindLogicalNode(fields,"MoreMeanings")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((TextBox)LogicalTreeHelper.FindLogicalNode(fields,"Sense1")).Text="治疗";
            var tag=(TextBox)LogicalTreeHelper.FindLogicalNode(fields,"Keyword1");tag.Text="patient,clinical,";tag.Text="therapy";
            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        try{
            EditTerm(null,"","","简体中文",null,w);
            if(book.Entries.Count!=5||book.Entries[4].Senses[0].Value!="处理"||book.Entries[4].Senses[1].Context!="patient、clinical、therapy")throw new Exception("add meanings");
            testTermDialog=(host,fields,ok)=>{
                if(host.Title.Contains("记住"))SaveSelectionPreview((FrameworkElement)host.Content,"term-quick.png");
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            EditTerm(book.Entries[0],"","","简体中文",null,w);
            QuickTerm("bank","堤岸","简体中文",()=>{throw new Exception("unexpected rerun");});
            if(book.Entries[0].Senses.Count!=3)throw new Exception("quick add sense");
            testTermDialog=(host,fields,ok)=>{
                var pick=(TextBox)LogicalTreeHelper.FindLogicalNode(fields,"PickSource");var input=(TextBox)LogicalTreeHelper.FindLogicalNode(fields,"WordInput");
                if(input.Text!="")throw new Exception("partial selection copied whole sentence");
                pick.Select(4,4);if(input.Text!="bank"||((TextBox)LogicalTreeHelper.FindLogicalNode(fields,"TranslationInput")).Text!="银行")throw new Exception("select source fragment");
            };
            var left=new TextBox{Text="The bank is open."};var right=new TextBox{Text="银行开门了。"};right.Select(0,2);
            AttachTermMenu(right,left,()=>"简体中文",null,()=>true)();
            testTermDialog=(host,fields,ok)=>ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ManageGroups();
            testTermDialog=(host,fields,ok)=>{((TextBox)fields.Children[fields.Children.Count-1]).Text="bank=金融机构";ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));};
            EditFileTerms("test.md");if(documentTerms["test.md"]!="bank=金融机构"||book.Entries[0].Senses.Count!=3)throw new Exception("file scope");
            documentTerms.Remove("test.md");
            testTermDialog=(host,fields,ok)=>{
                host.UpdateLayout();SaveSelectionPreview((FrameworkElement)host.Content,"term-editor.png");
                ((Expander)LogicalTreeHelper.FindLogicalNode(fields,"TryTerm")).IsExpanded=true;
                ((TextBox)LogicalTreeHelper.FindLogicalNode(fields,"SampleSentence")).Text="The river bank";
                ((Button)LogicalTreeHelper.FindLogicalNode(fields,"CheckMeaning")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(!((TextBlock)LogicalTreeHelper.FindLogicalNode(fields,"PreviewResult")).Text.Contains("河岸"))throw new Exception("preview match");
                ((Button)LogicalTreeHelper.FindLogicalNode(fields,"Prefer1")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(((TextBox)LogicalTreeHelper.FindLogicalNode(fields,"Sense0")).Text!="河岸")throw new Exception("default sense");
                ((Expander)LogicalTreeHelper.FindLogicalNode(fields,"AdvancedTerms")).IsExpanded=true;
                host.UpdateLayout();var bottom=ok.TranslatePoint(new Point(0,ok.ActualHeight),host).Y;
                if(host.ActualHeight>host.MaxHeight+1||!ok.IsVisible||bottom>host.ActualHeight||bottom<ok.ActualHeight)throw new Exception("term window overflow");
            };
            EditTerm(book.Entries[0],"","","简体中文",null,w);
        }finally{testTermDialog=null;}
        if(book.Entries[0].Senses[0].Value!="银行")throw new Exception("cancel term edit");
        Get<TextBox>("TermSearch").Text="河岸";
        if(Get<StackPanel>("TermRows").Children.Count!=3)throw new Exception("term search");
        Get<TextBox>("TermSearch").Clear();((RadioButton)Get<WrapPanel>("TermGroups").Children[2]).IsChecked=true;
        if(Get<StackPanel>("TermRows").Children.Count!=3)throw new Exception("term group");
        ((RadioButton)Get<WrapPanel>("TermGroups").Children[0]).IsChecked=true;
        await Task.Delay(280);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"pref-terms.png");
        Page(5);Get<RadioButton>("PrefTab0").IsChecked=true;
        Get<RadioButton>("Look2").IsChecked=true;w.Width=810;w.Height=540;
        for(int i=0;i<4;i++){
            Get<RadioButton>("PrefTab"+i).IsChecked=true;await Task.Delay(220);w.UpdateLayout();
            if(!dark||!Get<StackPanel>("PrefBody"+i).IsVisible)throw new Exception("preferences tab "+i);
            SaveSelectionPreview((FrameworkElement)w.Content,"pref-dark"+i+".png");
        }
        Page(9);await Task.Delay(220);w.UpdateLayout();
        SaveSelectionPreview((FrameworkElement)w.Content,"selection-dark.png");
        Btn("ToggleCompatibility").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(220);w.UpdateLayout();
        SaveSelectionPreview((FrameworkElement)w.Content,"pref-compat.png");
        Btn("ToggleCompatibility").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Page(10);pref.ScrollToTop();await Task.Delay(220);w.UpdateLayout();
        if(!Get<RadioButton>("Nav10").IsVisible||!Btn("DemoOrb").IsVisible||Get<ScrollViewer>("RailScroll").ScrollableHeight>1)throw new Exception("small input page: "+Get<ScrollViewer>("RailScroll").ScrollableHeight);
        SaveSelectionPreview((FrameworkElement)w.Content,"input-dark.png");
        FoldRail();w.UpdateLayout();
        if(!Part<System.Windows.Shapes.Ellipse>(Get<RadioButton>("Nav10"),"StateDot").IsVisible)throw new Exception("collapsed indicator");
        FoldRail();
        Page(7);await Task.Delay(240);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"term-dark.png");
        testTermDialog=(host,fields,ok)=>{
            ((Expander)LogicalTreeHelper.FindLogicalNode(fields,"AdvancedTerms")).IsExpanded=true;host.UpdateLayout();SaveSelectionPreview((FrameworkElement)host.Content,"term-advanced.png");
        };
        try{EditTerm(book.Entries[1],"","","简体中文",null,w);}finally{testTermDialog=null;}
        Btn("TermFilters").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Get<ComboBox>("TermMode").SelectedIndex=3;
        if(Get<StackPanel>("TermRows").Children.Count!=3)throw new Exception("filter mode");
        Btn("TermReset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var many=book.Copy();for(int i=0;i<16;i++)many.Merge(TermBook.FromText("term"+i+"=示例"+i,"通用","简体中文"));
        Get<TextBox>("TermSearch").Text="bank";CommitTerms(many,many.Entries[20].Key);
        if(termPage!=2||Get<TextBox>("TermSearch").Text!=""||Get<StackPanel>("TermRows").Children.Count!=3)throw new Exception("find saved term");
        CommitTerms(new TermBook());
        Get<RadioButton>("PrefTab0").IsChecked=true;Get<RadioButton>("Look1").IsChecked=true;w.Width=1080;w.Height=690;Page(0);
    }
    static void SaveTray(TrayMenu menu,string file){
        if(!menu.Visible||!System.Windows.Forms.Screen.FromControl(menu).WorkingArea.Contains(menu.Bounds))throw new Exception("tray off screen: "+menu.Bounds);
        foreach(System.Windows.Forms.ToolStripItem item in menu.Items){
            if(item.Visible&&!menu.ClientRectangle.Contains(item.Bounds))throw new Exception("clipped tray row: "+item.Text+" "+item.Bounds+" in "+menu.ClientRectangle);
        }
        using(var bmp=new System.Drawing.Bitmap(menu.Width,menu.Height)){
            menu.DrawToBitmap(bmp,menu.ClientRectangle);bmp.Save(file,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    public void InspectTray(){
        var menu=(TrayMenu)tray.ContextMenuStrip;
        var screen=System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
        Action show=()=>menu.Show(new System.Drawing.Point(screen.Right-1,screen.Bottom-1),System.Windows.Forms.ToolStripDropDownDirection.AboveLeft);
        var open=(TrayItem)menu.Items[0];var watch=(TrayItem)menu.Items[3];var manage=(TrayItem)menu.Items[7];
        var models=(TrayMenu)manage.DropDown;
        try{
            menu.Opacity=models.Opacity=0;
            Theme(1);selectionTimer.IsEnabled=true;show();
            SaveTray(menu,"tray-light.png");
            if(manage.HasDropDownItems||!((TrayItem)menu.Items[4]).Checked||menu.Items[5].Enabled||open.Hint!="Alt+E"||watch.Hint!="Alt+T"||localMenu.Hint!="加载模型")throw new Exception("tray initial state");
            menu.Items[4].PerformClick();menu.Close();
            if(selectionTimer.IsEnabled||Checked("AutoSelect"))throw new Exception("tray toggle");
            catalog.Profiles.Add(new ModelProfile{Name="Ollama & local translation model with a very long name",Endpoint="http://127.0.0.1:11434/v1/"});
            catalog.Profiles.Add(new ModelProfile{Name="Cloud"});
            bindings[2]=0;bindings[5]=1792+0x7B;
            var active=region=new System.Threading.CancellationTokenSource();
            pinned.Add(new TranslationCard());
            Theme(2);show();menu.Items[2].Select();SaveTray(menu,"tray-dark.png");
            if(!manage.HasDropDownItems||models.Items.Count!=3||((TrayItem)menu.Items[4]).Checked||open.Hint!=""||watch.Hint!="Ctrl+Alt+Shift+F12"||watch.Text!="停止区域翻译")throw new Exception("tray live state");
            manage.ShowDropDown();SaveTray(models,"tray-models.png");manage.HideDropDown();
            if(!menu.Items[5].Enabled||((TrayItem)menu.Items[5]).Hint!="1 个")throw new Exception("tray pin counter");
            watch.PerformClick();menu.Close();if(region!=null||!active.IsCancellationRequested)throw new Exception("stop region");
            active.Dispose();
            bindings[2]=256+'E';bindings[5]=256+'T';show();menu.Items[2].Select();SaveTray(menu,"tray-repeat.png");
            if(models.Items.Count!=3||watch.Text!="开始区域翻译")throw new Exception("tray reopen");
            menu.Close();pinned.Clear();catalog.Profiles.Clear();show();
            if(manage.HasDropDownItems)throw new Exception("removed model remained in menu");
            File.WriteAllText("tray-test.txt","Tray menu passed");
        }finally{menu.Close();idleTimer.Stop();selectionTimer.Stop();tray.Dispose();engine.Dispose();}
    }
    public void InspectMenus(){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;w.Left=-6000;w.Top=-6000;w.WindowStartupLocation=WindowStartupLocation.Manual;
        w.Loaded+=async(o,a)=>{
            try{
                Theme(1);Page(0);Get<CheckBox>("ReduceMotion").IsChecked=false;
                await CheckHistory();
                catalog.Profiles.Add(new ModelProfile{Name="DeepSeek Flash"});catalog.Profiles.Add(new ModelProfile{Name="Hunyuan-MT-7B",Endpoint=ModelProfile.SiliconFlow,Model="tencent/Hunyuan-MT-7B"});RefreshModels();
                SetPair("Today I want to go to Beijing, tomorrow I want to go to Shanghai, and next year I want to go to Tianjin.","今天我想去北京，明天想去上海，明年想去天津。");mainVersions.Bind(source.Text,Target,output.Text,engine.Active.Label);Status("本地模型就绪");
                await Task.Delay(210);SaveSelectionPreview((FrameworkElement)w.Content,"modern.png");
                await CheckTranslationPages();await CheckDesktopInput();await CheckPreferences();
                foreach(var id in new[]{"GlobalModel","EditorTarget","WritingStyle","Retention","IdleDelay","ModelId"}){
                    if(id=="Retention")Page(5);if(id=="ModelId"){Page(6);EditModel(null);}
                    if(id=="IdleDelay"){
                        Btn("TogglePolicy").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(190);
                        var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
                        if(Get<ComboBox>(id).Items.Count!=6||Get<ComboBox>(id).SelectedIndex!=2||string.IsNullOrEmpty(Get<TextBlock>("LocalState").Text)||SelectedIdleMinutes()!=15||serializer.Deserialize<Preferences>("{}").IdleMinutes!=15||serializer.Deserialize<Preferences>(serializer.Serialize(new Preferences{IdleMinutes=0})).IdleMinutes!=0)throw new Exception("idle settings");
                        w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"local-controls.png");
                    }
                    var box=Get<ComboBox>(id);w.UpdateLayout();box.IsDropDownOpen=true;await Task.Delay(200);
                    var fly=Part<Border>(box,"Flyout");if(fly==null||!fly.IsVisible)throw new Exception("menu closed: "+id);
                    SaveSelectionPreview((FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent(fly),id+"-menu.png");
                    if(id=="EditorTarget"){
                        var query=Part<TextBox>(box,"Query");query.Text="English";await Task.Delay(50);
                        if(FilterMenu(box,query.Text).Count!=1||Target!="自动互译")throw new Exception("language filter");
                    }
                    box.IsDropDownOpen=false;
                }
                CloseEditor();Page(6);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"embedded-models.png");var scenePanel=Get<Expander>("ScenePanel");var taskPanel=Get<Expander>("TaskPanel");
                scenePanel.IsExpanded=taskPanel.IsExpanded=true;await Task.Delay(250);w.UpdateLayout();scenePanel.BringIntoView();await Task.Delay(120);w.UpdateLayout();
                if(!Get<TextBlock>("TaskSummary").Text.Contains("运行中"))throw new Exception("task summary did not refresh");
                SaveSelectionPreview((FrameworkElement)w.Content,"scene-models.png");
                scenePanel.IsExpanded=taskPanel.IsExpanded=false;
                var runtimePanel=Get<Expander>("RuntimePanel");runtimePanel.IsExpanded=true;
                var fast=(StackPanel)((Border)Get<StackPanel>("RuntimeRows").Children[0]).Child;
                var idle=(ComboBox)((DockPanel)fast.Children[2]).Children[0];
                var wake=(CheckBox)((DockPanel)fast.Children[3]).Children[0];
                var policy=(DockPanel)fast.Children[4];var swap=(CheckBox)policy.Children[0];var hint=(TextBlock)((StackPanel)policy.Children[1]).Children[1];
                var more=(Expander)fast.Children[5];
                if(more.IsExpanded||!hint.Text.Contains("保留此模型"))throw new Exception("initial policy");
                swap.IsChecked=true;swap.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(!catalog.SwitchFastFlow||!hint.Text.Contains("重新加载"))throw new Exception("switch policy help");
                await Task.Delay(250);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"runtime-light.png");
                idle.SelectedIndex=1;wake.IsChecked=false;wake.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(engine.AutoStart||Checked("Start")||SelectedIdleMinutes()!=10||idleMinutes!=10)throw new Exception("fast settings sync");
                Theme(2);w.Width=810;w.Height=540;more.IsExpanded=true;await Task.Delay(250);w.UpdateLayout();
                var viewport=Get<ScrollViewer>("Page6");
                if(more.TranslatePoint(new Point(0,more.ActualHeight),viewport).Y>viewport.ActualHeight+2)throw new Exception("advanced controls below visible area");
                if(((Border)Get<StackPanel>("RuntimeRows").Children[0]).Child!=fast)throw new Exception("expansion replaced controls");
                SaveSelectionPreview((FrameworkElement)w.Content,"runtime-narrow.png");
                Get<CheckBox>("ReduceMotion").IsChecked=true;idle.SelectedIndex=2;wake.IsChecked=true;wake.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                swap.IsChecked=false;swap.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));runtimePanel.IsExpanded=false;
                Page(0);Theme(2);Get<CheckBox>("ReduceMotion").IsChecked=true;w.Width=810;w.Height=540;await Task.Delay(120);SaveSelectionPreview((FrameworkElement)w.Content,"narrow.png");
                FoldRail();w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"folded.png");
                ApplyRetention(1);
                Remember("你好，我是康慧，今天我站在这里，首先要感谢","Hello, I'm Kang Hui. First of all, I'd like to thank you.",Target,engine.Active.Label,"自然流畅","文本");
                Remember("The clouds are clearing.","云层正在散去。",Target,engine.Active.Label,"自然流畅","划词");
                Page(4);Get<TextBox>("HistoryQuery").Text="云层";w.UpdateLayout();
                if(Get<ListBox>("History").Items.Count!=1)throw new Exception("history filter");
                Get<TextBox>("HistoryQuery").Clear();w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"history-narrow.png");
                Theme(1);w.Width=1080;w.Height=690;FoldRail();await Task.Delay(150);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"history.png");
                var demo=new Window{ShowActivated=false,ShowInTaskbar=false,Width=372,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,Opacity=0};StyleWindow(demo);
                var example=CreateCard(demo,260);demo.Show();
                await FillCard(example,"醋酸铜","英语",false,"Copper acetate");example.Alternatives.Bind("醋酸铜","英语","Copper acetate","离线模型");
                await Task.Delay(180);demo.UpdateLayout();
                if(example.Original.IsVisible||example.OriginalListen.IsVisible||!example.Listen.IsVisible||!example.Listen.IsEnabled||example.Views[0].IsChecked!=true)throw new Exception("compact translation actions");
                double wordHeight=demo.ActualHeight;
                SaveSelectionPreview((FrameworkElement)demo.Content,"word-card.png");
                example.Views[2].IsChecked=true;await Task.Delay(170);demo.UpdateLayout();
                if(!example.Original.IsVisible||!example.OriginalListen.IsVisible||!example.Listen.IsVisible||!example.Body.IsVisible)throw new Exception("bilingual actions");
                SaveSelectionPreview((FrameworkElement)demo.Content,"two-sided-card.png");
                example.Views[0].IsChecked=true;await Task.Delay(150);demo.UpdateLayout();
                if(Math.Abs(demo.ActualHeight-wordHeight)>1)throw new Exception("short text did not collapse");
                example.Views[1].IsChecked=true;
                demo.Width=510;
                string paragraph="The new architecture relies on attention to capture relationships between words, even when they are far apart in a sentence. Unlike earlier systems, it can process the entire sequence in parallel, which significantly reduces training time.";
                string longer=paragraph+"\n\nThe team also evaluated the model on several machine translation tasks. The experiments showed that translation quality improved even as training time fell.\n\nThis advantage was particularly clear when processing longer sentences. By inspecting the distribution of attention, the researchers could see which parts of the original sentence the model consulted when generating each word.\n\nThe team plans to apply this approach to other language tasks.";
                string resultText="新架构利用注意力机制来捕捉词与词之间的关系，即使两个词在句子中相隔很远，也能建立联系。与以往的系统不同，它可以并行处理整个序列，从而大幅缩短训练时间。\n\n研究团队还在多项机器翻译任务中评估了模型的表现。实验表明，训练时间缩短的同时，译文质量也有所提升。\n\n在处理较长的句子时，这种方法的优势尤为明显。研究人员通过观察注意力的分布，分析了模型在生成每个词时参考了原文中的哪些信息。\n\n研究团队计划将这一方法应用到其他语言任务中。";
                await FillCard(example,longer,"简体中文",false,resultText);example.Alternatives.Bind(longer,"简体中文",resultText,"本地");await Task.Delay(200);demo.UpdateLayout();
                if(example.View!=CardView.Translation||example.Original.IsVisible||!example.Body.IsVisible||example.Reader.ScrollableHeight<50||example.Body.FontWeight!=FontWeights.Normal)throw new Exception("long translation: "+example.Reader.ScrollableHeight);
                double readingHeight=demo.ActualHeight;
                SaveSelectionPreview((FrameworkElement)demo.Content,"translation-card.png");
                example.Reader.ScrollToVerticalOffset(48);await Task.Delay(80);
                example.Views[1].IsChecked=true;await Task.Delay(180);demo.UpdateLayout();
                if(example.Body.IsVisible||example.Copy.IsVisible||!example.Original.IsVisible||!example.OriginalCopy.IsVisible||!example.OriginalListen.IsVisible||example.Reader.VerticalOffset>1)throw new Exception("source actions and scroll");
                if(Math.Abs(demo.ActualHeight-readingHeight)>1)throw new Exception("card height changed on source switch: "+demo.ActualHeight+" vs "+readingHeight);
                SaveSelectionPreview((FrameworkElement)demo.Content,"source-card.png");
                example.Reader.ScrollToVerticalOffset(82);await Task.Delay(80);
                example.Views[2].IsChecked=true;await Task.Delay(180);demo.UpdateLayout();
                if(example.Reader.VerticalOffset>1||example.Reader.ExtentHeight<example.Body.ActualHeight+example.Original.ActualHeight||!example.OriginalHeader.IsVisible||!example.TranslationHeader.IsVisible)throw new Exception("shared bilingual scroll");
                SaveSelectionPreview((FrameworkElement)demo.Content,"bilingual-card.png");
                example.Views[0].IsChecked=true;await Task.Delay(120);
                if(Math.Abs(example.Reader.VerticalOffset-48)>1||example.Job!=null||example.Body.Text!=resultText)throw new Exception("translation scroll restore: "+example.Reader.VerticalOffset);
                example.Views[1].IsChecked=true;await Task.Delay(120);
                if(Math.Abs(example.Reader.VerticalOffset-82)>1)throw new Exception("source scroll restore: "+example.Reader.VerticalOffset);
                demo.Close();
                var pop=new Window{ShowActivated=false,ShowInTaskbar=false,Width=372,Height=236,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,Opacity=0};StyleWindow(pop);
                var card=CreateCard(pop,280);card.Manual=true;card.Original.Text=source.Text;card.Direction="简体中文";pop.Show();SetPin(card,PinMode.Content);
                card.Alternatives.CopyFrom(mainVersions);card.Views[2].IsChecked=true;
                var actions=(DockPanel)Get<StackPanel>("MainVersions").Children[0];
                ((Button)actions.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for(int j=0;j<500&&mainVersions.Pending;j++)await Task.Delay(30);
                if(mainVersions.Pending)throw new Exception("polish timeout");
                ((Button)actions.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));card.Alternatives.CopyFrom(mainVersions);await Task.Delay(150);pop.UpdateLayout();
                if(!card.Alternatives.Comparing||pop.ActualHeight<286||card.Reader.ActualHeight<65||!card.Body.IsVisible||!card.Original.IsVisible)throw new Exception("pinned result too short: "+card.Body.ActualHeight);
                SaveSelectionPreview((FrameworkElement)pop.Content,"compact-card.png");pop.Close();
                File.WriteAllText("design-test.txt","Chromium MIME + marker OLE roundtrip, single-use consent and stale sequence, local paste receipt, verified undo and readback fallback, OCR verification, guarded paste and undo, copy fallback, clipboard-free weather and mixed-script OCR, retry UI, multi-stage clipboard ownership/sequence, read-only preview, edit rejection, signed registered format ID, PNG + bitmap preservation, automatic local OCR, cloud review and retry guards, diagnostic disclosure, Notepad document guard and selected undo, clipboard metadata and preflight, custom input areas, Feishu defaults and opt-out, static green and absent caret preview, shifted windows, DPI, blink masks, single and multi-line draft OCR, mid-line caret, wraps, blank lines, clipped draft, paragraph preview, painted chat draft capture, guarded replacement, undo, stale/clipboard/focus rejection, desktop input UIA capture, selection, undo, privacy, selection and input hubs, preview and restore, scene sync and rollback, navigation states, scoped language, preference tabs, settings merge, local/cloud preview, duplicate and occupied shortcuts, term navigation, quick selection, repeated entry, keyword tags, local sense preview, paging, IME preedit/commit, edit merging, encrypted storage, expiration, versions, pin, translation/source/bilingual views, per-view scrolling, stable height, deletion, caption preview/reset, screen settings merge, screen actions, Chrome/Edge guides, web modes, menu rendering, language search, compact rail, history, local model hints, sync, narrow view and dark mode OK");
            }catch(Exception e){Environment.ExitCode=1;File.WriteAllText("design-test.txt",e.ToString());}finally{Quit();}
        };Run();
    }
}
}
#endif

