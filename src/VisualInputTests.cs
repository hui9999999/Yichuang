#if TESTING
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using D=System.Drawing;
namespace Yichuang {
public partial class Desktop {
    static InputField SampleField(DraftFrame frame,bool custom){
        return new InputField{App=custom?"fixture":"feishu",Manual=true,Id=new[]{2},
            Visual=new VisualEditor{Area=new D.Rectangle(0,0,frame.Width,frame.Height),Dpi=frame.Unit,Custom=custom}};
    }
    static void CheckVisualDetector(){
        var win=new D.Rectangle(50,20,1000,700);var rect=new D.Rectangle(250,590,740,80);
        var zone=InputZone.Create("Editor",win,rect,96);
        if(zone==null||zone.Resolve("Editor",win,96)!=rect||zone.Resolve("Other",win,96)!=D.Rectangle.Empty||
            zone.Resolve("Editor",new D.Rectangle(-1400,0,1200,800),96)!=new D.Rectangle(-1200,670,940,80)||
            zone.Resolve("Editor",new D.Rectangle(0,0,1500,1050),144)!=new D.Rectangle(300,855,1110,120)||
            !zone.Resolve("Editor",win,192).IsEmpty||InputZone.Create("Editor",win,win,96)!=null)throw new Exception("input zone anchors");
        var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
        var persisted=serializer.Deserialize<InputZone>(serializer.Serialize(zone));
        if(persisted.Resolve("Editor",win,96)!=rect)throw new Exception("zone restore");
        var policy=new InputPolicy{Enhanced=true,Compatible=new[]{"fixture"}};
        if(policy.VisualAllowed("feishu")||policy.VisualAllowed("fixture"))throw new Exception("implicit screen access");
        policy.Feishu=true;policy.Zones=new System.Collections.Generic.Dictionary<string,InputZone>{{"fixture",zone}};
        if(!policy.VisualAllowed("lark")||!policy.VisualAllowed("feishu")||!policy.VisualAllowed("fixture")||policy.VisualAllowed("chrome"))throw new Exception("visual allowlist");
        policy.Disabled=new[]{"fixture"};if(policy.VisualAllowed("fixture"))throw new Exception("disabled zone");
        policy.Private=true;if(policy.VisualAllowed("feishu"))throw new Exception("protected zone");
        policy.Private=false;policy.Mode=InputMode.Standard;if(policy.VisualAllowed("feishu"))throw new Exception("standard zone");
        foreach(int dpi in new[]{96,144,192})foreach(bool dark in new[]{true,false}){
            int scale=dpi/48,width=230*scale,height=32*scale,bg=dark?0x222222:0xffffff,ink=dark?0xffffff:0x111111;
            Func<bool,bool,DraftFrame> make=(text,bar)=>{
                var pixels=Enumerable.Repeat(bg,width*height).ToArray();
                for(int y=5*scale;y<14*scale;y++){
                    if(bar)pixels[y*width+26*scale]=ink;
                    if(text&&y>=6*scale&&y<13*scale)for(int x=6*scale;x<24*scale;x++)if(x%7<4)pixels[y*width+x]=ink;
                }
                return new DraftFrame(pixels,width,dpi);
            };
            var frame=make(true,true);var before=VisualOrb(SampleField(frame,true),null,frame,D.Rectangle.Empty,100);
            if(before==null||before.Caret.IsEmpty)throw new Exception("custom anchor "+dpi);
            var after=VisualOrb(SampleField(frame,true),before,make(true,false),D.Rectangle.Empty,560);
            if(after==null||after.Caret!=before.Caret||VisualOrb(SampleField(frame,true),after,make(true,false),D.Rectangle.Empty,2400)!=null)throw new Exception("zone blink dpi="+dpi+" prior="+before.Caret+" after="+(after==null?"null":after.Caret.ToString()));
            if(VisualOrb(SampleField(frame,true),before,make(false,true),D.Rectangle.Empty,580)!=null||VisualOrb(SampleField(frame,true),null,make(true,false),D.Rectangle.Empty,600)!=null)throw new Exception("empty or unfocused zone");
            if(VisualOrb(SampleField(frame,true),before,make(true,true),new D.Rectangle(0,0,width,height),700)!=null)throw new Exception("self mask");
            var changed=make(false,false);if(frame.SameTextPixels(changed,before.Visual.Area))throw new Exception("stale zone accepted");
            var snap=new InputSnapshot{Field=before,ReviewOnly=true,Text="fixture"};
            if(snap.CanVerifyDraft||snap.CanDirect||snap.Writable)throw new Exception("screenshot authorized write");
        }
    }
    // Optional fixtures contain just the composer at 200% scale, never a live window.
    internal static async Task CheckWeixinCrop(string path){
        using(var bmp=new D.Bitmap(path)){
            var pixels=new int[bmp.Width*bmp.Height];
            for(int y=0;y<bmp.Height;y++)for(int x=0;x<bmp.Width;x++)pixels[y*bmp.Width+x]=bmp.GetPixel(x,y).ToArgb();
            Func<DraftFrame> sample=()=>new DraftFrame((int[])pixels.Clone(),bmp.Width,192);
            D.Rectangle box,bar;var row=sample().OrbRow(D.Rectangle.Empty,out box,out bar);
            if(row.IsEmpty||bar.IsEmpty||sample().SolidCaret(box)!=bar)throw new Exception("Weixin bounds="+box+" caret="+bar+" ink="+row);
            var view=new DraftView{Ready=()=>true,Frame=sample,Wait=ms=>Task.FromResult(0),ComposerHint=box,InkHint=row,PreviewWithoutCaret=true};
            var manual=ManualChat();var result=await PreviewDraft(view,manual,new DraftSession{Target=manual.Field.Painted,Context=1},RecognizeDraft);
            if(result.Text!="你好"||!result.CanVerifyDraft)throw new Exception("Weixin screenshot OCR: "+result.Hint);
            File.WriteAllText("wechat-test.txt","PASS: "+result.Text+" · area="+box+" · static caret="+bar);
        }
    }
    internal static async Task CheckComposerCrop(string path){
        CheckVisualDetector();
        using(var bmp=new D.Bitmap(path)){
            var pixels=new int[bmp.Width*bmp.Height];
            for(int y=0;y<bmp.Height;y++)for(int x=0;x<bmp.Width;x++)pixels[y*bmp.Width+x]=bmp.GetPixel(x,y).ToArgb();
            var frame=new DraftFrame(pixels,bmp.Width,192);var box=frame.FeishuBounds();
            if(box.IsEmpty)throw new Exception("no composer");
            if(!DraftFrame.HasBlueEdges(Enumerable.Range(0,bmp.Height).Select(y=>pixels[y*bmp.Width+bmp.Width-272]).ToArray(),192))throw new Exception("strip check");
            var orb=VisualOrb(SampleField(frame,false),null,new DraftFrame((int[])pixels.Clone(),bmp.Width,192),D.Rectangle.Empty,100);
            D.Rectangle bar;var layout=frame.TextRows(box,D.Rectangle.Empty,out bar);
            if(orb==null||layout==null||layout.Rows.Count!=1||!NearText(bar,layout))throw new Exception("no caret: "+bar+" box="+box+" row="+(layout==null?"none":layout.Rows.First().ToString()));
            var blink=new DraftFrame((int[])frame.Pixels.Clone(),bmp.Width,192);
            Func<DraftFrame> still=()=>new DraftFrame((int[])frame.Pixels.Clone(),bmp.Width,192);
            if(VisualOrb(SampleField(blink,false),null,still(),D.Rectangle.Empty,300,still)==null)throw new Exception("initial Feishu hidden caret");
            var altered=still();altered.Pixels[layout.Rows[0].Top*bmp.Width+layout.Rows[0].Left]^=0xffffff;
            if(VisualOrb(SampleField(blink,false),null,still(),D.Rectangle.Empty,300,()=>altered)!=null||
               VisualOrb(SampleField(blink,false),null,still(),D.Rectangle.Empty,300,()=>null)!=null)throw new Exception("Feishu unconfirmed ink");
            var next=VisualOrb(SampleField(blink,false),orb,blink,D.Rectangle.Empty,520);
            if(next==null||next.Caret!=orb.Caret)throw new Exception("Feishu blink");
            var empty=new DraftFrame((int[])pixels.Clone(),bmp.Width,192);
            for(int y=box.Top;y<box.Bottom;y++)for(int x=box.Left;x<box.Right;x++)empty.Pixels[y*bmp.Width+x]=0xffffff;
            if(VisualOrb(SampleField(empty,false),orb,empty,D.Rectangle.Empty,620)!=null)throw new Exception("empty Feishu");
            var view=new DraftView{Ready=()=>true,Caret=bar};
            string text=await ReadDraftRows(view,frame,layout,RecognizeDraft,12000);
            if(text!="你好")throw new Exception("unexpected fixture OCR: "+text);
            File.WriteAllText("composer-test.txt","PASS: "+text+" · area="+box+" · caret="+bar+" · ink="+layout.Rows[0]);
        }
    }
}
}
#endif
