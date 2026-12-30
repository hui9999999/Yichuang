using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using D=System.Drawing;
namespace Yichuang {
public partial class Desktop {
    // A small, closed vocabulary. No general-purpose typing, Return, tab or
    // activation command is exposed to the visual adapter.
    enum DraftKey { Select,Copy,Paste,Collapse }
    [StructLayout(LayoutKind.Explicit,Size=40)]struct DraftInput {
        [FieldOffset(0)] internal uint Type;
        [FieldOffset(8)] internal ushort Key;
        [FieldOffset(12)] internal uint Flags;
        internal DraftInput(ushort key,bool release):this(){Type=1;Key=key;Flags=(release?2u:0u)|(key==39?1u:0u);}
    }
    [DllImport("user32.dll")]static extern uint SendInput(uint count,DraftInput[] strokes,int size);
    static bool DraftIdle(){
        foreach(int key in new[]{1,2,4,16,17,18,27,91,92})if(GetAsyncKeyState(key)<0)return false;
        return true;
    }
    static DraftInput[] Chord(DraftKey action){
        if(action==DraftKey.Collapse)return new[]{new DraftInput(39,false),new DraftInput(39,true)};
        ushort key=(ushort)(action==DraftKey.Select?'A':action==DraftKey.Copy?'C':'V');
        return new[]{new DraftInput(17,false),new DraftInput(key,false),new DraftInput(key,true),new DraftInput(17,true)};
    }
    sealed class DraftSession {
        internal PaintedTarget Target;
        internal ulong Context;
        internal D.Rectangle ComposerHint;
        internal int Epoch,Interaction;
        internal uint Created;
        internal bool Alive(int epoch,int interaction,uint now){return Epoch==epoch&&Interaction==interaction&&unchecked(now-Created)<120000;}
    }
    int draftInteraction;
    // Each request starts with fresh visual evidence. The preview stores no
    // screenshot, no selection coordinates for reuse and no clipboard handle.
    // Preview only gets a view: it cannot prepare the clipboard or send keys.
    class DraftView {
        internal Func<bool> Ready;
        internal DraftStop Stop;
        internal bool Block(DraftStop stop){if(Stop==DraftStop.None)Stop=stop;return false;}
        internal Func<DraftFrame> Frame;
        internal Func<int,Task> Wait=ms=>Task.Delay(ms);
        internal D.Rectangle Caret,ComposerHint;
        internal int CursorColor;
        internal string StopMessage(){
            switch(Stop){
                case DraftStop.Unavailable:return "窗口状态不可用";
                case DraftStop.Window:return "微信窗口或位置已变化";
                case DraftStop.Focus:return "输入焦点已变化";
                case DraftStop.Context:return "会话标题区域已变化";
                case DraftStop.Interaction:return "检测到外部点击";
                case DraftStop.Expired:return "预览已过期";
                case DraftStop.Settings:return "操作已取消或设置已变化";
                case DraftStop.Busy:return "鼠标或控制键仍按下";
                case DraftStop.Obscured:return "输入区域或标题被遮挡";
                case DraftStop.Frame:return "输入框画面不可用";
                case DraftStop.Send:return "发送按钮状态已变化";
                case DraftStop.Missing:return "输入框高亮已消失";
                case DraftStop.Partial:return "高亮未覆盖全部文字行";
                case DraftStop.Boundary:return "选区边界已变化";
                case DraftStop.Tint:return "高亮颜色异常变化";
                case DraftStop.Ink:return "选区内文字像素已变化";
                case DraftStop.Outside:return "高亮外空白区出现异常变化";
                case DraftStop.Detached:return "文字选区外出现独立色块";
                case DraftStop.Margin:return "文字边缘出现异常变化";
                case DraftStop.OtherRow:return "文字行外出现异常变化";
                case DraftStop.Unstable:return "高亮边界未稳定";
            }
            return Failure;
        }
        // The location is a hint only. A solid green insertion bar must be freshly
        // detected in the same bounded, unchanged composer in two separate frames.
        internal bool PreviewWithoutCaret;
        internal D.Rectangle InkHint;
        internal DraftFrame Unblinking;

