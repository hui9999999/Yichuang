using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Yichuang {
public partial class Desktop {
    MinerStore miner;
    static readonly string[] ParserModes={"智能推荐","仅本地解析","MinerU 云端增强","导入解析结果"};
    void SetupMiner(){
        miner=new MinerStore(isolated?Path.Combine(Environment.CurrentDirectory,"miner-test-settings"):Bridge.Folder);
        var picker=Get<ComboBox>("PaperParser");picker.ItemsSource=ParserModes;picker.SelectedIndex=miner.Settings.Mode;PrepareMenu(picker);
        picker.SelectionChanged+=(s,e)=>{InvalidateReview();MinerLabel();};
        On("MinerPrefs",()=>ConfigureMiner(false));On("MinerQuick",()=>ConfigureMiner(true));MinerLabel();
        On("MinerClear",()=>{
            if(fileJob!=null){Label("MinerCacheHint","请在当前文件任务结束后清理缓存。");return;}
            if(ConfirmDialog("清除解析缓存","删除所有本机 MinerU 解析记录，不影响原文件、当前预览和已保存的译文。","清空缓存",destructive:true))RefreshMinerCache(true);
        });
        Get<RadioButton>("PrefTab3").Checked+=(s,e)=>RefreshMinerCache(false);
        RefreshMinerCache(false);
    }
    void RefreshMinerCache(bool clear){
        try{
            int n=miner.Prune(clear);Btn("MinerClear").IsEnabled=n>0;
            Label("MinerCacheHint",miner.Settings.Days==0?"已关闭，不保留新的解析记录。":"已加密保存 "+n+" 份版面记录，可在更换翻译模型后复用。");
        }catch(Exception){Label("MinerCacheHint","缓存清理失败，请检查本机目录权限。");}
    }
    void MinerLabel(){
        string state=miner.Damaged?"配置读取失败，已切回本地":miner.Configured?"已配置":"未配置";
        Label("MinerPrefHint",ParserModes[miner.Settings.Mode]+"  ·  MinerU "+state+"  ·  "+(miner.Settings.Days>0?"本地加密缓存 "+miner.Settings.Days+" 天":"不保存解析缓存"));
        string[] tips={"先在本机检查版面，遇到复杂页面再询问。未经确认不会上传。","只在本机解析 PDF，不调用 MinerU。","预览或翻译前选页，确认后上传。MinerU "+state+"。","选择 PDF 对应的 MinerU ZIP 或 JSON，预览确认后使用，无需 Token。"};
        Label("MinerHint",tips[Math.Max(0,Get<ComboBox>("PaperParser").SelectedIndex)]);
    }
    Window MinerDialog(string title,StackPanel body){
        return Prompt(w,title,null,null).Form(body,580);
    }
    static WrapPanel MinerFooter(Window win){return (WrapPanel)win.FindName("Actions");}
    static TextBlock MinerText(Panel p,string text,int size=13){
        var label=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,FontSize=size,Margin=new Thickness(0,size>13?10:4,0,5),FontWeight=size>13?FontWeights.SemiBold:FontWeights.Normal};
        label.SetResourceReference(TextBlock.ForegroundProperty,size>13?"Ink":"Muted");p.Children.Add(label);return label;
    }
    Button MinerButton(Panel p,string text,bool primary=false){
        var b=new Button{Content=text,Margin=new Thickness(0,5,8,4),Padding=new Thickness(12,6,12,6)};if(primary)b.Style=Btn("Export").Style;
        if(p.Name=="Actions"){
            b.Margin=new Thickness(10,4,0,0);b.MinHeight=37;b.Padding=new Thickness(14,7,14,7);
            if(p.Children.Count==0)b.Style=(Style)w.Resources["Flat"];
        }
        p.Children.Add(b);return b;
    }
    ComboBox MinerList(Panel p,string[] options,int index){
        var box=new ComboBox{ItemsSource=options,SelectedIndex=index,Margin=new Thickness(0,3,0,4)};PrepareMenu(box);p.Children.Add(box);return box;
    }
    bool ConfigureMiner(bool quick){
        if(fileJob!=null&&!quick){Prompt(w,"文件任务进行中","请在本次文件任务结束后更改解析设置。","知道了").Inform();return false;}
        var body=new StackPanel();var win=MinerDialog("文档解析设置",body);
        var cfg=miner.Settings;
        MinerText(body,"在 MinerU 官网创建 API Token。每次上传文档前都会向你确认。");
        var link=MinerButton(body,"前往官网申请 Token  ↗");link.HorizontalAlignment=HorizontalAlignment.Left;
        var title=MinerText(body,miner.Configured?"API Token  ·  已加密保存，留空不更换":"API Token  ·  从官网复制并粘贴",14);
        var row=new DockPanel();body.Children.Add(row);var paste=MinerButton(row,"粘贴");DockPanel.SetDock(paste,Dock.Right);
        var field=new PasswordBox{MaxLength=8192,Padding=new Thickness(9,6,9,6),Margin=new Thickness(0,5,8,4),VerticalContentAlignment=VerticalAlignment.Center};
        field.SetResourceReference(Control.BackgroundProperty,"Paper");field.SetResourceReference(Control.ForegroundProperty,"Ink");field.SetResourceReference(Control.BorderBrushProperty,"Divider");row.Children.Add(field);
        var actions=new WrapPanel();body.Children.Add(actions);var check=MinerButton(actions,"测试连接");var remove=MinerButton(actions,"移除 Token");remove.IsEnabled=miner.Configured;
        MinerText(body,"测试仅向 MinerU 申请临时上传地址，不发送文件。Token 用当前 Windows 账户加密保存。");
        MinerText(body,"默认解析方式",14);var mode=MinerList(body,ParserModes.Take(3).ToArray(),cfg.Mode);
        MinerText(body,"MinerU 解析模型",14);var model=MinerList(body,new[]{"视觉模型 · VLM","传统流水线 · Pipeline"},cfg.Model=="pipeline"?1:0);
        var flags=new WrapPanel{Margin=new Thickness(0,4,0,2)};body.Children.Add(flags);
        var formulas=new CheckBox{Content="识别公式",IsChecked=cfg.Formulas,Margin=new Thickness(0,0,18,0)};flags.Children.Add(formulas);
        var tables=new CheckBox{Content="识别表格",IsChecked=cfg.Tables};flags.Children.Add(tables);
        Action showOptions=()=>formulas.Content=model.SelectedIndex==0?"识别行内公式":"识别公式";
        model.SelectionChanged+=(s,e)=>showOptions();showOptions();
        MinerText(body,"版面缓存保留天数  ·  0 表示不保存",14);
        var cacheRow=new DockPanel();body.Children.Add(cacheRow);var clear=MinerButton(cacheRow,"清空缓存");DockPanel.SetDock(clear,Dock.Right);
        var days=new TextBox{Text=cfg.Days.ToString(),MaxLength=3,Margin=new Thickness(0,5,8,4)};cacheRow.Children.Add(days);
        var status=MinerText(body,"仅缓存加密的版面和文字，不保存上传副本。可填 0 至 365 天。");
        var footer=MinerFooter(win);var close=MinerButton(footer,"取消");close.IsCancel=true;var save=MinerButton(footer,"保存设置",true);
        link.Click+=(s,e)=>{try{Process.Start(new ProcessStartInfo("https://mineru.net/apiManage/docs?openApplyModal=true"){UseShellExecute=true});}catch(Exception){status.Text="无法启动浏览器，请在 MinerU 官网进入 API 管理。";}};
        paste.Click+=(s,e)=>{try{field.Password=Clipboard.GetText().Trim();}catch(Exception){status.Text="无法访问剪贴板，请手动粘贴。";}};
        field.PasswordChanged+=(s,e)=>save.Content=field.Password.Length>0?"验证并保存":"保存设置";
        remove.Click+=(s,e)=>{
            if(!ConfirmDialog("移除本机 Token？","仅移除本机保存的 Token。官网上的 Token 和本机解析缓存不受影响。","移除 Token",win,true))return;
            try{miner.Save(cfg.Mode,cfg.Days,cfg.Model,"",cfg.Formulas,cfg.Tables);field.Clear();title.Text="API Token  ·  未配置";remove.IsEnabled=false;MinerLabel();status.Text="已移除。";}catch(Exception){status.Text="移除失败，请检查本机目录权限。";}
        };
        clear.Click+=(s,e)=>{
            if(!ConfirmDialog("清空解析缓存？","将清除本机保存的所有 MinerU 解析结果，不影响原文件和本次预览。","清空缓存",win,true))return;
            try{miner.Prune(true);RefreshMinerCache(false);status.Text="已清空本机解析缓存。";}catch(Exception){status.Text="清理失败，请检查本机目录权限。";}
        };
        CancellationTokenSource job=null;win.Closed+=(s,e)=>{if(job!=null)job.Cancel();field.Clear();};
        Func<bool,Task> finish=async commit=>{
            if(job!=null)return;int keep;
            if(!int.TryParse(days.Text,out keep)||keep<0||keep>365){status.Text="缓存保留天数应为 0 至 365。";return;}
            if(field.Password.Length>0&&field.Password.Trim().Length==0){status.Text="Token 不能为空白。";return;}
            var replacement=field.Password.Trim();var selected=model.SelectedIndex==0?"vlm":"pipeline";
            if(!commit&&replacement==""&&!miner.Configured){status.Text="请先粘贴 API Token。";return;}
            var cts=job=new CancellationTokenSource();save.IsEnabled=check.IsEnabled=field.IsEnabled=remove.IsEnabled=paste.IsEnabled=mode.IsEnabled=model.IsEnabled=days.IsEnabled=false;
            try{
                flags.IsEnabled=false;
                if(replacement!=""||!commit){
                    status.Text="正在验证 Token，不上传文档…";
                    using(var api=new MinerApi(replacement!=""?replacement:miner.Token(),null,formulas.IsChecked==true,tables.IsChecked==true))await api.Verify(selected,cts.Token);
                    cts.Token.ThrowIfCancellationRequested();status.Text="验证通过，未上传文档。";
                }
                if(commit){
                    if(keep<miner.Settings.Days&&!ConfirmDialog("缩短缓存保留期限？","超过新期限的解析缓存将被清除。","更改并清理",win,true))return;
                    miner.Save(mode.SelectedIndex,keep,selected,replacement==""?null:replacement,formulas.IsChecked==true,tables.IsChecked==true);MinerLabel();
                    if(cfg.Model!=selected||cfg.Formulas!=miner.Settings.Formulas||cfg.Tables!=miner.Settings.Tables){
                        var affected=reviewedPapers.Where(kv=>kv.Value.Any(p=>p.Miner)).Select(kv=>kv.Key).ToArray();
                        foreach(var k in affected)reviewedPapers.Remove(k);
                        if(affected.Length>0)PaperHint();
                    }
                    if(!quick||fileJob==null&&mode.SelectedIndex!=cfg.Mode)Get<ComboBox>("PaperParser").SelectedIndex=mode.SelectedIndex;
                    RefreshMinerCache(false);
                    win.DialogResult=true;
                }
            }catch(IOException ex){status.Text=ex.Message.Contains("Token")||ex.Message.StartsWith("MinerU")?ex.Message:"连接或写入失败，请检查网络与本机权限。";}catch(Exception){status.Text="验证或保存失败，请检查网络和本机配置目录。";}
            finally{cts.Dispose();job=null;flags.IsEnabled=save.IsEnabled=check.IsEnabled=field.IsEnabled=paste.IsEnabled=mode.IsEnabled=model.IsEnabled=days.IsEnabled=true;remove.IsEnabled=miner.Configured;}
        };
        check.Click+=async(s,e)=>await finish(false);save.Click+=async(s,e)=>await finish(true);
        return win.ShowDialog()==true;
    }
}
}
