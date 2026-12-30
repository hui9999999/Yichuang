using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using D=System.Drawing;
using Forms=System.Windows.Forms;
namespace Yichuang {
public partial class Desktop {
    const string ZoneGuide="5 秒内切到目标应用，只框文字区。仅保存位置；增强兼容时在前台本地检测，点击后才识别。";
    bool pickingInputZone;
    Dictionary<string,InputZone> inputZones=new Dictionary<string,InputZone>();
    static bool FeishuApp(string app){return app=="feishu"||app=="lark";}
    static D.Rectangle WindowArea(IntPtr h){
        WindowBounds r;
        return GetWindowRect(h,out r)?D.Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom):D.Rectangle.Empty;
    }
    // Store geometry and the window class only. No HWND, title, text, or pixels on disk.
    public sealed class InputZone {
        public string Host;
        public int Dpi,Width,Height,Left,Top,Right,Bottom;
        internal static bool Fits(D.Rectangle box,int dpi){
            return dpi>=96&&dpi<=384&&box.Width>=48*dpi/96&&box.Height>=12*dpi/96&&
                box.Height<=300*dpi/96&&box.Width<=4096&&(long)box.Width*box.Height<=1800000;
        }
        internal static InputZone Create(string host,D.Rectangle window,D.Rectangle area,int dpi){
            if(!window.Contains(area)||!Fits(area,dpi)||string.IsNullOrWhiteSpace(host)||area.Height>window.Height*.55)return null;
            return new InputZone{Host=host,Dpi=dpi,Width=window.Width,Height=window.Height,Left=area.Left-window.Left,
                Top=area.Top-window.Top,Right=window.Right-area.Right,Bottom=window.Bottom-area.Bottom};
        }
        internal D.Rectangle Resolve(string host,D.Rectangle window,int dpi){
            if(Host!=host||Dpi<96||Dpi>384||dpi<96||dpi>384||Width<=0||Height<=0||Width>32768||Height>32768||
                Left<0||Top<0||Right<0||Bottom<0||Left>=Width-Right||Top>=Height-Bottom)return D.Rectangle.Empty;
            double scale=(double)dpi/Dpi;
            if(Math.Abs(window.Width/(scale*Width)-1)>.37||Math.Abs(window.Height/(scale*Height)-1)>.37)return D.Rectangle.Empty;
            Func<int,int> px=n=>(int)Math.Round(n*scale);
            // Wide composers stretch; small fields retain their nearest edge and size.
            int width=px(Width-Left-Right),height=px(Height-Top-Bottom);
            bool stretch=width>=Width*scale*.45;
            int x=stretch||Left<=Right?window.Left+px(Left):window.Right-px(Right)-width;
            int y=Top<=Bottom?window.Top+px(Top):window.Bottom-px(Bottom)-height;
            var box=new D.Rectangle(x,y,stretch?window.Width-px(Left)-px(Right):width,height);
            return window.Contains(box)&&Fits(box,dpi)&&box.Height<=window.Height*.55?box:D.Rectangle.Empty;
        }
    }
    bool RememberZone(string app,InputZone zone){
        if(zone==null||string.IsNullOrWhiteSpace(app)||UnsafeApp(app)||inputDisabled.Contains(app))return false;
        var next=new Dictionary<string,InputZone>(inputZones);next[app]=zone;
        var names=new HashSet<string>(inputCompatible);names.Add(app);
        if(!SavePreference(p=>{p.InputZones=next;p.InputCompatible=names.ToArray();}))return false;
        inputZones=next;inputCompatible=names;InputSettingsChanged();return true;
    }
    async void PickInputZone(){
        if(isolated||pickingInputZone||selecting||inputOpening||quitting)return;
        pickingInputZone=true;Btn("InputZonePick").IsEnabled=false;
        int epoch=++inputEpoch;HideInputOrb();bool overlayOpen=false;
        string result="已取消，未更改输入区域。";
        try{
            for(int i=5;i>0;i--){
                Label("ZoneHelp","请切到目标应用，点入普通输入框。"+i+" 秒后框选，Esc 取消。");
                await Task.Delay(1000);
                if(quitting||epoch!=inputEpoch||selecting||currentPage!=10||Get<StackPanel>("InputRules").Visibility!=Visibility.Visible)return;
            }
            var origin=GetForegroundWindow();var policy=CurrentInputPolicy(false);
            var probe=Task.Run(()=>InputProvider.Probe(origin,policy));
            if(await Task.WhenAny(probe,Task.Delay(1800))!=probe){result="应用未响应，请稍后重试。";return;}
            await probe;
            if(quitting||epoch!=inputEpoch||selecting||origin!=GetForegroundWindow()||currentPage!=10)return;
            string app=policy.App;int pid=Pid(origin);var bounds=WindowArea(origin);string host=SurfaceClass(origin);
            if(!policy.Assist||policy.Private||policy.NoVisual||string.IsNullOrEmpty(app)||pid<=0||pid==ownPid||UnsafeApp(app)||
               inputDisabled.Contains(app)||NativePassword(origin)||!IsWindowVisible(origin)||IsIconic(origin)||
               !EdgeWindow(app,host,new WindowBounds{Left=bounds.Left,Top=bounds.Top,Right=bounds.Right,Bottom=bounds.Bottom})){
                result="未找到允许框选的普通应用。请避开浏览器、敏感输入框和已停用的应用。";return;
            }
            int dpi=(int)GetDpiForWindow(origin);
            var visible=D.Rectangle.Intersect(bounds,Forms.SystemInformation.VirtualScreen);
            if(visible.Width<220||visible.Height<100){result="请先展开目标窗口。";return;}
            selecting=overlayOpen=true;CancelSelection();HideInputOrb();
            D.Rectangle area;
            if(PickRegion(false,null,visible,out area,true,true)!=CaptureAction.Extract)return;
            if(quitting||epoch!=inputEpoch||WindowArea(origin)!=bounds||Pid(origin)!=pid||SurfaceClass(origin)!=host||GetDpiForWindow(origin)!=dpi)return;
            var zone=InputZone.Create(host,bounds,area,dpi);
            if(zone==null){result="请只框文字区（至少 48 × 12，最高 300），不含按钮和聊天记录。";return;}
            if(!RememberZone(app,zone)){result="未能保存输入区域。";return;}
            result=InputAppTitle(app)+" 已记住输入区域。"+(Checked("InputAuto")?"回到原应用输入文字即可试用。":"请打开桌面输入气泡。");
        }catch(Exception){result="未能定位输入区域，请切到目标窗口后重试。";}
        finally{
            if(overlayOpen)selecting=false;pickingInputZone=false;
            if(!quitting){InputCounts();Label("ZoneHelp",result);Status(result);}
        }
    }
}
}
