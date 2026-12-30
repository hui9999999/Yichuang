using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
namespace Yichuang {
public partial class Desktop {
    TermBook book;
    string termError;
    bool termFlyout,reloadingTerms;
    int termPage;
    const int TermPageSize=10;
    readonly string termPath=Path.Combine(Bridge.Folder,"terms.json");
    void LoadTerms(string legacy){
        try{book=isolated?new TermBook():TermBook.Load(termPath,legacy);}
        catch(Exception ex){book=new TermBook();termError="术语库读取失败，已暂停写入。请检查 "+termPath+" 或从 .bak 恢复后重启。"+ex.Message;}
        engine.SetVocabulary(book);
    }
    void CommitTerms(TermBook draft,string showKey=null){
        if(termError!=null)throw new IOException(termError);
        if(fileJob!=null)throw new IOException("文件正在翻译，请在任务结束后再修改术语库。");
        if(isolated)draft.Validate();else draft.Save(termPath);
        engine.SetVocabulary(draft);book=draft;
        var saved=showKey==null?null:book.Entries.FirstOrDefault(x=>string.Equals(x.Key,showKey,StringComparison.OrdinalIgnoreCase));
        if(book.Entries.Count==0||saved!=null){
            reloadingTerms=true;
            if(saved==null||selectedTermGroup!=null&&selectedTermGroup!=saved.Group)selectedTermGroup=null;
            if(saved==null||TermFilter("TermLanguage")!=saved.Target)Get<ComboBox>("TermLanguage").SelectedIndex=0;
            if(saved==null||Get<ComboBox>("TermMode").SelectedIndex!=Array.IndexOf(TermBook.Modes,saved.Mode)+1)Get<ComboBox>("TermMode").SelectedIndex=0;
            if(saved==null||!saved.Enabled||book.Disabled.Contains(saved.Group))Get<CheckBox>("TermActive").IsChecked=false;
            Get<TextBox>("TermSearch").Clear();reloadingTerms=false;
        }
        ReloadGroups();RenderTerms(saved);Status("术语库已保存");
    }
    static readonly string[] TermModes={"根据上下文选择","优先使用我的译法","严格使用我的译法"};
    string selectedTermGroup;
    string CurrentGroup {get{return selectedTermGroup??"通用";}}
    string CurrentLanguage {get{return TermFilter("TermLanguage")??(Target==Engine.Languages[0]?"简体中文":Target);}}
    string TermFilter(string id){var c=Get<ComboBox>(id);return c.SelectedIndex>0?(string)c.SelectedItem:null;}
    void ReloadGroups(){
        if(!book.Groups.Contains(selectedTermGroup))selectedTermGroup=null;
        var panel=Get<WrapPanel>("TermGroups");panel.Children.Clear();
        var totals=book.Entries.GroupBy(e=>e.Group).ToDictionary(g=>g.Key,g=>g.Count());
        foreach(var item in new string[]{null}.Concat(book.Groups)){
            var name=item;int n;if(name==null)n=book.Entries.Count;else totals.TryGetValue(name,out n);
            var label=TermText((name??"全部")+"  "+n);label.MaxWidth=154;label.ClearValue(TextBlock.ForegroundProperty);
            var tab=new RadioButton{GroupName="termTabs",Style=(Style)w.Resources["Segment"],Content=label,IsChecked=selectedTermGroup==name,Margin=new Thickness(0,0,5,5)};
            if(book.Disabled.Contains(name)){tab.Opacity=.58;tab.ToolTip="分组已停用";}
            tab.Checked+=(o,e)=>{selectedTermGroup=name;termPage=0;RenderTerms();};panel.Children.Add(tab);
        }
        var add=HistoryAction("＋",()=>ManageGroups(true));add.ToolTip="新建分组";add.FontSize=17;add.Margin=new Thickness(0,0,0,5);panel.Children.Add(add);
    }
    ContextMenu TermMenu(){
        var menu=new ContextMenu{Style=(Style)w.Resources["PinMenu"],ItemContainerStyle=(Style)w.Resources["PinChoice"],MinWidth=138};
        menu.Resources.MergedDictionaries.Add(w.Resources);return menu;
    }
    void TermCommand(ContextMenu menu,string label,Action action){
        var item=new MenuItem{Header=label};item.Click+=(o,e)=>{try{action();}catch(Exception ex){Error(ex);}};menu.Items.Add(item);
    }
    static void OpenTermMenu(Button button,ContextMenu menu){
        menu.PlacementTarget=button;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;menu.IsOpen=true;
    }
    void SetupTermPage(){
        ReloadGroups();
        Get<ComboBox>("TermLanguage").ItemsSource=new[]{"全部目标语言"}.Concat(TermBook.Targets).ToArray();
        Get<ComboBox>("TermMode").ItemsSource=new[]{"全部匹配方式"}.Concat(TermModes).ToArray();
        Action reset=()=>{if(!reloadingTerms){termPage=0;RenderTerms();}};
        foreach(string id in new[]{"TermLanguage","TermMode"}){
            var c=Get<ComboBox>(id);c.SelectedIndex=0;PrepareMenu(c);c.SelectionChanged+=(o,e)=>reset();
        }
        Get<TextBox>("TermSearch").TextChanged+=(o,e)=>reset();Get<CheckBox>("TermActive").Click+=(o,e)=>reset();
        On("TermReset",()=>{reloadingTerms=true;Get<ComboBox>("TermLanguage").SelectedIndex=Get<ComboBox>("TermMode").SelectedIndex=0;Get<CheckBox>("TermActive").IsChecked=false;reloadingTerms=false;reset();});
        On("TermFilters",()=>{var bar=Get<WrapPanel>("TermFilterBar");bar.Visibility=bar.IsVisible?Visibility.Collapsed:Visibility.Visible;if(bar.IsVisible)Reveal(bar,false);});
        On("TermPrev",()=>{termPage--;RenderTerms();Get<ScrollViewer>("Page7").ScrollToTop();});
        On("TermNext",()=>{termPage++;RenderTerms();Get<ScrollViewer>("Page7").ScrollToTop();});
        foreach(string name in new[]{"FirstTerm","AddTerm"})On(name,()=>EditTerm(null,"","",CurrentLanguage,null,w));
        On("FirstImport",()=>TransferBook(true));
        foreach(string id in new[]{"TermMore","FirstMore"}){
            var b=Btn(id);var menu=b.ContextMenu=TermMenu();
            TermCommand(menu,"批量编辑",()=>EditFileTerms(null));TermCommand(menu,"管理分组",()=>ManageGroups());
            if(id=="TermMore"){TermCommand(menu,"从文件导入",()=>TransferBook(true));TermCommand(menu,"导出全部术语",()=>TransferBook(false));}
            On(id,()=>OpenTermMenu(b,menu));
        }
        var quick=AttachTermMenu(output,source,()=>Engine.Direction(source.Text,Target),()=>{if(AllowCloud(engine.Active,"术语重译"))Translate(false,true);},()=>translating==null&&!mainVersions.Pending);
        On("QuickTerm",quick);RenderTerms();
    }
    static TextBlock TermText(string value,bool muted=false){
        var label=new TextBlock{Text=value,FontSize=muted?12:14,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=value,VerticalAlignment=VerticalAlignment.Center};
        label.SetResourceReference(TextBlock.ForegroundProperty,muted?"Muted":"Ink");return label;
    }
    void RemoveTerm(TermEntry item){
        if(!ConfirmDialog("删除术语","确定删除「"+item.Word+"」和它的所有译法吗？","删除",destructive:true))return;
        var d=book.Copy();d.Entries.RemoveAt(book.Entries.IndexOf(item));CommitTerms(d);
    }
    static Grid TermColumns(){
        var grid=new Grid();foreach(int width in new[]{33,41,26})grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(width,GridUnitType.Star)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(40)});return grid;
    }
    static void TermCell(Grid grid,int column,FrameworkElement item){Grid.SetColumn(item,column);item.Margin=new Thickness(0,0,10,0);grid.Children.Add(item);}
    Border TermRow(TermEntry entry){
        bool off=book.Disabled.Contains(entry.Group);
        var grid=TermColumns();var row=new Border{Background=System.Windows.Media.Brushes.Transparent,CornerRadius=new CornerRadius(8),Padding=new Thickness(10,10,0,10),Child=grid,Cursor=Cursors.Hand,Focusable=true};
        var left=new StackPanel{VerticalAlignment=VerticalAlignment.Center};var word=TermText(entry.Word);word.FontWeight=FontWeights.SemiBold;left.Children.Add(word);
        var aliases=TermEntry.Parts(entry.Aliases);var sub=TermText(entry.Source+" → "+entry.Target+(aliases.Length>0?"  ·  "+aliases.Length+" 个别名":""),true);
        if(aliases.Length>0)sub.ToolTip=entry.Aliases;sub.Margin=new Thickness(0,3,0,0);left.Children.Add(sub);TermCell(grid,0,left);
        var meanings=TermText(string.Join("   /   ",entry.Senses.Take(3).Select(v=>v.Value))+(entry.Senses.Count>3?"   +"+(entry.Senses.Count-3):""));
        meanings.ToolTip=string.Join("\n",entry.Senses.Select(v=>v.Value+"  "+v.Context));TermCell(grid,1,meanings);
        var group=TermText(entry.Group+(off?" · 分组已停用":!entry.Enabled?" · 已停用":""),true);group.FontSize=13;group.ToolTip=group.Text+" · "+TermModes[Array.IndexOf(TermBook.Modes,entry.Mode)];TermCell(grid,2,group);
        if(off||!entry.Enabled)left.Opacity=meanings.Opacity=group.Opacity=.55;
        Action edit=()=>EditTerm(entry,"","",entry.Target,null,w);var menu=row.ContextMenu=TermMenu();
        TermCommand(menu,"编辑术语",edit);
        Action toggle=()=>{if(off){ManageGroups();return;}var d=book.Copy();d.Entries[book.Entries.IndexOf(entry)].Enabled=!entry.Enabled;CommitTerms(d);};
        TermCommand(menu,off?"管理停用的分组":entry.Enabled?"停用术语":"启用术语",toggle);
        TermCommand(menu,"删除术语",()=>RemoveTerm(entry));
        var tools=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed};
        Action<string,string,Action> tool=(symbol,hint,action)=>{var b=HistoryAction(symbol,action);b.FontFamily=new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");b.ToolTip=hint;b.Padding=new Thickness(6,3,6,3);b.Width=29;tools.Children.Add(b);};
        tool("\uE70F","编辑术语",edit);tool(off?"\uE8F1":entry.Enabled?"\uE769":"\uE768",off?"管理分组":entry.Enabled?"停用":"启用",toggle);tool("\uE74D","删除术语",()=>RemoveTerm(entry));TermCell(grid,2,tools);
        Button more=null;more=HistoryAction("\uE712",()=>OpenTermMenu(more,menu));more.FontFamily=new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");more.Padding=new Thickness(4);more.ToolTip="编辑、启停或删除";TermCell(grid,3,more);
        row.MouseEnter+=(o,e)=>{row.SetResourceReference(Border.BackgroundProperty,"Hover");group.Visibility=Visibility.Hidden;tools.Visibility=Visibility.Visible;};
        row.MouseLeave+=(o,e)=>{row.Background=System.Windows.Media.Brushes.Transparent;group.Visibility=Visibility.Visible;tools.Visibility=Visibility.Collapsed;};
        bool pressed=false;row.MouseLeftButtonDown+=(o,e)=>pressed=!more.IsMouseOver&&!tools.IsMouseOver;
        row.MouseLeftButtonUp+=(o,e)=>{if(pressed&&!more.IsMouseOver&&!tools.IsMouseOver){pressed=false;e.Handled=true;edit();}};
        row.MouseLeave+=(o,e)=>pressed=false;
        row.KeyDown+=(o,e)=>{if(e.Key==Key.Enter&&row.IsKeyboardFocused){e.Handled=true;edit();}};return row;
    }
    void RenderTerms(TermEntry saved=null){
        var rows=Get<StackPanel>("TermRows");rows.Children.Clear();
        bool empty=book.Entries.Count==0;
        Get<Border>("TermEmpty").Visibility=empty&&termError==null?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("TermLibrary").Visibility=empty?Visibility.Collapsed:Visibility.Visible;
        if(termError!=null){Label("TermError",termError);Get<TextBlock>("TermError").Visibility=Visibility.Visible;}
        if(empty)return;
        string q=Get<TextBox>("TermSearch").Text.Trim(),group=selectedTermGroup,lang=TermFilter("TermLanguage");
        int index=Get<ComboBox>("TermMode").SelectedIndex-1;string mode=index<0?null:TermBook.Modes[index];
        Get<TextBlock>("SearchTermHint").Visibility=q==""?Visibility.Visible:Visibility.Collapsed;
        bool active=Checked("TermActive");int filters=(active?1:0)+(mode==null?0:1)+(lang==null?0:1);Btn("TermFilters").Content=filters==0?"筛选":"筛选 · "+filters;
        Func<string,bool> match=x=>x.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0;
        var list=book.Entries.Where(e=>(group==null||group==e.Group)&&(lang==null||lang==e.Target)&&(mode==null||mode==e.Mode)&&(!active||e.Enabled&&!book.Disabled.Contains(e.Group))&&
            (q==""||match(e.Word)||match(e.Aliases)||match(e.Note)||match(e.Source)||e.Senses.Any(v=>match(v.Value)||match(v.Context)))).ToArray();
        if(saved!=null)termPage=Array.IndexOf(list,saved)/TermPageSize;
        int pages=Math.Max(1,(list.Length+TermPageSize-1)/TermPageSize);termPage=Math.Max(0,Math.Min(termPage,pages-1));
        Label("TermCount",list.Length==book.Entries.Count?"共 "+list.Length+" 条术语":"匹配 "+list.Length+" 条  /  共 "+book.Entries.Count+" 条");
        Label("TermNumber",(termPage+1)+" / "+pages);Btn("TermPrev").IsEnabled=termPage>0;Btn("TermNext").IsEnabled=termPage+1<pages;
        Get<StackPanel>("TermPager").Visibility=pages>1?Visibility.Visible:Visibility.Collapsed;
        if(list.Length==0){var none=TermText("没有匹配的术语，试试修改关键词或筛选条件。",true);none.Margin=new Thickness(10,22,0,22);rows.Children.Add(none);return;}
        var header=TermColumns();header.Margin=new Thickness(10,6,0,8);TermCell(header,0,TermText("原词",true));TermCell(header,1,TermText("译文",true));TermCell(header,2,TermText("分组",true));rows.Children.Add(header);
        foreach(var e in list.Skip(termPage*TermPageSize).Take(TermPageSize)){
            var rule=new Border{Height=1,Margin=new Thickness(10,0,10,0)};rule.SetResourceReference(Border.BackgroundProperty,"Divider");rows.Children.Add(rule);var row=TermRow(e);rows.Children.Add(row);
            if(saved==e)row.Dispatcher.BeginInvoke(new Action(()=>{if(row.IsVisible){row.BringIntoView();Reveal(row,false);}}));
        }
    }
    void TransferBook(bool import){
        const string filter="完整术语库 · JSON|*.json|电子表格 · CSV|*.csv|仅原词和译词 · TXT|*.txt";
        if(termError!=null)throw new IOException(termError);
        if(!import){var save=new SaveFileDialog{Filter=filter,FileName="个人术语库"};if(save.ShowDialog(w)!=true)return;
            var ext=Path.GetExtension(save.FileName).ToLowerInvariant();
            if(!new[]{".json",".csv",".txt"}.Contains(ext)||string.Equals(save.FileName,termPath,StringComparison.OrdinalIgnoreCase))throw new IOException("请另外选择 JSON、CSV 或 TXT 文件。");
            File.WriteAllText(save.FileName,book.Export(ext),new UTF8Encoding(true));Status("已导出全部术语");return;}
        var open=new OpenFileDialog{Filter="术语库|*.json;*.csv;*.txt|"+filter};if(open.ShowDialog(w)!=true)return;
        if(new FileInfo(open.FileName).Length>32*1024*1024)throw new IOException("请分批导入，每次不超过 32 MB。");
        var incoming=TermBook.Parse(File.ReadAllText(open.FileName,new UTF8Encoding(false,true)),Path.GetExtension(open.FileName).ToLowerInvariant(),CurrentGroup,CurrentLanguage);
        var d=book.Copy();int added=d.Merge(incoming);
        if(d.Encode()==book.Encode()){Status("没有新术语或可合并的内容");return;}
        if(ConfirmDialog("合并术语库","读取到 "+incoming.Entries.Count+" 条，新增 "+added+" 个译词。合并别名和语境，保留已有条目的默认译词与设置。\n两列 CSV 和 TXT 将归入「"+CurrentGroup+"」，译向"+CurrentLanguage+"。","确认导入")){CommitTerms(d);Status("已合并术语库");}
    }
}
}
