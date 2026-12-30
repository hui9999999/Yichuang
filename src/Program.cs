using System;
using System.IO;
using System.Threading;
// The standalone csc build does not generate framework metadata. Legacy defaults
// reject SystemDefault during HTTPS negotiation without this attribute.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
namespace Yichuang {
class Program {
 [STAThread] public static void Main(string[] args){
    AppDomain.CurrentDomain.AssemblyResolve+=(sender,ev)=>{
        var name=new System.Reflection.AssemblyName(ev.Name).Name;
        using(var stream=typeof(Program).Assembly.GetManifestResourceStream("PdfLib."+name+".dll")){
            if(stream==null)return null;
            using(var reader=new BinaryReader(stream))return System.Reflection.Assembly.Load(reader.ReadBytes((int)stream.Length));
        }
    };
    if(args.Length==1&&args[0]=="--selection-range"){Desktop.RangeWorker();return;}
    if(args.Length==1&&args[0]=="--read-pdf"){PaperReader.Worker();return;}
    if(args.Length>0 && args[0]==Bridge.Origin){Bridge.Native();return;}
    try{
        if(args.Length>0 && args[0]=="--register-browser"){Bridge.Register(true);return;}
#if TESTING
        if(args.Length==3&&args[0]=="--super-import-test"){
            ReadPack.Super.Install(args[2],args[1],0,(n,s)=>{},CancellationToken.None).GetAwaiter().GetResult();ReadPack.Super.Verify(args[2],CancellationToken.None);return;
        }
        if(args.Length==2&&args[0]=="--super-test"){Desktop.SuperTest(args[1]);return;}
        if(args.Length==2&&args[0]=="--read-ui"){new Desktop(true).ReadUiTest(args[1]);return;}
        if(args.Length==3&&args[0]=="--read-import-test"){
            ReadPack.Moss.Install(args[2],args[1],0,(n,s)=>{},CancellationToken.None).GetAwaiter().GetResult();ReadPack.Moss.Verify(args[2],CancellationToken.None);return;
        }
        if(args.Length==2&&args[0]=="--read-test"){Desktop.NanoTest(args[1]);return;}
        if(args.Length>0&&args[0]=="--embedded-test"){EmbeddedTests.Run(args).GetAwaiter().GetResult();return;}
        if(args.Length==3&&args[0]=="--archive-test"){new Desktop(true).ArchiveTest(args);return;}
        if(args.Length==3&&args[0]=="--quality-rank"){Desktop.QualityRank(args[1],args[2]);return;}
        if(args.Length==3&&args[0]=="--word-test"){new Desktop(true).WordTest(args);return;}
        if(args.Length==3&&args[0]=="--oral-test"){new Desktop(true).OralTest(args);return;}
        if(args.Length==3&&args[0]=="--conversation-test"){new Desktop(true).ConversationTest(args);return;}
        if(args.Length==3&&args[0]=="--live-test"){new Desktop(true).LiveTest(args);return;}
        if(args.Length>0&&args[0]=="--speech-test"){new Desktop(true).SpeechTest(args);return;}
        if(args.Length==2&&args[0]=="--miner-test"){MinerTests.Run(args[1]).GetAwaiter().GetResult();return;}
        if(args.Length==1&&args[0]=="--miner-ui"){new Desktop(true).MinerWindowTest();return;}
        if(args.Length==6&&args[0]=="serve"&&args[1]==Engine.Model&&args[3]=="127.0.0.1"){Tests.LocalFixture(int.Parse(args[5]));return;}
        if(args.Length>1&&args[0]=="--ocr-probe"){LocalOcr.Probe(args);return;}
        if(args.Length==1&&args[0]=="--ocr-test"){Tests.CheckScreenshotOcr().GetAwaiter().GetResult();return;}
        if(args.Length==1&&args[0]=="--term-test"){TermTests.Local().GetAwaiter().GetResult();return;}
        if(args.Length==1&&args[0]=="--idle-test"){Tests.IdleTest().GetAwaiter().GetResult();return;}
        if(args.Length==2 && args[0]=="--queue-test"){new Desktop(true).QueueTest(args[1]);return;}
        if(args.Length>1 && args[0]=="--paper-ui"){new Desktop(true).PaperUiTest(args[1]);return;}
        if(args.Length>1 && args[0]=="--paper"){PaperTests.Run(args).GetAwaiter().GetResult();return;}
        if(args.Length==1 && args[0]=="--tray-test"){new Desktop(true).InspectTray();return;}
        if(args.Length==2 && args[0]=="--screen-test"){new Desktop(true).ScreenTest(args[1]);return;}
        if(args.Length>0 && args[0]=="--design-test"){new Desktop(true).InspectMenus();return;}
        if(args.Length==1 && args[0]=="--silicon-check"){Tests.CheckSiliconFlow();return;}
        if(args.Length==2 && args[0]=="--model-test"){new Desktop(true).TestModels(int.Parse(args[1]));return;}
        if(args.Length==2&&args[0]=="--wechat-crop-test"){Desktop.CheckWeixinCrop(args[1]).GetAwaiter().GetResult();return;}
        if(args.Length==2&&args[0]=="--composer-test"){Desktop.CheckComposerCrop(args[1]).GetAwaiter().GetResult();return;}
        if(args.Length==2 && args[0]=="--editor-test"){Desktop.TestEditor(Guid.Parse(args[1]).ToString());return;}
        if(args.Length==2 && args[0]=="--copy-test"){new Desktop(true).TestCopy(Guid.Parse(args[1]).ToString());return;}
        if(args.Length>0 && args[0]=="--mail-probe"){new Desktop(true).ProbeSample(true);return;}
        if(args.Length>0 && args[0]=="--selection-probe"){new Desktop(true).ProbeSample();return;}
        if(args.Length>0 && args[0]=="--selection-fixture"){Desktop.SelectionFixture();return;}
        if(args.Length>0 && args[0]=="--selection-test"){new Desktop(true).TestSelection();return;}
        if(args.Length>0 && args[0]=="--cold"){Tests.Cold().GetAwaiter().GetResult();return;}
        if(args.Length>0 && args[0]=="--test-host"){using(var e=new Engine{AutoStart=false}){e.PublishWebModels(new[]{ModelProfile.Builtin});Bridge.Listen(e,()=>{});Thread.Sleep(90000);}return;}
        if(args.Length>0 && args[0]=="--test"){Tests.Run("test-result.txt").GetAwaiter().GetResult();return;}
        // Run even when the production instance owns the mutex, without taking its hotkeys.
        if(args.Length>0 && args[0]=="--smoke"){new Desktop(true).Smoke();return;}
        if(args.Length>0 && args[0]=="--preview"){new Desktop(true).Preview(Environment.CurrentDirectory);return;}
#endif
        bool first;
        using(var mutex=new Mutex(true,@"Local\"+Bridge.Pipe,out first)){
            if(!first){Bridge.Send("{\"action\":\"show\"}");return;}
            new Desktop().Run();
        }
    }catch(Exception ex){Environment.ExitCode=1;if(args.Length>0)File.WriteAllText("test-error.txt",ex.ToString());else new AppDialog(null,"译窗启动失败",ex.Message,"关闭").Inform();}
 }
}
}





