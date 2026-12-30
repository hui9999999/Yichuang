using System;
using System.Text;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
namespace Yichuang {
internal sealed class MinerStore {
    internal sealed class Options {
        public string Secret="",Model="vlm";
        public int Days=30,Mode=0;
        public bool Formulas=true,Tables=true;
    }
    readonly string config,cache;
    internal Options Settings=new Options();
    internal bool Configured{get{return !string.IsNullOrEmpty(Settings.Secret);}}
    internal bool Damaged;
    internal MinerStore(string folder){
        config=Path.Combine(folder,"miner.json");cache=Path.Combine(folder,"MinerCache");
        if(File.Exists(config))try{
            var cfg=new JavaScriptSerializer().Deserialize<Options>(File.ReadAllText(config));
            if(cfg==null||cfg.Mode<0||cfg.Mode>2||cfg.Days<0||cfg.Days>365||!(cfg.Model=="vlm"||cfg.Model=="pipeline"))throw new IOException();
            Settings=cfg;
        }catch(Exception){Damaged=true;Settings.Mode=1;}
    }
    static byte[] Purpose(string key){return Encoding.UTF8.GetBytes("Yichuang/MinerU/v1/"+key);}
    static byte[] Seal(byte[] data,string key){return ProtectedData.Protect(data,Purpose(key),DataProtectionScope.CurrentUser);}
    static byte[] Open(byte[] data,string key){return ProtectedData.Unprotect(data,Purpose(key),DataProtectionScope.CurrentUser);}
    internal string Token(){
        try{return Encoding.UTF8.GetString(Open(Convert.FromBase64String(Settings.Secret),"token"));}
        catch(Exception){throw new IOException("无法在当前 Windows 账户读取 Token，请重新配置。");}
    }
    internal void Save(int mode,int days,string model,string replacement,bool formulas=true,bool tables=true){
        var cfg=new Options{Mode=mode,Days=days,Model=model,Formulas=formulas,Tables=tables,Secret=replacement==null?Settings.Secret:replacement==""?"":Convert.ToBase64String(Seal(Encoding.UTF8.GetBytes(replacement),"token"))};
        ModelSettings.Store(config,cfg);Settings=cfg;Damaged=false;
    }
    internal int Prune(bool clear){
        int count=0;if(!Directory.Exists(cache))return count;
        foreach(var file in new DirectoryInfo(cache).EnumerateFiles("*.layout")){
            if(clear||Settings.Days==0||file.LastWriteTimeUtc<=DateTime.UtcNow.AddDays(-Settings.Days))file.Delete();else count++;
        }return count;
    }
    internal string Key(List<PaperPage> pages){
        using(var sha=SHA256.Create()){
            var ids=pages.Select(p=>p.Number+":"+Convert.ToBase64String(sha.ComputeHash(p.Image)));
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes("layout4:"+Settings.Model+":"+Settings.Formulas+":"+Settings.Tables+":"+string.Join(";",ids)))).Replace("-","");
        }
    }
    static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=32*1024*1024};}
    internal bool Write(string id,List<PaperPage> pages){
        if(Settings.Days==0)return true;
        string path=Path.Combine(cache,id+".layout"),temp=path+"."+Guid.NewGuid().ToString("N")+".layout";
        try{
            Directory.CreateDirectory(cache);
            var data=pages.Select(p=>p.Miner?p.Blocks:null).ToArray();
            File.WriteAllBytes(temp,Seal(Encoding.UTF8.GetBytes(Json().Serialize(data)),id));
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);return true;
        }catch(Exception){return false;}
        finally{try{if(File.Exists(temp))File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    internal List<PaperPage> Read(string id,List<PaperPage> input){
        if(Settings.Days==0)return null;
        try{
            var f=new FileInfo(Path.Combine(cache,id+".layout"));
            if(!f.Exists||f.LastWriteTimeUtc<=DateTime.UtcNow.AddDays(-Settings.Days)||f.Length>100*1024*1024)return null;
            var stored=Json().Deserialize<List<PaperBlock>[]>(Encoding.UTF8.GetString(Open(File.ReadAllBytes(f.FullName),id)));
            if(stored.Length!=input.Count)return null;
            return input.Select((p,i)=>{var copy=p.Clone();if(stored[i]!=null){copy.Miner=true;copy.Uncertain=true;copy.Blocks=stored[i];
                // Older layout4 entries did not distinguish code from citations. Only
                // recover citations with a recognizable author, title and year.
                foreach(var b in copy.Blocks.Where(b=>b.Kind=="正文"&&b.Keep&&!b.Exclude&&PaperReference.StartsEntry(b.Raw)&&PaperReference.Parse(b.Raw)!=null)){
                    b.Kind="参考文献";b.Keep=false;
                }
            }return copy;}).ToList();
        }catch(Exception){return null;}
    }
}
}
