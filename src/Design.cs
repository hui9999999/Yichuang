using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Threading.Tasks;
namespace Yichuang {
public partial class Desktop {
    bool Motion {get{return SystemParameters.ClientAreaAnimation&&!Checked("ReduceMotion");}}
    static void Animate(Animatable obj,DependencyProperty property,double from,double to,int ms){
        obj.BeginAnimation(property,new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
    }
    void Reveal(FrameworkElement element,bool slide=true){
        if(!Motion||!element.IsLoaded)return;
        element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0.35,1,TimeSpan.FromMilliseconds(130)){FillBehavior=FillBehavior.Stop});
        if(slide){var move=new TranslateTransform();element.RenderTransform=move;Animate(move,TranslateTransform.YProperty,5,0,155);}
    }
    static T Part<T>(Control c,string name) where T:class {return c.Template==null?null:c.Template.FindName(name,c) as T;}
    void AttachEffects(Window host){
        host.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((sender,e)=>{
            if(!Motion)return;
            var button=e.OriginalSource as Button;
            if(button!=null){button.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0.65,1,TimeSpan.FromMilliseconds(115)){FillBehavior=FillBehavior.Stop});return;}
            var check=e.OriginalSource as CheckBox;
            if(check!=null){var dot=Part<FrameworkElement>(check,"Knob");if(dot==null)return;
                var shift=new TranslateTransform();dot.RenderTransform=shift;Animate(shift,TranslateTransform.XProperty,check.IsChecked==true?-14:14,0,152);}
        }),true);

    }
    void StyleWindow(Window host){
        host.Resources.MergedDictionaries.Add(w.Resources);
        host.SetResourceReference(Control.ForegroundProperty,"Ink");
        AttachEffects(host);
        host.Closed+=(s,e)=>host.Resources.MergedDictionaries.Remove(w.Resources);
    }
    static readonly string[] languageNames={"中文与英语自动互译","简体中文","English","日本語","한국어","繁體中文","Français","Deutsch","Español","Русский","Italiano","Português"};
    static readonly string[] descriptions={"适合日常阅读与文章","保留原文用词和句式","注重叙述、节奏和语气","自然简洁的日常对话","保留专业术语、单位和代码","适合邮件和商务文件","使用模型管理中保存的要求"};
    static readonly string[] marks={"\uE8C1","\uE8A5","\uE70F","\uE8F2","\uE943","\uE821","\uE713"};
    // Hide containers, never filter the shared item source. The active model stays selected until explicit choice.
    List<ComboBoxItem> FilterMenu(ComboBox box,string term){
        var shown=new List<ComboBoxItem>();string previous="";
        bool languages=box==target||box.Name=="EditorTarget",styles=box.ItemsSource==Engine.Styles;
        for(int i=0;i<box.Items.Count;i++){
            var item=box.ItemContainerGenerator.ContainerFromIndex(i) as ComboBoxItem;if(item==null)continue;
            item.ApplyTemplate();var text=Part<TextBlock>(item,"Value");if(text==null)continue;
            string name=Convert.ToString(item.Content),detail="",badge="",group="";
            var m=item.Content as ModelProfile;
            if(m!=null){name=m.DisplayName;detail=m.Embedded!=null?"内置 · 离线翻译 · "+m.Embedded.Volume:m==ModelProfile.Builtin?"FastFlowLM · 本机运行":new Uri(m.Endpoint).Authority;badge=m.Local?"\uE7F8":"\uE753";group=m.Local?"本地模型":"云端模型";item.ToolTip=m.Label+" · "+m.Model;}
            if(styles&&i<marks.Length){badge=marks[i];detail=descriptions[i];}
            if(languages&&i<languageNames.Length){group=i==0?"":i<5?"常用语言":"更多语言";if(i>1)name+="    "+languageNames[i];}
            if((name+" "+detail+" "+group+(m==null?"":" "+m.Model)).IndexOf(term,StringComparison.OrdinalIgnoreCase)<0){item.Visibility=Visibility.Collapsed;continue;}
            shown.Add(item);item.Visibility=Visibility.Visible;text.Text=name;
            var subtitle=Part<TextBlock>(item,"Detail");subtitle.Text=detail;subtitle.Visibility=detail==""?Visibility.Collapsed:Visibility.Visible;
            var symbol=Part<TextBlock>(item,"Badge");symbol.Text=badge;symbol.Visibility=badge==""?Visibility.Collapsed:Visibility.Visible;
            var header=Part<TextBlock>(item,"GroupTitle");header.Text=group;header.Visibility=group==""||previous==group?Visibility.Collapsed:Visibility.Visible;previous=group;
        }
        Part<TextBlock>(box,"Empty").Visibility=shown.Count==0?Visibility.Visible:Visibility.Collapsed;
        return shown;
    }
    void TurnArrow(ComboBox box,bool expanded){
        var arrow=Part<FrameworkElement>(box,"Caret");if(arrow==null)return;
        var angle=new RotateTransform(expanded?180:0);arrow.RenderTransform=angle;
        if(Motion)Animate(angle,RotateTransform.AngleProperty,expanded?0:180,angle.Angle,138);
    }
    void PrepareMenu(ComboBox box){
        bool model=box.Name=="GlobalModel"||box.Name=="HubModel",language=box==target||box.Name=="EditorTarget";
        box.DropDownClosed+=(s,e)=>TurnArrow(box,false);
        box.DropDownOpened+=(s,e)=>{
            var fly=Part<Border>(box,"Flyout");if(fly==null)return;
            TurnArrow(box,true);
            fly.Width=Math.Min(450,Math.Max(box.ActualWidth,model?304:language?228:box.ItemsSource==Engine.Styles?253:190));
            var popup=Part<Popup>(box,"PART_Popup");popup.HorizontalOffset=model?box.ActualWidth-fly.Width-10:-10;
            var query=Part<TextBox>(box,"Query");var hint=Part<TextBlock>(box,"Placeholder");
            Part<StackPanel>(box,"Links").Visibility=model?Visibility.Visible:Visibility.Collapsed;
            Part<Grid>(box,"Search").Visibility=language||model&&box.Items.Count>5?Visibility.Visible:Visibility.Collapsed;
            hint.Text=language?"搜索语言…":"搜索模型…";
            if(query.Tag==null){
                query.Tag=true;
                query.TextChanged+=(a,b)=>{hint.Visibility=query.Text.Length==0?Visibility.Visible:Visibility.Collapsed;FilterMenu(box,query.Text.Trim());};
                query.PreviewKeyDown+=(a,b)=>{
                    if(b.Key==Key.Escape){b.Handled=true;box.IsDropDownOpen=false;box.Focus();return;}
                    if(b.Key!=Key.Enter&&b.Key!=Key.Down&&b.Key!=Key.Up)return;
                    b.Handled=true;var choices=FilterMenu(box,query.Text.Trim());if(choices.Count==0)return;
                    if(b.Key==Key.Enter){var chosen=choices[0].Content;box.IsDropDownOpen=false;box.SelectedItem=chosen;box.Focus();}
                    else (b.Key==Key.Down?choices.First():choices.Last()).Focus();
                };
                if(model){
                    Part<Button>(box,"Manage").Click+=(a,b)=>{box.IsDropDownOpen=false;Page(6);};
                    Part<Button>(box,"Create").Click+=(a,b)=>{box.IsDropDownOpen=false;Page(6);if(Get<Border>("ModelForm").Visibility!=Visibility.Visible)EditModel(null);};
                }
            }
            query.Clear();fly.UpdateLayout();FilterMenu(box,"");fly.UpdateLayout();Reveal(fly);
            box.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
                if(!box.IsDropDownOpen)return;FilterMenu(box,query.Text.Trim());
                if(query.IsVisible)query.Focus();else if(box.SelectedIndex>=0){var selected=box.ItemContainerGenerator.ContainerFromIndex(box.SelectedIndex) as FrameworkElement;if(selected!=null)selected.BringIntoView();}
            }));
        };
    }
    int currentPage;
    void SlideIndicator(int next){
        var previous=Get<RadioButton>("Nav"+currentPage);currentPage=next;
        var active=Get<RadioButton>("Nav"+next);if(!w.IsLoaded||!Motion||active==previous)return;
        var mark=Part<Border>(active,"Active");if(mark==null)return;
        var slide=new TranslateTransform();mark.RenderTransform=slide;
        Animate(slide,TranslateTransform.YProperty,previous.TranslatePoint(new Point(),active).Y,0,175);
    }
    void SetupDesign(Preferences p){
        Get<CheckBox>("ReduceMotion").IsChecked=p.ReduceMotion;Get<CheckBox>("IconPrompt").IsChecked=p.IconPrompt;
        AttachEffects(w);
        foreach(var id in new[]{"Target","EditorTarget","HubModel","GlobalModel","WritingStyle","Ocr","LocalStyle","ApiStyle","Provider","ModelId"})PrepareMenu(Get<ComboBox>(id));
        TextBlock.SetLineHeight(source,29);TextBlock.SetLineHeight(output,29);

        var drop=Get<Border>("Drop");drop.DragEnter+=(s,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop))drop.SetResourceReference(Border.BackgroundProperty,"Selected");};
        drop.DragLeave+=(s,e)=>drop.SetResourceReference(Border.BackgroundProperty,"Paper");drop.Drop+=(s,e)=>drop.SetResourceReference(Border.BackgroundProperty,"Paper");
        w.SizeChanged+=(s,e)=>{if(e.WidthChanged)FitTools();if(e.HeightChanged)for(int i=0;i<PageCount;i++)Get<RadioButton>("Nav"+i).Height=Math.Max(28,Math.Min(43,Math.Floor((w.ActualHeight-186)/PageCount)-4));};
    }
    void FitTools(){
        bool compact=!railCollapsed&&w.ActualWidth<880;
        foreach(string name in new[]{"Repair","Shot"})Btn(name).Tag=compact?null:name=="Repair"?"\uE8E4":"\uE722";
        Get<ComboBox>("GlobalModel").Width=compact?202:246;
        Get<ComboBox>("HubModel").Width=compact?220:294;
        foreach(string name in new[]{"QuickTerm","PinOutput","Copy","Paste","Clear"})Btn(name).Padding=compact?new Thickness(5,5,5,5):new Thickness(9,6,9,6);
    }
    void FoldRail(){
        railCollapsed=!railCollapsed;Get<ColumnDefinition>("Rail").Width=new GridLength(railCollapsed?70:175);
        Get<TextBlock>("Brand").Visibility=railCollapsed?Visibility.Collapsed:Visibility.Visible;
        Btn("Quit").Content=railCollapsed?"":"退出译窗";Btn("Quit").Padding=new Thickness(15,7,railCollapsed?6:15,7);
        for(int i=0;i<PageCount;i++){var item=Get<RadioButton>("Nav"+i);item.Width=railCollapsed?48:double.NaN;if(i<9)item.ToolTip=railCollapsed?item.Content:null;}
        FitTools();
    }
    void LoadingLine(bool active){
        var bar=Get<ProgressBar>("Working");bar.Visibility=active?Visibility.Visible:Visibility.Collapsed;bar.IsIndeterminate=active&&Motion;bar.Value=active?100:0;
    }
    async void Copied(Button button,string label){
        object originalTag=button.Tag;button.Content="已复制";button.Tag="\uE73E";await Task.Delay(1450);
        if((string)button.Content=="已复制"){button.Content=label;button.Tag=originalTag;}
    }
    AppDialog Prompt(Window owner,string title,string message,string action){
        var box=new AppDialog(owner??w,title,message,action,StyleWindow);
        box.Host.Loaded+=(o,e)=>Reveal((FrameworkElement)box.Host.Content);
        return box;
    }
    bool ConfirmDialog(string title,string message,string accept,Window owner=null,bool destructive=false){
        var box=Prompt(owner,title,message,accept);
        if(destructive)box.Destructive();
        return box.Show()==DialogChoice.Primary;
    }
}
}
