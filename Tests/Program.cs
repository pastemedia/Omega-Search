global using System.Text;
global using System.Runtime.InteropServices;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
var data=Enumerable.Range(0,1000000).Select(i=>new Entry("/data/file"+i+(i%2==0?".pdf":".jpg"),"D",i,0)).ToArray();
var f=new Filter("file12345",[],["D"],"","","",null,"",false);
Catalog.Pause=false;
void Check(Filter filter,int expected,HashSet<string>? hits=null){
    var clock=Stopwatch.StartNew();
    var actual=Search.Match(data,filter,hits,CancellationToken.None).Count;
    Console.WriteLine($"{actual} matches in {clock.ElapsedMilliseconds} ms");
    if(actual!=expected)throw new Exception();
}
Check(f,11);Check(f,11);Check(f with {Query="",Types=["Images"]},500000);
Check(f with {Extensions="PDF"},5);Check(f with {Roots=[]},0);
Check(f with {Minimum="1"},0);
Check(f with {Query="inside"},1,[data[0].Path]);
var next = f with {Query="file123456"};
if(!Search.CanNarrow(f,next) || Search.CanNarrow(next,f) ||
   Search.CanNarrow(f,next with {Roots=["E"]}) || Search.CanNarrow(f,next with {Inside=true}) ||
   Search.CanNarrow(f,next with {Extensions="jpg"})) throw new Exception("unsafe incremental filter");
var subset=Search.Match(data,f,null,default).ToArray();
var clock2=Stopwatch.StartNew();
var narrowed=Search.Match(subset,next,null,default);
Console.WriteLine($"Narrowed {subset.Length} candidates to {narrowed.Count} in {clock2.Elapsed.TotalMilliseconds:F3} ms");
if(!narrowed.SequenceEqual(Search.Match(data,next,null,default)))throw new Exception("different incremental results");
try{Search.Match(data,f with{Minimum="10",Maximum="1"},null,default);throw new Exception("bad range");}catch(FormatException){}
try{Search.Match(data,f,null,new CancellationToken(true));throw new Exception("no cancellation");}catch(OperationCanceledException){}
Check(f with{Types=["Images","PDF"],Query="FILE12345"},11);
Check(f with{Extensions="*.JPG, .PDF"},11);
Console.WriteLine("Incremental search, ranges, cancellation and compound filters passed");
if(Catalog.Under(@"C:\Users\Me\Desktop2\file", @"C:\Users\Me\Desktop")||!Catalog.Under(@"C:\Users\Me\Downloads\file", @"C:\Users\Me\Downloads"))throw new Exception();
using var db=new SqliteConnection("Data Source=:memory:");db.Open();
using var cmd=db.CreateCommand();cmd.CommandText="create virtual table docs using fts5(body);insert into docs values('Invoice 123');select count(*) from docs where docs match '\"invoice 12\"*'";
if((long)cmd.ExecuteScalar()! !=1)throw new Exception();
Console.WriteLine("Passed");
if(!Catalog.Under(@"D:\files\photo.png",@"d:\")||Catalog.Under(@"C:\secret.jpg",@"C:\Users\Me\Desktop"))throw new Exception("drive scope");
cmd.CommandText="CREATE TABLE files(path TEXT PRIMARY KEY,root TEXT,size INTEGER,ticks INTEGER,done INTEGER)";
cmd.ExecuteNonQuery();
const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
typeof(Catalog).GetField("db",flags)!.SetValue(null,db);
var add=typeof(Catalog).GetMethod("Add",flags)!;
// Preserve the backslash for Catalog's Windows boundary check on Linux.
var temp=Directory.CreateTempSubdirectory();
try {
    string root=Path.Combine(temp.FullName,"library");
    Directory.CreateDirectory(root);
    Catalog.Roots=[root];
    foreach(var path in args){
        string copy=root+@"\"+Path.GetFileName(path);
        File.Copy(path,copy);
        add.Invoke(null,[new FileInfo(copy),root]);
    }
} finally { temp.Delete(true); }
cmd.CommandText="SELECT count(*) FROM files WHERE done=0";
if((long)cmd.ExecuteScalar()! !=args.Length)throw new Exception("prepared insert");
Console.WriteLine("Drive boundaries and index inserts passed");
foreach (string path in args){if(!Documents.Read(path).Contains("sample invoice 23456"))throw new Exception(path);Console.WriteLine("Passed "+path);}
static class VolumeService{public static string Volume(string p)=>"";public static bool Allowed(string p)=>false;public static long Query(string p,Action<string>? v=null)=>0;}
