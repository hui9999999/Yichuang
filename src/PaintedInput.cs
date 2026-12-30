using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using D=System.Drawing;
using Forms=System.Windows.Forms;
namespace Yichuang {
public partial class Desktop {
    // An application profile only authorizes a probe. Never infer editability
    // from the process name, a mouse position or a rectangle alone.
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsHungAppWindow(IntPtr window);
    static string SurfaceClass(IntPtr h){var s=new StringBuilder(100);GetClassName(h,s,s.Capacity);return s.ToString();}
    sealed class PaintedTarget {
        internal IntPtr Root,Surface,Focus;
        internal int Process,Scale;
        internal D.Rectangle Bounds,Area,Header;
        internal static PaintedTarget Find(InputField f){
            if(f.App!="weixin"||f.Process<=0||GetForegroundWindow()!=f.Origin||Pid(f.Origin)!=f.Process||!IsWindowVisible(f.Origin)||IsIconic(f.Origin)||IsHungAppWindow(f.Origin))return null;
            WindowBounds r;
            if(!GetWindowRect(f.Origin,out r)||!WeChatWindow(f.App,SurfaceClass(f.Origin),r))return null;
            var panel=FindWindowEx(f.Origin,IntPtr.Zero,"MMUIRenderSubWindowHW",null);
            if(panel==IntPtr.Zero||!IsWindowVisible(panel)||!IsWindowEnabled(panel)||Pid(panel)!=f.Process||FindWindowEx(f.Origin,panel,"MMUIRenderSubWindowHW",null)!=IntPtr.Zero)return null;
            WindowBounds b;if(!GetWindowRect(panel,out b))return null;
            var bounds=D.Rectangle.FromLTRB(b.Left,b.Top,b.Right,b.Bottom);
            if(bounds.Width<.88*(r.Right-r.Left)||bounds.Height<.88*(r.Bottom-r.Top))return null;
            var info=new InputThreadInfo{Size=Marshal.SizeOf(typeof(InputThreadInfo))};uint pid;
            if(!GetGUIThreadInfo(GetWindowThreadProcessId(f.Origin,out pid),ref info)||info.Active!=f.Origin||info.Focus==IntPtr.Zero||info.Menu!=IntPtr.Zero||info.Move!=IntPtr.Zero||info.Capture!=IntPtr.Zero)return null;
            if(info.Focus!=f.Origin&&info.Focus!=panel){
                // Some Qt builds focus a tiny input-method proxy at the bottom right.
                WindowBounds p;if(GetAncestor(info.Focus,2)!=f.Origin||Pid(info.Focus)!=f.Process||SurfaceClass(info.Focus)!=SurfaceClass(f.Origin)||!GetWindowRect(info.Focus,out p)||p.Right-p.Left>3||p.Bottom-p.Top>3||Math.Abs(p.Right-b.Right)>4||Math.Abs(p.Bottom-b.Bottom)>4)return null;
            }
            int dpi;try{dpi=(int)GetDpiForWindow(f.Origin);}catch(EntryPointNotFoundException){return null;}
            if(dpi<96||dpi>384)return null;
            var t=new PaintedTarget{Root=f.Origin,Surface=panel,Focus=info.Focus,Process=f.Process,Bounds=bounds,Scale=dpi};
            int left=bounds.Left+t.Px(175);
            int height=Math.Min(bounds.Height/2,t.Px(275));
            t.Area=D.Rectangle.FromLTRB(left,bounds.Bottom-height,bounds.Right-t.Px(6),bounds.Bottom-t.Px(5));
            t.Header=new D.Rectangle(left,bounds.Top+t.Px(19),t.Area.Width-t.Px(145),t.Px(27));
            return t.Header.Width>t.Px(90)&&t.Area.Width*t.Area.Height<4000000?t:null;
        }
        internal int Px(int v){return (v*Scale+48)/96;}
        internal bool Same(PaintedTarget t){return t!=null&&Root==t.Root&&Surface==t.Surface&&Focus==t.Focus&&Process==t.Process&&Bounds==t.Bounds&&Scale==t.Scale;}
        internal bool Visible(D.Rectangle area,IntPtr orb=default(IntPtr)){
            if(!Forms.SystemInformation.VirtualScreen.Contains(area))return false;
            foreach(var x in new[]{area.Left+2,area.Left+area.Width/2,area.Right-3})foreach(var y in new[]{area.Top+2,area.Bottom-3}){
                var hit=WindowFromPoint(new D.Point(x,y));if(hit!=Surface&&hit!=Root&&(orb==IntPtr.Zero||hit!=orb))return false;
            }
            return true;
        }
        // No OCR, disk, window titles or background capture. Retain only a
        // short-lived change detector for the top strip while the preview is open.
        internal ulong Context(){
            if(!Visible(Header))return 0;
            var pixels=FramePixels(Header);ulong hash=1469598103934665603UL;
            unchecked{for(int i=0;i<pixels.Length;i++)hash=(hash^(uint)(pixels[i]&0xf8f8f8))*1099511628211UL;}
            return hash;
        }
        internal static int[] FramePixels(D.Rectangle area){
            using(var image=new D.Bitmap(area.Width,area.Height,D.Imaging.PixelFormat.Format32bppRgb)){
                using(var g=D.Graphics.FromImage(image))g.CopyFromScreen(area.Location,D.Point.Empty,area.Size);
                var data=image.LockBits(new D.Rectangle(D.Point.Empty,area.Size),D.Imaging.ImageLockMode.ReadOnly,D.Imaging.PixelFormat.Format32bppRgb);
                var pixels=new int[area.Width*area.Height];
                try{Marshal.Copy(data.Scan0,pixels,0,pixels.Length);}finally{image.UnlockBits(data);}
                return pixels;
            }
        }
    }
    // All coordinates below are relative to the bottom strip, in physical pixels.
    sealed partial class DraftFrame {
        internal readonly int[] Pixels;
        internal readonly int Width,Height,Unit;
        internal DraftFrame(int[] pixels,int width,int dpi){Pixels=pixels;Width=width;Height=pixels.Length/width;Unit=dpi;}
        internal int Px(int n){return (n*Unit+48)/96;}
        static int Red(int p){return (p>>16)&255;}
        static int Green(int p){return (p>>8)&255;}
        static int Blue(int p){return p&255;}
        static bool Different(int a,int b,int d){return Math.Abs(Red(a)-Red(b))>d||Math.Abs(Green(a)-Green(b))>d||Math.Abs(Blue(a)-Blue(b))>d;}
        // Require an enabled green Send affordance (filled or green lettering).
        internal bool HasSend(){
            int count=0,left=Width,top=Height,right=0,bottom=0;
            for(int y=Math.Max(0,Height-Px(51));y<Height;y++)for(int x=Math.Max(0,Width-Px(134));x<Width;x++){
                int c=Pixels[y*Width+x],g=Green(c);if(g<105||g-Red(c)<47||g-Blue(c)<19)continue;
                count++;left=Math.Min(x,left);right=Math.Max(x,right);top=Math.Min(y,top);bottom=Math.Max(y,bottom);
            }
            return count>=Px(24)&&right-left>=Px(13)&&bottom-top>=Px(7)&&bottom-top<=Px(43)&&right-left<=Px(124);
        }
        internal D.Rectangle Blink(DraftFrame b,D.Rectangle hint){
            if(b==null||b.Width!=Width||b.Height!=Height||!HasSend()||!b.HasSend())return D.Rectangle.Empty;
            int left=Width,top=Height,right=0,bottom=0,count=0;
            var box=new D.Rectangle(0,0,Width,Height-Px(41));
            if(!hint.IsEmpty)box.Intersect(hint);
            for(int y=box.Top;y<box.Bottom;y++)for(int x=box.Left;x<box.Right;x++){
                int i=y*Width+x;if(!Different(Pixels[i],b.Pixels[i],58))continue;
                left=Math.Min(left,x);right=Math.Max(right,x);top=Math.Min(top,y);bottom=Math.Max(bottom,y);count++;
                if(right-left>=Px(3)||bottom-top>Px(36))return D.Rectangle.Empty;
            }
            int h=bottom-top+1;
            if(h<Px(10)||count<h*.85||top<Px(4)||left<3||right>Width-4)return D.Rectangle.Empty;
            return new D.Rectangle(left,top,right-left+1,h);
        }
        internal int BlinkColor(DraftFrame other,D.Rectangle caret){
            // Use a single tone from the two blink frames, never a stored image.
            if(Height<Px(26)||Width<Px(153))return 0;
            int bg=Pixels[(Height-Px(26))*Width+Width-Px(153)];
            for(int y=caret.Top;y<caret.Bottom;y++)for(int x=caret.Left;x<caret.Right;x++){
                int i=y*Width+x;
                if(Different(Pixels[i],other.Pixels[i],58))return Different(Pixels[i],bg,58)?Pixels[i]:other.Pixels[i];
            }
            return bg;
        }
        static bool Highlight(int c){return Math.Max(Blue(c),Green(c))-Red(c)>22;}
        // Store only the evidence needed for this request. Ignore the blinking
        // caret, not the text next to it or the boundary of a highlighted range.
        internal sealed class Region {
            readonly D.Rectangle bounds,blink;
            readonly int width,height,unit;
            readonly int[] pixels;
            internal Region(DraftFrame frame,D.Rectangle rect,D.Rectangle caret){
                bounds=rect;blink=caret;width=frame.Width;height=frame.Height;unit=frame.Unit;
                pixels=new int[rect.Width*rect.Height];
                for(int y=0;y<rect.Height;y++)Array.Copy(frame.Pixels,(rect.Y+y)*width+rect.X,pixels,y*rect.Width,rect.Width);
            }
            internal bool Matches(DraftFrame next){
                if(next==null||next.Width!=width||next.Height!=height||next.Unit!=unit||!next.HasSend())return false;
                int i=0;
                for(int y=bounds.Top;y<bounds.Bottom;y++)for(int x=bounds.Left;x<bounds.Right;x++,i++)
                    if(!blink.Contains(x,y)&&Different(pixels[i],next.Pixels[y*width+x],10))return false;
                return true;
            }
        }

    }
}
}
