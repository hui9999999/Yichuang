using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading.Tasks;
namespace Yichuang {
public partial class Desktop {
    int appearance,previewVersion;
    bool revertingPreference;
    static void PatchPreferences(string path,Action<Preferences> patch){
        var p=File.Exists(path)?new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path)):new Preferences();
        if(p==null)throw new IOException("无法读取偏好设置，请检查设置文件。");
        patch(p);ModelSettings.Store(path,p);
    }
    bool SavePreference(Action<Preferences> patch){
        try{
            if(!isolated)PatchPreferences(settings,patch);
            Label("PrefMark","\uE73E");Label("PrefStatus","已自动保存");
            return true;
        }catch(Exception ex){Label("PrefMark","");Label("PrefStatus","保存失败");Error(ex);return false;}
    }
    void SetupPreferences(){
        for(int i=0;i<5;i++){
            int page=i;
            Get<RadioButton>("PrefTab"+i).Checked+=(o,e)=>{
                for(int j=0;j<5;j++)Get<StackPanel>("PrefBody"+j).Visibility=page==j?Visibility.Visible:Visibility.Collapsed;
                Get<StackPanel>("PrefSave").Visibility=page==4?Visibility.Collapsed:Visibility.Visible;
                Get<ScrollViewer>("PrefScroll").ScrollToTop();Reveal(Get<StackPanel>("PrefBody"+page));
            };
        }
        for(int i=0;i<3;i++){
            int choice=i;
            Get<RadioButton>("Look"+i).Checked+=(o,e)=>{
                if(choice==appearance)return;
                if(!SavePreference(p=>p.Appearance=choice)){Get<RadioButton>("Look"+appearance).IsChecked=true;return;}
                appearance=choice;Theme(choice);
            };
        }
        On("TogglePolicy",()=>ToggleDetails("PolicyBody","TogglePolicy","调整"));
        On("ToggleCompatibility",()=>ToggleDetails("CompatibilityBody","ToggleCompatibility","展开"));
        BindPreference("ReduceMotion",(p,v)=>p.ReduceMotion=v);
        BindPreference("Auto",(p,v)=>p.Auto=v);
        target.SelectionChanged+=(o,e)=>{if(!silent&&target.SelectedIndex>=0)SavePreference(p=>p.Target=Target);};
        BindPreference("Start",(p,v)=>p.Start=v,v=>engine.AutoStart=v);
        var idle=Get<ComboBox>("IdleDelay");
        idle.SelectionChanged+=(o,e)=>{
            int value=SelectedIdleMinutes();if(idleMinutes==value)return;
            if(SavePreference(p=>p.IdleMinutes=value))idleMinutes=value;
            else idle.SelectedIndex=Array.IndexOf(idleChoices,idleMinutes);
        };
        Get<ComboBox>("Retention").SelectionChanged+=(o,e)=>ChangeRetention();
        BindPreference("AutoSelect",(p,v)=>p.AutoSelect=v,v=>{selectionPreferred=v;ConfigureSelection(v,allowPdfCopy);UpdateSelectionHint();});
        BindPreference("PdfCopy",(p,v)=>p.PdfCopy=v,v=>allowPdfCopy=v);
        BindPreference("AppCopy",(p,v)=>p.AppCopy=v,v=>allowAppCopy=v);
        var browsers=Get<ComboBox>("BrowserSelection");
        browsers.SelectionChanged+=(o,e)=>{
            int mode=browsers.SelectedIndex;if(mode<0||mode==browserSelection)return;
            if(!SavePreference(p=>{p.BrowserSelection=mode;p.IncludeBrowsers=mode!=1;})){browsers.SelectedIndex=browserSelection;return;}
            browserSelection=mode;
        };
        BindPreference("IconPrompt",(p,v)=>p.IconPrompt=v,v=>ShowPromptSample());
        foreach(var name in new[]{"ConfirmSelection","DirectSelection"})Get<RadioButton>(name).Checked+=(o,e)=>{
            bool confirm=name=="ConfirmSelection";if(confirmSelection==confirm)return;
            if(!SavePreference(p=>p.ConfirmSelection=confirm)){Get<RadioButton>(confirmSelection?"ConfirmSelection":"DirectSelection").IsChecked=true;return;}
            confirmSelection=confirm;ShowPromptSample();
        };
        On("PromptPreview",TryPreview);UpdateSelectionHint();ShowPromptSample();
        Get<ScrollViewer>("Page9").IsVisibleChanged+=(o,e)=>{if((bool)e.NewValue)ShowPromptSample();};
        On("ResetKeys",()=>SetShortcuts(Hotkeys.Select(c=>256+(int)c).ToArray()));
    }
    void BindPreference(string id,Action<Preferences,bool> patch,Action<bool> apply=null){
        var box=Get<CheckBox>(id);
        // Click keeps programmatic sync from the tray and model manager separate from user edits.
        box.Click+=(o,e)=>{
            bool value=box.IsChecked==true;
            if(!SavePreference(p=>patch(p,value))){box.IsChecked=!value;return;}
            if(apply!=null)apply(value);
        };
    }
    void ChangeRetention(){
        var box=Get<ComboBox>("Retention");int next=box.SelectedIndex;
        if(revertingPreference||next<0||next==retention)return;
        revertingPreference=true;
        try{
            CommitDraft();if(!ConfirmRetention(next))return;
            int previous=retention;
            if(!SavePreference(p=>{p.Retention=next;p.Keep=next>0;p.ProtectFavorites=protectFavorites;}))return;
            try{ApplyRetention(next);}
            catch{SavePreference(p=>{p.Retention=previous;p.Keep=previous>0;});throw;}
        }catch(Exception ex){Label("PrefMark","");Label("PrefStatus","更改失败");HistoryError(ex);}
        finally{box.SelectedIndex=retention;revertingPreference=false;}
    }
    void ToggleDetails(string name,string button,string closed){
        var body=Get<StackPanel>(name);bool expand=body.Visibility!=Visibility.Visible;
        body.Visibility=expand?Visibility.Visible:Visibility.Collapsed;
        Btn(button).Content=expand?"收起":closed;
        if(expand){Reveal(body,false);body.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{if(body.IsVisible)body.BringIntoView();}));}
    }
    void UpdatePolicySummary(){
        int n=SelectedIdleMinutes();
        Label("PolicySummary","FastFlowLM   ·   "+(Checked("Start")?"自动加载":"手动加载")+"   ·   "+(n==0?"不自动释放":"空闲 "+n+" 分钟后释放内存"));
    }
    void UpdateSelectionHint(){
        bool active=Checked("AutoSelect"),paused=!active&&selectionPreferred;
        SetHubState(9,active,paused);
        Label("SelectHint",paused?"已在托盘临时暂停。打开开关即可恢复。":active?"在其他应用中拖选或双击文字即可翻译。可在托盘临时暂停。":"开启后，在其他应用中拖选或双击文字即可翻译。可先在下方试用。");
    }
    void ShowPromptSample(bool animate=true){
        previewVersion++;
        var button=Btn("PromptPreview");bool cloud=!Scene(SelectionScene).Local;
        button.Content=cloud?"云端翻译":Checked("IconPrompt")?null:"翻译";
        button.Visibility=confirmSelection?Visibility.Visible:Visibility.Collapsed;
        var result=Get<Border>("ResultPreview");result.Visibility=confirmSelection?Visibility.Collapsed:Visibility.Visible;
        Label("PromptHint",confirmSelection?"在示例中划词，再点按钮。云端和复制取词会保留文字提示。":"直接显示译文。需要复制取词时，仍会先请你确认。");
        if(animate)Reveal(confirmSelection?(FrameworkElement)button:result,false);
    }
    async void TryPreview(){
        int version=++previewVersion;
        Btn("PromptPreview").Visibility=Visibility.Collapsed;
        var result=Get<Border>("ResultPreview");result.Visibility=Visibility.Visible;Reveal(result,false);
        await Task.Delay(1700);if(!quitting&&version==previewVersion)ShowPromptSample();
    }
}
}
