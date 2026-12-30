using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using Forms=System.Windows.Forms;
using Flags=System.Windows.Forms.TextFormatFlags;
using GdiText=System.Windows.Forms.TextRenderer;

namespace Yichuang {
public partial class Desktop {
    void SetupTray(Preferences p,bool testing){
        var menu=new TrayMenu();
        var open=menu.Add("打开译窗","",Show);open.Logo=tray.Icon.ToBitmap();open.Margin=new Forms.Padding(0,menu.Px(4),0,0);
        menu.Divider();
        var shot=menu.Add("截图翻译","\uE722",()=>Capture(false));
        var watch=menu.Add("开始区域翻译","\uE7F4",()=>Capture(true));
        var selection=menu.Add("桌面划词翻译","\uE8C1",()=>{
            ConfigureSelection(!selectionTimer.IsEnabled,allowPdfCopy);
            Get<System.Windows.Controls.CheckBox>("AutoSelect").IsChecked=selectionTimer.IsEnabled;UpdateSelectionHint();
        });
        selection.Switch=true;
        if(!testing)selectionMenu=selection; // Tests must not install the desktop mouse hook.
        var close=menu.Add("关闭全部固定译文","\uE77A",ClosePinned);
        menu.Divider();
        var models=new TrayMenu();
        var manage=menu.Add("本地模型管理","\uE950",()=>{if(models.Items.Count==0)ShowRuntimes();});
        manage.DropDown=models;
        localMenu=menu.Add("FastFlowLM","\uE7F8",async()=>await ToggleLocal(true));localMenu.ActionHint=true;
        menu.Divider();
        var voice=menu.Add("语音翻译","\uE720",()=>{Show();Page(8);});
        var stopVoice=menu.Add("停止语音翻译","\uE71A",()=>{if(speechJob!=null&&!speechFinishing)StartSpeech();});
        var captions=menu.Add("悬浮字幕","\uE7F4",ToggleSpeechCaptions);
        var exit=menu.Add("退出译窗","\uE7E8",Quit);exit.Exit=true;exit.Margin=new Forms.Padding(0,0,0,menu.Px(4));
        menu.Opening+=(o,e)=>{
            open.Hint=TrayShortcut(2);shot.Hint=TrayShortcut(4);watch.Hint=TrayShortcut(5);
            captions.Visible=speechPreview||speechShown!=null||speechJob!=null&&!AudioFile;
            captions.Text=speechPreview?"关闭字幕预览":speech.DesktopMode==3?"隐藏悬浮字幕":speech.DesktopMode==0?(lastDesktopMode==3?"显示悬浮字幕":"恢复桌面翻译"):"关闭桌面显示";
            stopVoice.Visible=speechJob!=null&&!speechFinishing;
            voice.Text=speechJob==null?"语音翻译":speechPaused?"语音翻译 · 已暂停":"语音翻译 · 进行中";
            watch.Text=region==null?"开始区域翻译":"停止区域翻译";watch.Symbol=region==null?"\uE7F4":"\uE71A";
            shot.Enabled=!selecting;watch.Enabled=!selecting||region!=null;
            selection.Checked=selectionTimer.IsEnabled;
            close.Enabled=pinned.Count>0;close.Hint=close.Enabled?pinned.Count+" 个":"";
            RefreshLocalControls();
            models.SuspendLayout();
            while(models.Items.Count>0)models.Items[0].Dispose();
            foreach(var profile in catalog.Profiles.Where(x=>x.Managed!="")){
                if(models.Items.Count==0){models.Add("查看全部模型","\uE950",ShowRuntimes);models.Divider();}
                var release=models.Add(profile.DisplayName.Replace("&","&&"),"\uE7F8",()=>TrayRelease(profile));
                release.Hint="释放内存";release.ToolTipText=profile.Managed+" · "+profile.DisplayName;
                release.AccessibleName="释放内存 · "+profile.DisplayName;
            }
            models.ResumeLayout();
            menu.FitRows();
        };
        tray.ContextMenuStrip=menu;tray.Disposed+=(o,e)=>{menu.Dispose();models.Dispose();open.Logo.Dispose();};
        UpdateTrayColors();SetupLocalService(p);
    }
    string TrayShortcut(int i){return bindings[i]==0?"":ShortcutName(bindings[i]).Replace(" + ","+");}
    void UpdateTrayColors(){
        var menu=tray.ContextMenuStrip as TrayMenu;if(menu==null)return;
        menu.Theme(dark);
        foreach(var row in menu.Items.OfType<TrayItem>().Where(x=>x.HasDropDown&&x.DropDown is TrayMenu))((TrayMenu)row.DropDown).Theme(dark);
    }

