using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Yichuang {
public partial class Desktop {
    public class HistoryVersion {
        public string Value, Model, Style, Kind;
    }
    public class HistoryEntry {
        public string Id=Guid.NewGuid().ToString("N"), Raw, Language, Origin;
        public long UtcTicks;
        public bool Star;
        public List<HistoryVersion> Versions=new List<HistoryVersion>();
        public void Add(string value,string model,string style,string kind){
            Versions.RemoveAll(v=>v.Kind==kind && v.Style==style && v.Model==model);
            Versions.Insert(0,new HistoryVersion{Value=value,Model=model,Style=style,Kind=kind});
            UtcTicks=DateTime.UtcNow.Ticks;
        }
    }
    // One encrypted file per translation. Editing a sentence never rewrites the entire archive.
    sealed class HistoryStore {
        readonly string folder;
        readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=int.MaxValue};
        public HistoryStore(string path){folder=path;}
        public string PathFor(string id){return Path.Combine(folder,Guid.ParseExact(id,"N").ToString("N")+".bin");}
        public void Write(HistoryEntry item){
            var data=ProtectedData.Protect(Encoding.UTF8.GetBytes(json.Serialize(item)),null,DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(folder);
            string path=PathFor(item.Id),temp=path+".tmp";
            try{
                File.WriteAllBytes(temp,data);
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        public void Delete(HistoryEntry item){if(Directory.Exists(folder))File.Delete(PathFor(item.Id));}
        public void Clear(){
            if(!Directory.Exists(folder))return;
            foreach(string path in Directory.GetFiles(folder,"*.bin*")){
                Guid id;string name=Path.GetFileName(path);
                if(Guid.TryParseExact(name.Split('.')[0],"N",out id)&&(path==PathFor(id.ToString("N"))||path==PathFor(id.ToString("N"))+".tmp"))File.Delete(path);
            }
        }
        public IEnumerable<HistoryEntry> Read(Action failed){
            if(!Directory.Exists(folder))yield break;
            foreach(var path in Directory.GetFiles(folder,"*.bin")){
                HistoryEntry item;
                try{
                    byte[] plain=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
                    item=json.Deserialize<HistoryEntry>(Encoding.UTF8.GetString(plain));
                    if(PathFor(item.Id)!=path||string.IsNullOrEmpty(item.Raw)||!Engine.Languages.Contains(item.Language)||!item.Versions.Any(v=>v.Kind=="初译")||item.Versions.Any(v=>string.IsNullOrWhiteSpace(v.Value))||item.UtcTicks<=0||item.UtcTicks>DateTime.MaxValue.Ticks)throw new InvalidDataException();
                }catch{failed();continue;}
                yield return item;
            }
        }
    }
    static readonly string[] retentionNames={"不保存","仅本次运行","保存 7 天","保存 30 天","永久保存"};
    readonly List<HistoryEntry> memory=new List<HistoryEntry>();
    readonly DispatcherTimer settle=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(850)};
    readonly DispatcherTimer expiry=new DispatcherTimer{Interval=TimeSpan.FromMinutes(15)};
    HistoryStore store;
    int retention;bool protectFavorites;
    string editId;
    HistoryEntry draft;
    static int RetentionOf(Preferences p){return p.Retention>=0&&p.Retention<retentionNames.Length?p.Retention:(p.Keep?1:0);}
    void SetupHistory(Preferences p,bool testing){
        store=new HistoryStore(testing?Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")):Path.Combine(Bridge.Folder,"History"));
        retention=RetentionOf(p);
        // Do not silently extend an existing user's 7/30-day storage policy.
        var protect=Get<CheckBox>("ProtectFavorites");
        protectFavorites=p.ProtectFavorites??(retention!=2&&retention!=3);
        protect.IsChecked=protectFavorites;
        protect.Click+=(s,e)=>{
            bool next=protect.IsChecked==true;
            if(!next&&!ConfirmDialog("恢复收藏保存期限","已超出历史保存期限的收藏将一起删除。","确认更改",destructive:true)||!SavePreference(pref=>pref.ProtectFavorites=next)){
                protect.IsChecked=protectFavorites;return;
            }
            protectFavorites=next;RetentionHint();ExpireHistory();SearchHistory();
        };
        var box=Get<ComboBox>("Retention");box.ItemsSource=retentionNames;box.SelectedIndex=retention;PrepareMenu(box);
        box.SelectionChanged+=(o,e)=>RetentionHint();RetentionHint();
        settle.Tick+=(o,e)=>CommitDraft();
        expiry.Tick+=(o,e)=>{if(ExpireHistory())RefreshHistory();};expiry.Start();
        if(retention>=2){
            try{
                bool failed=false;memory.AddRange(store.Read(()=>failed=true).OrderByDescending(h=>h.UtcTicks));ExpireHistory();
                if(failed)Status("部分历史记录无法解密，已保留原文件。",false);
            }catch(Exception ex){HistoryError(ex);}
        }
        SetupHistoryPage();
    }
    void RetentionHint(){
        int next=Get<ComboBox>("Retention").SelectedIndex;
        Get<CheckBox>("ProtectFavorites").Visibility=next==2||next==3?Visibility.Visible:Visibility.Collapsed;
        Label("RetentionHint",next>=2?"使用当前 Windows 账户在本机加密保存。"+(next==4?"":protectFavorites?"收藏仅在手动删除或清空时移除。":"收藏也遵循保存期限。") :next==1?"文本、划词和截图译文仅保留在内存中，退出译窗后清除。":"不记录新的常规翻译。语音会话单独设置。");
    }
    bool ConfirmRetention(int next){
        if(next==retention)return true;
        if(retention>=2&&next<2 || next==0&&memory.Count>0)
            return ConfirmDialog("更改历史保存方式",next==0?"将删除常规翻译历史及其收藏，不影响语音会话。":"将删除磁盘上的翻译历史，已加载的记录仅保留到本次退出。","确认更改",destructive:true);
        if(next>=2&&retention==1&&memory.Count>0)return ConfirmDialog("加密保存历史","将把本次运行的历史一起加密保存到本机。","继续保存");
        if(next>=2&&next<4&&retention>=2&&(retention>next))return ConfirmDialog("缩短保存期限",protectFavorites?"超出新期限的普通记录将被删除，收藏保留。":"超出新期限的记录和收藏将被删除。","确认更改",destructive:true);
        return true;
    }
    void ApplyRetention(int next){
        if(next==retention)return;
        if(retention>=2&&next<2)store.Clear();
        if(next>=2&&retention<2)foreach(var h in memory)store.Write(h);
        retention=next;
        if(next==0){memory.Clear();editId=null;DiscardDraft();}
        ExpireHistory();SearchHistory();
    }
    bool ExpireHistory(){
        if(retention!=2&&retention!=3)return false;
        long before=DateTime.UtcNow.AddDays(retention==2?-7:-30).Ticks;
        var expired=memory.Where(h=>h.UtcTicks<before&&!(protectFavorites&&h.Star)).ToArray();
        foreach(var h in expired){try{store.Delete(h);}catch(Exception ex){HistoryError(ex);continue;}memory.Remove(h);}
        return expired.Length>0;
    }
    void HistoryError(Exception ex){Status("历史记录操作失败："+ex.Message,false);}
    void RefreshHistory(){if(Get<RadioButton>("Nav4").IsChecked==true)SearchHistory();}
    void Record(HistoryEntry h){
        memory.RemoveAll(x=>x.Id==h.Id);memory.Insert(0,h);
        if(retention>=2)try{store.Write(h);}catch(Exception ex){HistoryError(ex);}
        RefreshHistory();
    }
    void DiscardDraft(){settle.Stop();draft=null;}
    void CommitDraft(){
        var h=draft;DiscardDraft();if(h!=null&&retention!=0)Record(h);
    }
    void EndEdit(){CommitDraft();editId=null;}
    string Remember(string raw,string value,string lang,string model,string style,string origin,bool preview=false){
        if(retention==0||string.IsNullOrWhiteSpace(value))return null;
        bool editor=origin=="文本";
        var prior=editor?memory.FirstOrDefault(x=>x.Id==editId):null;
        var h=new HistoryEntry{Raw=raw,Language=lang,Origin=origin};
        if(prior!=null&&prior.Language==lang&&(!prior.Star||prior.Raw==raw)){
            h.Id=prior.Id;h.Star=prior.Star;h.Origin=prior.Origin;
            if(prior.Raw==raw)h.Versions.AddRange(prior.Versions);
        }
        h.Add(value,model,style,"初译");
        if(editor){DiscardDraft();editId=h.Id;}
        if(preview){draft=h;settle.Start();}else Record(h);
        return h.Id;
    }
    void AddVersion(string id,string raw,string value,string model,string style,string kind){
        if(id==null||retention==0)return;
        if(draft!=null&&draft.Id==id)CommitDraft();
        var h=memory.FirstOrDefault(x=>x.Id==id&&x.Raw==raw);
        if(h==null)return;
        h.Add(value,model,style,kind);Record(h);
    }
}
}
