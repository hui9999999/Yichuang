using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Yichuang {
public partial class Desktop {
    sealed class ShotTools {
        internal ShotData Shot;
        internal StackPanel Panel;
        internal ComboBox Language;
        internal Image Preview;
        internal TextBox Edit;
        internal TextBlock Hint;
        internal Button Open,Change,Submit,Retry,Copy;
        internal bool Reviewing;
        internal int Revision;
    }
    static BitmapImage ShotImage(byte[] data){
        var result=new BitmapImage();
        using(var stream=new MemoryStream(data)){
            result.BeginInit();result.CacheOption=BitmapCacheOption.OnLoad;result.StreamSource=stream;result.EndInit();result.Freeze();
        }
        return result;
    }
    void AddShotTools(TranslationCard card,DockPanel content){
        var tools=card.Tools=new ShotTools();
        var panel=tools.Panel=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(12,0,12,6)};
        DockPanel.SetDock(panel,Dock.Top);content.Children.Insert(content.Children.IndexOf(card.Reader),panel);
        var row=new WrapPanel();panel.Children.Add(row);
        Func<string,string,Action,Button> add=(label,hint,click)=>{
            var b=new Button{Content=label,ToolTip=hint,Style=(Style)w.FindResource("Flat"),FontSize=13,Padding=new Thickness(7,4,7,4),MinHeight=30};
            b.Click+=(o,e)=>click();row.Children.Add(b);return b;
        };
        tools.Open=add("截图","显示或收起原图",()=>{
            bool show=tools.Preview.Visibility!=Visibility.Visible;
            if(show&&tools.Preview.Source==null)tools.Preview.Source=ShotImage(tools.Shot.Bytes);
            tools.Preview.Visibility=show?Visibility.Visible:Visibility.Collapsed;tools.Open.Content=show?"收起图":"截图";FitShot(card);
        });
        tools.Change=add("校对","编辑识别文字、切换语言或重新识别",()=>{
            if(tools.Edit.IsVisible&&!tools.Reviewing){EditShot(card,null,null);return;}
            EditShot(card,card.Original.Text,"校正后再翻译，截图仅在本机识别。");
        });
        tools.Copy=add("复制原文","复制识别文字",()=>{
            try{Clipboard.SetText(tools.Edit.IsVisible?tools.Edit.Text:card.Original.Text);Copied(tools.Copy,"复制原文");}catch(Exception e){Error(e);}
        });
        add("重新框选","重新冻结画面并框选",()=>Capture(false));
        add("固定区域","持续识别截图所在位置",()=>{
            var area=tools.Shot.Area;if(selecting)return;
            if(card.Mode==PinMode.None)card.Window.Close();BeginWatch(area);
        });
        tools.Preview=new Image{MaxHeight=118,Stretch=Stretch.Uniform,Margin=new Thickness(3,5,3,5),Visibility=Visibility.Collapsed};panel.Children.Add(tools.Preview);
        var editor=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(4,3,4,0)};panel.Children.Add(editor);
        tools.Hint=new TextBlock{Style=(Style)w.FindResource("Note"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,6)};editor.Children.Add(tools.Hint);
        tools.Edit=new TextBox{TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,MinHeight=52,MaxHeight=100,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};editor.Children.Add(tools.Edit);
        var actions=new WrapPanel{Margin=new Thickness(0,7,0,0)};editor.Children.Add(actions);
        tools.Language=new ComboBox{Width=130,ItemsSource=Get<ComboBox>("Ocr").ItemsSource,ToolTip="仅用于当前截图"};PrepareMenu(tools.Language);actions.Children.Add(tools.Language);
        tools.Retry=new Button{Content="重新识别",Style=(Style)w.FindResource("Flat"),Margin=new Thickness(4,0,4,0)};actions.Children.Add(tools.Retry);
        tools.Submit=new Button{Content="翻译",Style=(Style)w.FindResource("Blue"),Padding=new Thickness(12,5,12,5)};actions.Children.Add(tools.Submit);
        tools.Retry.Click+=async(o,e)=>await RepeatOcr(card);
        tools.Submit.Click+=async(o,e)=>{
            string value=tools.Edit.Text.Trim();if(value.Length==0){tools.Hint.Text="请先输入文字，或重新识别。";return;}
            if(!Scene(ShotScene).Local&&tools.Submit.Content.ToString()!="云端翻译"){tools.Submit.Content="云端翻译";tools.Hint.Text="仅发送文字至 "+Scene(ShotScene).DisplayName+"，请确认。";return;}
            tools.Shot.Extract=false;
            await FillCard(card,value,Target,true,null,true,null,null,tools.Shot);
        };
    }
    void FitShot(TranslationCard card){
        if(card.Mode==PinMode.None)return;
        var t=card.Tools;var win=card.Window;
        win.MinHeight=(card.Alternatives.Comparing&&card.View==CardView.Both?310:250)+(t.Edit.IsVisible?188:0)+(t.Preview.IsVisible?130:0);
        if(win.IsVisible){var bounds=CaptionArea(System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(win).Handle));win.Top=Math.Max(bounds.Top,Math.Min(win.Top,bounds.Bottom-Math.Max(win.MinHeight,win.Height)));}
    }
    void EditShot(TranslationCard card,string text,string hint){
        var tools=card.Tools;tools.Revision++;bool open=text!=null;
        tools.Copy.Visibility=ShowIf(open);
        ((StackPanel)tools.Edit.Parent).Visibility=open?Visibility.Visible:Visibility.Collapsed;
        tools.Edit.Text=text??"";tools.Hint.Text=hint??"";tools.Change.Content=open?"取消":"校对";
        tools.Change.Visibility=tools.Reviewing?Visibility.Collapsed:Visibility.Visible;
        tools.Retry.IsEnabled=tools.Submit.IsEnabled=tools.Edit.IsEnabled=tools.Language.IsEnabled=true;
        tools.Submit.Content=Scene(ShotScene).Local?"翻译":"云端翻译";
        if(open){tools.Language.SelectedIndex=Math.Max(0,Array.IndexOf(Vision.Languages,tools.Shot.Language));tools.Edit.Focus();}
        FitShot(card);
    }
    async Task RepeatOcr(TranslationCard card){
        var t=card.Tools;int revision=++t.Revision;
        t.Retry.IsEnabled=t.Submit.IsEnabled=t.Edit.IsEnabled=t.Language.IsEnabled=false;t.Hint.Text="正在本机重新识别…";
        try{
            var shot=t.Shot;shot.Language=Vision.Languages[Math.Max(0,t.Language.SelectedIndex)];
            var result=await LocalOcr.Read(shot.Bytes,shot.Language,false,true,CancellationToken.None);
            if(card.Closed||revision!=t.Revision)return;
            if(result.Lines.Count>0)t.Edit.Text=Vision.JoinLines(result.Text);
            t.Hint.Text=result.Lines.Count==0?"未识别到文字，已保留上次内容。":result.Uncertain?"部分文字可能有误，请核对后再翻译。":"已重新识别，请确认文字。";
        }catch(Exception ex){if(!card.Closed&&revision==t.Revision)t.Hint.Text=ex.Message;}
        finally{if(revision==t.Revision)t.Retry.IsEnabled=t.Submit.IsEnabled=t.Edit.IsEnabled=t.Language.IsEnabled=true;}
    }
    void BindShot(TranslationCard card,ShotData shot,string raw,bool review){
        var t=card.Tools;t.Shot=shot;t.Reviewing=shot!=null&&(review||shot.Extract);
        t.Panel.Visibility=shot==null?Visibility.Collapsed:Visibility.Visible;
        t.Preview.Source=null;t.Preview.Visibility=Visibility.Collapsed;t.Open.Content="截图";
        if(shot!=null&&card.Mode==PinMode.None){
            var screen=System.Windows.Forms.Screen.FromRectangle(shot.Area);
            card.Window.MaxHeight=CaptionArea(screen).Height;
            card.ReaderLimit=Math.Max(90,Math.Min(275,card.Window.MaxHeight-365));
        }
        string hint=raw.Length==0?"未识别到文字，请换一种识别语言或重新框选。":review?"部分文字可能有误，请核对后再翻译。":"仅提取文字，尚未提交翻译。";
        EditShot(card,t.Reviewing?raw:null,hint);
    }
}
}
