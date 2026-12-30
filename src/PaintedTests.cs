#if TESTING
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using D=System.Drawing;
namespace Yichuang {
public partial class Desktop {
    // The fake surface has no HWND. No keyboard events or OS clipboard access.
    sealed class ChatCanvas:IDisposable {
        internal string Text="Tomorrow at 3?";
        internal bool Active=true,HasButton=true,Blink=true,ShowSelection=true,Busy,RejectPaste,ChangeAfterCopy,SwitchOnSelect;
        internal int Reads,Pastes,Selects;
        internal bool Selected,Border=true,Attachment,KeepSelection,SidebarChange,GreenSelection;
        internal int CaretRow=-1,CaretOffset=-1,StartY=87,WrapAt;
        internal int Collapses,Fade,TrimHighlight,LastEnd;
        internal bool Flash,ExtraLine,SolidGreen;
        readonly int scale;
        readonly bool dark;
        readonly D.Bitmap image;
        bool visible;
        internal ChatCanvas(int zoom=1,bool night=false,int width=580){scale=zoom;dark=night;image=new D.Bitmap(width*scale,220*scale);}
        public void Dispose(){image.Dispose();}
        internal DraftFrame Draw(){
            using(var g=D.Graphics.FromImage(image))using(var font=new D.Font("Microsoft YaHei UI",14,D.GraphicsUnit.Pixel)){
                g.ScaleTransform(scale,scale);g.Clear(dark?D.Color.FromArgb(34,34,34):D.Color.White);
                int w=image.Width/scale;
                if(HasButton){
                    if(dark)g.DrawString("发送",font,D.Brushes.MediumSeaGreen,w-70,188);
                    else g.FillRectangle(D.Brushes.MediumSeaGreen,w-105,183,88,30);
                }
                if(Border){
                    g.DrawRectangle(dark?D.Pens.DimGray:D.Pens.LightGray,68,73,w-70,140);
                    g.DrawString("OUTSIDE",font,D.Brushes.Gray,95,42);
                    if(Attachment)g.FillRectangle(D.Brushes.Gray,95,115,65,43);
                }
                if(ExtraLine)g.DrawString("New line",font,dark?D.Brushes.White:D.Brushes.Black,80,135);
                if(SidebarChange)g.FillRectangle(D.Brushes.Gray,8,90,20,10);
                string display=WrapAt>0&&WrapAt<Text.Length?Text.Insert(WrapAt,"\n"):Text;
                var rows=RichTextLines(display).Split('\n');
                for(int i=0;i<rows.Length;i++){
                    int width=(int)g.MeasureString(rows[i],font).Width,y=StartY+22*i;
                    LastEnd=80+width-TrimHighlight;
                    if(Selected&&ShowSelection)using(var fill=new D.SolidBrush(GreenSelection?D.Color.FromArgb(178+Fade,237,213):D.Color.DodgerBlue))
                        g.FillRectangle(fill,80,y-1,width-TrimHighlight,22);
                    g.DrawString(rows[i],font,dark||Selected&&ShowSelection&&!GreenSelection?D.Brushes.White:D.Brushes.Black,80,y);
                    if(i==(CaretRow<0?rows.Length-1:CaretRow)&&(Selected?Flash:SolidGreen||Blink&&(visible=!visible)))
                        g.FillRectangle(SolidGreen?D.Brushes.MediumSeaGreen:dark?D.Brushes.White:D.Brushes.Black,80+(CaretOffset<0?width:CaretOffset),y-1,1,22);
                }
            }
            var a=new int[image.Width*image.Height];var data=image.LockBits(new D.Rectangle(0,0,image.Width,image.Height),D.Imaging.ImageLockMode.ReadOnly,D.Imaging.PixelFormat.Format32bppRgb);
            try{System.Runtime.InteropServices.Marshal.Copy(data.Scan0,a,0,a.Length);}finally{image.UnlockBits(data);}
            return new DraftFrame(a,image.Width,scale*96);
        }
        internal DraftExchange Exchange(){
            var io=new DraftExchange{BackupCurrent=()=>true,Prepare=()=>Task.FromResult(0),Ready=()=>Active,Frame=Draw,Wait=ms=>Task.FromResult(0)};
            io.Press=key=>{
                if(!Active)throw new Exception("inactive target");
                if(key==DraftKey.Select){Selects++;Selected=true;if(SwitchOnSelect)Active=false;}
                else if(key==DraftKey.Collapse){Collapses++;if(!KeepSelection)Selected=false;}
                else throw new Exception("unexpected gesture");return true;
            };
            io.Copy=valid=>{
                if(!valid()||!Selected)throw new Exception("copy without selection");
                Reads++;var text=Text;if(ChangeAfterCopy)Selected=false;return Task.FromResult(text);
            };
            io.Paste=(valid,next)=>{
                if(!valid()||!Selected)throw new Exception("stale paste");
                if(Busy)return Task.FromResult(false);
                io.Attempted=true;Pastes++;if(!RejectPaste)Text=next;Selected=false;return Task.FromResult(true);
            };
            return io;
        }
    }
    static InputSnapshot ManualChat(){
        return new InputSnapshot{Field=new InputField{App="weixin",Manual=true,Painted=new PaintedTarget()}};
    }
    // Replay the reported layout: at 200% the 4px caret is 20px past
    // the last painted pixel of 。, exactly where the old orb started.
    static void CheckOrbSequence(int z,bool dark){
        using(var chat=new ChatCanvas(z,dark){Text="第一行文字\n明天。",Blink=false}){
            var basis=chat.Draw();D.Rectangle box,bar;
            var row=basis.OrbRow(D.Rectangle.Empty,out box,out bar);
            if(row.IsEmpty)throw new Exception("missing initial row");
            var target=new PaintedTarget{Root=(IntPtr)31,Process=42,Scale=z*96,Area=new D.Rectangle(-800,300,basis.Width,basis.Height)};
            Func<InputField> field=()=>new InputField{Manual=true,Painted=target,Caret=Rect.Empty};
            var cursor=new D.Rectangle(row.Right+10*z,108*z,2*z,19*z);
            Func<bool,D.Rectangle,DraftFrame> sample=(on,mask)=>{
                var pixels=(int[])basis.Pixels.Clone();
                if(on)for(int y=cursor.Top;y<cursor.Bottom;y++)for(int x=cursor.Left;x<cursor.Right;x++)pixels[y*basis.Width+x]=0x00c375;
                for(int y=mask.Top;y<mask.Bottom;y++)for(int x=mask.Left;x<mask.Right;x++)pixels[y*basis.Width+x]=0x215dd7;
                return new DraftFrame(pixels,basis.Width,z*96);
            };
            var oldMask=new D.Rectangle(row.Right+10*z,row.Top-3*z,36*z,34*z);
            sample(true,oldMask).OrbRow(oldMask,out box,out bar);
            if(!bar.IsEmpty)throw new Exception("fixture did not reproduce covered caret");
            var next=ChatOrb(field(),null,sample(true,D.Rectangle.Empty),D.Rectangle.Empty,1000);
            if(next==null||next.Caret.Right!=cursor.Right+target.Area.X)throw new Exception("punctuation advance");
            var anchor=next.Caret;var maskNow=oldMask;maskNow.X=(int)anchor.Right-target.Area.X+10*z;maskNow.Inflate(2,2);
            if(maskNow.IntersectsWith(cursor))throw new Exception("orb covers cursor");
            int now=1000;
            for(int i=0;i<36;i++){
                now+=i<9?260:410;
                var frame=sample((now/500)%2==0,maskNow);
                var current=ChatOrb(field(),next,frame,maskNow,now);
                if(current==null||current.Caret!=anchor||current.OrbSeen!=now)throw new Exception("blinking orb at "+now);
                next=current;
            }
            chat.Border=false;
            if(ChatOrb(field(),next,chat.Draw(),maskNow,now+410)!=next||ChatOrb(field(),next,chat.Draw(),maskNow,now+801)!=null)throw new Exception("bounded frame hold");
            if(HoldOrb(next,new PaintedTarget{Root=(IntPtr)32},now+260)!=null||HoldOrb(null,target,now+260)!=null)throw new Exception("stale orb target");
            chat.Border=true;chat.Blink=true;chat.Text="第一行文字\n明天。继续输入更多文字";
            var grown=ChatOrb(field(),next,chat.Draw(),maskNow,now+520);
            if(grown==null||grown.Caret.Right<=anchor.Right+30*z)throw new Exception("typing after hold");
            chat.Text="";if(ChatOrb(field(),grown,chat.Draw(),maskNow,now+780)!=null)throw new Exception("empty composer held");
            chat.HasButton=false;if(ChatOrb(field(),grown,chat.Draw(),maskNow,now+780)!=null)throw new Exception("sent composer held");
        }
    }
    static void CheckChatOrb(){
        foreach(int z in new[]{1,2})foreach(bool dark in new[]{false,true}){
            CheckOrbSequence(z,dark);
            using(var chat=new ChatCanvas(z,dark)){
                D.Rectangle box,blink;
                foreach(var blank in new[]{"","  ","\n   "}){
                    chat.Text=blank;
                    for(int k=0;k<2;k++)if(!chat.Draw().OrbRow(D.Rectangle.Empty,out box,out blink).IsEmpty)throw new Exception("empty chat orb");
                }
                chat.Text="你";
                var rounded=chat.Draw();
                // Rounded WeChat composer: horizontal and vertical rules do
                // not meet at the lower left. A square fixture hides this bug.
                for(int y=204*z;y<rounded.Height;y++)for(int x=65*z;x<78*z;x++)rounded.Pixels[y*rounded.Width+x]=rounded.Pixels[0];
                var first=rounded.OrbRow(D.Rectangle.Empty,out box,out blink);
                if(first.IsEmpty||blink.IsEmpty||!box.Contains(first)||Math.Abs(first.Right-chat.LastEnd*z)>9*z)throw new Exception("single glyph "+first+" / "+chat.LastEnd+" / "+blink);
                chat.Text="Hello, 你好";
                var second=chat.Draw().OrbRow(D.Rectangle.Empty,out box,out blink);
                if(second.Right<=first.Right+20*z||!blink.IsEmpty)throw new Exception("text growing "+second);
                chat.Text="Hello, 你好\n明天";chat.CaretRow=0;chat.CaretOffset=20;
                var tail=chat.Draw().OrbRow(D.Rectangle.Empty,out box,out blink);
                if(tail.Y<first.Y+16*z||Math.Abs(tail.Right-chat.LastEnd*z)>9*z||blink.IsEmpty)throw new Exception("last chat line "+tail);
                var frame=chat.Draw();var mask=new D.Rectangle(tail.Right+10*z,tail.Top-3*z,36*z,34*z);
                for(int y=mask.Top;y<mask.Bottom;y++)for(int x=mask.Left;x<mask.Right;x++)frame.Pixels[y*frame.Width+x]=0xff6633;
                if(frame.OrbRow(mask,out box,out blink)!=tail)throw new Exception("orb feedback");
                chat.Blink=false;chat.Text="word";frame=chat.Draw();
                for(int y=86*z;y<108*z;y++)for(int x=chat.LastEnd*z;x<(chat.LastEnd+2)*z;x++)frame.Pixels[y*frame.Width+x]=0x07c160;
                if(frame.OrbRow(D.Rectangle.Empty,out box,out blink).IsEmpty||blink.IsEmpty)throw new Exception("green caret");
                chat.Text="";frame=chat.Draw();
                for(int y=86*z;y<108*z;y++)for(int x=80*z;x<82*z;x++)frame.Pixels[y*frame.Width+x]=0x07c160;
                if(!frame.OrbRow(D.Rectangle.Empty,out box,out blink).IsEmpty)throw new Exception("green caret alone");
                chat.Text="word";chat.Attachment=true;if(!chat.Draw().OrbRow(D.Rectangle.Empty,out box,out blink).IsEmpty)throw new Exception("attachment orb");
                chat.Attachment=false;chat.HasButton=false;
                if(!chat.Draw().OrbRow(D.Rectangle.Empty,out box,out blink).IsEmpty)throw new Exception("disabled send orb");
                chat.HasButton=true;chat.Border=false;
                if(!chat.Draw().OrbRow(D.Rectangle.Empty,out box,out blink).IsEmpty)throw new Exception("missing border orb");
                if(chat.Selects+chat.Reads+chat.Pastes!=0)throw new Exception("orb interaction");
            }
        }
    }
    static void CheckPublication(){
        var p=new DraftPublication(9);var h=(IntPtr)7;
        if(p.Poll(9,h,1,1,true,60)||p.Failure!="未检测到复制"||p.Poll(10,IntPtr.Zero,0,1,false,20)||p.Poll(10,h,1,1,false,20)||p.Failure!="没有纯文本格式")throw new Exception("draft publication delay");
        if(p.Poll(11,h,1,1,true,60)||p.Poll(11,h,1,1,true,60)||!p.Poll(11,h,1,1,true,60)||p.Failure!=null||p.Sequence!=11)throw new Exception("staged Unicode publication");
        p=new DraftPublication(9);p.Poll(10,h,1,1,true,60);
        if(!p.Poll(11,h,1,1,true,60)||p.Sequence!=10||!p.Disowned||p.Failure!="剪贴板序号已变化")throw new Exception("second publication");
        p=new DraftPublication(9);
        if(!p.Poll(10,h,2,1,true,60)||p.Sequence!=9||p.Failure!="剪贴板所有者已变化")throw new Exception("foreign publication");
        p=new DraftPublication(9);p.Poll(10,h,1,1,false,20);
        if(!p.Poll(11,(IntPtr)8,1,1,true,60)||!p.Disowned)throw new Exception("same process but different owner");
        p=new DraftPublication(9);p.Poll(10,h,1,1,false,20);
        if(!p.Poll(11,h,1,1,true,141)||!p.Disowned)throw new Exception("late clipboard change");
    }
    static async Task<InputSnapshot> SimulatePreview(ChatCanvas chat,Func<byte[],System.Threading.CancellationToken,Task<string>> recognize){
        var view=chat.Exchange();
        view.Prepare=()=>{throw new Exception("clipboard touched during preview");};
        view.Press=k=>{throw new Exception("key during preview");};
        var manual=ManualChat();
        var session=new DraftSession{Target=manual.Field.Painted,Context=12,Created=(uint)Environment.TickCount};
        var review=await PreviewDraft(view,manual,session,recognize);
        if(chat.Selects!=0||chat.Reads!=0||chat.Pastes!=0||chat.Collapses!=0||chat.Selected)throw new Exception("preview changed draft");
        return review;
    }
    async Task CheckReviewReplacement(){
        using(var chat=new ChatCanvas(2){Text="你好",Border=true}){
            var review=await SimulatePreview(chat,RecognizeDraft);var session=review.Session;
            if(review.Text!="你好")throw new Exception("Chinese draft OCR: "+review.Text);
            if(!review.CanVerifyDraft||review.CanDirect||review.Writable||!review.Field.Manual)throw new Exception("unsafe review authority");
            var card=new InputCard(this,review);card.Host.Left=-5000;card.Host.Top=-5000;card.Host.Opacity=0;
            try{card.Host.Show();await card.CheckDraftActions();}finally{card.Host.Close();}
            review.Text="你们好";
            if(await VerifyAndApplyDraft(review,"Hello",chat.Exchange())!=null||chat.Selects!=0)throw new Exception("manual text can write");
            review.Text=review.Value;session.Context=0;
            if(await VerifyAndApplyDraft(review,"Hello",chat.Exchange())!=null||chat.Selects!=0)throw new Exception("missing context");
            session.Context=12;
            var denied=chat.Exchange();denied.Prepare=()=>{throw UnsafeClipboard("模拟格式");};
            try{await VerifyAndApplyDraft(review,"Hello",denied);throw new Exception("unsafe backup accepted");}catch(SelectionCopyException){}
            if(chat.Selects!=0||chat.Pastes!=0)throw new Exception("clipboard failure mutated draft");
            chat.Text="您好";
            try{await VerifyAndApplyDraft(review,"Hello",chat.Exchange());throw new Exception("OCR mismatch accepted");}catch(SelectionCopyException){}
            if(chat.Pastes!=0||chat.Selected||chat.Text!="您好")throw new Exception("stale draft was overwritten");
            chat.Text="你好";
            var failed=chat.Exchange();failed.Copy=valid=>Task.FromResult<string>(null);
            try{await VerifyAndApplyDraft(review,"Hello",failed);throw new Exception("OCR-only write");}catch(SelectionCopyException){}
            if(chat.Pastes!=0||chat.Selected)throw new Exception("missing fresh text");
            int reads=chat.Reads;
            var applied=await VerifyAndApplyDraft(review,"Hello",chat.Exchange());
            if(applied==null||!applied.Writable||applied.Field.Manual||!review.Field.Manual||review.Writable||applied.CanDirect||chat.Pastes!=1||chat.Reads!=reads+2||chat.Text!="Hello")throw new Exception("verified OCR replacement");
            var undone=await VerifyAndApplyDraft(applied,review.Value,chat.Exchange());
            if(undone==null||chat.Text!="你好"||chat.Pastes!=2||chat.Selected)throw new Exception("verified review undo");
        }
    }
    async Task CheckParagraphs(){
        var layout=new DraftLayout{Bounds=new D.Rectangle(0,0,500,160),Pitch=20};
        layout.Rows.Add(new D.Rectangle(8,8,480,15));layout.Rows.Add(new D.Rectangle(8,28,80,15));
        if(layout.Join(new[]{"一条红裙","子"})!="一条红裙子"||layout.Join(new[]{"a blue","lake"})!="a blue lake")throw new Exception("soft break");
        layout.Rows[1]=new D.Rectangle(28,28,80,15);
        if(layout.Join(new[]{"first","second"})!="first\nsecond")throw new Exception("paragraph indent");
        foreach(int scale in new[]{1,2})foreach(bool night in new[]{false,true})using(var chat=new ChatCanvas(scale,night){Border=true,Text="今天天气怎么样\n你好",CaretRow=0,CaretOffset=44}){
            var review=await SimulatePreview(chat,RecognizeDraft);
            if(!review.CanVerifyDraft||review.Text!=chat.Text)throw new Exception("middle caret OCR "+scale+" "+night+": "+review.Text+" "+review.Hint);
            var original=chat.Text;chat.Text=original.Replace("\n"," ");
            try{await VerifyAndApplyDraft(review,"Hello",chat.Exchange());throw new Exception("changed line break accepted");}catch(SelectionCopyException){}
            if(chat.Pastes!=0||chat.Selected)throw new Exception("invalid draft overwritten");
            chat.Text=original.Replace("\n","\r\n");chat.CaretRow=chat.CaretOffset=-1;
            var receipt=chat.Exchange();receipt.Recognize=RecognizeDraft;
            var applied=await VerifyAndApplyDraft(review,"Weather\nHello",receipt);
            if(applied==null||chat.Pastes!=1||chat.Selected||receipt.Visual==null)throw new Exception("multiline paste");
            if(await VerifyAndApplyDraft(applied,review.Value,chat.Exchange())==null||chat.Text!=review.Value||chat.Pastes!=2)throw new Exception("multiline undo");
        }
        using(var chat=new ChatCanvas(2){Border=true,Text="one\ntwo\n\nfour",CaretRow=1}){
            int n=0;var lines=new[]{"one","two","four"};
            var review=await SimulatePreview(chat,(b,t)=>Task.FromResult(lines[n++]));
            if(!review.CanVerifyDraft||review.Text!=chat.Text)throw new Exception("blank line: "+review.Text+review.Hint);
            n=0;review=await SimulatePreview(chat,(b,t)=>Task.FromResult(++n==2?"":"one"));
            if(!review.RetryDraft||review.CanVerifyDraft||review.ReviewOnly)throw new Exception("missing line accepted");
            review=await SimulatePreview(chat,(b,t)=>{chat.Text="one\ntwo\n\nfive";return Task.FromResult("one");});
            if(!review.RetryDraft||review.CanVerifyDraft)throw new Exception("edit outside caret row");
            chat.StartY=73;review=await SimulatePreview(chat,(b,t)=>Task.FromResult("one"));
            if(review.CanVerifyDraft||!review.ReviewOnly||review.Hint==null)throw new Exception("clipped draft");
        }
        const string paragraph="小男孩有个妹妹，妹妹用硬纸做了一个城堡，可美啦！城堡里有一个蓝色的小湖，还有几只天鹅在水中游来游去，湖边还站着一个姑娘，她肩上披着蓝色的缎带，身上穿一条红裙子，她把一只脚举得高高的，藏在裙子里面，看起来好象也只有一条腿。";
        int wrap=paragraph.IndexOf("裙子",StringComparison.Ordinal)+1;
        using(var chat=new ChatCanvas(2,false,80+wrap*14+28){Border=true,Text=paragraph,WrapAt=wrap}){
            var review=await SimulatePreview(chat,RecognizeDraft);
            if(!review.CanVerifyDraft||review.Text!=paragraph)throw new Exception("long wrap: "+review.Text+review.Hint);
            var card=new InputCard(this,review);card.Host.Left=-5000;card.Host.Top=-5000;card.Host.Opacity=0;
            try{card.Host.Show();card.Start(true);await card.CheckParagraphPreview();}finally{card.Host.Close();}
        }
    }
    static async Task CheckStillComposer(){
        using(var chat=new ChatCanvas(2){Text="你好",Blink=false,SolidGreen=true}){
            D.Rectangle box,bar;var row=chat.Draw().OrbRow(D.Rectangle.Empty,out box,out bar);
            if(bar.IsEmpty||row.IsEmpty)throw new Exception("green fixture");
            Func<DraftView> make=()=>new DraftView{Wait=ms=>Task.FromResult(0),Ready=()=>chat.Active,
                Frame=()=>{chat.SidebarChange=!chat.SidebarChange;return chat.Draw();},ComposerHint=box,InkHint=row,PreviewWithoutCaret=true};
            var manual=ManualChat();var session=new DraftSession{Target=manual.Field.Painted,Context=12};
            var result=await PreviewDraft(make(),manual,session,RecognizeDraft);
            if(result.Text!="你好"||!result.CanVerifyDraft||result.Writable)throw new Exception("static green preview: "+result.Hint);
            chat.SolidGreen=false;
            result=await PreviewDraft(make(),ManualChat(),session,RecognizeDraft);
            if(result.Text!="你好"||!result.ReviewOnly||result.CanVerifyDraft||result.Session!=null)throw new Exception("cursorless preview: "+result.Hint);
            var io=chat.Exchange();io.ComposerHint=box;
            if(await io.FindBlink()!=null||io.Unblinking!=null)throw new Exception("missing cursor became writable");
            chat.Text="你好世界";
            result=await PreviewDraft(make(),ManualChat(),session,(b,t)=>{throw new Exception("stale hint");});
            if(!result.RetryDraft)throw new Exception("stale ink accepted");
            var lost=make();lost.Ready=()=>lost.Block(DraftStop.Focus);
            if(!(await PreviewDraft(lost,ManualChat(),session,RecognizeDraft)).Hint.Contains("焦点"))throw new Exception("lost focus diagnostic");
        }
    }
    async Task CheckDraftReview(){
        await CheckStillComposer();
        CheckPublication();await CheckReviewReplacement();await CheckParagraphs();
        foreach(int scale in new[]{1,2})foreach(bool dark in new[]{false,true})using(var chat=new ChatCanvas(scale,dark){Text="今天天气怎么样",Border=true}){
            var review=await SimulatePreview(chat,RecognizeDraft);
            if(review.Text!=chat.Text||!review.CanVerifyDraft)throw new Exception("weather draft OCR "+scale+" / "+dark+" / "+review.Text+" / "+review.Hint);
            if(scale==2&&!dark){
                var card=new InputCard(this,review);card.Host.Left=-5000;card.Host.Top=-5000;card.Host.Opacity=0;
                try{card.Host.Show();card.Start(true);await card.CheckWeatherPreview();}finally{card.Host.Close();}
            }
            var caret=new D.Rectangle((int)review.Field.Caret.X,(int)review.Field.Caret.Y,(int)review.Field.Caret.Width,(int)review.Field.Caret.Height);
            var line=chat.Draw().Composer(caret).Rows[0];
            if(line.IsEmpty||line.Top<74*scale||line.Bottom>=120*scale||line.Left<69*scale||line.Right>230*scale)throw new Exception("draft crop includes outside content");
        }
        foreach(string text in new[]{"hello","测试Word翻译"})using(var chat=new ChatCanvas(2){Text=text,Border=true}){
            var review=await SimulatePreview(chat,RecognizeDraft);
            if(!text.Equals(review.Text,StringComparison.OrdinalIgnoreCase))throw new Exception("mixed draft OCR: "+review.Text);
        }
        using(var chat=new ChatCanvas{Text="hello",Border=true}){
            var review=await SimulatePreview(chat,(b,t)=>{chat.SidebarChange=true;return Task.FromResult("hello");});
            if(!review.CanVerifyDraft)throw new Exception("sidebar invalidated preview");
            review=await SimulatePreview(chat,(b,t)=>{chat.Text="hallo";return Task.FromResult("hello");});
            if(!review.RetryDraft||review.Session!=null||review.ReviewOnly||!string.IsNullOrEmpty(review.Text))throw new Exception("stale OCR after edit");
            review=await SimulatePreview(chat,(b,t)=>{chat.Active=false;return Task.FromResult("hallo");});chat.Active=true;
            if(!review.RetryDraft||review.Session!=null)throw new Exception("stale OCR after switch");
            review=await SimulatePreview(chat,(b,t)=>Task.FromResult(""));
            var card=new InputCard(this,review);card.Host.Left=-5000;card.Host.Top=-5000;card.Host.Opacity=0;
            try{card.Host.Show();card.Start(true);card.CheckDraftRetry();}finally{card.Host.Close();}
            chat.Attachment=true;
            if(!(await SimulatePreview(chat,(b,t)=>{throw new Exception("unexpected attachment OCR");})).RetryDraft)throw new Exception("attachment not detected");
            chat.Attachment=false;chat.Border=false;
            if(!(await SimulatePreview(chat,(b,t)=>{throw new Exception("unbounded OCR");})).RetryDraft)throw new Exception("border guard");
        }
        using(var chat=new ChatCanvas{Text="hello",Border=true,KeepSelection=true}){
            var io=chat.Exchange();io.Copy=valid=>Task.FromResult<string>(null);
            if(await io.Run(chat.Text,"test")!=null||chat.Collapses!=1||io.CollapseIssue==null||!io.Selected||chat.Pastes!=0)throw new Exception("unconfirmed collapse");
        }
        using(var chat=new ChatCanvas{Text="hello",Border=true}){
            var io=chat.Exchange();io.Copy=valid=>{chat.Text="hello!";return Task.FromResult<string>(null);};
            if(await io.Run(chat.Text,"test")!=null||chat.Collapses!=0||chat.Pastes!=0)throw new Exception("changed selection collapsed");
        }
        using(var chat=new ChatCanvas{Text="hello",Border=true}){
            var io=chat.Exchange();io.Copy=valid=>{chat.SidebarChange=true;return Task.FromResult(chat.Text);};
            if(await io.Run(chat.Text,"test")!="test"||io.Selected||chat.Selected||chat.Pastes!=1)throw new Exception("unrelated repaint blocked copy");
        }
    }
    static async Task CheckPasteReceipt(){
        const string weather="今天天气怎么样",english="How's the weather today?";
        using(var chat=new ChatCanvas(2){Text=weather,Border=true,GreenSelection=true}){
            var review=await SimulatePreview(chat,RecognizeDraft);
            var io=chat.Exchange();io.Recognize=RecognizeDraft;
            var applied=await VerifyAndApplyDraft(review,english,io);
            if(applied==null||chat.Text!=english||chat.Pastes!=1||chat.Reads!=1||chat.Selects!=1||chat.Selected||chat.Collapses!=0)
                throw new Exception("visual weather receipt: "+io.Details());
            chat.Text=english+"!";
            try{await VerifyAndApplyDraft(applied,weather,chat.Exchange());throw new Exception("unsafe undo");}catch(SelectionCopyException){}
            if(chat.Text!=english+"!"||chat.Pastes!=1||chat.Selected)throw new Exception("undo after edit");
            chat.Text=english;io=chat.Exchange();io.Recognize=RecognizeDraft;
            var undone=await VerifyAndApplyDraft(applied,weather,io);
            if(undone==null||chat.Text!=weather||chat.Pastes!=2||chat.Reads!=3||chat.Selected)throw new Exception("visual undo");
        }
        using(var chat=new ChatCanvas(2){Text=weather,Border=true,GreenSelection=true}){
            var io=chat.Exchange();io.Recognize=(b,t)=>Task.FromResult(english.Replace("'","’"));
            int prepared=0;io.Prepare=()=>Task.FromResult(++prepared);
            if(await io.Run(weather,english)!=english||chat.Reads!=2||chat.Pastes!=1||chat.Collapses!=1||chat.Selected||prepared!=1)throw new Exception("strict readback fallback");
        }
        using(var chat=new ChatCanvas(2){Text=weather,Border=true}){
            var io=chat.Exchange();io.Recognize=(b,t)=>{chat.Text="changed";return Task.FromResult(english);};
            if(await io.Run(weather,english)!=null||chat.Selects!=1||chat.Selected||chat.Pastes!=1||chat.Text!="changed")throw new Exception("stale visual receipt");
        }
        using(var chat=new ChatCanvas(2){Text=weather,Border=true}){
            var review=await SimulatePreview(chat,RecognizeDraft);
            var io=chat.Exchange();io.Recognize=(b,t)=>{throw new OperationCanceledException();};
            var copy=io.Copy;io.Copy=valid=>io.Attempted?Task.FromResult<string>(null):copy(valid);
            try{await VerifyAndApplyDraft(review,english,io);throw new Exception("false receipt");}
            catch(DraftReceiptException ex){if(!ex.Message.Contains("回填后读取文字")||!ex.Message.Contains("超时"))throw;}
            if(chat.Pastes!=1||chat.Text!=english||chat.Selected||chat.Collapses!=1)throw new Exception("failed fallback selection");
            if(await io.Run(english,weather)!=null||chat.Pastes!=1)throw new Exception("duplicate paste on retry");
        }
        using(var chat=new ChatCanvas(2){Text=weather,Border=true}){
            var io=chat.Exchange();io.Recognize=(b,t)=>Task.FromResult("");io.BackupCurrent=()=>!io.Attempted;
            if(await io.Run(weather,english)!=null||chat.Pastes!=1||chat.Selects!=1||chat.Selected)throw new Exception("new clipboard during OCR");
        }
    }
    static async Task CheckDraftStability(){
        using(var chat=new ChatCanvas{Border=false}){
            var io=chat.Exchange();
            if(await io.Run(chat.Text,"test")!=null||chat.Selects!=0||chat.Pastes!=0)throw new Exception("unlocated composer selected");
        }
        using(var chat=new ChatCanvas{GreenSelection=true}){
            var io=chat.Exchange();int waits=0;
            io.Wait=ms=>{if(chat.Selected)chat.ShowSelection=++waits>=12;return Task.FromResult(0);};
            if(await io.Run(chat.Text,"test")!=null||chat.Selected||chat.Collapses!=1||chat.Reads!=0||chat.Pastes!=0||!io.Collapsed)
                throw new Exception("late highlight cleanup: "+io.Details());
        }
        using(var chat=new ChatCanvas{GreenSelection=true}){
            var io=chat.Exchange();int waits=0;
            io.Wait=ms=>{if(chat.Selected&&++waits==2)chat.TrimHighlight=36;return Task.FromResult(0);};
            if(await io.Run(chat.Text,"test")!=null||chat.Collapses!=0||chat.Pastes!=0||chat.Reads!=0)throw new Exception("changed highlight adopted");
        }
        using(var chat=new ChatCanvas{GreenSelection=true}){
            var io=chat.Exchange();int checks=0;
            io.Ready=()=>!chat.Selected||++checks!=2;
            if(await io.Run(chat.Text,"test")!=null||chat.Collapses!=0||chat.Reads!=0||chat.Pastes!=0)throw new Exception("refocused selection reused");
        }
        using(var chat=new ChatCanvas{ShowSelection=false}){
            var io=chat.Exchange();
            if(await io.Run(chat.Text,"test")!=null||chat.Collapses!=0||chat.Pastes!=0||chat.Reads!=0||io.CollapseIssue==null)throw new Exception("blind cleanup");
        }
        using(var chat=new ChatCanvas()){
            var io=chat.Exchange();int waits=0;
            io.Wait=ms=>{if(chat.Selected&&++waits==2)throw new InvalidOperationException();return Task.FromResult(0);};
            try{await io.Run(chat.Text,"test");throw new Exception("highlight exception hidden");}catch(InvalidOperationException){}
            if(chat.Selected||chat.Collapses!=1||chat.Pastes!=0||chat.Reads!=0)throw new Exception("exception cleanup");
        }
        foreach(string mode in new[]{"clipboard","focus","selection","owner","twice","mismatch","after"})using(var chat=new ChatCanvas()){
            var io=chat.Exchange();bool current=true;int failures=0;
            io.BackupCurrent=()=>current;
            io.Wait=ms=>{
                if(ms==85){
                    if(mode=="clipboard")current=false;
                    if(mode=="focus")chat.Active=false;
                    if(mode=="selection")chat.TrimHighlight=28;
                }
                return Task.FromResult(0);
            };
            var read=io.Copy;
            io.Copy=valid=>{
                if(mode=="after"&&!io.Attempted)return read(valid);
                failures++;io.Reason=mode=="owner"?"剪贴板所有者已变化":"未检测到复制";
                return Task.FromResult(mode=="mismatch"?chat.Text+"!":null);
            };
            if(await io.Run(chat.Text,"test")!=null||failures!=(mode=="twice"?2:1)||io.Retried!=(mode=="twice")||
               chat.Pastes!=(mode=="after"?1:0)||chat.Collapses!=((mode=="focus"||mode=="selection")?0:1))throw new Exception("retry guard: "+mode+" / "+io.Details());
        }
    }
    static async Task CheckDraftRepaints(){
        int accepted=0,rejected=0;
        foreach(int scale in new[]{1,2})foreach(bool night in new[]{false,true})
        foreach(string mode in new[]{"growth","jitter","tint","glyph","cursor","together"})
        using(var chat=new ChatCanvas(scale,night){Text="How is the weather?\nTomorrow at 3?",GreenSelection=true,CaretRow=0,CaretOffset=44}){
            var io=chat.Exchange();int ticks=0;bool all=mode=="together";bool edge=false;
            io.Wait=ms=>{
                if(chat.Selected&&!io.Attempted){
                    ticks++;
                    if(mode=="growth"||all)chat.TrimHighlight=ticks==1?40:ticks==2?20:0;
                    if(mode=="jitter"||all){
                        int wobble=all?4:2;
                        if(ticks>=wobble)chat.TrimHighlight=ticks==wobble?1:0;
                    }
                    if(mode=="cursor"||all)chat.Flash=ticks%2==1;
                    if(mode=="tint"||all)chat.Fade=ticks%2==1?34:12;
                }
                return Task.FromResult(0);
            };
            io.Frame=()=>{
                var f=chat.Draw();
                if(chat.Selected&&chat.Reads>0&&!io.Attempted&&(mode=="glyph"||all)){
                    // Repaint a mixed text pixel, not the highlight background.
                    for(int y=88*scale;y<105*scale;y++)for(int x=82*scale;x<110*scale;x++){
                        int i=y*f.Width+x,c=f.Pixels[i],g=(c>>8)&255;
                        if(night?(g>=242&&g<=249):(g>=80&&g<=155)){
                            f.Pixels[i]=c+(night?-1:1)*0x0e0000;edge=true;return f;
                        }
                    }
                }
                return f;
            };
            var copy=io.Copy;
            io.Copy=async valid=>{
                string text=await copy(valid);
                if(!io.Attempted){
                    if(mode=="tint"||all)chat.Fade=0;
                    if(mode=="cursor"||all)chat.Flash=!chat.Flash;
                    if(!valid())return null;
                }
                return text;
            };
            io.Recognize=(image,token)=>Task.FromResult("Test");
            var result=await io.Run(chat.Text,"Test");
            string expected=mode=="growth"?"等待高亮展开":mode=="jitter"?"等待边界稳定":mode=="cursor"?"光标闪烁":mode=="glyph"?"字形边缘重绘":"高亮变色";
            if(result!="Test"||chat.Pastes!=1||chat.Selected||chat.Reads!=1||!io.Details().Contains(expected)||((mode=="glyph"||all)&&!edge))
                throw new Exception("repaint "+mode+" "+scale+" / "+night+" / "+ticks+" / "+edge+" / "+io.Details());
            accepted++;
        }
        foreach(string mode in new[]{"edit","trim","jitterAfter","lost","outside","focus","context","clipboard","partial","evade","shift","mismatch","dispatch"})
        using(var chat=new ChatCanvas(2){GreenSelection=true,Text="How is the weather?\nTomorrow at 3?",CaretRow=0,CaretOffset=44}){
            var io=chat.Exchange();int ticks=0;
            io.Wait=ms=>{
                if(chat.Selected){
                    ticks++;
                    if(mode=="partial")chat.TrimHighlight=40;
                    if(mode=="shift"&&ticks==2)chat.StartY+=3;
                    if(mode=="evade"&&ticks==2)chat.Text=chat.Text.Replace("3","8");
                }
                return Task.FromResult(0);
            };
            io.Ready=()=>chat.Active&&(mode!="context"||chat.Reads==0||io.Block(DraftStop.Context));
            io.BackupCurrent=()=>mode!="clipboard"||chat.Reads==0;
            var copy=io.Copy;
            io.Copy=async valid=>{
                if(mode=="dispatch"){io.Block(DraftStop.Focus);return null;}
                string actual=await copy(valid);
                if(mode=="edit")chat.Text=actual.Replace("3","8");
                if(mode=="trim")chat.TrimHighlight=30;
                if(mode=="jitterAfter")chat.TrimHighlight=1;
                if(mode=="lost")chat.Selected=false;
                if(mode=="outside")chat.Attachment=true;
                if(mode=="focus")chat.Active=false;
                return mode=="mismatch"?actual+"!":actual;
            };
            if(await io.Run(chat.Text,"Test")!=null||chat.Pastes!=0||io.Retried||chat.Reads>1||
               (chat.Collapses>0&&mode!="mismatch"&&mode!="clipboard")||io.Outcome()=="窗口或输入状态未确认")throw new Exception("unsafe repaint: "+mode+" / "+io.Details());
            if((mode=="focus"||mode=="dispatch")&&io.Stop!=DraftStop.Focus||mode=="context"&&io.Stop!=DraftStop.Context||mode=="lost"&&io.Stop!=DraftStop.Missing||
               mode=="jitterAfter"&&io.Stop!=DraftStop.Boundary||mode=="edit"&&io.Stop!=DraftStop.Ink||mode=="mismatch"&&io.Reason!="实际文字不一致")
                throw new Exception("wrong diagnosis: "+mode+" / "+io.Details());
            if(mode=="partial"&&io.Stop!=DraftStop.Partial||mode=="clipboard"&&io.Reason!="剪贴板序号已变化"||
                mode=="focus"&&io.Stage!="复制后复核选区"||mode=="dispatch"&&io.Stage!="复制前复核选区")throw new Exception("wrong stage "+io.Details());
            rejected++;
        }
        System.IO.File.WriteAllText("draft-repaint.txt",accepted+" simulated repaints verified with one paste each; "+rejected+" unsafe changes rejected without pasting.");
    }
    static void PaintPatch(DraftFrame frame,int x,int y,int w,int h,int color){
        for(int row=frame.Px(y);row<frame.Px(y+h);row++)for(int col=frame.Px(x);col<frame.Px(x+w);col++)
            frame.Pixels[row*frame.Width+col]=color;
    }
    // Exercise the exact two transitions where a change outside both highlight
    // masks previously failed: acquiring the selection and reading it back.
    static async Task CheckDraftZones(){
        int accepted=0,blocked=0;
        foreach(int scale in new[]{1,2})foreach(bool dark in new[]{false,true})
        foreach(string mode in new[]{"start","end","fringe","background","surface","combined","afterCopy"})
        using(var chat=new ChatCanvas(scale,dark){Text="天气怎么样\nHow is the weather?",GreenSelection=true,CaretRow=0,CaretOffset=28}){
            int frames=0;var io=chat.Exchange();
            io.Frame=()=>{
                var frame=chat.Draw();if(!chat.Selected||io.Attempted)return frame;
                if(mode=="afterCopy"?chat.Reads==0:++frames%2==1)return frame;
                int ink=dark?0xffffff:0;
                if(mode=="surface"){
                    for(int y=77*scale;y<173*scale;y++)for(int x=74*scale;x<574*scale;x++){
                        int i=y*frame.Width+x;
                        if((frame.Pixels[i]&0xffffff)==(dark?0x222222:0xffffff))frame.Pixels[i]=dark?0x303030:0xf1f1f1;
                    }
                }
                if(mode=="start")PaintPatch(frame,79,86,1,22,ink);
                if(mode=="end"||mode=="combined"||mode=="afterCopy")PaintPatch(frame,chat.LastEnd,108,1,22,ink);
                if(mode=="fringe"||mode=="combined")PaintPatch(frame,84,85,40,1,dark?0x2e3230:0xeffbf6);
                if(mode=="background"||mode=="combined")PaintPatch(frame,80,143,450,20,dark?0x303030:0xf1f1f1);
                return frame;
            };
            io.Recognize=(image,token)=>Task.FromResult("test");
            var result=await io.Run(chat.Text,"test");
            string note=io.Summary(false,result!=null,50);
            string label=mode=="start"?"行首光标细线":mode=="fringe"?"高亮边缘重绘":mode=="background"||mode=="surface"?"大片背景刷新":"行尾光标细线";
            if(result!="test"||chat.Pastes!=1||chat.Reads!=1||chat.Selected||!note.Contains(label)||note.Contains("天气")||note.Contains("test")||
               mode=="combined"&&(!note.Contains("大片背景刷新")||!note.Contains("高亮边缘重绘")))throw new Exception("zone "+mode+" / "+scale+" / "+dark+" / "+note);
            accepted++;
        }
        foreach(string mode in new[]{"short","wide","two","far","newRow","extraText","faintText","attachment","tinted","tintedRow","lightTile","mix","changedText"})
        foreach(int when in new[]{0,1,2})using(var chat=new ChatCanvas(2){GreenSelection=true,CaretOffset=28}){
            int frames=0;var io=chat.Exchange();
            io.Frame=()=>{
                var frame=chat.Draw();if(!chat.Selected||io.Attempted||when==1&&frames++==0||when==2&&chat.Reads==0)return frame;
                if(mode=="extraText"){chat.ExtraLine=true;return chat.Draw();}
                if(mode=="short")PaintPatch(frame,chat.LastEnd,88,1,14,0);
                if(mode=="wide")PaintPatch(frame,chat.LastEnd,86,2,22,0);
                if(mode=="two"){PaintPatch(frame,chat.LastEnd,86,1,22,0);PaintPatch(frame,79,86,1,22,0);}
                if(mode=="far")PaintPatch(frame,350,86,1,22,0);
                if(mode=="newRow")PaintPatch(frame,84,122,6,12,0);
                if(mode=="faintText")PaintPatch(frame,350,86,2,14,0xf1f1f1);
                if(mode=="attachment")PaintPatch(frame,300,118,45,36,0x808080);
                if(mode=="tinted")PaintPatch(frame,300,90,12,12,0xb2edd5);
                if(mode=="tintedRow")PaintPatch(frame,300,135,14,14,0xb2edd5);
                if(mode=="lightTile")PaintPatch(frame,300,135,50,20,0xf1f1f1);
                if(mode=="mix"||mode=="changedText"){
                    PaintPatch(frame,80,143,450,20,0xf1f1f1);
                    if(mode=="mix")PaintPatch(frame,100,145,9,14,0);
                }
                return frame;
            };
            if(mode=="changedText")io.Copy=valid=>{chat.Reads++;return Task.FromResult(chat.Text+"!");};
            if(await io.Run(chat.Text,"test")!=null||chat.Pastes!=0||io.Retried||mode!="changedText"&&(chat.Collapses!=0||chat.Reads!=(when==2?1:0)))
                throw new Exception("unsafe zone "+mode+" / "+when+" / "+io.Details());
            if(mode=="short"&&io.Stop!=DraftStop.Margin||mode=="far"&&io.Stop!=DraftStop.Outside||mode=="newRow"&&io.Stop!=DraftStop.OtherRow||
                (mode=="tinted"||mode=="tintedRow")&&io.Stop!=DraftStop.Detached||mode=="changedText"&&io.Reason!="实际文字不一致")throw new Exception("zone diagnosis "+mode+" / "+io.Details());
            blocked++;
        }
        System.IO.File.WriteAllText("draft-zones.txt",accepted+" simulated outside repaints verified with exactly one paste; "+blocked+" unsafe changes stopped before paste.");
    }
    static async Task StressDraftExchange(){
        const int total=80;int retries=0,success=0,virtualMs=0,maxMs=0;
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        for(int i=0;i<total;i++)using(var chat=new ChatCanvas(1+i%2,(i/2)%2!=0){GreenSelection=i%5!=0}){
            string a="今天天气怎么样",b="How's the weather?";
            if(i%3==0){a+="\n你好";b+="\nHello";}
            string next=i%7<3?a:b;chat.Text=next==a?b:a;
            var io=chat.Exchange();int waited=0,paint=0,delay=i%4==0?7:i%3;
            // Simulate the geometry hint supplied by an already reviewed preview.
            int scale=1+i%2;io.ComposerHint=new D.Rectangle(74*scale,77*scale,500*scale,96*scale);
            io.Frame=()=>{chat.SidebarChange=!chat.SidebarChange;return chat.Draw();};
            io.Wait=ms=>{
                waited+=ms;
                if(chat.Selected){
                    chat.ShowSelection=++paint>delay;
                    chat.Fade=Math.Max(0,3-(paint-delay))*14;
                }
                return Task.FromResult(0);
            };
            var copy=io.Copy;int calls=0;
            io.Copy=valid=>{
                if(++calls==1&&i%4==1){io.Reason="剪贴板读取失败";return Task.FromResult<string>(null);}
                return copy(valid);
            };
            if(i%2==1)io.Recognize=(image,token)=>Task.FromResult(chat.Text.Split('\n')[0]);
            string result=await io.Run(chat.Text,next);
            if(result!=next||chat.Text!=next||chat.Selected||chat.Pastes!=1||io.Retried!=(i%4==1))
                throw new Exception("stress #"+i+" / "+io.Details()+" / "+chat.Pastes+" / "+paint);
            if(io.Retried)retries++;
            success++;virtualMs+=waited;maxMs=Math.Max(maxMs,waited);
        }
        elapsed.Stop();
        System.IO.File.WriteAllText("draft-stress.txt",string.Format("Synthetic composer, mock OCR/clipboard/keys: {0}/{1} verified, single paste each; {2} read retries. Wall total {3} ms, mean {4:F1} ms. Simulated waits mean {5:F1} ms, max {6} ms.",success,total,retries,elapsed.ElapsedMilliseconds,elapsed.Elapsed.TotalMilliseconds/total,(double)virtualMs/total,maxMs));
    }
    async Task CheckPaintedDraft(){
        await CheckDraftStability();await CheckDraftRepaints();await CheckDraftZones();await StressDraftExchange();
        await CheckDraftReview();await CheckPasteReceipt();
        foreach(int scale in new[]{1,2})foreach(bool dark in new[]{false,true})using(var chat=new ChatCanvas(scale,dark)){
            string original=chat.Text;
            if(await chat.Exchange().Run(original,"明天下午三点？")!="明天下午三点？"||chat.Pastes!=1||chat.Selected)throw new Exception("painted replace");
            if(await chat.Exchange().Run(chat.Text,original)!=original||chat.Pastes!=2||chat.Selected)throw new Exception("painted undo");
        }
        using(var chat=new ChatCanvas()){
            var io=chat.Exchange();io.Copy=valid=>{throw new SelectionCopyException("模拟剪贴板变化","内容变化");};
            try{await io.Run(chat.Text,"test");throw new Exception("clipboard race ignored");}catch(SelectionCopyException){}
            if(chat.Selected||chat.Pastes!=0)throw new Exception("clipboard race changed draft");
            io=chat.Exchange();io.Prepare=()=>{chat.Active=false;return Task.FromResult(0);};
            if(await io.Run(chat.Text,"test")!=null||chat.Selects!=1)throw new Exception("focus changed during preflight");
        }
        using(var chat=new ChatCanvas()){
            var io=chat.Exchange();io.BackupCurrent=()=>false;
            try{await io.Run(chat.Text,"test");throw new Exception("stale backup accepted");}catch(SelectionCopyException){}
            if(chat.Selects!=0||chat.Reads!=0||chat.Pastes!=0)throw new Exception("stale backup selected draft");
        }
        using(var chat=new ChatCanvas{HasButton=false})if(await chat.Exchange().Run(chat.Text,"test")!=null||chat.Selects!=0)throw new Exception("no send");
        using(var chat=new ChatCanvas{Blink=false})if(await chat.Exchange().Run(chat.Text,"test")!=null||chat.Selects!=0)throw new Exception("no caret");
        using(var chat=new ChatCanvas{SwitchOnSelect=true})if(await chat.Exchange().Run(chat.Text,"test")!=null||chat.Reads!=0)throw new Exception("focus lost");
        using(var chat=new ChatCanvas{ShowSelection=false})if(await chat.Exchange().Run(chat.Text,"test")!=null||chat.Reads!=0)throw new Exception("no highlight");
        using(var chat=new ChatCanvas{ChangeAfterCopy=true})if(await chat.Exchange().Run(chat.Text,"test")!=null||chat.Pastes!=0)throw new Exception("selection changed");
        using(var chat=new ChatCanvas{Busy=true})if(await chat.Exchange().Run(chat.Text,"test")!=null||chat.Pastes!=0||chat.Selected)throw new Exception("clipboard busy");
        using(var chat=new ChatCanvas{RejectPaste=true})if(await chat.Exchange().Run(chat.Text,"test")!=null||chat.Pastes!=1||chat.Selected)throw new Exception("no retry after paste");
        using(var chat=new ChatCanvas())if(await chat.Exchange().Run("stale","test")!=null||chat.Pastes!=0||chat.Selected)throw new Exception("draft changed");
        var candidate=new PaintedTarget{Bounds=new D.Rectangle(-990,0,980,710),Area=new D.Rectangle(-800,440,780,265),Scale=96};
        CheckChatOrb();
        var busy=DraftStatus(candidate,"正在核对微信草稿…");
        if(busy.ShowActivated||busy.ShowInTaskbar)throw new Exception("draft focus");busy.Close();
        var session=new DraftSession{Epoch=3,Interaction=1,Created=100};
        if(!session.Alive(3,1,101)||session.Alive(3,1,120100)||session.Alive(3,2,101)||session.Alive(4,1,101))throw new Exception("session expiry");
        if(DraftExchange.Plain("\uFFFC")||DraftExchange.Plain(new string('x',16001))||DraftPayload("a\nb").GetText()!="a\r\nb")throw new Exception("plain draft only");
        foreach(DraftKey key in Enum.GetValues(typeof(DraftKey)))foreach(var stroke in Chord(key))if(stroke.Key==13||stroke.Key==9)throw new Exception("send key");
        var f=new InputField{App="weixin",Process=1,Origin=(IntPtr)1,Id=new[]{1},Bounds=new Rect(0,0,800,600)};
        var snap=DraftSnapshot(f,session,"Tomorrow at 3?");
        if(snap.CanDirect||!snap.Writable||!snap.ConfirmOnly||CommitInput(snap,"test",System.Threading.CancellationToken.None)!=null)throw new Exception("draft should require confirmation");
        var card=new InputCard(this,snap);card.Host.Left=-5000;card.Host.Top=-5000;card.Host.Opacity=0;
        card.Host.Show();card.Sample();card.Host.UpdateLayout();await Task.Delay(130);
        SaveSelectionPreview((FrameworkElement)card.Host.Content,"input-wechat.png");card.Host.Close();
    }
}
}
#endif
