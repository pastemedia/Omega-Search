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
var examples=new[]{"invocie","invoie","invooice","invoxce","INVOICE","orange"};
var records=examples.Select(n=>new Entry(n+".pdf","D",0,0)).ToArray();
var fuzzy=Search.Match(records,f with {Query="invoice",Fuzzy=true},null,default);
if(fuzzy.Count!=5||fuzzy[0].Name!="INVOICE.pdf")throw new Exception("typo ranking "+string.Join(",",fuzzy.Select(x=>x.Name)));
var benchmark=Stopwatch.StartNew();
var near=Search.Match(data,f with{Query="fiel12345",Fuzzy=true},null,default);
Console.WriteLine($"Fuzzy returned {near.Count} in {benchmark.ElapsedMilliseconds} ms");
if(!near.Any(x=>x.Name=="file12345.jpg"))throw new Exception("transposition");
var sample=Directory.CreateTempSubdirectory();
try{
    string location=sample.FullName;
    var same=new List<Entry>();
    foreach(string name in new[]{"A","B","C"}){
        string path=Path.Combine(location,name);
        File.WriteAllText(path,name=="C"?"beta":"book");
        same.Add(new Entry(path,location,4,0));
    }
    var copies=await Duplicates.Find(same,default);
    if(copies.Count!=2||copies.Contains(same.Last()))throw new Exception("duplicate grouping");
    byte[] image=File.ReadAllBytes("../OmegaSearch/brand.png");
    string cdr=Path.Combine(location,"art.cdr");
    using(var zip=System.IO.Compression.ZipFile.Open(cdr,System.IO.Compression.ZipArchiveMode.Create)){
        using var entry=zip.CreateEntry("metadata/thumbnails/thumbnail.png").Open();
        entry.Write(image);
    }
    string ind=Path.Combine(location,"art.indd");
    File.WriteAllText(ind,"<xmpGImg:image>"+Convert.ToBase64String(image)+"</xmpGImg:image>");
    string eps=Path.Combine(location,"art.eps");
    byte[] header=new byte[32];BitConverter.GetBytes(0xC6D3D0C5u).CopyTo(header,0);
    BitConverter.GetBytes(32).CopyTo(header,20);BitConverter.GetBytes(image.Length).CopyTo(header,24);
    File.WriteAllBytes(eps,[..header,..image]);
    string psd=Path.Combine(location,"art.psd");
    byte[] ps=new byte[74];
    "8BPS"u8.CopyTo(ps);"8BIM"u8.CopyTo(ps.AsSpan(34));ps[38]=4;ps[39]=12;
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ps.AsSpan(30),40+image.Length);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ps.AsSpan(42),28+image.Length);
    ps[49]=1;
    File.WriteAllBytes(psd,[..ps,..image]);
    foreach(string path in new[]{cdr,ind,eps,psd})
        {var unpacked=Design.Extract(path);if(unpacked?.SequenceEqual(image)!=true)throw new Exception(path+" size "+unpacked?.Length+" expected "+image.Length+" header "+Convert.ToHexString(File.ReadAllBytes(path).AsSpan(0,64)));}
    if(!Design.IsPdf("fixtures/sample.pdf"))throw new Exception("PDF recognition");
    Console.WriteLine("Duplicate hashing, embedded preview structures and PDF signature passed");
}finally{sample.Delete(true);}
foreach (string path in args){if(!Documents.Read(path).Contains("sample invoice 23456"))throw new Exception(path);Console.WriteLine("Passed "+path);}
static class VolumeService{public static string Volume(string p)=>"";public static bool Allowed(string p)=>false;public static long Query(string p,Action<string>? v=null)=>0;}
static class Ocr {
 public static bool Candidate(string path)=>false;
 public static Task<string> Read(string path,CancellationToken token)=>throw new PlatformNotSupportedException();
}
