using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing=System.Drawing;
using Forms=System.Windows.Forms;
namespace Yichuang {
public partial class Desktop {
    enum CaptureAction { Cancel,Translate,Extract,Watch }
    sealed class ShotData {
        internal byte[] Bytes;
        internal Drawing.Rectangle Area;
        internal string Language;
        internal bool Extract;
    }
    static BitmapSource FreezeScreen(Drawing.Rectangle screen){
        using(var image=new Drawing.Bitmap(screen.Width,screen.Height,Drawing.Imaging.PixelFormat.Format32bppRgb)){
            using(var g=Drawing.Graphics.FromImage(image))g.CopyFromScreen(screen.Location,Drawing.Point.Empty,screen.Size);
            var pixels=image.LockBits(new Drawing.Rectangle(0,0,image.Width,image.Height),Drawing.Imaging.ImageLockMode.ReadOnly,image.PixelFormat);
            try{
                var source=BitmapSource.Create(image.Width,image.Height,96,96,PixelFormats.Bgr32,null,pixels.Scan0,pixels.Stride*image.Height,pixels.Stride);
                source.Freeze();return source;
            }finally{image.UnlockBits(pixels);}
        }
    }
    static byte[] CropShot(BitmapSource image,Drawing.Rectangle screen,Drawing.Rectangle area){
        var crop=new CroppedBitmap(image,new Int32Rect(area.X-screen.X,area.Y-screen.Y,area.Width,area.Height));
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(crop));
        using(var stream=new MemoryStream()){encoder.Save(stream);return stream.ToArray();}
    }
    static Drawing.Rectangle ResizeShot(Drawing.Rectangle bounds,Drawing.Rectangle box,Drawing.Point start,Drawing.Point end,int edges){
        int dx=end.X-start.X,dy=end.Y-start.Y;
        int x=Math.Max(bounds.Left,Math.Min(bounds.Right,end.X)),y=Math.Max(bounds.Top,Math.Min(bounds.Bottom,end.Y));
        if(edges==-1)return Drawing.Rectangle.FromLTRB(Math.Min(start.X,x),Math.Min(start.Y,y),Math.Max(start.X,x),Math.Max(start.Y,y));
        if(edges==0)return new Drawing.Rectangle(Math.Max(bounds.Left,Math.Min(bounds.Right-box.Width,box.X+dx)),Math.Max(bounds.Top,Math.Min(bounds.Bottom-box.Height,box.Y+dy)),box.Width,box.Height);
        return Drawing.Rectangle.FromLTRB((edges&1)!=0?Math.Min(x,box.Right-10):box.Left,(edges&2)!=0?Math.Min(y,box.Bottom-10):box.Top,
            (edges&4)!=0?Math.Max(x,box.Left+10):box.Right,(edges&8)!=0?Math.Max(y,box.Top+10):box.Bottom);
    }
    CaptureAction PickRegion(bool live,BitmapSource frozen,Drawing.Rectangle screen,out Drawing.Rectangle selected,bool inputOnly=false,bool rememberInput=false){
        var scale=CaptionScale();double sx=scale.M11,sy=scale.M22;
        var shade=new Window{AllowsTransparency=true,Topmost=true,WindowStyle=WindowStyle.None,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,Left=screen.X*sx,Top=screen.Y*sy,Width=screen.Width*sx,Height=screen.Height*sy,Background=Brushes.Black};
        // Region registration needs only coordinates. Do not freeze or OCR the application.
        if(rememberInput)shade.Background=Brushes.Transparent;
        var canvas=new Canvas{Background=rememberInput?(Brush)new SolidColorBrush(Color.FromArgb(1,0,0,0)):new ImageBrush(frozen){Stretch=Stretch.Fill},Cursor=Cursors.Cross};shade.Content=canvas;
        var hole=new RectangleGeometry();var mask=new System.Windows.Shapes.Path{IsHitTestVisible=false,Fill=new SolidColorBrush(Color.FromArgb(98,5,12,24)),Data=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(new Rect(0,0,shade.Width,shade.Height)),hole)};
        canvas.Children.Add(mask);
        var box=new Border{BorderBrush=Brushes.DeepSkyBlue,BorderThickness=new Thickness(2),Visibility=Visibility.Collapsed,IsHitTestVisible=false};canvas.Children.Add(box);
        var handles=Enumerable.Range(0,8).Select(i=>new Border{Width=8,Height=8,CornerRadius=new CornerRadius(2),BorderBrush=Brushes.DodgerBlue,BorderThickness=new Thickness(1),Background=Brushes.White,IsHitTestVisible=false,Visibility=Visibility.Collapsed}).ToArray();
        foreach(var marker in handles)canvas.Children.Add(marker);
        var label=new TextBlock{Foreground=Brushes.White,FontSize=13,Padding=new Thickness(8,4,8,4)};
        var tag=new Border{Child=label,Background=new SolidColorBrush(Color.FromRgb(23,30,44)),CornerRadius=new CornerRadius(5),IsHitTestVisible=false};canvas.Children.Add(tag);
        var glass=new Grid{Width=122,Height=82,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
        var lens=new ImageBrush(frozen){ViewboxUnits=BrushMappingMode.Absolute,Stretch=Stretch.Fill};
        glass.Background=lens;RenderOptions.SetBitmapScalingMode(glass,BitmapScalingMode.NearestNeighbor);
        glass.Children.Add(new Border{BorderBrush=Brushes.White,BorderThickness=new Thickness(2)});
        glass.Children.Add(new Border{Height=1,Background=Brushes.DeepSkyBlue});glass.Children.Add(new Border{Width=1,Background=Brushes.DeepSkyBlue});canvas.Children.Add(glass);
        var tools=new StackPanel{Orientation=Orientation.Horizontal,Cursor=Cursors.Arrow};
        var bar=new Border{Child=tools,Padding=new Thickness(4),CornerRadius=new CornerRadius(9),Background=new SolidColorBrush(Color.FromRgb(24,27,34)),Visibility=Visibility.Collapsed};canvas.Children.Add(bar);
        var action=CaptureAction.Cancel;var area=Drawing.Rectangle.Empty;var start=Drawing.Point.Empty;var saved=area;
        bool fine=inputOnly||screenOptions.Fine,drag=false;int edges=-1;
        Action<CaptureAction> done=next=>{action=next;shade.DialogResult=next!=CaptureAction.Cancel;};
        Action<string,CaptureAction> add=(title,id)=>{
            var b=new Button{Style=(Style)w.FindResource(id==(inputOnly?CaptureAction.Extract:live?CaptureAction.Watch:CaptureAction.Translate)?"Blue":"Flat"),Foreground=Brushes.White,Content=title,Padding=new Thickness(12,4,12,4),MinHeight=31};
            b.Click+=(o,e)=>done(id);tools.Children.Add(b);
        };
        if(inputOnly)add(rememberInput?"记住区域":"识别原文", CaptureAction.Extract);
        else{
            if(!live){add("提取文字",CaptureAction.Extract);add("翻译",CaptureAction.Translate);}
            add("固定区域",CaptureAction.Watch);
        }
        add("取消",CaptureAction.Cancel);
        Func<Drawing.Point,int> hit=p=>{
            if(!fine||area.Width<10||area.Height<10)return -1;
            int d=(int)Math.Ceiling(6/sx);var hot=area;hot.Inflate(d,d);if(!hot.Contains(p))return -1;
            return (Math.Abs(p.X-area.Left)<=d?1:Math.Abs(p.X-area.Right)<=d?4:0)|(Math.Abs(p.Y-area.Top)<=d?2:Math.Abs(p.Y-area.Bottom)<=d?8:0);
        };
        Action draw=()=>{
            var p=Forms.Cursor.Position;var bounds=Forms.Screen.FromPoint(p).Bounds;
#if TESTING
            if(isolated)bounds=screen;
#endif
            if(inputOnly){bounds=Drawing.Rectangle.Intersect(screen,bounds);if(bounds.IsEmpty)bounds=screen;}
            double l=(bounds.Left-screen.Left)*sx,t=(bounds.Top-screen.Top)*sy,r=l+bounds.Width*sx,b=t+bounds.Height*sy;
            double x=(p.X-screen.X)*sx,y=(p.Y-screen.Y)*sy;
            var rect=new Rect((area.X-screen.X)*sx,(area.Y-screen.Y)*sy,area.Width*sx,area.Height*sy);
            bool has=!area.IsEmpty,edit=fine&&has&&!drag;
            hole.Rect=has?rect:Rect.Empty;box.Visibility=has?Visibility.Visible:Visibility.Collapsed;
            Canvas.SetLeft(box,rect.Left);Canvas.SetTop(box,rect.Top);box.Width=rect.Width;box.Height=rect.Height;
            label.Text=has?area.Width+" × "+area.Height:(rememberInput?"只框文字区，避开工具栏":inputOnly?"框选输入框内的原文":live?"框选持续识别区域":"框选截图范围")+"   ·   Esc 取消";
            Canvas.SetLeft(tag,Math.Max(l,Math.Min(r-220,has?rect.Left:x+16)));Canvas.SetTop(tag,Math.Max(t,Math.Min(b-32,has?rect.Top-33:y+16)));
            for(int i=0;i<8;i++){
                int k=i<4?i:i+1;var m=handles[i];m.Visibility=edit?Visibility.Visible:Visibility.Collapsed;
                Canvas.SetLeft(m,rect.X+rect.Width*(k%3)*.5-4);Canvas.SetTop(m,rect.Y+rect.Height*(k/3)*.5-4);
            }
            bar.Visibility=edit?Visibility.Visible:Visibility.Collapsed;
            if(edit){
                bar.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));double width=bar.DesiredSize.Width;
                Canvas.SetLeft(bar,Math.Max(l,Math.Min(r-width,rect.Right-width)));Canvas.SetTop(bar,rect.Bottom+52<=b?rect.Bottom+9:Math.Max(t,rect.Top-50));
            }
            glass.Visibility=!rememberInput&&screenOptions.Loupe&&!edit?Visibility.Visible:Visibility.Collapsed;
            lens.Viewbox=new Rect(p.X-screen.X-15,p.Y-screen.Y-10,30,20);
            Canvas.SetLeft(glass,x+148<r?x+19:x-141);Canvas.SetTop(glass,y-100>t?y-100:y+51);
        };
        canvas.MouseLeftButtonDown+=(o,e)=>{
            if(bar.IsMouseOver)return;
            start=Forms.Cursor.Position;edges=hit(start);saved=area;drag=true;canvas.CaptureMouse();
            if(edges==-1)area=Drawing.Rectangle.Empty;draw();
        };
        canvas.MouseMove+=(o,e)=>{
            var p=Forms.Cursor.Position;
            if(drag)area=ResizeShot(screen,saved,start,p,edges);
            int edge=drag?edges:hit(p);
            canvas.Cursor=edge==-1?Cursors.Cross:edge==0?Cursors.SizeAll:edge==1||edge==4?Cursors.SizeWE:edge==2||edge==8?Cursors.SizeNS:edge==3||edge==12?Cursors.SizeNWSE:Cursors.SizeNESW;
            if(drag||area.IsEmpty)draw();
        };
        canvas.MouseLeftButtonUp+=(o,e)=>{
            if(!drag)return;drag=false;canvas.ReleaseMouseCapture();area=ResizeShot(screen,saved,start,Forms.Cursor.Position,edges);
            if(!ValidArea(area)){area=Drawing.Rectangle.Empty;draw();return;}
            if(!fine)done(live?CaptureAction.Watch:CaptureAction.Translate);else draw();
        };
        shade.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Escape)done(CaptureAction.Cancel);else if(e.Key==Key.Enter&&!drag&&ValidArea(area))done(inputOnly?CaptureAction.Extract:live?CaptureAction.Watch:CaptureAction.Translate);};
        shade.MouseRightButtonDown+=(o,e)=>done(CaptureAction.Cancel);
        draw();
