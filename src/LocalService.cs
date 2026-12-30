using System;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading;
using Forms=System.Windows.Forms;
namespace Yichuang {
public partial class Desktop {
    static readonly int[] idleChoices={5,10,15,30,60,0};
    int idleMinutes;
    bool localFileJob;
    Engine.LocalState displayedLocalState;
    TrayItem localMenu;
    readonly DispatcherTimer idleTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
    int SelectedIdleMinutes(){
        int i=Get<ComboBox>("IdleDelay").SelectedIndex;
        return i<0?15:idleChoices[i];
    }
    void SetupLocalService(Preferences p){
        var picker=Get<ComboBox>("IdleDelay");
        picker.ItemsSource=Array.ConvertAll(idleChoices,n=>n==0?"从不自动释放":n+" 分钟");
        picker.SelectedIndex=Array.IndexOf(idleChoices,p.IdleMinutes);
        if(picker.SelectedIndex<0)picker.SelectedIndex=Array.IndexOf(idleChoices,15);
        idleMinutes=SelectedIdleMinutes();PrepareMenu(picker);
        Action hints=()=>{
            UpdatePolicySummary();
            Label("PrefIdleHint",IdleDescription(ModelProfile.Builtin,SelectedIdleMinutes()));
            Label("PrefStartHint",StartDescription(ModelProfile.Builtin,Checked("Start")));
        };
        picker.SelectionChanged+=(o,e)=>hints();
        Get<CheckBox>("Start").Checked+=(o,e)=>hints();Get<CheckBox>("Start").Unchecked+=(o,e)=>hints();hints();
        On("ToggleLocal",async()=>await ToggleLocal(false));
        SetupRuntimePanel();SetupPreferences();
        Get<System.Windows.FrameworkElement>("Page5").IsVisibleChanged+=(o,e)=>RefreshLocalControls();
        idleTimer.Tick+=(o,e)=>CheckLocalIdle();
        w.Closed+=(o,e)=>idleTimer.Stop();
        RefreshLocalControls();idleTimer.Start();
    }
    void RefreshLocalControls(){
        if(quitting||localMenu==null)return;
        var state=engine.ModelState;
        string text,action;bool enabled=true;
        if(state==Engine.LocalState.Connecting){text="正在连接 FastFlowLM…";action="加载中…";enabled=false;}
        else if(state==Engine.LocalState.External){text="已连接外部服务，请在启动它的程序中释放内存";action="检查连接";}
        else if(state==Engine.LocalState.Stopped){text="尚未连接";action="加载模型";}
        else if(state==Engine.LocalState.Busy||localFileJob){text="翻译任务进行中";action="使用中";enabled=false;}
        else{text="运行中";action="释放内存";}
        displayedLocalState=state;
        string label=text+engine.OwnedMemory();
        if(Get<TextBlock>("LocalState").Text!=label)Label("LocalState",label);
        Btn("ToggleLocal").Content=action;localMenu.Hint=action;
        localMenu.AccessibleName="FastFlowLM · "+action;
        Btn("ToggleLocal").ToolTip=state==Engine.LocalState.Running?"仅关闭译窗启动的服务，保留下载的模型文件。":text;
        Btn("ToggleLocal").IsEnabled=localMenu.Enabled=enabled;UpdateFastRow();
    }
    string ClosedLocalMessage(){return engine.AutoStart?"本地模型已关闭，下次本地翻译时自动加载。":"本地模型已关闭，可从托盘或偏好设置启动。";}
    void CheckLocalIdle(){
        if(quitting)return;
        try{
            if(fileJob==null&&speechJob==null&&catalog.EmbeddedIdle>0)engine.Embedded.Release(catalog.EmbeddedIdle);
            if(Get<System.Windows.FrameworkElement>("Page6").IsVisible)UpdateEmbeddedState();
            if(!localFileJob&&idleMinutes>0&&engine.StopLocal(TimeSpan.FromMinutes(idleMinutes))&&engine.Active==ModelProfile.Builtin&&translating==null)
                Status(ClosedLocalMessage(),false);
        }catch(System.ComponentModel.Win32Exception ex){Error(ex);}
        RefreshLocalControls();
    }
    async System.Threading.Tasks.Task ToggleLocal(bool fromTray){
        string message;bool ok=true;
        try{
            var state=engine.ModelState;
            if(state!=displayedLocalState){RefreshLocalControls();return;}
            if(state==Engine.LocalState.Stopped||state==Engine.LocalState.External){
                bool start=state==Engine.LocalState.Stopped;
                var pending=engine.Ready(CancellationToken.None,start);
                RefreshLocalControls();await pending;
                message=engine.ModelState==Engine.LocalState.External?"已连接外部 FastFlowLM，译窗不会关闭它。":"本地模型就绪";
            }else if(!localFileJob&&engine.StopLocal(null))message=ClosedLocalMessage();
            else{message="本地模型正在使用，请稍后再试。";ok=false;}
        }catch(Exception ex){message=ex.Message;ok=false;}
        if(quitting)return;
        RefreshLocalControls();Status(message,ok);
        if(fromTray)tray.ShowBalloonTip(2500,"译窗",message,ok?Forms.ToolTipIcon.Info:Forms.ToolTipIcon.Warning);
    }
}
}

