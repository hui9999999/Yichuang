using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Yichuang {
public partial class Desktop {
    Versions mainVersions;
    sealed class Versions {
        readonly Desktop app;
        readonly TextBox body,other;
        readonly StackPanel root;
        readonly Button toggle,compare,polish,first;
        readonly ComboBox styles;
        readonly TextBlock caption;
        readonly Action<bool> busy;
        string raw,lang,initial,refined,polished,initialName,refinedName,style;
        int current,last=1;
        bool expanded,rendering;
        ModelProfile confirming;
        CancellationTokenSource running;
        public string HistoryId,SceneName;
        public bool Comparing {get{return other.Visibility==Visibility.Visible;}}
        public Action ComparisonChanged;
        public bool Pending {get{return running!=null;}}
#if TESTING
        public ComboBox StylePicker {get{return styles;}}
#endif
        public bool MenuOpen {get{return styles.IsDropDownOpen;}}
        public Versions(Desktop owner,TextBox output,StackPanel panel,Action<bool> pending){
            app=owner;body=output;root=panel;busy=pending;
            root.Margin=new Thickness(12,2,15,8);
            var row=new DockPanel{LastChildFill=true};root.Children.Add(row);
            toggle=app.ModelAction("精译",()=>Choose(1));
            compare=app.ModelAction("对照",()=>{if(confirming==null)expanded=!expanded;Render();});
            polish=app.ModelAction("本地润色",()=>Choose(2));
            foreach(var b in new[]{compare,toggle,polish}){b.MinHeight=30;b.FontSize=13;b.Padding=new Thickness(7,4,7,4);b.Margin=new Thickness(1,0,1,0);DockPanel.SetDock(b,Dock.Right);row.Children.Add(b);}
            styles=new ComboBox{ItemsSource=Engine.Styles,Width=94,FontSize=13,MinHeight=30,Padding=new Thickness(4,3,3,3),ToolTip="仅为此条原文更换风格，使用当前全局模型重译"};
            app.PrepareMenu(styles);styles.Visibility=panel.Name=="MainVersions"?Visibility.Collapsed:Visibility.Visible;
            DockPanel.SetDock(styles,Dock.Left);row.Children.Add(styles);
            styles.SelectionChanged+=(o,e)=>{if(!rendering&&initial!=null&&styles.SelectedItem!=null&&(string)styles.SelectedItem!=style)Choose(3);};
            caption=new TextBlock{FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,2,0)};caption.SetResourceReference(TextBlock.ForegroundProperty,"Muted");first=app.ModelAction("初译",()=>{if(!Pending){current=0;Render();}});
            first.MinHeight=30;first.FontSize=13;first.Padding=new Thickness(8,4,8,4);
            DockPanel.SetDock(first,Dock.Right);row.Children.Add(first);row.Children.Add(caption);
            other=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Background=Brushes.Transparent,MaxHeight=96,Padding=new Thickness(5),FontSize=14,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,BorderThickness=new Thickness(0,1,0,0)};
            other.SetResourceReference(Control.ForegroundProperty,"Ink");other.SetResourceReference(Control.BorderBrushProperty,"Edge");
            root.Children.Add(other);other.IsVisibleChanged+=(s,e)=>{if(ComparisonChanged!=null)ComparisonChanged();};Reset();
        }
        public void SetHeight(double height){other.MaxHeight=height;}
        string Text(int i){return i==1?refined:i==2?polished:initial;}
        string Name(int i){return i==1?"精译 · "+refinedName:i==2?"润色 · 本地 HY-MT3":"初译 · "+initialName;}
        public void Reset(){
            if(running!=null){var previous=running;running=null;previous.Cancel();busy(false);body.Text=Text(current);}
            HistoryId=null;popupModel=confirming=null;root.Visibility=Visibility.Collapsed;other.Clear();initial=refined=polished=raw=null;current=0;last=1;expanded=false;
        }
        public void Bind(string text,string language,string value,string model,string selected=null){
            Reset();raw=text;lang=language;initial=value;initialName=model;style=selected??app.engine.StyleOf(app.engine.Active);root.Visibility=Visibility.Visible;Render();
        }
        public void CopyFrom(Versions v){
            if(v.initial==null||v.Pending)return;
            Bind(v.raw,v.lang,v.initial,v.initialName,v.style);HistoryId=v.HistoryId;refined=v.refined;polished=v.polished;refinedName=v.refinedName;current=v.current;last=v.last;expanded=v.expanded;Render();
        }
        public void Restore(HistoryEntry h,HistoryVersion selected){
            var firstVersion=h.Versions.Find(x=>x.Kind=="初译"&&x.Style==selected.Style)??h.Versions.Find(x=>x.Kind=="初译");
            Bind(h.Raw,h.Language,firstVersion.Value,firstVersion.Model,selected.Style);HistoryId=h.Id;
            var fine=h.Versions.Find(x=>x.Kind=="精译"&&x.Style==selected.Style);
            var smooth=h.Versions.Find(x=>x.Kind=="润色"&&x.Style==selected.Style);
            if(fine!=null){refined=fine.Value;refinedName=fine.Model;}
            if(smooth!=null)polished=smooth.Value;
            current=selected.Kind=="润色"?2:selected.Kind=="精译"?1:0;
            if(current==0){initial=selected.Value;initialName=selected.Model;}
            if(current==1){refined=selected.Value;refinedName=selected.Model;}
            last=current!=0?current:fine!=null?1:2;Render();
        }
        public void Refresh(){if(initial!=null&&!Pending)Render();}
        void Render(){
            popupModel=confirming=null;var model=app.engine.Preferred;
            rendering=true;styles.SelectedItem=style;rendering=false;
            toggle.IsEnabled=polish.IsEnabled=styles.IsEnabled=true;
            string title=Name(current);caption.Text="";caption.ToolTip=title+" · "+style;
            first.ToolTip=Name(0)+" · "+style;first.IsEnabled=true;
            first.Visibility=root.Name=="MainVersions"||refined!=null||polished!=null?Visibility.Visible:Visibility.Collapsed;
            var options=new[]{first,toggle,polish};
            for(int i=0;i<options.Length;i++){
                var b=options[i];if(current==i)b.SetResourceReference(Control.BackgroundProperty,"Selected");else b.SetResourceReference(Control.BackgroundProperty,"MainSurface");
                b.SetResourceReference(Control.ForegroundProperty,current==i?"Accent":"Muted");b.FontWeight=current==i?FontWeights.SemiBold:FontWeights.Normal;
            }
            toggle.Content=refined!=null?"精译":model==null?"配置精译":model.Local?"本地精译":"云端精译";
            toggle.ToolTip=refined!=null?Name(1):model==null?"前往模型管理添加精译模型":"本次原文将交给 "+model.Label+" · "+(model.Embedded!=null?"离线运行":new Uri(model.Endpoint).Authority);
            polish.Content=polished==null?"本地润色":"润色";
            polish.ToolTip=polished==null?"用本机 HY-MT3 对照原文和初译润色":Name(2);
            compare.Visibility=refined!=null||polished!=null?Visibility.Visible:Visibility.Collapsed;compare.Content=expanded?"收起":"对照";
            other.Visibility=expanded?Visibility.Visible:Visibility.Collapsed;
            if(body.Text!=Text(current)){body.Text=Text(current);app.Reveal(body,false);}
            if(expanded){int alternative=current==0?last:0;other.Text=(alternative==0?"初译  ":alternative==1?"精译  ":"润色  ")+Text(alternative);other.ToolTip=Name(alternative);other.ScrollToHome();app.Reveal(other,false);}
        }
        public void Rerun(ModelProfile selected){
            if(Pending||initial==null)return;
            if(!selected.Local){
                confirming=selected;popupModel=selected;toggle.Content="确认发送";compare.Content="取消";compare.Visibility=Visibility.Visible;
                other.Text="仅将本条原文及匹配术语发送至 "+new Uri(selected.Endpoint).Authority+"（"+selected.DisplayName+"），可能产生费用。";
                other.Visibility=Visibility.Visible;other.ScrollToHome();return;
            }
            Choose(4,selected);
        }
        ModelProfile popupModel;
        async void Choose(int action,ModelProfile once=null){
            if(action==1&&popupModel!=null){once=popupModel;action=4;}
            if(once!=null&&!System.Linq.Enumerable.Contains(app.Models,once)){Render();return;}
            if(running!=null){running.Cancel();return;}
            if(action<3&&Text(action)!=null){last=action;current=action;Render();return;}
            bool restyle=action==3||action==4,local=action==2;
            var direct=SceneName==null?app.engine.Active:app.Scene(SceneName);
            if(once==null&&restyle&&SceneName!=null&&!app.AllowCloud(direct,SceneName)){Render();return;}
            var model=once??(local?app.engine.PolishModel:restyle?direct:app.engine.Preferred);
            if(model==null){app.Show();app.Page(6);if(app.Get<Border>("ModelForm").Visibility!=Visibility.Visible)app.EditModel(null);return;}
            string next=once!=null?app.engine.StyleOf(once):restyle?(string)styles.SelectedItem:style;
            if(!restyle&&!local&&next=="自定义"&&string.IsNullOrWhiteSpace(app.engine.CustomOf(model)))next=app.engine.StyleOf(model);
            if(!model.Local&&!restyle&&!app.approvals.Contains(model.Identity+"|桌面精译")){
                if(confirming!=model){
                    confirming=model;toggle.Content="确认发送";compare.Content="取消";compare.Visibility=Visibility.Visible;
                    other.Text="将原文和匹配术语发送至 "+new Uri(model.Endpoint).Authority+"（"+model.DisplayName+"），可能产生费用。本次运行仅首次询问。";
                    other.Visibility=Visibility.Visible;other.ScrollToHome();return;
                }
                app.approvals.Add(model.Identity+"|桌面精译");
            }
            Render();var job=running=new CancellationTokenSource();busy(true);
            string operation=restyle?"重译":local?"润色":"精译";
            first.IsEnabled=styles.IsEnabled=polish.IsEnabled=false;compare.Visibility=other.Visibility=Visibility.Collapsed;
            toggle.Content="取消"+operation;caption.Text=operation+"中";caption.ToolTip=model.DisplayName;string error=null;
            try{
                Action<string> update=t=>app.w.Dispatcher.BeginInvoke(new Action(()=>{if(running==job)body.Text=t;}));
                string result=once!=null?await app.engine.TranslateOnce(once,raw,lang,job.Token,update):local?await app.engine.Polish(raw,initial,lang,next,job.Token,update):await app.engine.Translate(raw,lang,0,job.Token,update,null,model,!restyle,next,scoped:restyle);
                if(running==job&&!job.IsCancellationRequested){
                    if(restyle){initial=result;initialName=model.Label;style=next;polished=refined=null;expanded=false;current=0;}
                    else{if(local)polished=result;else{refined=result;refinedName=model.Label;}current=last=action;}
                    app.AddVersion(HistoryId,raw,result,model.Label,next,restyle?"初译":local?"润色":"精译");
                }
            }catch(OperationCanceledException){}catch(Exception ex){error=ex.Message;}
            finally{
                if(running==job){running=null;busy(false);Render();if(error!=null){caption.Text=operation+"失败 · "+error;caption.ToolTip=error;other.Text=operation+"失败 · "+error;other.Visibility=Visibility.Visible;}}
                job.Dispose();
            }
        }
    }
}
}
