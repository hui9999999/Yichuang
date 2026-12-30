using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Yichuang {
public partial class Desktop {
    readonly string modelsPath=Path.Combine(Bridge.Folder,"models.json");
    ModelSettings catalog=new ModelSettings();
    ModelProfile editing;
    bool rebinding,isolated;
    string draftId;
    bool automaticName,settingName;
    CancellationTokenSource editorProbe;
    readonly HashSet<string> approvals=new HashSet<string>();
    IEnumerable<ModelProfile> Models {get{return new[]{ModelProfile.Fast,ModelProfile.Light,ModelProfile.Precise}.Where(x=>x==engine.Active||x.Id==catalog.Active||x.Embedded.Find(engine.Embedded.Folder)!=null).Concat(ExternalModels);}}
    IEnumerable<ModelProfile> ExternalModels{get{return new[]{ModelProfile.Builtin}.Concat(catalog.Profiles);}}
    readonly HashSet<string> webDenials=new HashSet<string>();
    bool askingCloud;
    void ResetWebConsent(){
        approvals.RemoveWhere(k=>k.EndsWith("|网页翻译")||k.EndsWith("|网页输入翻译")||k.EndsWith("|网页精译"));
        webDenials.Clear();
    }
    bool AskCloud(string message,string feature,CancellationToken ct=default(CancellationToken)){
        if(feature==SelectionScene||feature==ShotScene||feature==InputScene||feature=="网页输入翻译"||feature=="网页翻译"||feature=="网页精译"){
            // Keep the selection or browser tab visible while the modal dialog owns focus.
            var dialog=new AppDialog(null,"云端确认",message,"允许发送",StyleWindow);
            dialog.Host.Topmost=true;
            dialog.Host.Loaded+=(s,e)=>dialog.Host.Activate();
            using(ct.CanBeCanceled?ct.Register(()=>dialog.Host.Dispatcher.BeginInvoke(new Action(()=>{try{dialog.Host.Close();}catch(InvalidOperationException){}}))):default(CancellationTokenRegistration))
                return dialog.Show()==DialogChoice.Primary;
        }
        if(!w.IsVisible||w.WindowState==WindowState.Minimized)Show();
        return ConfirmDialog("云端确认",message,"允许发送");
    }
    bool AllowCloud(ModelProfile p,string feature){return AllowCloud(p,feature,CancellationToken.None);}
    bool AllowCloud(ModelProfile p,string feature,CancellationToken ct){
        if(p==ModelProfile.Missing){Notice("场景模型不可用，请在模型管理中重新选择。");return false;}
        if(p.Local)return true;
        if(ct.IsCancellationRequested)return false;
        if(!w.Dispatcher.CheckAccess())return w.Dispatcher.Invoke(()=>AllowCloud(p,feature,ct));
        if(quitting||ct.IsCancellationRequested)return false;
        string key=p.Identity+"|"+feature;
        if(approvals.Contains(key))return true;
        bool web=feature=="网页输入翻译"||feature=="网页翻译"||feature=="网页精译";
        if(askingCloud||webDenials.Contains(key))return false;
        string note=feature=="全局翻译"?"这个选择会保存，用于文本翻译和跟随全局的场景，包括自动翻译、划词、剪贴板和截图识别的文字。文件、网页和实时字幕另行确认。":"本次运行中允许“"+feature+"”使用此云端服务。";
        string message=note+"\n\n原文及匹配的术语将发送到 "+new Uri(p.Endpoint).Authority+"（"+p.Model+"），可能产生费用。是否继续？";
        if(web)message+="\n\n选择将用于本次运行的所有网页。可在模型管理中重置网页授权。";
        askingCloud=true;
        try{
            if(!AskCloud(message,feature,ct)){if(web&&!ct.IsCancellationRequested)webDenials.Add(key);return false;}
            approvals.Add(key);return true;
        }finally{askingCloud=false;}
    }
    void SetupModels(bool testing){
        isolated=testing;
        engine.Notify=msg=>w.Dispatcher.BeginInvoke(new Action(()=>{if(!quitting)Notice(msg);}));
        engine.Consent=AllowCloud;engine.ConsentCancel=AllowCloud;
        if(!testing){
            engine.LoadUsage(Path.Combine(Bridge.Folder,"usage.json"));
            try{catalog=ModelSettings.LoadOrCreate(modelsPath,settings);}
            catch(Exception){catalog.Active=ModelProfile.Fast.Id;Status("模型配置不可用，本次使用内置模型。",false);}
        }
        SetupTasks();SetupEmbedded();
        engine.Active=Models.FirstOrDefault(p=>p.Id==catalog.Active)??ModelProfile.Builtin;
        engine.LocalStyle=Engine.StyleName(catalog.LocalStyle);engine.LocalPrompt=catalog.LocalPrompt??"";
        if(engine.LocalStyle=="自定义"&&string.IsNullOrWhiteSpace(engine.LocalPrompt))engine.LocalStyle=Engine.Styles[0];
        var localStyle=Get<ComboBox>("LocalStyle");localStyle.ItemsSource=Engine.Styles;localStyle.SelectedItem=engine.LocalStyle;
        Get<TextBox>("LocalPrompt").Text=engine.LocalPrompt;
        On("SaveLocalStyle",()=>{
            SetStyle(ModelProfile.Builtin,(string)localStyle.SelectedItem,Get<TextBox>("LocalPrompt").Text.Trim());
            Status("已保存本地翻译风格 · "+engine.LocalStyle);
        });
        var writing=Get<ComboBox>("WritingStyle");writing.ItemsSource=Engine.Styles;
        writing.SelectionChanged+=(o,e)=>{
            if(rebinding||writing.SelectedItem==null)return;
            var chosen=(string)writing.SelectedItem;var model=engine.Active;
            if(chosen==engine.StyleOf(model))return;
            try{
                if(chosen=="自定义"&&string.IsNullOrWhiteSpace(engine.CustomOf(model))){
                    Page(6);
                    if(Get<Border>("ModelForm").Visibility==Visibility.Visible){Status("请先保存或取消正在编辑的模型。",false);return;}
                    if(model.Hunyuan){Get<Expander>("LocalOptions").IsExpanded=true;localStyle.SelectedItem=chosen;Get<ScrollViewer>("Page6").ScrollToTop();Get<TextBox>("LocalPrompt").Focus();}
                    else{EditModel(model);Get<Expander>("AdvancedModel").IsExpanded=true;Get<ComboBox>("ApiStyle").SelectedItem=chosen;Get<TextBox>("ApiPrompt").Focus();}
                    Status("填写自定义要求并保存后即可使用。",false);return;
                }
                SetStyle(model,chosen,engine.CustomOf(model));
                if(!string.IsNullOrWhiteSpace(source.Text))Translate();
            }catch(Exception ex){Error(ex);}finally{SyncStyle();}
        };
        var id=Get<ComboBox>("ModelId");
        // ComboBox.Text changes for both keyboard entry and drop-down selection.
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty,typeof(ComboBox)).AddValueChanged(id,(o,e)=>{
            if(rebinding)return;
            InvalidateProbe();UpdateModelOptions();
        });
        Get<TextBox>("ModelName").TextChanged+=(o,e)=>{
            if(!rebinding&&!settingName)automaticName=string.IsNullOrWhiteSpace(Get<TextBox>("ModelName").Text);
        };
        Get<PasswordBox>("ApiKey").PasswordChanged+=(o,e)=>{if(!rebinding)InvalidateProbe();};
        foreach(var flag in new[]{"StreamApi","ThinkApi"}){
            var option=Get<CheckBox>(flag);
            option.Checked+=(o,e)=>{if(!rebinding)InvalidateProbe();};
            option.Unchecked+=(o,e)=>{if(!rebinding)InvalidateProbe();};
        }
        Get<ComboBox>("ApiStyle").SelectionChanged+=(o,e)=>{if(!rebinding)InvalidateProbe();};
        foreach(var field in new[]{"ApiTimeout","ApiPrompt"})Get<TextBox>(field).TextChanged+=(o,e)=>{if(!rebinding)InvalidateProbe();};
        var provider=Get<ComboBox>("Provider");provider.ItemsSource=new[]{"DeepSeek","自定义兼容 API","Ollama（本机）","硅基流动","LM Studio（本机）"};
        Get<ComboBox>("ApiStyle").ItemsSource=Engine.Styles;
        foreach(string name in new[]{"ModelName","ApiUrl","ApiTimeout","InputPrice","OutputPrice","CostAlert"}){
            var t=Get<TextBox>(name);t.AcceptsReturn=false;t.TextWrapping=TextWrapping.NoWrap;t.VerticalScrollBarVisibility=ScrollBarVisibility.Hidden;
        }
        provider.SelectionChanged+=(o,e)=>{if(!rebinding)Preset(provider.SelectedIndex);};
        Get<TextBox>("ApiUrl").TextChanged+=(o,e)=>{
            if(rebinding)return;
            InvalidateProbe();Get<PasswordBox>("ApiKey").Clear();
            var previous=id.Text;rebinding=true;id.ItemsSource=null;id.Text=previous;rebinding=false;
            Label("KeyLabel","API Key · 地址变更后请重新填写");UpdateModelOptions();
        };
        On("ResetWebConsent",()=>{ResetWebConsent();Status("已重置网页授权，下次调用云端时会重新询问。");});
        On("AddModel",()=>EditModel(null));On("CancelModel",CloseEditor);On("SaveModel",SaveModel);
        On("FetchModels",()=>ProbeEditor(true));On("ProbeModel",()=>ProbeEditor(false));
        Get<ComboBox>("GlobalModel").SelectionChanged+=(o,e)=>{
            if(rebinding)return;
            var chosen=Get<ComboBox>("GlobalModel").SelectedItem as ModelProfile;
            if(chosen!=null&&chosen!=engine.Active)try{ChangeModel(chosen);}catch(Exception ex){Error(ex);}finally{RefreshModels();}
        };
        RefreshModels();
    }
    void SyncStyle(){
        rebinding=true;Get<ComboBox>("WritingStyle").SelectedItem=engine.StyleOf(engine.Active);rebinding=false;
    }
    void SetStyle(ModelProfile model,string style,string prompt){
        if(speechJob!=null||fileJob!=null||region!=null||selecting)throw new InvalidOperationException("请先结束语音、文件或区域翻译。");
        if(style=="自定义"&&string.IsNullOrWhiteSpace(prompt))throw new ArgumentException("请先填写自定义翻译要求。");
        if(model.Hunyuan){
            catalog.LocalStyle=style;catalog.LocalPrompt=prompt;
            try{SaveCatalog();}catch{catalog.LocalStyle=engine.LocalStyle;catalog.LocalPrompt=engine.LocalPrompt;throw;}
            engine.LocalPrompt=prompt;engine.LocalStyle=style;Get<ComboBox>("LocalStyle").SelectedItem=style;
        }else{
            var old=model.Style;model.Style=style;try{SaveCatalog();}catch{model.Style=old;throw;}
            if(editing==model)Get<ComboBox>("ApiStyle").SelectedItem=style;
        }
        SyncStyle();
    }
    void SaveCatalog(){if(!isolated)ModelSettings.Store(modelsPath,catalog);}
    void ActivateModel(ModelProfile p){
        Cancel(true);CancelSelection();if(popup!=null)popup.Close();
        engine.Active=p;ResetWebConsent();
        if(Get<ScrollViewer>("Page9").IsVisible)ShowPromptSample();
        if(p.Local)approvals.Clear();
    }
    void ChangeModel(ModelProfile p){
        if(speechJob!=null||fileJob!=null||region!=null||selecting){Status("请先结束语音、文件或区域翻译，再切换模型。",false);return;}
        if(p.Embedded!=null&&p.Embedded.Find(engine.Embedded.Folder)==null){Page(6);Status("请先下载或导入模型。");return;}
        if(!AllowCloud(p,"全局翻译"))return;
        var oldModel=engine.Active;var previous=catalog.Active;catalog.Active=p.Id;
        try{SaveCatalog();}catch{catalog.Active=previous;throw;}
        ActivateModel(p);
        var releasing=ReleasePrevious(oldModel,p);
        RefreshModels();Status("全局模型已切换至 "+p.Label+"，点击翻译可重新翻译当前原文。");
    }
    Button ModelAction(string text,Action fn){
        var button=new Button{Content=text,Style=Btn("Quit").Style,Padding=new Thickness(9,5,9,5)};
        button.Click+=(o,a)=>{try{fn();}catch(Exception ex){Error(ex);}};return button;
    }
    void RefreshModels(){
        SyncStyle();
        rebinding=true;var selector=Get<ComboBox>("GlobalModel");selector.Tag=engine.Active.Local?"\uE7F8":"\uE753";var available=Models.OrderByDescending(x=>x.Local).ToArray();
        engine.PublishWebModels(available);RefreshScenes(available);selector.ItemsSource=available;selector.SelectedItem=engine.Active;selector.ToolTip=engine.Active.Label+" · "+engine.Active.Model;rebinding=false;
        if(fileJob==null)engine.Preferred=Models.FirstOrDefault(m=>m.Id==catalog.Preferred)??catalog.Profiles.FirstOrDefault(m=>!m.Local)??catalog.Profiles.FirstOrDefault();
        if(pdfPaths.Length>0)PaperHint();
        mainVersions.Refresh();
        if(temporary!=null)temporary.Alternatives.Refresh();
        foreach(var card in pinned)card.Alternatives.Refresh();
        Btn("Reconnect").Content=engine.Active==ModelProfile.Builtin?"重新连接":"模型管理";
        UpdateSpeechTray();
        if(Get<Expander>("RuntimePanel").IsExpanded)RefreshRuntimePanel();
        var list=Get<StackPanel>("ModelCards");list.Children.Clear();
        RefreshEmbedded();
        foreach(var p in ExternalModels){
            bool active=p==engine.Active,builtin=p==ModelProfile.Builtin;
            var box=new Border{Style=(Style)w.Resources["Sheet"],Padding=new Thickness(16,12,16,10),Margin=new Thickness(0,0,0,10)};
            if(active)box.SetResourceReference(Border.BorderBrushProperty,"Accent");var body=new StackPanel();box.Child=body;list.Children.Add(box);
            var row=new DockPanel();body.Children.Add(row);
            if(!active){var use=ModelAction("设为全局",()=>ChangeModel(p));DockPanel.SetDock(use,Dock.Right);row.Children.Add(use);}
            else{var badge=new TextBlock{Text="当前全局模型",VerticalAlignment=VerticalAlignment.Center};badge.SetResourceReference(TextBlock.ForegroundProperty,"Accent");DockPanel.SetDock(badge,Dock.Right);row.Children.Add(badge);}
            var glyph=new TextBlock{Text=p.Local?"\uE7F8":"\uE753",FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0),FontSize=17};
            glyph.SetResourceReference(TextBlock.ForegroundProperty,"Accent");
            row.Children.Add(glyph);row.Children.Add(new TextBlock{Text=p.Label,FontSize=16,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
            body.Children.Add(new TextBlock{Text=p.Model+"    ·    "+(builtin?"FastFlowLM  ·  ":"")+p.Endpoint,Style=(Style)w.Resources["Note"]});
            if(!builtin){
                var d=engine.Today(p);
                string cost=p.InputRate+p.OutputRate==0?"未配置单价":"估算 ¥"+d.Cost.ToString("0.0000");
                body.Children.Add(new TextBlock{Style=(Style)w.Resources["Note"],Text="今日  "+d.Requests+" 次请求    输入 "+d.Input+"    输出 "+d.Output+" Token    "+cost+(d.Missing>0?"    "+d.Missing+" 次未返回用量":"")});
            }
            var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};body.Children.Add(buttons);
            if(!builtin||catalog.Profiles.Count>0){
                if(p!=engine.Preferred)buttons.Children.Add(ModelAction("设为精译",()=>{if(ReviewLocked())return;var previous=catalog.Preferred;catalog.Preferred=p.Id;try{SaveCatalog();}catch{catalog.Preferred=previous;throw;}RefreshModels();}));
                else{var tag=new TextBlock{Text="精译模型",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,8,0)};tag.SetResourceReference(TextBlock.ForegroundProperty,"Muted");buttons.Children.Add(tag);}
            }
            if(!builtin){
                buttons.Children.Add(ModelAction("编辑",()=>EditModel(p)));
                buttons.Children.Add(ModelAction("删除",()=>{
                    if(p==engine.Preferred&&ReviewLocked())return;
                    if(active){Status("请先切换全局模型再删除。",false);return;}
                    if(catalog.Scenes.ContainsValue(p.Id)){Notice("请先在「按场景选择模型」中取消对此模型的指定。");return;}
                    if(!ConfirmDialog("删除模型","删除模型和保存的密钥？\n"+p.DisplayName,"删除",destructive:true))return;
                    int index=catalog.Profiles.IndexOf(p);string prior=catalog.Preferred;
                    catalog.Profiles.RemoveAt(index);if(catalog.Preferred==p.Id)catalog.Preferred="";
                    try{SaveCatalog();}catch{catalog.Profiles.Insert(index,p);catalog.Preferred=prior;throw;}
                    engine.Clear();RefreshModels();
                }));
            }
            var test=ModelAction("测试连接",()=>ProbeSaved(p));test.ToolTip=builtin?"检查 FastFlowLM 是否就绪":"发送 Hello 试译，可能产生少量费用";buttons.Children.Add(test);
        }
    }
    static string Truncate(string s,int n){return s.Length<=n?s:s.Substring(0,n-1)+"…";}
    void ModelFeedback(string text){
        var line=Get<TextBlock>("ModelFeedback");line.Text=text;
        line.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
        if(text.Length>0)line.BringIntoView();
    }
    void InvalidateProbe(){
        var job=editorProbe;editorProbe=null;
        if(job!=null)job.Cancel();
        Btn("ProbeModel").IsEnabled=Btn("FetchModels").IsEnabled=true;
        ModelFeedback("");
    }
    void UpdateModelOptions(){
        string url=Get<TextBox>("ApiUrl").Text.Trim(),model=Get<ComboBox>("ModelId").Text.Trim();
        var think=Get<CheckBox>("ThinkApi");bool supported=ModelProfile.HasThinking(url,model);
        think.Visibility=supported?Visibility.Visible:Visibility.Collapsed;
        if(!supported)think.IsChecked=false;
        if(automaticName){
            settingName=true;Get<TextBox>("ModelName").Text=ModelProfile.SuggestedName(url,model);settingName=false;
        }
    }
    void Preset(int index){
        if(index<0)return;
        bool opening=rebinding;rebinding=true;
        if(!opening){InvalidateProbe();Get<PasswordBox>("ApiKey").Clear();Label("KeyLabel","API Key · 本机无鉴权服务可留空");}
        var url=Get<TextBox>("ApiUrl");var id=Get<ComboBox>("ModelId");
        url.Text=new[]{ModelProfile.DeepSeek,"","http://127.0.0.1:11434/v1/",ModelProfile.SiliconFlow,"http://127.0.0.1:1234/v1/"}[index];
        id.ItemsSource=index==0?new[]{"deepseek-flash","deepseek-v4-pro"}:null;id.Text=index==0?"deepseek-flash":"";
        Get<CheckBox>("ThinkApi").IsChecked=false;
        rebinding=opening;if(!opening)UpdateModelOptions();
    }
    void EditModel(ModelProfile p){
        InvalidateProbe();editing=p;rebinding=true;Get<Expander>("AdvancedModel").IsExpanded=false;
        var first=p??new ModelProfile{Name="DeepSeek Flash"};draftId=first.Id;
        int preset=ModelProfile.OfficialDeepSeek(first.Endpoint)?0:first.Managed=="Ollama"?2:first.Managed=="LM Studio"?4:first.Endpoint==ModelProfile.SiliconFlow?3:1;
        Get<ComboBox>("Provider").SelectedIndex=preset;Preset(preset);
        Label("FormTitle",p==null?"添加模型":"编辑模型");ModelFeedback("");
        automaticName=ModelProfile.DefaultName(first.Name,first.Endpoint,first.Model);
        Get<TextBox>("ApiUrl").Text=first.Endpoint;Get<TextBox>("ModelName").Text=first.Name;Get<ComboBox>("ModelId").Text=first.Model;
        Label("KeyLabel",p!=null&&p.Secret.Length>0?"API Key · 留空保留已保存的密钥":"API Key · 本机无鉴权服务可留空");Get<PasswordBox>("ApiKey").Clear();
        Get<CheckBox>("StreamApi").IsChecked=first.Stream;Get<CheckBox>("ThinkApi").IsChecked=first.Thinking;
        Get<TextBox>("ApiTimeout").Text=first.Seconds.ToString();Get<ComboBox>("ApiStyle").SelectedItem=first.Style;Get<TextBox>("ApiPrompt").Text=first.Prompt;
        Get<TextBox>("InputPrice").Text=first.InputRate.ToString();Get<TextBox>("OutputPrice").Text=first.OutputRate.ToString();Get<TextBox>("CostAlert").Text=first.Alert.ToString();
        Get<Expander>("RuntimePanel").Visibility=Get<Expander>("LocalOptions").Visibility=Get<StackPanel>("ModelCards").Visibility=Get<Border>("EmbeddedPanel").Visibility=Btn("ResetWebConsent").Visibility=Btn("AddModel").Visibility=Visibility.Collapsed;
        Get<Expander>("ScenePanel").Visibility=Get<Expander>("TaskPanel").Visibility=Visibility.Collapsed;
        Get<Border>("ModelForm").Visibility=Visibility.Visible;Get<ScrollViewer>("Page6").ScrollToTop();rebinding=false;UpdateModelOptions();
    }
    void CloseEditor(){
        Get<Expander>("ScenePanel").Visibility=Get<Expander>("TaskPanel").Visibility=Visibility.Visible;
        InvalidateProbe();editing=null;Get<PasswordBox>("ApiKey").Clear();Get<Border>("ModelForm").Visibility=Visibility.Collapsed;
        Get<Expander>("RuntimePanel").Visibility=Get<Expander>("LocalOptions").Visibility=Get<StackPanel>("ModelCards").Visibility=Get<Border>("EmbeddedPanel").Visibility=Btn("ResetWebConsent").Visibility=Btn("AddModel").Visibility=Visibility.Visible;
        RefreshModels();
    }
    ModelProfile Draft(bool discovery){
        var p=new ModelProfile{Name=Get<TextBox>("ModelName").Text.Trim(),Endpoint=ModelProfile.BaseUrl(Get<TextBox>("ApiUrl").Text),Model=Get<ComboBox>("ModelId").Text.Trim(),
            Stream=Checked("StreamApi"),Thinking=Checked("ThinkApi"),Style=(string)Get<ComboBox>("ApiStyle").SelectedItem,Prompt=Get<TextBox>("ApiPrompt").Text.Trim()};
        p.Id=draftId;
        int provider=Get<ComboBox>("Provider").SelectedIndex;
        p.Runtime=provider==2?"Ollama":provider==4?"LM Studio":"";
        if(editing!=null&&editing.Endpoint==p.Endpoint&&editing.Model==p.Model&&editing.Managed==p.Managed){
            p.AutoLoad=editing.AutoLoad;p.IdleMinutes=editing.IdleMinutes;p.ReleaseOnSwitch=editing.ReleaseOnSwitch;p.ReleaseOnExit=editing.ReleaseOnExit;
        }
        if(editing!=null&&editing.Endpoint==p.Endpoint)p.Secret=editing.Secret;
        var key=Get<PasswordBox>("ApiKey").Password.Trim();if(key.Length>0)p.SetKey(key);
        if(!int.TryParse(Get<TextBox>("ApiTimeout").Text,out p.Seconds)||!decimal.TryParse(Get<TextBox>("InputPrice").Text,out p.InputRate)||!decimal.TryParse(Get<TextBox>("OutputPrice").Text,out p.OutputRate)||!decimal.TryParse(Get<TextBox>("CostAlert").Text,out p.Alert))throw new ArgumentException("请检查超时和费用数字。");
        if(p.Name.Length==0)p.Name=ModelProfile.SuggestedName(p.Endpoint,p.Model);
        if(!discovery&&p.Style=="自定义"&&p.Prompt.Length==0)throw new ArgumentException("请填写自定义翻译要求。");
        p.Validate(discovery);return p;
    }
    bool ReviewLocked(){
        if(fileJob==null)return false;
        Status("文件任务期间不能更换或修改精译模型。",false);return true;
    }
    void SaveModel(){
        try{
            if(editing!=null&&editing==engine.Preferred&&ReviewLocked())return;
            if(editing!=null&&catalog.Scenes.ContainsValue(editing.Id)&&(speechJob!=null||fileJob!=null||region!=null||selecting))throw new ArgumentException("请先结束语音、文件或区域翻译。");
            var p=Draft(false);bool current=editing==engine.Active;
            if(Models.Any(x=>x!=editing&&x.DisplayName==p.DisplayName))throw new ArgumentException("请使用不同的显示名称。");
            if(current&&(speechJob!=null||fileJob!=null||region!=null||selecting))throw new ArgumentException("请先结束语音、文件或区域翻译。");
            if(current&&!AllowCloud(p,"全局翻译"))return;
            if(editing==null)catalog.Profiles.Add(p);else catalog.Profiles[catalog.Profiles.IndexOf(editing)]=p;
            try{SaveCatalog();}catch{if(editing==null)catalog.Profiles.Remove(p);else catalog.Profiles[catalog.Profiles.IndexOf(p)]=editing;throw;}
            if(current)ActivateModel(p);
            engine.Clear();CloseEditor();Status("已保存 "+p.DisplayName+(current?"":"，点击「设为全局」可切换"));
        }catch(Exception ex){ModelFeedback(ex.Message);}
    }
    readonly HashSet<ModelProfile> testingProfiles=new HashSet<ModelProfile>();
    async void ProbeSaved(ModelProfile p){
        if(!testingProfiles.Add(p))return;
        var clock=Stopwatch.StartNew();Status("正在测试 "+p.DisplayName+"…",false);
        try{await engine.TestModel(p);if(Models.Contains(p))Status(p.DisplayName+" · 测试成功  "+clock.ElapsedMilliseconds+" ms");}
        catch(Exception ex){if(Models.Contains(p))Error(ex);}finally{testingProfiles.Remove(p);if(!quitting)RefreshModels();}
    }
    void ApplyModelList(string[] ids,string current){
        var box=Get<ComboBox>("ModelId");
        rebinding=true;box.ItemsSource=ids;box.Text=current;rebinding=false;
        UpdateModelOptions();
        string hint=current.Length==0?"，请从下拉列表选择":ids.Contains(current)?"":"，已保留手填的模型 ID";
        ModelFeedback("已获取 "+ids.Length+" 个模型"+hint);
    }
    async void ProbeEditor(bool discover){
        InvalidateProbe();var job=editorProbe=new CancellationTokenSource();
        Btn("ProbeModel").IsEnabled=Btn("FetchModels").IsEnabled=false;
        try{
            var p=Draft(discover);ModelFeedback(discover?"正在获取模型列表…":"正在试译 Hello…");var watch=Stopwatch.StartNew();
            if(discover){var ids=await engine.Discover(p,job.Token);if(editorProbe==job)ApplyModelList(ids,p.Model);}
            else{await engine.TestModel(p,job.Token);if(editorProbe==job)ModelFeedback(p.Model+" · 连接成功 · "+watch.ElapsedMilliseconds+" ms");}
        }catch(Exception ex){if(editorProbe==job)ModelFeedback(ex.Message);}
        finally{
            if(editorProbe==job){editorProbe=null;Btn("ProbeModel").IsEnabled=Btn("FetchModels").IsEnabled=true;}
            job.Dispose();
        }
    }
}
}
