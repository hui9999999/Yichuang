using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
namespace Yichuang {
public partial class Desktop {
    Window fileNotice;
    // The report list also contains successful PDF diagnostics. Only actual export
    // counts and explicit review flags determine the notification state.
    internal sealed class FileOutcome {
        internal string Title,Detail,Folder;
        internal bool Attention;
        internal static FileOutcome From(int total,int saved,int skipped,int review,string output,bool cancelled){
            if(cancelled||total<1)return null;
            int failed=total-saved-skipped;
            var result=new FileOutcome{Attention=failed>0||review>0||skipped>0};
            result.Title=failed>0?(saved==0?"文件翻译失败":"部分文件翻译失败"):
                skipped==total?"文件已跳过":review>0?"译文已保存，建议核对":skipped>0?"部分文件已跳过":"文件翻译完成";
            result.Detail=skipped==total?"目标文件夹中已有同名文件，未覆盖原文件。":
                total==1&&failed>0?"未能保存译文，请在文件翻译页查看原因。":
                "已保存 "+saved+" 个文件"+(review>0?"（待核对 "+review+"）":"")+
                (skipped+failed>0?"\n"+string.Join("  ·  ",new[]{skipped>0?"跳过 "+skipped:null,failed>0?"失败 "+failed:null}.Where(s=>s!=null)):"");
            if(saved>0)result.Folder=Path.GetDirectoryName(output);
            return result;
        }
    }
    void NotifyFileOutcome(FileOutcome result){
        if(result==null||quitting)return;
        try{
            if(fileNotice!=null)fileNotice.Close();
            fileNotice=FileToast(result);fileNotice.Show();
        }catch(Exception){
            // A notification error must never change a successfully saved task.
            if(!quitting)Status(result.Title+" · "+result.Detail.Replace("\n"," · "),!result.Attention);
        }
    }
    Window FileToast(FileOutcome result){
        var toast=new Window{Title="译窗 · "+result.Title,Width=382,SizeToContent=SizeToContent.Height,
            WindowStyle=WindowStyle.None,AllowsTransparency=true,ResizeMode=ResizeMode.NoResize,Background=Brushes.Transparent,
            Topmost=true,ShowActivated=false,ShowInTaskbar=false,FontFamily=w.FontFamily,FontSize=14,UseLayoutRounding=true};
        StyleWindow(toast);
        var root=new Grid();toast.Content=root;
        var surface=new Border{Style=(Style)w.Resources["Sheet"],Padding=new Thickness(17,15,14,13),Margin=new Thickness(13)};
        var shadow=new Border{Margin=surface.Margin,CornerRadius=new CornerRadius(14),
            Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=13,ShadowDepth=2,Opacity=.22}};
        shadow.SetResourceReference(Border.BackgroundProperty,"Paper");
        root.Children.Add(shadow);
        root.Children.Add(surface);
        var row=new DockPanel();surface.Child=row;
        var icon=new TextBlock{Text=result.Attention?"\uE7BA":"\uE930",FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=22,Margin=new Thickness(0,1,12,0)};
        if(result.Attention)icon.Foreground=dark?Brushes.Gold:Brushes.DarkGoldenrod;else icon.SetResourceReference(TextBlock.ForegroundProperty,"Accent");
        row.Children.Add(icon);
        var close=new Button{Style=(Style)w.Resources["Flat"],Content="\uE711",FontFamily=icon.FontFamily,FontSize=12,MinHeight=28,Width=28,Height=28,Padding=new Thickness(0),VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(6,-3,-3,0),ToolTip="关闭通知"};
        System.Windows.Automation.AutomationProperties.SetName(close,"关闭通知");
        DockPanel.SetDock(close,Dock.Right);row.Children.Add(close);close.Click+=(s,e)=>toast.Close();
        var text=new StackPanel();row.Children.Add(text);
        text.Children.Add(new TextBlock{Text=result.Title,FontWeight=FontWeights.SemiBold,FontSize=16,TextWrapping=TextWrapping.Wrap});
        var detail=new TextBlock{Text=result.Detail,FontSize=13,LineHeight=20,Margin=new Thickness(0,5,0,1),TextWrapping=TextWrapping.Wrap};
        detail.SetResourceReference(TextBlock.ForegroundProperty,"Muted");text.Children.Add(detail);
        if(!string.IsNullOrEmpty(result.Folder)){
            var open=new Button{Content="打开文件夹",Tag="\uE8B7",Style=(Style)w.Resources["Flat"],HorizontalAlignment=HorizontalAlignment.Left,MinHeight=30,Padding=new Thickness(7,3,7,3),FontSize=13,Margin=new Thickness(-7,6,0,-3)};
            open.SetResourceReference(Control.ForegroundProperty,"Accent");text.Children.Add(open);
            open.Click+=(s,e)=>{
                try{
                    if(!Directory.Exists(result.Folder))throw new DirectoryNotFoundException();
                    Process.Start(new ProcessStartInfo(result.Folder){UseShellExecute=true});toast.Close();
                }catch(Exception){detail.Text="无法打开文件夹，请检查保存位置。";}
            };
        }
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(7)};
        timer.Tick+=(s,e)=>toast.Close();toast.MouseEnter+=(s,e)=>timer.Stop();toast.MouseLeave+=(s,e)=>timer.Start();
        var area=Forms.Screen.FromHandle(new WindowInteropHelper(w).Handle).WorkingArea;
        toast.SourceInitialized+=(s,e)=>{
            var handle=new WindowInteropHelper(toast).Handle;
            SetWindowLong(handle,-20,GetWindowLong(handle,-20)|0x08000000); // WS_EX_NOACTIVATE
        };
        toast.SizeChanged+=(s,e)=>{
            var scale=PresentationSource.FromVisual(toast).CompositionTarget.TransformFromDevice;
            toast.Left=Math.Max(area.Left*scale.M11,area.Right*scale.M11-toast.ActualWidth-6);
            toast.Top=Math.Max(area.Top*scale.M22,area.Bottom*scale.M22-toast.ActualHeight-6);
        };
        toast.Loaded+=(s,e)=>{Reveal(root);if(!toast.IsMouseOver)timer.Start();};
        toast.Closed+=(s,e)=>{timer.Stop();if(fileNotice==toast)fileNotice=null;};
        return toast;
    }
}
}
