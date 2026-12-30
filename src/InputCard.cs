using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
namespace Yichuang {
public partial class Desktop {
    sealed class InputCard {
        readonly Desktop app;
        readonly InputSnapshot original;
        InputSnapshot applied;
        readonly ComboBox lang=Choice(),style=Choice();
        readonly TextBlock note=Hint(),notice=Hint(),info=Hint(),diagnostic=Hint(),recognized=Hint();
        readonly DockPanel reviewLine=new DockPanel(),footer=new DockPanel();
        readonly StackPanel clipboardChoice=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        readonly Button keepClipboard,allowOverwrite;
        uint? pendingClipboard;
        readonly TextBlock retryTitle;
        readonly Button inspect,revise;
        ModelProfile reviewedCloud;
        readonly StackPanel details=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(1,7,1,0)};
        internal readonly TextBox Draft=Editor("可编辑译文");
        readonly TextBox sourceBox=Editor("粘贴或输入原文");
        internal readonly Window Host;
        readonly Button retry,read,copy,apply,more,paste,scan;
        CancellationTokenSource work;
        string direction;
        bool closed,writing,unsafeWrite,moved,entering,recovering;
        bool CopyOnly {get{return applied==null&&(original.ReviewOnly&&!original.CanVerifyDraft||original.Session!=null&&unsafeWrite);}}
        static ComboBox Choice(){return new ComboBox{Width=92,Height=29,MinHeight=29,FontSize=13,Padding=new Thickness(7,2,3,2)};}
        static TextBlock Hint(){
            var label=new TextBlock{FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3,1,2,5)};
            label.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            var rule=new Trigger{Property=TextBlock.TextProperty,Value=""};rule.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Collapsed));
            var hintStyle=new Style(typeof(TextBlock));hintStyle.Triggers.Add(rule);label.Style=hintStyle;return label;
        }
        static TextBox Editor(string name){
            var box=new TextBox{TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,FontSize=16,AcceptsReturn=true,Padding=new Thickness(3,3,3,4),MinHeight=31,MaxHeight=198,BorderBrush=Brushes.Transparent};
            System.Windows.Automation.AutomationProperties.SetName(box,name);return box;
        }
        Button Icon(string glyph,string hint){var b=app.CardIcon(glyph,hint);b.Width=28;b.MinHeight=b.Height=28;return b;}
        Button ActionButton(string title,bool primary=false){return new Button{Content=title,Style=(Style)app.w.Resources[primary?"Blue":"Flat"],MinHeight=29,FontSize=13,Padding=new Thickness(10,4,10,4),VerticalAlignment=VerticalAlignment.Center};}
        internal InputCard(Desktop desktop,InputSnapshot source){
            app=desktop;original=source;entering=source.Field.Manual;recovering=entering&&source.RetryDraft;
            Host=app.InputWindow(300,90);Host.Tag=source.Field.Origin;Host.SizeToContent=SizeToContent.Height;
            Host.SizeChanged+=(o,e)=>{if(!closed&&!moved&&app.popup==Host)app.PositionInput(Host,source.Field,false);};
            var panel=new StackPanel{Margin=new Thickness(10,8,10,9)};Host.Content=app.InputFrame(panel,14);
            var header=new DockPanel{Margin=new Thickness(0,0,0,5)};panel.Children.Add(header);
            var close=Icon("\uE711","关闭");close.VerticalAlignment=VerticalAlignment.Top;close.Click+=(o,e)=>Host.Close();DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
            var editors=new StackPanel();header.Children.Add(editors);
            retryTitle=new TextBlock{Text="微信输入翻译",FontSize=14,FontWeight=FontWeights.SemiBold,Margin=new Thickness(3,4,0,0),Visibility=recovering?Visibility.Visible:Visibility.Collapsed};
            retryTitle.SetResourceReference(TextBlock.ForegroundProperty,"Accent");editors.Children.Add(retryTitle);
            revise=Icon("\uE70F","修改原文");DockPanel.SetDock(revise,Dock.Right);reviewLine.Children.Add(revise);
            revise.Click+=async(o,e)=>await ManualAction();
            bool longReview=source.ReviewOnly&&(source.Text.Length>32||source.Text.Contains("\n"));
            var originalView=new ScrollViewer{Content=recognized,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
            if(longReview){
                Host.Width=408;
                var expand=Icon("\uE70D","展开原文");DockPanel.SetDock(expand,Dock.Right);reviewLine.Children.Add(expand);
                recognized.LineHeight=19;recognized.MaxHeight=38;
                expand.Click+=(o,e)=>{
                    bool open=recognized.MaxHeight==38;
                    originalView.VerticalScrollBarVisibility=open?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
                    originalView.MaxHeight=152;originalView.ScrollToHome();
                    recognized.MaxHeight=open?double.PositiveInfinity:38;expand.Content=open?"\uE70E":"\uE70D";
                    expand.ToolTip=open?"收起原文":"展开原文";
                };
            }
            recognized.FontSize=13;recognized.TextWrapping=longReview?TextWrapping.Wrap:TextWrapping.NoWrap;recognized.TextTrimming=TextTrimming.CharacterEllipsis;
            recognized.VerticalAlignment=VerticalAlignment.Center;recognized.Margin=new Thickness(4,0,2,0);
            reviewLine.Children.Add(originalView);editors.Children.Add(reviewLine);editors.Children.Add(sourceBox);editors.Children.Add(Draft);
            sourceBox.MinHeight=52;sourceBox.SetResourceReference(Control.BorderBrushProperty,"InputEdge");Draft.IsReadOnly=true;
            panel.Children.Add(notice);panel.Children.Add(note);
            panel.Children.Add(clipboardChoice);
            keepClipboard=ActionButton("取消");allowOverwrite=ActionButton("覆盖并替换",true);
            // Keep Cancel under the previous action, not the destructive choice.
            clipboardChoice.Children.Add(allowOverwrite);clipboardChoice.Children.Add(keepClipboard);
            keepClipboard.Click+=(o,e)=>CancelOverwrite();
            allowOverwrite.Click+=async(o,e)=>{
                if(!pendingClipboard.HasValue||writing||closed)return;
                var once=pendingClipboard;pendingClipboard=null;note.Text="";Buttons();
                await Replace(false,once);
            };
            panel.Children.Add(footer);apply=ActionButton("替换",true);DockPanel.SetDock(apply,Dock.Right);footer.Children.Add(apply);
            var tools=new StackPanel{Orientation=Orientation.Horizontal};footer.Children.Add(tools);tools.Children.Add(lang);
            lang.ToolTip="记住此应用的目标语言";style.ToolTip="本次表达风格";
            lang.SetResourceReference(Control.BackgroundProperty,"Selected");lang.SetResourceReference(Control.ForegroundProperty,"Accent");lang.BorderThickness=new Thickness(0);
            app.SetInputList(lang,Engine.Languages,app.InputLanguage(source.Field.App));app.SetInputList(style,Engine.InputStyles,(string)app.Get<ComboBox>("InputStyle").SelectedItem);
            retry=Icon("\uE72C","重译");read=Icon("\uE767","朗读译文");read.Name="InputListen";read.DataContext=note;copy=Icon("\uE8C8","复制译文");more=Icon("\uE712","更多选项");
            paste=ActionButton("粘贴");paste.ToolTip="仅将剪贴板文字粘贴到原文框，确认后再翻译";
            paste.Click+=(o,e)=>{
                if(!entering||closed)return;
                if(recovering){ShowManual();sourceBox.Focus();return;}
                try{
                    var text=Clipboard.GetText();
                    if(string.IsNullOrWhiteSpace(text)){note.Text="剪贴板中没有文字。";return;}
                    if(text.Length+sourceBox.Text.Length-sourceBox.SelectionLength>16000){note.Text="文字过长，请分段粘贴。";return;}
                    int end=sourceBox.SelectionStart+text.Length;sourceBox.SelectedText=text;sourceBox.CaretIndex=Math.Min(sourceBox.Text.Length,end);sourceBox.Focus();note.Text="";
                }catch{note.Text="无法粘贴，请在原文框按 Ctrl + V。";}
            };
            scan=Icon("\uE722","框选识别原文 · 仅本地 OCR，不自动回填");
            scan.Click+=async(o,e)=>{if(recovering)ShowManual();await ScanInput();};
            tools.Children.Add(paste);tools.Children.Add(scan);
            tools.Children.Add(retry);tools.Children.Add(read);tools.Children.Add(copy);tools.Children.Add(more);
            panel.Children.Add(details);var extra=new DockPanel{Margin=new Thickness(0,0,0,4)};details.Children.Add(extra);
            var mute=ActionButton("停用此应用");DockPanel.SetDock(mute,Dock.Right);extra.Children.Add(mute);style.HorizontalAlignment=HorizontalAlignment.Left;extra.Children.Add(style);details.Children.Add(info);
            if(source.Session!=null&&!source.ReviewOnly){
                var draftPreview=Editor("取到的微信草稿");draftPreview.IsReadOnly=true;draftPreview.Text=source.Text;draftPreview.MaxHeight=86;
                draftPreview.FontSize=13;details.Children.Add(draftPreview);
            }
            inspect=ActionButton("兼容性详情  ›");inspect.HorizontalAlignment=HorizontalAlignment.Left;inspect.Padding=new Thickness(4,1,5,1);
            diagnostic.Visibility=Visibility.Collapsed;diagnostic.Text=source.Diagnostic??"";
            inspect.Visibility=diagnostic.Text==""?Visibility.Collapsed:Visibility.Visible;
            inspect.Click+=(o,e)=>ShowDiagnostic(diagnostic.Visibility!=Visibility.Visible);
            details.Children.Add(inspect);details.Children.Add(diagnostic);
            mute.Click+=(o,e)=>{if(app.DisableInput(source.Field.App))Host.Close();};
            more.Click+=(o,e)=>{if(details.IsVisible)ShowDiagnostic(false);details.Visibility=details.IsVisible?Visibility.Collapsed:Visibility.Visible;};
            Host.MouseLeftButtonDown+=(o,e)=>{if(e.LeftButton==MouseButtonState.Pressed&&!e.Handled&&!Draft.IsMouseOver&&!sourceBox.IsMouseOver&&!lang.IsMouseOver&&!style.IsMouseOver){moved=true;Host.DragMove();}};
            copy.Click+=(o,e)=>CopyResult();
            read.Click+=async(o,e)=>{
                if(app.readButton==read){app.StopReading();return;}
                read.Content="\uE71A";read.ToolTip="停止朗读";
                try{await app.PlaySequence(read,app.Plan(Draft.Text,direction,false).ToArray());}catch(Exception ex){note.Text=ex.Message;}finally{read.Content="\uE767";read.ToolTip="朗读译文";}
            };
            Draft.TextChanged+=(o,e)=>{if(app.readButton==read)app.StopReading();if(!longReview)Host.Width=Math.Min(360,Math.Max(300,64+Draft.Text.Take(48).Sum(c=>c>255?16:8)));Buttons();};
            sourceBox.TextChanged+=(o,e)=>Buttons();
            apply.Click+=async(o,e)=>{
                if(recovering)await RetryRecognition();
                else if(entering)await ManualAction();
                else if(CopyOnly)CopyResult();
                else if(source.Field.Manual&&!source.ReviewOnly)await ManualAction();
                else await Replace(false);
            };
            retry.Click+=async(o,e)=>await Translate(true,false);
            lang.SelectionChanged+=async(o,e)=>{
                if(lang.SelectedIndex<0||closed)return;
                var next=new System.Collections.Generic.Dictionary<string,string>(app.inputApps);next[source.Field.App]=(string)lang.SelectedItem;
                if(app.SavePreference(p=>p.InputApps=next)){app.inputApps=next;app.InputCounts();}
                if(!entering)await Translate(false,false);
            };
            style.SelectionChanged+=async(o,e)=>{if(!entering)await Translate(false,false);};
            Host.PreviewKeyDown+=async(o,e)=>{
                if(lang.IsDropDownOpen||style.IsDropDownOpen)return;
                if(e.Key==Key.Escape){e.Handled=true;if(pendingClipboard.HasValue)CancelOverwrite();else if(details.IsVisible){ShowDiagnostic(false);details.Visibility=Visibility.Collapsed;}else Host.Close();}
                if(entering&&!recovering&&e.Key==Key.Return&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;await ManualAction();}
            };
            Host.Closed+=(o,e)=>{
                closed=true;if(work!=null)work.Cancel();if(app.readButton==read)app.StopReading();
                if(app.popup==Host){app.popup=null;if(!app.Checked("InputAuto"))app.inputTimer.Stop();}
            };
            if(entering&&source.ReviewOnly)sourceBox.Text=source.Text;
            Describe(app.Scene(InputScene));Buttons();note.Text=source.Hint??"";
        }
        void ShowDiagnostic(bool visible){
            diagnostic.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
            inspect.Content=visible?"收起详情  ˄":"兼容性详情  ›";
        }
        void WriteIssue(string reason){
            diagnostic.Text=(original.Diagnostic??"")+"\n"+reason;inspect.Visibility=Visibility.Visible;
        }
        void CopyResult(){
            if(closed||entering||writing||Draft.IsReadOnly||string.IsNullOrWhiteSpace(Draft.Text))return;
            try{Clipboard.SetText(Draft.Text);note.Text="译文已复制。";}catch{Draft.Focus();Draft.SelectAll();note.Text="请按 Ctrl+C 复制。";}
        }
        void Describe(ModelProfile model){
            var scope=original.ReviewOnly||recovering?"本地识别":original.Session!=null?"微信草稿":original.Field.Manual?"手动输入":original.Start!=original.End?"选区":"全文";
            info.Text=(original.Enhanced?"增强兼容 · ":"")+scope+(direction==null?"":" → "+direction)+"  ·  "+model.DisplayName;
            string hint=original.ReviewOnly&&entering?(model.Local?"修改原文后，点「翻译」。":"请核对原文，点「翻译」后发送文字到云端。"):
                entering?(original.Hint==null?"粘贴、输入或框选原文，Ctrl + Enter 翻译。":""):
                applied!=null&&original.Session!=null?"":
                CopyOnly?(unsafeWrite?"":original.Hint??"仅复制译文，不改动草稿。"):
                original.Session!=null?"核对原文后替换，不发送。":
                !original.Writable?(original.Hint==null?"可复制译文，原文保持不变。":""):
                original.ConfirmOnly&&(original.Field.Document||original.Field.App=="notepad")?(original.Start==original.End?"将替换整篇短文，可撤销。":"仅替换选中的文字，可撤销。"):
                original.ConfirmOnly?"内嵌编辑器 · 替换后请核对草稿。":"";
            notice.Text=(model.Local?"":"云端 · "+model.DisplayName+(hint==""?"":"  ·  "))+hint;
        }
        void ShowManual(){
            recovering=false;retryTitle.Visibility=Visibility.Collapsed;original.Hint=null;note.Text="";Describe(app.Scene(InputScene));Buttons();
        }
        async Task RetryRecognition(){
            if(closed||!recovering||app.popup!=Host||app.inputOpening||app.isolated||writing)return;
            var field=original.Field;var origin=field.Origin;
            writing=true;Buttons();
            try{
                if(GetForegroundWindow()==new WindowInteropHelper(Host).Handle){SetForegroundWindow(origin);await Task.Delay(110);}
                if(closed)return;
                if(field.Painted==null||!field.Painted.Same(PaintedTarget.Find(field))){note.Text="请回到微信输入框，再点「译」。";return;}
                // Re-probe the original field, with a new session and no old image.
                await app.OpenDesktopInput(origin,field);
            }catch(Exception){if(!closed)note.Text="请回到微信输入框，再点「译」。";}
            finally{writing=false;if(!closed)Buttons();}
        }
        async Task ScanInput(){
            if(!entering||closed||app.selecting||work!=null||app.popup!=Host||app.isolated)return;
            var origin=original.Field.Origin;byte[] bytes=null;
            var job=work=new CancellationTokenSource();app.selecting=true;
            try{
                try{
                    Host.Hide();SetForegroundWindow(origin);await Task.Delay(110);
                    WindowBounds r;
                    if(closed||app.quitting||GetForegroundWindow()!=origin||Pid(origin)!=original.Field.Process||!GetWindowRect(origin,out r)||NativePassword(origin))return;
                    var screen=System.Drawing.Rectangle.Intersect(System.Windows.Forms.SystemInformation.VirtualScreen,System.Drawing.Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom));
                    if(screen.Width<120||screen.Height<80)throw new IOException("请先展开原应用窗口。");
                    var frozen=FreezeScreen(screen);System.Drawing.Rectangle area;
                    var action=app.PickRegion(false,frozen,screen,out area,true);
                    if(action==CaptureAction.Extract&&screen.Contains(area))bytes=CropShot(frozen,screen,area);
                }finally{
                    app.selecting=false;
                    if(!closed&&!app.quitting&&app.popup==Host){
                        var front=GetForegroundWindow();
                        if(front!=IntPtr.Zero&&front!=origin&&Pid(front)!=ownPid)Host.Close();
                        else{Host.Show();Host.Activate();sourceBox.Focus();}
                    }
                }
                if(bytes==null||closed||app.quitting)return;
                note.Text="正在本地识别…";sourceBox.IsReadOnly=true;paste.IsEnabled=scan.IsEnabled=false;Buttons();
                var result=await LocalOcr.Read(bytes,Vision.Language,false,true,job.Token);
                if(closed||job.IsCancellationRequested)return;
                string text=Vision.JoinLines(result.Text);
                if(string.IsNullOrWhiteSpace(text))throw new IOException("没有识别到文字，请重新框选。");
                if(sourceBox.Text.Length-sourceBox.SelectionLength+text.Length>16000)throw new IOException("原文过长，请缩小框选范围。");
                sourceBox.SelectedText=text;note.Text="请核对识别结果后再翻译。";
            }catch(Exception ex){if(!closed)note.Text=ex.Message;}
            finally{work=null;job.Dispose();if(!closed){sourceBox.IsReadOnly=false;paste.IsEnabled=scan.IsEnabled=true;Buttons();}}
        }
        async Task ManualAction(){
            if(closed||work!=null||writing||applied!=null||!original.Field.Manual)return;
            if(entering){
                if(string.IsNullOrWhiteSpace(sourceBox.Text)||sourceBox.Text.Length>16000){note.Text="请输入 1 至 16000 个字符。";return;}
                var model=app.Scene(InputScene);
                if(original.ReviewOnly&&!model.Local&&reviewedCloud!=model){
                    Describe(model);reviewedCloud=model;note.Text="模型已切换，请再次确认。";return;
                }
                original.Text=original.ReviewOnly?RichTextLines(sourceBox.Text):sourceBox.Text;entering=false;await Translate(false,false,true);
            }else{EditSource(app.Scene(InputScene));sourceBox.Focus();}
        }
        void EditSource(ModelProfile model){
            entering=true;direction=null;Draft.Clear();note.Text="";
            reviewedCloud=model.Local?null:model;Describe(model);Buttons();
        }
        void CancelOverwrite(){
            pendingClipboard=null;note.Text="已取消，剪贴板和草稿均未改动。";
            Describe(app.Scene(InputScene));Buttons();
        }
        void Buttons(){
            bool choosing=pendingClipboard.HasValue;
            clipboardChoice.Visibility=choosing?Visibility.Visible:Visibility.Collapsed;
            footer.Visibility=choosing?Visibility.Collapsed:Visibility.Visible;
            if(choosing){
                details.Visibility=Visibility.Collapsed;notice.Text="";
                allowOverwrite.Content=applied==null?"覆盖并替换":"覆盖并撤销";
            }
            bool ready=!entering&&!Draft.IsReadOnly&&!string.IsNullOrWhiteSpace(Draft.Text)&&!writing;
            scan.Visibility=paste.Visibility=entering?Visibility.Visible:Visibility.Collapsed;
            sourceBox.Visibility=entering&&!recovering?Visibility.Visible:Visibility.Collapsed;
            lang.Visibility=recovering?Visibility.Collapsed:Visibility.Visible;
            paste.Content=recovering?"手动输入":"粘贴";
            paste.ToolTip=recovering?"改用手动输入":"仅将剪贴板文字粘贴到原文框，确认后再翻译";
            if(entering)paste.IsEnabled=scan.IsEnabled=!writing&&work==null;
            Draft.Visibility=retry.Visibility=copy.Visibility=read.Visibility=entering?Visibility.Collapsed:Visibility.Visible;
            copy.IsEnabled=read.IsEnabled=ready;
            if(CopyOnly)copy.Visibility=Visibility.Collapsed;
            reviewLine.Visibility=original.ReviewOnly&&!entering?Visibility.Visible:Visibility.Collapsed;
            revise.IsEnabled=!choosing&&work==null&&!writing&&applied==null;
            if(original.ReviewOnly&&!entering)recognized.Text=original.Text;
            apply.Visibility=original.Writable||original.Field.Manual?Visibility.Visible:Visibility.Collapsed;
            bool manual=original.Field.Manual&&!original.ReviewOnly;
            apply.Content=recovering?"重新识别":entering?"翻译":applied!=null?"撤销":CopyOnly?"复制":manual?"改原文":"替换";
            apply.IsEnabled=!writing&&work==null&&(entering?recovering||!string.IsNullOrWhiteSpace(sourceBox.Text):
                applied!=null?!unsafeWrite:CopyOnly?ready:manual||!unsafeWrite&&ready);
            lang.IsEnabled=style.IsEnabled=!writing&&applied==null;
            retry.IsEnabled=lang.IsEnabled&&work==null;
        }
