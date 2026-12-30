using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
namespace Yichuang {
public partial class Desktop {
    static bool IsPdf(string path){return Path.GetExtension(path).Equals(".pdf",StringComparison.OrdinalIgnoreCase);}
    string OutputName(string input){
        return Path.GetFileNameWithoutExtension(input)+".译文"+(IsPdf(input)?PaperSettings.Extensions[Get<ComboBox>("PaperFormat").SelectedIndex]:Path.GetExtension(input));
    }
    string Destination(FileTask item){
        string name=OutputName(item.Source);
        if(item.Custom!=null)return Path.ChangeExtension(item.Custom,Path.GetExtension(name));
        return Path.Combine(outputFolder??Path.GetDirectoryName(item.Source),name);
    }
    // Reserve all source names, including a file that disappeared after being added.
    // Documents.Run still commits with File.Move so a later collision cannot overwrite a file.
    Dictionary<string,string> Destinations(IEnumerable<FileTask> batch){
        var paths=new HashSet<string>(selected,StringComparer.OrdinalIgnoreCase);
        var plan=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in batch.OrderBy(t=>t.Custom==null)){
            string original=Destination(item),dest=original;int copy=1;
            while(paths.Contains(dest)||File.Exists(dest)||Directory.Exists(dest)){
                dest=Path.Combine(Path.GetDirectoryName(original),Path.GetFileNameWithoutExtension(original)+" ("+(++copy)+")"+Path.GetExtension(original));
            }
            paths.Add(dest);plan.Add(item.Source,dest);
        }
        return plan;
    }
    void CustomOutput(FileTask item){
        string dest=Destination(item),ext=Path.GetExtension(dest);
        var dialog=new Microsoft.Win32.SaveFileDialog{Title="设置译文文件名",FileName=Path.GetFileName(dest),Filter="译文|*"+ext,DefaultExt=ext,OverwritePrompt=false,InitialDirectory=Path.GetDirectoryName(dest)};
        if(dialog.ShowDialog(w)!=true)return;
        if(!Path.GetExtension(dialog.FileName).Equals(ext,StringComparison.OrdinalIgnoreCase)||File.Exists(dialog.FileName)||selected.Contains(dialog.FileName,StringComparer.OrdinalIgnoreCase)){
            Prompt(w,"请选择新的文件名","请使用 "+ext+" 扩展名，且不要选择原文件或已有的文件。","知道了").Inform();return;
        }
        item.Custom=dialog.FileName;RefreshDestination();
    }
    void OutputMenu(){
        if(selected.Length==0||fileJob!=null)return;
        var menu=TermMenu();
        TermCommand(menu,"与原文件相同",()=>SetOutputFolder(null));
        TermCommand(menu,"选择文件夹…",()=>{
            using(var folder=new Forms.FolderBrowserDialog{Description="选择译文保存目录，同名文件会自动编号。",SelectedPath=outputFolder??Path.GetDirectoryName(selected[0])})
                if(folder.ShowDialog()==Forms.DialogResult.OK)SetOutputFolder(folder.SelectedPath);
        });
        if(selected.Length==1)TermCommand(menu,"自定义文件名…",()=>CustomOutput(fileTasks[selected[0]]));
        OpenTermMenu(Btn("ChangeOutput"),menu);
    }
    void SetOutputFolder(string folder){
        outputFolder=folder;
        foreach(var item in fileTasks.Values)if(item.Custom!=null)item.Custom=Path.Combine(folder??Path.GetDirectoryName(item.Source),Path.GetFileName(item.Custom));
        RefreshDestination();
    }
    void RefreshDestination(){
        if(selected.Length==0)return;
        var path=Get<TextBlock>("SavePath");var first=fileTasks[selected[0]];
        path.Text=selected.Length==1&&first.Custom!=null?Destination(first):
            selected.Length>1&&fileTasks.Values.Any(t=>t.Custom!=null)?"部分文件已自定义，详见 ⋯":outputFolder??"与原文件相同";
        path.ToolTip=(selected.Length==1?Destination(first):"各文件按所选位置保存")+"\n同名文件自动编号，不会覆盖已有文件。";
        foreach(var entry in fileTasks.Values)entry.More.ToolTip="更多操作 · 计划保存到\n"+Destination(entry);
    }
    FileTask[] PendingFiles(){
        var all=selected.Select(s=>fileTasks[s]).ToArray();
        return all.All(item=>item.Saved)?all:all.Where(item=>!item.Saved).ToArray();
    }
    void RefreshFileControls(){
        bool idle=fileJob==null;
        foreach(var name in new[]{"Pick","ClearQueue","FileOptions","SaveOptions","PaperPanel"})Get<FrameworkElement>(name).IsEnabled=idle;
        foreach(var item in fileTasks.Values){item.Terms.IsEnabled=idle;FileActions(item);}
        var files=PendingFiles();bool again=files.Length>0&&files.All(t=>t.Saved);
        var run=Btn("Export");run.Tag=idle?"\uE768":"\uE711";
        bool retry=files.Length>0&&files.All(t=>t.Stage==FileStage.Failed);
        run.Content=!idle?"取消任务":(again?"重新翻译":retry?"重试":"开始翻译")+(selected.Length>1?" "+files.Length+" 个文件":"");
        if(idle){Btn("PauseFile").Visibility=Visibility.Collapsed;Btn("PauseFile").Content="暂停";Btn("PauseFile").Tag="\uE769";}
        RefreshDestination();
    }
    bool ApproveBatch(PaperSettings paper,bool hasPdf){
        if(paper.Translator==ModelProfile.Missing)return AllowCloud(paper.Translator,FileScene);
        if(hasPdf&&paper.Hybrid&&!paper.Translator.Local){Label("Progress","智能混合翻译需要本地模型初译，请先选择本地模型。");return false;}
        if(hasPdf&&paper.Review>0){
            if(paper.Reviewer==null){Label("Progress","请先设置精译模型，或选择当前模型审校。");return false;}
            if(paper.Hybrid){
                if(!paper.Reviewer.Local&&!ConfirmDialog("智能混合翻译","仅将检查发现的可疑段落（原文、初译及匹配术语）发送到 "+new Uri(paper.Reviewer.Endpoint).Authority+"（"+paper.Reviewer.Model+"）。可能产生费用，适用于本批 PDF。","允许本批审校"))return false;
            }else if(!AllowCloud(paper.Reviewer,"论文精校（原文及初译）"))return false;
        }
        return AllowCloud(paper.Translator,"文件翻译");
    }
    async void StartFiles(FileTask only){
        if(fileJob!=null||selected.Length==0)return;
        try{await RunFiles(only==null?PendingFiles():new[]{only});}
        catch(Exception ex){Label("Progress",ex.Message);Error(ex);}
    }
    async Task RunFiles(FileTask[] files){
        var paper=GetPaper();bool hasPdf=files.Any(t=>IsPdf(t.Source));
        if(!string.IsNullOrWhiteSpace(paper.Terms))ValidateFileTerms(paper.Terms);
        var outputs=Destinations(files);
        if(!ApproveBatch(paper,hasPdf))return;
        if(fileNotice!=null)fileNotice.Close();
        string lang=Target;bool both=Get<RadioButton>("Bilingual").IsChecked==true,resume=Checked("Recover");
        var job=fileJob=new CancellationTokenSource();paused=false;
        int completed=0,review=0;string saved=null;
        var meter=Get<ProgressBar>("FileProgress");
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(o,e)=>{if(runningFile!=null)PaintFile(runningFile);};
        try{
            Btn("PauseFile").Visibility=Visibility.Visible;RefreshFileControls();
            localFileJob=engine.UsesLocalService(paper.Translator)||hasPdf&&paper.Review>0&&engine.UsesLocalService(paper.Reviewer);
            RefreshLocalControls();timer.Start();
            meter.Maximum=files.Length;meter.Value=0;meter.Visibility=files.Length>1?Visibility.Visible:Visibility.Collapsed;
            for(int i=0;i<files.Length;i++){
                job.Token.ThrowIfCancellationRequested();
                var item=runningFile=files[i];string path=item.Source,dest=outputs[path];
                batchPosition=files.Length>1?(i+1)+" / "+files.Length+"   ·   ":"";
                item.Time.Restart();item.Fraction=0;item.Actions.Visibility=Visibility.Collapsed;item.Stage=IsPdf(path)?FileStage.Parsing:FileStage.Translating;item.Detail="";PaintFile(item);
                reports.RemoveAll(r=>r.SourcePath==path);
                try{
                    if(!File.Exists(path))throw new IOException("找不到原文件，请检查是否已移动或删除。");
                    if(!Directory.Exists(Path.GetDirectoryName(dest)))throw new IOException("保存位置不可用，请更改位置。");
                    // Report on the worker at every safe pause point, but do not redraw
                    // twice per line on large subtitles or documents with many runs.
                    double fraction=0;long lastUpdate=-100;
                    var docs=new Documents(engine,lang,both,p=>{
                        job.Token.ThrowIfCancellationRequested();
                        long now=item.Time.ElapsedMilliseconds;
                        if(now-lastUpdate>=100||paused||p.StartsWith("正在排版")){
                            lastUpdate=now;
                            w.Dispatcher.Invoke(()=>{item.Fraction=fraction;meter.Value=i+fraction;item.Detail=p;PaintFile(item);});
                        }
                        while(paused){job.Token.ThrowIfCancellationRequested();Thread.Sleep(100);}
                    },job.Token);
                    if(isolated)docs.RecoveryDirectory=Path.Combine(Path.GetDirectoryName(dest),"Recovery");
                    docs.Paper=paper.Copy();string terms;
                    if(documentTerms.TryGetValue(path,out terms))docs.Paper.DocumentTerms=terms;
                    if(!IsPdf(path)&&!string.IsNullOrWhiteSpace(paper.Terms)){
                        docs.Paper.DocumentTerms=string.Join("\n",Documents.Glossary(docs.Paper.DocumentTerms+"\n"+paper.Terms).Select(t=>t[0]+"="+t[1]));
                    }
                    docs.Fraction=f=>fraction=f;
                    if(IsPdf(path)){
                        if(files.Length==1)AttachReader(docs,path);
                        while(paused)await Task.Delay(100,job.Token);
                        Btn("PauseFile").IsEnabled=false;
                        try{docs.Reviewed=await PreparePaper(path,docs.Paper,false,job.Token);}
                        finally{Btn("PauseFile").IsEnabled=true;}
                        job.Token.ThrowIfCancellationRequested();item.Stage=FileStage.Translating;item.Detail="";PaintFile(item);
                    }
                    await Task.Run(()=>docs.Run(path,dest,resume));
                    bool check=docs.MarkdownNotice!=null||docs.PaperNotice!=null&&docs.Results.Any(t=>t.Warning!=null||!t.Block.Keep&&(t.Partial||t.Value==t.Source));
                    if(check)review++;
                    if(docs.PaperNotice!=null)AddReport(path,docs);
                    item.Stage=check?FileStage.Review:FileStage.Done;item.Output=dest;item.Fraction=1;
                    item.Summary=docs.MarkdownNotice??docs.PaperNotice;
                    item.Detail=Path.GetFileName(dest)+(docs.MarkdownNotice!=null?"  ·  "+docs.MarkdownNotice:check?"  ·  请查看质量报告":"");
                    if(docs.CleanupNotice!=null){
                        item.Detail+="  ·  "+docs.CleanupNotice;
                        item.Summary=string.IsNullOrEmpty(item.Summary)?docs.CleanupNotice:item.Summary+"  ·  "+docs.CleanupNotice;
                    }
                    completed++;if(saved==null)saved=dest;
                }catch(OperationCanceledException){
                    if(!job.IsCancellationRequested&&item.Stage!=FileStage.Parsing){item.Stage=FileStage.Failed;item.Detail="请求超时或中断，请重试。";}
                    else{job.Cancel();item.Stage=FileStage.Cancelled;item.Detail="";throw;}
                }catch(Exception ex){
                    item.Stage=job.IsCancellationRequested?FileStage.Cancelled:FileStage.Failed;item.Detail=ex.Message;job.Token.ThrowIfCancellationRequested();
                }finally{
                    item.Time.Stop();PaintFile(item);FileActions(item);runningFile=null;
                    if(!job.IsCancellationRequested)meter.Value=i+1;
                }
            }
            int failed=files.Length-completed;
            Label("Progress",files.Length==1?(saved!=null?"已保存到 "+saved:files[0].Detail):"已完成 "+completed+" / "+files.Length+(review>0?"   ·   待核对 "+review:"")+(failed>0?"   ·   失败 "+failed:""));
            var outcome=FileOutcome.From(files.Length,completed,0,review,saved,job.IsCancellationRequested);
            if(outcome!=null&&files.Where(f=>f.Saved).Select(f=>Path.GetDirectoryName(f.Output)).Distinct(StringComparer.OrdinalIgnoreCase).Count()>1)outcome.Folder=null;
            if(!isolated)NotifyFileOutcome(outcome);
        }catch(OperationCanceledException){Label("Progress","已取消，已完成 "+completed+" 个文件。"+(resume?"再次开始时会复用匹配的进度。":""));}
        finally{
            timer.Stop();batchPosition="";paused=false;runningFile=null;meter.Visibility=Visibility.Collapsed;
            if(localFileJob)engine.ResetLocalIdle();localFileJob=false;fileJob=null;livePaper=null;
            job.Dispose();RefreshLocalControls();RefreshReader();RefreshModels();RefreshFileControls();
        }
    }
}
}
