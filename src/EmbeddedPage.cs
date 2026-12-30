using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
namespace Yichuang {
public partial class Desktop {
    CancellationTokenSource embeddedDownload;
    ModelProfile downloadingModel;
    readonly Dictionary<ModelProfile,TextBlock> embeddedLabels=new Dictionary<ModelProfile,TextBlock>();
    void EmbeddedFeedback(string msg){
        var text=Get<TextBlock>("EmbeddedFeedback");text.Text=msg;text.Visibility=string.IsNullOrEmpty(msg)?Visibility.Collapsed:Visibility.Visible;
    }
    bool CanReleaseEmbedded(){
        if(fileJob!=null||speechJob!=null||region!=null||!engine.Embedded.Release()){
            EmbeddedFeedback("模型正在使用。请先结束翻译任务再操作。");return false;
        }
        UpdateEmbeddedState();return true;
    }
    void SaveEmbedded(){try{SaveCatalog();}catch(Exception ex){EmbeddedFeedback("设置未保存："+ex.Message);}}
    void SetupEmbedded(){
        if(!string.IsNullOrWhiteSpace(catalog.ModelFolder)){
            try{if(Path.IsPathRooted(catalog.ModelFolder))engine.Embedded.Folder=Path.GetFullPath(catalog.ModelFolder);}
            catch(ArgumentException){catalog.ModelFolder="";}catch(IOException){catalog.ModelFolder="";}catch(NotSupportedException){catalog.ModelFolder="";}
        }
        var source=Get<ComboBox>("EmbeddedSource");source.ItemsSource=ModelDownload.Labels;PrepareMenu(source);
        if(catalog.DownloadSource<0||catalog.DownloadSource>=ModelDownload.Labels.Length)catalog.DownloadSource=0;
        source.SelectedIndex=catalog.DownloadSource;
        Label("SourceHint",ModelDownload.Hint(source.SelectedIndex));
        source.SelectionChanged+=(o,e)=>{
            if(source.SelectedIndex<0)return;
            catalog.DownloadSource=source.SelectedIndex;Label("SourceHint",ModelDownload.Hint(source.SelectedIndex));SaveEmbedded();
        };
        var mode=Get<ComboBox>("EmbeddedMode");var delay=Get<ComboBox>("EmbeddedIdle");
        var modes=new[]{"auto","cpu"};mode.ItemsSource=new[]{"自动加速","仅 CPU"};
        mode.SelectedIndex=Math.Max(0,Array.IndexOf(modes,catalog.EmbeddedMode));engine.Embedded.Mode=modes[mode.SelectedIndex];
        delay.ItemsSource=idleChoices.Select(m=>m==0?"从不":m+" 分钟").ToArray();
        delay.SelectedIndex=Math.Max(0,Array.IndexOf(idleChoices,catalog.EmbeddedIdle));catalog.EmbeddedIdle=idleChoices[delay.SelectedIndex];
        PrepareMenu(mode);PrepareMenu(delay);
        mode.SelectionChanged+=(o,e)=>{
            int n=mode.SelectedIndex;if(n<0||engine.Embedded.Mode==modes[n])return;
            if(!CanReleaseEmbedded()){mode.SelectedIndex=Array.IndexOf(modes,engine.Embedded.Mode);return;}
            catalog.EmbeddedMode=engine.Embedded.Mode=modes[n];EmbeddedFeedback("下次翻译时使用"+mode.SelectedItem+"。");SaveEmbedded();
        };
        delay.SelectionChanged+=(o,e)=>{if(delay.SelectedIndex>=0){catalog.EmbeddedIdle=idleChoices[delay.SelectedIndex];SaveEmbedded();}};
        On("EmbeddedRelease",()=>{if(CanReleaseEmbedded())EmbeddedFeedback("内存已释放，模型文件已保留。");});
        On("EmbeddedFolder",()=>{
            using(var dialog=new Forms.FolderBrowserDialog{Description="选择内置翻译模型的下载目录。不会自动移动已有文件。",SelectedPath=engine.Embedded.Folder}){
                if(dialog.ShowDialog()!=Forms.DialogResult.OK)return;
                if(new[]{EmbeddedFile.Haidass,EmbeddedFile.Q4,EmbeddedFile.Q8}.Any(x=>x.Find(engine.Embedded.Folder)!=null&&x.Find(dialog.SelectedPath)==null)){
                    EmbeddedFeedback("请先将已有模型复制到新目录，再切换下载位置。");return;
                }
                if(!CanReleaseEmbedded())return;
                engine.Embedded.Folder=catalog.ModelFolder=dialog.SelectedPath;RefreshModels();EmbeddedFeedback("下载位置："+catalog.ModelFolder);SaveEmbedded();
            }
        });
    }
    void UpdateEmbeddedState(){
        foreach(var pair in embeddedLabels){
            var f=pair.Key.Embedded;string file=f.Find(engine.Embedded.Folder);
            string state=file==null?"未安装":engine.Embedded.Loaded==f?engine.Embedded.Status:"已安装";
            pair.Value.Text=f.RuntimeTag+"  ·  "+f.Volume+"  ·  "+state;pair.Value.ToolTip=file??f.Name;
        }
        Btn("EmbeddedRelease").IsEnabled=engine.Embedded.Loaded!=null;
    }
    void RefreshEmbedded(){
        var rows=Get<StackPanel>("EmbeddedRows");rows.Children.Clear();embeddedLabels.Clear();
        Get<ComboBox>("EmbeddedSource").IsEnabled=embeddedDownload==null;
        Btn("EmbeddedFolder").ToolTip=engine.Embedded.Folder;Btn("EmbeddedFolder").IsEnabled=embeddedDownload==null;
        foreach(var p in new[]{ModelProfile.Fast,ModelProfile.Light,ModelProfile.Precise}){
            var f=p.Embedded;var installed=f.Find(engine.Embedded.Folder)!=null;
            var info=new StackPanel{MinWidth=175,VerticalAlignment=VerticalAlignment.Center};
            info.Children.Add(new TextBlock{Text=p.DisplayName+(p==engine.Active&&installed?"  ·  当前":""),FontSize=15,FontWeight=FontWeights.SemiBold});
            var label=embeddedLabels[p]=new TextBlock{Style=(Style)w.Resources["Note"],FontSize=12,Margin=new Thickness(0,4,0,0)};info.Children.Add(label);
            var row=new DockPanel{Margin=new Thickness(0,10,0,8)};rows.Children.Add(row);DockPanel.SetDock(info,Dock.Left);row.Children.Add(info);
            var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};row.Children.Add(actions);
            if(downloadingModel==p){actions.Children.Add(ModelAction("暂停",()=>{if(embeddedDownload!=null)embeddedDownload.Cancel();}));continue;}
            if(installed){
                if(p!=engine.Active)actions.Children.Add(ModelAction("设为全局",()=>ChangeModel(p)));
                if(!p.BilingualOnly){
                    if(p!=engine.Preferred)actions.Children.Add(ModelAction("设为精译",()=>{if(ReviewLocked())return;var prev=catalog.Preferred;catalog.Preferred=p.Id;try{SaveCatalog();}catch{catalog.Preferred=prev;throw;}RefreshModels();}));
                    else actions.Children.Add(new TextBlock{Text="精译模型",Style=(Style)w.Resources["Note"],VerticalAlignment=VerticalAlignment.Center});
                }
                actions.Children.Add(ModelAction("试译测速",()=>TryEmbedded(p)));
            }
            if(embeddedDownload==null){
                if(installed){
                    var more=ModelAction("修复",()=>RepairEmbedded(p));more.ToolTip="重新下载或导入官方模型文件";actions.Children.Add(more);
                }else{
                    actions.Children.Add(ModelAction("导入",()=>InstallEmbedded(p,true)));
                    var download=ModelAction(File.Exists(Path.Combine(engine.Embedded.Folder,f.Name+".part"))?"继续下载":"下载",()=>InstallEmbedded(p,false));
                    download.Style=(Style)w.Resources["Blue"];actions.Children.Add(download);
                }
            }
        }
        UpdateEmbeddedState();
    }
    void RepairEmbedded(ModelProfile p){
        var answer=Prompt(w,"修复内置模型","重新下载 "+p.Embedded.Volume+"，或选择本机已有的官方文件。校验通过后才会替换。","重新下载").Alternative("从文件导入").Show();
        if(answer!=DialogChoice.Cancel)InstallEmbedded(p,answer==DialogChoice.Secondary);
    }
    async void InstallEmbedded(ModelProfile p,bool import){
        if(embeddedDownload!=null)return;var f=p.Embedded;string path=null;
        if(import){var dialog=new OpenFileDialog{Title="选择 "+f.Name,Filter="GGUF 翻译模型|*.gguf"};if(dialog.ShowDialog(w)!=true)return;path=dialog.FileName;}
        if(engine.Embedded.Loaded==f&&!CanReleaseEmbedded())return;
        var job=embeddedDownload=new CancellationTokenSource();downloadingModel=p;RefreshEmbedded();
        var progress=new Progress<string>(msg=>{if(!quitting&&job==embeddedDownload)EmbeddedFeedback(f.Title+"  ·  "+msg);});
        var bar=Get<ProgressBar>("EmbeddedProgress");bar.Value=0;bar.Visibility=import?Visibility.Collapsed:Visibility.Visible;
        var percent=new Progress<int>(x=>{if(!quitting&&job==embeddedDownload)bar.Value=x;});
        int choice=catalog.DownloadSource;
        EmbeddedFeedback(import?"正在检查模型文件…":"正在准备下载…");
        try{
            await Task.Run(()=>f.Install(engine.Embedded.Folder,path,progress,job.Token,choice,percent));
            engine.Clear();if(engine.Active==p){Status(f.Title+" · 已就绪");Get<Border>("Welcome").Visibility=Visibility.Collapsed;}
            EmbeddedFeedback(f.Title+" 已就绪。"+(engine.Active==p?"现在可以离线翻译了。":"点击「设为全局」即可切换。"));
        }catch(OperationCanceledException){EmbeddedFeedback(import?"已取消导入。":"已暂停，点击「继续下载」可恢复。");}
        catch(Exception e){EmbeddedFeedback(e.Message);}
        finally{bar.Visibility=Visibility.Collapsed;job.Dispose();downloadingModel=null;embeddedDownload=null;if(!quitting)RefreshModels();}
    }
    async void TryEmbedded(ModelProfile p){
        if(fileJob!=null||speechJob!=null||region!=null){EmbeddedFeedback("请先结束正在进行的翻译任务。");return;}
        if(!testingProfiles.Add(p))return;
        EmbeddedFeedback("正在本机试译，首次加载需要一些时间…");
        try{
            using(var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(3))){
                var clock=Stopwatch.StartNew();await engine.TestModel(p,cancel.Token);long prep=clock.ElapsedMilliseconds;clock.Restart();
                var text=await engine.TranslateOnce(p,"The shop opens at 9 a.m. and closes at 5 p.m.","简体中文",cancel.Token,null);
                EmbeddedFeedback(engine.Embedded.Status+"  ·  准备 "+prep+" ms  ·  试译 "+clock.ElapsedMilliseconds+" ms\n"+text);
            }
        }catch(Exception e){EmbeddedFeedback(e.Message);}finally{testingProfiles.Remove(p);if(!quitting)UpdateEmbeddedState();}
    }
}
}
