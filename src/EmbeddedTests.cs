#if TESTING
using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
namespace Yichuang {
internal static class EmbeddedTests {
    internal static async Task Run(string[] args){
        string root=Path.Combine(Environment.CurrentDirectory,"new-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);string file=Path.Combine(root,"models.json"),prefs=Path.Combine(root,"settings.json");
        var initial=ModelSettings.LoadOrCreate(file,prefs);
        if(initial.Active!=ModelProfile.Light.Id||ModelSettings.Read(file).Active!=initial.Active)throw new Exception("first launch selection");
        initial.Active=ModelProfile.Builtin.Id;ModelSettings.Store(file,initial);
        if(ModelSettings.LoadOrCreate(file,prefs).Active!=ModelProfile.Builtin.Id)throw new Exception("upgrade changed FastFlowLM");
        File.WriteAllText(prefs,"{}");
        if(ModelSettings.LoadOrCreate(file+".other",prefs).Active!=ModelProfile.Builtin.Id)throw new Exception("legacy default changed");
        using(var e=new Engine()){
            e.Embedded.Folder=Path.GetFullPath(args[1]);e.Active=ModelProfile.Light;
            var ct=CancellationToken.None;
            if(e.Active.Embedded.Find(e.Embedded.Folder)==null)throw new Exception("missing Q4");
            if(e.PolishModel!=e.Active||!e.Active.Local||e.UsesLocalService(e.Active))throw new Exception("incorrect routing");
            File.WriteAllText("embedded-tests.txt","");
            foreach(string mode in new[]{"cpu","auto"}){
                e.Embedded.Mode=mode;e.Clear();var clock=Stopwatch.StartNew();
                await e.TestModel(e.Active);long load=clock.ElapsedMilliseconds;clock.Restart();
                int chunks=0;string value=await e.Translate("The shop opens at 9 a.m. and closes at 5 p.m.","简体中文",1,ct,s=>chunks++);
                File.AppendAllText("embedded-tests.txt",mode+" "+e.Embedded.Status+" load+warm "+load+" translate "+clock.ElapsedMilliseconds+" ms "+value+" chunks="+chunks+"\n");
                if(value.Length<4||!value.Contains("9")||!value.Contains("5")||chunks<1)throw new Exception("translation failed: "+value);
                var reverse=await e.Translate("今天的天气很好。","英语",2,ct);File.AppendAllText("embedded-tests.txt",reverse+"\n");
                if(!System.Text.RegularExpressions.Regex.IsMatch(reverse,"[a-zA-Z]"))throw new Exception(reverse);
                if(args.Length>2&&args[2]=="fallback"&&e.Embedded.Status!="CPU 运行")throw new Exception("fallback failed");
                if(e.Embedded.Release(5)||!e.Embedded.Release()||e.Embedded.Loaded!=null)throw new Exception("release failed");
            }
            if(args.Length>2&&args[2]=="compare"){
                e.Active=ModelProfile.Builtin;await e.Ready(ct);var watch=Stopwatch.StartNew();
                string value=await e.Translate("The shop opens at 9 a.m. and closes at 5 p.m.","简体中文",1,ct);
                File.AppendAllText("embedded-tests.txt","FastFlowLM: "+watch.ElapsedMilliseconds+" ms "+value+"\n");
            }
        }
    }
}
}
#endif
