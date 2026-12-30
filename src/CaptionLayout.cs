using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Yichuang {
// Cache the layout and the glyph outline separately. Repainting a hover or a fade
// must not reformat the text, and only the changing line needs new geometry.
internal sealed class CaptionText : FrameworkElement {
    internal string Text {get; private set;}
    internal int Stable {get; private set;}
    internal double NaturalWidth {get; private set;}
    FormattedText layout;
    Geometry outline;
    Pen stroke;
    double size,limit;
    bool smart,left;
    Brush ink;
    Typeface face;
    internal void Set(string value,double em,Typeface font,Brush color,int stable,bool alignLeft,bool balance,bool outlined){
        value=value??"";
        if(Text==value&&size==em&&face==font&&color==ink&&Stable==stable&&left==alignLeft&&smart==balance&&(stroke!=null)==outlined)return;
        Text=value;size=em;face=font;ink=color;Stable=stable;left=alignLeft;smart=balance;
        Visibility=value.Length==0?Visibility.Collapsed:Visibility.Visible;
        stroke=outlined?new Pen(new SolidColorBrush(Color.FromArgb(202,0,0,0)),Math.Min(3.8,em*.12)){LineJoin=PenLineJoin.Round}:null;
        outline=null;layout=null;limit=NaturalWidth=0;
        if(value.Length>0){
            layout=new FormattedText(value,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,font,em,color,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if(stable>=0&&stable<value.Length){
                var tail=color.Clone();tail.Opacity=.8;layout.SetForegroundBrush(tail,stable,value.Length-stable);
            }
            NaturalWidth=Math.Ceiling(layout.WidthIncludingTrailingWhitespace);
            layout.TextAlignment=alignLeft?TextAlignment.Left:TextAlignment.Center;
        }
        InvalidateMeasure();InvalidateVisual();
    }
    protected override Size MeasureOverride(Size available){
        if(layout==null)return new Size();
        double width=Math.Max(1,Math.Min(32000,available.Width));
        if(width!=limit){
            limit=width;outline=null;layout.MaxTextWidth=width;
            // WPF handles CJK punctuation and word boundaries. Balance completed
            // phrases without adding line breaks or moving the live draft prefix.
            if(smart&&NaturalWidth>width){
                double height=layout.Height;
                double low=NaturalWidth/Math.Ceiling(NaturalWidth/width),high=width;
                for(int i=0;i<5&&high-low>3;i++){
                    layout.MaxTextWidth=(low+high)/2;
                    if(layout.Height>height+.1)low=layout.MaxTextWidth;else high=layout.MaxTextWidth;
                }
                layout.MaxTextWidth=high;
            }
        }
        return new Size(width,Math.Ceiling(layout.Height));
    }
    protected override void OnRender(DrawingContext dc){
        if(layout==null)return;
        var at=new Point(left?0:(limit-layout.MaxTextWidth)/2,0);
        if(stroke!=null){
            if(outline==null)outline=layout.BuildGeometry(at);
            dc.DrawGeometry(null,stroke,outline);
        }
        dc.DrawText(layout,at);
    }
}
internal sealed class CaptionSurface {
    internal readonly CaptionText Original=new CaptionText(),Translated=new CaptionText(),Previous=new CaptionText{Opacity=.62};
    internal readonly Border Panel=new Border{CornerRadius=new CornerRadius(9),Padding=new Thickness(16,8,16,9)};
    internal readonly Viewbox View=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,VerticalAlignment=VerticalAlignment.Bottom};
    readonly StackPanel lines=new StackPanel();
    static readonly Brush sourceColor=new SolidColorBrush(Color.FromRgb(226,232,240));
    static readonly Brush[] colors={Brushes.White,Brushes.LightGoldenrodYellow,Brushes.LightBlue};
    static readonly Typeface[] regular=Faces(FontWeights.Normal),bold=Faces(FontWeights.SemiBold);
    static Typeface[] Faces(FontWeight weight){
        return Array.ConvertAll(new[]{"Segoe UI, Microsoft YaHei UI","Microsoft YaHei UI","SimSun"},name=>new Typeface(new FontFamily(name),FontStyles.Normal,weight,FontStretches.Normal));
    }
    internal CaptionSurface(){
        View.Child=Panel;Panel.Child=lines;
        lines.Effect=new DropShadowEffect{Color=Colors.Black,ShadowDepth=1.25,BlurRadius=3,Opacity=.76};
        lines.Children.Add(Previous);lines.Children.Add(Original);lines.Children.Add(Translated);
    }
    internal double Populate(Desktop.SpeechOptions s,string raw,string translation,string previous,int stable,bool final){
        int display=s.Mode==2?2:s.Display;
        bool rolling=s.Appearance==2,both=display==0;
        var first=s.Order==1?Translated:Original;
        if(lines.Children[1]!=first){lines.Children.Remove(first);lines.Children.Insert(1,first);}
        var color=colors[s.Color];
        Previous.Set(rolling?previous:null,Math.Min(display==2?s.OriginalSize:s.Size,21),regular[s.Font],display==2?sourceColor:color,-1,true,s.SmartWrap,s.Outline);
        Original.Set(display==1?null:raw,s.OriginalSize,regular[s.Font],sourceColor,-1,rolling,s.SmartWrap&&final,s.Outline);
        // Reserve the translation baseline before the first token arrives. This
        // keeps the source at the same screen Y without showing a placeholder.
        if(both&&string.IsNullOrEmpty(translation))translation="\u00A0";
        Translated.Set(display==2?null:translation,s.Size,bold[s.Font],color,stable,rolling,s.SmartWrap&&final,s.Outline);
        Previous.Margin=new Thickness(0,0,0,5);
        Original.Margin=new Thickness(0,both&&s.Order==1?3:0,0,both&&s.Order==0?3:0);
        var bg=Color.FromArgb(s.Plain?(byte)0:(byte)Math.Round(s.Alpha*255/100),16,17,20);
        if(Panel.Background==null||((SolidColorBrush)Panel.Background).Color!=bg)Panel.Background=new SolidColorBrush(bg);
        return 40+Math.Max(Previous.NaturalWidth,Math.Max(Original.NaturalWidth,Translated.NaturalWidth));
    }
}
}
