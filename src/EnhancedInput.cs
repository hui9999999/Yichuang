using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
namespace Yichuang {
public partial class Desktop {
    // Only directed messages to a verified EDIT/RichEdit HWND. A caret, window
    // title, app allow-list or OCR result never authorizes reading or writing.
    const uint EditGetText=0x000D,EditGetSel=0x00B0,EditSetSel=0x00B1,EditReplace=0x00C2,
        EditLimit=0x00D5,EditPassword=0x00D2,EditCopy=0x0301;
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",CharSet=CharSet.Unicode)]
    static extern IntPtr EditSend(IntPtr hwnd,uint msg,IntPtr w,IntPtr l,uint flags,uint timeout,out IntPtr value);
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",CharSet=CharSet.Unicode)]
    static extern IntPtr EditRead(IntPtr hwnd,uint msg,IntPtr w,[Out] StringBuilder l,uint flags,uint timeout,out IntPtr value);
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",CharSet=CharSet.Unicode)]
    static extern IntPtr EditWrite(IntPtr hwnd,uint msg,IntPtr w,string l,uint flags,uint timeout,out IntPtr value);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
    static readonly Regex editorClass=new Regex(@"^(?:WindowsForms\d+(?:\.\d+)?\.)?(EDIT|RICHEDIT(?:(?:20|50)?[AW]?|D2D(?:PT)?))(?:\.app\..+)?$",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    static IntPtr FocusedEditor(IntPtr origin,int pid,out bool rich){
        rich=false;uint owner;uint thread=GetWindowThreadProcessId(origin,out owner);
        var info=new InputThreadInfo{Size=Marshal.SizeOf(typeof(InputThreadInfo))};
        if(thread==0||owner!=pid||GetForegroundWindow()!=origin||!GetGUIThreadInfo(thread,ref info)||info.Active!=origin||info.Menu!=IntPtr.Zero)return IntPtr.Zero;
        var h=info.Focus;var name=new StringBuilder(160);
        if(h==IntPtr.Zero||h==origin||GetAncestor(h,2)!=origin||Pid(h)!=pid||!IsWindowEnabled(h)||!IsWindowVisible(h)||GetClassName(h,name,name.Capacity)==0)return IntPtr.Zero;
        var kind=editorClass.Match(name.ToString());
        if(!kind.Success||!SafeEditStyle(GetWindowLong(h,-16)))return IntPtr.Zero;
        IntPtr mask;
        if(EditSend(h,EditPassword,IntPtr.Zero,IntPtr.Zero,2,120,out mask)==IntPtr.Zero||mask!=IntPtr.Zero)return IntPtr.Zero;
        rich=kind.Groups[1].Value.StartsWith("RICH",StringComparison.OrdinalIgnoreCase);return h;
    }
    // ES_PASSWORD, ES_READONLY, ES_NUMBER and case-forcing controls.
    static bool SafeEditStyle(int style){return (style&(0x20|0x800|0x2000|0x08|0x10))==0;}
    static bool BindNativeEdit(AutomationElement el,InputField field){
        var h=new IntPtr(el.Current.NativeWindowHandle);bool rich;
        if(h==IntPtr.Zero||FocusedEditor(field.Origin,field.Process,out rich)!=h)return false;
        field.NativeEdit=h;field.RichEdit=rich;return true;
    }
    static InputProvider NativeProvider(IntPtr origin,int pid,string app,InputPolicy policy){
        try{
            bool rich;var h=FocusedEditor(origin,pid,out rich);if(h==IntPtr.Zero)return null;
            var el=AutomationElement.FromHandle(h);var c=el.Current;
            if(c.ProcessId!=pid||!c.HasKeyboardFocus||(c.ControlType!=ControlType.Edit&&c.ControlType!=ControlType.Document))return null;
            if(c.IsPassword||privateField.IsMatch(c.AutomationId+" "+c.Name+" "+c.HelpText)){policy.Private=true;return null;}
            var p=InputProvider.Inspect(el,new InputField{Origin=origin,Process=pid,ProviderPid=pid,App=app},true);
            return p!=null&&p.Field.NativeEdit==h?p:null;
        }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}catch(UnauthorizedAccessException){}
        return null;
    }
    static bool NativeCurrent(InputField f){
#if TESTING
        // Only a private, in-process control can be used by the off-screen test.
        if(f.Fixture!=null)return !f.Manual&&!f.Fixture.IsDisposed&&f.NativeEdit==f.Fixture.Handle&&Pid(f.NativeEdit)==ownPid&&SafeEditStyle(GetWindowLong(f.NativeEdit,-16));
#endif
        bool rich;return !f.Manual&&f.NativeEdit!=IntPtr.Zero&&FocusedEditor(f.Origin,f.Process,out rich)==f.NativeEdit&&rich==f.RichEdit;
    }
    static bool EditSelection(IntPtr h,out int start,out int end){
        IntPtr value;bool ok=EditSend(h,EditGetSel,IntPtr.Zero,IntPtr.Zero,2,250,out value)!=IntPtr.Zero;
        long packed=value.ToInt64();start=(int)(packed&65535);end=(int)((packed>>16)&65535);
        return ok&&start<=end&&end<=16000;
    }
    static string EditText(IntPtr h,bool rich){
        var buffer=new StringBuilder(16002);IntPtr count;
        if(EditRead(h,EditGetText,(IntPtr)buffer.Capacity,buffer,2,350,out count)==IntPtr.Zero||count.ToInt64()!=buffer.Length||buffer.Length>16000)return null;
        return rich?RichTextLines(buffer.ToString()):buffer.ToString();
    }
    static string RichTextLines(string value){return value.Replace("\r\n","\n").Replace('\r','\n');}
    static InputSnapshot NativeSnapshot(InputField field,bool verify=false){
        int start,end,a,b;var h=field.NativeEdit;
        if(!NativeCurrent(field)||!EditSelection(h,out start,out end))return null;
        var value=EditText(h,field.RichEdit);
        if(!NativeCurrent(field)||!EditSelection(h,out a,out b)||a!=start||b!=end)return null;
        if(value==null||value.Length<end){
            // Only an existing, bounded selection may be copied. Never select all to discover text.
            return start==end?null:new InputSnapshot{Field=field,Start=start,End=end,Enhanced=true,NeedsCopy=true};
        }
        var text=start==end?value:value.Substring(start,end-start);
        // A document isn't a chat draft. Without an explicit selection never
        // offer a whole-document edit on multiple lines or long notes.
        bool document=field.Document||field.App=="notepad";
        bool bounded=verify||!document||start!=end||value.Length<=1000&&value.IndexOfAny(new[]{'\r','\n'})<0;
        return new InputSnapshot{Field=field,Start=start,End=end,Value=value,Text=text,Enhanced=true,ConfirmOnly=document,
            Hint=bounded?null:"请先选中要替换的段落，再点「译」。",
            Writable=bounded&&value.Length>0&&value.IndexOf('\uFFFC')<0};
    }
    async Task<string> CopyNativeSelection(InputSnapshot snap,int epoch){
        var f=snap.Field;int a,b;
        if(!snap.NeedsCopy||snap.Start>=snap.End||!Checked("InputEnhanced")||!NativeCurrent(f))return null;
        var text=await CopyText(f.Process,()=>!quitting&&inputEpoch==epoch&&NativeCurrent(f)&&EditSelection(f.NativeEdit,out a,out b)&&a==snap.Start&&b==snap.End,
            ()=>{IntPtr result;EditSend(f.NativeEdit,EditCopy,IntPtr.Zero,IntPtr.Zero,2,400,out result);});
        if(text==null||!NativeCurrent(f)||!EditSelection(f.NativeEdit,out a,out b)||a!=snap.Start||b!=snap.End)return null;
        if(f.RichEdit)text=RichTextLines(text);
        return text.Length==b-a?text:null;
    }
    sealed class EditChange {
        internal int From,To;internal string Insert,Next;
        internal static EditChange Make(InputSnapshot snap,string draft,bool undo){
            if(!snap.Writable||snap.Field.Manual||snap.Value==null||string.IsNullOrEmpty(draft)||draft.Contains("\0"))return null;
            int from=undo?snap.UndoStart:snap.Start==snap.End?0:snap.Start;
            int to=undo?snap.UndoEnd:snap.Start==snap.End?snap.Value.Length:snap.End;
            string insert=undo?snap.UndoText:draft;
            if(insert==null||from<0||from>=to||to>snap.Value.Length)return null;
            if(snap.Field.RichEdit)insert=RichTextLines(insert);
            else if(snap.Field.NativeEdit!=IntPtr.Zero)insert=RichTextLines(insert).Replace("\n","\r\n");
            var next=snap.Value.Substring(0,from)+insert+snap.Value.Substring(to);
            if(next.Length>16000)return null;
            return new EditChange{From=from,To=to,Insert=insert,Next=next};
        }
        internal void Remember(InputSnapshot before,InputSnapshot after){
            after.UndoStart=From;after.UndoEnd=From+Insert.Length;after.UndoText=before.Value.Substring(From,To-From);
        }
    }
    static InputSnapshot WriteNative(InputSnapshot expected,EditChange change,CancellationToken token,Func<bool> guard){
        var f=expected.Field;var h=f.NativeEdit;IntPtr result;
        if(change==null||!NativeCurrent(f)||!expected.Matches(NativeSnapshot(f,expected.UndoText!=null)))return null;
        if((GetWindowLong(h,-16)&4)==0&&change.Insert.IndexOfAny(new[]{'\r','\n'})>=0)return null;
        if(EditSend(h,EditLimit,IntPtr.Zero,IntPtr.Zero,2,200,out result)==IntPtr.Zero||result.ToInt64()<change.Next.Length)return null;
        int a,b;bool shifted=change.From!=expected.Start||change.To!=expected.End;
        bool sent=false;
        try{
            token.ThrowIfCancellationRequested();
            if(!NativeCurrent(f)||!guard())return null;
            if(shifted&&EditSend(h,EditSetSel,(IntPtr)change.From,(IntPtr)change.To,2,250,out result)==IntPtr.Zero)return null;
            if(!NativeCurrent(f)||EditText(h,f.RichEdit)!=expected.Value||!EditSelection(h,out a,out b)||a!=change.From||b!=change.To||!guard()||!NativeCurrent(f))return null;
            token.ThrowIfCancellationRequested();
            // A timed-out message may already have been delivered. Never retry it.
            sent=true;
            var ok=EditWrite(h,EditReplace,(IntPtr)1,change.Insert,2,800,out result);
            if(ok==IntPtr.Zero)return null;
            var now=NativeSnapshot(f,true);
            if(now==null||!now.Writable||now.Value!=change.Next)return null;
            change.Remember(expected,now);return now;
        }finally{
            if(shifted&&!sent&&NativeCurrent(f)&&EditText(h,f.RichEdit)==expected.Value&&EditSelection(h,out a,out b)&&a==change.From&&b==change.To)
                EditSend(h,EditSetSel,(IntPtr)expected.Start,(IntPtr)expected.End,2,250,out result);
        }
    }
    async Task<InputSnapshot> CommitNative(InputSnapshot expected,string draft,bool undo,CancellationToken token){
        var change=EditChange.Make(expected,draft,undo);var field=expected.Field;
        if(change==null||!Checked("InputEnhanced")||inputMode!=InputMode.Smart||inputDisabled.Contains(field.App))return null;
        var policy=CurrentInputPolicy(false);
        if(!expected.Matches(await Task.Run(()=>CaptureInput(field.Origin,field,policy,false,undo))))
            throw new SelectionCopyException("原文、选区或焦点已变化，请重新点「译」。","原生控件复核");
        token.ThrowIfCancellationRequested();
        return await Task.Run(()=>WriteNative(expected,change,token,()=>!token.IsCancellationRequested));
    }
}
}