        internal string Failure="未找到输入光标，请点击草稿中的文字再试。";
        internal async Task<DraftFrame> FindBlink(){
            Failure="未找到输入光标，请点击草稿中的文字再试。";
            Caret=D.Rectangle.Empty;Unblinking=null;
            await Wait(65);if(!Ready())return null;
            var before=Frame();if(before==null||!before.HasSend()){
                Failure="未确认可发送的文字草稿，请检查输入框或框选识别。";return null;
            }
            var solid=before.SolidCaret(ComposerHint);
            for(int i=0;i<10;i++){
                await Wait(75);if(!Ready())return null;
                var now=Frame();if(now==null){Block(DraftStop.Frame);return null;}
                if(!now.HasSend()){Block(DraftStop.Send);return null;}
                Caret=before.Blink(now,ComposerHint);
                if(!Caret.IsEmpty){
                    CursorColor=before.BlinkColor(now,Caret);
                    return now;
                }
                // If a click effect obscured the first sample, retry once later.
                if(i==4&&solid.IsEmpty)solid=before.SolidCaret(ComposerHint);
                if(!solid.IsEmpty&&before.SameTextPixels(now,ComposerHint)&&now.SolidCaret(ComposerHint)==solid){
                    Caret=solid;CursorColor=now.Pixels[solid.Top*now.Width+solid.Left];return now;
                }
                // A no-caret fallback is for preview only. Do not offer it to
                // selection, paste or undo, even with an existing draft session.
                if(i==9&&PreviewWithoutCaret&&!InkHint.IsEmpty&&before.SameTextPixels(now,ComposerHint))Unblinking=now;
                before=now;
            }
            return null;
        }
    }
    sealed class DraftExchange:DraftView {
        internal Func<DraftKey,bool> Press;
        internal Func<Task> Prepare;
        internal Func<bool> BackupCurrent;
        internal string Stage="光标",Kind,Reason,CollapseIssue,Visual;
        internal Func<byte[],CancellationToken,Task<string>> Recognize;
        internal bool Retried,Collapsed;
        DraftPaint paint;
        string PaintNotes(){
            return ((paint&DraftPaint.Growing)!=0?" · 等待高亮展开":"")+((paint&DraftPaint.Edge)!=0?" · 等待边界稳定":"")+
                ((paint&DraftPaint.Tint)!=0?" · 高亮变色":"")+((paint&DraftPaint.Glyph)!=0?" · 字形边缘重绘":"")+
                ((paint&DraftPaint.Caret)!=0?" · 光标闪烁":"")+((paint&DraftPaint.Leading)!=0?" · 行首光标细线":"")+
                ((paint&DraftPaint.Trailing)!=0?" · 行尾光标细线":"")+((paint&DraftPaint.Fringe)!=0?" · 高亮边缘重绘":"")+
                ((paint&DraftPaint.Background)!=0?" · 大片背景刷新":"")+((paint&DraftPaint.Small)!=0?" · 局部变化":"")+
                ((paint&DraftPaint.Large)!=0?" · 成片变化":"");
        }
        // Only fixed labels enter the session history. Never retain a card,
        // exception, clipboard description, OCR text, or frame in that list.
        internal string Outcome(){
            if(Reason=="恢复失败")return "剪贴板还原失败";
            if(Stop!=DraftStop.None)return StopMessage();
            switch(Reason){
                case "未检测到复制":case "剪贴板读取失败":case "纯文本尚未稳定":
                case "未检测到输入框高亮":case "未确认稳定高亮":case "未确认完整输入框":
                case "复制按键未送达":case "微信未接收选区操作":
                case "未确认剪贴板所有者":case "剪贴板所有者已变化":case "剪贴板序号已变化":
                case "没有纯文本格式":case "没有可用纯文本或含附件":case "没有可用纯文本":
                case "复核期间输入区或会话已变化":case "选区或剪贴板状态未确认":
                case "剪贴板已更新，未再次复制":case "纯文本格式已变化":return Reason;
                case "全选前草稿已变化":case "复制前选区或焦点已变化":
                case "选区或焦点已变化":return Reason;
                case "复制前剪贴板序号已变化":case "内容变化":return "剪贴板已更新";
                case "实际文字不一致":return Attempted?"回填文字不一致":"实际草稿与预览不一致";
                case "占用":return "剪贴板被占用";
            }
            if(CollapseIssue!=null)return "未确认选区收起";
            if(Stage=="定位光标"||Stage=="回填后定位光标")return "未确认光标或焦点";
            if(Stage=="剪贴板保护")return "未能安全备份剪贴板";
            return "窗口或输入状态未确认";
        }
        internal string Summary(bool undo,bool success,long elapsed){
            string result=success?"成功":(Attempted?"待核对：":"未写入：")+Outcome();
            return (undo?"撤销":"替换")+" · "+Stage+" · "+result+PaintNotes()+(Retried?" · 重读 1 次":"")+
                (Collapsed?" · 选区已收起":Selected?" · 请检查选区":"")+" · "+elapsed+" ms";
        }
        internal string Details(){
            return Stage+PaintNotes()+(Retried?" · 已重读一次":"")+(Stop!=DraftStop.None?" · "+Outcome():Reason==null?"":" · "+Reason)+(CollapseIssue==null?"":" · "+CollapseIssue)+
                (Visual==null?"":" · "+Visual)+(Kind==null?"":" · 剪贴板："+Kind);
        }
        // Read-only acknowledgement of a paste, never an authorization to
        // write. A subsequent undo still needs an exact fresh text copy.
        enum Receipt { Confirmed, ReadText, Changed }
        async Task<Receipt> InspectPaste(DraftFrame before,string expected){
            if(Recognize==null)return Receipt.ReadText;
            var layout=before.Composer(Caret);
            if(layout==null||layout.Clipped){Visual="无法完整定位译文";return Receipt.ReadText;}
            var proof=new DraftFrame.Region(before,layout.Bounds,Caret);
            string text=null;
            try{text=await ReadDraftRows(this,before,layout,Recognize,1200);}
            catch(OperationCanceledException){Visual="本地复核超时";}
            catch(Exception){Visual="本地复核不可用";}
            var now=Ready()?Frame():null;
            var check=proof.Matches(now)?now.Composer(Caret):null;
            if(check==null||check.Clipped||check.Bounds!=layout.Bounds||!Ready()){
                Reason="复核期间输入区或会话已变化";return Receipt.Changed;
            }
            if(Plain(text)&&RichTextLines(text)==RichTextLines(expected)){
                Visual="本地识别一致，未再次全选";return Receipt.Confirmed;
            }
            Visual=Visual??"本地识别未匹配，改用文字核对";return Receipt.ReadText;
        }
        DraftFrame.HighlightProof selection;
        bool Invalidate(DraftStop reason){selection=null;return Block(reason);}
        bool Intact(){
            if(selection==null||!Ready())return Invalidate(DraftStop.Focus);
            var problem=selection.Check(Frame(),false,ref paint);
            if(problem!=DraftStop.None)return Invalidate(problem);
            return Ready()||Invalidate(DraftStop.Focus);
        }
        static readonly int[] selectDelays={24,32,40,48,56,64,72,80,88,96,104,112};
        async Task<bool> ObserveSelection(DraftFrame before,DraftLayout layout){
            var proof=new DraftFrame.HighlightProof(before,layout,Caret,CursorColor);
            foreach(int delay in selectDelays){
                await Wait(delay);
                if(!Ready())return Invalidate(DraftStop.Focus);
                var problem=proof.Check(Frame(),true,ref paint);
                if(problem!=DraftStop.None)return Invalidate(problem);
                if(proof.HasSample)selection=proof;
                if(proof.Stable)return true;
            }
            if(proof.HasSample)return Block(DraftStop.Unstable);
            if((paint&DraftPaint.Growing)!=0)return Block(DraftStop.Partial);
            Reason="未检测到输入框高亮";return false;
        }
        async Task<string> ReadSelection(bool verify){
            var text=await Copy(Intact);
            if(verify||Attempted||Retried||text!=null||
               (Reason!="未检测到复制"&&Reason!="剪贴板读取失败"&&Reason!="纯文本尚未稳定"))return text;
            // Reuse the existing selection and its original clipboard backup.
            // Never retry Ctrl+A, paste, a mismatch, or an ownership change.
            if(!Intact()){Reason="选区或焦点已变化";return null;}
            if(!BackupCurrent()){Reason="剪贴板序号已变化";return null;}
            await Wait(85);
            if(!Intact()){Reason="选区或焦点已变化";return null;}
            if(!BackupCurrent()){Reason="剪贴板序号已变化";return null;}
            Reason=null;Retried=true;return await Copy(Intact);
        }
        async Task Collapse(DraftFrame.Region original){
            if(!Intact()){CollapseIssue="选区或焦点已变化";return;}
            if(!Press(DraftKey.Collapse)){CollapseIssue="未能收起选区";return;}
            // SendInput success only acknowledges dispatch, not a repaint.
            for(int i=0;i<8;i++){
                await Wait(35);if(!Ready())break;
                var now=Frame();
                if(original.Matches(now)&&Ready()){Selected=false;Collapsed=true;return;}
                // A highlight can fade over several paints. Only observe,
                // never dispatch a second arrow against a changed selection.
            }
            CollapseIssue="未确认选区收起";
        }
        internal Func<Func<bool>,Task<string>> Copy;
        internal Func<Func<bool>,string,Task<bool>> Paste;
        internal bool Attempted,Selected;
        internal static bool Plain(string text){return !string.IsNullOrWhiteSpace(text)&&text.Length<=16000&&text.IndexOfAny(new[]{'\0','\uFFFC'})<0;}
        DraftFrame.Region pendingCollapse;
        bool started;
        internal async Task<string> Run(string expected,string replacement){
            if(started)return null;
            started=true;
            // C# 5: complete asynchronous cleanup outside catch/finally.
            string text=null;System.Runtime.ExceptionServices.ExceptionDispatchInfo error=null;
            try{text=await Exchange(expected,replacement);}
            catch(Exception ex){error=System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);}
            // A transient loss during key dispatch also invalidates the proof,
            // even if the same window happens to be active again at cleanup.
            if(pendingCollapse!=null&&(Stop==DraftStop.None||Stop==DraftStop.Unstable)){
                try{await Collapse(pendingCollapse);}catch(Exception){CollapseIssue="未确认选区收起";}
            }else if(Selected&&!Attempted)CollapseIssue="无安全收起依据";
            selection=null;pendingCollapse=null;
            if(error!=null)error.Throw();
            return text;
        }
        async Task<string> Exchange(string expected,string replacement){
            if(!Plain(expected)||!Plain(replacement)||Attempted)return null;
            for(int pass=0;pass<2;pass++){
                Stage=pass==0?"定位光标":"回填后定位光标";
                var before=await FindBlink();if(before==null||!Ready())return null;
                if(pass==1){
                    Stage="回填后本地复核";
                    var receipt=await InspectPaste(before,expected);
                    if(receipt==Receipt.Confirmed)return RichTextLines(expected);
                    if(receipt==Receipt.Changed||!Ready())return null;
                }
                Stage=pass==0?"定位输入框":"回填后定位输入框";
                var layout=before.Composer(Caret);
                if(layout==null||layout.Clipped){Reason="未确认完整输入框";return null;}
                ComposerHint=layout.Bounds;
                var original=new DraftFrame.Region(before,layout.Bounds,Caret);
                Stage=pass==0?"剪贴板保护":"回填后剪贴板保护";
                if(pass==0)await Prepare();
                if(!Ready())return null;
                if(!BackupCurrent()){
                    if(pass==1){Reason="剪贴板已更新，未再次复制";return null;}
                    throw new SelectionCopyException("剪贴板已更新，已取消本次操作。","内容变化");
                }
                Stage=pass==0?"确认选区":"回填后确认选区";
                var latest=Frame();
                if(latest==null){Block(DraftStop.Frame);return null;}
                if(!original.Matches(latest)){Reason="全选前草稿已变化";return null;}
                var check=latest.Composer(Caret);
                if(check==null||check.Bounds!=layout.Bounds||check.Clipped){Reason="未确认完整输入框";return null;}
                if(!Ready()){Block(DraftStop.Focus);return null;}
                if(!BackupCurrent()){Reason="剪贴板序号已变化";return null;}
                selection=null;pendingCollapse=null;
                if(!Press(DraftKey.Select)){Reason="微信未接收选区操作";return null;}
                Selected=true;
                try{
                    if(!await ObserveSelection(before,layout))return null;
                    Stage=pass==0?"复制前复核选区":"回填后读取文字";
                    if(!Intact())return null;
                    var text=await ReadSelection(pass==1);
                    if(!Plain(text)){Reason=Reason??"没有可用纯文本";return null;}
                    Stage=pass==0?"复制后复核选区":"回填后复核选区";
                    if(!Intact())return null;
                    text=RichTextLines(text);
                    Stage=pass==0?"核对原文":"回填后核对文字";
                    if(text!=RichTextLines(expected)){Reason="实际文字不一致";return null;}
                    if(pass==1||text==RichTextLines(replacement))return text;
                    Stage="回填";
                    if(!BackupCurrent()){Reason="剪贴板序号已变化";return null;}
                    if(!await Paste(Intact,replacement)){Reason=Reason??"选区或剪贴板状态未确认";return null;}
                    Selected=false;expected=replacement;
                    // Only read back. No second paste even if acknowledgement fails.
                }finally{
                    if(Selected&&(pass==1||!Attempted)&&selection!=null)pendingCollapse=original;
                }
            }
            return null;
        }
    }
    Func<bool> BindView(DraftView io,InputField field,DraftSession session,CancellationToken token){
        var target=session.Target;
        Func<bool> eligible=()=>{
            if(isolated||quitting||selecting||token.IsCancellationRequested||session.Epoch!=inputEpoch||inputMode!=InputMode.Smart||!Checked("InputEnhanced")||
                !inputCompatible.Contains(field.App)||inputDisabled.Contains(field.App))return io.Block(DraftStop.Settings);
            if(session.Interaction!=draftInteraction)return io.Block(DraftStop.Interaction);
            if(!session.Alive(inputEpoch,draftInteraction,(uint)Environment.TickCount))return io.Block(DraftStop.Expired);
            if(!DraftIdle())return io.Block(DraftStop.Busy);
            if(GetForegroundWindow()!=target.Root||NativePassword(field.Origin))return io.Block(DraftStop.Focus);
            var current=PaintedTarget.Find(field);
            if(current==null)return io.Block(DraftStop.Unavailable);
            if(target.Focus!=current.Focus)return io.Block(DraftStop.Focus);
            return target.Same(current)||io.Block(DraftStop.Window);
        };
        Func<bool> visible=()=>target.Visible(target.Area)||io.Block(DraftStop.Obscured);
        io.Ready=()=>{
            if(!eligible()||!visible())return false;
            var context=target.Context();
            if(context==0)return io.Block(DraftStop.Obscured);
            if(context!=session.Context)return io.Block(DraftStop.Context);
            return eligible();
        };
        io.Frame=()=>eligible()&&visible()?new DraftFrame(PaintedTarget.FramePixels(target.Area),target.Area.Width,target.Scale):null;
        return eligible;
    }
    DraftExchange LiveExchange(InputField field,DraftSession session,CancellationToken token,uint? discard){
        var target=session.Target;var io=new DraftExchange{Recognize=RecognizeDraft,ComposerHint=session.ComposerHint};
        var eligible=BindView(io,field,session,token);
        io.Press=key=>{
            var strokes=Chord(key);
            // Intact/Ready already verified the conversation. Don't capture
            // another screen frame between clipboard checks and dispatch.
            if(!eligible()||GetForegroundWindow()!=target.Root)return io.Block(DraftStop.Focus);
            if(key==DraftKey.Paste)io.Attempted=true;
            return SendInput((uint)strokes.Length,strokes,Marshal.SizeOf(typeof(DraftInput)))==strokes.Length;
        };
        ClipboardBackup backup=null;
        io.Prepare=async()=>{
            if(copyPending)throw new SelectionCopyException("正在读取选区，请稍后再试。","占用");
            backup=discard.HasValue?ClipboardBackup.DiscardOnce(discard.Value,GetClipboardSequenceNumber()):await ClipboardBackup.Prepare();
            io.Kind=backup.Kind;
        };
        io.BackupCurrent=()=>backup!=null&&backup.Current()&&!copyPending;
        io.Copy=intact=>CopyText(field.Process,intact,()=>{
            if(!io.Press(DraftKey.Copy)){io.Reason="复制按键未送达";throw new SelectionCopyException("无法复制微信草稿。");}
            if(!io.Attempted)io.Stage="复制草稿";
        },backup,reason=>io.Reason=reason);
        io.Paste=(intact,text)=>PasteDraft(io,intact,text,backup);
        return io;
    }
    static DataObject DraftPayload(string value){
        var data=new DataObject();data.SetText(RichTextLines(value).Replace("\n","\r\n"),TextDataFormat.UnicodeText);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing",new MemoryStream(new byte[4]),false);
        return data;
    }
    async Task<bool> PasteDraft(DraftExchange io,Func<bool> intact,string text,ClipboardBackup backup){
        if(copyPending||isolated||io.Attempted||!DraftExchange.Plain(text))return false;
        copyPending=true;
        try{
            var data=DraftPayload(text);
            if(!intact())return false;
            if(!backup.Current()){io.Reason="剪贴板序号已变化";return false;}
            await ClipboardRetry(()=>{Clipboard.SetDataObject(data,false);return true;});
            uint temporary=GetClipboardSequenceNumber();bool sent=false;
            try{
                if(intact()){
                    if(!Clipboard.IsCurrent(data)||GetClipboardSequenceNumber()!=temporary)io.Reason="剪贴板序号已变化";
                    else sent=io.Press(DraftKey.Paste);
                }
                if(sent)await Task.Delay(230);
            }catch(Exception){sent=false;}
            // Never overwrite a copy that came in while the target was processing.
            try{
                await ClipboardRetry(()=>{
                    // OLE delayed rendering can change the sequence. Restore
                    // only if this exact temporary object is still current.
                    if(Clipboard.IsCurrent(data))backup.Restore();
                    return true;
                });
            }catch(ExternalException){throw new SelectionCopyException("剪贴板未能还原，请检查。","恢复失败");}
            return sent;
        }finally{copyPending=false;}
    }
    static InputSnapshot DraftSnapshot(InputField f,DraftSession session,string text){
        // A receipt records the expected text for undo, not direct write
        // authority. Undo must copy and compare it again, even after OCR.
        var field=new InputField{Origin=f.Origin,Process=f.Process,App=f.App,Id=f.Id,Painted=f.Painted,Bounds=f.Bounds,Caret=f.Caret};
        return new InputSnapshot{Field=field,Session=session,Enhanced=true,ConfirmOnly=true,Value=text,Text=text,Writable=true};
    }
    static InputSnapshot BindDraftReview(InputSnapshot preview,DraftSession session){
        if(preview.ReviewOnly&&preview.Field.Manual&&!preview.Writable&&session.Target.Same(preview.Field.Painted)){
            preview.Session=session;preview.Value=preview.Text;preview.Enhanced=preview.ConfirmOnly=true;
        }
        return preview;
    }
    async Task<InputSnapshot> ReadPainted(InputSnapshot manual,int epoch,InputField anchor){
        var f=manual.Field;var target=f.Painted;
        if(isolated||!f.Manual||target==null)return manual;
        var session=new DraftSession{Target=target,Epoch=epoch,Interaction=draftInteraction,Created=(uint)Environment.TickCount};
        try{
            await Task.Delay(60);
            if(!target.Same(PaintedTarget.Find(f))||epoch!=inputEpoch||quitting||(session.Context=target.Context())==0)
                return DraftFailure(manual,"请确认微信输入框仍在前台。","窗口或会话未确认");
            var view=new DraftView();BindView(view,f,session,CancellationToken.None);
            if(target.Same(anchor.Painted)&&!anchor.OrbBounds.IsEmpty&&!anchor.OrbInk.IsEmpty){
                var area=target.Area;
                var bounds=RelativeBox(anchor.OrbBounds,area);var ink=RelativeBox(anchor.OrbInk,area);
                if(!bounds.IsEmpty&&!ink.IsEmpty&&bounds.Contains(ink)){
                    f.OrbBounds=anchor.OrbBounds;f.OrbInk=anchor.OrbInk;
                    view.ComposerHint=bounds;view.InkHint=ink;view.PreviewWithoutCaret=true;
                }
            }
            return await PreviewDraft(view,manual,session,RecognizeDraft);
        }catch(OperationCanceledException){return DraftFailure(manual,"识别超时，请重试。","本地识别超时");}
        catch(Exception){return DraftFailure(manual,"暂时无法识别，请重试或框选原文。","本地识别未完成");}
    }
    async Task<InputSnapshot> WritePainted(InputSnapshot expected,string next,DraftExchange io){
        var session=expected.Session;var f=expected.Field;
        if(isolated||!CanCheckPainted(expected,next))return null;
        var policy=CurrentInputPolicy(false);
        var latest=await Task.Run(()=>InputProvider.Probe(f.Origin,policy));
        if(!io.Ready())throw new SelectionCopyException(io.Outcome()+"，请重新点「译」。");
        if(latest==null||!latest.Field.Manual||!session.Target.Same(latest.Field.Painted)){
            io.Block(DraftStop.Window);
            throw new SelectionCopyException("微信输入窗口已变化，请重新点「译」。");
        }
        return await VerifyAndApplyDraft(expected,next,io);
    }
    static bool CanCheckPainted(InputSnapshot expected,string next){
        return expected.Session!=null&&expected.ConfirmOnly&&expected.Enhanced&&DraftExchange.Plain(next)&&
            (expected.ReviewOnly?expected.CanVerifyDraft:expected.Writable&&!expected.Field.Manual);
    }
    static async Task<InputSnapshot> VerifyAndApplyDraft(InputSnapshot expected,string next,DraftExchange io){
        if(!CanCheckPainted(expected,next))return null;
        // OCR may acknowledge the result, but cannot replace the fresh
        // pre-write text check (including when restoring the original).
        string result;
        try{result=await io.Run(expected.Value,next);}
        catch(SelectionCopyException ex){
            if(!io.Attempted){
                if(ex.Kind=="恢复失败"||ex.Kind=="内容变化"||ex.Kind=="占用")io.Reason=ex.Kind;
                throw;
            }
            if(io.Reason==null||ex.Kind=="恢复失败")io.Reason=ex.Kind;
            throw new DraftReceiptException(io.Details(),ex.Kind=="恢复失败",io.Outcome());
        }catch(Exception){
            if(!io.Attempted)throw;
            throw new DraftReceiptException(io.Details(),false,io.Outcome());
        }
        if(result==null||io.Selected||!io.Ready()){
            if(io.Attempted)throw new DraftReceiptException(io.Details(),false,io.Outcome());
            throw new SelectionCopyException(io.Outcome()+(io.Selected?"，请检查微信选区。":"，请重新点「译」。"),io.Details());
        }
        var applied=DraftSnapshot(expected.Field,expected.Session,result);
        applied.Diagnostic=io.Details();return applied;
    }
    sealed class DraftReceiptException:IOException {
        internal readonly bool RestoreFailed;
        internal readonly string Reason;
        internal DraftReceiptException(string details,bool restoreFailed,string reason=null):base(details){RestoreFailed=restoreFailed;Reason=reason;}
    }
}
}
