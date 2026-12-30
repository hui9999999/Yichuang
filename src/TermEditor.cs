using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
namespace Yichuang {
public partial class Desktop {
    TextBox TermInput(string text){return new TextBox{Text=text,AcceptsReturn=false,TextWrapping=TextWrapping.NoWrap,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};}
    ComboBox TermChoice(string[] values,string chosen){var c=new ComboBox{ItemsSource=values,SelectedItem=chosen};PrepareMenu(c);return c;}
    static void TermField(Panel panel,string title,Control input){
        var box=new StackPanel{Margin=new Thickness(0,0,10,10)};box.Children.Add(new TextBlock{Text=title,Margin=new Thickness(1,0,0,5),FontSize=13});box.Children.Add(input);panel.Children.Add(box);
    }
    TextBlock TermHelp(string text){return new TextBlock{Text=text,Style=(Style)w.Resources["Note"],TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10)};}
    // All glossary windows share an auto-sized shell. The footer stays outside
    // the scroll area, including on small monitors and when more senses are added.
    bool TermDialog(Window owner,string title,StackPanel fields,Action save,string accept="保存",Action remove=null,Action next=null,TextBox focus=null,double width=548){
        var host=new Window{Title="译窗 · "+title,ShowInTaskbar=false,FontFamily=w.FontFamily,FontSize=14,SizeToContent=SizeToContent.Height,
            ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=System.Windows.Media.Brushes.Transparent,UseLayoutRounding=true};
        bool owned=owner!=null&&owner.IsVisible&&owner.WindowState!=WindowState.Minimized;
        if(owned)host.Owner=owner;host.Topmost=!owned||owner.Topmost;StyleWindow(host);
        var area=SystemParameters.WorkArea;
        if(owned){
            var screen=System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(owner).Handle).WorkingArea;
            var scale=PresentationSource.FromVisual(owner).CompositionTarget.TransformFromDevice;
            area=new Rect(scale.Transform(new Point(screen.Left,screen.Top)),scale.Transform(new Point(screen.Right,screen.Bottom)));
        }
        host.MaxHeight=Math.Min(748,area.Height-12);host.Width=Math.Min(width,area.Width-12);
        double cx=area.Left+area.Width/2,cy=area.Top+area.Height/2;
        if(owned&&owner.WindowState==WindowState.Normal){cx=owner.Left+owner.ActualWidth/2;cy=owner.Top+owner.ActualHeight/2;}
        Func<double,double,double,double> clamp=(x,low,high)=>Math.Max(low,Math.Min(high,x));
        host.Left=clamp(cx-host.Width/2,area.Left,area.Right-host.Width);host.Top=area.Top;
        bool moved=false;
        host.SizeChanged+=(o,e)=>{if(e.HeightChanged)host.Top=clamp(moved?host.Top:cy-e.NewSize.Height/2,area.Top,area.Bottom-e.NewSize.Height);};
        var root=new DockPanel();var shell=new Border{Style=(Style)w.Resources["Sheet"],Child=root,Margin=new Thickness(14),Padding=new Thickness(22,16,14,18),Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=20,ShadowDepth=3,Opacity=.23}};
        var frame=new Grid();frame.Children.Add(shell);host.Content=frame;
        var head=new DockPanel{Margin=new Thickness(0,0,0,14),Background=System.Windows.Media.Brushes.Transparent};DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
        var close=HistoryAction("×",()=>host.Close());close.FontSize=19;close.Padding=new Thickness(8,1,8,1);close.ToolTip="关闭";DockPanel.SetDock(close,Dock.Right);head.Children.Add(close);
        head.Children.Add(new TextBlock{Text=title,FontSize=18,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        head.MouseLeftButtonDown+=(o,e)=>{if(e.LeftButton==MouseButtonState.Pressed){moved=true;host.DragMove();}};
        var footer=new StackPanel{Margin=new Thickness(0,14,8,0)};DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var error=TermHelp("");error.Visibility=Visibility.Collapsed;error.MaxHeight=68;footer.Children.Add(error);
        var buttons=new DockPanel();footer.Children.Add(buttons);
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=fields};root.Children.Add(scroll);
        Action<Action,bool> run=(action,again)=>{try{action();if(!again){host.DialogResult=action==save;return;}
            next();scroll.ScrollToTop();error.Text="已保存，继续添加下一条。";error.Visibility=Visibility.Visible;
        }catch(Exception ex){error.Text=ex.Message;error.ToolTip=ex.Message;error.Visibility=Visibility.Visible;}};
        var ok=new Button{Style=(Style)w.Resources["Blue"],Content=accept,MinWidth=82,IsDefault=focus!=null};ok.Click+=(o,e)=>run(save,false);DockPanel.SetDock(ok,Dock.Right);buttons.Children.Add(ok);
        if(next!=null){var more=new Button{Name="SaveAgain",Content="保存并继续",Margin=new Thickness(0,0,8,0)};more.Click+=(o,e)=>run(save,true);DockPanel.SetDock(more,Dock.Right);buttons.Children.Add(more);}
        var cancel=new Button{Content="取消",Style=(Style)w.Resources["Flat"],IsCancel=true,Margin=new Thickness(0,0,8,0)};DockPanel.SetDock(cancel,Dock.Right);buttons.Children.Add(cancel);
        if(remove!=null)buttons.Children.Add(HistoryAction("删除术语",()=>{if(ConfirmDialog("删除术语？","这条术语及其所有译法都将被删除，无法撤销。","删除术语",host,true))run(remove,false);}));
        buttons.Children.Add(new Border());
        if(focus!=null)host.Loaded+=(o,e)=>{focus.Focus();focus.SelectAll();};
#if TESTING
        if(isolated&&testTermDialog!=null){host.Opacity=0;host.ShowActivated=false;
            host.ContentRendered+=(o,a)=>{try{testTermDialog(host,fields,ok);}finally{if(host.IsVisible)host.Close();}};
        }
#endif
        bool prior=termFlyout;termFlyout=true;try{return host.ShowDialog()==true;}finally{termFlyout=prior;}
    }
    // A keyword is committed on Enter, a separator or focus loss. Keep the draft
    // current even when the user clicks Save without leaving the input first.
    FrameworkElement KeywordTags(Sense sense,int number){
        var panel=new WrapPanel{Margin=new Thickness(0,7,0,0)};
        var tags=TermEntry.Parts(sense.Context).ToList();var input=TermInput("");input.Name="Keyword"+number;input.Width=140;input.FontSize=13;input.Padding=new Thickness(8,4,8,4);
        var box=new Grid{Margin=new Thickness(0,0,0,4)};box.Children.Add(input);var hint=TermText("＋ 输入原文关键词",true);hint.IsHitTestVisible=false;hint.Margin=new Thickness(7,0,0,0);box.Children.Add(hint);
        Action sync=()=>{sense.Context=string.Join("、",TermEntry.Parts(string.Join("、",tags)+"、"+input.Text));hint.Visibility=input.Text==""?Visibility.Visible:Visibility.Collapsed;};
        Action draw=null;draw=()=>{
            panel.Children.Clear();
            foreach(var item in tags){var token=item;var chip=HistoryAction(token+"   ×",()=>{tags.Remove(token);sync();draw();});chip.ToolTip="移除关键词："+token;chip.Padding=new Thickness(9,3,9,3);chip.MinHeight=28;chip.Margin=new Thickness(0,0,6,4);chip.MaxWidth=205;
                chip.SetResourceReference(Control.BackgroundProperty,"Selected");chip.SetResourceReference(Control.ForegroundProperty,"Accent");panel.Children.Add(chip);}
            panel.Children.Add(box);
        };
        bool updating=false;
        Action commit=()=>{if(updating||string.IsNullOrWhiteSpace(input.Text))return;updating=true;
            bool focused=input.IsKeyboardFocused;tags=TermEntry.Parts(sense.Context).ToList();input.Clear();sync();draw();if(focused)input.Focus();updating=false;};
        input.TextChanged+=(o,e)=>{sync();if(input.Text.Length>0&&"|、，,;；".Contains(input.Text.Last()))commit();};
        input.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Enter){e.Handled=true;commit();}else if(e.Key==Key.Back&&input.Text==""&&tags.Count>0){tags.RemoveAt(tags.Count-1);sync();draw();input.Focus();e.Handled=true;}};
        input.LostKeyboardFocus+=(o,e)=>commit();draw();return panel;
    }
    static TermBook SingleTerm(TermEntry e){var one=new TermBook();if(e.Group!="通用")one.Groups.Add(e.Group);one.Entries.Add(e);one.Validate();return one;}
    void EditTerm(TermEntry previous,string raw,string translation,string language,Action refresh,Window owner,bool quick=false,bool pickSource=false,bool pickValue=false){
        bool add=previous==null;int previousIndex=add?-1:book.Entries.IndexOf(previous);
        var entry=add?new TermEntry{Group=quick?"通用":CurrentGroup,Target=language}:book.Copy().Entries[previousIndex];
        var form=new StackPanel();
        if(add){
            Func<string,bool> longText=x=>x.Length>72||x.Contains("\n")||x.Contains("\r");
            pickSource|=longText(raw);pickValue|=longText(translation);
            entry.Word=pickSource?"":raw.Trim();entry.Senses.Add(new Sense{Value=pickValue?"":translation.Trim()});
        }
        var word=TermInput(entry.Word);word.Name="WordInput";var alias=TermInput(entry.Aliases);var note=TermInput(entry.Note);
        var group=TermChoice(book.Groups.ToArray(),entry.Group);var from=TermChoice(TermBook.Sources,entry.Source);var to=TermChoice(TermBook.Targets,entry.Target);
        to.Name="TermDestination";
        // Follow automatic translation until the user explicitly picks a language.
        bool automatic=add&&!quick&&Target==Engine.Languages[0]&&TermFilter("TermLanguage")==null;
        bool detecting=false;
        to.SelectionChanged+=(o,e)=>{if(!detecting)automatic=false;};
        word.TextChanged+=(o,e)=>{if(automatic){detecting=true;to.SelectedItem=Engine.Direction(word.Text,Engine.Languages[0]);detecting=false;}};
        var pair=new Grid{Margin=new Thickness(0,0,8,0)};pair.ColumnDefinitions.Add(new ColumnDefinition());pair.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(38)});pair.ColumnDefinitions.Add(new ColumnDefinition());form.Children.Add(pair);
        var first=new StackPanel();first.Children.Add(new TextBlock{Text="原词",Margin=new Thickness(0,0,0,6)});first.Children.Add(word);pair.Children.Add(first);
        var arrow=TermText("→",true);arrow.FontSize=18;arrow.Margin=new Thickness(0,23,0,0);arrow.HorizontalAlignment=HorizontalAlignment.Center;Grid.SetColumn(arrow,1);pair.Children.Add(arrow);
        var simple=new StackPanel();simple.Children.Add(new TextBlock{Text="译文",Margin=new Thickness(0,0,0,6)});var value=TermInput("");value.Name="TranslationInput";simple.Children.Add(value);Grid.SetColumn(simple,2);pair.Children.Add(simple);
        value.TextChanged+=(o,e)=>entry.Senses[0].Value=value.Text;
        // A selection on only one side must never silently teach the entire opposite sentence.
        if(pickSource||pickValue){
            var snippets=new StackPanel();var context=new Expander{Header="选中下方片段，填入对应输入框",IsExpanded=true,Content=snippets,Margin=new Thickness(0,0,8,10)};
            Action<string,TextBox> reference=(text,field)=>{
                var box=new TextBox{Name=field==word?"PickSource":"PickTarget",Text=text,IsReadOnly=true,MaxHeight=74,Margin=new Thickness(0,2,0,5)};
                box.SelectionChanged+=(o,e)=>{if(box.SelectionLength>0&&!box.SelectedText.Contains("\n"))field.Text=box.SelectedText.Trim();};snippets.Children.Add(box);
            };
            if(pickSource)reference(raw,word);if(pickValue)reference(translation,value);form.Children.Insert(0,context);
        }
        var senses=new StackPanel{Margin=new Thickness(0,0,8,0)};form.Children.Add(senses);
        var options=new StackPanel();var advanced=new Expander{Name="AdvancedTerms",Header="更多设置",Content=options,Margin=new Thickness(0,4,0,0)};
        var extra=new StackPanel();var summary=new WrapPanel{Margin=new Thickness(0,8,0,0)};
        Action render=null;TextBox latest=null;
        render=()=>{
            bool many=entry.Senses.Count>1||entry.Senses[0].Context.Length>0;
            simple.Visibility=arrow.Visibility=many?Visibility.Collapsed:Visibility.Visible;Grid.SetColumnSpan(first,many?3:1);
            senses.Children.Clear();if(!many){value.Text=entry.Senses[0].Value;latest=value;return;}
            var guide=TermHelp("适用语境（可选） · 输入原文里可能一起出现的词，按回车添加。");guide.FontSize=12;guide.Margin=new Thickness(0,8,0,6);senses.Children.Add(guide);
            foreach(var item in entry.Senses){
                var v=item;var stack=new StackPanel();var tile=new Border{Child=stack,CornerRadius=new CornerRadius(10),Padding=new Thickness(10,9,8,6),Margin=new Thickness(0,0,0,7)};tile.SetResourceReference(Border.BackgroundProperty,"MainSurface");senses.Children.Add(tile);
                var row=new DockPanel();stack.Children.Add(row);bool primary=v==entry.Senses[0];
                if(entry.Senses.Count>1){var del=HistoryAction("×",()=>{entry.Senses.Remove(v);render();});del.ToolTip="移除此译法";del.FontSize=17;DockPanel.SetDock(del,Dock.Right);row.Children.Add(del);}
                var prefer=HistoryAction(primary?"★ 默认":"设为默认",()=>{entry.Senses.Remove(v);entry.Senses.Insert(0,v);render();word.BringIntoView();});prefer.Name="Prefer"+entry.Senses.IndexOf(v);prefer.IsEnabled=!primary;prefer.Width=82;prefer.Padding=new Thickness(3);if(primary)prefer.SetResourceReference(Control.ForegroundProperty,"Accent");DockPanel.SetDock(prefer,Dock.Right);row.Children.Add(prefer);
                var val=TermInput(v.Value);val.Name="Sense"+entry.Senses.IndexOf(v);latest=val;val.ToolTip="译文";val.TextChanged+=(o,e)=>v.Value=val.Text;row.Children.Add(val);stack.Children.Add(KeywordTags(v,entry.Senses.IndexOf(v)));
            }
        };render();
        var more=HistoryAction("＋ 添加其他译法",()=>{entry.Senses.Add(new Sense());render();latest.Focus();latest.BringIntoView();});more.Name="MoreMeanings";more.HorizontalAlignment=HorizontalAlignment.Left;more.SetResourceReference(Control.ForegroundProperty,"Accent");more.Margin=new Thickness(0,6,0,0);
        if(quick)extra.Children.Add(more);else form.Children.Add(more);
        form.Children.Add(summary);group.Width=132;group.ToolTip="分组";summary.Children.Add(group);
        var direction=HistoryAction("",()=>{advanced.IsExpanded=true;to.BringIntoView();to.Focus();});direction.Margin=new Thickness(6,0,0,0);direction.ToolTip="修改翻译方向";summary.Children.Add(direction);
        var warning=TermHelp("");warning.Margin=new Thickness(0,4,0,0);form.Children.Add(warning);
        Action update=()=>{
            direction.Content=from.SelectedItem+"  →  "+to.SelectedItem+"  ▾";
            string spelling=word.Text.Trim(),category=(string)group.SelectedItem,sourceName=(string)from.SelectedItem,targetName=(string)to.SelectedItem;
            var existing=add&&spelling.Length>0?book.Entries.FirstOrDefault(x=>x.Group==category&&x.Source==sourceName&&x.Target==targetName&&string.Equals(x.Word,spelling,StringComparison.OrdinalIgnoreCase)):null;
            warning.Text=book.Disabled.Contains((string)group.SelectedItem)?"此分组已停用，启用分组后才会生效。":existing==null?"":
                "原词已存在，保存将合并译法，保留原有默认译法和设置。"+(existing.Enabled?"":"此术语已停用。");
            warning.Visibility=warning.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        };
        word.TextChanged+=(o,e)=>update();
        group.SelectionChanged+=(o,e)=>update();from.SelectionChanged+=(o,e)=>update();to.SelectionChanged+=(o,e)=>update();update();
        var again=new CheckBox{Content="保存后重新翻译",Margin=new Thickness(0,10,0,0)};if(refresh!=null)form.Children.Add(again);
        advanced.SetResourceReference(Control.ForegroundProperty,"Ink");
        form.Children.Add(advanced);options.Children.Add(extra);
        var attrs=new UniformGrid{Columns=2,Margin=new Thickness(0,6,0,0)};options.Children.Add(attrs);TermField(attrs,"源语言",from);TermField(attrs,"目标语言",to);
        TermField(options,"别名 · 可用逗号分隔",alias);
        options.Children.Add(new TextBlock{Text="翻译方式",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,2,0,5)});
        var modes=new StackPanel();options.Children.Add(modes);
        string[] captions={"有多种译法时，根据语境推荐合适的译文。","优先推荐一种译法，适合专业术语。","检查译文，未采用时提示核对，适合指定名称。"};
        for(int i=0;i<TermModes.Length;i++){
            var text=new StackPanel();text.Children.Add(new TextBlock{Text=TermModes[i],FontWeight=FontWeights.SemiBold});text.Children.Add(TermText(captions[i],true));
            var choice=new RadioButton{GroupName="TermPolicy",Style=(Style)w.Resources["Segment"],Content=text,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,2,0,2),IsChecked=entry.Mode==TermBook.Modes[i]};
            int pos=i;choice.Checked+=(o,e)=>entry.Mode=TermBook.Modes[pos];modes.Children.Add(choice);
        }
        TermField(options,"备注 · 仅本地可见",note);var enabled=new CheckBox{Content="启用此术语",IsChecked=entry.Enabled};options.Children.Add(enabled);
        Func<TermBook> draft=()=>{
            entry.Word=word.Text.Trim();entry.Aliases=alias.Text;entry.Note=note.Text;entry.Enabled=enabled.IsChecked==true;
            entry.Group=(string)group.SelectedItem;entry.Source=(string)from.SelectedItem;entry.Target=(string)to.SelectedItem;
            if(entry.Word=="")throw new IOException("请填写原词。");if(entry.Senses.Any(v=>string.IsNullOrWhiteSpace(v.Value)))throw new IOException("请填写译文，或移除空白译法。");
            var d=book.Copy();var change=SingleTerm(entry).Copy();
            if(add)d.Merge(change);else{d.Entries[previousIndex]=change.Entries[0];d.Validate();}
            return d;
        };
        var preview=new StackPanel();var sample=TermInput("");sample.Name="SampleSentence";TermField(preview,"输入含原词的例句 · 只在本机匹配，不请求翻译",sample);
        var answer=TermHelp("");answer.Name="PreviewResult";var check=HistoryAction("查看匹配结果",()=>{
            try{
                if(string.IsNullOrWhiteSpace(sample.Text))throw new IOException("请先输入一条例句。");
                var d=draft();var active=d.Entries.Single(x=>string.Equals(x.Key,entry.Key,StringComparison.OrdinalIgnoreCase));
                if(!active.Enabled||d.Disabled.Contains(active.Group))throw new IOException("该术语或分组未启用。");
                var one=SingleTerm(active);var plan=new TermIndex(one).Resolve(sample.Text,active.Target);
                answer.Text=plan.Pairs.Count>0?"推荐译法："+plan.Pairs[0][1]:plan.Hints.Count>0?"语境不明确，翻译时会提供多个候选。":"未匹配，请检查原词、别名和源语言。";
            }catch(Exception ex){answer.Text=ex.Message;}
        });check.Name="CheckMeaning";check.HorizontalAlignment=HorizontalAlignment.Left;preview.Children.Add(check);preview.Children.Add(answer);
        var demo=new Expander{Name="TryTerm",Header="试一试这条术语",Content=preview};demo.SetResourceReference(Control.ForegroundProperty,"Ink");
        if(quick)options.Children.Add(demo);else form.Children.Add(demo);
        sample.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Enter){e.Handled=true;check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}};
        demo.Expanded+=(o,e)=>sample.Dispatcher.BeginInvoke(new Action(()=>{if(sample.IsVisible){sample.Focus();check.BringIntoView();}}));
        form.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((o,e)=>answer.Text=""));form.AddHandler(Selector.SelectionChangedEvent,new SelectionChangedEventHandler((o,e)=>answer.Text=""));
        form.AddHandler(ToggleButton.CheckedEvent,new RoutedEventHandler((o,e)=>answer.Text=""));
        form.AddHandler(ToggleButton.UncheckedEvent,new RoutedEventHandler((o,e)=>answer.Text=""));
        form.AddHandler(Button.ClickEvent,new RoutedEventHandler((o,e)=>{if(e.OriginalSource!=check&&e.OriginalSource is Button)answer.Text="";}));
        Action next=()=>{entry=new TermEntry{Mode=entry.Mode};entry.Senses.Add(new Sense());word.Clear();alias.Clear();note.Clear();enabled.IsChecked=true;sample.Clear();advanced.IsExpanded=demo.IsExpanded=false;render();word.Focus();};
        bool saved=TermDialog(owner,quick?"记住这个译法":add?"添加术语":"编辑术语",form,()=>{var d=draft();CommitTerms(d,quick?null:entry.Key);},"保存",add?null:(Action)(()=>{var d=book.Copy();d.Entries.RemoveAt(previousIndex);CommitTerms(d);}),add&&!quick?next:null,quick&&word.Text!=""?value:word,quick?474:548);
        if(saved&&refresh!=null&&again.IsChecked==true)refresh();
    }
    void ManageGroups(bool create=false){
        var draft=book.Copy();var form=new StackPanel();form.Children.Add(TermHelp("停用分组不会删除术语。仅可删除空分组；通用分组保留。"));
        var rows=new StackPanel();form.Children.Add(rows);
        Action<string> append=name=>{
            var row=new DockPanel{Tag=name,Margin=new Thickness(0,0,10,10)};rows.Children.Add(row);
            var enabled=new CheckBox{IsChecked=!draft.Disabled.Contains(name),Content="启用",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)};row.Children.Add(enabled);
            int count=draft.Entries.Count(e=>e.Group==name);
            var del=HistoryAction("删除",()=>rows.Children.Remove(row));del.IsEnabled=count==0&&name!="通用";DockPanel.SetDock(del,Dock.Right);row.Children.Add(del);
            var label=TermText(count+" 条",true);label.Margin=new Thickness(12,0,8,0);DockPanel.SetDock(label,Dock.Right);row.Children.Add(label);
            var text=TermInput(name);text.IsReadOnly=name=="通用";row.Children.Add(text);if(name==""){Action focus=()=>{text.Focus();text.BringIntoView();};if(text.IsLoaded)focus();else text.Loaded+=(o,e)=>focus();}
        };
        foreach(string g in draft.Groups)append(g);if(create)append("");
        form.Children.Add(HistoryAction("＋ 新建分组",()=>append("")));
        TermDialog(w,"管理分组",form,()=>{
            var d=book.Copy();d.Groups.Clear();d.Disabled.Clear();
            foreach(DockPanel row in rows.Children){string original=(string)row.Tag;string name=((TextBox)row.Children[3]).Text.Trim();d.Groups.Add(name);
                if(((CheckBox)row.Children[0]).IsChecked!=true)d.Disabled.Add(name);
                for(int i=0;i<d.Entries.Count;i++)if(book.Entries[i].Group==original)d.Entries[i].Group=name;
            }CommitTerms(d);
        });
    }
    static void ValidateFileTerms(string text){
        var parsed=TermBook.FromText(text,"通用","简体中文");
        if(parsed.Entries.Any(e=>e.Senses.Count>1))throw new IOException("请为每个原词指定唯一译法。");
    }
    void SetFileTerms(string path,string text){
        ValidateFileTerms(text);
        if(string.IsNullOrWhiteSpace(text))documentTerms.Remove(path);else documentTerms[path]=text;
        RefreshFileTerms(path);
    }
    void EditFileTerms(string path){
        string text="";if(path!=null)documentTerms.TryGetValue(path,out text);
        var form=new StackPanel();var group=TermChoice(book.Groups.ToArray(),CurrentGroup);var lang=TermChoice(TermBook.Targets,CurrentLanguage);
        var replace=new CheckBox{Content="编辑该分组和目标语言下的现有术语（源语言为自动）",Margin=new Thickness(0,0,0,8)};
        if(path==null){var fields=new UniformGrid{Columns=2};form.Children.Add(fields);TermField(fields,"分组",group);TermField(fields,"目标语言",lang);form.Children.Add(replace);}
        else form.Children.Add(TermHelp(Path.GetFileName(path)));
        form.Children.Add(TermHelp("每行一组 原词=译词，例如 bank=银行。"+(path==null?"默认追加；勾选编辑后以框内内容为准，首个译词为默认。":"仅用于这个文件，优先于本批共用和个人术语。每个原词限一种译法。")));
        var input=new TextBox{Text=text??"",Height=315,AcceptsReturn=true,Margin=new Thickness(0,0,10,0)};
        if(path!=null){
            var tools=new WrapPanel{Margin=new Thickness(0,0,0,6)};
            tools.Children.Add(FileAction("导入词库",()=>TransferTerms(true,input)));tools.Children.Add(FileAction("导出词库",()=>TransferTerms(false,input)));form.Children.Add(tools);
        }
        form.Children.Add(input);
        string buffer="";
        replace.Click+=(o,a)=>{
            bool edit=replace.IsChecked==true;group.IsEnabled=lang.IsEnabled=!edit;
            if(edit){buffer=input.Text;input.Text=string.Join(Environment.NewLine,book.Entries.Where(e=>e.Group==(string)group.SelectedItem&&e.Target==(string)lang.SelectedItem&&e.Source=="自动").SelectMany(e=>e.Senses.Select(v=>e.Word+"="+v.Value)));}
            else input.Text=buffer;
        };
        TermDialog(w,path==null?"批量编辑":"专属术语",form,()=>{
            if(path!=null){SetFileTerms(path,input.Text);return;}
            var parsed=TermBook.FromText(input.Text,(string)group.SelectedItem,(string)lang.SelectedItem);
            var d=book.Copy();
            if(replace.IsChecked==true){
                int removed=d.EditScope(parsed,(string)group.SelectedItem,(string)lang.SelectedItem);
                if(removed>0&&!ConfirmDialog("确认批量修改？","将移除或替换 "+removed+" 个译词及其语境。删除整个原词还会删除别名和备注。","应用修改",Window.GetWindow(input),true))throw new IOException("未保存，原有术语已保留。");
            }else d.Merge(parsed);
            CommitTerms(d);
        });
    }
    void QuickTerm(string raw,string value,string language,Action refresh){
        EditTerm(null,raw,value,language,refresh,w,true);
    }
    Action AttachTermMenu(TextBox result,TextBox original,Func<string> language,Action refresh,Func<bool> ready){
        Action add=()=>{
            if(!ready()||string.IsNullOrWhiteSpace(result.Text)||string.IsNullOrWhiteSpace(original.Text)){Status("请先完成翻译",false);return;}
            bool partOfSource=original.SelectionLength>0&&original.SelectionLength<original.Text.Length;
            bool partOfValue=result.SelectionLength>0&&result.SelectionLength<result.Text.Length;
            EditTerm(null,partOfSource?original.SelectedText:original.Text,partOfValue?result.SelectedText:result.Text,language(),refresh,Window.GetWindow(result),true,
                partOfValue&&!partOfSource&&original.SelectionLength==0,partOfSource&&!partOfValue&&result.SelectionLength==0);
        };
        var menu=TermMenu();var item=new MenuItem{Header="记住这个译法"};menu.Items.Add(item);item.Click+=(o,e)=>{try{add();}catch(Exception ex){Error(ex);}};
        menu.Items.Add(new MenuItem{Header="复制",Command=ApplicationCommands.Copy,CommandTarget=result});menu.Items.Add(new MenuItem{Header="全选",Command=ApplicationCommands.SelectAll,CommandTarget=result});
        menu.Opened+=(o,e)=>{item.IsEnabled=ready()&&result.Text.Length>0&&original.Text.Length>0;};result.ContextMenu=menu;return add;
    }
    async void RefreshCardTerms(TranslationCard card){await FillCard(card,card.Original.Text,card.Direction,true,null,card.Screenshot);}
}
}