    // Keep the native menu's keyboard navigation, focus handling and taskbar positioning.
    sealed class TrayItem:Forms.ToolStripMenuItem {
        public string Symbol;
        string hint="";
        public string Hint {get{return hint;}set{if(hint!=value){hint=value;Invalidate();}}}
        public Bitmap Logo;
        public bool Switch,Exit,ActionHint;
        protected override void OnPaint(Forms.PaintEventArgs e){((TrayMenu)Owner).DrawRow(e.Graphics,this);}
    }
    sealed class TrayMenu:Forms.ContextMenuStrip {
        readonly float scale;
        readonly Font label,heading,small,icons;
        Color ink,muted,accent,line,hover,disabled,off,danger,dangerHover;
        public int Px(int value){return (int)Math.Round(value*scale);}
        public TrayMenu(){
            using(var g=Graphics.FromHwnd(IntPtr.Zero))scale=g.DpiX/96f;
            label=new Font("Microsoft YaHei UI",13*scale,GraphicsUnit.Pixel);
            heading=new Font(label,FontStyle.Bold);
            small=new Font("Microsoft YaHei UI",12*scale,GraphicsUnit.Pixel);
            icons=new Font("Segoe Fluent Icons",16*scale,GraphicsUnit.Pixel);
            if(icons.Name!="Segoe Fluent Icons"){icons.Dispose();icons=new Font("Segoe MDL2 Assets",16*scale,GraphicsUnit.Pixel);}
            ShowImageMargin=ShowCheckMargin=false;ShowItemToolTips=true;
            Renderer=new TrayRenderer();
        }
        int rowWidth;
        public void FitRows(){
            int width=Px(228);
            foreach(var row in Items.OfType<TrayItem>()){
                if(row.Hint!="")width=Math.Max(width,Px(72)+Measure(row.Text,row.Logo==null?label:heading)+Measure(row.Hint,small));
            }
            rowWidth=width;
            foreach(var row in Items.OfType<TrayItem>())row.Width=width;
        }
        // A native dropdown otherwise measures only Text, clipping custom icons and shortcuts.
        public override Size GetPreferredSize(Size proposedSize){
            var size=base.GetPreferredSize(proposedSize);
            if(scale>0)size.Width=rowWidth>0?rowWidth:Px(228);
            return size;
        }
        protected override void Dispose(bool disposing){
            if(disposing){var old=Region;if(old!=null){Region=null;old.Dispose();}}
            base.Dispose(disposing);
            if(disposing){label.Dispose();heading.Dispose();small.Dispose();icons.Dispose();}
        }
        public TrayItem Add(string name,string symbol,Action click){
            var row=new TrayItem{Text=name,Symbol=symbol,AutoSize=false,Size=new Size(Px(228),Px(33)),Margin=Forms.Padding.Empty};
            row.Click+=(o,e)=>click();Items.Add(row);return row;
        }
        public void Divider(){Items.Add(new Forms.ToolStripSeparator{AutoSize=false,Size=new Size(Px(228),Px(9)),Margin=Forms.Padding.Empty});}
        public void Theme(bool night){
            BackColor=ColorTranslator.FromHtml(night?"#292F36":"#FFFFFF");
            ink=ColorTranslator.FromHtml(night?"#E4EDF9":"#17253A");
            muted=ColorTranslator.FromHtml(night?"#ACBED3":"#586A82");
            disabled=ColorTranslator.FromHtml(night?"#8896A7":"#8996A8");
            accent=ColorTranslator.FromHtml(night?"#8CC7FF":"#2563EB");
            line=ColorTranslator.FromHtml(night?"#414C59":"#E1E7EF");
            hover=ColorTranslator.FromHtml(night?"#394C63":"#EDF3FF");
            off=ColorTranslator.FromHtml(night?"#67778A":"#9AA9BD");
            danger=ColorTranslator.FromHtml(night?"#FFA5A8":"#BD303C");
            dangerHover=ColorTranslator.FromHtml(night?"#53363F":"#FFF0F1");
            if(Forms.SystemInformation.HighContrast){
                BackColor=SystemColors.Menu;ink=muted=SystemColors.MenuText;disabled=SystemColors.GrayText;
                danger=SystemColors.HighlightText;dangerHover=hover=SystemColors.Highlight;line=off=SystemColors.GrayText;accent=SystemColors.HotTrack;
            }
            Invalidate();
        }
        static GraphicsPath Round(Rectangle r,int radius){
            var path=new GraphicsPath();int d=radius*2;
            path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
        }
        protected override void OnSizeChanged(EventArgs e){
            base.OnSizeChanged(e);
            if(scale>0&&Width>Px(22)&&Height>Px(22))using(var mask=Round(ClientRectangle,Px(11))){var old=Region;Region=new Region(mask);if(old!=null)old.Dispose();}
        }
        static int Measure(string text,Font font){
            return GdiText.MeasureText(text,font,new Size(int.MaxValue,int.MaxValue),Flags.NoPadding|Flags.NoPrefix|Flags.SingleLine).Width;
        }
        const Flags Common=Flags.SingleLine|Flags.NoPrefix|Flags.VerticalCenter|Flags.NoPadding|Flags.EndEllipsis;
        public void DrawRow(Graphics g,TrayItem item){
            int width=item.Width,height=item.Height,right=width-Px(16),left=Px(42);
            bool hot=item.Enabled&&item.Selected;
            Color color=!item.Enabled?disabled:hot?(item.Exit?danger:accent):ink;
            if(hot&&Forms.SystemInformation.HighContrast)color=SystemColors.HighlightText;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(hot)using(var path=Round(new Rectangle(Px(5),1,width-Px(10),height-2),Px(7)))
                using(var b=new SolidBrush(item.Exit?dangerHover:hover))g.FillPath(b,path);
            if(item.Logo!=null){
                int side=Px(20);g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.DrawImage(item.Logo,new Rectangle(Px(22)-side/2,(height-side)/2,side,side));
            }
            else GdiText.DrawText(g,item.Symbol,icons,new Rectangle(0,0,Px(44),height),hot||!item.Enabled?color:muted,Common|Flags.HorizontalCenter);
            if(item.Switch){
                int h=Px(18),w=Px(32),y=(height-h)/2,x=right-w,pad=Px(3),dot=h-2*pad;
                using(var track=Round(new Rectangle(x,y,w,h),h/2))
                    using(var b=new SolidBrush(item.Checked?accent:off))g.FillPath(b,track);
                using(var knob=new SolidBrush(item.Checked?BackColor:Color.White))g.FillEllipse(knob,item.Checked?right-dot-pad:x+pad,y+pad,dot,dot);
                right=x-Px(10);
            }else if(item.HasDropDownItems){
                using(var pen=new Pen(hot?color:muted,1.5f*scale)){
                    int x=right-Px(7),y=height/2,d=Px(4);
                    g.DrawLines(pen,new[]{new Point(x,y-d),new Point(x+d,y),new Point(x,y+d)});
                }
                right-=Px(18);
            }else if(item.Hint!=""){
                int hintWidth=Measure(item.Hint,small)+Px(2);
                GdiText.DrawText(g,item.Hint,small,new Rectangle(right-hintWidth,0,hintWidth,height),hot&&Forms.SystemInformation.HighContrast?color:!item.Enabled?disabled:item.ActionHint?accent:muted,Common|Flags.Right);
                right-=hintWidth+Px(10);
            }
            GdiText.DrawText(g,item.Text.Replace("&&","&"),item.Logo==null?label:heading,new Rectangle(left,0,Math.Max(0,right-left),height),color,Common);
        }
        sealed class TrayRenderer:Forms.ToolStripRenderer {
            protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e){e.Graphics.Clear(e.ToolStrip.BackColor);}
            protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e){
                var menu=(TrayMenu)e.ToolStrip;var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var path=Round(new Rectangle(0,0,menu.Width-1,menu.Height-1),menu.Px(11)))
                    using(var pen=new Pen(menu.line))g.DrawPath(pen,path);
            }
            protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e){
                var menu=(TrayMenu)e.ToolStrip;int x=menu.Px(14),y=e.Item.Height/2;
                using(var pen=new Pen(menu.line))e.Graphics.DrawLine(pen,x,y,e.Item.Width-x,y);
            }
        }
    }
}
}
