#if TESTING
using System;
using System.IO;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Threading;
using System.Threading.Tasks;
using D=System.Drawing;
namespace Yichuang {
public partial class Desktop {
    public void ScreenTest(string models){
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-5000;w.Top=-5000;
        w.Loaded+=async(o,e)=>{
            var log=new List<string>();
            try{
                Page(2);Theme(1);w.Width=1080;w.Height=800;w.UpdateLayout();
                engine.Embedded.Folder=Path.GetFullPath(models);engine.Active=ModelProfile.Light;
                var denied=new ModelProfile{Name="模拟云端"};catalog.Profiles.Add(denied);RefreshModels();catalog.Scenes[WatchScene]=denied.Id;
                askingCloud=true;
                try{
                    if(!WatchAllowed(2)||WatchAllowed(1)||WatchAllowed(0))throw new Exception("region consent");
                    int before=selectionVersion;
                    HandleSelectionButton(true,new System.Drawing.Point(),IntPtr.Zero);HandleSelectionButton(false,new System.Drawing.Point(),IntPtr.Zero);
                    if(selectionVersion!=before)throw new Exception("consent dismissed selection");
                }
                finally{askingCloud=false;catalog.Scenes.Remove(WatchScene);catalog.Profiles.Remove(denied);RefreshModels();}
                log.Add("OCR-only mode bypasses cloud consent, translation modes blocked if not approved OK");
                var frame=Tests.OcrSample("The clouds are clearing.",720,220,36);
                var bounds=new D.Rectangle(-720,120,720,220);var selected=new D.Rectangle(-710,130,560,100);
                var frozen=ShotImage(frame);var cropped=ShotImage(CropShot(frozen,bounds,selected));
                if(cropped.PixelWidth!=560||cropped.PixelHeight!=100)throw new Exception("crop");
                if(ResizeShot(bounds,selected,new D.Point(),new D.Point(-80,0),0).X!=-720||ResizeShot(bounds,selected,new D.Point(),new D.Point(800,500),12).Right!=0)throw new Exception("resize");
                screenOptions.Fine=true;D.Rectangle box;
                using(var bmp=new D.Bitmap(1240,460))using(var g=D.Graphics.FromImage(bmp))using(var font=new D.Font("Arial",72,D.GraphicsUnit.Pixel))using(var mem=new MemoryStream()){
                    g.Clear(D.Color.FromArgb(229,237,251));g.DrawString("The clouds are clearing.",font,D.Brushes.MidnightBlue,165,140);
                    bmp.Save(mem,D.Imaging.ImageFormat.Png);
                    var inputArea=new D.Rectangle(-1200,10,1240,460);D.Rectangle inputBox;
                    if(PickRegion(false,ShotImage(mem.ToArray()),inputArea,out inputBox,true)!=CaptureAction.Cancel||!inputArea.Contains(inputBox))throw new Exception("input OCR crop");
                    PickRegion(false,ShotImage(mem.ToArray()),new D.Rectangle(0,0,1240,460),out box);
                }
                log.Add("Frozen crop, negative coordinates, move, resize and picker OK");
                var win=new Window{ShowInTaskbar=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.Height,Width=470,Opacity=0,Left=-5000,Top=-5000};
                StyleWindow(win);var card=CreateCard(win,220);win.Show();
                var shot=new ShotData{Bytes=frame,Area=box,Language="auto",Extract=true};
                await FillCard(card,"",Target,false,screenshot:true,shot:shot);
                if(card.Job!=null||card.Switcher.IsVisible||card.Reader.IsVisible||!card.Tools.Edit.IsVisible)throw new Exception("extract called model");
                await RepeatOcr(card);card.Tools.Open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(!card.Tools.Edit.Text.Contains("clouds")||card.Job!=null||card.Tools.Preview.Source==null)throw new Exception("repeat OCR: "+card.Tools.Edit.Text);
                win.UpdateLayout();SaveSelectionPreview((FrameworkElement)win.Content,"screen-edit.png");
                card.Tools.Edit.Text="The clouds are clearing.";card.Tools.Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for(int i=0;i<600&&!card.Copy.IsEnabled;i++)await Task.Delay(60);
                if(!card.Copy.IsEnabled||!card.Body.Text.Contains("云")||card.Tools.Shot!=shot)throw new Exception("local translation: "+card.Body.Text);
                win.UpdateLayout();if(card.OriginalListen.IsVisible||card.OriginalCopy.IsVisible||!card.Listen.IsEnabled||!card.Body.IsVisible||!card.Switcher.IsVisible||card.Tools.Copy.IsVisible)throw new Exception("screenshot actions");
                SaveSelectionPreview((FrameworkElement)win.Content,"screen-result.png");
                log.Add("Extract only, re-OCR, edit, offline translation: "+card.Body.Text);
                card.Views[2].IsChecked=true;SetPin(card,PinMode.Follow);await ShowCapture(frame,box,selectionVersion);
                if(follow!=card||!card.Screenshot||!card.Copy.IsEnabled||!card.OriginalListen.IsVisible||!card.Listen.IsVisible||card.View!=CardView.Both)throw new Exception("screenshot follow");
                await FillCard(card,"hello",Target,false,"你好");if(card.Tools.Shot!=null||card.Tools.Panel.IsVisible||card.View!=CardView.Both)throw new Exception("leaked screenshot");
                ClosePinned();
                var area=new D.Rectangle(100,120,540,120);RememberArea(area);RememberArea(area);
                if(!MatchesScreen(currentArea)||screenOptions.Areas.Count!=1)throw new Exception("remember");
                Get<RadioButton>("ScreenTab2").IsChecked=true;Get<RadioButton>("RegionStyle0").IsChecked=true;Get<ComboBox>("RegionDisplay").SelectedIndex=0;
                Get<Slider>("CaptionSize").Value=28;await Task.Delay(220);w.UpdateLayout();SaveSelectionPreview((FrameworkElement)w.Content,"screen-style.png");
                if(speech.Display!=0||speech.Appearance!=0||watchStyle==speech)throw new Exception("independent style");
                byte[] sig1,sig2;
                using(var input=new MemoryStream(frame))using(var image=new D.Bitmap(input)){
                    sig1=RegionFrame.Fingerprint(image);
                    using(var g=D.Graphics.FromImage(image))g.FillRectangle(D.Brushes.Black,500,15,10,20);
                    sig2=RegionFrame.Fingerprint(image);
                }
                if(RegionFrame.Changed(sig1,sig1)||!RegionFrame.Changed(sig1,sig2)||WatchKeyText("100") ==WatchKeyText("1000"))throw new Exception("detection");
                region=new CancellationTokenSource();watchArea=area;CreateWatchOverlay();
                var life=CancellationTokenSource.CreateLinkedTokenSource(region.Token);
                var run=watchRun=new WatchRun{Life=life,Token=life.Token,Period=200,Language="universal",Model=engine.Active,Target="简体中文"};
                var gate=new TaskCompletionSource<string>();var seen=new List<string>();
                run.SimulatedTranslation=raw=>{seen.Add(raw);return seen.Count==1?gate.Task:Task.FromResult("你有 1000 积分。");};
                foreach(string sentence in new[]{"You have 10 points.","You have 100 points.","You have 1000 points.","You have 1000 points."}){
                    run.Pending=new RegionFrame{Png=Tests.OcrSample(sentence,520,80,34)};await RecognizeWatch(run);
                }
                if(seen.Count!=1||run.Queued==null||!run.Queued.Contains("1000"))throw new Exception("latest-only pending: "+run.Queued);
                gate.SetResult("过期的译文");await run.Translation;
                if(seen.Count!=2||!watchText.Contains("1000")||watchPrevious!=null)throw new Exception("stale or duplicate translation");
                WatchHover(true);await Task.Delay(250);overlay.UpdateLayout();SaveSelectionPreview((FrameworkElement)overlay.Content,"screen-controls.png");
                LockWatch();PublishWatch(run,"New one","新的一句",true);if(watchText=="新的一句")throw new Exception("lock");LockWatch();
                if(watchText!="新的一句")throw new Exception("unlock");
                run.Period=750;
                var stable=new RegionFrame{Png=Tests.OcrSample("You have 500 points.",520,80,34)};
                run.Pending=stable;await RecognizeWatch(run);
                if(seen.Count!=2||!run.Recheck)throw new Exception("precision first sample");
                run.Pending=stable;await RecognizeWatch(run);await run.Translation;
                if(seen.Count!=3||!seen[2].Contains("500"))throw new Exception("precision second sample");
                run.Pending=new RegionFrame{Png=Tests.OcrSample("",520,80,34)};await RecognizeWatch(run);
                if(string.IsNullOrEmpty(watchText))throw new Exception("single blank frame cleared captions");
                Get<Slider>("CaptionSize").Value=32;if(watchStyle.Size!=32||speech.Size==32)throw new Exception("live style");
                PauseWatch();if(!run.Token.IsCancellationRequested||!watchingPaused)throw new Exception("pause");
                StopWatch();PublishWatch(run,"late","迟到",true);if(overlay!=null||region!=null||watchRaw!=null)throw new Exception("closed");life.Dispose();
                log.Add("Precision two-frame confirmation and single-blank suppression OK");
                log.Add("Region memory, real OCR, image change, delayed translator, latest-only queue, stale guard, lock, pause, live settings and stop OK");
            }catch(Exception ex){log.Add(ex.ToString());Environment.ExitCode=1;}
            finally{File.WriteAllLines("screen-test.txt",log);Quit();}
        };Run();
    }
}
}
#endif
