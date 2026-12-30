using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
namespace Yichuang {
public partial class Desktop {
    bool composing,pasting,erasing,restored;
    int compositionRevision;
    DateTime editedAt;
    void BeginComposition(){
        compositionRevision++;
        if(composing)return;
        composing=true;settle.Stop();Cancel();
    }
    void FinishComposition(){
        if(!composing)return;
        int revision=++compositionRevision;
        // The final TextChanged can come after PreviewTextInput. Read once the IME has committed.
        w.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
            if(revision!=compositionRevision||!composing||quitting)return;
            composing=false;Edited(false,false);
        }));
    }
    void SetupEditor(){
        source.AddHandler(TextCompositionManager.PreviewTextInputStartEvent,new TextCompositionEventHandler((s,e)=>BeginComposition()),true);
        source.AddHandler(TextCompositionManager.PreviewTextInputUpdateEvent,new TextCompositionEventHandler((s,e)=>BeginComposition()),true);
        source.AddHandler(TextCompositionManager.PreviewTextInputEvent,new TextCompositionEventHandler((s,e)=>FinishComposition()),true);
        source.LostKeyboardFocus+=(s,e)=>FinishComposition();
        w.SourceInitialized+=(s,e)=>((HwndSource)PresentationSource.FromVisual(w)).AddHook(ImeMessage);
        DataObject.AddPastingHandler(source,(s,e)=>{
            pasting=true;w.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>pasting=false));
        });
        source.TextChanged+=(s,e)=>{
            if(silent||composing){Changed();return;}
            bool replaced=e.Changes.Any(c=>c.RemovedLength>0&&c.Offset==0&&c.AddedLength==source.Text.Length);
            Edited(replaced,e.Changes.Any(c=>c.RemovedLength>c.AddedLength));
        };
        target.SelectionChanged+=(s,e)=>{if(!silent)EndEdit();Changed();};
        debounce.Tick+=(s,e)=>{debounce.Stop();if(Checked("Auto")&&!composing)Translate(true);};
    }
    IntPtr ImeMessage(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled){
        if(msg==0x10D&&source.IsKeyboardFocusWithin)BeginComposition(); // WM_IME_STARTCOMPOSITION
        if(msg==0x10E)FinishComposition();
        return IntPtr.Zero;
    }
    void Edited(bool replaced,bool deleting){
        var now=DateTime.UtcNow;
        if(restored||string.IsNullOrWhiteSpace(source.Text)||replaced||now-editedAt>TimeSpan.FromSeconds(45))EndEdit();
        else DiscardDraft();
        restored=false;editedAt=now;erasing=deleting;
        Changed();pasting=erasing=false;
    }
    static int AutoDelay(string text,bool local,bool paste,bool deleting){
        if(!local)return deleting?1200:paste?800:950;
        if(paste)return 0;
        if(deleting)return 500;
        string line=text.TrimEnd();
        if(line.Length>0&&"。！？.!?".IndexOf(line[line.Length-1])>=0)return 150;
        return text.Any(c=>c>='\u3400'&&c<='\u9fff')?450:350;
    }
    void PasteEditor(){
        if(!Clipboard.ContainsText())return;
        string text=Clipboard.GetText();EndEdit();pasting=true;
        try{if(source.Text==text)Edited(true,false);else source.Text=text;}finally{pasting=false;}
    }
}
}
