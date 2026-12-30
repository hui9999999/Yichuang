#if TESTING
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
namespace Yichuang {
public partial class Desktop {
    public void QueueTest(string pdf){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;w.Left=-6000;w.Top=-6000;w.WindowStartupLocation=WindowStartupLocation.Manual;
        w.Loaded+=async(o,e)=>{
            try{
                Theme(1);Page(1);w.Width=1080;w.Height=690;
                string dir=Directory.CreateDirectory(Path.GetFullPath("queue-"+Guid.NewGuid().ToString("N"))).FullName;
                string paper=Path.Combine(dir,"ResNet.pdf"),text=Path.Combine(dir,"Notes.txt"),md=Path.Combine(dir,"An overview of recent advances in machine learning and artificial intelligence.md");
                File.Copy(pdf,paper);File.WriteAllText(text,"The sky is blue.\nWe went to the bank.");File.WriteAllText(md,"# Introduction\n\nHello world.");
                SelectFiles(new[]{paper});await Task.Delay(300);for(int i=0;i<40&&!fileTasks[paper].Info.Contains("页");i++)await Task.Delay(50);w.UpdateLayout();
                SaveSelectionPreview((FrameworkElement)w.Content,"queue-light.png");
                if(!Checked("Recover")||!fileTasks[paper].Meta.Text.Contains("页")||Get<Border>("OutputChoice").IsVisible)throw new Exception("PDF metadata or output choice: "+fileTasks[paper].Meta.Text);
                Get<ComboBox>("PaperFormat").SelectedIndex=0;if(!Get<Border>("OutputChoice").IsVisible)throw new Exception("flexible PDF");
                Get<ComboBox>("PaperFormat").SelectedIndex=PaperSettings.Spread;SetFileTerms(paper,"network=网络\nlearning=学习");
                SelectFiles(new[]{md,paper,text});MoveFile(fileTasks[text],fileTasks[md]);
                if(selected.Length!=3||selected[1]!=text||!documentTerms.ContainsKey(paper)||!Get<Border>("OutputChoice").IsVisible)throw new Exception("append/reorder");
                await Task.Delay(200);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"queue-multi.png");
                Theme(2);w.Width=810;w.Height=540;await Task.Delay(180);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"queue-dark.png");
                var bar=Get<Border>("FileBar");if(Btn("Export").TranslatePoint(new Point(Btn("Export").ActualWidth,0),bar).X>bar.ActualWidth||fileTasks[md].More.ActualWidth<20)throw new Exception("clipping");
                SetFileTerms(text,"bank=银行");SetQueue(new[]{text,md});if(documentTerms.ContainsKey(paper)||!documentTerms.ContainsKey(text))throw new Exception("remove scope");
                string prior=Path.Combine(dir,"Notes.译文.txt");File.WriteAllText(prior,"do not overwrite");
                var input=fileTasks[text];var second=fileTasks[md];second.Custom=prior;
                var names=Destinations(PendingFiles());if(names[text]==prior||names[md]==prior||names[text]==names[md])throw new Exception("collision");
                second.Custom=Path.Combine(dir,"missing","result.md");
                Theme(1);w.Width=1080;w.Height=690;
                engine.Embedded.Folder=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","dist","models"));engine.Active=ModelProfile.Light;
                target.SelectedItem="简体中文";Get<TextBox>("PaperTerms").Text="bank=河岸";
                var batch=RunFiles(PendingFiles());
                if(fileJob==null||Btn("Pick").IsEnabled||Get<StackPanel>("FileOptions").IsEnabled)throw new Exception("batch lock");
                Btn("PauseFile").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(!paused||input.State.Text!="已暂停")throw new Exception("pause");
                await Task.Delay(150);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"queue-paused.png");
                Btn("TaskFiles").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(paused)throw new Exception("resume in task panel");await batch;
                if(!input.Saved||second.Stage!=FileStage.Failed||PendingFiles().Single()!=second||File.ReadAllText(prior)!="do not overwrite"||File.ReadAllText(input.Output)==File.ReadAllText(text))throw new Exception("batch outcome: "+input.Detail+" / "+second.Detail);
                w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"queue-retry.png");
                string first=input.Output;second.Custom=null;await RunFiles(new[]{second});
                if(!second.Saved||input.Output!=first||!File.ReadAllText(second.Output).StartsWith("# ")||Directory.GetFiles(Path.Combine(dir,"Recovery"),"*.resume").Any())throw new Exception("single retry: "+second.Detail);
                var cancel=RunFiles(new[]{input});Btn("TaskFileStop").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await cancel;
                if(fileJob!=null||input.Stage!=FileStage.Cancelled||!Btn("Pick").IsEnabled)throw new Exception("cancel");
                // Interrupt after a completed segment and verify encrypted recovery
                // without reading or deleting anything in the user's Recovery directory.
                string restore=Path.Combine(dir,"restore.txt"),journalDir=Path.Combine(dir,"Recovery");
                using(var stop=new System.Threading.CancellationTokenSource()){
                    int step=0;var part=new Documents(engine,"简体中文",true,s=>{if(++step==2)stop.Cancel();},stop.Token){RecoveryDirectory=journalDir};
                    try{await part.Run(text,restore,true);throw new Exception("missing cancellation");}catch(OperationCanceledException){}
                }
                File.WriteAllText(Path.Combine(journalDir,"other.resume"),"other");
                if(File.Exists(restore)||ResumeFiles(journalDir).Length!=1)throw new Exception("recovery file filtering");
                var restart=new Documents(engine,"简体中文",true,s=>{},System.Threading.CancellationToken.None){RecoveryDirectory=journalDir};
                await restart.Run(text,restore,true);
                if(!File.Exists(restore)||ResumeFiles(journalDir).Length!=0)throw new Exception("recovery finalization");
                SetQueue(new string[0]);if(fileTasks.Count!=0||bar.IsVisible)throw new Exception("clear");
                SelectFiles(new[]{paper});var opt=GetPaper();
                var pages=await PaperPage.Read(paper,opt,s=>{},System.Threading.CancellationToken.None);
                var page=pages.First().Clone();page.Blocks=page.Blocks.Where(b=>b.Kind=="标题"||b.Kind=="正文").Take(1).ToList();
                reviewedPapers[PaperKey(paper,opt)]=new[]{page}.ToList();
                await RunFiles(PendingFiles());var result=fileTasks[paper];
                if(!result.Saved||reports.Count!=1||reports[0].SourcePath!=paper||result.Actions.Children.Count!=4||!File.Exists(result.Output))throw new Exception("PDF report actions: "+result.Detail);
                w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"queue-done.png");
                SelectFiles(new[]{md});if(reports.Count!=1||PendingFiles().Single().Source!=md)throw new Exception("report lost on append");
                SetQueue(new[]{md});if(reports.Count!=0||reviewedPapers.Count!=0)throw new Exception("stale PDF state");
                File.WriteAllText("queue-test.txt","PASS: PDF metadata, format constraints, append, reorder, scope, dark/compact, collision, pause/resume, real local TXT + Markdown, retry, cancel, encrypted recovery, clear, PDF subset export and report actions\n"+dir);
            }catch(Exception ex){File.WriteAllText("queue-test.txt",ex.ToString());Environment.ExitCode=1;}finally{Quit();}
        };Run();
    }
}
}
#endif
