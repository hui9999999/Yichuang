#if TESTING
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
namespace Yichuang {
public partial class Desktop {
    async Task CheckHistory(){
        if(RetentionOf(new Preferences{Keep=true})!=1||RetentionOf(new Preferences())!=0)throw new Exception("legacy retention");
        if(AutoDelay("你好",true,false,false)!=450||AutoDelay("中文。",true,false,false)!=150||AutoDelay("x",true,true,false)!=0||AutoDelay("hello",false,false,false)<800)throw new Exception("input delay");
        ApplyRetention(1);
        var composition=new TextComposition(InputManager.Current,source,"zhan");
        Action<RoutedEvent> send=ev=>source.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice,composition){RoutedEvent=ev});
        send(TextCompositionManager.PreviewTextInputStartEvent);source.Text="你好，我是康慧，今天我zhan";
        send(TextCompositionManager.PreviewTextInputUpdateEvent);Translate();
        await Task.Delay(510);
        if(!composing||debounce.IsEnabled||translating!=null||memory.Count!=0||draft!=null)throw new Exception("IME translated preedit");
        send(TextCompositionManager.PreviewTextInputEvent);source.Text="你好，我是康慧，今天我站在这里";await Task.Delay(60);
        if(composing||!debounce.IsEnabled)throw new Exception("commit did not schedule translation");Cancel();
        string style="自然流畅",model="Local test";
        Remember(source.Text,"First",Target,model,style,"文本",true);
        if(memory.Count!=0||draft==null)throw new Exception("preview leaked");
        source.AppendText("，");Cancel();if(draft!=null)throw new Exception("stale preview");
        var id=Remember(source.Text,"Second",Target,model,style,"文本");
        source.AppendText("首先要感谢");Cancel();Remember(source.Text,"Final",Target,model,style,"文本",true);CommitDraft();
        if(memory.Count!=1||memory[0].Id!=id||memory[0].Raw!=source.Text||memory[0].Versions.Count!=1)throw new Exception("merged editing");
        AddVersion(id,source.Text,"Improved","Second model",style,"润色");
        var item=memory[0];item.Star=true;
        if(item.Versions.Count!=2)throw new Exception("missing versions");
        source.Clear();Remember("Same input","One",Target,model,style,"文本");
        Remember("Same input","Two",Target,model,style,"划词");Remember("Same input","Three",Target,model,style,"截图");
        if(memory.Count!=4||store.Read(()=>{}).Any())throw new Exception("source isolation or session storage");
        Page(4);filter="收藏";SearchHistory();var list=Get<ListBox>("History");
        if(list.Items.Count!=1||((StackPanel)list.Items[0]).Tag!=item)throw new Exception("star filter");
        filter="全部";Get<TextBox>("HistoryQuery").Text="second MODEL";
        if(list.Items.Count!=1)throw new Exception("model search");
        OpenHistory(item,item.Versions[0],false);PinHistory(item,item.Versions[0]);await Task.Delay(80);
        if(translating!=null||debounce.IsEnabled||output.Text!="Improved"||pinned.Single().Body.Text!="Improved"||memory.Count!=4)throw new Exception("history restore triggered request");
        ClosePinned();Get<TextBox>("HistoryQuery").Clear();
        ApplyRetention(4);var restoredItems=store.Read(()=>{throw new Exception("decrypt");}).ToList();
        if(restoredItems.Count!=4||!restoredItems.Single(h=>h.Id==id).Star||restoredItems.Single(h=>h.Id==id).Versions.Count!=2)throw new Exception("disk roundtrip");
        var encrypted=File.ReadAllBytes(store.PathFor(id));if(Encoding.UTF8.GetString(encrypted).Contains("Improved"))throw new Exception("plaintext history");
        item.UtcTicks=DateTime.UtcNow.AddDays(-8).Ticks;store.Write(item);ApplyRetention(3);if(memory.Count!=4)throw new Exception("30 day expiry");
        protectFavorites=true;ApplyRetention(2);
        if(memory.Count!=4||!store.Read(()=>{}).Any(h=>h.Id==item.Id&&h.Star))throw new Exception("saved star expired");
        protectFavorites=false;ExpireHistory();if(memory.Count!=3||store.Read(()=>{}).Count()!=3)throw new Exception("7 day expiry");
        RemoveHistory(memory[0],memory[1]);if(memory.Count!=1||store.Read(()=>{}).Count()!=1)throw new Exception("batch deletion");
        ApplyRetention(1);if(store.Read(()=>{}).Any()||memory.Count!=1)throw new Exception("return to session");
        ApplyRetention(0);SetPair("","");if(memory.Count!=0)throw new Exception("disabled history retained");
    }
}
}
#endif
