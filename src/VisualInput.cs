using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using D=System.Drawing;
using Forms=System.Windows.Forms;
namespace Yichuang {
public partial class Desktop {
    // Only a named, user-enabled surface. Visual evidence is never write authority.
    sealed class VisualEditor {
        internal IntPtr Origin,Focus;
        internal int PidValue,Dpi;
        internal bool Custom;
        internal D.Rectangle Window,Area;
        internal static VisualEditor Find(InputField f,InputPolicy policy){
            if(!policy.VisualAllowed(f.App)||GetForegroundWindow()!=f.Origin||IsHungAppWindow(f.Origin))return null;
            var window=WindowArea(f.Origin);var focus=ActiveChild(f.Origin);if(focus==IntPtr.Zero)return null;
            int dpi=(int)GetDpiForWindow(f.Origin);if(dpi<96||dpi>384)return null;
            InputZone rule=null;D.Rectangle area;
            bool custom=policy.Zones!=null&&policy.Zones.TryGetValue(f.App,out rule);
            if(custom)area=rule.Resolve(SurfaceClass(f.Origin),window,dpi);
            else{
                if(!policy.Feishu||!FeishuApp(f.App)||window.Width<520*dpi/96||window.Height<320*dpi/96)return null;
                int h=Math.Min(window.Height/2,230*dpi/96);
                // Exclude the invisible resize margins of maximized windows.
                area=D.Rectangle.FromLTRB(window.Left+84*dpi/96,window.Bottom-h,window.Right-11*dpi/96,window.Bottom-11*dpi/96);
            }
            if(!InputZone.Fits(area,dpi)||!Forms.SystemInformation.VirtualScreen.Contains(area))return null;
            var t=new VisualEditor{Origin=f.Origin,Focus=focus,PidValue=f.Process,Window=window,Area=area,Dpi=dpi,Custom=custom};
            if(!f.Manual&&!f.Bounds.IntersectsWith(new Rect(area.X,area.Y,area.Width,area.Height)))return null;
            return t.Current()?t:null;
        }
        internal bool Same(VisualEditor t){return t!=null&&t.Origin==Origin&&t.Focus==Focus&&t.PidValue==PidValue&&t.Dpi==Dpi&&t.Custom==Custom&&t.Window==Window&&t.Area==Area;}
        internal bool Current(){
            return GetForegroundWindow()==Origin&&Pid(Origin)==PidValue&&IsWindowVisible(Origin)&&!IsIconic(Origin)&&
                ActiveChild(Origin)==Focus&&WindowArea(Origin)==Window&&GetDpiForWindow(Origin)==Dpi&&!NativePassword(Origin);
        }
        internal bool Visible(D.Rectangle area,IntPtr orb){
            if(!Area.Contains(area)||!Current())return false;
            for(int i=0;i<=6;i++)for(int j=0;j<=3;j++){
                var p=new D.Point(area.Left+i*(area.Width-1)/6,area.Top+j*(area.Height-1)/3);
                var hit=WindowFromPoint(p);
                if(hit==IntPtr.Zero||hit!=orb&&GetAncestor(hit,2)!=Origin)return false;
            }
            return true;
        }
        internal DraftFrame Sample(IntPtr orb){
            // First look for the two thin focus rules. Most Feishu windows need
            // only this one-column check, not a capture of the bottom strip.
            if(!Custom){
                var strip=new D.Rectangle(Area.Right-(136*Dpi+48)/96,Area.Top,1,Area.Height);
                if(!Visible(strip,orb)||!DraftFrame.HasBlueEdges(PaintedTarget.FramePixels(strip),Dpi))return null;
            }
            if(!Visible(Area,orb))return null;
            var frame=new DraftFrame(PaintedTarget.FramePixels(Area),Area.Width,Dpi);
            return Current()?frame:null;
        }
    }
    static IntPtr ActiveChild(IntPtr origin){
        uint pid;var info=new InputThreadInfo{Size=Marshal.SizeOf(typeof(InputThreadInfo))};
        if(!GetGUIThreadInfo(GetWindowThreadProcessId(origin,out pid),ref info)||info.Active!=origin||info.Focus==IntPtr.Zero||
            info.Move!=IntPtr.Zero||info.Menu!=IntPtr.Zero||info.Capture!=IntPtr.Zero||GetAncestor(info.Focus,2)!=origin)return IntPtr.Zero;
        return info.Focus;
    }
    sealed partial class DraftFrame {
        internal static bool HasBlueEdges(int[] column,int dpi){
            int bottom=-1;
            for(int y=column.Length-1;y>=0;y--)if(FocusBlue(column[y])){
                if(bottom<0)bottom=y;else if(bottom-y>=76*dpi/96)return true;
            }
            return false;
        }
        internal bool SameTextPixels(DraftFrame other,D.Rectangle box){
            if(other==null||other.Width!=Width||other.Height!=Height||other.Unit!=Unit||box.IsEmpty||!new D.Rectangle(0,0,Width,Height).Contains(box))return false;
            for(int y=box.Top;y<box.Bottom;y++)for(int x=box.Left;x<box.Right;x++){
                int i=y*Width+x;if(Different(Pixels[i],other.Pixels[i],10))return false;
            }
            return true;
        }
    }
    static InputField ProbeVisual(InputField field,InputPolicy policy,IntPtr orb,InputField prior){
        var target=VisualEditor.Find(field,policy);
        if(target==null){policy.OrbReason="输入区位置与前台焦点不匹配。";return null;}
        field.Visual=target;
        var mask=OrbMask(orb,target.Area);var frame=target.Sample(orb);
        if(frame==null){policy.OrbReason=target.Custom?"自定义输入区被遮挡或焦点已变化。":"未检测到完整的蓝色边框，或窗口底部被遮挡。";return null;}
        var after=OrbMask(orb,target.Area);
        if(!after.IsEmpty)mask=mask.IsEmpty?after:D.Rectangle.Union(mask,after);
        var result=VisualOrb(field,prior,frame,mask,Environment.TickCount,()=>{
            System.Threading.Thread.Sleep(55);
            return target.Current()?target.Sample(orb):null;
        });
        policy.OrbReason=result!=null?null:target.Custom?"未确认区域内的文字和光标。":"未确认输入框边界、发送按钮或稳定文字行。";
        return result;
    }
    // Click only. Re-probe the exact editor, remove the bubble, and recheck
    // the normalized pixels after recognition. No input injection or clipboard.
    static async Task<InputSnapshot> ReadVisual(InputField anchor,InputPolicy policy){
        var t=anchor.Visual;
        var source=InputProvider.Probe(anchor.Origin,policy);
        if(source==null||!t.Same(VisualEditor.Find(source.Field,policy)))return null;
        source.Field.Visual=t;
        if(!anchor.Same(source.Field))return null;
        var frame=t.Sample(IntPtr.Zero);if(frame==null)return null;
        var box=t.Custom?new D.Rectangle(0,0,frame.Width,frame.Height):frame.FeishuBounds();
        if(box.IsEmpty||ScreenRect(box,t.Area)!=anchor.OrbBounds)return null;
        D.Rectangle caret;var layout=frame.TextRows(box,D.Rectangle.Empty,out caret);
        if(layout==null||!t.Visible(ScreenBox(t.Area,box),IntPtr.Zero))return null;
        if(!NearText(caret,layout)&&unchecked((uint)(Environment.TickCount-anchor.OrbFocus))>1850){
            if(t.Custom)return null;
            await Task.Delay(55);
            var second=t.Sample(IntPtr.Zero);D.Rectangle secondBar;
            if(second==null||second.FeishuBounds()!=box||second.TextRows(box,D.Rectangle.Empty,out secondBar)==null||
                !frame.SameTextPixels(second,box))return null;
        }
        // A new draft must never inherit the old bubble's click.
        var last=ScreenRect(layout.Rows.Last(),t.Area);
        if(!SameOrbPoint(last,anchor.OrbInk))return null;
        var view=new DraftView{Ready=t.Current,Caret=caret};
        var text=await ReadDraftRows(view,frame,layout,RecognizeDraft,6000+layout.Rows.Count*1000);
        if(!t.Current())return null;
        var check=InputProvider.Probe(anchor.Origin,policy);
        if(check==null||!t.Same(VisualEditor.Find(check.Field,policy)))return null;
        check.Field.Visual=t;if(!anchor.Same(check.Field))return null;
        var after=t.Sample(IntPtr.Zero);
        if(after==null||!t.Custom&&after.FeishuBounds()!=box||after.TextRows(box,D.Rectangle.Empty,out caret)==null||
           !frame.SameTextPixels(after,box)||!t.Current())return null;
        var field=new InputField{Origin=anchor.Origin,Process=anchor.Process,App=anchor.App,Id=anchor.Id,Manual=true,
            Visual=t,Bounds=anchor.OrbBounds,Caret=anchor.Caret};
        if(!DraftExchange.Plain(text))return new InputSnapshot{Field=field,Text="",Hint="未识别到完整文字，请手动框选或粘贴。"};
        return new InputSnapshot{Field=field,Text=text,ReviewOnly=true,Hint="仅识别可见文字，请核对原文。译文可复制。",
            Diagnostic=(t.Custom?"自定义区域":"飞书输入区")+" · 本地识别 "+layout.Rows.Count+" 行 · 未授权写入"};
    }
    static D.Rectangle ScreenBox(D.Rectangle area,D.Rectangle box){box.Offset(area.Location);return box;}
}
}
