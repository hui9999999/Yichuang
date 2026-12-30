using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
namespace Yichuang {
public partial class Desktop {
    readonly DispatcherTimer inputTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(260)};
    Dictionary<string,string> inputApps;
    HashSet<string> inputDisabled;
    Window inputOrb,parkedOrb;
    InputField inputAnchor;
    bool inputPolling,inputOpening,inputMoved;
    int inputEpoch,orbActiveAt;
    int orbInteraction;
    void SetupDesktopInput(Preferences p){
        inputApps=p.InputApps??new Dictionary<string,string>();inputDisabled=InputNames(p.InputDisabled);
        SetupInputCompatibility(p);
        On("InputOptions",()=>ToggleDetails("InputDetails","InputOptions","展开"));
        On("InputReset",ResetInputPreferences);
        Get<CheckBox>("InputDirect").IsChecked=p.InputDirect;
        BindPreference("InputDirect",(v,b)=>v.InputDirect=b);
        var lang=Get<ComboBox>("InputTarget");var style=Get<ComboBox>("InputStyle");
        SetInputList(lang,Engine.Languages,p.InputTarget);SetInputList(style,Engine.InputStyles,p.InputStyle);
        lang.SelectionChanged+=(s,e)=>SavePreference(v=>v.InputTarget=(string)lang.SelectedItem);
        style.SelectionChanged+=(s,e)=>SavePreference(v=>v.InputStyle=(string)style.SelectedItem);
        Get<CheckBox>("InputAuto").IsChecked=p.InputAuto;
        BindPreference("InputAuto",(v,b)=>v.InputAuto=b,b=>{SetHubState(10,b);if(!b)CloseDesktopInput();else if(!isolated)inputTimer.Start();});
        inputTimer.Tick+=InputTick;if(!isolated&&p.InputAuto)inputTimer.Start();
    }
    void SetInputList(ComboBox box,string[] items,string selected){box.ItemsSource=items;box.SelectedIndex=Math.Max(0,Array.IndexOf(items,selected));PrepareMenu(box);}
    string InputLanguage(string app){string lang;return inputApps.TryGetValue(app,out lang)&&Engine.Languages.Contains(lang)?lang:(string)Get<ComboBox>("InputTarget").SelectedItem;}
    void CloseDesktopInput(){
        inputEpoch++;inputTimer.Stop();HideInputOrb();
        if(parkedOrb!=null){parkedOrb.Close();parkedOrb=null;}
        if(popup!=null)popup.Close();
    }
    void OrbPolling(bool idle){
        var interval=TimeSpan.FromMilliseconds(idle?410:260);
        if(inputTimer.Interval!=interval)inputTimer.Interval=interval;
    }
    void HideInputOrb(){
        StopOrbSlide();OrbPolling(false);
        if(inputOrb==null)return;
        var win=inputOrb;inputOrb=null;inputAnchor=null;
        win.ReleaseMouseCapture();win.ToolTip=null;win.Hide();parkedOrb=win;
    }
    // Visual hints belong only to the orb, not the provider identity.
    sealed class InputField {
#if TESTING
        internal Forms.TextBoxBase Fixture;internal Func<bool> TestWindow;
#endif
        internal bool Renderer,Suggestion;internal PaintedTarget Painted;internal VisualEditor Visual;internal Rect OrbBounds=Rect.Empty,OrbInk=Rect.Empty;internal int OrbFocus,OrbSeen;
        internal IntPtr Origin,NativeEdit;internal bool RichEdit,Document;internal int Process,ProviderPid;internal int[] Id;internal string App;internal Rect Bounds,Caret=Rect.Empty;internal bool HasSuffix,Manual;internal Rect Bubble=Rect.Empty;
        internal bool Same(InputField other){return other!=null&&(Visual==null?other.Visual==null:Visual.Same(other.Visual))&&other.Origin==Origin&&Renderer==other.Renderer&&Suggestion==other.Suggestion&&NativeEdit==other.NativeEdit&&RichEdit==other.RichEdit&&Document==other.Document&&Process==other.Process&&ProviderPid==other.ProviderPid&&App==other.App&&Manual==other.Manual&&Id.SequenceEqual(other.Id);}
    }
    sealed class InputSnapshot {
        internal InputField Field;internal DraftSession Session;internal string Value,Text,Hint,Diagnostic;internal bool ReviewOnly,RetryDraft;internal int Start,End;internal bool Writable,Enhanced,NeedsCopy,ConfirmOnly;
        // Review never grants direct write access. The target and the original
        // recognition must both survive until an explicit, fresh verification.
        internal bool CanVerifyDraft {get{return ReviewOnly&&!Writable&&Field.Manual&&Field.App=="weixin"&&
            Session!=null&&Session.Context!=0&&Session.Target!=null&&Session.Target.Same(Field.Painted)&&
            ConfirmOnly&&Enhanced&&DraftExchange.Plain(Value)&&Value==Text;}}
        internal bool CanDirect {get{return Writable&&!ConfirmOnly&&!Field.Manual&&!Field.RichEdit;}}
        // For an assisted undo restore just the previous span, not the whole rich document.
        internal int UndoStart,UndoEnd;internal string UndoText;
        internal bool Matches(InputSnapshot next){return Writable&&next!=null&&next.Writable&&Enhanced==next.Enhanced&&ConfirmOnly==next.ConfirmOnly&&Field.Same(next.Field)&&Value==next.Value&&Start==next.Start&&End==next.End;}
        internal string Replace(string text){return Start==End?text:Value.Substring(0,Start)+text+Value.Substring(End);}
    }
    static readonly Regex privateField=new Regex(@"pass(?:word|code|wd)|secret|token|one.?time|otp|captcha|verif(?:ication|y).?code|credit.?card|card.?number|cv[cv]|\bpin\b|密码|验证码|校验码|动态码|卡号|银行卡|信用卡|支付|安全码|密钥",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static bool UnsafeApp(string app){return Browser(app)||new[]{"windowsterminal","conhost","cmd","powershell","pwsh","keepass","keepassxc","1password","bitwarden","credentialuibroker","logonui","mstsc","consent","dashlane","lastpass","protonpass","enpass","wezterm-gui","alacritty","mintty","putty","windowsterminalpreview","ssh","wt","lockapp","yichuang"}.Contains(app);}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,System.Text.StringBuilder name,int size);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd,ref System.Drawing.Point pt);
    [StructLayout(LayoutKind.Sequential)]
    struct InputThreadInfo {
        public int Size,Flags;public IntPtr Active,Focus,Capture,Menu,Move,Caret;public WindowBounds Box;
    }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread,ref InputThreadInfo info);
    static Rect NativeCaret(InputField field){
        uint pid;uint thread=GetWindowThreadProcessId(field.Origin,out pid);
        var info=new InputThreadInfo{Size=Marshal.SizeOf(typeof(InputThreadInfo))};
        if(thread==0||!GetGUIThreadInfo(thread,ref info)||info.Caret==IntPtr.Zero||info.Active!=field.Origin||
            GetAncestor(info.Caret,2)!=field.Origin||info.Focus==IntPtr.Zero||GetAncestor(info.Focus,2)!=field.Origin||!IsWindowVisible(info.Caret))return Rect.Empty;
        var box=info.Box;var point=new System.Drawing.Point(box.Left,box.Top);
        if(box.Bottom-box.Top<6||box.Bottom-box.Top>120||!ClientToScreen(info.Caret,ref point))return Rect.Empty;
        var rect=new Rect(point.X,point.Y,Math.Max(1,box.Right-box.Left),box.Bottom-box.Top);
        return field.Bounds.Contains(rect)?rect:Rect.Empty;
    }
    static bool WeChatWindow(string app,string name,WindowBounds r){
        return (app=="weixin"||app=="wechat")&&Regex.IsMatch(name,@"^(Qt\d+QWindowIcon|WeChatMainWndForPC)$")&&r.Right-r.Left>=480&&r.Bottom-r.Top>=360;
    }
    sealed class InputProvider {
        internal Accessibility.IAccessible Node;internal EditorText Editor;internal AutomationElement Element;internal InputField Field;internal TextPattern Range;internal ValuePattern Writer;internal bool Plain;
        internal static bool ExtraEditor(ControlType type,bool enhanced){
            return enhanced&&(type==ControlType.ComboBox||type==ControlType.Custom);
        }
        internal static InputProvider Probe(IntPtr origin,InputPolicy policy){
            int pid=Pid(origin);if(pid<=0||pid==ownPid||GetForegroundWindow()!=origin)return null;
            var app=AppName(pid);policy.App=app;policy.NoVisual=true;
            if(UnsafeApp(app)||policy.Disabled.Contains(app))return null;
            if(NativePassword(origin)){policy.Private=true;return null;}
            bool chat=app=="weixin"||app=="wechat"||app=="workbuddy-app";
            InputProvider result=null;bool opaque=false;
            try{
                var el=AutomationElement.FocusedElement;opaque=el==null;
                if(el!=null){
                    var c=el.Current;
                    if(c.IsPassword||privateField.IsMatch(c.AutomationId??"")){policy.Private=true;return null;}
                    bool extra=ExtraEditor(c.ControlType,policy.Assist);
                    bool edit=c.ControlType==ControlType.Edit||extra;
                    policy.Control=c.ControlType.ProgrammaticName;
                    policy.NoVisual=!c.IsEnabled||!c.HasKeyboardFocus||c.IsOffscreen||privateField.IsMatch(c.Name+" "+c.HelpText);
                    // Do not bypass a known editor that was rejected as read-only or unsafe.
                    opaque=c.ControlType!=ControlType.Edit&&c.ControlType!=ControlType.Document&&!c.IsPassword;
                    bool embedded=c.ProcessId!=pid;
                    if(edit||c.ControlType==ControlType.Document){
                        if(privateField.IsMatch(c.Name+" "+c.HelpText)){policy.Private=true;return null;}
                        if(c.HasKeyboardFocus&&policy.Mode!=InputMode.Manual&&(!chat||edit)&&
                           (!embedded||policy.Mode==InputMode.Smart&&edit&&EmbeddedOwner(el,origin))){
                            var field=new InputField{Origin=origin,Process=pid,App=app,ProviderPid=c.ProcessId};
                            result=Inspect(el,field,policy.Assist);
                            if(result!=null&&embedded&&!policy.Assist)result.Plain=false;
                            if(edit&&result==null){
                                // A known, empty or rejected text provider is not an OCR fallback.
                                // A custom editor with no text interfaces can use an explicit zone.
                                object pattern;
                                bool textProvider=el.TryGetCurrentPattern(TextPattern.Pattern,out pattern)||el.TryGetCurrentPattern(ValuePattern.Pattern,out pattern);
                                if(extra&&textProvider)opaque=false;
                                policy.NoVisual=policy.NoVisual||textProvider||!false.Equals(el.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty,true));
                            }
                        }
                    }
                }
            }catch(ElementNotAvailableException){policy.NoVisual=true;}catch(COMException){policy.NoVisual=true;}
            catch(InvalidOperationException){policy.NoVisual=true;}catch(NotSupportedException){policy.NoVisual=true;}catch(UnauthorizedAccessException){policy.NoVisual=true;}
            // A Win32 editor can expose only the host pane to FocusedElement.
            // Resolve its exact focused child, never search the window for text.
            if(result==null&&policy.Assist)result=NativeProvider(origin,pid,app,policy);
            // UIA ValuePattern alone cannot test for ink without reading the entire draft.
            // Prefer a focused, bounded IA2 range over this or a read-only preview.
            if(policy.Assist&&!policy.Private&&(result==null||result.Field.NativeEdit==IntPtr.Zero&&(result.Range==null||!result.Plain||result.Writer==null))){
                var renderer=RendererProvider(origin,pid,app,policy,result!=null&&!result.Field.Document);
                if(renderer!=null&&(result==null||result.Field.Bounds.IntersectsWith(renderer.Field.Bounds)))result=renderer;
            }
            if(policy.Private)return null;
            // A large web document in a multi-pane chat host is not the draft.
            if(result!=null&&result.Field.Document&&result.Field.NativeEdit==IntPtr.Zero&&FeishuApp(app)&&
                result.Field.Bounds.Height>WindowArea(origin).Height*.55)result=null;
            if(result==null&&policy.Mode!=InputMode.Standard){
                var field=ManualField(origin,pid,app,policy);
                if(field!=null&&policy.Assist&&field.Caret.IsEmpty&&policy.VisualAllowed(app))field.Caret=AccessibleCaret(field);
                if(field!=null&&policy.CanInspectDraft(app,opaque)){
                    field.Painted=PaintedTarget.Find(field);
                    if(field.Painted!=null)field.Id=new[]{pid,field.Painted.Surface.ToInt32(),field.Painted.Focus.ToInt32()};
                }
                if(field!=null)result=new InputProvider{Field=field};
            }else if(result!=null&&result.Field.Caret.IsEmpty&&policy.Mode==InputMode.Smart){
                result.Field.Caret=NativeCaret(result.Field);
                if(result.Field.Caret.IsEmpty&&policy.Assist)result.Field.Caret=AccessibleCaret(result.Field);
            }
            return GetForegroundWindow()==origin&&Pid(origin)==pid?result:null;
        }
        internal static InputProvider Inspect(AutomationElement el,InputField field,bool enhanced=false){
            var c=el.Current;
            bool extra=ExtraEditor(c.ControlType,enhanced);
            if(!false.Equals(el.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty,true))||c.IsOffscreen||!c.IsEnabled||
               (!extra&&c.ControlType!=ControlType.Edit&&c.ControlType!=ControlType.Document))return null;
            if(privateField.IsMatch(c.AutomationId+" "+c.Name+" "+c.HelpText))return null;
            field.Bounds=c.BoundingRectangle;field.Id=el.GetRuntimeId();field.Document=c.ControlType==ControlType.Document;
            if(field.Id==null||field.Id.Length==0||field.Bounds.IsEmpty||field.Bounds.Width<24||field.Bounds.Height<8)return null;
            object obj;var writer=el.TryGetCurrentPattern(ValuePattern.Pattern,out obj)?(ValuePattern)obj:null;
            if(writer!=null&&writer.Current.IsReadOnly)return null;
            if(enhanced&&!extra&&field.ProviderPid==field.Process&&BindNativeEdit(el,field)){
                // Direct2D RichEdit doesn't always expose a Win32 caret. Preserve
                // the UIA anchor even when the edit itself is native.
                if(field.Document||field.App=="notepad"){
                    try{
                        if(el.TryGetCurrentPattern(TextPattern.Pattern,out obj)){
                            var pattern=(TextPattern)obj;PlaceCaret(field,pattern,pattern.DocumentRange);
                        }
                    }catch(NotSupportedException){}catch(InvalidOperationException){}catch(COMException){}
                }
                return new InputProvider{Element=el,Field=field};
            }
            if(!el.TryGetCurrentPattern(TextPattern.Pattern,out obj)){
                if(c.ControlType!=ControlType.Edit||writer==null||writer.Current.IsReadOnly)return null;
                return new InputProvider{Element=el,Field=field,Writer=writer};
            }
            var range=(TextPattern)obj;var doc=range.DocumentRange;
            if(writer!=null?writer.Current.IsReadOnly:!false.Equals(doc.GetAttributeValue(TextPattern.IsReadOnlyAttribute)))return null;
            // Custom fields and editable combo boxes must expose actual text
            // selection, not just a selected option/value. UIA preview only.
            if(extra&&(range.SupportedTextSelection==SupportedTextSelection.None||
                !false.Equals(doc.GetAttributeValue(TextPattern.IsReadOnlyAttribute))))return null;
            if(doc.CompareEndpoints(TextPatternRangeEndpoint.Start,doc,TextPatternRangeEndpoint.End)==0)return null;
            bool plain=c.ControlType==ControlType.Edit&&!Regex.IsMatch(c.ClassName??"","rich|document|scintilla",RegexOptions.IgnoreCase);
            PlaceCaret(field,range,doc);
            return new InputProvider{Element=el,Field=field,Range=range,Writer=writer,Plain=plain};
        }
        static void PlaceCaret(InputField field,TextPattern range,TextPatternRange doc){
            // Obtain only rectangles, never the draft. Providers that do not
            // expose a caret keep the original control-edge placement.
            try{
                var spans=range.SupportedTextSelection==SupportedTextSelection.None?null:range.GetSelection();
                if(spans!=null&&spans.Length==1){
                    var tail=spans[0].Clone();
                    field.HasSuffix=tail.CompareEndpoints(TextPatternRangeEndpoint.End,doc,TextPatternRangeEndpoint.End)<0;
                    tail.MoveEndpointByRange(TextPatternRangeEndpoint.Start,tail,TextPatternRangeEndpoint.End);
                    var boxes=tail.GetBoundingRectangles();
                    if(boxes.Length==0){
                        tail.MoveEndpointByUnit(TextPatternRangeEndpoint.Start,TextUnit.Character,-1);
                        boxes=tail.GetBoundingRectangles();
                    }
                    if(boxes.Length>0){var r=boxes[boxes.Length-1];if(r.Height>0&&field.Bounds.IntersectsWith(r))field.Caret=r;}
                }
            }catch(NotSupportedException){}catch(InvalidOperationException){}catch(System.Runtime.InteropServices.COMException){}
        }
        internal InputSnapshot Capture(bool verifyNative=false){
            if(Field.Manual)return new InputSnapshot{Field=Field,Text=""};
            if(Editor!=null)return ReadRenderer(Field,Editor,Node);
            if(Field.NativeEdit!=IntPtr.Zero)return NativeSnapshot(Field,verifyNative);
            if(Range==null)return new InputSnapshot{Field=Field,Text=Writer.Current.Value}; // unknown selection: copy only
            var doc=Range.DocumentRange;var spans=Range.SupportedTextSelection==SupportedTextSelection.None?null:Range.GetSelection();
            if(spans!=null&&spans.Length>1)throw new IOException("请选择一段连续的文字。");
            var selected=spans!=null&&spans.Length==1?spans[0]:null;
            var part=selected==null?"":selected.GetText(16001);
            var value=doc.GetText(16001);var snap=new InputSnapshot{Field=Field,Value=value,Text=part.Length==0?value:part};
            if(part.Length>0)snap.End=part.Length;
            if(selected==null||!Plain||Writer==null||value.Length>16000||Writer.Current.Value!=value)return snap;
            var before=doc.Clone();before.MoveEndpointByRange(TextPatternRangeEndpoint.End,selected,TextPatternRangeEndpoint.Start);
            string prefix=before.GetText(16001);snap.Start=prefix.Length;snap.End=prefix.Length+part.Length;
            snap.Writable=value.StartsWith(prefix+part,StringComparison.Ordinal);
            snap.Enhanced=Field.ProviderPid!=0&&Field.ProviderPid!=Field.Process;
            return snap;
        }
    }
    static InputSnapshot CaptureInput(IntPtr origin,InputField anchor,InputPolicy policy,bool allowManual=false,bool verifyNative=false){
        var provider=InputProvider.Probe(origin,policy);
        if(provider==null||anchor!=null&&!anchor.Same(provider.Field))return null;
        if(GetForegroundWindow()!=origin)return null;
        if(!provider.Field.Manual&&provider.Editor==null&&(!provider.Element.Current.HasKeyboardFocus||provider.Element.Current.IsPassword))return null;
        var result=provider.Capture(verifyNative);
        if(provider.Field.Suggestion){
            // The highlighted option can move independently of the editor.
            // Re-resolve its owner before allowing the preview to leave this probe.
            var current=InputProvider.Probe(origin,policy);
            if(current==null||!provider.Field.Same(current.Field))return null;
        }
        if(result==null&&allowManual&&policy.Assist&&GetForegroundWindow()==origin&&!policy.Private&&
            (provider.Field.Renderer||provider.Field.NativeEdit!=IntPtr.Zero)){
            var f=provider.Field;
            // Never attach a writer to OCR or pasted content.
            return new InputSnapshot{Text="",Field=new InputField{Manual=true,Origin=origin,App=f.App,Process=f.Process,Id=new[]{f.Process},Bounds=f.Bounds,Caret=f.Caret}};
        }
        return result;
    }
    static InputSnapshot CommitInput(InputSnapshot expected,string next,CancellationToken token){
        if(!expected.Writable||expected.Session!=null||expected.Field.Manual||expected.Field.NativeEdit!=IntPtr.Zero)return null;
        var policy=new InputPolicy{Mode=expected.Enhanced?InputMode.Smart:InputMode.Standard,Enhanced=expected.Enhanced};
        var field=expected.Field;var provider=InputProvider.Probe(field.Origin,policy);
        if(provider==null||!field.Same(provider.Field)||next.Length>16000)return null;
        token.ThrowIfCancellationRequested();
        if(provider.Editor!=null)return WriteRenderer(provider,expected,next,token);
        if(!expected.Matches(provider.Capture()))return null;
        if(GetForegroundWindow()!=field.Origin||!provider.Element.Current.HasKeyboardFocus||provider.Element.Current.IsPassword||provider.Writer.Current.Value!=expected.Value)return null;
        token.ThrowIfCancellationRequested();
        provider.Writer.SetValue(next);
        // Some embedded editors publish their new UIA value one frame later.
        // Retry only the readback; never send a second write or follow focus.
        for(int i=0;i<5;i++){
            if(i>0)Thread.Sleep(35);token.ThrowIfCancellationRequested();
            if(GetForegroundWindow()!=field.Origin||!provider.Element.Current.HasKeyboardFocus)return null;
            var now=CaptureInput(field.Origin,field,policy);
            if(now==null||!now.Writable)return null;
            if(now.Value==next)return now;
            if(now.Value!=expected.Value)return null;
        }
        return null;
    }
    Task slowInputProbe;IntPtr slowInputWindow;
    // One short-lived status label for the diagnostic page. No field values,
    // window titles or pixel data leave the current probe.
    string recentOrbStatus;IntPtr recentOrbWindow;int recentOrbTime;
    async void InputTick(object sender,EventArgs e){
        if(quitting||askingCloud||isolated||selecting||pickingInputZone)return;
        var front=GetForegroundWindow();
        if(popup!=null){
            if(front!=IntPtr.Zero&&front!=(IntPtr)popup.Tag&&front!=new WindowInteropHelper(popup).Handle&&!popup.IsActive)popup.Close();
            else if(GetAsyncKeyState(27)<0&&!popup.IsActive)popup.Close();
            return;
        }
        if(inputOrb!=null&&inputAnchor.Origin!=front)HideInputOrb();
        if(inputOpening||inputPolling||inputOrb!=null&&inputOrb.IsMouseCaptured)return;
        if(slowInputProbe!=null&&slowInputProbe.IsCompleted)slowInputProbe=null;
        if(slowInputProbe!=null&&slowInputWindow==front)return;
        if(front==IntPtr.Zero||selecting||selectionWindow!=null||Pid(front)==ownPid){HideInputOrb();return;}
        inputPolling=true;int epoch=inputEpoch;var policy=CurrentInputPolicy(false);
        try{
            // Keep a slow renderer from stalling the next foreground app. Never
            // queue repeated UIA calls behind an unresponsive provider.
            var handle=inputOrb==null?IntPtr.Zero:new WindowInteropHelper(inputOrb).Handle;
            int interaction=draftInteraction;
            var prior=inputAnchor!=null&&orbInteraction==interaction?inputAnchor:null;
            var query=Task.Run(()=>{try{return ProbeOrb(front,policy,handle,prior);}catch{policy.OrbReason="无法读取当前控件接口。";return null;}});
            if(await Task.WhenAny(query,Task.Delay(1100))!=query){
                slowInputProbe=query;slowInputWindow=front;
                if(epoch==inputEpoch)HideInputOrb();return;
            }
            var field=await query;
            if(epoch!=inputEpoch||quitting||inputOpening||popup!=null||selecting||pickingInputZone)return;
            if(inputOrb!=null&&inputOrb.IsMouseCaptured)return;
            if(front!=GetForegroundWindow()||selectionWindow!=null){HideInputOrb();return;}
            recentOrbWindow=front;recentOrbTime=Environment.TickCount;
            recentOrbStatus=policy.Private?null:field!=null?"已定位「译」气泡。":policy.OrbReason;
            if(field==null||inputDisabled.Contains(field.App)){HideInputOrb();return;}
            if((field.Painted!=null||field.Visual!=null)&&draftInteraction!=interaction){HideInputOrb();return;}
            if((field.Painted!=null||field.Visual!=null)&&orbInteraction!=interaction)inputMoved=false;
            orbInteraction=interaction;
            // Only HoldOrb returns the prior instance. Never re-show a dismissed
            // window or reset its idle timer on an inconclusive frame.
            if(ReferenceEquals(field,prior)){StopOrbSlide();OrbPolling(false);return;}
            if(!field.Same(inputAnchor)){HideInputOrb();ShowInputOrb(field);}
            else UpdateInputOrb(field,Environment.TickCount,OrbNear(inputOrb));
        }catch{HideInputOrb();}finally{inputPolling=false;}
    }
    void UpdateInputOrb(InputField field,int now,bool near){
        bool stable=SameOrbPoint(inputAnchor.Caret,field.Caret)&&inputAnchor.Bounds==field.Bounds&&
            inputAnchor.HasSuffix==field.HasSuffix&&inputAnchor.OrbBounds==field.OrbBounds;
        if(stable)field.Caret=inputAnchor.Caret;
        inputAnchor=field;
        if(!stable||near)orbActiveAt=now;
        bool idle=unchecked((uint)(now-orbActiveAt))>=2300;
        double opacity=idle ? .48 : 1;
        if(inputOrb.Opacity!=opacity)inputOrb.Opacity=opacity;
        OrbPolling(idle&&(field.Painted!=null||field.Visual!=null));
        if(!inputMoved&&!near)PositionInput(inputOrb,field,true);
    }
    Window InputWindow(double width,double height){
        var win=new Window{Title="译窗 · 输入翻译",Topmost=true,ShowInTaskbar=false,ShowActivated=false,AllowsTransparency=true,Background=Brushes.Transparent,Width=width,Height=height,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,FontFamily=w.FontFamily,FontSize=14};
        StyleWindow(win);return win;
    }
    static Point InputPosition(Rect r,Rect caret,Rect area,Size size,bool orb,bool suffix,bool manual,Rect bubble){
        double width=size.Width,height=size.Height;
        double x=r.Left,y=r.Bottom+7;
        if(orb){
            if(!caret.IsEmpty){
                x=caret.Right+10;y=caret.Top+(caret.Height-height)/2;
                if(suffix||x+width+20>Math.Min(r.Right,area.Right)){
                    x=caret.Right-width/2;y=caret.Bottom+7;
                    if(y+height>area.Bottom)y=caret.Top-height-7;
                }
            }else if(manual){x=r.Right-width-14;y=r.Bottom-110-height;}
            else if(r.Right+width+8<area.Right){x=r.Right+6;y=r.Bottom-height;}
            else{x=r.Right-width;if(y+height>area.Bottom)y=r.Top-height-7;}
        }else{
            var target=r;
            if(!bubble.IsEmpty){
                if(manual||!r.IntersectsWith(bubble)&&Math.Abs(bubble.Left-r.Right)>10)target=bubble;
                x=bubble.Left-80;
                if(manual&&r.Contains(bubble))x=Math.Min(x,r.Right-width-14);
            }
            else if(!caret.IsEmpty){x=Math.Max(r.Left,caret.Right-80);if(r.Height>150||manual)target=caret;}
            else if(manual){x=r.Right-width-14;target=new Rect(x,r.Bottom-144,36,34);}
            bool above=manual&&!bubble.IsEmpty&&target.Top-height-7>=area.Top;
            if(target.Bottom+7+height>area.Bottom&&target.Top-area.Top>area.Bottom-target.Bottom)above=true;
            y=above?target.Top-height-7:target.Bottom+7;
        }
        return new Point(Math.Max(area.Left,Math.Min(x,area.Right-width)),Math.Max(area.Top,Math.Min(y,area.Bottom-height)));
    }
    void PositionInput(Window win,InputField field,bool orb){
        var scale=PresentationSource.FromVisual(w).CompositionTarget.TransformFromDevice;
        var r=orb&&!field.OrbBounds.IsEmpty?field.OrbBounds:field.Bounds;var focus=field.Caret.IsEmpty?r:field.Caret;
        var screen=Forms.Screen.FromPoint(new System.Drawing.Point((int)focus.Right-1,(int)focus.Bottom-1)).WorkingArea;
        var area=Rect.Transform(new Rect(screen.X,screen.Y,screen.Width,screen.Height),scale);
        double height=win.ActualHeight>0?win.ActualHeight:win.Height;
        var pos=InputPosition(Rect.Transform(r,scale),Rect.Transform(field.Caret,scale),area,new Size(win.Width,height),orb,field.HasSuffix,field.Manual,field.Bubble);
        if(orb&&!field.OrbBounds.IsEmpty&&field.Visual==null){
            var row=Rect.Transform(field.Caret,scale);var box=Rect.Transform(r,scale);
            // Keep the upper edge off the preceding line; avoid the Send button.
            if(pos.Y>=row.Bottom&&pos.Y+height>box.Bottom)pos.X=Math.Min(pos.X,box.Right-150-win.Width);
            else if(pos.X>=row.Right)pos.Y=Math.Max(pos.Y,row.Top-3);
            pos.X=Math.Max(area.Left,Math.Min(pos.X,area.Right-win.Width));
            pos.Y=Math.Max(area.Top,Math.Min(pos.Y,area.Bottom-height));
        }
        if(orb&&win.IsVisible){
            StopOrbSlide();
            double distance=(pos-new Point(win.Left,win.Top)).Length;
            if(distance<1.5)return;
            if(distance<180&&Motion){SlideOrb(win,pos);return;}
        }
        win.Left=pos.X;win.Top=pos.Y;
    }
    Border InputFrame(UIElement child,double radius){
        var b=new Border{CornerRadius=new CornerRadius(radius),BorderThickness=new Thickness(1),Child=child};
        b.SetResourceReference(Border.BackgroundProperty,"Paper");b.SetResourceReference(Border.BorderBrushProperty,"Edge");return b;
    }
    Window DraftStatus(PaintedTarget target,string title){
        // Keep the small progress indicator to the left of both sampled strips.
        var busy=InputWindow(152,34);var scale=CaptionScale();
        busy.Left=target.Bounds.Left*scale.M11+10;busy.Top=target.Bounds.Bottom*scale.M22-86;
        var label=new TextBlock{Text=title,FontSize=13,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        label.SetResourceReference(TextBlock.ForegroundProperty,"Accent");busy.Content=InputFrame(label,10);
        busy.SourceInitialized+=(o,e)=>{var handle=new WindowInteropHelper(busy).Handle;SetWindowLong(handle,-20,GetWindowLong(handle,-20)|0x08000020);};
        if(isolated)busy.Opacity=0;
        busy.Show();return busy;
    }
    void ShowInputOrb(InputField field){
        inputAnchor=field;orbActiveAt=Environment.TickCount;inputMoved=false;
        var win=AcquireInputOrb();
        win.ToolTip=(field.Visual!=null?"本地识别输入区 · 仅预览和复制":field.Painted!=null?"微信 · 本地识别草稿，点替换后才核对原文":field.Manual?InputAppTitle(field.App)+" · 粘贴或框选翻译":InputLanguage(field.App))+" · 拖动调整位置 · 右键停用此应用";
        PositionInput(win,field,true);win.Show();
    }
    Window AcquireInputOrb(){
        inputOrb=parkedOrb??CreateInputOrb();parkedOrb=null;
        inputOrb.Opacity=1;
        return inputOrb;
    }
    Window CreateInputOrb(){
        var win=InputWindow(36,34);
        var label=new TextBlock{Text="译",FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};label.SetResourceReference(TextBlock.ForegroundProperty,"Accent");
        win.Content=InputFrame(label,11);win.Cursor=Cursors.Hand;
        win.SourceInitialized+=(o,e)=>{var h=new WindowInteropHelper(win).Handle;SetWindowLong(h,-20,GetWindowLong(h,-20)|0x08000000);HwndSource.FromHwnd(h).AddHook(OrbMessage);};
        win.MouseEnter+=(o,e)=>{win.Opacity=1;orbActiveAt=Environment.TickCount;OrbPolling(false);};
        Point start=new Point(),home=new Point();bool drag=false;
        win.MouseLeftButtonDown+=(o,e)=>{StopOrbSlide();start=win.PointToScreen(e.GetPosition(win));home=new Point(win.Left,win.Top);drag=false;win.CaptureMouse();};
        win.MouseMove+=(o,e)=>{
            if(!win.IsMouseCaptured)return;var delta=win.PointToScreen(e.GetPosition(win))-start;
            if(!drag&&delta.Length<5)return;inputMoved=drag=true;var shift=PresentationSource.FromVisual(win).CompositionTarget.TransformFromDevice.Transform(delta);
            win.Left=home.X+shift.X;win.Top=home.Y+shift.Y;
        };
        // The same HWND can be shown for a different editor. Never close over
        // a field from a previous showing; click still does a fresh capture.
        win.MouseLeftButtonUp+=async(o,e)=>{
            if(!win.IsMouseCaptured)return;
            win.ReleaseMouseCapture();var field=inputAnchor;
            if(!drag&&inputOrb==win&&field!=null)await OpenDesktopInput(field.Origin,field);
        };
        win.MouseRightButtonUp+=(o,e)=>{if(inputOrb==win&&inputAnchor!=null)DisableInput(inputAnchor.App);};
        return win;
    }
    bool DisableInput(string name){
        var list=inputDisabled.Concat(new[]{name}).ToArray();
        if(!SavePreference(v=>v.InputDisabled=list))return false;
        inputDisabled.Add(name);InputCounts();HideInputOrb();Notice("已停用 "+name+" 的输入气泡，可在「输入翻译 → 应用兼容管理」中恢复。");return true;
    }
    static IntPtr OrbMessage(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){if(msg==0x21){handled=true;return new IntPtr(3);}return IntPtr.Zero;}
    async Task OpenDesktopInput(IntPtr origin,InputField anchor){
        if(inputOpening||quitting)return;
        var bubble=anchor!=null&&inputOrb!=null&&(inputMoved||anchor.Caret.IsEmpty)?new Rect(inputOrb.Left,inputOrb.Top,inputOrb.Width,inputOrb.Height):Rect.Empty;
        inputOpening=true;int epoch=++inputEpoch;HideInputOrb();CancelSelection();if(popup!=null)popup.Close();
        try{
            var policy=CurrentInputPolicy(anchor==null);InputSnapshot snap;
            if(anchor!=null&&anchor.Visual!=null){
                await Task.Delay(65);
                if(quitting||epoch!=inputEpoch||GetForegroundWindow()!=origin)return;
                snap=await Task.Run(()=>ReadVisual(anchor,policy));
                if(snap==null&&epoch==inputEpoch&&GetForegroundWindow()==origin){Notice("输入区域、焦点或文字已变化，请重试或重新框选。");return;}
            }else snap=await Task.Run(()=>CaptureInput(origin,anchor,policy,true));
            if(quitting||epoch!=inputEpoch||GetForegroundWindow()!=origin)return;
            if(snap!=null&&snap.Field.Manual&&anchor!=null&&anchor.Painted!=null&&anchor.Painted.Same(snap.Field.Painted)&&policy.Assist){
                var busy=DraftStatus(snap.Field.Painted,"正在本地识别…");
                try{snap=await ReadPainted(snap,epoch,anchor);}finally{busy.Close();}
                if(quitting||epoch!=inputEpoch||GetForegroundWindow()!=origin)return;
                if(snap.Session!=null||snap.ReviewOnly)bubble=Rect.Empty;
            }
            if(snap!=null&&snap.NeedsCopy){
                try{snap.Text=await CopyNativeSelection(snap,epoch);}
                catch(SelectionCopyException ex){Notice(ex.Message);return;}
                if(quitting||epoch!=inputEpoch||GetForegroundWindow()!=origin)return;
                if(string.IsNullOrWhiteSpace(snap.Text)){Notice("未确认选区内容，请重新选择或使用框选识别。");return;}
            }
            if(snap==null){Notice(anchor!=null&&!policy.Private?"输入焦点已变化，请重新点击「译」。":InputReport(policy,null));return;}
            snap.Field.Bubble=bubble;
            if(snap.Diagnostic==null)snap.Diagnostic=InputDiagnostic(snap);
            if(!snap.Field.Manual&&(string.IsNullOrWhiteSpace(snap.Text)||snap.Text.Length>16000)){Notice("请输入或选中 1 至 16000 个字符。");return;}
            var card=new InputCard(this,snap);popup=card.Host;inputTimer.Start();PositionInput(popup,snap.Field,false);popup.Show();
            card.Start(anchor!=null&&Checked("InputDirect")&&snap.CanDirect);
        }catch(Exception ex){if(!quitting)Notice(ex.Message);}finally{inputOpening=false;}
    }
}
}
