using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Pixel=System.Drawing.Point;
namespace Yichuang {
public partial class Desktop {
    [Conditional("TESTING")]
    static void SelectionTrace(string stage){
#if TESTING
        if(selectionProbe)System.IO.File.AppendAllText("selection-probe.txt",Environment.TickCount+" "+stage+Environment.NewLine);
#endif
    }
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Pixel point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flag);
    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [StructLayout(LayoutKind.Sequential)]
    struct WindowBounds { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr handle,out WindowBounds bounds);
    bool InsideSelection(Pixel point){
        if(PinMenuOpen||askingCloud)return true;
        WindowBounds rect;
        return selectionHandle!=IntPtr.Zero&&GetWindowRect(selectionHandle,out rect)&&
            point.X>=rect.Left&&point.X<rect.Right&&point.Y>=rect.Top&&point.Y<rect.Bottom;
    }
    // Receive the original button coordinates even when both events fall between two UI ticks.
    delegate IntPtr MouseCallback(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SetWindowsHookEx(int id,MouseCallback callback,IntPtr module,uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    IntPtr mouseHook;
    MouseCallback mouseCallback;
    int mouseGeneration,missedTicks;
    Pixel missedPoint;
    readonly DispatcherTimer selectionTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(24)};
    IntPtr MouseEvent(int code,IntPtr message,IntPtr data){
        if(code>=0){
            int kind=message.ToInt32();
            if(kind>=0x201&&kind<=0x205&&kind!=0x203){
                int primary=Forms.SystemInformation.MouseButtonsSwapped?0x204:0x201;
                if(kind==primary||kind==primary+1){
                    var point=new Pixel(Marshal.ReadInt32(data),Marshal.ReadInt32(data,4));
                    int generation=mouseGeneration;
                    // MSLLHOOKSTRUCT.time is the OS event tick, not the later UI dispatch time.
                    var stamp=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-unchecked((uint)(Environment.TickCount-Marshal.ReadInt32(data,16)));
                    // The prompt can move above the selection or grow before the queued event runs.
                    // Classify presses against its screen rectangle at input time, never trigger a click here.
                    bool inside=kind==primary&&InsideSelection(point);
                    w.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
                        if(generation==mouseGeneration&&selectionTimer.IsEnabled)
                            HandlePointer(kind==primary,point,inside,stamp);
                    }));
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero,code,message,data);
    }
    Forms.ToolStripMenuItem selectionMenu;
    bool allowPdfCopy,allowAppCopy,confirmSelection,mouseHeld,secondClick,copyPending;
    Pixel press,previousClick;
    IntPtr pressedWindow,pressedSurface,previousWindow,selectionOrigin;
    int lastClick,selectionVersion;
    Window selectionWindow;
    IntPtr selectionHandle;
    int missingFocusTicks;
#if TESTING
    CancellationTokenSource selectionJob {get{return temporary==null?null:temporary.Job;}}
#endif
    Task<string> selectionRead,slowSelectionRead;
    static readonly int ownPid=Process.GetCurrentProcess().Id;
    static int Pid(IntPtr handle){uint pid;GetWindowThreadProcessId(handle,out pid);return (int)pid;}
    static string AppName(int pid){
        if(pid<=0)return "";
        try{using(var p=Process.GetProcessById(pid))return p.ProcessName.ToLowerInvariant();}
        catch(ArgumentException){return "";}catch(InvalidOperationException){return "";}catch(System.ComponentModel.Win32Exception){return "";}
    }
    static bool Browser(string name){return new[]{"msedge","chrome","firefox","brave","opera","vivaldi","arc","msedgewebview2"}.Contains(name);}
    static bool Reader(string name){return new[]{"wps","wpspdf","acrord32","acrobat","sumatrapdf","foxitpdfreader","foxitreader"}.Contains(name);}
    static bool SameDocumentApp(int pid,int other){
        if(pid==other)return true;
        if(other<=0)return false;
        var name=AppName(pid);
        if(!Reader(name)&&!Browser(name))return false;
        var child=AppName(other);
        return name==child||((name=="wps"||name=="wpspdf")&&(child=="wps"||child=="wpspdf"));
    }
    static readonly string[] browserChoices={"智能协同（推荐）","仅浏览器扩展","仅桌面端"};
    int browserSelection;
    static int BrowserChoice(Preferences p){
        return p.BrowserSelection>=0&&p.BrowserSelection<browserChoices.Length?p.BrowserSelection.Value:p.IncludeBrowsers?0:1;
    }
    // Both decisions run on the UI dispatcher. Ownership is for one release,
    // not a browser-wide lease: a new press, window or tab can't inherit it.
    sealed class GestureOwner {
        internal IntPtr Window;internal long Stamp;internal bool Web,Desktop;
        internal bool Claim(IntPtr front,long stamp,bool editing,int mode){
            if(!editing&&mode==2)return false;
            if(front!=Window||stamp>Stamp+120)return true;
            if(stamp<Stamp-120||Desktop||Web)return false;
            Web=true;return true;
        }
    }
    GestureOwner gesture;
    bool ClaimWebGesture(long released,bool editing){
        if(!editing&&browserSelection==2)return false;
        if(!selectionTimer.IsEnabled||browserSelection==1)return true;
        var front=selectionForeground();
        // A polling fallback can see the release after the extension does.
        if(gesture==null&&pressedWindow==front&&front!=IntPtr.Zero){
            gesture=new GestureOwner{Window=front,Stamp=released};
        }
        return gesture==null||gesture.Claim(front,released,editing,browserSelection);
    }
    bool SelectionApp(string name){
        if(Browser(name))return browserSelection!=1;
        return !new[]{"explorer","yichuang","windowsterminal","conhost","cmd","powershell","pwsh","mintty","wezterm-gui","putty"}.Contains(name);
    }
    bool CanOfferCopy(string name){return Reader(name)?allowPdfCopy:allowAppCopy;}
    // Keep gesture recognition independent of foreground access for isolated UI tests.
    Func<IntPtr> selectionForeground=GetForegroundWindow;
#if TESTING
    Func<int,Pixel,Pixel,string> selectionProvider;
#endif
    static bool LeftDown(){return GetAsyncKeyState(Forms.SystemInformation.MouseButtonsSwapped?2:1)<0;}
    void HandlePointer(bool down,Pixel pt,bool inside,long stamp=0){
        var hit=inside?IntPtr.Zero:WindowFromPoint(pt);
        HandleSelectionButton(down,pt,hit==IntPtr.Zero?IntPtr.Zero:GetAncestor(hit,2),inside,hit,stamp);
    }
    // WPS Office hosts a wpspdf child under a wps top-level window. A floating
    // selection toolbar may be in the PDF process, not the host process.
    [DllImport("user32.dll")] static extern IntPtr ChildWindowFromPointEx(IntPtr parent,Pixel pt,uint flags);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window,ref Pixel pt);
    static IntPtr PdfSurfaceAt(IntPtr root,Pixel start){
        // WindowFromPoint can return only the WPS host. Descend through visible,
        // enabled, non-transparent children of that exact document, not the desktop.
        var current=root;
        for(int i=0;i<12;i++){
            var client=start;if(!ScreenToClient(current,ref client))break;
            var next=ChildWindowFromPointEx(current,client,7);
            if(next==IntPtr.Zero||next==current)break;
            current=next;
        }
        return WpsPdfSurface(root,current)?current:IntPtr.Zero;
    }
    static bool WpsPdfSurface(IntPtr root,IntPtr surface){
        if(surface==IntPtr.Zero||GetAncestor(surface,2)!=root)return false;
        try{
            int host=Pid(root),child=Pid(surface);
            WindowBounds bounds;
            return GetWindowRect(surface,out bounds)&&bounds.Right-bounds.Left>=160&&bounds.Bottom-bounds.Top>=100&&
                AppName(child)=="wpspdf"&&(child==host||AppName(host)=="wps");
        }catch(ArgumentException){return false;}catch(System.ComponentModel.Win32Exception){return false;}
    }
    static bool PdfToolbar(IntPtr origin,IntPtr surface,IntPtr front){
        return front!=IntPtr.Zero&&surface!=IntPtr.Zero&&Pid(front)==Pid(surface)&&
            GetAncestor(front,3)==origin&&WpsPdfSurface(origin,surface);
    }
    static bool PdfReleaseAllowed(IntPtr origin,IntPtr surface,IntPtr released,IntPtr front,Pixel start,Pixel end){
        // A different top-level window is never a new selection source. Only
        // tolerate a PDF toolbar above the original document's bounds.
        if((front!=origin&&!PdfToolbar(origin,surface,front))||!GetWindowRectContains(origin,end))return false;
        if(!WpsPdfSurface(origin,surface)){
            try{if(AppName(Pid(origin))!="wps")return false;}
            catch(ArgumentException){return false;}catch(System.ComponentModel.Win32Exception){return false;}
            surface=PdfSurfaceAt(origin,start);
        }
        return surface!=IntPtr.Zero&&(released==IntPtr.Zero||Pid(released)==Pid(surface));
    }
    static bool GetWindowRectContains(IntPtr window,Pixel pt){
        WindowBounds r;return GetWindowRect(window,out r)&&pt.X>=r.Left&&pt.X<r.Right&&pt.Y>=r.Top&&pt.Y<r.Bottom;
    }
    void ConfigureSelection(bool enabled,bool compatibility){
        CancelSelection();gesture=null;allowPdfCopy=compatibility;previousWindow=pressedWindow=IntPtr.Zero;
        ++mouseGeneration;missedTicks=0;
        if(!enabled&&mouseHook!=IntPtr.Zero){UnhookWindowsHookEx(mouseHook);mouseHook=IntPtr.Zero;}
        if(enabled&&mouseHook==IntPtr.Zero&&selectionMenu!=null){
            mouseCallback=MouseEvent;
            mouseHook=SetWindowsHookEx(14,mouseCallback,GetModuleHandle(null),0);
            SelectionTrace("events="+(mouseHook!=IntPtr.Zero));
        }
        selectionTimer.Interval=TimeSpan.FromMilliseconds(mouseHook==IntPtr.Zero?16:40);
        mouseHeld=enabled&&LeftDown();selectionTimer.IsEnabled=enabled;
        if(selectionMenu!=null)selectionMenu.Checked=enabled;
    }
    void CancelSelection(){
        if(selectionWindow!=null)SelectionTrace("cancel front="+selectionForeground());
        selectionVersion++;selectionOrigin=selectionHandle=IntPtr.Zero;missingFocusTicks=0;
        var pop=selectionWindow;selectionWindow=null;if(pop!=null)pop.Close();
    }
    static bool Dragged(Pixel a,Pixel b){var size=Forms.SystemInformation.DragSize;return Math.Abs(a.X-b.X)>=size.Width||Math.Abs(a.Y-b.Y)>=size.Height;}
    void SelectionTick(object sender,EventArgs args){

        if(askingCloud)return;
        if(selectionOrigin!=IntPtr.Zero&&!PinMenuOpen){
            var front=selectionForeground();
            // Windows can briefly report no foreground window during a click-to-activate transition.
            missingFocusTicks=front==IntPtr.Zero?missingFocusTicks+1:0;
            if(GetAsyncKeyState(27)<0||missingFocusTicks>=3||
                (front!=IntPtr.Zero&&front!=selectionOrigin&&front!=selectionHandle))CancelSelection();
        }
        bool down=LeftDown();
        if(down==mouseHeld){missedTicks=0;return;}
        var pos=Forms.Cursor.Position;
        // Recover a silently dropped hook after giving queued events a tick to arrive.
        if(mouseHook!=IntPtr.Zero){
            if(missedTicks++==0){missedPoint=pos;return;}
            pos=missedPoint;
            UnhookWindowsHookEx(mouseHook);++mouseGeneration;
            mouseHook=SetWindowsHookEx(14,mouseCallback,GetModuleHandle(null),0);
            if(mouseHook==IntPtr.Zero)selectionTimer.Interval=TimeSpan.FromMilliseconds(16);
        }
        HandlePointer(down,pos,down&&InsideSelection(pos));
    }
    void HandleSelectionButton(bool down,Pixel pos,IntPtr root,bool inside=false,IntPtr surface=default(IntPtr),long stamp=0){
#if TESTING
        if(selectionProbe&&!SampleForeground()&&(selectionHandle==IntPtr.Zero||selectionForeground()!=selectionHandle))return;
#endif
        SelectionTrace((down?"down ":"up ")+root+" front="+selectionForeground()+" modifiers="+Keyboard.Modifiers);
        mouseHeld=down;missedTicks=0;
        if(down&&root!=IntPtr.Zero&&Pid(root)!=ownPid){
            draftInteraction++;
        }
        if(askingCloud){pressedWindow=IntPtr.Zero;return;}
        if(down){
            pressedWindow=IntPtr.Zero;gesture=null;
            if(inside||(selectionHandle!=IntPtr.Zero&&root==selectionHandle)){SelectionTrace("popup press");return;}
            CancelSelection();
            if(root==IntPtr.Zero||Pid(root)==ownPid||selecting||Keyboard.Modifiers!=ModifierKeys.None)return;
            press=pos;pressedWindow=root;pressedSurface=surface;
            var size=Forms.SystemInformation.DoubleClickSize;
            secondClick=previousWindow==root&&unchecked((uint)(Environment.TickCount-lastClick))<=Forms.SystemInformation.DoubleClickTime&&
                Math.Abs(pos.X-previousClick.X)<=size.Width/2&&Math.Abs(pos.Y-previousClick.Y)<=size.Height/2;
            previousWindow=IntPtr.Zero;
        }else if(pressedWindow!=IntPtr.Zero){
            var source=pressedWindow;pressedWindow=IntPtr.Zero;
            var front=selectionForeground();
            if(front!=IntPtr.Zero&&front!=source&&Pid(front)!=Pid(source)&&!PdfToolbar(source,pressedSurface,front))return;
            // A reader's selection toolbar can already cover the release point.
            if(root!=source&&(root==IntPtr.Zero||Pid(root)!=Pid(source))&&
                !PdfReleaseAllowed(source,pressedSurface,root,front,press,pos))return;
            root=source;
            if(!Dragged(press,pos)&&!secondClick){previousClick=pos;lastClick=Environment.TickCount;previousWindow=root;return;}
            if(gesture==null)gesture=new GestureOwner{Window=root,Stamp=stamp==0?DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():stamp};
            ReadGesture(root,press,pos,selectionVersion,pressedSurface);
        }
    }
    // Accept embedded WebView providers only when their native window belongs to this host.
    static bool InSelectionApp(AutomationElement element,int pid){
        if(element==null||element.Current.IsPassword)return false;
        if(SameDocumentApp(pid,element.Current.ProcessId))return true;
        var node=element;
        for(int i=0;i<16&&node!=null;i++,node=TreeWalker.RawViewWalker.GetParent(node)){
            if(node.Current.IsPassword)return false;
            var handle=new IntPtr(node.Current.NativeWindowHandle);
            if(handle!=IntPtr.Zero){
                var front=GetForegroundWindow();
                return GetAncestor(handle,2)==front&&Pid(front)==pid;
            }
        }
        return false;
    }
    // null rejects the gesture. Empty means a text surface without a readable selection.
    static string AccessibleSelection(int pid,Pixel start,Pixel end,bool inputEnabled=false){
        var focus=AutomationElement.FocusedElement;
        if(!InSelectionApp(focus,pid))return null;
        var hit=AutomationElement.FromPoint(new Point(start.X,start.Y));
        if(!InSelectionApp(hit,pid))return null;
        string app=AppName(pid);
        if(ReservedEdit(focus,app,inputEnabled)||ReservedEdit(hit,app,inputEnabled))return null;
        return ReadRanges(focus,hit,start,end,Reader(app));
    }
    static bool ReservedEdit(AutomationElement element,string app,bool inputEnabled){
        var c=element.Current;
        if(c.ControlType!=ControlType.Edit&&c.ControlType!=ControlType.Document)return false;
        if(c.ControlType==ControlType.Edit&&(Browser(app)||privateField.IsMatch(c.AutomationId+" "+c.Name+" "+c.HelpText)))return true;
        if(!inputEnabled&&!Browser(app))return false;
        object value;
        if(element.TryGetCurrentPattern(ValuePattern.Pattern,out value))return !((ValuePattern)value).Current.IsReadOnly;
        return element.TryGetCurrentPattern(TextPattern.Pattern,out value)&&false.Equals(((TextPattern)value).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute));
    }
    static string ReadRanges(AutomationElement focus,AutomationElement hit,Pixel start,Pixel end,bool reader=false){
        if(focus.Current.IsPassword||hit.Current.IsPassword)return null;
        var type=hit.Current.ControlType;
        if(type==ControlType.Button||type==ControlType.MenuItem||type==ControlType.ScrollBar||type==ControlType.TitleBar||type==ControlType.TabItem)return null;
        bool textSurface=type==ControlType.Text||type==ControlType.Document||type==ControlType.Hyperlink||type==ControlType.Edit;
        // A browser may expose a text leaf at the pointer and TextPattern only on an enclosing document.
        var node=hit;
        for(int i=0;i<16&&node!=null;i++){
            if(node.Current.IsPassword)return null;
            var kind=node.Current.ControlType;
            if(kind==ControlType.Window||kind==ControlType.ToolBar||kind==ControlType.TitleBar)break;
            if(node.Current.ClassName=="TermControl")return null;
            if(kind==ControlType.Document||kind==ControlType.Edit)textSurface=true;
            string result=SelectedRange(node,start,end);
            if(result!=null)return result;
            // An embedded document may only publish the range on its outer document.
            if(kind==ControlType.Edit)break;
            node=TreeWalker.RawViewWalker.GetParent(node);
        }
        if(focus.Current.ControlType==ControlType.Document)textSurface=true;
        if((textSurface||reader)&&!Automation.Compare(focus,hit)){
            string result=SelectedRange(focus,start,end);
            if(result!=null)return result;
        }
        return reader||textSurface?"":null;
    }
    static string SelectedRange(AutomationElement item,Pixel start,Pixel end){
        object pattern;
        if(!item.TryGetCurrentPattern(TextPattern.Pattern,out pattern))return null;
        System.Windows.Automation.Text.TextPatternRange[] ranges;
        try{ranges=((TextPattern)pattern).GetSelection();}catch(NotSupportedException){return null;}
        if(ranges==null||ranges.Length==0)return null;
        var text=ranges[0].GetText(16001);
        if(string.IsNullOrWhiteSpace(text))return null;
        Rect[] rects;try{rects=ranges[0].GetBoundingRectangles();}catch(NotSupportedException){rects=new Rect[0];}
        if(rects.Length>0&&!rects.Any(r=>{r.Inflate(12,12);return r.Contains(start.X,start.Y)||r.Contains(end.X,end.Y);}))return null;
        return text;
    }
    bool CurrentGesture(IntPtr origin,int version){
        return selectionTimer.IsEnabled&&version==selectionVersion&&origin==selectionForeground()&&!LeftDown()&&!selecting&&Keyboard.Modifiers==ModifierKeys.None;
    }
    async void ReadGesture(IntPtr origin,Pixel start,Pixel end,int version,IntPtr surface){
        try{
            SelectionTrace("gesture");
            await Task.Delay(65);
            for(int wait=0;wait<3&&version==selectionVersion&&selectionForeground()!=origin;wait++){
                var front=selectionForeground();if(front!=IntPtr.Zero&&Pid(front)!=Pid(origin)&&!PdfToolbar(origin,surface,front))return;
                await Task.Delay(40);
            }
            if(!CurrentGesture(origin,version))return;
            int pid=Pid(origin);string name=AppName(pid);
            SelectionTrace("app="+name);
#if TESTING
            if(selectionProbe&&!SampleForeground())return;
#endif
            if(pid==ownPid||!SelectionApp(name))return;
            if(gesture!=null&&gesture.Web)return;
            if(Browser(name)){
                // Allow a cold service worker to claim before UIA reads anything.
                await Task.Delay(120);
                if(!CurrentGesture(origin,version)||gesture!=null&&gesture.Web)return;
            }
            selectionOrigin=origin;
            bool pdf=(name=="wps"||name=="wpspdf")&&
                (WpsPdfSurface(origin,surface)||PdfSurfaceAt(origin,start)!=IntPtr.Zero);
            await ReadDocumentGesture(origin,pid,name,start,end,version,pdf);
        }catch(Exception ex){SelectionTrace(ex.GetType().Name);if(version==selectionVersion)Error(ex);}
        finally{if(version==selectionVersion&&selectionWindow==null)selectionOrigin=IntPtr.Zero;}
    }
    async Task ReadDocumentGesture(IntPtr origin,int pid,string name,Pixel start,Pixel end,int version,bool pdf){
        // With explicit confirmation, do not wait for a WPS Qt text provider
        // just to display the button. Validate the focused selection on click.
        bool deferred=pdf&&allowPdfCopy&&confirmSelection;
        string raw=deferred?"":await ReadGestureText(origin,pid,start,end,version);
        // A viewer can publish its selection several frames after mouse-up.
        for(int retry=0;!deferred&&retry<2&&string.IsNullOrWhiteSpace(raw);retry++){
            if(!CurrentGesture(origin,version)||gesture!=null&&gesture.Web)return;
            if(selectionRead!=null&&!selectionRead.IsCompleted)break;
            await Task.Delay(retry==0?75:140);
            if(!CurrentGesture(origin,version))return;
            raw=await ReadGestureText(origin,pid,start,end,version);
        }
        if(!CurrentGesture(origin,version))return;
        if(raw==null&&pdf&&allowPdfCopy)raw=""; // Offer only, never treat a denied read as permission to copy.
        if(raw==null||raw.Length>16000)return;
        if(raw.Length==0&&!CanOfferCopy(name)&&!Reader(name))return;
        if(gesture!=null){
            if(gesture.Web)return;
            // A late extension handshake must not start a second translation.
            gesture.Desktop=true;
        }
        if(raw.Length==0){
            bool copy=CanOfferCopy(name);
            await ShowSelection("",end,origin,async ()=>{
                for(int i=0;i<25&&copyPending;i++)await Task.Delay(20);
                if(!CurrentGesture(origin,version)||Pid(origin)!=pid)return null;
                // Recheck the focused control after the user has clicked the prompt.
                var current=await ReadGestureText(origin,pid,start,end,version);
                if(pdf&&current==null&&CurrentGesture(origin,version)){
                    await Task.Delay(90);
                    if(!CurrentGesture(origin,version))return null;
                    current=await ReadGestureText(origin,pid,start,end,version);
                }
                if(!CurrentGesture(origin,version))return null;
                if(current==null)throw new SelectionCopyException("无法确认原选区，已停止复制。请重新划词。");
                if(current.Length==0&&(!copy||!CanOfferCopy(name)))throw new SelectionCopyException("未读到选区。可开启 PDF 兼容模式或截图翻译。");
                if(current.Length==0)current=await CopyDocumentSelection(origin,pid,version);
                if(current!=null&&current.Length>16000)throw new SelectionCopyException("选区超过 16000 个字符，请分段翻译。");
                return CurrentGesture(origin,version)?SelectionText(current,name):null;
            },retryOnly:!copy,keepProgress:pdf,gestureStart:start);
        }else{
            raw=SelectionText(raw,name);
            if(!string.IsNullOrWhiteSpace(raw))await ShowSelection(raw,end,origin);
        }
    }
    static string SelectionText(string text,string name){
        if(string.IsNullOrWhiteSpace(text)||text.Length>16000)return null;
        if(Reader(name))text=Vision.JoinLines(text.Replace("\u00ad", ""));
        return text.Trim();
    }
    async Task<string> ReadGestureText(IntPtr origin,int pid,Pixel start,Pixel end,int version){
        bool inputEnabled=Checked("InputAuto")&&!inputDisabled.Contains(AppName(pid))&&inputMode!=InputMode.Manual;
        // Limit outstanding UI Automation calls if the other application is unresponsive.
        if(selectionRead!=null&&!selectionRead.IsCompleted){
            var previous=selectionRead;
            await Task.WhenAny(previous,Task.Delay(350));
            if(!CurrentGesture(origin,version))return null;
            if(!previous.IsCompleted){
                // One stuck provider must not disable subsequent gestures. Bound blocked calls to two.
                if(slowSelectionRead!=null&&!slowSelectionRead.IsCompleted){
                    if(isolatedRead!=null&&!isolatedRead.IsCompleted)return null;
                    isolatedRead=Task.Run(()=>IsolatedRange(origin,pid,start,end,inputEnabled));
                    return await isolatedRead;
                }
                slowSelectionRead=previous;
            }
        }
        var read=selectionRead=Task.Run(()=>{
            try{
#if TESTING
                if(selectionProvider!=null)return selectionProvider(pid,start,end);
#endif
                return AccessibleSelection(pid,start,end,inputEnabled);
            }catch(Exception error){SelectionTrace(error.GetType().Name);return null;}
        });
        if(await Task.WhenAny(read,Task.Delay(1200))!=read){SelectionTrace("timeout");return null;}
        if(selectionRead==read)selectionRead=null;
        return await read;
    }
    // UIA calls can block indefinitely inside a viewer. When both bounded slots are
    // occupied, isolate the next read so a stalled provider can be stopped safely.
    Task<string> isolatedRead;
    static string IsolatedRange(IntPtr origin,int pid,Pixel start,Pixel end,bool inputEnabled){
        try{
            var info=new ProcessStartInfo(typeof(Desktop).Assembly.Location,"--selection-range"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true};
            using(var worker=Process.Start(info)){
                using(var writer=new System.IO.BinaryWriter(worker.StandardInput.BaseStream)){
                    writer.Write(origin.ToInt64());writer.Write(pid);writer.Write(start.X);writer.Write(start.Y);writer.Write(end.X);writer.Write(end.Y);writer.Write(inputEnabled);
                }
                var response=worker.StandardOutput.ReadToEndAsync();
                if(!worker.WaitForExit(1800)){worker.Kill();return null;}
                string encoded=response.GetAwaiter().GetResult();
                return encoded.StartsWith("+")?System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encoded.Substring(1))):null;
            }
        }catch(Exception){return null;}
    }
    internal static void RangeWorker(){
        try{
            using(var input=new System.IO.BinaryReader(Console.OpenStandardInput())){
                var origin=new IntPtr(input.ReadInt64());int pid=input.ReadInt32();
                var start=new Pixel(input.ReadInt32(),input.ReadInt32());var end=new Pixel(input.ReadInt32(),input.ReadInt32());
                if(origin==IntPtr.Zero||GetForegroundWindow()!=origin||Pid(origin)!=pid)return;
                string text=AccessibleSelection(pid,start,end,input.ReadBoolean());
                if(text!=null&&GetForegroundWindow()==origin)Console.Write("+"+Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text)));
            }
        }catch(Exception){}
    }
    static async Task<T> ClipboardRetry<T>(Func<T> operation){
        for(int i=0;;i++){
            try{return operation();}
            catch(ExternalException ex){if(ex.ErrorCode!=unchecked((int)0x800401D0)||i>=6)throw;}
            await Task.Delay(15+10*i);
        }
    }
    static bool BitmapFormat(string format){
        // WPF publishes these aliases when an image is restored after a previous selection.
        return format==DataFormats.Bitmap||format==DataFormats.Dib||format=="PNG"||format=="Format17"||
            format==typeof(System.Drawing.Bitmap).FullName||format==typeof(System.Windows.Media.Imaging.BitmapSource).FullName;
    }
    sealed class SelectionCopyException:Exception {
        internal readonly string Kind;
        // Only populated by the unsupported-format preflight. Busy, stale,
        // ownership or restore errors must never be turned into permission.
        internal uint? UnsupportedSequence;
        public SelectionCopyException(string message,string kind=null):base(message){Kind=kind;}
    }
    Task<string> CopyDocumentSelection(IntPtr origin,int pid,int version){
#if TESTING
        if(testDocumentCopy!=null)return testDocumentCopy();
#endif
        return CopyText(pid,()=>CurrentGesture(origin,version)&&GetForegroundWindow()==origin&&Pid(origin)==pid,()=>Forms.SendKeys.SendWait("^c"));
    }
    async Task<string> CopyText(int pid,Func<bool> valid,Action copy,ClipboardBackup prepared=null,Action<string> report=null){
        if(copyPending)throw new SelectionCopyException("正在读取上一条选区，请稍后重试。");
        copyPending=true;
        try{
            var backup=prepared??await ClipboardBackup.Prepare();
            if(!valid()){if(report!=null)report("复制前选区或焦点已变化");return null;}
            if(!backup.Current()){if(report!=null)report("复制前剪贴板序号已变化");throw new SelectionCopyException("剪贴板已更新，请重试。","内容变化");}
            SelectionTrace("copy");copy();
            return await ReadCopiedText(backup.Sequence,pid,backup.Restore,prepared!=null?valid:null,report);
        }finally{copyPending=false;}
    }
    // An owner may first publish a non-text format and then Unicode text.
    // Only follow that transition briefly, under the exact same HWND and PID.
    // After text is observed, a new sequence is always a separate copy.
    sealed class DraftPublication {
        readonly uint before;
        internal uint Sequence;
        internal IntPtr Owner;
        internal string Failure="未检测到复制";
        internal bool Disowned;
        int stable;
        uint firstSeen;
        internal DraftPublication(uint previous){Sequence=before=previous;}
        bool Reject(string reason){Disowned=true;Failure=reason;return true;}
        internal bool Poll(uint seq,IntPtr owner,int ownerPid,int pid,bool text,uint now){
            if(Owner!=IntPtr.Zero){
                if(owner!=Owner||ownerPid!=pid)return Reject("剪贴板所有者已变化");
                if(seq!=Sequence&&(stable>0||!text||unchecked(now-firstSeen)>120||seq==before))return Reject("剪贴板序号已变化");
            }
            if(seq==before)return false;
            if(owner==IntPtr.Zero||ownerPid<=0){Failure="未确认剪贴板所有者";return false;}
            if(ownerPid!=pid)return Reject("剪贴板所有者已变化");
            if(Owner==IntPtr.Zero)firstSeen=now;
            Owner=owner;Sequence=seq;
            if(!text){
                if(stable>0)return Reject("纯文本格式已变化");
                Failure="没有纯文本格式";return false;
            }
            Failure="纯文本尚未稳定";
            if(++stable<3)return false;
            Failure=null;return true;
        }
    }
    static async Task<string> ReadCopiedText(uint before,int pid,Action restore,Func<bool> draftValid=null,Action<string> report=null){
        uint changed=before;string reason=null;IntPtr draftOwner=IntPtr.Zero;
        bool nullOwner=false;
        if(draftValid!=null){
            var publication=new DraftPublication(before);
            for(int i=0;i<80;i++){
                await Task.Delay(20);
                uint seq=GetClipboardSequenceNumber();
                if(seq==before&&publication.Sequence==before)continue;
                var owner=GetClipboardOwner();
                bool text=ClipboardFormatAvailable(13);
                if(seq!=GetClipboardSequenceNumber())continue;
                if(publication.Poll(seq,owner,owner==IntPtr.Zero?0:Pid(owner),pid,text,(uint)Environment.TickCount))break;
            }
            changed=publication.Sequence;reason=publication.Failure;draftOwner=publication.Owner;
            if(changed==before||publication.Disowned){if(report!=null)report(reason);return null;}
        }else{
            for(int i=0;i<65;i++){
                await Task.Delay(20);
                uint seq=GetClipboardSequenceNumber();
                if(seq==before)continue;
                var owner=GetClipboardOwner();
                if(owner!=IntPtr.Zero&&!SameDocumentApp(pid,Pid(owner)))return null;
                bool stable=seq==changed;changed=seq;nullOwner=owner==IntPtr.Zero;
                if(stable&&ClipboardFormatAvailable(13))break;
            }
        }
        SelectionTrace("changed="+(changed!=before)+" owner="+Pid(GetClipboardOwner()));
        if(changed==before)return null;string result=null;
        Func<bool> current=()=>{
            if(GetClipboardSequenceNumber()!=changed){reason="剪贴板序号已变化";return false;}
            var owner=GetClipboardOwner();
            if(draftValid!=null){
                if(owner!=draftOwner||!SameDocumentApp(pid,Pid(owner))){reason="剪贴板所有者已变化";return false;}
            }else if(owner==IntPtr.Zero){
                if(!nullOwner){reason="剪贴板所有者已变化";return false;}
            }else if(!SameDocumentApp(pid,Pid(owner))){reason="剪贴板所有者已变化";return false;}
            return true;
        };
        try{
            if(reason==null)result=await ClipboardRetry(()=>{
                if(!current())return null;
                if(draftValid!=null){
                    if(!draftValid()){reason="选区或焦点已变化";return null;}
                    if(!ClipboardFormatAvailable(13)||ClipboardFormatAvailable(15)||ClipboardFormatAvailable(2)||ClipboardFormatAvailable(8)){
                        reason="没有可用纯文本或含附件";return null;
                    }
                    if(!current())return null;
                }
                var value=Clipboard.GetText();
                if(draftValid!=null)return current()?value:null;
                uint after=GetClipboardSequenceNumber();
                var afterOwner=GetClipboardOwner();
                if(afterOwner!=IntPtr.Zero&&!SameDocumentApp(pid,Pid(afterOwner))){reason="剪贴板所有者已变化";return null;}
                changed=after;nullOwner=afterOwner==IntPtr.Zero;
                return value;
            });
        }catch(Exception ex){reason="剪贴板读取失败";SelectionTrace("clipboard read "+ex.GetType().Name);}
        try{
            bool restored=await ClipboardRetry(()=>{
                if(!current())return false;
                restore();return true;
            });
            if(!restored&&draftValid!=null)result=null;
        }catch(ExternalException){if(draftValid!=null)throw new SelectionCopyException("剪贴板被占用，未能还原。","恢复失败");SelectionTrace("clipboard restore busy");}
        catch(Exception){if(draftValid!=null)throw new SelectionCopyException("剪贴板未能还原，请检查原内容。","恢复失败");throw;}
        if(reason!=null&&report!=null)report(reason);
        return result;
    }
    [DllImport("user32.dll",EntryPoint="IsClipboardFormatAvailable")] static extern bool ClipboardFormatAvailable(uint format);
    async Task ShowSelection(string raw,Pixel pt,IntPtr origin,Func<Task<string>> readAfterClick=null,bool quick=false,string existing=null,PinMode mode=PinMode.None,System.Drawing.Rectangle? shotArea=null,HistoryEntry saved=null,HistoryVersion version=null,bool retryOnly=false,bool keepProgress=false,Pixel gestureStart=default(Pixel),bool review=false,ShotData shot=null,bool fromClipboard=false){
        HideInputOrb();
        if(popup!=null)popup.Close();
        if(selectionWindow!=null)CancelSelection();
        selectionOrigin=origin;
        var lang=saved!=null?saved.Language:PopupLanguage(shotArea.HasValue,fromClipboard,existing!=null);
        bool prompt=!quick&&(confirmSelection||readAfterClick!=null);
        if(!review&&!prompt&&follow!=null&&existing==null){
            CancelSelection();
            await FillCard(follow,raw,lang,true,null,shotArea.HasValue,shot:shot);
            return;
        }
        var scale=PresentationSource.FromVisual(w).CompositionTarget.TransformFromDevice;
        var area=Forms.Screen.FromPoint(pt).WorkingArea;
        var pop=selectionWindow=new Window{Title="译窗 · 划词翻译",ShowActivated=false,ShowInTaskbar=false,Topmost=true,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,
            SizeToContent=SizeToContent.Height,FontFamily=w.FontFamily,FontSize=14};
        StyleWindow(pop);
#if TESTING
        if(mailProbe){pop.ShowInTaskbar=true;pop.Title="Yichuang Test Translation";}
#endif
        pop.SourceInitialized+=(o,a)=>selectionHandle=new WindowInteropHelper(pop).Handle;
        TranslationCard card=null;
        pop.SizeChanged+=(o,a)=>{
            if(card!=null&&card.Manual)return;
            pop.Left=Math.Max(area.Left*scale.M11,Math.Min(pt.X*scale.M11-30,area.Right*scale.M11-pop.ActualWidth));
#if TESTING
            if(mailProbe)pop.Left=Math.Min(pop.Left+145,area.Right*scale.M11-pop.ActualWidth);
#endif
            double below=pt.Y*scale.M22+(pop.Content is Button?13:24);
            double above=(shotArea.HasValue?shotArea.Value.Top:pt.Y)*scale.M22-16-pop.ActualHeight;
            if(shotArea.HasValue)pop.Left=Math.Max(area.Left*scale.M11,Math.Min(pt.X*scale.M11,area.Right*scale.M11-pop.ActualWidth));
            pop.Top=below+pop.ActualHeight<=area.Bottom*scale.M22?below:Math.Max(area.Top*scale.M22,above);
        };
        pop.Closed+=(o,a)=>{if(selectionWindow==pop){selectionWindow=null;CancelSelection();}};
        pop.PreviewKeyDown+=(o,a)=>{if(a.Key==Key.Escape&&selectionWindow==pop&&!PinMenuOpen)CancelSelection();};
        pop.Deactivated+=(o,a)=>{
            if(selectionWindow==pop&&pop.IsVisible&&!askingCloud&&!PinMenuOpen&&(quick||selectionOrigin==selectionHandle))CancelSelection();
        };
        if(prompt){
            var choice=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool copyNeeded=readAfterClick!=null;
            var confirm=new Button{Focusable=false,Content=copyNeeded&&!retryOnly?"复制翻译":"翻译",Style=(Style)w.Resources["SelectionPrompt"],
                ToolTip=retryOnly?"重新读取选区并翻译":copyNeeded?"复制选区并翻译，完成后尝试还原剪贴板":"确认翻译"};
            if(!Scene(SelectionScene).Local){
                confirm.Content=copyNeeded&&!retryOnly?"复制云译":"云端翻译";
                confirm.ToolTip="将选区发送至 "+Scene(SelectionScene).DisplayName+" · "+new Uri(Scene(SelectionScene).Endpoint).Authority;
            }
            AutomationProperties.SetName(confirm,copyNeeded&&!retryOnly?"复制选区并翻译":"确认翻译");
#if TESTING
            confirm.PreviewMouseLeftButtonDown+=(o,a)=>SelectionTrace("preview down");
            confirm.PreviewMouseLeftButtonUp+=(o,a)=>SelectionTrace("preview up");
#endif
            confirm.Click+=(o,a)=>{
                if(selectionWindow!=pop||!choice.TrySetResult(true))return;
                SelectionTrace("click");
                confirm.Content=copyNeeded?"取词中":"翻译";
                confirm.IsEnabled=false;
            };
            pop.Closed+=(o,a)=>choice.TrySetResult(false);
            // Keep focus in the source app through button down, button up and Ctrl+C.
            if(copyNeeded)pop.SourceInitialized+=(o,a)=>{
                var h=new WindowInteropHelper(pop).Handle;
                SetWindowLong(h,-20,GetWindowLong(h,-20)|0x08000000); // WS_EX_NOACTIVATE
                HwndSource.FromHwnd(h).AddHook((IntPtr window,int message,IntPtr wp,IntPtr lp,ref bool handled)=>{
                    if(message==0x21&&pop.Content==confirm){handled=true;return new IntPtr(3);}return IntPtr.Zero;
                });
            };
            bool compact=Checked("IconPrompt")&&!copyNeeded&&Scene(SelectionScene).Local;
            if(compact){confirm.Content=null;confirm.ToolTip="翻译";}
            pop.Width=Math.Min(compact?56:copyNeeded||!Scene(SelectionScene).Local?116:88,area.Width*scale.M11);
            pop.Content=confirm;
            pop.Show();Reveal(confirm,false);SelectionTrace("confirm="+new WindowInteropHelper(pop).Handle);
            if(!await choice.Task||selectionWindow!=pop)return;
            if(copyNeeded){
                // Keep the WPS progress indicator visible while the reader responds,
                // unless a reverse selection put it over the original text.
                if(!keepProgress||InsideSelection(gestureStart))pop.Hide();
                string failure="应用没有返回选中文字，请重新划词或框选截图。";
                try{
                    await Task.Delay(35);
                    if(selectionWindow!=pop)return;
                    raw=await readAfterClick();
                }catch(SelectionCopyException ex){failure=ex.Message;raw=null;}
                catch(ExternalException){failure="剪贴板正被占用，请稍后重试。";raw=null;}
                catch(Exception ex){SelectionTrace(ex.GetType().Name);raw=null;}
                if(selectionWindow!=pop)return;
                SetWindowLong(selectionHandle,-20,GetWindowLong(selectionHandle,-20)&~0x08000000);
                if(string.IsNullOrWhiteSpace(raw)||raw.Length>16000){
                    if(raw!=null&&raw.Length>16000)failure="选区超过 16000 个字符，请分段翻译。";
                    pop.Width=Math.Min(330,area.Width*scale.M11);
                    var row=new DockPanel{Margin=new Thickness(12,7,7,7)};
                    var shotButton=new Button{Content="截图翻译",Style=Btn("Quit").Style};
                    shotButton.Click+=(o,a)=>{CancelSelection();Capture(false);};
                    DockPanel.SetDock(shotButton,Dock.Right);row.Children.Add(shotButton);
                    var errText=new TextBlock{Text=failure,FontSize=13,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
                    errText.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
                    row.Children.Add(errText);
                    var errBox=new Border{CornerRadius=new CornerRadius(10),BorderThickness=new Thickness(1),Child=row};
                    errBox.SetResourceReference(Border.BackgroundProperty,"Paper");
                    errBox.SetResourceReference(Border.BorderBrushProperty,"InputEdge");
                    pop.Content=errBox;
                    if(!pop.IsVisible)pop.Show();return;
                }
            }
        }
        if(follow!=null&&existing==null){
            var destination=follow;
            CancelSelection();
            await FillCard(destination,raw,lang,true,null,shotArea.HasValue,shot:shot,review:review);
            return;
        }
        pop.Width=Math.Min(shot!=null?470:raw.Length>130?510:raw.Length<=32?372:426,area.Width*scale.M11);
        card=CreateCard(pop,Math.Min(290,area.Height*scale.M22*0.5));
        var work=FillCard(card,raw,lang,true,existing,shotArea.HasValue,saved,version,shot,review);
        if(card.Closed||selectionWindow!=pop){await work;return;}
        if(!pop.IsVisible)pop.Show();Reveal((FrameworkElement)pop.Content,false);
        if(mode!=PinMode.None)SetPin(card,mode);
        else if(quick)pop.Activate();
        SelectionTrace("popup");
        await work;
    }
}
}
