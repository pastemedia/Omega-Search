using Microsoft.Data.Sqlite;
using System.Collections.Concurrent;

sealed class Entry(string path,string root,long size,long ticks){
    public string Path {get;}=path;
    public string Root {get;}=root;
    public long Size {get;}=size;
    public long Ticks {get;}=ticks;
    internal int Generation;
    internal readonly int NameOffset=path.Length-System.IO.Path.GetFileName(path.AsSpan()).Length;
    public string Name=>Path[NameOffset..];
    public string Extension=>System.IO.Path.GetExtension(Path).TrimStart('.');
    public DateTime Modified=>new DateTime(Ticks,DateTimeKind.Utc).ToLocalTime();
    public string DisplaySize=>Size>=1048576?$"{Size/1048576d:N1} MB":$"{Math.Ceiling(Size/1024d):N0} KB";
}
static class Catalog {
    public static readonly string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OmegaSearch");
    static readonly string connection=new SqliteConnectionStringBuilder{DataSource=Path.Combine(Home,"files.db")}.ToString();
    public static volatile Entry[] Items=[];
    public static volatile string[] Roots=[];
    public static volatile string Status="Opening index…";
    public static volatile bool Pause;
    static readonly Dictionary<string,Entry> files=new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string,byte> dirty=new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string,FileSystemWatcher> watchers=new();
    static readonly Dictionary<string,long> cursors=new();
    static readonly Dictionary<string,string> volumes=new();
    public static volatile bool Rebuild;
    static SqliteConnection db=null!;
    static SqliteCommand Cmd(string sql,params object[] args){
        var c=db.CreateCommand();c.CommandText=sql;
        for(int i=0;i<args.Length;i++)c.Parameters.AddWithValue("$"+i,args[i]);
        return c;
    }
    static void Exec(string sql,params object[] args){using var c=Cmd(sql,args);c.ExecuteNonQuery();}
    [DllImport("shell32")]static extern int SHGetKnownFolderPath(ref Guid id,int flags,nint token,out nint result);
    public static string Known(string id){
        Guid guid=new(id);
        if(SHGetKnownFolderPath(ref guid,0,0,out var p)!=0)return "";
        try{return Marshal.PtrToStringUni(p)??"";}finally{Marshal.FreeCoTaskMem(p);}
    }
    public static string Desktop=>Known("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
    public static string Downloads=>Known("374DE290-123F-4565-9164-39C4925E467B");
    static IEnumerable<string> Locations(){
        foreach(string folder in new[]{Desktop,Downloads}.Distinct(StringComparer.OrdinalIgnoreCase))
            if(folder.Length>3&&Path.IsPathFullyQualified(folder)&&!folder.StartsWith(@"\\")&&Directory.Exists(folder))yield return Path.TrimEndingDirectorySeparator(folder);
        foreach(var d in DriveInfo.GetDrives()){
            bool ok=false;
            try{ok=d.Name[0]!='C'&&d.DriveType is (DriveType.Fixed or DriveType.Removable)&&d.IsReady&&VolumeService.Allowed(d.Name);}catch{}
            if(ok)yield return d.Name;
        }
    }
    public static bool Under(string path,string root) =>
        root.Length>0 && path.Length>root.Length &&
        (root[^1]=='\\'||path[root.Length]=='\\') &&
        path.StartsWith(root,StringComparison.OrdinalIgnoreCase);
    static string? Owner(string path){
        foreach(var root in Roots) if(Under(path,root))return root;
        return null;
    }
    static bool Safe(FileAttributes a)=>(a&(FileAttributes.Offline|FileAttributes.System))==0 &&
        ((a&FileAttributes.ReparsePoint)==0||((int)a&0x80000)!=0);
    static void Watch(string root){
        if(watchers.ContainsKey(root))return;
        try{
            var w=new FileSystemWatcher(root){IncludeSubdirectories=true,InternalBufferSize=65536,NotifyFilter=NotifyFilters.DirectoryName|NotifyFilters.FileName|NotifyFilters.Size|NotifyFilters.LastWrite|NotifyFilters.Security};
            w.Created+=Changed;w.Deleted+=Changed;w.Changed+=Changed;
            w.Renamed+=(_,e)=>{dirty[e.OldFullPath]=1;dirty[e.FullPath]=1;};
            w.Error+=(_,_)=>Rebuild=true;
            w.EnableRaisingEvents=true;watchers[root]=w;
        }catch{}
    }
    static void Changed(object sender,FileSystemEventArgs e)=>dirty[e.FullPath]=1;
    static void Remove(string path){
        if(!files.Remove(path))return;
        Exec("DELETE FROM docs WHERE rowid=(SELECT rowid FROM files WHERE path=$0)",path);
        Exec("DELETE FROM files WHERE path=$0",path);
    }
    static SqliteCommand? insert;
    static int generation;
    public static volatile bool Recognize=File.Exists(Path.Combine(Home,"ocr"));
    public static volatile bool QueueOcr;
    static int State(string path,long size)=>Recognize&&size is >0 and <=67108864&&Ocr.Candidate(path)?2:1;
    static void Add(FileInfo f,string root){
        if(!Safe(f.Attributes)||((f.Attributes&FileAttributes.ReparsePoint)!=0&&f.LinkTarget!=null)||Owner(f.FullName)!=root)return;
        long size=f.Length,ticks=f.LastWriteTimeUtc.Ticks;
        if(files.TryGetValue(f.FullName,out var old)){
            if(old.Path==f.FullName&&old.Root==root&&old.Size==size&&old.Ticks==ticks){old.Generation=generation;return;}
            Remove(old.Path);
        }
        var e=new Entry(f.FullName,root,size,ticks){Generation=generation};
        if(insert==null){
            insert=Cmd("INSERT INTO files VALUES($0,$1,$2,$3,$4)","","",0L,0L,0);
            insert.Prepare();
        }
        var args=insert.Parameters;
        args[0].Value=e.Path;args[1].Value=root;args[2].Value=e.Size;
        args[3].Value=e.Ticks;args[4].Value=Documents.Eligible(e)?0:State(e.Path,e.Size);
        insert.ExecuteNonQuery();
        files[e.Path]=e;
    }
    static void Scan(string root){
        Status="Indexing "+root;
        generation++;int scanned=0;
        var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Visit(string dir,bool recurse){
            if(!visited.Add(dir))return;
            try{
                var d=new DirectoryInfo(dir);
                if(dir!=root&&(((d.Attributes&FileAttributes.ReparsePoint)!=0&&d.LinkTarget!=null)||!Safe(d.Attributes)||Owner(dir)!=root||Roots.Contains(dir,StringComparer.OrdinalIgnoreCase)))return;
                foreach(var f in d.EnumerateFileSystemInfos()){
                    try{
                        if(!Safe(f.Attributes)||((f.Attributes&FileAttributes.ReparsePoint)!=0&&f.LinkTarget!=null))continue;
                        if(f is FileInfo file){
                            Add(file,root);scanned++;
                            if(scanned%10000==0){
                                Exec("COMMIT; BEGIN");Status=$"Indexing {root}  ·  {files.Count:N0} files";
                                if(scanned%100000==0||scanned==10000)Items=files.Values.ToArray();
                            }
                        }else if(recurse)Visit(f.FullName,true);
                    }catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        Exec("BEGIN");
        bool fast=false;
        if(root.Length==3){
            try{cursors[root]=VolumeService.Query(root,p=>Visit(p,false));fast=true;}
            catch(Exception ex) when(ex is IOException or TimeoutException or UnauthorizedAccessException){visited.Clear();}
        }
        Visit(root,!fast);
        foreach(var e in files.Values.Where(e=>e.Root==root&&e.Generation!=generation).ToArray())Remove(e.Path);
        Exec("COMMIT");Items=files.Values.ToArray();
    }
    static void Refresh(bool all){
        var current=Locations().ToArray();
        foreach(var r in watchers.Keys.Except(current).ToArray()){watchers[r].Dispose();watchers.Remove(r);cursors.Remove(r);}
        var changed=!current.SequenceEqual(Roots);
        Roots=current;
        if(!all&&!changed&&current.All(r=>volumes.GetValueOrDefault(r)==VolumeService.Volume(Path.GetPathRoot(r)!)))return;
        var stale=files.Values.Where(e=>!current.Contains(e.Root)).ToArray();
        Exec("BEGIN");
        foreach(var e in stale)Remove(e.Path);
        Exec("COMMIT");
        if(stale.Length>0)Items=files.Values.ToArray();
        foreach(var r in current){
            Watch(r);
            var id=VolumeService.Volume(Path.GetPathRoot(r)!);
            if(all||changed||volumes.GetValueOrDefault(r)!=id){volumes[r]=id;Scan(r);}
        }
    }
    static void Updates(){
        if(dirty.IsEmpty)return;
        var rescan=new HashSet<string>();
        Exec("BEGIN");
        foreach(string p in dirty.Keys){
            if(!dirty.TryRemove(p,out _)||Owner(p) is not string root)continue;
            if(rescan.Contains(root))continue;
            try{
                if(File.Exists(p)){
                    Remove(p);Add(new FileInfo(p),root);
                }else if(Directory.Exists(p))rescan.Add(root);
                else if(files.ContainsKey(p))Remove(p);
                else if(!rescan.Contains(root)&&files.Keys.Any(k=>Under(k,p)))rescan.Add(root);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        Exec("COMMIT");
        if(rescan.Count==0)Items=files.Values.ToArray();
        else foreach(var location in rescan) Scan(location);
    }
    public static HashSet<string> Content(string text,CancellationToken token){
        var hits=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var read=new SqliteConnection(connection);read.Open();
        using var c=read.CreateCommand();
        c.CommandText="SELECT path FROM files JOIN docs ON files.rowid=docs.rowid WHERE docs MATCH $q";
        c.Parameters.AddWithValue("$q","\""+text.Replace("\"","\"\"")+"\"*");
        token.ThrowIfCancellationRequested();
        using var rows=c.ExecuteReader();while(rows.Read()){token.ThrowIfCancellationRequested();hits.Add(rows.GetString(0));}
        return hits;
    }
    static void Run(){
        db=new SqliteConnection(connection);db.Open();
        Exec(@"PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;
        CREATE TABLE IF NOT EXISTS files(path TEXT PRIMARY KEY,root TEXT,size INTEGER,ticks INTEGER,done INTEGER);
        CREATE INDEX IF NOT EXISTS pending ON files(done);
        CREATE VIRTUAL TABLE IF NOT EXISTS docs USING fts5(body);");
        Roots=Locations().ToArray();
        using(var c=Cmd("SELECT path,root,size,ticks FROM files"))
        using(var r=c.ExecuteReader())while(r.Read())files[r.GetString(0)]=new(r.GetString(0),r.GetString(1),r.GetInt64(2),r.GetInt64(3));
        Items=files.Values.Where(e=>Owner(e.Path)==e.Root).ToArray();
        Refresh(true);
        DateTime next=DateTime.Now,progress=next,journal=next.AddMinutes(2),full=next.AddHours(4);
        while(true){
            if(Rebuild||DateTime.Now>=next){
                bool all=Rebuild||DateTime.Now>=full;Rebuild=false;
                if(all){
                    full=DateTime.Now.AddHours(4);
                    foreach(var w in watchers.Values)w.Dispose();
                    watchers.Clear();
                }
                Refresh(all);next=DateTime.Now.AddSeconds(4);
            }
            Updates();
            if(DateTime.Now>=journal){
                foreach(var root in cursors.Keys.ToArray()){
                    try{long now=VolumeService.Query(root);
                        if(now!=cursors[root] && (!watchers.TryGetValue(root,out var watch)||!watch.EnableRaisingEvents||now<cursors[root]))Scan(root);
                        else cursors[root]=now;}
                    catch{cursors.Remove(root);}
                }
                journal=DateTime.Now.AddMinutes(2);
            }
            if(Pause){Status="Document indexing paused";Thread.Sleep(700);continue;}
            if(QueueOcr){
                QueueOcr=false;
                if(Recognize)Exec(@"UPDATE files SET done=2 WHERE done=1 AND size BETWEEN 1 AND 67108864 AND
                (path LIKE '%.jpg' OR path LIKE '%.jpeg' OR path LIKE '%.png' OR path LIKE '%.tif' OR path LIKE '%.tiff' OR path LIKE '%.bmp' OR path LIKE '%.pdf')
                AND NOT EXISTS (SELECT 1 FROM docs WHERE docs.rowid=files.rowid)");
            }
            var batch=new List<(long,string)>();
            using(var c=Cmd("SELECT rowid,path FROM files WHERE done=0 LIMIT 16"))
            using(var r=c.ExecuteReader())while(r.Read())batch.Add((r.GetInt64(0),r.GetString(1)));
            if(batch.Count==0&&Recognize){
                using(var c=Cmd("SELECT rowid,path FROM files WHERE done=2 LIMIT 1"))
                using(var r=c.ExecuteReader())if(r.Read())batch.Add((r.GetInt64(0),r.GetString(1)));
                if(batch.Count>0){
                    var (id,source)=batch[0];
                    Status="Recognizing text · "+Path.GetFileName(source);
                    string body="";
                    try{
                        if(Owner(source)!=null&&Safe(File.GetAttributes(source))&&new FileInfo(source).Length<=67108864){
                            using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(3));
                            var read=Task.Run(()=>Ocr.Read(source,cancel.Token));
                            while(!read.IsCompleted){
                                if(Pause||!Recognize||Rebuild)cancel.Cancel();
                                if(DateTime.Now>=next){Updates();next=DateTime.Now.AddSeconds(4);}
                                Thread.Sleep(150);
                            }
                            body=read.GetAwaiter().GetResult();
                        }
                    }catch{}
                    if(Pause||!Recognize||Rebuild)continue;
                    using var check=Cmd("SELECT path FROM files WHERE rowid=$0 AND done=2",id);
                    if((string?)check.ExecuteScalar()!=source)continue;
                    Exec("BEGIN");
                    if(!string.IsNullOrWhiteSpace(body))Exec("INSERT INTO docs(rowid,body) VALUES($0,$1)",id,body);
                    Exec("UPDATE files SET done=3 WHERE rowid=$0",id);Exec("COMMIT");continue;
                }
            }
            if(batch.Count==0){Status="Ready";Thread.Sleep(700);continue;}
            if(DateTime.Now>=progress){
                progress=DateTime.Now.AddSeconds(2);
                using(var c=Cmd("SELECT count(*) FROM files WHERE done=0"))Status=$"Reading documents  ·  {c.ExecuteScalar():N0} remaining";
            }
            var extracted=new List<(long,string)>();
            foreach(var (key,path) in batch){
                if(Pause||Rebuild||DateTime.Now>=next)break;
                string body="";
                try{if(Owner(path)!=null&&Safe(File.GetAttributes(path)))body=Documents.Read(path);}catch{}
                extracted.Add((key,body));
                if(body.Length>500000)break;
            }
            Exec("BEGIN");
            foreach(var (key,body) in extracted){
                if(!string.IsNullOrWhiteSpace(body))Exec("INSERT INTO docs(rowid,body) VALUES($0,$1)",key,body);
                else if(Recognize&&Ocr.Candidate(batch.First(row=>row.Item1==key).Item2)){
                    Exec("UPDATE files SET done=2 WHERE rowid=$0",key);continue;
                }
                Exec("UPDATE files SET done=1 WHERE rowid=$0",key);
            }
            Exec("COMMIT");
        }
    }
    public static void Start(){var worker=new Thread(()=>{
        while(true)try{Run();}catch(Exception ex){
            Status="Index error: "+ex.Message;
            insert?.Dispose();insert=null;db?.Dispose();files.Clear();Thread.Sleep(10000);
        }
    }){IsBackground=true,Priority=ThreadPriority.BelowNormal};worker.SetApartmentState(ApartmentState.STA);worker.Start();}
}
