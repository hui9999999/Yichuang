using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
namespace Yichuang {
public partial class Desktop {
    bool selectionPreferred,refreshingHub;
    ComboBox selectionModelBox,inputModelBox;
    ComboBox CurrentHubBox {get{return currentPage==9?selectionModelBox:currentPage==10?inputModelBox:null;}}
    string SelectionLanguage {
        get{var box=Get<ComboBox>("SelectionTarget");return box.SelectedIndex>0?(string)box.SelectedItem:Target;}
    }
    string PopupLanguage(bool screenshot,bool clipboard,bool existing){
        return screenshot||clipboard||existing?Target:SelectionLanguage;
    }
    void SetHubState(int page,bool enabled,bool paused=false){
        var nav=Get<RadioButton>("Nav"+page);
        string state=enabled?"已开启":paused?"已暂停":"已关闭";
        AutomationProperties.SetItemStatus(nav,state);nav.ToolTip=nav.Content+" · "+state;
    }
    // Keep the scene manager as the single writer, including its validation and rollback.
    void RefreshHubModel(){
        var hub=Get<ComboBox>("HubModel");var scene=CurrentHubBox;
        Get<ComboBox>("GlobalModel").Visibility=ShowIf(scene==null);
        hub.Visibility=ShowIf(scene!=null);
        refreshingHub=true;
        try{
            hub.ItemsSource=scene==null?null:scene.Items;
            if(scene==null)return;
            string name=currentPage==9?SelectionScene:InputScene;
            hub.SelectedIndex=scene.SelectedIndex;
            hub.Tag=Scene(name).Local?"\uE7F8":"\uE753";
            AutomationProperties.SetName(hub,name+"模型");
            hub.ToolTip=name+"模型 · "+scene.SelectedItem+(Scene(name).Local?"":"\n云端会接收待翻译文字，可能产生费用。");
        }finally{refreshingHub=false;}
    }
    void SetupTranslationHubs(Preferences p){
        On("GoSelection",()=>Page(9));On("GoInput",()=>Page(10));On("GoRegion",()=>Page(2));On("InputWeb",()=>Page(3));
        SetHubState(10,Checked("InputAuto"));
        var hub=Get<ComboBox>("HubModel");
        hub.SelectionChanged+=(s,e)=>{
            if(!refreshingHub&&CurrentHubBox!=null&&hub.SelectedIndex>=0)CurrentHubBox.SelectedIndex=hub.SelectedIndex;
        };
        var language=Get<ComboBox>("SelectionTarget");
        SetInputList(language,new[]{"跟随主窗口"}.Concat(Engine.Languages).ToArray(),p.SelectionTarget);
        int prior=language.SelectedIndex;
        language.SelectionChanged+=(s,e)=>{
            if(language.SelectedIndex<0||language.SelectedIndex==prior)return;
            string value=language.SelectedIndex==0?null:(string)language.SelectedItem;
            if(SavePreference(pref=>pref.SelectionTarget=value))prior=language.SelectedIndex;
            else language.SelectedIndex=prior;
        };
        SetupPhraseSample();SetupInputSample();
    }
    // Demonstrations only work with these fixtures. No external input field, history or model access.
    void SetupPhraseSample(){
        var sample=Get<TextBox>("PhraseSample");
        var terms=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
            {"Causal inference","因果推断"},{"Causal","因果的"},{"inference","推断"},
            {"helps","帮助"},{"us","我们"},{"understand","理解"},{"cause","原因"},{"and","与"},{"effect","结果"},
            {"cause and effect","因果关系"},{"Causal inference helps us understand cause and effect","因果推断帮助我们理解因果关系。"},
            {"Machine learning","机器学习"},{"Machine","机器"},{"learning","学习"},{"finds","发现"},
            {"patterns","规律"},{"in","在…中"},{"data","数据"},{"Machine learning finds patterns in data","机器学习从数据中发现规律。"}
        };
        sample.SelectionChanged+=(s,e)=>{
            string result,key=sample.SelectedText.Trim().TrimEnd('.');
            bool selected=key.Length>0;
            Label("PhraseSelection",selected?"已选："+key:"请拖选示例中的文字");
            Label("PhraseResult",terms.TryGetValue(key,out result)?result:selected?"请试选单词或整句":"请拖选示例文字");
            Btn("PromptPreview").IsEnabled=selected;ShowPromptSample(false);
        };
        Action change=()=>{
            bool first=!sample.Text.StartsWith("Causal",StringComparison.Ordinal);
            sample.Text=first?"Causal inference helps us understand cause and effect.":"Machine learning finds patterns in data.";
            sample.Select(0,first?"Causal inference".Length:"Machine learning".Length);
        };
        On("ChangePhrase",change);change();
    }
    void SetupInputSample(){
        const string original="明天下午有时间开个会吗？";
        string translated=Get<TextBlock>("DemoTranslation").Text;
        var preview=Get<Border>("DemoResult");
        Action<bool> replace=applied=>{
            preview.Visibility=Visibility.Collapsed;Btn("DemoOrb").Visibility=ShowIf(!applied);Btn("DemoUndo").Visibility=ShowIf(applied);
            Label("DemoDraft",applied?translated:original);
            Label("InputDemoHint",applied?"已替换示例文字，可随时恢复。":"点一下「译」，预览英文译文。");
        };
        replace(false);
        On("DemoOrb",()=>{
            if(preview.IsVisible){replace(false);return;}
            Label("InputDemoHint","可以复制译文，或只替换下方的示例文字。");
            preview.Visibility=Visibility.Visible;Reveal(preview,false);
        });
        On("DemoReplace",()=>replace(true));On("DemoUndo",()=>replace(false));
        On("DemoCopy",()=>{
            if(copyPending){Status("正在使用剪贴板，请稍后再试。",false);return;}
            try{Clipboard.SetText(translated);Copied(Btn("DemoCopy"),"复制");}
            catch(Exception){Status("剪贴板被占用，请稍后重试。",false);}
        });
    }
}
}