#if TESTING
        if(isolated){
            shade.Opacity=0;shade.ShowActivated=false;shade.Show();area=new Drawing.Rectangle(screen.Left+100,screen.Top+100,screen.Width-200,screen.Height-290);
            draw();shade.UpdateLayout();SaveSelectionPreview(canvas,rememberInput?"input-zone-picker.png":inputOnly?"input-picker.png":"screen-picker.png");shade.Close();selected=area;return CaptureAction.Cancel;
        }
#endif
        shade.ShowDialog();selected=area;return action;
    }
    async void Capture(bool live,bool reselect=false){
        if(live&&region!=null&&!reselect){StopWatch();return;}
        if(selecting)return;
        if(live&&!WatchAllowed(watchStyle.Display))return;
        CancelSelection();if(popup!=null)popup.Close();
        bool visible=w.IsVisible;selecting=true;var oldRun=region;var oldOverlay=overlay;
        var cards=pinned.Where(c=>c.Window.IsVisible).ToArray();
        var voice=speechOverlay!=null&&speechOverlay.IsVisible?speechOverlay:null;
        double voiceOpacity=voice==null?0:voice.Opacity;
        Drawing.Rectangle area=Drawing.Rectangle.Empty;byte[] bytes=null;
        var action=CaptureAction.Cancel;
        try{
            if(oldRun!=null)CancelWatchRun();
            if(voice!=null)voice.Opacity=0;
            if(oldOverlay!=null)oldOverlay.Hide();
            if(watchHighlight!=null)watchHighlight.Hide();
            w.Hide();foreach(var card in cards)card.Window.Hide();
            await Task.Delay(100);if(quitting)return;
            var screen=Forms.SystemInformation.VirtualScreen;
            var frozen=FreezeScreen(screen);
            action=PickRegion(live,frozen,screen,out area);
            if(action==CaptureAction.Translate||action==CaptureAction.Extract)bytes=CropShot(frozen,screen,area);
            frozen=null;
        }catch(Exception ex){action=CaptureAction.Cancel;Notice("截图失败："+ex.Message);}
        finally{
            selecting=false;
            if(!quitting){
                if(voice!=null&&voice==speechOverlay)voice.Opacity=voiceOpacity;
                foreach(var card in cards)if(!card.Closed)card.Window.Show();
                if(oldRun!=null&&region==oldRun){if(oldOverlay!=null)oldOverlay.Show();RestartWatch();}
            }
        }
        if(quitting)return;
        if(action==CaptureAction.Cancel){if(visible)Show();return;}
        if(action==CaptureAction.Watch){
            if(reselect&&oldRun!=region)return;
            BeginWatch(area);return;
        }
        try{await ShowCapture(bytes,area,selectionVersion,action==CaptureAction.Extract);}
        catch(Exception ex){if(visible)Show();Notice(ex.Message);}
    }
    async Task ShowCapture(byte[] image,Drawing.Rectangle area,int version,bool extract=false){
        string language=Vision.Language;LocalOcr.Result result;
        try{result=await LocalOcr.Read(image,language,false,true,CancellationToken.None);}
        catch{if(version!=selectionVersion||quitting)return;throw;}
        if(version!=selectionVersion||quitting)return;
        var shot=new ShotData{Bytes=image,Area=area,Language=language,Extract=extract};
        await ShowSelection(Vision.JoinLines(result.Text),new Drawing.Point(area.Left,area.Bottom-1),IntPtr.Zero,quick:true,shotArea:area,review:!extract&&(result.Uncertain||result.Lines.Count==0),shot:shot);
    }
}
}
