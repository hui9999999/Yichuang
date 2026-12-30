using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
using System.Collections.Generic;
namespace Yichuang {
public partial class Desktop {
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr handle,int id,uint mods,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr handle,int id);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr handle,uint affinity);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr handle,int offset);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr handle,int offset,int value);
    const string Hotkeys="QREHWTA";string conflicts="";IntPtr hwnd;
    Window popup,overlay;CancellationTokenSource region;bool selecting;
    int[] bindings=Hotkeys.Select(c=>256+(int)c).ToArray();
    readonly List<TextBox> keyFields=new List<TextBox>();
    static string ShortcutName(int code){
        if(code==0)return "已禁用";
        return ((code&512)!=0?"Ctrl + ":"")+((code&256)!=0?"Alt + ":"")+((code&1024)!=0?"Shift + ":"")+KeyInterop.KeyFromVirtualKey(code&255);
    }
    void SetupKeys(int[] saved){
        if(saved!=null&&saved.Length==Hotkeys.Length&&saved.All(k=>k==0||k>=256&&k<2048))bindings=saved;
        var names=new[]{"划词翻译","输入替换","打开主窗口","历史记录","截图翻译","区域翻译","剪贴板翻译"};
        var grid=Get<System.Windows.Controls.Primitives.UniformGrid>("KeyFields");
        for(int i=0;i<Hotkeys.Length;i++){
            var panel=new DockPanel{Margin=new Thickness(10,9,10,9)};
            panel.Children.Add(new TextBlock{Text=names[i],Width=78,VerticalAlignment=VerticalAlignment.Center});
            var field=new TextBox{IsReadOnly=true,Text=ShortcutName(bindings[i]),Tag=bindings[i],Padding=new Thickness(8),FontSize=13,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.NoWrap,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,AcceptsReturn=false};
            AutomationProperties.SetName(field,names[i]);
            field.PreviewKeyDown+=(o,a)=>{
                Key key=a.Key==Key.System?a.SystemKey:a.Key;
                if(key==Key.Tab)return;a.Handled=true;int mods=(int)Keyboard.Modifiers;
                if(key==Key.Delete){ChangeShortcut(field,0);return;}
                if((mods&3)==0||(mods&8)!=0||!(key>=Key.A&&key<=Key.Z||key>=Key.F1&&key<=Key.F12||key>=Key.D0&&key<=Key.D9))return;
                ChangeShortcut(field,mods*256+KeyInterop.VirtualKeyFromKey(key));
            };
            keyFields.Add(field);panel.Children.Add(field);grid.Children.Add(panel);
        }
    }
    void ChangeShortcut(TextBox field,int code){
        int index=keyFields.IndexOf(field);
        if(bindings[index]==code){Label("KeyStatus","已在使用这个组合键。");return;}
        if(code!=0&&bindings.Contains(code)){Label("KeyStatus",ShortcutName(code)+" 已用于其他操作，请换一个组合键。");return;}
        var next=(int[])bindings.Clone();next[index]=code;SetShortcuts(next);
    }
    void SetShortcuts(int[] next){
        // Test new combinations before releasing any working global bindings.
        if(hwnd!=IntPtr.Zero)foreach(int code in next.Where(k=>k!=0&&!bindings.Contains(k))){
            if(!RegisterHotKey(hwnd,99,(uint)(0x4000|(code>>8)),(uint)(code&255))){
                Label("KeyStatus",ShortcutName(code)+" 已被其他程序占用，已保留原快捷键。");return;
            }
            UnregisterHotKey(hwnd,99);
        }
        if(!SavePreference(p=>p.Bindings=next))return;
        for(int i=0;i<next.Length;i++){
            keyFields[i].Tag=next[i];keyFields[i].Text=ShortcutName(next[i]);
        }
        if(hwnd!=IntPtr.Zero)ApplyShortcuts();
        else{bindings=next;UpdateScreenActions();Label("KeyStatus","快捷键已生效");}
    }
    void RegisterKeys(){
        hwnd=new WindowInteropHelper(w).Handle;HwndSource.FromHwnd(hwnd).AddHook(Hotkey);ApplyShortcuts();
    }
    void ApplyShortcuts(){
        var keys=keyFields.Select(x=>(int)x.Tag).ToArray();
        if(keys.Where(k=>k!=0).GroupBy(k=>k).Any(g=>g.Count()>1)){Label("KeyStatus","组合键重复，请换一个。");throw new InvalidOperationException("快捷键重复");}
        UnregisterKeys();conflicts="";
        for(int i=0;i<keys.Length;i++){
            int code=keys[i];if(code==0)continue;
            if(!RegisterHotKey(hwnd,i+1,(uint)(0x4000|(code>>8)),(uint)(code&255))){
                keys[i]=0;
                foreach(var mods in new[]{5,3,7,6}){
                    int fallback=(code&255)+mods*256;
                    if(!keys.Contains(fallback)&&RegisterHotKey(hwnd,i+1,(uint)(0x4000|mods),(uint)(code&255))){keys[i]=fallback;break;}
                }
                conflicts+="   "+ShortcutName(code)+" 占用，"+ShortcutName(keys[i]);
            }
            keyFields[i].Tag=keys[i];keyFields[i].Text=ShortcutName(keys[i]);
        }
        bindings=keys;Label("KeyStatus",conflicts.Length>0?conflicts.Trim():"快捷键已生效");
        UpdateScreenActions();
    }
    void UnregisterKeys(){for(int i=0;i<Hotkeys.Length;i++)UnregisterHotKey(hwnd,i+1);}
    IntPtr Hotkey(IntPtr h,int msg,IntPtr param,IntPtr l,ref bool handled){
        if(msg==0x312 && (int)param>0 && (int)param<=Hotkeys.Length){
            handled=true;
            var field=keyFields.FirstOrDefault(f=>f.IsVisible&&f.IsKeyboardFocused);
            if(field!=null){ChangeShortcut(field,bindings[(int)param-1]);return IntPtr.Zero;}
            char key=Hotkeys[(int)param-1];
            w.Dispatcher.BeginInvoke(new Action(()=>{
                if(key=='E'||key=='H'){Page(key=='E'?0:4);Show();if(key=='E')source.Focus();}
                else if(key=='W'||key=='T')Capture(key=='T');else Quick(key);
            }));
        }return IntPtr.Zero;
    }
    static string Selection(){
        var el=AutomationElement.FocusedElement;object pattern;
        if(el==null)return "";
        try{
            if(el.Current.IsPassword)throw new InvalidOperationException("此控件不支持安全读取。");
            if(el.TryGetCurrentPattern(TextPattern.Pattern,out pattern)){
                var ranges=((TextPattern)pattern).GetSelection();if(ranges.Length>0)return ranges[0].GetText(16001);
            }
        }catch(ElementNotAvailableException){return "";}
        catch(COMException){return "";}
        catch(NotSupportedException){return "";}
        return "";
    }
    async Task<string> SelectedText(IntPtr origin,int version){
        var probe=Task.Run(()=>Selection());
        string text;
        if(await Task.WhenAny(probe,Task.Delay(1200))==probe)text=await probe;
        else{
            var ignored=probe.ContinueWith(t=>GC.KeepAlive(t.Exception),TaskContinuationOptions.OnlyOnFaulted);GC.KeepAlive(ignored);
            text="";
        }
        if(!string.IsNullOrWhiteSpace(text))return text;
        for(int i=0;i<40&&copyPending;i++)await Task.Delay(20);
        if(copyPending||origin!=GetForegroundWindow())return "";
        int pid=Pid(origin);
        return await CopyText(pid,()=>version==selectionVersion&&origin==GetForegroundWindow()&&Pid(origin)==pid,()=>Forms.SendKeys.SendWait("^c"));
    }
    async void Quick(char key){
        if(selecting)return;
        CancelSelection();int version=selectionVersion;
        var origin=GetForegroundWindow();
        try{
            for(int i=0;i<40&&(Keyboard.Modifiers&(ModifierKeys.Alt|ModifierKeys.Control|ModifierKeys.Shift))!=0;i++)await Task.Delay(25);
            if((Keyboard.Modifiers&(ModifierKeys.Alt|ModifierKeys.Control|ModifierKeys.Shift))!=0||origin!=GetForegroundWindow())return;
            if(key=='R'){await OpenDesktopInput(origin,null);return;}
            var raw=key=='A'?await ClipboardRetry(()=>Clipboard.GetText()):await SelectedText(origin,version);
            if(version!=selectionVersion||origin!=GetForegroundWindow())return;
            if(string.IsNullOrWhiteSpace(raw)||raw.Length>16000)throw new IOException("请选择 1 至 16000 个字符，或复制后按 "+ShortcutName(bindings[6])+"。");
            await ShowSelection(raw,Forms.Cursor.Position,origin,null,true,fromClipboard:key=='A');
        }catch(Exception ex){Notice(ex.Message);}
    }
    void Notice(string message){Status(message,false);tray.ShowBalloonTip(3500,"译窗",message,Forms.ToolTipIcon.Info);}
}
}
