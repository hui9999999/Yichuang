using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
namespace Yichuang {
public partial class Desktop {
    // Only known, self-contained HGLOBAL payloads. No private pointers, file
    // promises, or deserialization of arbitrary registered clipboard objects.
    // Match the registered name, never a machine/session-specific format ID.
    // Round-trip only as bounded opaque bytes, never interpret the browser marker.
    const string BrowserSourceMarker="Chromium internal source RFH token";
    const string BrowserCustomMime="Chromium Web Custom MIME Data Format";
    static bool BinaryClipboardFormat(string name){
        switch(name){
            case "PNG":case "image/png":case "image/jpeg":case "JFIF":
            case BrowserSourceMarker:case BrowserCustomMime:case "Chromium Web Custom MIME Data Format Map":case "Chromium internal source URL":
            case "text/html":case "text/plain":case "text/plain;charset=utf-8":case "UTF8_STRING":
            case "UniformResourceLocatorW":case "UniformResourceLocator":case "Rich Text Format Without Objects":
            case "ExcludeClipboardContentFromMonitorProcessing":case "CanIncludeInClipboardHistory":
            case "CanUploadToCloudClipboard":case "Preferred DropEffect":return true;
            default:return false;
        }
    }
    [DllImport("user32.dll")]static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")]static extern bool CloseClipboard();
    [DllImport("user32.dll")]static extern IntPtr GetClipboardData(uint id);
    [DllImport("kernel32.dll")]static extern UIntPtr GlobalSize(IntPtr handle);
    [DllImport("kernel32.dll")]static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")]static extern bool GlobalUnlock(IntPtr handle);
    // WPF exposes a registered FORMATETC.cfFormat as a signed short on .NET
    // Framework. Win32 wants the unsigned 16-bit ID, not a sign-extended UINT.
    static uint ClipboardId(int id){return (uint)(id&0xffff);}
    static uint ClipboardId(string name){return ClipboardId(DataFormats.GetDataFormat(name).Id);}
    static bool ClipboardFlag(string name){
        return name=="CanIncludeInClipboardHistory"||name=="CanUploadToCloudClipboard"||name=="Preferred DropEffect";
    }
    // Never expose arbitrary registered names, which may contain private data.
    static string FormatLabel(string name){
        string label=name==BrowserSourceMarker?"浏览器来源标记":name==BrowserCustomMime?"浏览器自定义数据":name==DataFormats.FileDrop?"文件":name==DataFormats.Html?"HTML":name==DataFormats.Rtf?"RTF":
            name==DataFormats.Bitmap?"位图":name==DataFormats.UnicodeText?"文本":BinaryClipboardFormat(name)?name:"未知格式";
        return label+" #"+ClipboardId(name);
    }
    static string Allocation(ulong length){return length.ToString("N0")+" B";}
    static void CheckAllocation(string name,ulong length,long remaining){
        string reason=length==0?"空数据":length>(ulong)remaining?"超出备份上限":
            name==BrowserSourceMarker&&length>1024?"来源标记超出上限":
            ClipboardFlag(name)&&length<4?"系统标记不完整":null;
        if(reason!=null)throw UnsafeClipboard(FormatLabel(name)+" · "+Allocation(length)+" · "+reason);
    }
    static byte[] ClipboardBytes(string name,long remaining,ClipboardBackup backup){
        uint id=ClipboardId(name);
        if(!OpenClipboard(IntPtr.Zero))throw new COMException("busy",unchecked((int)0x800401D0));
        try{
            if(!backup.Current())throw UnsafeClipboard("内容变化");
            return CopyAllocation(name,GetClipboardData(id),remaining);
        }finally{CloseClipboard();}
    }
    static byte[] CopyAllocation(string name,IntPtr handle,long remaining){
        if(handle==IntPtr.Zero)throw UnsafeClipboard(FormatLabel(name)+" · 无可用句柄");
        ulong length=GlobalSize(handle).ToUInt64();CheckAllocation(name,length,remaining);
        var address=GlobalLock(handle);
        if(address==IntPtr.Zero)throw UnsafeClipboard(FormatLabel(name)+" · "+Allocation(length)+" · 无法锁定");
        try{var bytes=new byte[(int)length];Marshal.Copy(address,bytes,0,bytes.Length);return bytes;}
        finally{GlobalUnlock(handle);}
    }
    sealed class ClipboardBackup {
        internal uint Sequence;
        internal DataObject Saved;
        internal string Kind="空";
        // Only compact, non-content metadata survives for the lifetime of the card.
        internal void Describe(string name,long bytes){
            if(Kind.Length<160)Kind+="\n"+FormatLabel(name)+" · "+Allocation((ulong)bytes);
        }
        internal bool Current(){return Sequence==GetClipboardSequenceNumber();}
        internal void Restore(){
            if(Saved==null)Clipboard.Clear();else Clipboard.SetDataObject(Saved,true);
            // Reuse this snapshot for the paste, only while our restoration
            // remains current. Never back up a new clipboard on the user's behalf.
            Sequence=GetClipboardSequenceNumber();
        }
        internal static ClipboardBackup DiscardOnce(uint approved,uint current){
            if(approved==0||approved!=current)throw new SelectionCopyException("剪贴板已更新，已取消本次操作。","内容变化");
            // No read and no pre-emptive clear. The verified Ctrl+C will
            // replace it, and Restore will then clear only that temporary copy.
            return new ClipboardBackup{Sequence=current,Kind="已确认本次不保留剪贴板"};
        }
        internal static async Task<ClipboardBackup> Prepare(){
            var value=new ClipboardBackup{Sequence=GetClipboardSequenceNumber()};
            try{
                var old=await ClipboardRetry(()=>Clipboard.GetDataObject());
                if(old==null&&CountClipboardFormats()!=0)throw UnsafeClipboard("无法读取");
                value.Saved=await SnapshotClipboard(old,value);
            }catch(ExternalException ex){throw UnsafeClipboard("剪贴板访问失败 · 0x"+ex.ErrorCode.ToString("X8")+" · "+value.Kind);}
            if(!value.Current())throw new SelectionCopyException("剪贴板已更新，请重试。","内容变化");
            return value;
        }
    }
    [DllImport("user32.dll")]static extern int CountClipboardFormats();
    static SelectionCopyException UnsafeClipboard(string kind){return new SelectionCopyException("已保留剪贴板，请粘贴或框选原文。",kind);}
    static async Task<DataObject> SnapshotClipboard(IDataObject old,ClipboardBackup live=null){
        if(old==null)return null;
        var formats=await ClipboardRetry(()=>old.GetFormats(false));
        if(formats.Length==0){if(live!=null&&CountClipboardFormats()!=0)throw UnsafeClipboard("无法读取");return null;}
        bool image=false,styled=false,plain=false,extra=false;
        foreach(var name in formats){
            if(BinaryClipboardFormat(name)){extra=true;continue;}
            if(BitmapFormat(name)){image=true;continue;}
            if(name==DataFormats.Locale||name==DataFormats.OemText||name==DataFormats.Text||name==DataFormats.UnicodeText||name==DataFormats.StringFormat){plain=true;continue;}
            if(name==DataFormats.Rtf||name==DataFormats.Html){styled=true;continue;}
            var error=UnsafeClipboard(FormatLabel(name)+" · 未备份，不读取内容");
            if(live!=null&&live.Sequence!=0)error.UnsupportedSequence=live.Sequence;
            throw error;
        }
        var saved=new DataObject();long remaining=64L*1024*1024;
        if(live!=null)live.Kind=image?"图像":styled?"富文本":plain?"文本":extra?"附加格式":"其他";
        if(image){
            var pixels=await ClipboardRetry(()=>old.GetData(DataFormats.Bitmap) as System.Windows.Media.Imaging.BitmapSource);
            if(pixels==null)throw UnsafeClipboard("位图 · 无法读取");
            if(pixels.PixelWidth*(long)pixels.PixelHeight>16000000)throw UnsafeClipboard("位图 · 超过 1600 万像素");
            var snapshot=new System.Windows.Media.Imaging.WriteableBitmap(pixels);
            snapshot.Freeze();saved.SetImage(snapshot);long size=4L*pixels.PixelWidth*pixels.PixelHeight;remaining-=size;
            if(live!=null)live.Describe(DataFormats.Bitmap,size);
        }
        if(plain){
            var text=await ClipboardRetry(()=>old.GetData(DataFormats.UnicodeText,true) as string);
            if(text==null&&formats.Contains(DataFormats.Text))text=await ClipboardRetry(()=>old.GetData(DataFormats.Text,false) as string);
            if(text==null&&formats.Contains(DataFormats.StringFormat))text=await ClipboardRetry(()=>old.GetData(DataFormats.StringFormat,false) as string);
            if(text==null)throw UnsafeClipboard("文本 · 无法读取");
            if((remaining-=text.Length*2L)<0)throw UnsafeClipboard("文本 · 超出备份上限");
            if(live!=null)live.Describe(DataFormats.UnicodeText,text.Length*2L);
            // Windows synthesizes ANSI/OEM/locale aliases for Unicode text.
            saved.SetText(text,TextDataFormat.UnicodeText);
            if(formats.Contains(DataFormats.StringFormat))saved.SetData(DataFormats.StringFormat,text,false);
        }
        foreach(var name in formats){
            if(name==DataFormats.Rtf||name==DataFormats.Html){
                var text=await ClipboardRetry(()=>old.GetData(name,false) as string);
                if(text==null)throw UnsafeClipboard(FormatLabel(name)+" · 无法读取");
                if((remaining-=text.Length*2L)<0)throw UnsafeClipboard(FormatLabel(name)+" · 超出备份上限");
                if(live!=null)live.Describe(name,text.Length*2L);
                saved.SetData(name,text,false);
            }else if(BinaryClipboardFormat(name)){
                byte[] bytes;
                if(live!=null){
                    bytes=await ClipboardRetry(()=>ClipboardBytes(name,remaining,live));
                    live.Describe(name,bytes.Length);
                }else{
                    var stream=old.GetData(name,false) as MemoryStream;
                    if(stream==null)throw UnsafeClipboard(FormatLabel(name)+" · 无法读取");
                    CheckAllocation(name,(ulong)stream.Length,remaining);bytes=stream.ToArray();
                }
                remaining-=bytes.Length;saved.SetData(name,new MemoryStream(bytes),false);
            }
        }
        return saved;
    }
}
}
