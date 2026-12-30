using System;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using D=System.Drawing;
using Forms=System.Windows.Forms;
namespace Yichuang {
public partial class Desktop {
    // Display hints only. Never reuse the sample, coordinates or inferred focus
    // as a snapshot, or as permission for OCR, replacement or undo.
    static bool OrbText(string sample){
        if(sample!=null)foreach(char ch in sample)
            if(!char.IsWhiteSpace(ch)&&!char.IsControl(ch)&&ch!='\u200b'&&ch!='\u200c'&&ch!='\u200d'&&ch!='\ufeff'&&ch!='\ufffc')return true;
        return false;
    }
    enum InkStatus { Empty, Text, Unknown, Blocked }
#if TESTING
    static bool EditorHasInk(InputProvider p){return InspectInk(p)==InkStatus.Text;}
#endif
    static InkStatus InspectInk(InputProvider p){
        // One code unit normally suffices. Look further only for leading
        // whitespace or an invisible editor placeholder, never the whole document.
        const int limit=96;
        var f=p.Field;
        if(f.NativeEdit!=IntPtr.Zero){
            IntPtr length;
            if(!NativeCurrent(f)||EditSend(f.NativeEdit,0x000E,IntPtr.Zero,IntPtr.Zero,2,100,out length)==IntPtr.Zero||length.ToInt64()<=0)return InkStatus.Empty;
            if(!NativeInk(f,1)&&(length.ToInt64()<=1||!NativeCurrent(f)||!NativeInk(f,limit)))return InkStatus.Empty;
            int start,end;
            if(EditSelection(f.NativeEdit,out start,out end))f.HasSuffix=end<length.ToInt64();
            return InkStatus.Text;
        }
        if(p.Editor!=null){
            int length;string text;
            if(!ReadableRenderer(Convert.ToInt32(p.Node.get_accState(0)),f.Suggestion))return InkStatus.Blocked;
            if(p.Editor.Length(out length)!=0||length<0)return InkStatus.Unknown;
            if(length==0)return InkStatus.Empty;
            if(p.Editor.Read(0,1,out text)!=0||string.IsNullOrEmpty(text))return InkStatus.Unknown;
            if(OrbText(text))return InkStatus.Text;
            if(length==1)return InkStatus.Empty;
            if(p.Editor.Read(0,Math.Min(limit,length),out text)!=0||string.IsNullOrEmpty(text))return InkStatus.Unknown;
            return OrbText(text)?InkStatus.Text:InkStatus.Empty;
        }
        // Never poll ValuePattern.Value: this interface returns the entire draft.
        if(p.Element.Current.IsPassword||!p.Element.Current.HasKeyboardFocus||p.Writer!=null&&p.Writer.Current.IsReadOnly)return InkStatus.Blocked;
        if(p.Range==null)return InkStatus.Unknown;
        var range=p.Range.DocumentRange;
        if(OrbText(range.GetText(1)))return InkStatus.Text;
        var sample=range.GetText(limit);
        if(string.IsNullOrEmpty(sample)&&range.CompareEndpoints(System.Windows.Automation.Text.TextPatternRangeEndpoint.Start,range,System.Windows.Automation.Text.TextPatternRangeEndpoint.End)!=0)return InkStatus.Unknown;
        return OrbText(sample)?InkStatus.Text:InkStatus.Empty;
    }
    static bool NativeInk(InputField field,int limit){
        var buffer=new StringBuilder(limit+1);IntPtr count;
        return EditRead(field.NativeEdit,EditGetText,(IntPtr)buffer.Capacity,buffer,2,100,out count)!=IntPtr.Zero&&
            count.ToInt64()==buffer.Length&&OrbText(buffer.ToString());
    }
    static InputField ProbeOrb(IntPtr front,InputPolicy policy,IntPtr orb,InputField prior){
        var p=InputProvider.Probe(front,policy);if(p==null)return null;
        var f=p.Field;
        if(!f.Manual){
            var ink=InspectInk(p);
            if(ink==InkStatus.Text){
                // A renderer can omit the caret extents between two layout passes.
                // Keep placement briefly, never evidence for a read or a write.
                int now=Environment.TickCount;
                if(!f.Caret.IsEmpty)f.OrbFocus=now;
                else if(prior!=null&&f.Same(prior)&&f.Bounds==prior.Bounds&&!prior.Caret.IsEmpty&&
                        unchecked((uint)(now-prior.OrbFocus))<=750){
                    f.Caret=prior.Caret;f.OrbFocus=prior.OrbFocus;f.HasSuffix=prior.HasSuffix;
                }
                return f;
            }
            if(ink==InkStatus.Empty){policy.OrbReason="未检测到非空白文字。";return null;}
            if(ink==InkStatus.Blocked){policy.OrbReason="无法核实输入焦点或可编辑状态。";return null;}
            policy.OrbReason="编辑器未提供可用的局部文字接口。";
        }
        if(policy.Mode==InputMode.Manual)return f;
        if(policy.VisualAllowed(f.App)&&(f.Painted==null||policy.Zones!=null&&policy.Zones.ContainsKey(f.App)))
            return ProbeVisual(f,policy,orb,prior);
        var target=f.Painted;
        if(target==null||!policy.Assist||GetForegroundWindow()!=front)return null;
        if(!target.Visible(target.Area,orb)){policy.OrbReason="微信输入区被遮挡。";return HoldOrb(prior,target,Environment.TickCount);}
        // A disabled Send button is a definite stop (including after sending).
        var area=target.Area;var corner=D.Rectangle.FromLTRB(area.Right-target.Px(134),area.Bottom-target.Px(51),area.Right,area.Bottom);
        if(!new DraftFrame(PaintedTarget.FramePixels(corner),corner.Width,target.Scale).HasSend()||GetForegroundWindow()!=front){policy.OrbReason="未确认微信发送按钮处于可用状态。";return null;}
        var before=OrbMask(orb,area);
        var frame=new DraftFrame(PaintedTarget.FramePixels(area),area.Width,target.Scale);
        var mask=OrbMask(orb,area);
        if(!before.IsEmpty)mask=mask.IsEmpty?before:D.Rectangle.Union(before,mask);
        if(!target.Same(PaintedTarget.Find(f)))return null;
        var candidate=ChatOrb(f,prior,frame,mask,Environment.TickCount);
        if(candidate==null)policy.OrbReason="未确认微信输入边界、文字行或光标。";
        return candidate;
    }
    static D.Rectangle OrbMask(IntPtr orb,D.Rectangle area){
        WindowBounds b;
        if(orb==IntPtr.Zero||!GetWindowRect(orb,out b))return D.Rectangle.Empty;
        var mask=D.Rectangle.FromLTRB(b.Left-area.X,b.Top-area.Y,b.Right-area.X,b.Bottom-area.Y);
        mask.Inflate(2,2);mask.Intersect(new D.Rectangle(D.Point.Empty,area.Size));
        return mask;
    }
    // Never extend the deadline with another missed sample. The prior field is
    // scoped to the same interaction by InputTick and is only a display hint.
    static InputField HoldOrb(InputField prior,PaintedTarget target,int now){
        return prior!=null&&target.Same(prior.Painted)&&unchecked((uint)(now-prior.OrbSeen))<=800?prior:null;
    }
    static bool SameOrbPoint(Rect a,Rect b){
        if(a.IsEmpty||b.IsEmpty)return a.IsEmpty&&b.IsEmpty;
        return Math.Abs(a.Right-b.Right)<4&&Math.Abs(a.Top-b.Top)<4&&Math.Abs(a.Bottom-b.Bottom)<4;
    }
    static InputField ChatOrb(InputField f,InputField prior,DraftFrame frame,D.Rectangle mask,int now){
        var target=f.Painted;var area=target.Area;
        if(!frame.HasSend())return null;
        D.Rectangle box,bar;
        var row=frame.OrbRow(mask,out box,out bar);
        // A verified empty composer is not the same as losing its border for a frame.
        if(row.IsEmpty)return box.IsEmpty?HoldOrb(prior,target,now):null;
        box.Offset(area.Location);row.Offset(area.Location);
        var composer=new Rect(box.X,box.Y,box.Width,box.Height);
        if(!f.Caret.IsEmpty&&!composer.Contains(f.Caret))return null;
        if(prior!=null&&(!target.Same(prior.Painted)||composer!=prior.OrbBounds))prior=null;
        var caret=f.Caret;
        if(!bar.IsEmpty){bar.Offset(area.Location);caret=new Rect(bar.X,bar.Y,bar.Width,bar.Height);}
        if(caret.IsEmpty&&(prior==null||unchecked((uint)(now-prior.OrbFocus))>1800))return null;
        f.OrbSeen=now;f.OrbFocus=caret.IsEmpty?prior.OrbFocus:now;f.OrbBounds=composer;
        // Glyphs such as 。 end well before their advance width. If we anchor
        // to ink alone, our own mask erases the caret on the very next tick.
        // Remember ink and placement separately across the off phase of a blink.
        var ink=new Rect(row.X,row.Y,row.Width,row.Height);
        bool stable=prior!=null&&SameOrbPoint(ink,prior.OrbInk);
        f.OrbInk=stable?prior.OrbInk:ink;
        double edge=row.Right;
        if(!caret.IsEmpty&&caret.Bottom>row.Top&&caret.Top<row.Bottom)
            edge=Math.Max(edge,caret.Right);
        else if(caret.IsEmpty&&!stable)edge+=target.Px(12);
        if(stable&&(caret.IsEmpty||edge<=prior.Caret.Right+3))f.Caret=prior.Caret;
        else f.Caret=new Rect(edge-1,row.Top,1,row.Height);
        f.HasSuffix=false;
        return f;
    }
    sealed partial class DraftFrame {
        // Find the bordered composer independently of the last mouse click.
        // The Send button alone is insufficient: attachments can enable it too.
        internal D.Rectangle OrbRow(D.Rectangle mask,out D.Rectangle box,out D.Rectangle caret){
            box=caret=D.Rectangle.Empty;
            if(Width<Px(200)||Height<Px(84)||!HasSend())return D.Rectangle.Empty;
            int bg=Pixels[(Height-Px(26))*Width+Width-Px(153)],right=Width-Px(20),bottom=-1,top=-1;
            for(int y=Height-1;y>=Height-Px(14);y--)if(Rule(y,right,bg)){bottom=y;break;}
            if(bottom<0)return D.Rectangle.Empty;
            for(int y=bottom-Px(78);y>=Math.Max(1,bottom-Px(240));y--){
                int edge=right;
                if(y>=mask.Top&&y<mask.Bottom&&mask.Right>=right-Px(120))edge=Math.Min(edge,mask.Left-Px(3));
                if(edge>=Px(121)&&Rule(y,edge,bg)){top=y;break;}
            }
            if(top<0)return D.Rectangle.Empty;
            // The bottom rule does not touch the left edge on rounded Qt frames.
            int left=-1,mid=(top+bottom)/2;
            for(int x=right-Px(170);x>=1;x--){
                if(!Different(bg,Pixels[mid*Width+x],14))continue;
                int hits=0,n=0;
                for(int y=top+Px(14);y<bottom-Px(14);y+=Px(3)){
                    if(mask.Contains(x,y)||mask.Contains(x+Px(3),y))continue;
                    if(Different(bg,Pixels[y*Width+x],14)&&!Different(bg,Pixels[y*Width+x+Px(3)],9))hits++;
                    if(++n-hits>3)break;
                }
                if(n>=10&&hits>=n*.92){left=x;break;}
            }
            if(left<1)return D.Rectangle.Empty;
            for(int x=left+Px(18);x<right;x+=Px(6))
                if((!mask.Contains(x,top)&&!Different(bg,Pixels[top*Width+x],14))||!Different(bg,Pixels[bottom*Width+x],14))return D.Rectangle.Empty;
            var bounds=D.Rectangle.FromLTRB(left+Px(6),top+Px(4),Width-Px(6),Height-Px(47));
            var last=D.Rectangle.Empty;int margin=Width,rows=0;
            // Ignore the orb itself even on compositors that include layered windows.
            mask.Intersect(bounds);
            for(int y=mask.Top;y<mask.Bottom;y++)for(int x=mask.Left;x<mask.Right;x++)Pixels[y*Width+x]=bg;
            for(int y=bounds.Top;y<bounds.Bottom;y++){
                int first=bounds.Right,end=0,n=0;
                for(int x=bounds.Left;x<bounds.Right;x++){
                    int i=y*Width+x,c=Pixels[i];if(!Different(bg,c,44))continue;
                    // Exclude a thin solid insertion bar, including on a blank line.
                    if(y+Px(12)<=bounds.Bottom&&(y==bounds.Top||Different(c,Pixels[i-Width],12))){
                        int h=1;while(y+h<bounds.Bottom&&!Different(c,Pixels[i+h*Width],12))h++;
                        if(h>=Px(12)&&h<=Px(36)){
                            int w=1;while(x+w<bounds.Right&&!Different(c,Pixels[i+w],12))w++;
                            bool green=Green(c)-Red(c)>45&&Green(c)-Blue(c)>18;
                            if(w<=Px(3)&&(green||h>=Px(18))){
                                if(green||caret.IsEmpty)caret=new D.Rectangle(x,y,w,h);
                                for(int j=0;j<h;j++)for(int k=0;k<w;k++)Pixels[i+j*Width+k]=bg;
                                x+=w-1;continue;
                            }
                        }
                    }
                    first=Math.Min(x,first);end=x+1;n++;
                }
                if(n==0)continue;
                if(n>Px(36)&&n>(end-first)*.88)return D.Rectangle.Empty;
                margin=Math.Min(margin,first);
                var stripe=D.Rectangle.FromLTRB(first,y,end,y+1);
                if(last.IsEmpty||y-last.Bottom>Px(2)){last=stripe;rows++;}
                else last=D.Rectangle.Union(last,stripe);
                if(last.Height>Px(34)||rows>12)return D.Rectangle.Empty;
            }
            if(!last.IsEmpty&&margin>left+Px(48))return D.Rectangle.Empty;
            box=bounds;
            if(last.IsEmpty)return D.Rectangle.Empty;
            // Advance past the covered edge when typing catches up to the orb.
            if(!mask.IsEmpty&&mask.Top<last.Bottom&&mask.Bottom>last.Top&&last.Right<=mask.Left&&mask.Left-last.Right<Px(4))last.Width+=Px(14);
            return last;
        }
    }
    static bool OrbNear(Window win){
        WindowBounds b;
        if(win.IsMouseOver||win.IsMouseCaptured)return true;
        if(!GetWindowRect(new WindowInteropHelper(win).Handle,out b))return false;
        var r=D.Rectangle.FromLTRB(b.Left,b.Top,b.Right,b.Bottom);r.Inflate(6,6);
        return r.Contains(Forms.Cursor.Position);
    }
    // Window.Left/Top are synchronized back from WM_MOVE. An animation on
    // those dependency properties can leave the HWND at an intermediate pixel.
    DispatcherTimer orbSlide;
    void StopOrbSlide(){if(orbSlide!=null)orbSlide.Stop();orbSlide=null;}
    void SlideOrb(Window win,Point pos){
        StopOrbSlide();
        var start=new Point(win.Left,win.Top);var clock=System.Diagnostics.Stopwatch.StartNew();
        var timer=orbSlide=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
        timer.Tick+=(s,e)=>{
            if(orbSlide!=timer||!win.IsVisible||OrbNear(win)){timer.Stop();return;}
            double t=Math.Min(1,clock.Elapsed.TotalMilliseconds/95);
            var p=start+(pos-start)*(t*(2-t));
            win.Left=p.X;win.Top=p.Y;
            if(t>=1)StopOrbSlide();
        };
        timer.Start();
    }
}
}
