using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace Yichuang {
public partial class Desktop {
    const string InputScene="输入翻译",SelectionScene="划词翻译",ShotScene="截图翻译",WatchScene="固定区域",FileScene="文件翻译",VoiceSceneKey="语音翻译";
    ModelProfile Scene(string name){
        string id;
        if(!catalog.Scenes.TryGetValue(name,out id)||string.IsNullOrEmpty(id))return name==InputScene?engine.InputLocal():engine.Active;
        return engine.WebModels.FirstOrDefault(p=>p.Id==id)??ModelProfile.Missing;
    }
    void RefreshScenes(ModelProfile[] choices){
        var list=Get<StackPanel>("SceneList");list.Children.Clear();
        foreach(var name in new[]{SelectionScene,InputScene,ShotScene,WatchScene,FileScene,VoiceSceneKey}){
            var row=new DockPanel{Margin=new Thickness(0,4,0,4)};list.Children.Add(row);
            row.Children.Add(new TextBlock{Text=name,Width=110,VerticalAlignment=VerticalAlignment.Center});
            var box=new ComboBox{MinWidth=160,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            System.Windows.Automation.AutomationProperties.SetName(box,name+"模型");
            if(name==SelectionScene)selectionModelBox=box;
            if(name==InputScene)inputModelBox=box;
            row.Children.Add(box);box.Items.Add(name==InputScene?"自动选择本地  ·  "+engine.InputLocal().DisplayName:"跟随全局  ·  "+engine.Active.Label);
            foreach(var p in choices)box.Items.Add(p.Label);
            string prior;catalog.Scenes.TryGetValue(name,out prior);
            int selected=string.IsNullOrEmpty(prior)?0:Array.FindIndex(choices,p=>p.Id==prior)+1;
            if(selected==0&&!string.IsNullOrEmpty(prior))selected=box.Items.Add("原模型不可用，请重新选择");
            box.SelectedIndex=selected;PrepareMenu(box);
            bool changing=false;
            box.SelectionChanged+=(s,e)=>{
                if(changing||box.SelectedIndex==selected)return;
                changing=true;
                try{
                    if(box.SelectedIndex<0||box.SelectedIndex>choices.Length)return;
                    if((name==VoiceSceneKey&&speechJob!=null)||(name==FileScene&&fileJob!=null)||(name==WatchScene&&region!=null)||selecting){Label("SceneHint","请先停止该场景的任务，再更换模型。");return;}
                    var model=box.SelectedIndex==0?null:choices[box.SelectedIndex-1];
                    if(model!=null&&!engine.WebModels.Contains(model)){Label("SceneHint","模型已更改，请重新选择。");return;}
                    if(model==null)catalog.Scenes.Remove(name);else catalog.Scenes[name]=model.Id;
                    try{SaveCatalog();}catch{if(prior==null)catalog.Scenes.Remove(name);else catalog.Scenes[name]=prior;throw;}
                    selected=box.SelectedIndex;prior=model==null?null:model.Id;
                    if(name==SelectionScene||name==ShotScene)CancelSelection();
                    if(name==FileScene&&pdfPaths.Length>0)PaperHint();
                    Label("SceneHint",name+" · "+box.SelectedItem+"，下次翻译生效。"+(Scene(name).Local?"":"云端会接收待翻译文字，可能产生费用。"));
                }catch(Exception ex){Label("SceneHint",ex.Message);}
                finally{
                    bool accepted=selected==box.SelectedIndex;box.SelectedIndex=selected;changing=false;
                    if(box==CurrentHubBox){
                        RefreshHubModel();Status(Get<TextBlock>("SceneHint").Text,accepted);
                        if(name==SelectionScene)ShowPromptSample();
                    }
                }
            };
        }
        RefreshHubModel();
        Label("SceneHint","输入翻译默认只用本地，其余未指定时跟随全局。云端会发送待翻译文字，可能产生费用。模型不可用时不会自动切换服务。");
    }
    void SetupTasks(){

        var refresh=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(650)};
        Action paint=()=>{
            Label("TaskSummary",engine.WorkSummary);
            var jobs=new System.Collections.Generic.List<string>();
            if(translating!=null)jobs.Add("文本翻译 · "+engine.Active.Label);
            if(fileJob!=null)jobs.Add("文件翻译 · "+(paused?"已暂停":batchPosition)+(runningFile==null?"":"  "+System.IO.Path.GetFileName(runningFile.Source)+"  "+runningFile.Fraction.ToString("P0")));
            if(speechJob!=null)jobs.Add("语音 · "+Btn("SpeechLive").Content);
            if(region!=null)jobs.Add("固定区域 · "+(watchingPaused?"已暂停":watchStyle.Display==2?"仅识别原文":Scene(WatchScene).Label));
            Label("TaskDetails",(jobs.Count>0?string.Join("\n",jobs)+"\n":"")+"上方为模型请求数，包含网页及浮窗请求。网页任务在对应标签页停止。");
            Btn("TaskText").Visibility=ShowIf(translating!=null);Btn("TaskFiles").Visibility=Btn("TaskFileStop").Visibility=ShowIf(fileJob!=null);
            Btn("TaskFiles").IsEnabled=Btn("PauseFile").IsEnabled;Btn("TaskFiles").Content=paused?"继续文件":"暂停文件";
            Btn("TaskVoice").Visibility=ShowIf(speechJob!=null);Btn("TaskRegion").Visibility=ShowIf(region!=null);Btn("TaskRegion").Content=watchingPaused?"继续区域":"暂停区域";
        };
        refresh.Tick+=(s,e)=>paint();
        Get<TextBlock>("TaskSummary").IsVisibleChanged+=(s,e)=>{if((bool)e.NewValue){paint();refresh.Start();}else refresh.Stop();};
        On("TaskText",()=>{Cancel();paint();});On("TaskVoice",()=>Page(8));On("TaskRegion",()=>{PauseWatch();paint();});
        On("TaskFiles",()=>{if(fileJob!=null&&Btn("PauseFile").IsEnabled)Btn("PauseFile").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));paint();});
        On("TaskFileStop",()=>{if(fileJob!=null)fileJob.Cancel();paint();});
    }
}
}
