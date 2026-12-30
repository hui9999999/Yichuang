using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
namespace Yichuang {
public partial class Desktop {
    enum InputMode { Smart,Standard,Manual }
    static readonly string[] inputModeNames={"智能兼容（推荐）","标准模式","手动模式"};
    static readonly string[] initialInputApps={"wechat","weixin","workbuddy-app"};
    InputMode inputMode;
    HashSet<string> inputCompatible;
    string diagnosedApp;
    static HashSet<string> InputNames(string[] names){
        return new HashSet<string>((names??new string[0]).Where(n=>!string.IsNullOrWhiteSpace(n)).Select(n=>n.Trim().ToLowerInvariant()),StringComparer.OrdinalIgnoreCase);
    }
    static string InputAppTitle(string name){
        return FeishuApp(name)?(name=="lark"?"Lark":"飞书")+" · 豆包工作":name=="weixin"?"微信":name=="wechat"?"微信经典版":name=="workbuddy-app"?"WorkBuddy":name;
    }
    // Freeze the UI preferences for a single background query. The policy and
    // diagnostics contain no draft text, selection contents or clipboard data.
    sealed class InputPolicy {
        internal InputMode Mode;
        internal string[] Disabled=new string[0],Compatible=new string[0];
        internal bool Shortcut,Private,Enhanced,Feishu,NoVisual;
        internal Dictionary<string,InputZone> Zones;
        internal bool VisualAllowed(string name){
            return Assist&&!NoVisual&&!Private&&!string.IsNullOrEmpty(name)&&!Disabled.Contains(name)&&!UnsafeApp(name)&&
                (Feishu&&FeishuApp(name)||Zones!=null&&Zones.ContainsKey(name)&&Compatible.Contains(name));
        }
        internal bool Assist {get{return Enhanced&&Mode==InputMode.Smart;}}
        internal string App,Control,OrbReason;
        // A manual compatibility entry alone never authorizes visual capture.
        // Probe only after the focused UIA/native/renderer providers declined.
        internal bool CanInspectDraft(string app,bool opaque){
            return opaque&&Assist&&!Private&&app=="weixin"&&Compatible.Contains(app)&&!Disabled.Contains(app);
        }
        internal bool Offer(string app,bool caret,bool eligibleWindow){
            if(Private||UnsafeApp(app)||Disabled.Contains(app)||Mode==InputMode.Standard)return false;
            return Shortcut||Mode==InputMode.Smart&&caret||eligibleWindow&&(Compatible.Contains(app)||VisualAllowed(app));
        }
    }
    InputPolicy CurrentInputPolicy(bool shortcut){
        return new InputPolicy{Zones=inputZones,Feishu=Checked("FeishuComposer"),Mode=inputMode,Enhanced=Checked("InputEnhanced"),Shortcut=shortcut,Disabled=inputDisabled.ToArray(),Compatible=inputCompatible.ToArray()};
    }
    // A renderer PID alone is not an ownership test. Only accept an Edit whose
    // nearest native ancestor is a real child of this exact foreground host.
    static bool EmbeddedOwner(AutomationElement el,IntPtr origin){
        var node=el;
        for(int i=0;i<24&&node!=null;i++,node=TreeWalker.RawViewWalker.GetParent(node)){
            var c=node.Current;if(c.IsPassword)return false;
            var h=new IntPtr(c.NativeWindowHandle);
            if(h!=IntPtr.Zero)return h!=origin&&GetAncestor(h,2)==origin&&IsWindowVisible(h)&&Pid(h)==el.Current.ProcessId;
        }
        return false;
    }
    static bool EdgeWindow(string app,string name,WindowBounds r){
        if(app=="weixin"||app=="wechat")return WeChatWindow(app,name,r);
        if(string.IsNullOrEmpty(name)||name=="#32770"||name=="#32768"||name=="Shell_TrayWnd"||name=="Progman"||name=="WorkerW")return false;
        return r.Right-r.Left>=320&&r.Bottom-r.Top>=220;
    }
    // Geometry is only a placement hint. No element/writer is attached to this path.
    static InputField ManualField(IntPtr origin,int pid,string app,InputPolicy policy){
        var name=new StringBuilder(128);WindowBounds r;
        if(GetAncestor(origin,2)!=origin||!IsWindowVisible(origin)||IsIconic(origin)||GetClassName(origin,name,name.Capacity)==0||
            !GetWindowRect(origin,out r)||r.Right<=r.Left||r.Bottom<=r.Top)return null;
        var field=new InputField{Origin=origin,Process=pid,App=app,Id=new[]{pid},Manual=true,Bounds=new Rect(r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top)};
        if(policy.Mode==InputMode.Smart)field.Caret=NativeCaret(field);
        return policy.Offer(app,!field.Caret.IsEmpty,EdgeWindow(app,name.ToString(),r))?field:null;
    }
    readonly List<string> recentDrafts=new List<string>();
    void RecordDraft(DraftExchange io,bool undo,bool success,long elapsed){
        recentDrafts.Insert(0,io.Summary(undo,success,elapsed));
        if(recentDrafts.Count>10)recentDrafts.RemoveAt(10);
        RefreshDraftHistory();
    }
    void RefreshDraftHistory(){
        bool any=recentDrafts.Count>0;
        Label("DraftRecords",any?string.Join("\n",recentDrafts):"本次启动后还没有替换或撤销记录。");
        Btn("DraftClear").IsEnabled=Btn("DraftCopy").IsEnabled=any;
    }
    void SetupInputCompatibility(Preferences prefs){
        inputCompatible=InputNames(prefs.InputCompatible??initialInputApps);
        inputCompatible.RemoveWhere(UnsafeApp);
        inputZones=(prefs.InputZones??new Dictionary<string,InputZone>()).Where(z=>z.Value!=null&&inputCompatible.Contains(z.Key)).ToDictionary(z=>z.Key,z=>z.Value);
        Get<CheckBox>("FeishuComposer").IsChecked=prefs.FeishuComposer;
        BindPreference("FeishuComposer",(p,v)=>p.FeishuComposer=v,v=>InputSettingsChanged());
        On("InputZonePick",PickInputZone);
        inputMode=prefs.InputMode>=0&&prefs.InputMode<inputModeNames.Length?(InputMode)prefs.InputMode:InputMode.Smart;
        var box=Get<ComboBox>("InputMode");SetInputList(box,inputModeNames,inputModeNames[(int)inputMode]);
        box.SelectionChanged+=(s,e)=>{
            int n=box.SelectedIndex;if(n<0||n==(int)inputMode)return;
            if(!SavePreference(p=>p.InputMode=n)){box.SelectedIndex=(int)inputMode;return;}
            inputMode=(InputMode)n;InputSettingsChanged();
        };
        Get<CheckBox>("InputEnhanced").IsChecked=prefs.InputEnhanced;
        BindPreference("InputEnhanced",(p,b)=>p.InputEnhanced=b,b=>InputSettingsChanged());
        On("InputManage",()=>ToggleDetails("InputRules","InputManage","管理"));
        On("DraftShow",()=>ToggleDetails("DraftPanel","DraftShow","查看"));
        On("DraftClear",()=>{recentDrafts.Clear();RefreshDraftHistory();});
        On("DraftCopy",()=>{
            if(copyPending){Status("正在使用剪贴板，请稍后再试。");return;}
            try{Clipboard.SetText(string.Join(Environment.NewLine,recentDrafts));Copied(Btn("DraftCopy"),"复制诊断");}
            catch(Exception){Status("剪贴板被占用，请稍后重试。");}
        });
        RefreshDraftHistory();
        On("InputPick",()=>{
            var picker=new Microsoft.Win32.OpenFileDialog{Title="选择应用程序（不会启动）",Filter="应用程序|*.exe"};
            if(picker.ShowDialog(w)==true)AddCompatible(Path.GetFileNameWithoutExtension(picker.FileName).ToLowerInvariant());
        });
        On("InputDiagnose",DiagnoseInput);
        On("InputAdopt",()=>AddCompatible(diagnosedApp));
        InputCounts();
    }
    void InputSettingsChanged(){
        ++inputEpoch;HideInputOrb();if(popup!=null)popup.Close();
        recentOrbStatus=null;diagnosedApp=null;Label("InputReport","");InputCounts();
    }
    void ResetInputPreferences(){
        if(!SavePreference(v=>{v.FeishuComposer=true;v.InputZones=null;v.InputDisabled=null;v.InputApps=null;v.InputCompatible=null;}))return;
        Get<CheckBox>("FeishuComposer").IsChecked=true;
        inputZones=new Dictionary<string,InputZone>();inputDisabled.Clear();inputApps.Clear();inputCompatible=InputNames(initialInputApps);InputSettingsChanged();
    }
    void AddCompatible(string name){
        if(string.IsNullOrWhiteSpace(name)||UnsafeApp(name)||name==AppName(ownPid)){
            Label("InputReport","此应用不支持添加。浏览器请使用译窗扩展。");return;
        }
        var next=new HashSet<string>(inputCompatible);next.Add(name);
        var active=inputDisabled.Where(x=>x!=name).ToArray();
        if(!SavePreference(p=>{p.InputCompatible=next.ToArray();p.InputDisabled=active;}))return;
        inputCompatible=next;inputDisabled=InputNames(active);InputSettingsChanged();
        Label("InputReport",InputAppTitle(name)+" 已加入兼容列表。"+(!Checked("InputAuto")?"请开启桌面输入气泡。":inputMode==InputMode.Standard?"请切换为智能兼容或手动模式。":""));
    }
    void InputCounts(){
        Get<CheckBox>("InputEnhanced").IsEnabled=inputMode==InputMode.Smart;
        bool visual=inputMode==InputMode.Smart&&Checked("InputEnhanced");
        Get<CheckBox>("FeishuComposer").IsEnabled=visual;
        Btn("InputZonePick").IsEnabled=visual&&!pickingInputZone;
        if(!pickingInputZone)Label("ZoneHelp",visual?ZoneGuide:"请先选择智能兼容并开启增强兼容模式。");
        Get<CheckBox>("InputDirect").IsEnabled=inputMode!=InputMode.Manual;
        Label("InputOrbHint",inputMode==InputMode.Manual?"在兼容应用侧边显示手动入口，点按后可粘贴或框选文字。":"有文字时显示「译」，清空后隐藏。点按翻译，拖动调整位置。");
        Label("InputModeHint",inputMode==InputMode.Smart?"本地检查少量字符判断空白。无气泡时可用输入翻译快捷键。":inputMode==InputMode.Standard?"仅在标准编辑框本地检查少量字符，判断是否显示气泡。":"在兼容应用中显示粘贴和框选入口，也可使用输入翻译快捷键。");
        Label("InputCounts","兼容 "+inputCompatible.Except(inputDisabled).Count()+" 个应用   ·   停用 "+inputDisabled.Count+" 个");
        Btn("InputReset").IsEnabled=!Checked("FeishuComposer")||inputApps.Count+inputDisabled.Count+inputZones.Count>0||!inputCompatible.SetEquals(initialInputApps);
        Btn("InputAdopt").Visibility=diagnosedApp==null?Visibility.Collapsed:Visibility.Visible;
        var list=Get<StackPanel>("InputRuleList");list.Children.Clear();
        foreach(var name in inputCompatible.Union(inputDisabled).OrderBy(n=>n)){
            bool disabled=inputDisabled.Contains(name);
            var row=new DockPanel{Margin=new Thickness(0,1,0,1)};
            var action=new Button{Content=disabled?"恢复":"移除",Style=(Style)w.Resources["Flat"],MinHeight=29,Padding=new Thickness(10,3,10,3),FontSize=13};
            DockPanel.SetDock(action,Dock.Right);row.Children.Add(action);
            if(!disabled){
                var stop=new Button{Content="停用",Style=action.Style,MinHeight=29,Padding=action.Padding,FontSize=13};
                stop.Click+=(o,e)=>DisableInput(name);DockPanel.SetDock(stop,Dock.Right);row.Children.Add(stop);
            }
            var state=new TextBlock{Text=disabled?"已停用":inputZones.ContainsKey(name)?"自定义区域":"兼容入口",VerticalAlignment=VerticalAlignment.Center,FontSize=12,Margin=new Thickness(10,0,10,0)};
            state.SetResourceReference(TextBlock.ForegroundProperty,disabled?"Muted":"Accent");DockPanel.SetDock(state,Dock.Right);row.Children.Add(state);
            row.Children.Add(new TextBlock{Text=InputAppTitle(name),ToolTip=name+".exe",TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
            action.Click+=(o,e)=>{
                var group=disabled?inputDisabled:inputCompatible;var next=group.Where(n=>n!=name).ToArray();
                var zones=new Dictionary<string,InputZone>(inputZones);
                if(!disabled)zones.Remove(name);
                if(!SavePreference(p=>{if(disabled)p.InputDisabled=next;else{p.InputCompatible=next;p.InputZones=zones;}}))return;
                inputZones=zones;group.Remove(name);InputSettingsChanged();
            };
            list.Children.Add(row);
        }
    }
    static bool NativePassword(IntPtr origin){
        uint pid;uint thread=GetWindowThreadProcessId(origin,out pid);
        var info=new InputThreadInfo{Size=System.Runtime.InteropServices.Marshal.SizeOf(typeof(InputThreadInfo))};
        if(thread==0||!GetGUIThreadInfo(thread,ref info)||info.Focus==IntPtr.Zero||GetAncestor(info.Focus,2)!=origin)return false;
        var name=new StringBuilder(128);
        if(GetClassName(info.Focus,name,name.Capacity)==0)return false;
        return name.ToString().IndexOf("edit",StringComparison.OrdinalIgnoreCase)>=0&&(GetWindowLong(info.Focus,-16)&0x20)!=0;
    }
    // Card-local, fixed categories only. Never persist input, titles, format names or clipboard values.
    static string InputDiagnostic(InputSnapshot snap){
        var f=snap.Field;
        string app=f.App=="notepad"?"记事本":f.App=="weixin"?"微信":f.App=="workbuddy-app"?"WorkBuddy":"桌面应用";
        string method=snap.Session!=null?"自绘 · 临时复制":f.Manual?"手动":f.Renderer?"内嵌编辑器":
            f.NativeEdit!=IntPtr.Zero?(f.RichEdit?"原生 RichEdit":"原生 EDIT"):(f.Document?"UIA 文档":"UIA 编辑框");
        return app+" · "+method+(f.Manual?"":snap.Writable?" · 可核对回填":snap.NeedsCopy?" · 选区复制":" · 未确认写入范围");
    }
    static string InputReport(InputPolicy policy,InputProvider result){
        var app=policy.App;
        if(string.IsNullOrEmpty(app))return "未检测到外部应用，请切到目标输入框后重试。";
        if(Browser(app))return "浏览器由译窗扩展负责，请在扩展中开启输入翻译。";
        if(policy.Private||UnsafeApp(app))return "已跳过受保护的窗口或敏感字段。";
        string prefix=InputAppTitle(app)+" · ";
        if(policy.Disabled.Contains(app))return prefix+"已停用，可在应用管理中恢复。";
        if(policy.Assist&&(result==null||result.Field.Manual)&&!policy.VisualAllowed(app)&&
           (policy.Control=="ControlType.ComboBox"||policy.Control=="ControlType.Custom")&&app!="weixin"&&!FeishuApp(app))
            return prefix+(policy.Control=="ControlType.ComboBox"?"组合框":"自定义控件")+"未提供可核实的编辑接口。可用输入翻译快捷键手动翻译。";
        if((result==null||result.Field.Manual||result.Field.NativeEdit==IntPtr.Zero&&result.Range==null&&!result.Field.Renderer)&&policy.Assist){
            if(policy.VisualAllowed(app))return prefix+(policy.Zones!=null&&policy.Zones.ContainsKey(app)?"已设置自定义区域":"已开启飞书视觉辅助")+"。请确认输入区未被遮挡，布局改变请重新框选。";
            if(policy.NoVisual&&app!="weixin")return prefix+"无法确认当前编辑焦点，请点入普通输入框后再检测。";
            if(FeishuApp(app))return prefix+"可开启「飞书 · 豆包工作」的视觉辅助，或在管理中框选输入区域。";
            if(!policy.NoVisual&&app!="weixin")return prefix+"无法自动判断是否有文字，请点「管理 → 框选输入区域」。";
        }
        if(result==null)return prefix+(policy.Mode==InputMode.Standard?"未找到标准编辑框，请切换到智能兼容。":policy.Compatible.Contains(app)?"当前窗口不适合显示气泡，可使用输入翻译快捷键。":"未识别到可用输入框，可加入兼容列表。");
        var field=result.Field;
        if(field.Painted!=null)return prefix+"让微信草稿完整可见，点「译」本地识别，点「替换」再核对原文。";
        if(field.Manual)return prefix+(policy.Mode==InputMode.Manual?"窗口侧边入口":"未确认文字，请用输入翻译快捷键")+"，可粘贴或框选识别，不自动回填。";
        if(field.NativeEdit==IntPtr.Zero&&result.Range==null&&!field.Renderer)return prefix+"无法仅检查少量字符，请用输入翻译快捷键。";
        if(field.Suggestion)return prefix+"已通过候选列表定位搜索框。仅提供预览和复制。";
        if(field.Renderer)return prefix+"已识别内嵌编辑框，可读取选区。能否回填会在点击后核验。";
        if(field.NativeEdit!=IntPtr.Zero)return prefix+"已识别原生编辑框，支持增强取文与回填，写入前会复核选区。";
        return prefix+(field.ProviderPid==field.Process?"已识别输入框":"已识别内嵌输入框")+(result.Plain&&result.Writer!=null&&result.Range!=null?"，替换前会再次核对原文及选区。":"，译文仅可复制。");
    }
    async void DiagnoseInput(){
        var button=Btn("InputDiagnose");if(!button.IsEnabled||isolated)return;
        button.IsEnabled=false;diagnosedApp=null;InputCounts();int epoch=inputEpoch;
        try{
            for(int i=5;i>0;i--){
                Label("InputReport","请切换到目标应用并点入输入框，"+i+" 秒后检测。只检查控件接口，不读取原文。");
                await Task.Delay(1000);if(quitting)return;
                if(epoch!=inputEpoch){Label("InputReport","检测已取消，请重新检测。");return;}
            }
            var origin=GetForegroundWindow();var policy=CurrentInputPolicy(false);
            var probe=Task.Run(()=>{try{return InputProvider.Probe(origin,policy);}catch{ return null; }});
            if(await Task.WhenAny(probe,Task.Delay(3000))!=probe){Label("InputReport","应用未及时响应，可选择应用程序手动添加。");return;}
            var result=await probe;if(quitting||epoch!=inputEpoch)return;
            if(origin!=GetForegroundWindow()){Label("InputReport","检测时窗口已切换，请重新检测。");return;}
            var app=policy.App;
            if(!string.IsNullOrEmpty(app)&&!policy.Private&&!UnsafeApp(app)&&!inputDisabled.Contains(app)&&!inputCompatible.Contains(app))diagnosedApp=app;
            string status=recentOrbWindow==origin&&!string.IsNullOrEmpty(app)&&!policy.Private&&!UnsafeApp(app)&&unchecked((uint)(Environment.TickCount-recentOrbTime))<1350?recentOrbStatus:null;
            Label("InputReport",InputReport(policy,result)+(!Checked("InputAuto")?" 当前气泡总开关已关闭。":string.IsNullOrEmpty(status)?"":" 最近检测："+status));InputCounts();
        }catch(Exception){if(!quitting)Label("InputReport","无法检查当前窗口，请重新检测或手动添加应用。");}
        finally{button.IsEnabled=true;}
    }
}
}
