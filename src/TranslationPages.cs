using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
namespace Yichuang {
public partial class Desktop {
    readonly DispatcherTimer screenSave=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
    void SetupTranslationPages(Preferences p){
        var ocr=Get<ComboBox>("Ocr");
        ocr.ItemsSource=new[]{"自动识别","通用 · 中英日等","韩语","俄语及东斯拉夫语"};
        ocr.SelectedIndex=Math.Max(0,Array.IndexOf(Vision.Languages,p.Language));
        SetOcrLanguage(ocr.SelectedIndex);
        ocr.SelectionChanged+=(s,e)=>{
            if(ocr.SelectedIndex<0)return;
            SetOcrLanguage(ocr.SelectedIndex);ScheduleScreenSave();RestartWatch();
        };
        screenSave.Tick+=(s,e)=>SaveScreenOptions();
        SetupScreenOptions(p);UpdateScreenActions();
        foreach(string id in new[]{"WebChrome","WebEdge"})Get<RadioButton>(id).Checked+=(s,e)=>UpdateBrowserGuide();
        foreach(string id in new[]{"WebOriginal","WebBoth","WebOnly"})Get<RadioButton>(id).Checked+=(s,e)=>UpdateReadingPreview();
        UpdateBrowserGuide();UpdateReadingPreview();
        On("CopyWebAddress",()=>{
            Clipboard.SetText(Get<TextBlock>("WebAddress").Text);
            Copied(Btn("CopyWebAddress"),"复制地址");
        });
    }
    void SetOcrLanguage(int index){
        Vision.Language=Vision.Languages[index];
        Label("OcrHint",index==0?"离线识别中、英、日、韩、俄等语言，空闲 5 分钟释放模型。":
            "截图、固定区域和扫描页使用所选模型。混合语言建议用自动识别。");
    }
    void ScheduleScreenSave(){
        screenSave.Stop();screenSave.Start();Label("CaptionSaved","正在保存…");
    }
    void SaveScreenOptions(){
        if(!screenSave.IsEnabled)return;
        screenSave.Stop();
        try{
            if(!isolated)StoreScreenOptions(settings);
            Label("CaptionSaved","已自动保存");
        }catch(Exception e){Label("CaptionSaved","保存失败");Error(e);}
    }
    void StoreScreenOptions(string file){
        PatchPreferences(file,p=>{
            p.CaptionSize=Get<Slider>("CaptionSize").Value;p.Opacity=Get<Slider>("OpacitySlider").Value;
            p.Interval=Get<Slider>("Interval").Value;p.Language=Vision.Language;p.Screen=screenOptions;
        });
    }
    void UpdateScreenActions(){
        bool running=region!=null;
        Label("CaptureKey",ShortcutName(bindings[4]));Label("WatchKey",ShortcutName(bindings[5]));
        Btn("Shot").ToolTip=Btn("Capture").ToolTip="截图翻译"+(bindings[4]==0?"":"   "+ShortcutName(bindings[4]));
        Btn("Watch").Content=running?"停止区域翻译":"框选字幕区域";
        Btn("Watch").Tag=running?"\uE71A":null;
        Btn("Watch").ToolTip=Btn("Watch").Content+(bindings[5]==0?"":"   "+ShortcutName(bindings[5]));
        Btn("PauseRegion").Visibility=running?Visibility.Visible:Visibility.Collapsed;
        Btn("PauseRegion").Content=watchingPaused?"继续":"暂停";
        Label("Watching",running?(watchingPaused?"已暂停采集，点击继续恢复。":"正在识别选区，字幕会随画面更新。"):"持续识别同一区域，适合视频字幕。");
        Get<TextBlock>("Watching").SetResourceReference(TextBlock.ForegroundProperty,running?"Accent":"Muted");
    }
    void UpdateBrowserGuide(){
        bool edge=Get<RadioButton>("WebEdge").IsChecked==true;
        Btn("CopyWebAddress").Content="复制地址";Btn("CopyWebAddress").Tag="\uE8C8";
        Label("WebBrowserTitle",edge?"打开 Edge 扩展管理页":"打开 Chrome 扩展管理页");
        Label("WebAddress",edge?"edge://extensions/":"chrome://extensions/");
        Label("WebLoadHint",edge?"点击「加载解压缩的扩展」，选择 extension 文件夹。":"点击「加载已解压的扩展程序」，选择 extension 文件夹。");
        Reveal(Get<TextBlock>("WebAddress"),false);
    }
    void UpdateWebState(){ShowWebRegistration(Bridge.Registered());}
    void ShowWebRegistration(bool configured){
        Label("WebState",configured?"本机通信已配置":"本机通信未配置");
        Btn("Remove").Visibility=configured?Visibility.Visible:Visibility.Collapsed;
        Btn("Install").Content=configured?"重新配置":"启用本机通信";
        Btn("Install").Style=(Style)w.FindResource(configured?typeof(Button):(object)"Blue");
    }
    void UpdateReadingPreview(){
        bool original=Get<RadioButton>("WebOriginal").IsChecked==true,only=Get<RadioButton>("WebOnly").IsChecked==true;
        var translated=Get<TextBlock>("WebChinese");
        Get<TextBlock>("WebEnglish").Visibility=only?Visibility.Collapsed:Visibility.Visible;
        translated.Visibility=original?Visibility.Collapsed:Visibility.Visible;
        translated.Margin=new Thickness(0,only?0:7,0,0);
        translated.SetResourceReference(TextBlock.ForegroundProperty,only?"Ink":"Accent");
        Reveal(Get<StackPanel>("WebArticle"),false);
    }
}
}
