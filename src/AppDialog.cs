using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
namespace Yichuang {
internal enum DialogChoice { Cancel, Primary, Secondary }
// Shared by the application and the lightweight installer. Never infer an
// affirmative choice from Window.DialogResult: closing must always cancel.
internal sealed class AppDialog {
    internal readonly Window Host;
    internal readonly Button Accept,Other,Cancel;
    DialogChoice choice;
    T Part<T>(string name) where T:FrameworkElement {return (T)Host.FindName(name);}
    static SolidColorBrush Frozen(byte r,byte g,byte b){var brush=new SolidColorBrush(Color.FromRgb(r,g,b));brush.Freeze();return brush;}
    internal AppDialog(Window owner,string title,string message,string action,Action<Window> style=null){
        using(var stream=typeof(AppDialog).Assembly.GetManifestResourceStream("AppDialog.xaml"))Host=(Window)XamlReader.Load(stream);
        if(style!=null)style(Host);else{
            Host.Resources["Paper"]=Brushes.White;
            Host.Resources["Ink"]=Frozen(23,37,58);
            Host.Resources["Muted"]=Frozen(99,115,138);
            Host.Resources["Edge"]=Frozen(214,223,233);
            Host.Resources["Accent"]=Frozen(37,99,235);
            Host.Resources["MainSurface"]=Frozen(245,247,250);
        }
        if(owner!=null&&owner.IsVisible&&owner.WindowState!=WindowState.Minimized){Host.Owner=owner;Host.FontFamily=owner.FontFamily;}
        else{Host.WindowStartupLocation=WindowStartupLocation.CenterScreen;Host.ShowInTaskbar=true;}
        Host.Title=title;Host.MaxWidth=SystemParameters.WorkArea.Width;Host.MaxHeight=SystemParameters.WorkArea.Height*.94;
        Part<TextBlock>("Heading").Text=title;
        Part<DockPanel>("Header").MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)Host.DragMove();};
        Part<Button>("Dismiss").Click+=(s,e)=>Host.Close();
        Host.KeyDown+=(s,e)=>{if(e.Key==Key.Escape&&!e.Handled){e.Handled=true;Host.Close();}};
        var text=Part<TextBlock>("Message");text.Text=message;if(string.IsNullOrEmpty(message))text.Visibility=Visibility.Collapsed;
        Accept=Part<Button>("AcceptAction");Cancel=Part<Button>("CancelAction");Other=Part<Button>("OtherAction");
        Accept.Content=action;Accept.Click+=(s,e)=>Finish(DialogChoice.Primary);Other.Click+=(s,e)=>Finish(DialogChoice.Secondary);
        Cancel.IsDefault=true;
        Host.Loaded+=(s,e)=>{if(Cancel.IsVisible||Accept.IsVisible)(Accept.IsDefault?Accept:Cancel).Focus();};
    }
    void Finish(DialogChoice value){choice=value;Host.DialogResult=true;}
    internal AppDialog Alternative(string text){Other.Content=text;Other.Visibility=Visibility.Visible;return this;}
    internal AppDialog SafeDefault(){Cancel.IsDefault=false;Accept.IsDefault=true;return this;}
    internal AppDialog Destructive(){Accept.Background=Accept.BorderBrush=Frozen(192,49,58);return this;}
    internal AppDialog Document(string file,string pages){
        Part<Border>("FilePanel").Visibility=Visibility.Visible;
        Part<TextBlock>("FileTitle").Text=file;Part<TextBlock>("FilePages").Text=pages;return this;
    }
    internal AppDialog Note(string note,string glyph="\uE946"){
        Part<DockPanel>("Footnote").Visibility=Visibility.Visible;
        Part<TextBlock>("NoteIcon").Text=glyph;Part<TextBlock>("NoteText").Text=note;return this;
    }
    internal Window Form(UIElement body,double width){
        Host.Width=width;Part<WrapPanel>("Actions").Children.Clear();
        Part<ScrollViewer>("Viewport").Content=body;return Host;
    }
    internal DialogChoice Show(){Host.ShowDialog();return choice;}
    internal void Inform(){Cancel.Visibility=Visibility.Collapsed;SafeDefault().Show();}
}
}
