using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Yichuang;
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
class Setup {
    static readonly byte[] FooterMagic={0x59,0x43,0x47,0x55,0x46,0x30,0x31,0x00};
    const string UninstallKey=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Yichuang";
    const string NativeHost="app.yichuang.translate";
    [STAThread] static int Main(string[] args){
        bool test=args.Length==1&&args[0]=="--verify";
        string dest=test?Path.Combine(Environment.CurrentDirectory,"verify-"+Guid.NewGuid().ToString("N")):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Yichuang");
        string stage=null;
        try{
            var model=EmbeddedFile.Haidass;
            string folder=test?Path.Combine(dest,"models"):EmbeddedFile.DefaultFolder;
            string target=Path.Combine(folder,model.Name);
            bool exists=File.Exists(target)&&model.Verify(target,CancellationToken.None);
            var install=new AppDialog(null,Offline?"安装译窗 · 完整离线版":"安装译窗 · 标准版",
                "包含桌面应用、离线推理引擎、OCR、语音识别和浏览器扩展。更新不会改变已选的翻译服务。\n\n安装位置："+dest,"开始安装")
                .Note(exists?"已校验已有模型，不会重复安装。":Offline?"已包含极速轻量翻译模型（Haidass 2.0 143M · 153 MB，仅中英），安装时无需下载。多语种可稍后在模型管理下载混元。":"自动测速，优先国内镜像。也可稍后在模型管理中导入或下载多语种模型。");
            var download=new CheckBox{IsChecked=true,Content="下载极速轻量翻译模型（仅中英）  ·  153 MB",Margin=new Thickness(0,14,0,0),FontWeight=FontWeights.SemiBold};
            int source=ModelDownload.Auto;
            if(!Offline&&!exists){
                var body=(StackPanel)install.Host.FindName("Body");body.Children.Add(download);
                var options=new WrapPanel{Margin=new Thickness(0,10,0,0)};body.Children.Add(options);
                var hint=(TextBlock)install.Host.FindName("NoteText");
                Action<int> choose=id=>{
                    source=id;hint.Text=ModelDownload.Hint(id)+"。也可稍后在模型管理中导入或下载多语种模型。";
                    foreach(Button button in options.Children){
                        bool selected=(int)button.Tag==id;
                        button.SetResourceReference(Control.BackgroundProperty,selected?"Accent":"Paper");
                        button.SetResourceReference(Control.ForegroundProperty,selected?"Paper":"Ink");
                        button.SetResourceReference(Control.BorderBrushProperty,selected?"Accent":"Edge");
                    }
                };
                for(int i=0;i<ModelDownload.Labels.Length;i++){
                    if(i==ModelDownload.Magic)continue;
                    var button=new Button{Tag=i,Content=i==0?"自动选择":ModelDownload.Labels[i],Style=(Style)install.Host.Resources["Action"],
                        FontSize=13,Padding=new Thickness(9,4,9,4),Margin=new Thickness(0,2,6,2),MinHeight=32,ToolTip=ModelDownload.Hint(i)};
                    button.Click+=(o,e)=>choose((int)((Button)o).Tag);options.Children.Add(button);
                }
                choose(source);
                download.Unchecked+=(o,e)=>{options.Visibility=Visibility.Collapsed;hint.Text="安装后可在「模型管理」下载或导入模型。";};
                download.Checked+=(o,e)=>{options.Visibility=Visibility.Visible;choose(source);};
            }
            if(test)install.Host.Close();else if(install.Show()!=DialogChoice.Primary)return 0;
            if(!test&&!HasRuntime()&&!InstallRuntime())return 0;

            string root=Path.GetFullPath(dest)+Path.DirectorySeparatorChar;
            stage=dest+".stage-"+Guid.NewGuid().ToString("N");
            string stageRoot=Path.GetFullPath(stage)+Path.DirectorySeparatorChar;
            Directory.CreateDirectory(stageRoot);
            using(var data=Assembly.GetExecutingAssembly().GetManifestResourceStream("portable.zip"))using(var zip=new ZipArchive(data,ZipArchiveMode.Read)){
                foreach(var entry in zip.Entries){
                    string path=Path.GetFullPath(Path.Combine(stageRoot,entry.FullName));
                    if(!path.StartsWith(stageRoot,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                    if(string.IsNullOrEmpty(entry.Name))continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));entry.ExtractToFile(path,true);
                }
            }
            var release=VerifyPayload(stageRoot);
            if(test){
                if(Offline)ExtractModel(Path.Combine(stageRoot,"models"),model,CancellationToken.None);
                return 0;
            }
            while(true){
                string busy=RunningInside(root);
                if(busy==null)break;
                var retry=new AppDialog(null,"请先退出正在运行的译窗",
                    "检测到安装目录中仍有程序运行（"+busy+"）。\n请先从系统托盘退出译窗（如有网页翻译请暂时关闭浏览器标签页），然后点击重试。","重试");
                if(retry.Show()!=DialogChoice.Primary)return 0;
            }
            string prev=null;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dest)));
            if(Directory.Exists(dest)){
                prev=dest+".old-"+Guid.NewGuid().ToString("N");
                Directory.Move(dest,prev);
            }
            try{
                Directory.Move(stage,dest);
                stage=null;
                if(prev!=null){
                    string oldModels=Path.Combine(prev,"models"),newModels=Path.Combine(dest,"models");
                    if(Directory.Exists(oldModels)&&!Directory.Exists(newModels))Directory.Move(oldModels,newModels);
                }
            }catch{
                if(prev!=null&&!Directory.Exists(dest)&&Directory.Exists(prev))try{Directory.Move(prev,dest);}catch(Exception){}
                throw;
            }
            if(prev!=null)try{Directory.Delete(prev,true);}catch(Exception){}

            string exe=Path.Combine(root,"Yichuang.exe");
            RegisterUninstall(dest,exe,release);
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link=shell.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"译窗.lnk"));
            link.TargetPath=exe;link.WorkingDirectory=dest;link.Save();
            string msg=exists?"已保留本地模型。":"稍后可在「模型管理」下载或导入模型。";
            if(!exists&&(Offline||download.IsChecked==true))msg=PrepareModel(folder,model,source);
            new AppDialog(null,"译窗已安装",msg+"\n\n从开始菜单打开译窗。需要网页翻译时，请在译窗启用本机通信并在浏览器中加载：\n"+Path.Combine(root,"extension"),"完成").Inform();return 0;
        }catch(Exception e){if(!test)new AppDialog(null,"安装未完成","请先退出正在运行的译窗。\n"+e.Message,"关闭").Inform();else File.WriteAllText("setup-error.txt",e.ToString());return 1;}
        finally{
            if(stage!=null&&Directory.Exists(stage))try{Directory.Delete(stage,true);}catch(Exception){}
            if(test&&Directory.Exists(dest))try{Directory.Delete(dest,true);}catch(Exception){}
        }
    }
    static string VerifyPayload(string root){
        string exe=Path.Combine(root,"Yichuang.exe");
        if(!File.Exists(exe)||!File.Exists(Path.Combine(root,"extension","manifest.json")))throw new InvalidDataException("安装包不完整");
        var release=FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).ProductVersion;
        var manifest=File.ReadAllText(Path.Combine(root,"extension","manifest.json"));
        if(FileVersionInfo.GetVersionInfo(exe).ProductVersion!=release||
           !Regex.IsMatch(manifest,"\\\"version\\\"\\s*:\\s*\\\""+Regex.Escape(release)+"\\\""))
            throw new InvalidDataException("安装程序、桌面端与扩展版本不一致。");
        foreach(var name in new[]{"onnxruntime.dll","onnxruntime_providers_shared.dll","PP-OCRv6_det_small.onnx","PP-OCRv6_rec_small.onnx","korean_PP-OCRv5_rec_mobile.onnx","eslav_PP-OCRv5_rec_mobile.onnx"}){
            var file=new FileInfo(Path.Combine(root,"ocr",name));
            if(!file.Exists||file.Length==0)throw new InvalidDataException("内置 OCR 组件不完整："+name);
        }
        foreach(var name in new[]{"Yichuang.Speech.exe","NAudio.Core.dll","NAudio.Wasapi.dll","sherpa-onnx.dll","sherpa-onnx-c-api.dll","onnxruntime.dll","model.int8.onnx","tokens.txt","silero_vad.onnx","rnnoise.dll","RNNoise-LICENSE.txt"}){
            var file=new FileInfo(Path.Combine(root,"voice",name));
            if(!file.Exists||file.Length==0||name=="model.int8.onnx"&&file.Length!=81828675)throw new InvalidDataException("内置语音组件不完整："+name);
        }
        foreach(var name in new[]{"llama-server.exe","llama-server-impl.dll","llama.dll","ggml.dll","ggml-cpu-x64.dll"}){
            if(!File.Exists(Path.Combine(root,"runtime","cpu",name)))throw new InvalidDataException("缺少内置推理组件："+name);
        }
        if(!File.Exists(Path.Combine(root,"runtime","vulkan","ggml-vulkan.dll")))throw new InvalidDataException("缺少 GPU 运行库");
        if(!File.Exists(Path.Combine(root,"runtime","haidass","Yichuang.Haidass.exe")))throw new InvalidDataException("缺少内置极速翻译组件");
        return release;
    }
    static string RunningInside(string root){
        foreach(var name in new[]{"Yichuang","Yichuang.Speech","llama-server"}){
            Process[] list;
            try{list=Process.GetProcessesByName(name);}catch(Exception){continue;}
            foreach(var p in list)using(p){
                try{
                    string file=p.MainModule==null?null:p.MainModule.FileName;
                    if(file!=null&&file.StartsWith(root,StringComparison.OrdinalIgnoreCase))return name;
                }catch(Exception){}
            }
        }
        return null;
    }
    static void RegisterUninstall(string dest,string exe,string version){
        string script=Path.Combine(dest,"uninstall.ps1");
        string escapedDest=dest.Replace("'","''");
        string shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"译窗.lnk").Replace("'","''");
        string body="$ErrorActionPreference='SilentlyContinue'\r\n"+
            "$dir='"+escapedDest+"'\r\n"+
            "$root=([IO.Path]::GetFullPath($dir)).TrimEnd('\\')+'\\'\r\n"+
            "foreach($n in 'Yichuang','Yichuang.Speech','llama-server'){\r\n"+
            "  foreach($p in Get-Process -Name $n -ErrorAction SilentlyContinue){\r\n"+
            "    try{if($p.MainModule.FileName.StartsWith($root,[StringComparison]::OrdinalIgnoreCase)){$p.CloseMainWindow()|Out-Null;if(!$p.WaitForExit(3000)){$p.Kill()}}}catch{}\r\n"+
            "  }\r\n"+
            "}\r\n"+
            "foreach($v in 'Google\\Chrome','Microsoft\\Edge'){\r\n"+
            "  Remove-Item -Path ('HKCU:\\SOFTWARE\\'+$v+'\\NativeMessagingHosts\\"+NativeHost+"') -Force -ErrorAction SilentlyContinue\r\n"+
            "}\r\n"+
            "$native=Join-Path $env:LOCALAPPDATA 'Yichuang\\native.json'\r\n"+
            "if(Test-Path -LiteralPath $native){Remove-Item -LiteralPath $native -Force -ErrorAction SilentlyContinue}\r\n"+
            "if(Test-Path -LiteralPath '"+shortcut+"'){Remove-Item -LiteralPath '"+shortcut+"' -Force -ErrorAction SilentlyContinue}\r\n"+
            "Remove-Item -Path 'HKCU:\\"+UninstallKey+"' -Force -ErrorAction SilentlyContinue\r\n"+
            "Start-Process -FilePath cmd.exe -ArgumentList ('/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"'+$dir+'\"') -WindowStyle Hidden\r\n";
        File.WriteAllText(script,body,new UTF8Encoding(false));
        using(var key=Registry.CurrentUser.CreateSubKey(UninstallKey)){
            key.SetValue("DisplayName","译窗");
            key.SetValue("DisplayVersion",version??"");
            key.SetValue("Publisher","Yichuang");
            key.SetValue("InstallLocation",dest);
            key.SetValue("DisplayIcon",exe);
            key.SetValue("NoModify",1,RegistryValueKind.DWord);
            key.SetValue("NoRepair",1,RegistryValueKind.DWord);
            key.SetValue("UninstallString","powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \""+script+"\"");
        }
    }
