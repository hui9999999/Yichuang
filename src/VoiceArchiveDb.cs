using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Yichuang {
// The DB only indexes timestamps and opaque row IDs. Never put searchable plaintext on disk.
internal sealed class VoiceSession {
    public long Id,Duration;
    public string Title{get;set;}
    public string Preview{get;set;}
    public string Source,Languages,Recognizer,Model,Notes,NotesModel;
    public bool Star,Closed;
    public int Count,Marks;
    internal VoiceSession Copy(){return (VoiceSession)MemberwiseClone();}
    [ScriptIgnore] public string Info{get{return new DateTime(Id,DateTimeKind.Utc).ToLocalTime().ToString("yyyy/MM/dd  HH:mm")+"   ·   "+SpeechLine.Clock(Duration)+"   ·   "+Count+" 句"+(Closed?"":"   ·   中断恢复");}}
    [ScriptIgnore] public string Description{get{return Source+"   ·   "+Languages;}}
    [ScriptIgnore] public string Badge{get{return (Star?"★  ":"")+(Marks>0?Marks+" 个重点":"");}}
    internal static bool Has(string text,string q){return !string.IsNullOrEmpty(text)&&text.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0;}
}
internal sealed class VoiceEntry {
    public long Id,Start,End;
    public string Raw,Prepared,Role,Target,Other,Translation,Problem,Style;
    public bool Transcript,Marked,WordReview;
    public VoiceEntry(){}
    internal VoiceEntry(SpeechLine x){
        Id=x.ArchiveKey;Start=x.Start;End=x.End;Raw=x.Raw;Prepared=x.Prepared;Role=x.Role;Target=x.Target;Other=x.Other;
        WordReview=x.WordSource!=null;Translation=x.Translation;Problem=x.Problem;Style=x.SpeechStyle;Transcript=x.Transcript;Marked=x.Marked;
    }
    internal SpeechLine Line(){return new SpeechLine{WordSource=WordReview?ShortWords.Token(Raw):null,ArchiveKey=Id,Start=Start,End=End,Raw=Raw,Prepared=Prepared,Role=Role,Target=Target,Other=Other,
        Translation=Translation,Problem=Problem??(!Transcript&&Translation==null?"中断时尚未译完":null),SpeechStyle=Style,Transcript=Transcript,Marked=Marked};}
    internal bool Matches(string q){return VoiceSession.Has(Raw,q)||VoiceSession.Has(Prepared,q)||VoiceSession.Has(Translation,q);}
}
internal sealed class VoicePage {
    internal readonly List<VoiceSession> Items=new List<VoiceSession>();
    internal bool More;
    internal int Damaged;
}
internal sealed class VoiceDb : IDisposable {
    const string Lib="winsqlite3.dll";
    const int Row=100,Done=101;
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int sqlite3_open16(string name,out IntPtr handle);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib)] static extern int sqlite3_close(IntPtr handle);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib)] static extern int sqlite3_busy_timeout(IntPtr handle,int ms);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int sqlite3_prepare16_v2(IntPtr handle,string sql,int length,out IntPtr statement,IntPtr tail);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib)] static extern int sqlite3_bind_int64(IntPtr stmt,int i,long value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib)] static extern int sqlite3_bind_blob(IntPtr stmt,int i,byte[] data,int length,IntPtr destroy);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib)] static extern int sqlite3_step(IntPtr stmt);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib)] static extern int sqlite3_finalize(IntPtr stmt);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib)] static extern IntPtr sqlite3_column_blob(IntPtr stmt,int i);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib)] static extern int sqlite3_column_bytes(IntPtr stmt,int i);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib)] static extern long sqlite3_column_int64(IntPtr stmt,int i);
    IntPtr db;
    readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=16777216};
    internal VoiceDb(string file){
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        try{
            bool first=!File.Exists(file);
            Check(sqlite3_open16(file,out db));Check(sqlite3_busy_timeout(db,3000));
            if(first)Exec("PRAGMA auto_vacuum=INCREMENTAL");
            Exec("PRAGMA journal_mode=WAL"); // Long encrypted searches must not block live saves.
            Exec("PRAGMA foreign_keys=ON");Exec("PRAGMA secure_delete=ON");
            Exec("CREATE TABLE IF NOT EXISTS sessions(id INTEGER PRIMARY KEY, data BLOB NOT NULL)");
            Exec("CREATE TABLE IF NOT EXISTS lines(session INTEGER REFERENCES sessions(id) ON DELETE CASCADE, seq INTEGER, data BLOB NOT NULL, PRIMARY KEY(session,seq))");
        }catch{Dispose();throw;}
    }
    public void Dispose(){if(db!=IntPtr.Zero){sqlite3_close(db);db=IntPtr.Zero;}}
    static void Check(int rc){if(rc!=0)throw new IOException("语音历史数据库操作失败（"+rc+"），请检查磁盘空间和访问权限。");}
    void Query(string sql,Func<IntPtr,bool> next,params object[] args){
        IntPtr stmt;Check(sqlite3_prepare16_v2(db,sql,-1,out stmt,IntPtr.Zero));
        try{
            for(int i=0;i<args.Length;i++){
                var bytes=args[i] as byte[];
                Check(bytes==null?sqlite3_bind_int64(stmt,i+1,Convert.ToInt64(args[i])):sqlite3_bind_blob(stmt,i+1,bytes,bytes.Length,new IntPtr(-1)));
            }
            int result;while((result=sqlite3_step(stmt))==Row)if(next!=null&&!next(stmt))return;
            if(result!=Done)Check(result);
        }finally{sqlite3_finalize(stmt);}
    }
    void Exec(string sql,params object[] args){Query(sql,null,args);}
    void Transaction(Action f){Exec("BEGIN IMMEDIATE");try{f();Exec("COMMIT");}catch{try{Exec("ROLLBACK");}catch(Exception){}throw;}}
    byte[] Seal(object value,long session){return ProtectedData.Protect(Encoding.UTF8.GetBytes(json.Serialize(value)),BitConverter.GetBytes(session),DataProtectionScope.CurrentUser);}
    T Read<T>(IntPtr stmt,long id){
        int n=sqlite3_column_bytes(stmt,1);if(n<1||n>33554432)throw new InvalidDataException("历史数据不完整。");
        var bytes=new byte[n];Marshal.Copy(sqlite3_column_blob(stmt,1),bytes,0,n);
        return json.Deserialize<T>(Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes,BitConverter.GetBytes(id),DataProtectionScope.CurrentUser)));
    }
    internal VoiceSession Header(long id){
        VoiceSession h=null;Query("SELECT id,data FROM sessions WHERE id=?",s=>{h=Read<VoiceSession>(s,id);return false;},id);return h;
    }
    internal void Save(VoiceSession h,IEnumerable<VoiceEntry> rows,bool create){
        var meta=Seal(h,h.Id);var batch=rows.Select(x=>new{Key=x.Id,Value=Seal(x,h.Id)}).ToArray();
        Transaction(()=>{
            if(create)Exec("INSERT OR IGNORE INTO sessions(id,data) VALUES(?,?)",h.Id,meta);
            else if(Header(h.Id)==null)throw new IOException("这场会话已被删除或已过期。");
            Exec("UPDATE sessions SET data=? WHERE id=?",meta,h.Id);
            foreach(var x in batch)Exec("INSERT OR REPLACE INTO lines(session,seq,data) VALUES(?,?,?)",h.Id,x.Key,x.Value);
        });
    }
    internal List<SpeechLine> Lines(long id,CancellationToken ct=default(CancellationToken)){
        var rows=new List<SpeechLine>();
        Query("SELECT seq,data FROM lines WHERE session=? ORDER BY seq",s=>{ct.ThrowIfCancellationRequested();rows.Add(Read<VoiceEntry>(s,id).Line());return true;},id);
        return rows.OrderBy(x=>x.Start).ToList();
    }
    bool Find(long id,string q,CancellationToken ct){
        bool hit=false;Query("SELECT seq,data FROM lines WHERE session=?",s=>{ct.ThrowIfCancellationRequested();hit=Read<VoiceEntry>(s,id).Matches(q);return !hit;},id);return hit;
    }
    internal VoicePage Search(string q,int filter,int skip,int limit,long exclude,CancellationToken ct){
        var page=new VoicePage();
        Query("SELECT id,data FROM sessions WHERE id<>? ORDER BY id DESC",s=>{
            ct.ThrowIfCancellationRequested();long id=sqlite3_column_int64(s,0);
            try{
                var h=Read<VoiceSession>(s,id);
                if(h==null||h.Id!=id)throw new InvalidDataException();
                if(filter==1&&!h.Star||filter==2&&h.Marks==0)return true;
                if(q!=""&&!VoiceSession.Has(h.Title,q)&&!VoiceSession.Has(h.Notes,q)&&!VoiceSession.Has(h.Description,q)&&!Find(id,q,ct))return true;
                if(skip>0){skip--;return true;}
                if(page.Items.Count==limit){page.More=true;return false;}
                page.Items.Add(h);
            }catch(OperationCanceledException){throw;}catch(CryptographicException){page.Damaged++;}catch(InvalidDataException){page.Damaged++;}catch(ArgumentException){page.Damaged++;}
            return true;
        },exclude);return page;
    }
    internal int Count(){int n=0;Query("SELECT count(*) FROM sessions",s=>{n=(int)sqlite3_column_int64(s,0);return false;});return n;}
    internal void Delete(long id){Exec("DELETE FROM sessions WHERE id=?",id);}
    internal void Clear(long exclude){Exec("DELETE FROM sessions WHERE id<>?",exclude);Exec("VACUUM");}
    internal void Expire(int days,long exclude){
        if(days<=0)return;
        var ids=new List<long>();
        Query("SELECT id,data FROM sessions WHERE id<? AND id<>?",s=>{
            long id=sqlite3_column_int64(s,0);
            try{var h=Read<VoiceSession>(s,id);if(h!=null&&h.Id==id&&!h.Star)ids.Add(id);}catch(CryptographicException){}catch(InvalidDataException){}catch(ArgumentException){}
            return true;
        },DateTime.UtcNow.AddDays(-days).Ticks,exclude);
        if(ids.Count>0){
            Transaction(()=>{foreach(long id in ids)Delete(id);});
            try{Exec("PRAGMA incremental_vacuum(64)");Exec("PRAGMA wal_checkpoint(PASSIVE)");}catch(Exception){}
        }
    }
}
}
