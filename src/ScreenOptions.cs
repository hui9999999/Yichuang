using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;
using Area=System.Drawing.Rectangle;
namespace Yichuang {
public partial class Desktop {
    public sealed class ScreenOptions {
        public bool Fine,Loupe=true;
        public SpeechOptions Style;
        public List<SavedArea> Areas=new List<SavedArea>();
    }
    public sealed class SavedArea {
        public string Name,Device;
        public int X,Y,Width,Height,ScreenWidth,ScreenHeight,ScreenLeft,ScreenTop;
        public double? Left,Bottom;
        internal Area Bounds{get{return new Area(X,Y,Width,Height);}}
        public override string ToString(){return (string.IsNullOrWhiteSpace(Name)?"选区":Name)+"   "+Width+" × "+Height+"   ("+X+", "+Y+")";}
    }
    ScreenOptions screenOptions;
    SpeechOptions watchStyle;
    SavedArea currentArea;
    bool settingScreen;
    readonly CaptionSurface regionSample=new CaptionSurface();
    static readonly int[] watchSpeeds={200,400,750};
    static readonly string[] regionMenus={"RegionDisplay","RegionOrder","RegionFont","RegionColor","RegionList"};
    static bool ValidArea(Area box){
        var screen=Forms.SystemInformation.VirtualScreen;
        return box.Width>=10&&box.Height>=10&&box.Width<=screen.Width&&box.Height<=screen.Height&&screen.Contains(box)&&Forms.Screen.AllScreens.Any(m=>m.Bounds.IntersectsWith(box));
    }
    static bool MatchesScreen(SavedArea item){
        if(item==null||!ValidArea(item.Bounds))return false;
        var display=Forms.Screen.FromRectangle(item.Bounds);
        return item.Device==display.DeviceName&&display.Bounds.Width==item.ScreenWidth&&display.Bounds.Height==item.ScreenHeight&&display.Bounds.X==item.ScreenLeft&&display.Bounds.Y==item.ScreenTop;
    }
    void RememberArea(Area area){
        var screen=Forms.Screen.FromRectangle(area);
        var list=screenOptions.Areas;
        currentArea=list.FirstOrDefault(x=>x.Bounds==area&&MatchesScreen(x))??new SavedArea{X=area.X,Y=area.Y,Width=area.Width,Height=area.Height,Device=screen.DeviceName,ScreenWidth=screen.Bounds.Width,ScreenHeight=screen.Bounds.Height,ScreenLeft=screen.Bounds.Left,ScreenTop=screen.Bounds.Top};
        list.Remove(currentArea);list.Insert(0,currentArea);
        if(list.Count>10)list.RemoveRange(10,list.Count-10);
        RefreshAreas(0);ScheduleScreenSave();
    }
    void RefreshAreas(int index){
        var box=Get<ComboBox>("RegionList");var list=screenOptions.Areas;
        box.ItemsSource=null;box.ItemsSource=list.Count==0?new[]{"框选后自动记住最近 10 个区域"}:list.Select(a=>a.ToString()).ToArray();
        box.SelectedIndex=Math.Max(0,Math.Min(index,list.Count-1));
        foreach(string id in new[]{"RegionList","ReplayRegion","DeleteRegion","RenameRegion"})Get<FrameworkElement>(id).IsEnabled=list.Count>0;
    }
    SavedArea ChosenArea(){return screenOptions.Areas.ElementAtOrDefault(Get<ComboBox>("RegionList").SelectedIndex);}
    void SetupScreenOptions(Preferences pref){
        screenOptions=pref.Screen??new ScreenOptions();
        screenOptions.Areas=(screenOptions.Areas??new List<SavedArea>()).Where(x=>x!=null).Take(10).ToList();
        for(int n=0;n<3;n++){
            int index=n;
            Get<RadioButton>("ScreenTab"+n).Checked+=(o,e)=>{
                for(int j=0;j<3;j++)Get<StackPanel>("ScreenBody"+j).Visibility=index==j?Visibility.Visible:Visibility.Collapsed;
                Reveal(Get<StackPanel>("ScreenBody"+index),false);
            };
            Get<RadioButton>("RegionSpeed"+n).Checked+=(o,e)=>{if(!settingScreen)Get<Slider>("Interval").Value=watchSpeeds[index];};
            Get<RadioButton>("RegionStyle"+n).Checked+=(o,e)=>{
                if(settingScreen)return;watchStyle.Appearance=index;
                Get<Slider>("OpacitySlider").Value=index==0?0:index==1?65:76;ReadWatchStyle();
            };
        }
        Get<CheckBox>("FineCapture").IsChecked=screenOptions.Fine;Get<CheckBox>("CaptureLoupe").IsChecked=screenOptions.Loupe;
        foreach(string id in new[]{"FineCapture","CaptureLoupe"})Get<CheckBox>(id).Click+=(o,e)=>{
            screenOptions.Fine=Checked("FineCapture");screenOptions.Loupe=Checked("CaptureLoupe");CaptureHint();ScheduleScreenSave();
        };
        CaptureHint();
        foreach(string id in regionMenus){
            var box=Get<ComboBox>(id);PrepareMenu(box);
            if(id!="RegionList")box.SelectionChanged+=(o,e)=>{if(box.SelectedIndex>=0)ReadWatchStyle();};
            else box.SelectionChanged+=(o,e)=>Get<DockPanel>("RegionNameRow").Visibility=Visibility.Collapsed;
        }
        RefreshAreas(0);
        On("ReplayRegion",()=>{
            var entry=ChosenArea();if(selecting)return;
            if(!MatchesScreen(entry)){Notice("屏幕布局或分辨率已变化，请重新框选。");return;}
            BeginWatch(entry.Bounds);
        });
        On("RenameRegion",()=>{var a=ChosenArea();if(a==null)return;Get<DockPanel>("RegionNameRow").Visibility=Visibility.Visible;
            var t=Get<TextBox>("RegionName");t.Text=a.Name??"";t.Focus();t.SelectAll();t.BringIntoView();});
        On("SaveRegionName",()=>{var a=ChosenArea();if(a==null)return;a.Name=Get<TextBox>("RegionName").Text.Trim();RefreshAreas(screenOptions.Areas.IndexOf(a));ScheduleScreenSave();});
        On("DeleteRegion",()=>{screenOptions.Areas.Remove(ChosenArea());RefreshAreas(0);ScheduleScreenSave();});
        On("ResetRegionPosition",()=>{foreach(var a in screenOptions.Areas)a.Left=a.Bottom=null;if(currentArea!=null)currentArea.Left=currentArea.Bottom=null;PositionWatch();ScheduleScreenSave();});
        On("PauseRegion",PauseWatch);
        var sample=Get<Grid>("RegionSample");sample.Children.Add(regionSample.View);sample.SizeChanged+=(o,e)=>ShowCaptionSample();
        foreach(string name in new[]{"CaptionSize","OpacitySlider","RegionOriginal","RegionWidth","Interval"})Get<Slider>(name).ValueChanged+=(o,e)=>ReadWatchStyle();
        foreach(string name in new[]{"RegionOutline","RegionWrap","RegionPass"})Get<CheckBox>(name).Click+=(o,e)=>ReadWatchStyle();
        target.SelectionChanged+=(o,e)=>{if(target.SelectedIndex>=0)RestartWatch();};
        On("UseSpeechStyle",()=>LoadWatchStyle(speech,true));
        On("ResetCaption",()=>{Get<Slider>("Interval").Value=400;LoadWatchStyle(DefaultWatchStyle(new Preferences()),true);SaveScreenOptions();});
        LoadWatchStyle(screenOptions.Style??DefaultWatchStyle(pref),false);
    }
    void CaptureHint(){Label("CaptureModeHint",screenOptions.Fine?"松开后可以移动选区、调整四边和角，再选择提取文字、翻译或固定区域。":"松开鼠标直接翻译。需要调整范围或只提取文字时，请开启精细框选。");}
    static SpeechOptions DefaultWatchStyle(Preferences p){
        return new SpeechOptions{CaptionVersion=1,Appearance=p.Opacity==0?0:1,Display=1,Size=p.CaptionSize,OriginalSize=17,Plain=p.Opacity==0,Alpha=p.Opacity,MaxPercent=75};
    }
    void LoadWatchStyle(SpeechOptions style,bool save){
        settingScreen=true;
        try{
            watchStyle=screenOptions.Style=new SpeechOptions{CaptionVersion=1,Display=watchStyle==null?style.Display:watchStyle.Display,Appearance=Math.Max(0,Math.Min(2,style.Appearance))};
            Get<RadioButton>("RegionStyle"+watchStyle.Appearance).IsChecked=true;
            SelectSpeech("RegionDisplay",new[]{"双语字幕","仅译文","仅原文"},style.Display);
            SelectSpeech("RegionOrder",new[]{"原文在上","译文在上"},style.Order);
            SelectSpeech("RegionColor",new[]{"译文 · 白色","译文 · 浅黄","译文 · 浅蓝"},style.Color);
            SelectSpeech("RegionFont",new[]{"系统字体","微软雅黑","宋体"},style.Font);
            Get<CheckBox>("RegionPass").IsChecked=style==speech?Checked("RegionPass"):style.Pass;
            Get<CheckBox>("RegionOutline").IsChecked=style.Outline;Get<CheckBox>("RegionWrap").IsChecked=style.SmartWrap;
            Get<Slider>("CaptionSize").Value=style.Size;Get<Slider>("RegionOriginal").Value=style.OriginalSize;
            Get<Slider>("RegionWidth").Value=style.MaxPercent==0?75:style.MaxPercent;Get<Slider>("OpacitySlider").Value=style.Plain?0:style.Alpha;
        }finally{settingScreen=false;}
        ReadWatchStyle(save);
    }
    void ReadWatchStyle(bool save=true){
        if(settingScreen||watchStyle==null)return;
        int old=watchStyle.Display;
        var display=Get<ComboBox>("RegionDisplay");
        if(region!=null&&old==2&&display.SelectedIndex!=2){
            settingScreen=true;
            try{if(!WatchAllowed(display.SelectedIndex))display.SelectedIndex=2;}
            finally{settingScreen=false;}
        }
        watchStyle.Display=display.SelectedIndex;watchStyle.Order=Get<ComboBox>("RegionOrder").SelectedIndex;
        watchStyle.Color=Get<ComboBox>("RegionColor").SelectedIndex;watchStyle.Font=Get<ComboBox>("RegionFont").SelectedIndex;
        watchStyle.Size=Get<Slider>("CaptionSize").Value;watchStyle.OriginalSize=Get<Slider>("RegionOriginal").Value;
        watchStyle.MaxPercent=(int)Get<Slider>("RegionWidth").Value;watchStyle.Alpha=Get<Slider>("OpacitySlider").Value;
        watchStyle.Plain=watchStyle.Alpha==0;watchStyle.Outline=Checked("RegionOutline");watchStyle.Pass=Checked("RegionPass");watchStyle.SmartWrap=Checked("RegionWrap");
        int period=(int)Get<Slider>("Interval").Value,mode=period<300?0:period<600?1:2;
        settingScreen=true;try{Get<RadioButton>("RegionSpeed"+mode).IsChecked=true;}finally{settingScreen=false;}
        Get<ComboBox>("RegionOrder").IsEnabled=watchStyle.Display==0;
        Label("SampleSize",watchStyle.Size.ToString());Label("RegionOriginalLabel",watchStyle.OriginalSize.ToString());
        Label("RegionWidthLabel",watchStyle.MaxPercent+"%");Label("SampleOpacity",watchStyle.Alpha+"%");Label("SampleInterval",period+" 毫秒");
        Label("RegionSpeedHint",new[]{"优先跟上快速对白，减少增强重试。","适合视频和网课，画面静止时自动降低检测频率。","连续两次识别一致后再翻译，适合静态文字和复杂背景。"}[mode]);
        Label("RegionHelp",watchStyle.Pass?"穿透已开启。可通过托盘停止区域翻译，或在这里关闭穿透。":"拖动字幕可移动，悬停可锁定或重选区域。关闭字幕会停止采集。");
        if(watchRun!=null){
            if(watchRun.Period!=period){watchRun.Previous=null;watchRun.Recheck=true;watchRun.Idle=0;}
            watchRun.Period=period;
        }
        if((old==2)!=(watchStyle.Display==2))RestartWatch();
        ShowCaptionSample();RenderWatch();if(save)ScheduleScreenSave();
    }
    void ShowCaptionSample(){
        if(watchStyle==null)return;
        double width=Get<Grid>("RegionSample").ActualWidth;if(width<5)return;
        double need=regionSample.Populate(watchStyle,CaptionRaw,CaptionTranslation,watchStyle.Display==2?"The clouds are drifting away.":"云层正在散去。",-1,true);
        regionSample.Panel.Width=Math.Min(width*watchStyle.MaxPercent/100,Math.Max(240,need));
    }
}
}