#if OFFLINE
    static readonly bool Offline=true;
#else
    static readonly bool Offline=false;
#endif
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct WINTRUST_FILE_INFO {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct WINTRUST_DATA {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public string pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll",ExactSpelling=true,SetLastError=true,CharSet=CharSet.Unicode)]
    static extern int WinVerifyTrust(IntPtr hwnd,ref Guid pgActionID,ref WINTRUST_DATA pWVTData);
    static bool HasMicrosoftSignature(string path){
        IntPtr filePtr=IntPtr.Zero;
        try{
            var cert=X509Certificate.CreateFromSignedFile(path);
            if(cert==null||cert.Subject==null||cert.Subject.IndexOf("CN=Microsoft Corporation",StringComparison.OrdinalIgnoreCase)<0)return false;
            var fileInfo=new WINTRUST_FILE_INFO{cbStruct=(uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)),pcwszFilePath=path};
            filePtr=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
            Marshal.StructureToPtr(fileInfo,filePtr,false);
            var data=new WINTRUST_DATA{
                cbStruct=(uint)Marshal.SizeOf(typeof(WINTRUST_DATA)),
                dwUIChoice=2,
                fdwRevocationChecks=0,
                dwUnionChoice=1,
                pFile=filePtr,
                dwStateAction=0
            };
            var action=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            return WinVerifyTrust(IntPtr.Zero,ref action,ref data)==0;
        }catch(Exception){return false;}
        finally{if(filePtr!=IntPtr.Zero){Marshal.DestroyStructure(filePtr,typeof(WINTRUST_FILE_INFO));Marshal.FreeHGlobal(filePtr);}}
    }
    static bool InstallRuntime(){
        var vc=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"VC_redist.x64.exe");
        if(File.Exists(vc)){
            bool trusted=false;
            using(var stream=File.OpenRead(vc))using(var sha=SHA256.Create()){
                trusted=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")=="7ACA0477C32519E54D888102ECF02495C8C05F83D61858A73BF75958DDC29835";
            }
            if(!trusted)trusted=HasMicrosoftSignature(vc);
            if(trusted){
                var ask=new AppDialog(null,"安装微软运行库","此电脑缺少或版本过低的 Visual C++ x64 运行库。已找到并校验同目录的微软安装包，安装完成后将继续安装译窗。","打开微软安装程序");
                if(ask.Show()!=DialogChoice.Primary)return false;
                try{
                    using(var child=Process.Start(new ProcessStartInfo(vc){UseShellExecute=true})){
                        if(child!=null)child.WaitForExit();
                    }
                }catch(System.ComponentModel.Win32Exception){return false;}
                if(HasRuntime())return true;
                new AppDialog(null,"运行库未就绪","请完成微软运行库安装，如需重启请先重启电脑，然后重新打开译窗安装包。","知道了").Inform();return false;
            }
        }
        var prereq=new AppDialog(null,"需要 Visual C++ x64 运行库","此电脑缺少或版本过低的本地推理运行库。请先运行微软安装程序，完成后重新打开本安装包。离线电脑可从其他电脑拷贝 VC_redist.x64.exe。","前往微软下载");
        if(prereq.Show()==DialogChoice.Primary)Process.Start(new ProcessStartInfo("https://aka.ms/vc14/vc_redist.x64.exe"){UseShellExecute=true});return false;
    }
    static bool HasRuntime(){
        foreach(var name in new[]{"msvcp140.dll","vcruntime140.dll","vcruntime140_1.dll"}){
            string path=Path.Combine(Environment.SystemDirectory,name);
            if(!File.Exists(path))return false;
            try{
                var v=FileVersionInfo.GetVersionInfo(path);
                if(v.FileMajorPart<14||(v.FileMajorPart==14&&v.FileMinorPart<38))return false;
            }catch(Exception){return false;}
        }
        return true;
    }
    static long FindModelOffset(FileStream input,long expectedSize){
        if(input.Length<expectedSize)return -1;
        int tailLen=(int)Math.Min(input.Length,1024*1024);
        byte[] tail=new byte[tailLen];
        input.Seek(input.Length-tailLen,SeekOrigin.Begin);
        int read=0;
        while(read<tailLen){
            int n=input.Read(tail,read,tailLen-read);
            if(n<=0)break;
            read+=n;
        }
        for(int i=read-24;i>=0;i--){
            bool match=true;
            for(int j=0;j<FooterMagic.Length;j++)if(tail[i+j]!=FooterMagic[j]){match=false;break;}
            if(!match)continue;
            long offset=BitConverter.ToInt64(tail,i+8);
            long size=BitConverter.ToInt64(tail,i+16);
            if(size==expectedSize&&offset>0&&offset+size<=input.Length-24)return offset;
        }
        return input.Length>expectedSize?input.Length-expectedSize:-1;
    }
    static void ExtractModel(string folder,EmbeddedFile model,CancellationToken ct){
        Directory.CreateDirectory(folder);
        try{
            var drive=new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder)));
            if(drive.IsReady&&drive.AvailableFreeSpace<model.Size+64L*1024*1024)throw new IOException("目标磁盘可用空间不足，需要至少 300 MB。");
        }catch(ArgumentException){}catch(IOException){throw;}catch(Exception){}
        string target=Path.Combine(folder,model.Name),temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var input=File.OpenRead(Assembly.GetExecutingAssembly().Location)){
                long offset=FindModelOffset(input,model.Size);
                if(offset<0)throw new InvalidDataException("离线安装包已损坏或不完整。");
                input.Seek(offset,SeekOrigin.Begin);
                using(var output=File.Create(temp))using(var sha=SHA256.Create()){
                    var buf=new byte[1024*1024];long left=model.Size;
                    while(left>0){
                        ct.ThrowIfCancellationRequested();
                        int n=input.Read(buf,0,(int)Math.Min(buf.Length,left));
                        if(n<=0)throw new InvalidDataException("离线安装包已损坏或不完整。");
                        output.Write(buf,0,n);
                        sha.TransformBlock(buf,0,n,null,0);
                        left-=n;
                    }
                    sha.TransformFinalBlock(buf,0,0);
                    string digest=BitConverter.ToString(sha.Hash).Replace("-","");
                    if(!digest.Equals(model.Hash,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("模型校验失败，离线安装包可能已损坏。");
                }
            }
            ModelDownload.Publish(temp,target,ct);
        }finally{if(File.Exists(temp))try{File.Delete(temp);}catch(Exception){}}
    }
    static string PrepareModel(string folder,EmbeddedFile model,int source){
        var dlg=new AppDialog(null,"正在准备翻译模型",Offline?"正在解包并校验本地模型…":"正在准备下载…","完成");
        var label=(TextBlock)dlg.Host.FindName("Message");dlg.Accept.Visibility=Visibility.Collapsed;dlg.Cancel.Content="稍后安装";
        var bar=new ProgressBar{Height=5,Margin=new Thickness(0,16,0,0),IsIndeterminate=true};((StackPanel)dlg.Host.FindName("Body")).Children.Add(bar);
        bool finished=false;string outcome="模型准备已取消，可在「模型管理」继续。";
        using(var stop=new CancellationTokenSource()){
            dlg.Host.Closing+=(s,e)=>{if(!finished){e.Cancel=true;stop.Cancel();label.Text="正在停止…";}};
            dlg.Host.Loaded+=async(s,e)=>{
                var progress=new Progress<string>(t=>{if(!stop.IsCancellationRequested)label.Text=t;});
                var percent=new Progress<int>(n=>{bar.IsIndeterminate=n==0;bar.Value=n;});
                try{
                    if(Offline)await Task.Run(()=>ExtractModel(folder,model,stop.Token));
                    else await Task.Run(()=>model.Install(folder,null,progress,stop.Token,source,percent));
                    outcome="极速轻量翻译模型（仅中英）已就绪，无需配置接口即可离线翻译。";
                }catch(OperationCanceledException){}catch(Exception ex){outcome="未能安装翻译模型："+ex.Message+"\n可在「模型管理」中重试。";}
                finally{finished=true;dlg.Host.Close();}
            };
            dlg.Show();return outcome;
        }
    }
}