#if TESTING
        internal void CheckDraftRetry(){
            Host.UpdateLayout();
            if(!recovering||sourceBox.IsVisible||!apply.IsEnabled||(string)apply.Content!="重新识别"||!scan.IsVisible||!paste.IsVisible||work!=null)throw new Exception("draft retry actions");
            SaveSelectionPreview((FrameworkElement)Host.Content,"input-review-retry.png");
            paste.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Host.UpdateLayout();
            if(!ManualReady()||(string)apply.Content!="翻译")throw new Exception("manual fallback");
        }
        internal async Task CheckDraftActions(){
            entering=false;Draft.Text="Hello";Draft.IsReadOnly=false;Describe(app.Scene(InputScene));Buttons();
            Host.UpdateLayout();await Task.Delay(60);
            if(!copy.IsVisible||!apply.IsEnabled||(string)apply.Content!="替换"||!revise.IsEnabled||!recognized.IsVisible)throw new Exception("review verification button");
            SaveSelectionPreview((FrameworkElement)Host.Content,"input-review-verify.png");
            Draft.Text=original.Value;await Replace(false);
            if(applied!=null||work!=null||!note.Text.Contains("无需替换"))throw new Exception("identical draft");
            Draft.Text="Hello";applied=DraftSnapshot(original.Field,original.Session,"Hello");Draft.IsReadOnly=true;
            note.Text="已替换，未发送。";Describe(app.Scene(InputScene));Buttons();Host.UpdateLayout();
            SaveSelectionPreview((FrameworkElement)Host.Content,"input-replaced.png");
            if(!apply.IsEnabled||(string)apply.Content!="撤销"||revise.IsEnabled)throw new Exception("review undo action");
            var unsupported=UnsafeClipboard("模拟格式");unsupported.UnsupportedSequence=123;
            VerificationFailed(unsupported);Buttons();
            if((string)allowOverwrite.Content!="覆盖并撤销")throw new Exception("undo confirmation");
            CancelOverwrite();applied=null;Draft.IsReadOnly=false;
            VerificationFailed(unsupported);Describe(app.Scene(InputScene));Buttons();Host.UpdateLayout();await Task.Delay(60);
            if(!clipboardChoice.IsVisible||apply.IsVisible||!allowOverwrite.IsEnabled||revise.IsEnabled||pendingClipboard!=123)throw new Exception("missing explicit overwrite choice");
            SaveSelectionPreview((FrameworkElement)Host.Content,"input-clipboard-choice.png");
            keepClipboard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Host.UpdateLayout();
            if(pendingClipboard.HasValue||clipboardChoice.IsVisible||!apply.IsEnabled||unsafeWrite)throw new Exception("clipboard cancel");
            ReceiptFailed(new DraftReceiptException("回填后读取文字",false));Describe(app.Scene(InputScene));Buttons();
            if(!note.Text.Contains("已尝试替换")||!diagnostic.Text.Contains("回填后读取文字")||(string)apply.Content!="复制")throw new Exception("receipt feedback");
            unsafeWrite=false;VerificationFailed(UnsafeClipboard("模拟格式"));Describe(app.Scene(InputScene));Buttons();
            if(!apply.IsEnabled||(string)apply.Content!="复制"||copy.IsVisible||!note.Text.Contains("未替换")||!diagnostic.Text.Contains("模拟格式"))throw new Exception("copy fallback");
        }
        internal async Task CheckParagraphPreview(){
            for(int i=0;work!=null&&i<500;i++)await Task.Delay(100);
            Host.UpdateLayout();await Task.Delay(80);
            if(entering||work!=null||!recognized.IsVisible||recognized.ActualHeight>39||!Draft.Text.Any(c=>c>='a'&&c<='z')||
                original.CanDirect||applied!=null||!apply.IsEnabled||(string)apply.Content!="替换")throw new Exception("paragraph translation preview: "+note.Text);
            SaveSelectionPreview((FrameworkElement)Host.Content,"input-review-paragraph.png");
        }
        internal async Task CheckWeatherPreview(){
            for(int i=0;work!=null&&i<300;i++)await Task.Delay(100);
            Host.UpdateLayout();await Task.Delay(80);
            if(entering||work!=null||!recognized.IsVisible||recognized.Text!="今天天气怎么样"||!Draft.Text.Any(c=>c>='a'&&c<='z')||
                original.CanDirect||applied!=null||!apply.IsEnabled||(string)apply.Content!="替换")throw new Exception("weather translation preview: "+note.Text);
            SaveSelectionPreview((FrameworkElement)Host.Content,"input-review-weather.png");
        }
        internal async Task CheckLocalOcr(){
            for(int i=0;work!=null&&i<300;i++)await Task.Delay(100);
            Host.UpdateLayout();await Task.Delay(80);
            if(entering||work!=null||!reviewLine.IsVisible||recognized.Text!="hello"||string.IsNullOrWhiteSpace(Draft.Text)||original.Writable||!apply.IsEnabled||(string)apply.Content!="复制")throw new Exception("local OCR auto preview: "+note.Text);
            SaveSelectionPreview((FrameworkElement)Host.Content,"input-review.png");
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Host.UpdateLayout();
            if(diagnostic.IsVisible||info.Text.Contains("本地识别 1 行")||!inspect.IsVisible)throw new Exception("diagnostic not collapsed");
            inspect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Host.UpdateLayout();await Task.Delay(80);
            if(!diagnostic.IsVisible||!diagnostic.Text.Contains("预览未使用剪贴板"))throw new Exception("diagnostic missing");
            SaveSelectionPreview((FrameworkElement)Host.Content,"input-review-details.png");
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await ManualAction();if(!ReviewReady())throw new Exception("edit recognized source");
            await ManualAction();if(entering||original.Writable||!apply.IsEnabled)throw new Exception("retranslate corrected source");
        }
        internal async Task CheckReroute(){
            await Translate(true,false);if(!ReviewReady())throw new Exception("retry must recheck cloud consent");
        }
        internal bool ReviewReady(){return entering&&sourceBox.Text=="hello"&&sourceBox.IsVisible&&apply.IsEnabled&&!original.Writable&&work==null&&!Draft.IsVisible;}
        internal bool ManualReady(){return entering&&sourceBox.IsVisible&&!apply.IsEnabled&&!original.Writable&&work==null&&!Draft.IsVisible;}
        internal async Task CheckManual(){
            sourceBox.Text="123";
            if(!apply.IsEnabled||!entering||original.Text!="")throw new Exception("manual translation triggered by typing");
            await ManualAction();
            if(entering||Draft.Text!="123"||!copy.IsEnabled||original.Writable||(string)apply.Content!="改原文")throw new Exception("manual preview: "+note.Text);
            await ManualAction();
            if(!entering||sourceBox.Text!="123"||Draft.Text!="")throw new Exception("manual edit");
        }
        internal void Sample(){Draft.IsReadOnly=false;Draft.Text="Would you be available for a meeting at 3 PM tomorrow?";Buttons();}
