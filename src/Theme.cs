using System;
using System.Windows;
using System.Windows.Media;
using System.Runtime.InteropServices;
using System.Windows.Interop;
namespace Yichuang {
public partial class Desktop {
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int value,int size);
    bool dark;
    void TitleTheme(){
        var h=new WindowInteropHelper(w).Handle;
        if(h!=IntPtr.Zero){int flag=dark?1:0;DwmSetWindowAttribute(h,20,ref flag,4);}
    }
    void Theme(int choice){
        dark=choice==2||(choice==0&&Convert.ToInt32(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)??1)==0);
        Paint("Muted","#63738A","#ACBED3",false);
        Paint("Ink","#17253A","#E4EDF9",false);
        Paint("Edge","#D6DFE9","#3E4A58",false);
        Paint("InputEdge","#CAD6E2","#475A70",false);
        Paint("Accent","#2563EB","#8CC7FF",false);
        Paint("Hover","#102563EB","#433E5267",false);
        Paint("Selected","#172563EB","#394C63",false);
        Paint("Tint1","#E3F1FB","#182635",true);
        Paint("Tint2","#E5EEFB","#202B3A",true);
        Paint("Tint3","#EFEBFC","#302E43",true);
        Paint("MainSurface","#F5F7FA","#202429",false);
        Paint("Outline","#D7DFE9","#39414A",false);
        Paint("Divider","#E0E7F0","#39434D",false);
        Paint("HintColor","#748599","#A0B1C3",false);
        Paint("Paper","#FFFFFF","#292F36",false);
        Paint("SwitchOff","#CBD4E1","#526174",false);
        TitleTheme();UpdateTrayColors();
    }
    void Paint(string name,string day,string night,bool raw){
        var color=(Color)ColorConverter.ConvertFromString(dark?night:day);
        if(raw){w.Resources[name]=color;return;}
        var brush=new SolidColorBrush(color);brush.Freeze();
        w.Resources[name]=brush;
    }
}
}
