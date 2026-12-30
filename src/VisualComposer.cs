using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using D=System.Drawing;
namespace Yichuang {
public partial class Desktop {
    // This detector has no OCR, clipboard or automation dependencies. All coordinates
    // are relative to a single, bounded composer sample. Never feed the toolbar to OCR.
    sealed partial class DraftFrame {
        static bool FocusBlue(int c){return Blue(c)-Red(c)>=34&&Blue(c)-Green(c)>=21&&Green(c)>=Red(c)-8;}
        internal D.Rectangle FeishuBounds(){
            if(Width<Px(245)||Height<Px(90))return D.Rectangle.Empty;
            int anchor=Width-Px(136),bottom=-1,top=-1;
            for(int y=Height-1;y>=Math.Max(0,Height-Px(58));y--){
                if(BlueRule(y,anchor)){bottom=y;break;}
            }
            if(bottom<0)return D.Rectangle.Empty;
            for(int y=bottom-Px(76);y>=0;y--){
                if(BlueRule(y,anchor)&&!Different(Pixels[y*Width+anchor],Pixels[bottom*Width+anchor],24)){top=y;break;}
            }
            if(top<0)return D.Rectangle.Empty;
            int edge=Pixels[top*Width+anchor],left=-1,right=-1,mid=(top+bottom)/2;
            for(int x=Width-1;x>=Math.Max(anchor,Width-Px(70));x--){
                if(BlueEdge(x,mid,edge)){right=x;break;}
            }
            if(right<0)return D.Rectangle.Empty;
            for(int x=anchor-Px(80);x>=0;x--){
                if(BlueEdge(x,mid,edge)){left=x;break;}
            }
            if(left<0||right-left<Px(230))return D.Rectangle.Empty;
            for(int x=left+Px(34);x<right-Px(34);x+=Px(6)){
                if(Different(Pixels[top*Width+x],edge,16)||Different(Pixels[bottom*Width+x],edge,16))return D.Rectangle.Empty;
            }
            // A filled round send control with a contrasting shaft, not an empty prompt.
            int bg=Pixels[(top+Px(7))*Width+anchor],cx=right-Px(28),cy=bottom-Px(28);
            int fill=0,empty=0;
            for(int y=cy-Px(10);y<=cy+Px(10);y++)for(int x=cx-Px(10);x<=cx+Px(10);x++){
                if(Different(bg,Pixels[y*Width+x],95))fill++;else empty++;
            }
            if(fill<2*empty||empty<Px(6))return D.Rectangle.Empty;
            return D.Rectangle.FromLTRB(left+Px(11),top+Px(8),right-Px(11),bottom-Px(52));
        }
        bool BlueRule(int y,int x){
            int color=Pixels[y*Width+x];if(!FocusBlue(color))return false;
            for(int i=x-Px(56);i<x+Px(56);i+=Px(4))if(Different(color,Pixels[y*Width+i],12))return false;
            return true;
        }
        bool BlueEdge(int x,int y,int color){
            for(int j=y-Px(10);j<=y+Px(10);j+=Px(2))if(Different(Pixels[j*Width+x],color,16))return false;
            return true;
        }
        // Require a thin, isolated insertion bar next to actual glyphs. Remove
        // it and the orb mask before projecting rows so blink phases are stable.
        internal DraftLayout TextRows(D.Rectangle box,D.Rectangle mask,out D.Rectangle bar){
            bar=D.Rectangle.Empty;
            if(!InputZone.Fits(box,Unit)||!new D.Rectangle(0,0,Width,Height).Contains(box))return null;
            // A floating orb or a letter can cover a single background sample.
            var colors=new int[7];
            for(int i=0;i<colors.Length;i++)colors[i]=Pixels[(box.Top+1)*Width+box.Left+box.Width*(i+1)/8];
            Array.Sort(colors);int bg=colors[3];
            mask.Intersect(box);
            for(int y=mask.Top;y<mask.Bottom;y++)for(int x=mask.Left;x<mask.Right;x++)Pixels[y*Width+x]=bg;
            var layout=new DraftLayout{Bounds=box,Background=bg};var rows=layout.Rows;
            int min=Px(15),max=Px(36),dark=0;
            for(int y=box.Top;y<box.Bottom;y++){
                int first=box.Right,end=0,n=0;
                for(int x=box.Left;x<box.Right;x++){
                    int i=y*Width+x,c=Pixels[i];if(!Different(c,bg,46))continue;
                    if(y+min<=box.Bottom&&(y==box.Top||!Different(Pixels[i-Width],bg,46))&&Different(c,bg,105)){
                        int h=1;while(h<=max&&y+h<box.Bottom&&!Different(c,Pixels[i+h*Width],13))h++;
                        if(h>=min&&h<=max){
                            int w=1;while(x+w<box.Right&&!Different(c,Pixels[i+w],18))w++;
                            if(w<=Px(2)&&x>box.Left&&x+w<box.Right){
                                bool clear=true;int leftInk=0,rightInk=0;
                                for(int j=0;j<h&&clear;j++){
                                    int at=i+j*Width;
                                    if(Different(Pixels[at-1],bg,50))leftInk++;
                                    if(Different(Pixels[at+w],bg,50))rightInk++;
                                    clear=!Different(Pixels[at+w-1],c,16);
                                }
                                if(clear&&leftInk+rightInk<=h/5){
                                    if(bar.IsEmpty||h>bar.Height)bar=new D.Rectangle(x,y,w,h);
                                    for(int j=0;j<h;j++)for(int k=0;k<w;k++)Pixels[i+j*Width+k]=bg;
                                    x+=w-1;continue;
                                }
                            }
                        }
                    }
                    if(Different(c,bg,110))dark++;
                    first=Math.Min(first,x);end=x+1;n++;
                }
                if(n==0)continue;
                if(n>Px(38)&&n>(end-first)*.87)return null;
                var stripe=D.Rectangle.FromLTRB(first,y,end,y+1);int last=rows.Count-1;
                if(last<0||y-rows[last].Bottom>Px(3))rows.Add(stripe);else rows[last]=D.Rectangle.Union(rows[last],stripe);
                if(rows.Count>14||rows[rows.Count-1].Height>Px(38))return null;
            }
            if(rows.Count==0||dark<Px(4)||rows.Any(r=>r.Width<Px(2)||r.Height<Px(3))||rows.Min(r=>r.Left)-box.Left>Px(56))return null;
            layout.Pitch=Math.Max(Px(14),rows.Max(r=>r.Height)+Px(5));
            return layout;
        }
    }
    static bool NearText(D.Rectangle caret,DraftLayout layout){
        return !caret.IsEmpty&&layout.Bounds.Contains(caret)&&layout.Rows.Any(row=>
            caret.Top<row.Bottom&&caret.Bottom>row.Top&&caret.Height>=row.Height*.92&&
            caret.Left>=row.Left-caret.Height&&caret.Left<=row.Right+caret.Height);
    }
    static Rect ScreenRect(D.Rectangle box,D.Rectangle area){return new Rect(area.Left+box.Left,area.Top+box.Top,box.Width,box.Height);}
    static InputField VisualOrb(InputField field,InputField prior,DraftFrame frame,D.Rectangle mask,int now,Func<DraftFrame> confirm=null){
        var target=field.Visual;var area=target.Area;
        var box=target.Custom?new D.Rectangle(0,0,frame.Width,frame.Height):frame.FeishuBounds();
        if(box.IsEmpty)return null;
        D.Rectangle bar;var layout=frame.TextRows(box,mask,out bar);
        if(layout==null)return null;
        var bounds=ScreenRect(box,area);var row=layout.Rows.Last();
        if(prior!=null&&(!field.Same(prior)||prior.OrbBounds!=bounds))prior=null;
        bool focused=NearText(bar,layout)||!field.Caret.IsEmpty&&bounds.Contains(field.Caret);
        if(!focused&&(prior==null||unchecked((uint)(now-prior.OrbFocus))>1650)){
            // Only the dedicated Feishu profile knows the focus outline AND
            // active send control. A user-drawn rectangle never implies focus.
            if(target.Custom||confirm==null)return null;
            var next=confirm();D.Rectangle secondBar;
            if(next==null||next.FeishuBounds()!=box||next.TextRows(box,mask,out secondBar)==null||
               !frame.SameTextPixels(next,box))return null;
            focused=true;
        }
        field.OrbFocus=focused?now:prior.OrbFocus;field.OrbSeen=now;field.OrbBounds=bounds;
        var ink=ScreenRect(row,area);field.OrbInk=ink;
        bool stable=prior!=null&&SameOrbPoint(ink,prior.OrbInk);
        double edge=ink.Right;
        if(!bar.IsEmpty&&bar.Top<row.Bottom&&bar.Bottom>row.Top)edge=Math.Max(edge,area.Left+bar.Right);
        if(!mask.IsEmpty&&mask.Top<row.Bottom&&mask.Bottom>row.Top&&row.Right<=mask.Left&&mask.Left-row.Right<frame.Px(4))edge+=frame.Px(15);
        field.Caret=stable&&edge<=prior.Caret.Right+3?prior.Caret:new Rect(edge-1,ink.Top,1,ink.Height);
        field.HasSuffix=false;return field;
    }
}
}