#endif
        internal async void Start(bool direct){
            if(recovering)return;
            if(entering&&original.ReviewOnly){
                var model=app.Scene(InputScene);
                if(model.Local&&model!=ModelProfile.Missing&&DraftExchange.Plain(original.Text)){
                    entering=false;await Translate(false,false);return;
                }
                reviewedCloud=model.Local?null:model;Describe(model);
            }
            if(!entering){await Translate(false,direct);return;}
            if(!app.isolated&&app.popup==Host&&GetForegroundWindow()==original.Field.Origin&&Host.Activate())sourceBox.Focus();
        }
        async Task Translate(bool fresh,bool direct,bool confirmed=false){
            if(closed||entering||writing||applied!=null)return;
            if(work!=null){work.Cancel();work=null;}
            var model=app.Scene(InputScene);
            // Never let a retry, language change or scene change upload review-only text.
            if(original.ReviewOnly&&!model.Local&&(!confirmed||reviewedCloud!=model)){EditSource(model);return;}
            var job=work=new CancellationTokenSource();
            Draft.IsReadOnly=true;Draft.Clear();Buttons();Describe(model);note.Text="正在翻译…";
            try{
                if(model==ModelProfile.Missing)throw new IOException("请在模型管理中重新选择输入翻译模型。");
                if(!app.AllowCloud(model,InputScene))throw new IOException("未授权云端翻译，原文未发送。");
                if(closed||job.IsCancellationRequested||app.Scene(InputScene)!=model)return;
                direction=Engine.InputDirection(original.Text,(string)lang.SelectedItem);
                Describe(model);
                var value=await app.engine.InputTranslate(model,original.Text,direction,(string)style.SelectedItem,fresh,job.Token,s=>Host.Dispatcher.BeginInvoke(new Action(()=>{if(!closed&&work==job&&!job.IsCancellationRequested){Draft.Text=s;note.Text="";}})));
                if(closed||work!=job||job.IsCancellationRequested)return;
                work=null;Draft.Text=value;Draft.IsReadOnly=false;
                note.Text=original.Field.Manual?"":original.Hint??"";
                if(direct&&GetForegroundWindow()==original.Field.Origin&&!Host.IsActive)await Replace(true);
            }catch(Exception ex){if(!closed&&work==job){Draft.Clear();note.Text=ex.Message;}}
            finally{if(work==job)work=null;job.Dispose();if(!closed)Buttons();}
        }
        void VerificationFailed(SelectionCopyException ex){
            WriteIssue("回填前复核失败"+(ex.Kind==null?"":" · "+ex.Kind));
            if(original.Session!=null&&ex.UnsupportedSequence.HasValue){
                pendingClipboard=ex.UnsupportedSequence;
                note.Text="无法备份剪贴板中的特殊格式。继续会覆盖剪贴板，即使草稿核对失败也无法恢复。";
                return;
            }
            if(original.Session==null||applied!=null||ex.Kind=="内容变化"){note.Text=ex.Message;return;}
            // Fall back to an explicit copy action. Never overwrite the
            // clipboard just because verification failed.
            unsafeWrite=true;
            note.Text="未替换："+ex.Message;
        }
        void ReceiptFailed(DraftReceiptException ex){
            unsafeWrite=true;WriteIssue("回填后复核未完成 · "+ex.Message+(ex.RestoreFailed?" · 剪贴板还原失败":""));
            note.Text=(applied==null?"已尝试替换":"已尝试撤销")+(ex.RestoreFailed?"，剪贴板未能还原":ex.Reason==null?"":"，"+ex.Reason)+"。请检查微信输入框。";
        }
        async Task Replace(bool direct,uint? discard=null){
            if(closed||entering||pendingClipboard.HasValue||unsafeWrite||writing||work!=null||direct&&!original.CanDirect)return;
            if(applied==null&&((!original.Writable||original.Field.Manual)&&!original.CanVerifyDraft||Draft.IsReadOnly||string.IsNullOrWhiteSpace(Draft.Text)))return;
            var expected=applied??original;var next=applied==null?original.Replace(Draft.Text):original.Value;
            if(expected.Session!=null&&RichTextLines(expected.Value)==RichTextLines(next)){
                note.Text="原文和译文相同，无需替换。";return;
            }
            var origin=original.Field.Origin;var front=GetForegroundWindow();var job=work=new CancellationTokenSource();
            writing=true;Draft.IsReadOnly=true;Buttons();
            bool hidden=false;Window busy=null;InputSnapshot result=null;
            DraftExchange io=null;var timer=System.Diagnostics.Stopwatch.StartNew();
            try{
                if(expected.Session!=null&&!direct){
                    io=app.LiveExchange(expected.Field,expected.Session,job.Token,discard);io.Stage="检查窗口";
                }
                if(!direct&&front==new WindowInteropHelper(Host).Handle){SetForegroundWindow(origin);await Task.Delay(110);}
                if(closed)return;
                if(GetForegroundWindow()==origin&&!app.inputDisabled.Contains(expected.Field.App)&&(!expected.Enhanced||app.Checked("InputEnhanced")&&app.inputMode==InputMode.Smart)){
                    if(expected.Session!=null&&!direct){
                        // The preview must not cover the caret during revalidation.
                        Host.Hide();hidden=true;busy=app.DraftStatus(expected.Session.Target,applied==null?"正在核对并替换…":"正在核对并撤销…");await Task.Delay(70);
                        if(!closed)result=await app.WritePainted(expected,next,io);
                    }
                    else if(expected.Field.NativeEdit!=IntPtr.Zero)result=await app.CommitNative(expected,Draft.Text,applied!=null,job.Token);
                    else result=await Task.Run(()=>CommitInput(expected,next,job.Token));
                }
                if(closed)return;
                if(result==null&&expected.Session!=null){
                    if(io!=null)io.Block(GetForegroundWindow()!=origin?DraftStop.Focus:DraftStop.Settings);
                    throw new SelectionCopyException(io==null?"未能确认微信输入框。":io.Outcome()+"，请重新点「译」。","目标或设置已变化");
                }
                if(result==null)throw new IOException();
                if(applied!=null){Host.Close();return;}
                if(result.Diagnostic!=null)WriteIssue(result.Diagnostic);
                applied=result;note.Text=original.Session!=null?"已替换，未发送。":original.ConfirmOnly&&original.Field.Renderer?"已更新显示，请核对草稿后再发送。":"已替换，可在此撤销。";
            }catch(DraftReceiptException ex){ReceiptFailed(ex);}
            catch(SelectionCopyException ex){VerificationFailed(ex);}
            catch(Exception){unsafeWrite=true;WriteIssue("写入或结果核对未通过");note.Text="未确认回填结果，请核对原文。";}
            finally{
                if(io!=null)app.RecordDraft(io,!expected.ReviewOnly,result!=null,timer.ElapsedMilliseconds);
                if(busy!=null)busy.Close();
                work=null;job.Dispose();writing=false;
                if(hidden&&!closed){if(GetForegroundWindow()!=origin)Host.Close();else Host.Show();}
                if(!closed){Draft.IsReadOnly=applied!=null&&!unsafeWrite;Describe(app.Scene(InputScene));Buttons();}
            }
        }
    }
}
}
