using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
namespace Yichuang {
public partial class Desktop {
    const int PageSize=30;
    string filter="全部";
    int historyPage;
    void SetupHistoryPage(){
        var list=Get<ListBox>("History");
        foreach(string name in new[]{"全部","文本","划词","截图","收藏"}){
            string key=name;
            Get<StackPanel>("HistoryFilters").Children.Add(HistoryAction(key,()=>{filter=key;historyPage=0;SearchHistory();}));
        }
        On("HistorySettings",()=>Page(5));
        On("PrevHistory",()=>{historyPage--;SearchHistory();});On("NextHistory",()=>{historyPage++;SearchHistory();});
        Get<TextBox>("HistoryQuery").TextChanged+=(s,e)=>{historyPage=0;SearchHistory();};
        On("FlushCache",()=>{engine.Clear();Status("已清理翻译缓存，历史记录已保留");});
        On("Forget",()=>{
            if(!ConfirmDialog("清空翻译历史","将删除所有常规翻译记录和收藏，不影响语音会话。此操作无法撤销。","清空历史",destructive:true))return;
            if(retention>=2)store.Clear();DiscardDraft();editId=null;memory.Clear();SearchHistory();Status("已清空常规历史，语音会话和翻译缓存已保留");
        });
        list.SelectionChanged+=(s,e)=>{
            int n=list.SelectedItems.Count;Btn("DeleteSelected").Content=n==0?"删除所选":"删除所选 ("+n+")";Btn("DeleteSelected").IsEnabled=n>0;
        };
        On("DeleteSelected",()=>DeleteHistory(list.SelectedItems.Cast<StackPanel>().Select(x=>(HistoryEntry)x.Tag).ToArray()));
        list.KeyDown+=(s,e)=>{
            if(e.Key==Key.Enter&&e.OriginalSource is ListBoxItem&&list.SelectedItems.Count==1){
                e.Handled=true;var row=(StackPanel)list.SelectedItem;OpenHistory((HistoryEntry)row.Tag,(HistoryVersion)row.DataContext,false);
            }
            if(e.Key==Key.Delete){e.Handled=true;Btn("DeleteSelected").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        };
    }
    void DeleteHistory(params HistoryEntry[] items){
        if(items.Length==0||!ConfirmDialog("删除翻译记录","将删除所选的 "+items.Length+" 条记录及其所有译文版本。此操作无法撤销。","删除",destructive:true))return;
        try{RemoveHistory(items);}finally{SearchHistory();}
    }
    void RemoveHistory(params HistoryEntry[] items){
        foreach(var h in items){
            if(retention>=2)store.Delete(h);
            if(draft!=null&&draft.Id==h.Id)DiscardDraft();
            memory.RemoveAll(x=>x.Id==h.Id);
        }
    }
    void SearchHistory(){
        var list=Get<ListBox>("History");string term=Get<TextBox>("HistoryQuery").Text.Trim();
        Get<TextBlock>("HistoryHint").Visibility=term.Length==0?Visibility.Visible:Visibility.Collapsed;
        foreach(Button b in Get<StackPanel>("HistoryFilters").Children){
            bool chosen=(string)b.Content==filter;
            b.SetResourceReference(Control.BackgroundProperty,chosen?"Selected":"MainSurface");
            b.SetResourceReference(Control.ForegroundProperty,chosen?"Accent":"Muted");
            b.FontWeight=chosen?FontWeights.SemiBold:FontWeights.Normal;
        }
        Func<string,bool> match=value=>value!=null&&value.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0;
        var hits=memory.Where(h=>(filter=="全部"||filter==h.Origin||filter=="收藏"&&h.Star)&&
            (term==""||match(h.Raw)||h.Versions.Any(v=>match(v.Value)||match(v.Model)||match(v.Style)))).ToList();
        historyPage=Math.Max(0,Math.Min(historyPage,(hits.Count-1)/PageSize));
        list.Items.Clear();DateTime last=DateTime.MinValue;
        foreach(var h in hits.Skip(historyPage*PageSize).Take(PageSize)){
            var time=new DateTime(h.UtcTicks,DateTimeKind.Utc).ToLocalTime();
            var selected=match(h.Raw)?h.Versions[0]:h.Versions.First(v=>match(v.Value)||match(v.Model)||match(v.Style));
            list.Items.Add(HistoryRow(h,time,time.Date!=last,selected));last=time.Date;
        }
        if(list.Items.Count>0)list.ScrollIntoView(list.Items[0]);
        Get<StackPanel>("HistoryPages").Visibility=hits.Count>PageSize?Visibility.Visible:Visibility.Collapsed;
        Btn("PrevHistory").IsEnabled=historyPage>0;Btn("NextHistory").IsEnabled=(historyPage+1)*PageSize<hits.Count;
        Label("HistoryCount",retentionNames[retention]+"     "+hits.Count+" 条"+(hits.Count>PageSize?"    第 "+(historyPage+1)+" 页":"")+"     双击打开，按 Ctrl 或 Shift 多选");
        Label("HistoryEmpty",memory.Count>0?"没有符合条件的翻译，试试其他关键词或来源。":retention==0?"翻译历史已关闭":"完成翻译后，记录会显示在这里。");
        Get<StackPanel>("EmptyHistoryPanel").Visibility=hits.Count==0?Visibility.Visible:Visibility.Collapsed;
        Btn("HistorySettings").Visibility=retention==0?Visibility.Visible:Visibility.Collapsed;
    }
    Button HistoryAction(string text,Action action){
        var b=ModelAction(text,action);b.Style=(Style)w.Resources["Flat"];b.MinHeight=30;b.FontSize=13;b.Padding=new Thickness(10,4,10,4);b.Margin=new Thickness(0,0,3,0);return b;
    }
    Button CopyHistory(string label,Func<string> text){
        Button b=null;b=HistoryAction(label,()=>{Clipboard.SetText(text());Copied(b,label);});return b;
    }
    void OpenHistory(HistoryEntry h,HistoryVersion v,bool translate){
        if(translate&&!AllowCloud(engine.Active,"全局翻译"))return;
        SetPair(h.Raw,v.Value,h.Language);mainVersions.Restore(h,v);editId=h.Id;restored=true;Page(0);
        if(translate)Translate(false,true);else Status("已打开历史译文 · "+v.Model+" · "+v.Style);
    }
    async void PinHistory(HistoryEntry h,HistoryVersion v){
        try{await ShowSelection(h.Raw,System.Windows.Forms.Cursor.Position,IntPtr.Zero,null,true,v.Value,PinMode.Content,null,h,v);}catch(Exception e){Error(e);}
    }
    TextBlock HistoryText(string value,string color,double size){
        var text=new TextBlock{Text=value,FontSize=size,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
        text.SetResourceReference(TextBlock.ForegroundProperty,color);return text;
    }
    StackPanel HistoryRow(HistoryEntry h,DateTime time,bool header,HistoryVersion selected){
        var row=new StackPanel{Background=Brushes.Transparent,Tag=h,Margin=new Thickness(5,0,5,0)};
        if(header){
            var day=HistoryText((time.Date==DateTime.Today?"今天    ":time.Date==DateTime.Today.AddDays(-1)?"昨天    ":"")+time.ToString("yyyy 年 M 月 d 日"),"Accent",13);
            day.FontWeight=FontWeights.SemiBold;day.Margin=new Thickness(0,4,0,7);row.Children.Add(day);
        }
        var top=new DockPanel();row.Children.Add(top);
        var tools=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(tools,Dock.Right);top.Children.Add(tools);
        var star=HistoryAction(h.Star?"★":"☆",()=>{
            if(h.Star&&protectFavorites&&(retention==2||retention==3)&&h.UtcTicks<DateTime.UtcNow.AddDays(retention==2?-7:-30).Ticks&&
                !ConfirmDialog("取消收藏","这条记录已过保存期限，取消收藏后会自动删除。","取消收藏并删除",destructive:true))return;
            h.Star=!h.Star;
            try{if(retention>=2)store.Write(h);}catch{h.Star=!h.Star;throw;}
            ExpireHistory();SearchHistory();
        });star.ToolTip=h.Star?"取消收藏":"收藏";star.FontSize=17;star.SetResourceReference(Control.ForegroundProperty,h.Star?"Accent":"Muted");tools.Children.Add(star);
        tools.Children.Add(CopyHistory("复制译文",()=>selected.Value));
        var meta=HistoryText("","Muted",12);top.Children.Add(meta);
        var raw=HistoryText("","Muted",14);raw.Margin=new Thickness(0,2,0,4);row.Children.Add(raw);
        var translation=HistoryText("","Ink",16);translation.Margin=new Thickness(0,0,0,7);row.Children.Add(translation);
        var more=new StackPanel{Visibility=Visibility.Collapsed};row.Children.Add(more);
        var versions=new WrapPanel();
        bool open=false;
        Action render=()=>{
            row.DataContext=selected;
            meta.Text=time.ToString("HH:mm")+"     "+h.Origin+"     自动 → "+Engine.Direction(h.Raw,h.Language)+"     "+selected.Model+"    /    "+selected.Style+"    "+selected.Kind;
            meta.ToolTip=meta.Text;
            foreach(Button b in versions.Children){
                bool active=(HistoryVersion)b.DataContext==selected;
                b.SetResourceReference(Control.BackgroundProperty,active?"Selected":"Paper");
                b.SetResourceReference(Control.ForegroundProperty,active?"Accent":"Muted");
            }
            raw.Text=open?h.Raw:h.Raw.Replace('\n',' ').Replace('\r',' ');
            translation.Text=open?selected.Value:selected.Value.Replace('\n',' ').Replace('\r',' ');
            raw.TextWrapping=translation.TextWrapping=open?TextWrapping.Wrap:TextWrapping.NoWrap;
            more.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        };
        string title=h.Versions.Count>1?h.Versions.Count+" 个版本":"展开";
        Button expand=null;expand=HistoryAction(title,()=>{open=!open;expand.Content=open?"收起":title;render();if(open)Reveal(more,false);});tools.Children.Add(expand);
        if(h.Versions.Count>1){
            more.Children.Add(versions);
            foreach(var item in h.Versions){
                var v=item;var button=HistoryAction(v.Kind+" · "+v.Style,()=>{selected=v;render();});button.ToolTip=v.Model;button.DataContext=v;versions.Children.Add(button);
            }
        }
        var actions=new WrapPanel{Margin=new Thickness(0,3,0,4)};more.Children.Add(actions);
        actions.Children.Add(CopyHistory("复制原文",()=>h.Raw));
        actions.Children.Add(HistoryAction("加入术语库",()=>QuickTerm(h.Raw,selected.Value,Engine.Direction(h.Raw,h.Language),null)));
        actions.Children.Add(HistoryAction("打开",()=>OpenHistory(h,selected,false)));
        actions.Children.Add(HistoryAction("重新翻译",()=>OpenHistory(h,selected,true)));
        actions.Children.Add(HistoryAction("固定译文",()=>PinHistory(h,selected)));
        actions.Children.Add(HistoryAction("删除",()=>DeleteHistory(h)));
        row.MouseLeftButtonDown+=(s,e)=>{if(e.ClickCount==2){e.Handled=true;OpenHistory(h,selected,false);}};
        var rule=new Border{Height=1,Margin=new Thickness(0,4,0,0)};rule.SetResourceReference(Border.BackgroundProperty,"Divider");row.Children.Add(rule);
        render();return row;
    }
}
}
