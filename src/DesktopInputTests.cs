#if TESTING
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using Com=System.Runtime.InteropServices.ComTypes;
namespace Yichuang {
public partial class Desktop {
    // Test only a disposable Edge app with matching random title AND fixture draft.
    public static void TestEditor(string marker){
        try{
            Task.Run(()=>{
                var fixture=System.Linq.Enumerable.First(System.Diagnostics.Process.GetProcessesByName("msedge"),x=>x.MainWindowTitle.Contains(marker));
                var h=fixture.MainWindowHandle;
                Func<bool> active=()=>{fixture.Refresh();return h!=IntPtr.Zero&&fixture.MainWindowHandle==h&&fixture.MainWindowTitle.Contains(marker);};
                Func<InputProvider> probe=()=>{
                    if(!active())throw new Exception("fixture inactive");
                    return RendererProvider(h,fixture.Id,"fixture",new InputPolicy{Enhanced=true});
                };
                var provider=probe();
                if(fixture.MainWindowTitle.Contains("blocked-"+marker)){
                    if(provider!=null)throw new Exception("protected, read-only or choice-only field resolved");
                    return;
                }
                if(fixture.MainWindowTitle.Contains("empty-"+marker)){
                    if(provider!=null&&EditorHasInk(provider))throw new Exception("empty field marked as text");
                    return;
                }
                if(provider==null)throw new Exception("editor not resolved");
                if(!EditorHasInk(provider)||provider.Field.Caret.IsEmpty)throw new Exception("missing ink or caret in focused editor");
                var before=provider.Capture();
                if(fixture.MainWindowTitle.Contains("popup-"+marker)){
                    if(before==null||before.Value!="ABC tomorrow "+marker||before.Text!="tomorrow"||before.Writable||before.CanDirect)throw new Exception("popup preview authority");
                    return;
                }
                if(before==null||before.Value!="ABC tomorrow "+marker||before.Text!="tomorrow"||!before.Writable)throw new Exception("fixture not writable or range mismatch");
                if(before.CanDirect!=(fixture.MainWindowTitle.Contains("plain-"+marker)))throw new Exception("direct replacement policy");
                before.Field.TestWindow=active;
                var next=probe();if(next==null||!before.Field.Same(next.Field))throw new Exception("unstable editor identity");
                var after=WriteRenderer(next,before,before.Replace("明天"),System.Threading.CancellationToken.None);
                if(after==null||after.Value!="ABC 明天 "+marker)throw new Exception("write not confirmed");
                after.Field.TestWindow=active;
                if(WriteRenderer(probe(),after,before.Value,System.Threading.CancellationToken.None)==null)throw new Exception("undo not confirmed");
            }).GetAwaiter().GetResult();
        }catch(Exception ex){System.IO.File.WriteAllText(marker+".txt",ex.ToString());Environment.ExitCode=1;}
    }
    void CheckOrbWindow(){
        Func<int,InputField> sample=dx=>new InputField{Painted=new PaintedTarget(),Caret=new Rect(80+dx,40,1,16)};
        inputAnchor=sample(0);inputMoved=true;orbActiveAt=1000;
        var win=AcquireInputOrb();win.Left=-5000;win.Top=-5000;win.Opacity=0;
        try{
            win.Show();var handle=new WindowInteropHelper(win).Handle;
            for(int i=0;i<32;i++){
                UpdateInputOrb(sample(i%4),1000+i*260,false);
                if(inputAnchor.Caret.X!=80||inputOrb!=win||win.Opacity!=(i<9?1:.48)||orbActiveAt!=1000)throw new Exception("orb idle jitter "+i);
            }
            if(inputTimer.Interval.TotalMilliseconds<=260)throw new Exception("orb idle polling");
            UpdateInputOrb(sample(12),9400,false);
            if(inputAnchor.Caret.X!=92||win.Opacity!=1||inputTimer.Interval.TotalMilliseconds!=260)throw new Exception("orb wake on typing");
            HideInputOrb();
            if(inputAnchor!=null||inputOrb!=null||win.IsVisible||win.ToolTip!=null)throw new Exception("orb stale anchor");
            inputAnchor=sample(20);
            if(AcquireInputOrb()!=win||new WindowInteropHelper(win).Handle!=handle)throw new Exception("orb window recreated");
        }finally{HideInputOrb();inputMoved=false;parkedOrb=null;win.Close();}
    }
    // Exercise real edit messages without focusing another app or touching the OS clipboard.
    static void CheckNativeEditor(bool rich){
        using(var edit=rich?(System.Windows.Forms.TextBoxBase)new System.Windows.Forms.RichTextBox():new System.Windows.Forms.TextBox()){
            edit.Multiline=true;edit.Text="ABC tomorrow DEF";edit.Select(4,8);
            var f=new InputField{Fixture=edit,NativeEdit=edit.Handle,RichEdit=rich,Process=ownPid,ProviderPid=ownPid,Id=new[]{234},App="fixture"};
            var probe=new InputProvider{Field=f};
            foreach(var draft in new[]{"","  \r\n   ","\u200b","你","word","   a"}){
                edit.Text=draft;
                if(EditorHasInk(probe)!=(draft=="你"||draft=="word"||draft=="   a"))throw new Exception("native orb "+rich+" / "+draft.Length);
            }
            edit.Text="ABC tomorrow DEF";edit.Select(4,8);
            var name=new System.Text.StringBuilder(160);GetClassName(f.NativeEdit,name,name.Capacity);
            if(!editorClass.IsMatch(name.ToString()))throw new Exception("edit class "+name);
            var snap=NativeSnapshot(f);var none=System.Threading.CancellationToken.None;
            if(snap==null||snap.Text!="tomorrow"||!snap.Writable||snap.Start!=4||snap.End!=12)throw new Exception("native range: "+rich);
            var change=EditChange.Make(snap,"明天",false);
            edit.Select(1,2);
            if(WriteNative(snap,change,none,()=>true)!=null||edit.Text!=snap.Value)throw new Exception("stale selection write");
            edit.Text="ABC today DEF";edit.Select(4,8);
            if(WriteNative(snap,change,none,()=>true)!=null||edit.Text!="ABC today DEF")throw new Exception("stale value write");
            edit.Text=snap.Value;edit.Select(4,8);
            if(WriteNative(snap,change,none,()=>false)!=null||edit.Text!=snap.Value)throw new Exception("guard rejected change");
            var result=WriteNative(snap,change,none,()=>true);
            if(result==null||edit.Text!="ABC 明天 DEF")throw new Exception("native replace "+rich+" / "+edit.Text);
            var undo=EditChange.Make(result,"明天",true);
            if(WriteNative(result,undo,none,()=>true)==null||edit.Text!=snap.Value)throw new Exception("native undo");
            edit.Select(3,0);snap=NativeSnapshot(f);change=EditChange.Make(snap,"Hello",false);
            int checks=0;
            if(WriteNative(snap,change,none,()=>++checks<2)!=null||edit.SelectionStart!=3||edit.SelectionLength!=0||edit.Text!=snap.Value)throw new Exception("restore selection after cancellation");
            if(WriteNative(snap,change,none,()=>true)==null||edit.Text!="Hello")throw new Exception("native full draft");
            edit.Text="ABC\r\ntomorrow DEF";edit.Select(edit.Text.IndexOf("tomorrow",StringComparison.Ordinal),8);
            snap=NativeSnapshot(f);
            if(snap==null||snap.Text!="tomorrow"||snap.CanDirect==rich)throw new Exception("multiline range: "+rich);
            change=EditChange.Make(snap,"明天\n下午",false);
            result=WriteNative(snap,change,none,()=>true);
            if(result==null||RichTextLines(edit.Text)!="ABC\n明天\n下午 DEF")throw new Exception("multiline replacement: "+rich);
            f.Document=true;f.App="notepad";edit.Text="你好";edit.Select(2,0);
            snap=NativeSnapshot(f);
            if(!snap.Writable||snap.CanDirect||!snap.ConfirmOnly)throw new Exception("Notepad preview");
            result=WriteNative(snap,EditChange.Make(snap,"Hello",false),none,()=>true);
            if(result==null||edit.Text!="Hello"||WriteNative(result,EditChange.Make(result,"Hello",true),none,()=>true)==null||edit.Text!="你好")throw new Exception("Notepad single line");
            edit.Text="ABC\r\ntomorrow DEF";edit.Select(0,0);
            if(NativeSnapshot(f).Writable)throw new Exception("Notepad whole document edit");
            edit.Select(edit.Text.IndexOf("tomorrow",StringComparison.Ordinal),8);snap=NativeSnapshot(f);
            result=WriteNative(snap,EditChange.Make(snap,"明天",false),none,()=>true);
            if(result==null||RichTextLines(edit.Text)!="ABC\n明天 DEF"||WriteNative(result,EditChange.Make(result,"明天",true),none,()=>true)==null||RichTextLines(edit.Text)!="ABC\ntomorrow DEF")throw new Exception("Notepad selected undo");
            edit.ReadOnly=true;if(NativeCurrent(f))throw new Exception("read-only native control");
        }
    }
    // Have WPF render a synthetic data object through OLE and read its native
    // HGLOBAL with the production reader. Never publish to the system clipboard.
    [System.Runtime.InteropServices.DllImport("ole32.dll")]
    static extern void ReleaseStgMedium(ref Com.STGMEDIUM item);
    static void CheckRenderedFormat(DataObject source,string format,byte[] expected){
        var req=new Com.FORMATETC{cfFormat=unchecked((short)ClipboardId(format)),dwAspect=Com.DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=Com.TYMED.TYMED_HGLOBAL};
        Com.STGMEDIUM item;((Com.IDataObject)source).GetData(ref req,out item);
        try{
            if(item.tymed!=Com.TYMED.TYMED_HGLOBAL)throw new Exception("unexpected native medium");
            var actual=CopyAllocation(format,item.unionmember,1024);
            if(actual.Length<expected.Length)throw new Exception("truncated native data");
            for(int i=0;i<expected.Length;i++)if(actual[i]!=expected[i])throw new Exception("native data mismatch: "+format);
        }finally{ReleaseStgMedium(ref item);}
    }
    async Task CheckDesktopInput(){
        if(!Checked("InputEnhanced")||!CurrentInputPolicy(false).Assist||new InputPolicy{Mode=InputMode.Manual,Enhanced=true}.Assist||new InputPolicy{Mode=InputMode.Standard,Enhanced=true}.Assist)throw new Exception("assist policy");
        if(SafeEditStyle(32)||SafeEditStyle(0x800)||SafeEditStyle(0x2000)||editorClass.IsMatch("Chrome_WidgetWin_1")||editorClass.IsMatch("Qt51514QWindowIcon"))throw new Exception("native safety");
        if(!SafeTextState(0x100004)||SafeTextState(0x100044)||SafeTextState(0x20100004)||SafeTextState(0x100000))throw new Exception("renderer privacy");
        if(!editorClass.IsMatch("RichEditD2DPT")||!editorClass.IsMatch("RichEditD2D")||editorClass.IsMatch("RichEditD2DPT-unknown"))throw new Exception("modern native editor filter");
        if(InputProvider.ExtraEditor(ControlType.ComboBox,false)||!InputProvider.ExtraEditor(ControlType.ComboBox,true)||
            !InputProvider.ExtraEditor(ControlType.Custom,true)||InputProvider.ExtraEditor(ControlType.List,true))throw new Exception("extra editor gates");
        CheckNativeEditor(false);CheckNativeEditor(true);CheckOrbWindow();CheckVisualDetector();await CheckPaintedDraft();
        var migrated=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Preferences>("{\"InputAuto\":false}");
        if(!migrated.FeishuComposer||new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Preferences>("{\"FeishuComposer\":false}").FeishuComposer)throw new Exception("Feishu settings migration");
        if(migrated.InputAuto||!migrated.InputEnhanced||migrated.InputDirect)throw new Exception("input upgrade");
        var old=new DataObject();old.SetText("sample");var saved=await SnapshotClipboard(old);
        if(saved==null||saved.GetText()!="sample")throw new Exception("clipboard preservation");
        // Registered clipboard IDs are signed in WPF. Exercise the actual PNG
        // registration as well as both signs of the incident's ID, without reading the clipboard.
        if(ClipboardId(-16064)!=49472u||ClipboardId(49472)!=49472u||ClipboardId(13)!=13||ClipboardId("PNG")<0xc000||ClipboardId("PNG")>65535)throw new Exception("Win32 clipboard ID");
        var image=new DataObject();image.SetImage(new System.Windows.Media.Imaging.WriteableBitmap(8,8,96,96,System.Windows.Media.PixelFormats.Pbgra32,null));
        var bytes=new byte[]{137,80,78,71,13,10,26,10};image.SetData("PNG",new System.IO.MemoryStream(bytes),false);
        var imageCopy=await SnapshotClipboard(image);CheckRenderedFormat(imageCopy,"PNG",bytes);bytes[0]=0;
        if(imageCopy.GetImage()==null||((System.IO.MemoryStream)imageCopy.GetData("PNG",false)).ToArray()[0]!=137)throw new Exception("bitmap + original PNG");
        try{CheckAllocation("PNG",99,98);throw new Exception("limit ignored");}catch(SelectionCopyException ex){if(!ex.Kind.Contains("PNG #")||!ex.Kind.Contains("99 B"))throw;}
        try{CheckAllocation("CanUploadToCloudClipboard",2,64);throw new Exception("incomplete metadata");}catch(SelectionCopyException){}
        var metadata=DraftPayload("hello");
        metadata.SetData("CanUploadToCloudClipboard",new System.IO.MemoryStream(new byte[]{0,0,0,0}),false);
        metadata.SetData("CanIncludeInClipboardHistory",new System.IO.MemoryStream(new byte[]{1,0,0,0}),false);
        metadata.SetData(DataFormats.Html,"<b>hello</b>",false);metadata.SetData(DataFormats.Rtf,@"{\rtf1 hello}",false);
        // Synthetic marker only; no system clipboard reads or writes.
        var marker=new byte[]{1,0,3,4,255,6,0,8,9,10,11,12,13,14,15,16};
        metadata.SetData(BrowserSourceMarker,new System.IO.MemoryStream((byte[])marker.Clone()),false);
        var custom=new byte[]{0,2,31,0,255,4,51,80,0,2,0,3,0,0,0,0};
        metadata.SetData(BrowserCustomMime,new System.IO.MemoryStream((byte[])custom.Clone()),false);
        var restored=await SnapshotClipboard(metadata);
        CheckRenderedFormat(restored,BrowserCustomMime,custom);CheckRenderedFormat(restored,BrowserCustomMime,custom);
        if(BinaryClipboardFormat(BrowserCustomMime+" extra")||!FormatLabel(BrowserCustomMime).Contains("浏览器自定义数据"))throw new Exception("custom MIME format match");
        CheckRenderedFormat(restored,BrowserSourceMarker,marker);
        if(FormatLabel(BrowserSourceMarker).Contains("RFH")||BinaryClipboardFormat(BrowserSourceMarker+" unknown"))throw new Exception("browser marker label or matching");
        try{CheckAllocation(BrowserSourceMarker,1025,4096);throw new Exception("browser marker size");}catch(SelectionCopyException){}
        var unsafeMarker=new DataObject();unsafeMarker.SetData(BrowserSourceMarker,"not a byte stream",false);
        try{await SnapshotClipboard(unsafeMarker);throw new Exception("invalid marker medium");}catch(SelectionCopyException){}
        CheckRenderedFormat(restored,"CanIncludeInClipboardHistory",new byte[]{1,0,0,0});
        CheckRenderedFormat(restored,"ExcludeClipboardContentFromMonitorProcessing",new byte[4]);
        if(restored.GetText()!="hello"||!restored.GetDataPresent(DataFormats.Rtf,false)||!restored.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing",false)||((System.IO.MemoryStream)restored.GetData("CanIncludeInClipboardHistory",false)).ToArray()[0]!=1)throw new Exception("clipboard metadata");
        var aliases=new DataObject();aliases.SetData(DataFormats.Text,"hello",false);aliases.SetData(DataFormats.Locale,new System.IO.MemoryStream(new byte[4]),false);
        if((await SnapshotClipboard(aliases)).GetText()!="hello")throw new Exception("text alias");
        old.SetData("FixtureUnsupported",new byte[4],false);
        try{await SnapshotClipboard(old);throw new Exception("unsupported clipboard");}catch(SelectionCopyException ex){if(ex.Kind.Contains("FixtureUnsupported")||ex.Kind.Contains("sample"))throw new Exception("leaked metadata");}
        try{await SnapshotClipboard(old,new ClipboardBackup{Sequence=345});throw new Exception("unexpected backup");}
        catch(SelectionCopyException ex){if(ex.UnsupportedSequence!=345)throw;}
        var once=ClipboardBackup.DiscardOnce(345,345);
        if(once.Saved!=null||once.Sequence!=345)throw new Exception("one time approval");
        try{ClipboardBackup.DiscardOnce(345,346);throw new Exception("changed clipboard accepted");}
        catch(SelectionCopyException ex){if(ex.UnsupportedSequence.HasValue)throw;}
        if(inputTimer.IsEnabled||!Checked("InputAuto")||Checked("InputDirect")||InputLanguage("sample")!="自动互译"||!Scene(InputScene).Local)throw new Exception("input defaults");
        if(BrowserChoice(new Preferences())!=0||BrowserChoice(new Preferences{IncludeBrowsers=false})!=1||BrowserChoice(new Preferences{BrowserSelection=2})!=2)throw new Exception("browser preference migration");
        var owner=new GestureOwner{Window=(IntPtr)1,Stamp=5000};
        owner.Claim((IntPtr)2,5000,false,0);owner.Claim((IntPtr)1,4000,false,0);
        if(owner.Web||owner.Claim((IntPtr)1,5001,false,2))throw new Exception("wrong window, expired or desktop-only claim");
        if(!owner.Claim((IntPtr)1,5010,false,0)||!owner.Web)throw new Exception("web claim");
        owner.Web=false;owner.Desktop=true;
        if(owner.Claim((IntPtr)1,5010,false,0)||owner.Web)throw new Exception("late double translation");
        if(!UnsafeApp("chrome")||!UnsafeApp("keepass")||!privateField.IsMatch("one-time-code")||!privateField.IsMatch("支付密码"))throw new Exception("unsafe input detection");
        var r=new WindowBounds{Left=10,Top=20,Right=1010,Bottom=800};
        if(!WeChatWindow("weixin","Qt51514QWindowIcon",r)||WeChatWindow("other","Qt51514QWindowIcon",r)||WeChatWindow("weixin","dialog",r)||WeChatWindow("wechat","WeChatMainWndForPC",new WindowBounds()))throw new Exception("chat host filtering");
        var smart=CurrentInputPolicy(false);
        if(smart.Mode!=InputMode.Smart||!EdgeWindow("workbuddy-app","Chrome_WidgetWin_1",r)||!smart.Offer("workbuddy-app",false,true)||!smart.Offer("weixin",false,true)||smart.Offer("sample",false,true)||!smart.Offer("sample",true,false))throw new Exception("smart input fallback");
        if(EdgeWindow("sample","#32770",r)||EdgeWindow("sample","Pane",new WindowBounds())||smart.Offer("chrome",true,true)||smart.Offer("keepass",true,true)||smart.Offer("msedgewebview2",true,true))throw new Exception("unsafe fallback");
        if(!CurrentInputPolicy(true).Offer("sample",false,false))throw new Exception("manual shortcut fallback");
        if(!smart.CanInspectDraft("weixin",true)||smart.CanInspectDraft("weixin",false)||smart.CanInspectDraft("wechat",true)||smart.CanInspectDraft("workbuddy-app",true))throw new Exception("visual adapter eligibility");
        smart.Private=true;if(smart.CanInspectDraft("weixin",true)||smart.Offer("workbuddy-app",true,true))throw new Exception("sensitive fallback");
        var mode=Get<ComboBox>("InputMode");mode.SelectedIndex=1;
        if(Get<CheckBox>("InputEnhanced").IsEnabled||CurrentInputPolicy(true).Offer("weixin",true,true))throw new Exception("standard fallback");
        mode.SelectedIndex=2;var manualPolicy=CurrentInputPolicy(false);
        if(manualPolicy.Offer("sample",true,true)||!manualPolicy.Offer("workbuddy-app",false,true)||!CurrentInputPolicy(true).Offer("sample",false,false))throw new Exception("manual mode filter");
        AddCompatible("sample");if(!CurrentInputPolicy(false).Offer("sample",false,true))throw new Exception("manual mode add");
        inputDisabled.Add("sample");InputCounts();if(CurrentInputPolicy(true).Offer("sample",true,true))throw new Exception("disabled app");
        AddCompatible("chrome");if(inputCompatible.Contains("chrome"))throw new Exception("browser added");
        ResetInputPreferences();mode.SelectedIndex=0;
        if(inputCompatible.Contains("sample")||inputDisabled.Count!=0||inputMode!=InputMode.Smart)throw new Exception("reset app rules");
        var area=new Rect(0,0,1200,900);var size=new Size(300,90);
        var end=InputPosition(area,new Rect(180,130,1,20),area,new Size(36,34),true,false,false,Rect.Empty);
        var wrap=InputPosition(area,new Rect(1195,130,1,20),area,new Size(36,34),true,false,false,Rect.Empty);
        var suffix=InputPosition(area,new Rect(180,880,1,20),area,new Size(36,34),true,true,false,Rect.Empty);
        if(end.X!=191||wrap.Y<150||wrap.X+36>area.Right||suffix.Y+34>=880)throw new Exception("orb edge avoidance");
        var orb=InputWindow(36,34);orb.Opacity=0;orb.Left=-5000;orb.Top=-5000;
        try{
            orb.Show();SlideOrb(orb,new Point(-4960,-4990));await Task.Delay(220);
            if(Math.Abs(orb.Left+4960)>1||Math.Abs(orb.Top+4990)>1)throw new Exception("orb motion: "+orb.Left+", "+orb.Top);
        }finally{orb.Close();}
        var near=InputPosition(new Rect(30,20,980,40),new Rect(110,28,1,20),area,size,false,false,false,Rect.Empty);
        var above=InputPosition(new Rect(30,820,980,40),new Rect(110,830,1,20),area,size,false,false,false,Rect.Empty);
        if(near.X>50||near.Y!=67||above.Y!=723)throw new Exception("input card position");
        var chat=new InputField{Origin=(IntPtr)1,Process=1,Id=new[]{1},App="weixin",Manual=true,Bounds=new Rect(10,20,1000,780)};
        var manual=new InputProvider{Field=chat}.Capture();
        if(manual.Writable||manual.Text!=""||manual.Matches(manual)||CommitInput(manual,"text",System.Threading.CancellationToken.None)!=null||chat.Same(new InputField{Origin=chat.Origin,Process=1,Id=new[]{1}}))throw new Exception("manual read/write guard");
        var dock=InputPosition(chat.Bounds,Rect.Empty,area,new Size(36,34),true,false,true,Rect.Empty);
        if(!chat.Bounds.Contains(new Rect(dock,new Size(36,34)))||dock.X<940||dock.Y>700)throw new Exception("chat bubble placement");
        var preview=InputPosition(chat.Bounds,Rect.Empty,area,size,false,false,true,new Rect(dock,new Size(36,34)));
        if(!chat.Bounds.Contains(new Rect(preview,size))||preview.Y+size.Height+7!=dock.Y)throw new Exception("manual panel position");
        var box=new TextBox{Text="ABC tomorrow DEF"};box.Select(4,8);
        AutomationProperties.SetAutomationId(box,"testDraft");
        var fixture=new Window{WindowStyle=WindowStyle.None,Width=320,Height=80,Opacity=0,ShowActivated=false,ShowInTaskbar=false,Content=box};
        fixture.Show();fixture.UpdateLayout();var handle=new WindowInteropHelper(fixture).Handle;
        try{
            // Always address the private test fixture, never the user's focused control.
            Func<InputProvider> find=()=>{
                var el=AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"testDraft"));
                if(el==null)throw new Exception("missing fixture textbox");
                return InputProvider.Inspect(el,new InputField{Origin=handle,Process=ownPid,App="sample"});
            };
            Func<bool> show=()=>{var p=find();return p!=null&&OrbText(p.Range.DocumentRange.GetText(96));};
            box.Text="  ";if(await Task.Run(show))throw new Exception("UIA whitespace orb");
            box.Text="ABC tomorrow DEF";box.Select(4,8);if(!await Task.Run(show))throw new Exception("UIA text orb");
            var snap=await Task.Run(()=>{var p=find();if(p==null)throw new Exception("fixture not editable");return p.Capture();});
            if(snap.Field.Same(new InputField{Origin=handle,App="sample",Process=ownPid,Id=snap.Field.Id,ProviderPid=42}))throw new Exception("renderer changed");
            if(!snap.Writable||snap.Text!="tomorrow"||snap.Replace("明天")!="ABC 明天 DEF")throw new Exception("fixture selection: "+snap.Writable+" "+snap.Text);
            box.Select(1,2);if(await Task.Run(()=>snap.Matches(find().Capture())))throw new Exception("selection change not protected");
            box.Text="new";if(await Task.Run(()=>snap.Matches(find().Capture())))throw new Exception("stale draft");
            box.Text=snap.Value;box.Select(4,8);
            await Task.Run(()=>{var p=find();if(!snap.Matches(p.Capture()))throw new Exception("fixture changed");p.Writer.SetValue(snap.Replace("明天"));});
            if(box.Text!="ABC 明天 DEF")throw new Exception("replace selection");
            await Task.Run(()=>{var p=find();var now=p.Capture();if(!now.Matches(find().Capture()))throw new Exception("undo guard");p.Writer.SetValue(snap.Value);});
            if(box.Text!=snap.Value)throw new Exception("undo selection");
            box.IsReadOnly=true;if(await Task.Run(()=>find()!=null))throw new Exception("readonly field");
            var card=new InputCard(this,snap);card.Host.Opacity=0;card.Host.Left=-5000;card.Host.Top=-5000;
            card.Host.Show();card.Sample();
            card.Host.UpdateLayout();await Task.Delay(150);SaveSelectionPreview((FrameworkElement)card.Host.Content,"input-desktop.png");
            card.Draft.Text="Today";card.Host.UpdateLayout();await Task.Delay(100);
            var small=card.Host.ActualHeight;
            SaveSelectionPreview((FrameworkElement)card.Host.Content,"input-short.png");
            if(small>100||small<70||card.Host.ActualWidth>310)throw new Exception("compact input card: "+small);
            card.Draft.Text=new string('字',1200);card.Host.UpdateLayout();await Task.Delay(100);
            if(card.Host.ActualHeight<small+80||card.Host.ActualHeight>320||card.Host.ActualWidth>361)throw new Exception("long input card: "+card.Host.ActualHeight);
            card.Host.Close();
            card=new InputCard(this,manual);card.Host.Opacity=0;card.Host.Left=-5000;card.Host.Top=-5000;
            card.Host.Show();card.Start(true);card.Host.UpdateLayout();await Task.Delay(100);
            if(!card.ManualReady())throw new Exception("manual input must wait for explicit text");
            SaveSelectionPreview((FrameworkElement)card.Host.Content,"input-manual.png");await card.CheckManual();card.Host.Close();
            var review=new InputSnapshot{Field=chat,ReviewOnly=true,Text="hello",Diagnostic="微信 · 本地识别 1 行 · 预览未使用剪贴板"};
            card=new InputCard(this,review);card.Host.Opacity=0;card.Host.Left=-5000;card.Host.Top=-5000;
            card.Host.Show();card.Start(true);await card.CheckLocalOcr();
            var cloud=new ModelProfile{Name="模拟云端"};catalog.Profiles.Add(cloud);RefreshModels();catalog.Scenes[InputScene]=cloud.Id;
            try{
                if(Scene(InputScene)!=cloud||cloud.Local)throw new Exception("cloud fixture");
                await card.CheckReroute();card.Host.Close();
                card=new InputCard(this,review);card.Host.Opacity=0;card.Host.Left=-5000;card.Host.Top=-5000;
                card.Host.Show();card.Start(true);card.Host.UpdateLayout();await Task.Delay(80);
                if(!card.ReviewReady())throw new Exception("cloud OCR must wait for review");
                SaveSelectionPreview((FrameworkElement)card.Host.Content,"input-review-cloud.png");
            }finally{card.Host.Close();catalog.Scenes.Remove(InputScene);catalog.Profiles.Remove(cloud);RefreshModels();}
        }finally{fixture.Close();}
    }
}
}
#endif
