using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using D=System.Drawing;
namespace Yichuang {
public partial class Desktop {
    sealed class DraftLayout {
        internal D.Rectangle Bounds;
        internal int Background,Pitch;
        internal bool Clipped;
        internal readonly List<D.Rectangle> Rows=new List<D.Rectangle>();
        static bool EastAsian(char c){return c>='\u3000'&&c<='\u9fff'||c>='\uac00'&&c<='\ud7af'||c>='\uff01'&&c<='\uff60';}
        internal static string Space(char last,char next){
            if(EastAsian(last)||EastAsian(next)||"-‑/([‘“".IndexOf(last)>=0||",.!?:;)]’”".IndexOf(next)>=0)return "";
            return " ";
        }
        // A hard break and a wrap can look identical. Only unwrap a full
        // line followed by a normally spaced, left-aligned continuation.
        internal string Join(IList<string> text){
            var output=new StringBuilder(text[0]);int margin=Rows.Min(r=>r.Left);
            for(int i=1;i<Rows.Count;i++){
                var a=Rows[i-1];var b=Rows[i];int gap=b.Top+b.Height/2-a.Top-a.Height/2;
                char last=text[i-1][text[i-1].Length-1],next=text[i][0];
                bool terminal="。！？.!?：:".IndexOf(last)>=0;
                double slack=terminal ? .65 : EastAsian(last) ? 1.45 : 2.1;
                if(gap<Pitch*1.55&&b.Left-margin<Pitch*.47&&Bounds.Right-a.Right<=Pitch*slack)
                    output.Append(Space(last,next));
                else output.Append('\n',Math.Max(1,(gap+Pitch/2)/Pitch));
                output.Append(text[i]);
            }
            return output.ToString();
        }
    }
    sealed partial class DraftFrame {
        internal D.Rectangle SolidCaret(D.Rectangle hint){
            if(hint.IsEmpty||!new D.Rectangle(0,0,Width,Height).Contains(hint))return D.Rectangle.Empty;
            // OrbRow removes the insertion bar while measuring ink. Keep the
            // original pixels intact for OCR, change checks and selection proof.
            var copy=new DraftFrame((int[])Pixels.Clone(),Width,Unit);
            D.Rectangle box,bar;
            if(copy.OrbRow(D.Rectangle.Empty,out box,out bar).IsEmpty||box!=hint||bar.IsEmpty||!box.Contains(bar))return D.Rectangle.Empty;
            int c=Pixels[bar.Top*Width+bar.Left];
            if(Green(c)<105||Green(c)-Red(c)<47||Green(c)-Blue(c)<19)return D.Rectangle.Empty;
            var layout=Composer(bar);
            return layout!=null&&layout.Bounds==box&&NearText(bar,layout)?bar:D.Rectangle.Empty;
        }
        // Find the outline independently of the caret's row. Sample the
        // empty strip left of Send, never the end of a potentially full line.
        internal DraftLayout Composer(D.Rectangle caret){
            if(!HasSend()||caret.IsEmpty||Width<Px(200)||Height<Px(84)||caret.Left<Px(15)||
               caret.Top<Px(9)||caret.Bottom>Height-Px(45)||caret.Right>Width-Px(5))return null;
            int right=Width-Px(20),mid=caret.Top+caret.Height/2;
            int background=Pixels[(Height-Px(26))*Width+Width-Px(153)];
            int top=-1,bottom=-1;
            for(int y=Height-1;y>=Height-Px(14);y--)
                if(Rule(y,right,background)){bottom=y;break;}
            if(bottom<0)return null;
            for(int y=Math.Min(caret.Top-Px(3),bottom-Px(78));y>=Math.Max(1,bottom-Px(240));y--)
                if(Rule(y,right,background)){top=y;break;}
            if(top<0)return null;
            int left=-1;
            for(int x=caret.Left-Px(5);x>=1;x--){
                if(!Different(background,Pixels[mid*Width+x],14))continue;
                int good=0,n=0;
                for(int y=top+Px(14);y<bottom-Px(14);y+=Px(2)){
                    if(Different(background,Pixels[y*Width+x],14)&&!Different(background,Pixels[y*Width+x+Px(3)],9))good++;
                    n++;
                }
                if(good>=n*.92){left=x;break;}
            }
            if(left<1||right-left<Px(170)||caret.Left-left<Px(9))return null;
            for(int x=left+Px(18);x<right;x+=Px(6))
                if(!Different(background,Pixels[top*Width+x],14)||!Different(background,Pixels[bottom*Width+x],14))return null;
            var box=D.Rectangle.FromLTRB(left+Px(6),top+Px(4),Width-Px(6),Height-Px(47));
            if(!box.Contains(caret))return null;
            var layout=new DraftLayout{Bounds=box,Background=background,Pitch=caret.Height};
            // Project the bounded text area onto Y. Ignore only the actual
            // caret rectangle; text at the same X on other lines is real ink.
            var rows=layout.Rows;
            for(int y=box.Top;y<box.Bottom;y++){
                int start=box.Right,end=0,count=0;
                for(int x=box.Left;x<box.Right;x++){
                    if(caret.Contains(x,y)||!Different(background,Pixels[y*Width+x],44))continue;
                    start=Math.Min(start,x);end=x+1;count++;
                }
                if(count==0)continue;
                if(count>caret.Height*2&&count>(end-start)*.88)return null;
                var stripe=D.Rectangle.FromLTRB(start,y,end,y+1);
                if(rows.Count==0||y-rows[rows.Count-1].Bottom>Math.Max(1,caret.Height/9))rows.Add(stripe);
                else rows[rows.Count-1]=D.Rectangle.Union(rows[rows.Count-1],stripe);
            }
            if(rows.Count==0||rows.Count>12||rows.Min(r=>r.Left)>left+Px(48))return null;
            if(!rows.Any(r=>Math.Abs(r.Top+r.Height/2-mid)<caret.Height*.75&&
                caret.Left>=r.Left-caret.Height&&caret.Left<=r.Right+caret.Height*1.5))return null;
            foreach(var r in rows){
                if(r.Height>caret.Height*1.32||r.Height<Px(4)||r.Width<Px(2))return null;
                if(r.Top<box.Top+Px(4)||r.Bottom>box.Bottom-Px(3)||r.Left<=box.Left||r.Right>=box.Right)layout.Clipped=true;
            }
            // Prefer observed line spacing, but don't turn a blank row into
            // normal spacing when the caret is the only font metric available.
            var pitches=new List<int>();
            for(int i=1;i<rows.Count;i++){
                int d=rows[i].Top+rows[i].Height/2-rows[i-1].Top-rows[i-1].Height/2;
                if(d>caret.Height*.72&&d<caret.Height*1.48)pitches.Add(d);
            }
            if(pitches.Count>0){pitches.Sort();layout.Pitch=pitches[pitches.Count/2];}
            return layout;
        }
        bool Rule(int y,int right,int bg){
            int edge=Pixels[y*Width+right];
            if(!Different(bg,edge,14))return false;
            for(int x=right-Px(120);x<right;x+=Px(3))if(Different(edge,Pixels[y*Width+x],9))return false;
            return true;
        }
        // Avoid squeezing wide rows into the recognizer's fixed width. Split
        // at blank columns only; prefer a word gap near the balanced cut.
        internal IEnumerable<D.Rectangle> Parts(D.Rectangle row,D.Rectangle caret,int bg,int height){
            int limit=height*26;
            while(row.Width>limit){
                int target=row.Left+row.Width/((row.Width+limit-1)/limit);
                int best=0,start=0,end=0,gap=0;
                for(int x=target-limit/4;x<=Math.Min(row.Left+limit,target+limit/4);x++){
                    bool ink=false;
                    for(int y=row.Top;y<row.Bottom&&!ink;y++)ink=!caret.Contains(x,y)&&Different(bg,Pixels[y*Width+x],32);
                    if(ink){gap=0;continue;}
                    gap++;int score=gap*height*2-Math.Abs(target-x);
                    if(start==0||score>best){best=score;start=x-gap+1;end=x+1;}
                }
                if(start==0)break;
                yield return D.Rectangle.FromLTRB(row.Left,row.Top,start,row.Bottom);
                row=D.Rectangle.FromLTRB(end,row.Top,row.Right,row.Bottom);
            }
            yield return row;
        }
        internal byte[] LineImage(D.Rectangle ink,D.Rectangle caret,int bg,int height){
            int pad=Px(6),top=(height-ink.Height)/2;
            var row=new int[ink.Width+2*pad];
            using(var image=new D.Bitmap(row.Length,height,D.Imaging.PixelFormat.Format32bppRgb))using(var stream=new MemoryStream()){
                var data=image.LockBits(new D.Rectangle(D.Point.Empty,image.Size),D.Imaging.ImageLockMode.WriteOnly,image.PixelFormat);
                try{
                    for(int y=0;y<height;y++){
                        int source=ink.Top+y-top;
                        for(int x=0;x<row.Length;x++)row[x]=bg;
                        if(source>=ink.Top&&source<ink.Bottom){
                            Array.Copy(Pixels,source*Width+ink.X,row,pad,ink.Width);
                            if(source>=caret.Top&&source<caret.Bottom)
                                for(int x=Math.Max(ink.Left,caret.Left);x<Math.Min(ink.Right,caret.Right);x++)row[pad+x-ink.Left]=bg;
                        }
                        Marshal.Copy(row,0,IntPtr.Add(data.Scan0,y*data.Stride),row.Length);
                    }
                }finally{image.UnlockBits(data);}
                image.Save(stream,D.Imaging.ImageFormat.Png);return stream.ToArray();
            }
        }
    }
    static InputSnapshot DraftFailure(InputSnapshot manual,string hint,string reason){
        manual.RetryDraft=true;manual.Hint=hint;manual.Diagnostic="微信 · 本地识别 · "+reason;
        return manual;
    }
    static async Task<string> RecognizeDraft(byte[] image,CancellationToken token){
        var result=await LocalOcr.Read(image,Vision.Language,false,true,token,draftLine:true);
        return Vision.JoinLines(result.Text);
    }
    static async Task<string> ReadDraftRows(DraftView view,DraftFrame frame,DraftLayout layout,
        Func<byte[],CancellationToken,Task<string>> recognize,int timeoutMs){
        var caret=view.Caret;
        var rows=new List<string>();
        using(var timeout=new CancellationTokenSource(timeoutMs)){
            foreach(var row in layout.Rows){
                int height=Math.Max(caret.Height+frame.Px(6),row.Height+frame.Px(8));
                var line=new StringBuilder();int right=0;
                foreach(var part in frame.Parts(row,caret,layout.Background,height)){
                    if(!view.Ready())return null;
                    string value=await recognize(frame.LineImage(part,caret,layout.Background,height),timeout.Token);
                    timeout.Token.ThrowIfCancellationRequested();
                    if(!DraftExchange.Plain(value))return null;
                    if(line.Length>0&&part.Left-right>=row.Height*.24)line.Append(DraftLayout.Space(line[line.Length-1],value[0]));
                    line.Append(value);right=part.Right;
                }
                rows.Add(line.ToString());
            }
        }
        return layout.Join(rows);
    }
    static D.Rectangle RelativeBox(Rect rect,D.Rectangle area){
        var box=new D.Rectangle((int)rect.X,(int)rect.Y,(int)rect.Width,(int)rect.Height);
        if(!area.Contains(box))return D.Rectangle.Empty;
        box.Offset(-area.X,-area.Y);return box;
    }
    // Do not infer a caret from the position of the floating button. Without
    // one we require the same enclosure and ink, and never issue a write session.
    static DraftLayout UnblinkingLayout(DraftFrame frame,DraftView view){
        if(frame==null||!frame.HasSend()||view.InkHint.IsEmpty||view.ComposerHint.IsEmpty)return null;
        D.Rectangle box,bar;
        var copy=new DraftFrame((int[])frame.Pixels.Clone(),frame.Width,frame.Unit);
        var row=copy.OrbRow(D.Rectangle.Empty,out box,out bar);
        if(box!=view.ComposerHint||!bar.IsEmpty||row.IsEmpty||!SameOrbPoint(ScreenRect(row,D.Rectangle.Empty),ScreenRect(view.InkHint,D.Rectangle.Empty)))return null;
        copy=new DraftFrame((int[])frame.Pixels.Clone(),frame.Width,frame.Unit);
        var layout=copy.TextRows(box,D.Rectangle.Empty,out bar);
        return bar.IsEmpty?layout:null;
    }
    static async Task<InputSnapshot> PreviewDraft(DraftView view,InputSnapshot manual,DraftSession session,Func<byte[],CancellationToken,Task<string>> recognize){
        var frame=await view.FindBlink();
        bool copyOnly=frame==null&&view.Unblinking!=null&&view.Stop==DraftStop.None;
        if(copyOnly)frame=view.Unblinking;
        if(frame==null||!view.Ready())return DraftFailure(manual,view.StopMessage(),view.StopMessage());
        var caret=view.Caret;var layout=copyOnly?UnblinkingLayout(frame,view):frame.Composer(caret);
        if(layout!=null&&!view.ComposerHint.IsEmpty&&layout.Bounds!=view.ComposerHint)
            return DraftFailure(manual,"输入框位置已变化，请重新点「译」。","输入区边界变化");
        if(layout==null)return DraftFailure(manual,"未确认输入区，请让文字完整可见或点相机框选。","未确认输入框边界或文字行");
        var proof=new DraftFrame.Region(frame,layout.Bounds,caret);
        var text=await ReadDraftRows(view,frame,layout,recognize,6000+layout.Rows.Count*1000);
        if(!view.Ready())return DraftFailure(manual,"请回到原输入框重新识别。","焦点已变化");
        if(!DraftExchange.Plain(text))return DraftFailure(manual,"有文字未识别，请重试或框选。","未能读取全部文字行");
        var now=view.Ready()?view.Frame():null;
        var check=proof.Matches(now)?(copyOnly?UnblinkingLayout(now,view):now.Composer(caret)):null;
        if(check==null||check.Bounds!=layout.Bounds||!view.Ready())
            return DraftFailure(manual,"草稿或会话已变化，请重新识别。","识别后复核未通过");
        var area=session.Target.Area;
        manual.Text=text;manual.ReviewOnly=true;manual.Hint=null;manual.RetryDraft=false;
        if(copyOnly){
            manual.Field.Caret=manual.Field.OrbInk;manual.Hint="仅识别可见文字，译文可复制。";
            manual.Diagnostic="微信 · 已核对输入区，未确认光标 · 仅预览";return manual;
        }
        manual.Field.Caret=new Rect(area.Left+caret.X,area.Top+caret.Y,caret.Width,caret.Height);
        manual.Diagnostic="微信 · 本地识别 "+layout.Rows.Count+" 行 · 预览未使用剪贴板";
        if(layout.Clipped){manual.Hint="文字可能未显示完整，仅可复制译文。";return manual;}
        session.ComposerHint=layout.Bounds;
        return BindDraftReview(manual,session);
    }
}
}
