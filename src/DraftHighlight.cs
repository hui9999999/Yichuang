using System;
using D=System.Drawing;
namespace Yichuang {
public partial class Desktop {
    enum DraftStop { None,Unavailable,Window,Focus,Context,Interaction,Expired,Settings,Busy,Obscured,Frame,Send,Missing,Partial,Boundary,Tint,Ink,Outside,Detached,Margin,OtherRow,Unstable }
    [Flags] enum DraftPaint { None=0, Growing=1, Edge=2, Tint=4, Glyph=8, Caret=16, Leading=32, Trailing=64, Fringe=128, Background=256, Small=512, Large=1024 }
    sealed partial class DraftFrame {
        // Per-operation evidence only. The unselected frame determines the
        // rows; a paint cannot invent a new row or relocate the input box.
        internal sealed class HighlightProof {
            readonly DraftFrame before;
            readonly DraftLayout layout;
            readonly D.Rectangle caret;
            readonly int cursorColor;
            sealed class Sample {
                internal DraftFrame Frame;
                internal D.Rectangle[] Bands;
                internal int[] Left,Right;
                internal int Fill;
                internal bool Cursor;
            }
            Sample anchor;
            D.Rectangle[] extent;
            int consistent;
            bool moving;
            internal bool HasSample {get{return anchor!=null;}}
            internal bool Stable {get{return consistent>=(moving?3:2);}}
            internal HighlightProof(DraftFrame original,DraftLayout lines,D.Rectangle blink,int blinkColor){
                before=original;layout=lines;caret=blink;cursorColor=blinkColor;
            }
            // A cursor inside text must stay in the column proven by FindBlink.
            // Selection endpoints outside the ink have a separate shape test.
            bool Cursor(DraftFrame frame){
                int n=0,c=frame.Pixels[caret.Top*frame.Width+caret.Left];
                if(Highlight(c)||!Different(c,layout.Background,58))return false;
                for(int y=caret.Top;y<caret.Bottom;y++)for(int x=caret.Left;x<caret.Right;x++)
                    if(!Different(c,frame.Pixels[y*frame.Width+x],12))n++;
                return n>=caret.Width*caret.Height*.9;
            }
            DraftStop Measure(DraftFrame frame,out Sample sample){
                sample=null;
                if(frame==null||frame.Width!=before.Width||frame.Height!=before.Height||frame.Unit!=before.Unit)return DraftStop.Frame;
                if(!frame.HasSend())return DraftStop.Send;
                var box=layout.Bounds;var rows=layout.Rows;
                var lo=new int[frame.Height];var hi=new int[frame.Height];
                var bands=new D.Rectangle[rows.Count];int count=0,tinted=0,fill=0,votes=0;
                bool incomplete=false,near=false;
                for(int k=0;k<rows.Count;k++){
                    var row=rows[k];int left=box.Right,right=0,top=box.Bottom,bottom=0,covered=0;
                    int start=k==0?box.Top:(rows[k-1].Bottom+row.Top)/2;
                    int end=k+1==rows.Count?box.Bottom:(row.Bottom+rows[k+1].Top)/2;
                    for(int x=box.Left;x<box.Right;x++){
                        bool column=false;
                        for(int y=start;y<end;y++){
                            int i=y*frame.Width+x,c=frame.Pixels[i];
                            if(caret.Contains(x,y)||!Different(before.Pixels[i],c,20))continue;
                            count++;if(!Highlight(c))continue;
                            tinted++;top=Math.Min(top,y);bottom=Math.Max(bottom,y+1);
                            // Never bridge an island of highlight-coloured UI
                            // across blank space. Gaps inside letters and the
                            // verified blinking column are not separate islands.
                            if(hi[y]==0)lo[y]=x;
                            else if(x-hi[y]>before.Px(3)&&(hi[y]>row.Right+before.Px(1)||x<row.Left-before.Px(1)||
                                x>row.Right+before.Px(4)||hi[y]<row.Left-before.Px(4)))return DraftStop.Detached;
                            hi[y]=x+1;
                            if(y>=row.Top&&y<row.Bottom){left=Math.Min(left,x);right=Math.Max(right,x+1);}
                            if(y>=row.Top-before.Px(3)&&y<row.Bottom+before.Px(3))column=true;
                            // Sample the dominant background, not the first
                            // changed pixel (which can be an antialiased edge).
                            if(!Different(before.Pixels[i],layout.Background,10)){
                                if(votes==0)fill=c;
                                votes+=Different(fill,c,4)?-1:1;
                            }
                        }
                        if(x>=row.Left&&x<row.Right&&(column||x>=caret.Left&&x<caret.Right&&row.IntersectsWith(caret)))covered++;
                    }
                    if(covered<row.Width*.92||left>row.Left+before.Px(1)||right<row.Right-before.Px(1)||bottom-top<caret.Height*.45){incomplete=true;continue;}
                    var band=bands[k]=D.Rectangle.FromLTRB(left,top,right,bottom);
                    band.Inflate(before.Px(8),before.Px(4));near|=band.IntersectsWith(caret);
                }
                if(tinted<caret.Height*2)return DraftStop.Missing;
                for(int y=box.Top;y<box.Bottom;y++){
                    if(hi[y]==0)continue;
                    bool touches=false;
                    foreach(var row in rows){
                        if(y>=row.Top-caret.Height*3/4&&y<row.Bottom+caret.Height*3/4&&
                           hi[y]>row.Left-before.Px(3)&&lo[y]<row.Right+before.Px(3)){touches=true;break;}
                    }
                    // A selected empty line between two paragraphs can have
                    // a small newline marker at the left inset.
                    if(!touches&&!(y>=rows[0].Bottom&&y<rows[rows.Count-1].Top&&hi[y]<box.Left+caret.Height*2))return DraftStop.Detached;
                }
                if(incomplete||!near||tinted*4<count||votes==0||bands[bands.Length-1].Bottom-bands[0].Top>before.Px(175))return DraftStop.Partial;
                sample=new Sample{Frame=frame,Bands=bands,Left=lo,Right=hi,Fill=fill,Cursor=Cursor(frame)};
                return DraftStop.None;
            }
            // Changes in previously blank pixels are measured against the
            // unselected frame, even on the first paint. A persistent edit
            // cannot become the baseline just by arriving with Ctrl+A.
            struct Patch {
                internal int Left,Top,Right,Bottom,Count,Color;
                internal bool Uniform;
                internal int Width {get{return Right-Left;}}
                internal int Height {get{return Bottom-Top;}}
                internal void Add(int x,int y,int color){
                    if(Count++==0){Left=x;Top=y;Right=x+1;Bottom=y+1;Color=color;Uniform=true;return;}
                    Left=Math.Min(Left,x);Top=Math.Min(Top,y);Right=Math.Max(Right,x+1);Bottom=Math.Max(Bottom,y+1);
                    if(Different(Color,color,3))Uniform=false;
                }
            }
            bool Endpoint(Patch p,Sample sample,bool first){
                if(!p.Uniform||p.Count!=p.Width*p.Height||p.Width>caret.Width||Math.Abs(p.Height-caret.Height)>before.Px(1)||
                   Different(p.Color,cursorColor,16)||!Different(p.Color,layout.Background,58)||sample.Cursor)return false;
                int k=first?0:sample.Bands.Length-1;
                var band=sample.Bands[k];var row=layout.Rows[k];
                int gap=first?band.Left-p.Right:p.Left-band.Right;
                return gap>=0&&gap<=before.Px(2)&&p.Top<=row.Top&&p.Bottom>=row.Bottom&&
                    Math.Abs(p.Top+p.Bottom-band.Top-band.Bottom)<=before.Px(5);
            }
            // Only accept a faint blend of the measured tint and the original
            // background within the narrow antialias fringe. Never mask ink.
            static bool Fringe(int bg,int fill,int c){
                int r=Red(fill)-Red(bg),g=Green(fill)-Green(bg),b=Blue(fill)-Blue(bg);
                int x=Red(c)-Red(bg),y=Green(c)-Green(bg),z=Blue(c)-Blue(bg);
                int norm=r*r+g*g+b*b,weight=r*x+g*y+b*z;
                if(norm==0||weight<=0||weight*2>norm||Different(bg,c,38))return false;
                return Math.Abs(x-r*weight/norm)<=4&&Math.Abs(y-g*weight/norm)<=4&&Math.Abs(z-b*weight/norm)<=4;
            }
            DraftStop CheckOutside(Sample sample,ref DraftPaint paint){
                var box=layout.Bounds;int bg=layout.Background,d=before.Px(2);
                var cursor=new Patch();var gray=new Patch();var unexpected=new Patch();
                DraftStop issue=DraftStop.None;
                for(int k=0;k<layout.Rows.Count;k++){
                    var row=layout.Rows[k];var band=sample.Bands[k];
                    int start=k==0?box.Top:(layout.Rows[k-1].Bottom+row.Top)/2;
                    int end=k+1==layout.Rows.Count?box.Bottom:(row.Bottom+layout.Rows[k+1].Top)/2;
                    for(int y=start;y<end;y++){
                        int left=sample.Left[y],right=sample.Right[y];
                        for(int x=box.Left;x<box.Right;x++){
                            // The core is checked separately by Compare.
                            if(x==left&&right>left){x=right-1;continue;}
                            int i=y*before.Width+x,original=before.Pixels[i],c=sample.Frame.Pixels[i];
                            if(!Different(original,c,10))continue;
                            if(caret.Contains(x,y)&&(sample.Cursor||!Different(c,bg,10)||!Different(c,sample.Fill,10)))continue;
                            bool blank=!Different(original,bg,10)&&!row.Contains(x,y);
                            bool aligned=y>=band.Top-d&&y<band.Bottom+d;
                            bool edge=aligned&&x>=band.Left-d&&x<band.Right+d;
                            if(blank&&edge&&Fringe(bg,sample.Fill,c)){paint|=DraftPaint.Fringe;continue;}
                            if(blank&&edge&&!Different(c,cursorColor,16)&&Different(c,bg,58)){
                                cursor.Add(x,y,c);continue;
                            }
                            int r=Red(c)-Red(bg),g=Green(c)-Green(bg),b=Blue(c)-Blue(bg);
                            if(blank&&!Different(c,bg,20)&&Math.Abs(r-g)<=3&&Math.Abs(r-b)<=3){gray.Add(x,y,c);continue;}
                            unexpected.Add(x,y,c);
                            if(issue==DraftStop.None)issue=edge?DraftStop.Margin:aligned?DraftStop.Outside:DraftStop.OtherRow;
                        }
                    }
                }
                if(unexpected.Count>0)return RejectPatch(unexpected,issue,ref paint);
                if(cursor.Count>0){
                    if(Endpoint(cursor,sample,true))paint|=DraftPaint.Leading;
                    else if(Endpoint(cursor,sample,false))paint|=DraftPaint.Trailing;
                    else return RejectPatch(cursor,DraftStop.Margin,ref paint);
                }
                if(gray.Count>0){
                    // Uniform low-contrast surfaces only. Thin strokes, text,
                    // icons and isolated spots must not pass as a refresh.
                    int visible=gray.Width*gray.Height;
                    for(int y=gray.Top;y<gray.Bottom;y++)
                        visible-=Math.Max(0,Math.Min(gray.Right,sample.Right[y])-Math.Max(gray.Left,sample.Left[y]));
                    if(!gray.Uniform||gray.Width<box.Width*.5||gray.Height<before.Px(8)||gray.Count<visible*.98||gray.Count<box.Width*before.Px(4))
                        return RejectPatch(gray,DraftStop.Outside,ref paint);
                    paint|=DraftPaint.Background;
                }
                return DraftStop.None;
            }
            DraftStop RejectPatch(Patch p,DraftStop issue,ref DraftPaint paint){
                paint|=p.Count<=before.Px(3)*caret.Height?DraftPaint.Small:DraftPaint.Large;
                return issue;
            }
            static bool Channel(int delta,int tint,int slack){return delta>=Math.Min(0,tint)-slack&&delta<=Math.Max(0,tint)+slack;}
            DraftStop Compare(Sample next,bool acquiring,ref DraftPaint paint,out bool shifted){
                shifted=false;int a=anchor.Fill,b=next.Fill;
                int dr=Red(b)-Red(a),dg=Green(b)-Green(a),db=Blue(b)-Blue(a);
                bool recolor=Different(a,b,10);
                if(Different(a,b,64))return DraftStop.Tint;
                var box=layout.Bounds;
                for(int k=0;k<layout.Rows.Count;k++){
                    var line=layout.Rows[k];var old=anchor.Bands[k];var band=next.Bands[k];
                    if(old!=band){
                        // During acquisition only: allow a one-DIP wobble or
                        // outward growth. Require repeated equal edges after it.
                        int d=before.Px(1);
                        var widest=extent[k];
                        if(!acquiring||band.Left>widest.Left+d||band.Right<widest.Right-d||band.Top>widest.Top+d||band.Bottom<widest.Bottom-d)return DraftStop.Boundary;
                        shifted=true;paint|=DraftPaint.Edge;
                    }
                    int start=k==0?box.Top:(layout.Rows[k-1].Bottom+line.Top)/2;
                    int end=k+1==layout.Rows.Count?box.Bottom:(line.Bottom+layout.Rows[k+1].Top)/2;
                    for(int y=start;y<end;y++)for(int x=box.Left;x<box.Right;x++){
                        int i=y*before.Width+x,p=anchor.Frame.Pixels[i],q=next.Frame.Pixels[i];
                        if(!Different(p,q,10))continue;
                        if(caret.Contains(x,y)&&anchor.Cursor!=next.Cursor){paint|=DraftPaint.Caret;continue;}
                        // Adjacent lines can have unequal widths. Use the
                        // actual scanline, not an inferred midpoint, at seams.
                        bool was=x>=anchor.Left[y]&&x<anchor.Right[y],now=x>=next.Left[y]&&x<next.Right[y];
                        if(was!=now){
                            if(!acquiring||line.Contains(x,y)||Different(before.Pixels[i],layout.Background,10)||
                               Different(was?p:q,was?a:b,10)||Different(was?q:p,layout.Background,10))return DraftStop.Boundary;
                            shifted=true;paint|=DraftPaint.Edge;continue;
                        }
                        // Both frames were independently vetted against the
                        // pre-selection image, not just against each other.
                        if(!was)continue;
                        // Changing the highlight must change the fill coherently.
                        // Only existing mixed glyph pixels get antialias slack.
                        bool ink=Different(before.Pixels[i],layout.Background,12);
                        if(!ink){
                            if(Different(p,a,10)||Different(q,b,10))return DraftStop.Ink;
                        }else{
                            int slack=Different(p,a,12)&&Different(q,b,12)?20:5;
                            if(!Channel(Red(q)-Red(p),dr,slack)||!Channel(Green(q)-Green(p),dg,slack)||!Channel(Blue(q)-Blue(p),db,slack))return DraftStop.Ink;
                            if(!recolor)paint|=DraftPaint.Glyph;
                        }
                        if(recolor)paint|=DraftPaint.Tint;
                    }
                }
                return DraftStop.None;
            }
            bool Unchanged(DraftFrame frame){
                if(frame==null||frame.Width!=before.Width||frame.Height!=before.Height||frame.Unit!=before.Unit||!frame.HasSend())return false;
                var box=layout.Bounds;
                for(int y=box.Top;y<box.Bottom;y++){
                    int end=y*before.Width+box.Right;
                    for(int i=y*before.Width+box.Left;i<end;i++)if(anchor.Frame.Pixels[i]!=frame.Pixels[i])return false;
                }
                return true;
            }
            // Before lock we can wait for incomplete paint. Once locked, each
            // check compares to the SAME sample, never a drifting last frame.
            internal DraftStop Check(DraftFrame frame,bool acquiring,ref DraftPaint paint){
                if(anchor!=null&&Unchanged(frame)){
                    if(acquiring)consistent++;
                    return DraftStop.None;
                }
                Sample next;var issue=Measure(frame,out next);
                if(issue!=DraftStop.None){
                    if(acquiring&&anchor==null&&(issue==DraftStop.Missing||issue==DraftStop.Partial)){
                        if(issue==DraftStop.Partial){moving=true;paint|=DraftPaint.Growing;}
                        return DraftStop.None;
                    }
                    return issue;
                }
                issue=CheckOutside(next,ref paint);
                if(issue!=DraftStop.None)return issue;
                bool shifted=false;
                if(anchor!=null){
                    issue=Compare(next,acquiring,ref paint,out shifted);
                    if(issue!=DraftStop.None)return issue;
                }
                if(acquiring){
                    if(shifted){consistent=0;moving=true;}
                    if(extent==null)extent=(D.Rectangle[])next.Bands.Clone();
                    else for(int k=0;k<extent.Length;k++)extent[k]=D.Rectangle.Union(extent[k],next.Bands[k]);
                    anchor=next;consistent++;
                }
                return DraftStop.None;
            }
        }
    }
}
}
