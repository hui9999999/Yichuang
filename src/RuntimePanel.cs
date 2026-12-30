using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
namespace Yichuang {
public partial class Desktop {
    readonly System.Collections.Generic.Dictionary<ModelProfile,Action<bool>> runtimeActivity=new System.Collections.Generic.Dictionary<ModelProfile,Action<bool>>();
    TextBlock runtimeFastStatus;
    Button runtimeFastButton;
    void UpdateFastRow(){
        if(runtimeFastButton==null)return;
        var state=engine.ModelState;
        SetCardState(runtimeFastStatus,Get<TextBlock>("LocalState").Text,state==Engine.LocalState.Running||state==Engine.LocalState.External,state==Engine.LocalState.Connecting||state==Engine.LocalState.Busy||localFileJob);
        runtimeFastButton.Content=Btn("ToggleLocal").Content;runtimeFastButton.ToolTip=Btn("ToggleLocal").ToolTip;
        runtimeFastButton.IsEnabled=Btn("ToggleLocal").IsEnabled;
    }
    void SetupRuntimePanel(){
        var panel=Get<Expander>("RuntimePanel");
        engine.RuntimeActivity=(p,busy)=>w.Dispatcher.BeginInvoke(new Action(()=>{
            if(quitting)return;
            if(p==ModelProfile.Builtin){if(panel.IsVisible||Get<FrameworkElement>("Page5").IsVisible)RefreshLocalControls();return;}
            Action<bool> update;
            if(panel.IsVisible&&panel.IsExpanded&&runtimeActivity.TryGetValue(p,out update))update(busy);
        }));
        On("ShowRuntimes",ShowRuntimes);On("RefreshRuntime",RefreshRuntimePanel);
        panel.Expanded+=(o,e)=>{if(e.OriginalSource==panel){RefreshRuntimePanel();Reveal(Get<StackPanel>("RuntimeRows"),false);}};
    }
    void ShowRuntimes(){
        Show();Page(6);
        if(Get<Border>("ModelForm").IsVisible){Status("请先保存或取消正在编辑的模型。",false);return;}
        var panel=Get<Expander>("RuntimePanel");if(panel.IsExpanded)RefreshRuntimePanel();else panel.IsExpanded=true;
        Get<ScrollViewer>("Page6").ScrollToTop();
    }
    bool RuntimeBlocked(ModelProfile p){return fileJob!=null||region!=null||selecting||!Models.Contains(p);}
    bool ConfirmRelease(ModelProfile p){return ConfirmDialog("释放模型内存",p.Managed+" · "+p.Model+"\n释放内存可能中断其他应用的翻译。已下载的模型文件会保留。","释放内存");}
    async void TrayRelease(ModelProfile p){
        try{
            if(RuntimeBlocked(p)){Notice("请先结束文件或区域任务，再释放本地模型。");return;}
            var state=await engine.ReadRuntime(p,CancellationToken.None);
            if(!state.Loaded||state.Ambiguous){Notice(state.Message);return;}
            Show();if(!ConfirmRelease(p)||RuntimeBlocked(p))return;
            var result=await engine.SetRuntime(p,false,CancellationToken.None,state.Instance);Notice(p.DisplayName+" · "+result.Message);
            if(Get<Expander>("RuntimePanel").IsExpanded)RefreshRuntimePanel();
        }catch(Exception ex){if(!quitting)Notice(ex.Message);}
    }
    async Task ReleasePrevious(ModelProfile previous,ModelProfile next){
        try{
            if(previous.Embedded!=null&&previous!=next){await engine.Embedded.ReleaseAfterUse(previous.Embedded);return;}
            if(previous==ModelProfile.Builtin){if(catalog.SwitchFastFlow&&!engine.UsesLocalService(next))engine.StopLocal(null);RefreshLocalControls();return;}
            if(previous.Managed==""||!previous.ReleaseOnSwitch||!engine.UsedRuntime(previous)||Engine.RuntimeKey(previous)==Engine.RuntimeKey(next))return;
            if(previous.Managed=="LM Studio"&&engine.UsedInstance(previous)==null)return;
            if(next.Local&&new Uri(next.Endpoint).Port==new Uri(previous.Endpoint).Port){
                if(next.Model==previous.Model||previous.Managed=="Ollama"&&next.Model.Split(':')[0]==previous.Model.Split(':')[0]&&(!next.Model.Contains(":")||!previous.Model.Contains(":")))return;
                if(previous.Managed=="LM Studio"){
                    var active=await engine.ReadRuntime(previous,CancellationToken.None);
                    if(active.Instance==next.Model||engine.Active!=next)return;
                }
            }
            var result=await engine.SetRuntime(previous,false,CancellationToken.None,engine.UsedInstance(previous));
            if(!quitting&&Get<Expander>("RuntimePanel").IsExpanded)RefreshRuntimePanel();
            if(!quitting&&result.Loaded)Status("原模型仍在运行，请稍后刷新状态。",false);
        }catch(Exception ex){if(!quitting)Status("已切换模型，原模型未释放 · "+ex.Message,false);}
    }
    async Task ReleaseAtExit(){
        if(fileJob!=null||region!=null)return;
        using(var timeout=new CancellationTokenSource(2500)){
            foreach(var p in catalog.Profiles.Where(x=>x.Managed!=""&&x.ReleaseOnExit&&engine.UsedRuntime(x)).ToArray()){
                if(timeout.IsCancellationRequested)break;
                if(p.Managed=="LM Studio"&&engine.UsedInstance(p)==null)continue;
                try{await engine.SetRuntime(p,false,timeout.Token,engine.UsedInstance(p));}catch(Exception){/* Exit should not depend on an external server. */}
            }
        }
    }
    void RefreshRuntimePanel(){
        var rows=Get<StackPanel>("RuntimeRows");runtimeActivity.Clear();rows.Children.Clear();runtimeFastButton=null;runtimeFastStatus=null;
        RefreshLocalControls();
        foreach(var p in Models.Where(x=>x.Local&&x.Embedded==null))AddRuntimeRow(rows,p);
    }
 }
}
