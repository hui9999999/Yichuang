using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
namespace Yichuang {
public partial class Desktop {
    bool runtimeMenuOpen;
    static string IdleDescription(ModelProfile p,int minutes){
        if(p.Managed=="LM Studio")return minutes==0?"按 LM Studio 的设置释放内存。":"按需加载的模型闲置 "+minutes+" 分钟后释放内存。手动加载的模型需手动释放。";
        if(minutes==0)return "即使长时间没有翻译，模型也会保留在内存中。";
        return "连续 "+minutes+" 分钟未使用此模型时，自动释放内存。";
    }
    static string StartDescription(ModelProfile p,bool enabled){
        if(p==ModelProfile.Builtin)return enabled?"设为默认模型后，打开译窗时会自动加载。释放内存后，下次使用时会重新加载。":"使用前请手动加载模型。关闭此选项不会立即释放内存。";
        return enabled?"首次翻译或释放内存后，加载模型可能需要几秒钟。":"请先点击「加载模型」，再使用它翻译。";
    }
    void SaveFastOption(bool startup,int minutes,bool enabled){
        if(!isolated)PatchPreferences(settings,p=>{if(startup)p.Start=enabled;else p.IdleMinutes=minutes;});
        if(startup)Get<CheckBox>("Start").IsChecked=engine.AutoStart=enabled;
        else{idleMinutes=minutes;Get<ComboBox>("IdleDelay").SelectedIndex=Array.IndexOf(idleChoices,minutes);}
    }
    void SetCardState(TextBlock label,string text,bool ready,bool pending=false){
        var light=(Ellipse)label.Tag;
        if(ready)light.Fill=Brushes.MediumSeaGreen;
        else light.SetResourceReference(Shape.FillProperty,pending?"Accent":"HintColor");
        if(label.Text!=text){label.Text=text;Reveal(label,false);}
    }
    void RuntimeHint(TextBlock hint,string message){
        if(hint.Text==message)return;
        hint.Text=message;Reveal(hint,false);
    }
    TextBlock OptionRow(StackPanel parent,string title,Control control,string help=null){
        var row=new DockPanel{Margin=new Thickness(0,8,0,8)};parent.Children.Add(row);
        control.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(control,Dock.Right);row.Children.Add(control);
        AutomationProperties.SetName(control,title);
        var lines=new StackPanel{Margin=new Thickness(0,0,16,0)};row.Children.Add(lines);
        var heading=new WrapPanel();lines.Children.Add(heading);
        heading.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        if(help!=null){
            var icon=new TextBlock{Text="\uE946",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=13,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(7,0,0,0),ToolTip=help,Cursor=System.Windows.Input.Cursors.Help};
            icon.SetResourceReference(TextBlock.ForegroundProperty,"Muted");heading.Children.Add(icon);
            AutomationProperties.SetHelpText(control,help);control.ToolTip=help;
        }
        var hint=new TextBlock{Style=(Style)w.Resources["Note"],FontSize=13,LineHeight=20,Margin=new Thickness(0,3,0,0)};
        lines.Children.Add(hint);return hint;
    }
    void AddRuntimeRow(StackPanel rows,ModelProfile p){
        bool builtin=p==ModelProfile.Builtin;
        var body=new StackPanel();
        var card=new Border{Style=(Style)w.Resources["Sheet"],Padding=new Thickness(20,16,20,12),Margin=new Thickness(0,0,0,12),Child=body};rows.Children.Add(card);
        var row=new DockPanel();body.Children.Add(row);
        var info=new StackPanel{Margin=new Thickness(0,0,12,0)};
        var name=new TextBlock{Text=p.DisplayName,TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold,FontSize=17,ToolTip=p.Model+" · "+p.Endpoint};info.Children.Add(name);
        var detail=new DockPanel{Margin=new Thickness(0,4,0,0)};info.Children.Add(detail);
        detail.Children.Add(new TextBlock{Text=(p.Managed==""?"本机兼容 API":p.Managed),Style=(Style)w.Resources["Note"],FontSize=13,VerticalAlignment=VerticalAlignment.Center});
        var light=new Ellipse{Width=7,Height=7,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(14,0,6,0)};detail.Children.Add(light);
        var status=new TextBlock{Tag=light,Style=(Style)w.Resources["Note"],FontSize=13,VerticalAlignment=VerticalAlignment.Center};detail.Children.Add(status);
        if(p.Managed==""){row.Children.Add(info);SetCardState(status,"请在启动此模型的应用中管理内存。",false);return;}
        var action=new Button{Content="读取中…",IsEnabled=false,MinWidth=106,VerticalAlignment=VerticalAlignment.Center};DockPanel.SetDock(action,Dock.Right);row.Children.Add(action);row.Children.Add(info);
        var divider=new Border{Height=1,Margin=new Thickness(0,12,0,5)};divider.SetResourceReference(Border.BackgroundProperty,"Divider");body.Children.Add(divider);
        int minutes=builtin?idleMinutes:p.IdleMinutes;
        var times=idleChoices.Contains(minutes)?idleChoices:idleChoices.Concat(new[]{minutes}).ToArray();
        var picker=new ComboBox{Width=154,ItemsSource=Array.ConvertAll(times,n=>n==0?(p.Managed=="LM Studio"?"跟随服务设置":"从不自动释放"):n+" 分钟"),SelectedIndex=Array.IndexOf(times,minutes)};
        PrepareMenu(picker);picker.DropDownOpened+=(o,e)=>runtimeMenuOpen=true;picker.DropDownClosed+=(o,e)=>runtimeMenuOpen=false;
        var auto=new CheckBox{IsChecked=builtin?engine.AutoStart:p.AutoLoad};
        var swap=new CheckBox{IsChecked=builtin?catalog.SwitchFastFlow:p.ReleaseOnSwitch};
        var idleHint=OptionRow(body,"空闲时自动释放内存",picker,builtin?"仅关闭译窗启动的 FastFlowLM。翻译期间会暂缓关闭。":"新的空闲时间从下次翻译开始生效。共用模型时，其他应用也可能改变释放时间。");
        var startHint=OptionRow(body,builtin?"自动加载本地模型":"翻译时自动加载模型",auto,builtin?"选择 FastFlowLM 作为默认模型时，打开译窗也会自动加载。":"请先在本机启动 "+p.Managed+" 服务。译窗可以加载该服务中的模型。");
        var swapHint=OptionRow(body,"切换到其他模型时释放内存",swap,"只在右上角切换全局模型时生效。切换页面或在悬浮窗里单次重译不会触发。共享模型时，释放内存可能影响其他应用。");
        var extra=new StackPanel();var more=new Expander{Header="更多设置",Content=extra,Margin=new Thickness(0,6,0,2)};
        more.SetResourceReference(Control.ForegroundProperty,"Accent");body.Children.Add(more);
        var exit=new CheckBox{IsChecked=builtin||p.ReleaseOnExit,IsEnabled=!builtin};
        Control exitControl=exit;
        if(builtin){
            var fixedPolicy=new Label{Content="始终开启",Padding=new Thickness(0)};
            fixedPolicy.SetResourceReference(Control.ForegroundProperty,"Muted");exitControl=fixedPolicy;
        }
        extra.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
        var exitHint=OptionRow(extra,"退出译窗时释放模型内存",exitControl,"关闭主窗口只会将译窗收起到托盘。点击「退出译窗」才会退出。");
        more.Expanded+=(o,e)=>{
            extra.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=>{
                if(!extra.IsVisible)return;
                more.BringIntoView();Reveal(extra,false);
            }));
        };
        Action describe=()=>{
            RuntimeHint(idleHint,IdleDescription(p,times[picker.SelectedIndex]));
            RuntimeHint(startHint,StartDescription(p,auto.IsChecked==true));
            RuntimeHint(swapHint,swap.IsChecked==true?"在右上角切换模型后，会尝试释放内存。切回时需要重新加载。":"切换后保留此模型，方便快速切回。空闲设置仍然生效。");
            RuntimeHint(exitHint,builtin?"译窗退出时会关闭自己启动的 FastFlowLM。外部服务继续运行。":exit.IsChecked==true?"退出时会尝试释放本次使用过的模型，其他应用可能需要重新加载。":"退出时保留模型，由 "+p.Managed+" 管理内存。");
        };
        describe();
        Action<Control> save=changed=>{
            if(picker.SelectedIndex<0)return;
            int old=p.IdleMinutes;bool wake=p.AutoLoad,previous=p.ReleaseOnSwitch,close=p.ReleaseOnExit,oldFast=catalog.SwitchFastFlow;
            try{
                if(builtin){
                    if(changed==swap){catalog.SwitchFastFlow=swap.IsChecked==true;SaveCatalog();}
                    else SaveFastOption(changed==auto,times[picker.SelectedIndex],auto.IsChecked==true);
                }else{
                    p.IdleMinutes=times[picker.SelectedIndex];p.AutoLoad=auto.IsChecked==true;p.ReleaseOnSwitch=swap.IsChecked==true;p.ReleaseOnExit=exit.IsChecked==true;SaveCatalog();
                }
                describe();Status("已保存「"+p.DisplayName+"」的设置");
            }catch(Exception ex){catalog.SwitchFastFlow=oldFast;p.IdleMinutes=old;p.AutoLoad=wake;p.ReleaseOnSwitch=previous;p.ReleaseOnExit=close;Error(ex);RefreshRuntimePanel();}
        };
        picker.SelectionChanged+=(o,e)=>save(picker);auto.Click+=(o,e)=>save(auto);swap.Click+=(o,e)=>save(swap);exit.Click+=(o,e)=>save(exit);
        if(builtin){
            runtimeFastStatus=status;runtimeFastButton=action;UpdateFastRow();
            action.Click+=async(o,e)=>{action.IsEnabled=false;await ToggleLocal(false);};return;
        }
        BindRuntimeState(p,action,status);
    }
    void BindRuntimeState(ModelProfile p,Button action,TextBlock status){
        Engine.Snapshot current=null;int version=0;
        Action<Engine.Snapshot> show=s=>{
            current=s;action.IsEnabled=!s.Ambiguous;action.Content=s.Loaded?"释放内存":"加载模型";
            action.ToolTip=s.Loaded?"保留模型文件和本地服务，释放内存可能影响其他应用。":"请先启动 "+p.Managed+" 服务。";
            SetCardState(status,s.Message,s.Loaded&&!s.Ambiguous);
        };
        Func<Task> refresh=async()=>{
            int pending=++version;action.IsEnabled=false;SetCardState(status,"正在读取状态…",false,true);
            try{var result=await engine.ReadRuntime(p,CancellationToken.None);if(version==pending)show(result);}
            catch(Exception ex){if(version!=pending)return;current=null;action.Content="重试连接";action.IsEnabled=true;SetCardState(status,"请确认服务已启动。"+ex.Message,false);}
        };
        action.Click+=async(o,e)=>{
            if(current==null){await refresh();return;}
            if(RuntimeBlocked(p)){SetCardState(status,"请先结束文件或区域任务。",false);return;}
            if(current.Loaded&&!ConfirmRelease(p))return;
            action.IsEnabled=false;action.Content=current.Loaded?"释放中…":"加载中…";
            SetCardState(status,current.Loaded?"正在释放内存…":"正在加载模型…",false,true);
            try{show(await engine.SetRuntime(p,!current.Loaded,CancellationToken.None,current.Instance));}
            catch(Exception ex){current=null;action.IsEnabled=true;action.Content="刷新状态";SetCardState(status,ex.Message,false);}
        };
        runtimeActivity[p]=busy=>{
            if(busy){version++;action.IsEnabled=false;action.Content="使用中";SetCardState(status,"正在翻译…",false,true);}
            else{var latest=refresh();}
        };
        var read=refresh();
    }
}
}
