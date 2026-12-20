global using System;
global using System.IO;
global using System.Linq;
global using System.Collections.Generic;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Runtime.InteropServices;
global using System.Text;
using System.ServiceProcess;
using System.IO.Pipes;
using Microsoft.Win32.SafeHandles;
using System.Security.Principal;

// Privileged volume operations return directory references only. Names and
// contents are resolved in the interactive user's process.
sealed class VolumeService:ServiceBase {
    const string Pipe="OmegaSearch.Volume.1";
    readonly CancellationTokenSource stop=new();
    public VolumeService(){ServiceName="OmegaSearch";}
    protected override void OnStop()=>stop.Cancel();
    protected override void OnStart(string[] args)=>Task.Run(async ()=>{
        while(!stop.IsCancellationRequested) {
            try {
                var acl=new PipeSecurity();
                acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),PipeAccessRights.FullControl,System.Security.AccessControl.AccessControlType.Allow));
                acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid,null),PipeAccessRights.ReadWrite|PipeAccessRights.Synchronize,System.Security.AccessControl.AccessControlType.Allow));
                using var p=NamedPipeServerStreamAcl.Create(Pipe,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,65536,acl);
                await p.WaitForConnectionAsync(stop.Token);
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                timeout.CancelAfter(TimeSpan.FromMinutes(2));
                using var reg=timeout.Token.Register(p.Dispose);
                int letter=p.ReadByte(), mode=p.ReadByte();
                if(letter<'A'||letter>'Z'||letter=='C')continue;
                string root=(char)letter+@":\";
                var drive=new DriveInfo(root);
                if(drive.DriveType is not (DriveType.Fixed or DriveType.Removable)||drive.DriveFormat!="NTFS"||!Allowed(root))continue;
                using var h=CreateFileW(@"\\.\"+root[..2],0x80000000,7,0,3,0,0);
                using var writer=new BinaryWriter(p);
                byte[] buf=new byte[65536],input=new byte[24];
                if(!DeviceIoControl(h,0x900f4,null,0,buf,buf.Length,out int n,0)||n<24)continue;
                writer.Write(BitConverter.ToInt64(buf,16));
                if(mode!=1)continue;
                BitConverter.GetBytes(long.MaxValue).CopyTo(input,16);
                while(DeviceIoControl(h,0x900b3,input,24,buf,buf.Length,out n,0)){
                    Array.Copy(buf,input,8);
                    for(int i=8;i<n;){
                        int size=BitConverter.ToInt32(buf,i);
                        if(size<60||i+size>n||BitConverter.ToInt16(buf,i+4)!=2)throw new InvalidDataException();
                        if((BitConverter.ToInt32(buf,i+52)&0x410)==16)writer.Write(BitConverter.ToInt64(buf,i+8));
                        i+=size;
                    }
                }
                if(Marshal.GetLastWin32Error()==38)writer.Write(0L);
            } catch {await Task.Delay(250);}
        }
    });
    [DllImport("kernel32",CharSet=CharSet.Unicode)]static extern bool GetVolumeNameForVolumeMountPointW(string path,StringBuilder name,int size);
    public static string Volume(string path){
        var b=new StringBuilder(128);
        return GetVolumeNameForVolumeMountPointW(path,b,128)?b.ToString():"";
    }
    public static bool Allowed(string path)=>Volume(path) is {Length:>0} id && id!=Volume(@"C:\");
    [DllImport("kernel32",CharSet=CharSet.Unicode)]static extern SafeFileHandle CreateFileW(string name,uint access,int share,nint security,int disposition,int flags,nint template);
    [DllImport("kernel32",SetLastError=true)]static extern bool DeviceIoControl(SafeFileHandle h,int code,byte[]? input,int length,byte[] output,int capacity,out int count,nint overlapped);
    [DllImport("kernel32")]static extern SafeFileHandle OpenFileById(SafeFileHandle volume,byte[] id,int access,int share,nint security,int flags);
    [DllImport("kernel32",CharSet=CharSet.Unicode)]static extern int GetFinalPathNameByHandleW(SafeFileHandle file,StringBuilder name,int size,int flags);
    public static long Query(string root,Action<string>? visit=null){
        using var p=new NamedPipeClientStream(".",Pipe,PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Anonymous);
        p.Connect(600);
        p.Write([(byte)root[0],(byte)(visit==null?0:1)]);
        using var reader=new BinaryReader(p);
        long cursor=reader.ReadInt64();
        if(visit==null)return cursor;
        using var h=CreateFileW(root,0,7,0,3,0x2000000,0);
        byte[] id=new byte[24];id[0]=24;
        var path=new StringBuilder(32768);
        int count=0;
        while(reader.ReadInt64() is long key && key!=0){
            BitConverter.GetBytes(key).CopyTo(id,8);
            using var dir=OpenFileById(h,id,1,7,0,0x2000000);
            if(dir.IsInvalid)continue;
            int len=GetFinalPathNameByHandleW(dir,path,32768,0);
            if(len>4&&len<32768&&path.ToString(4,3).Equals(root,StringComparison.OrdinalIgnoreCase)){
                visit(path.ToString(4,len-4));count++;
            }
        }
        if(count==0)throw new IOException();
        return cursor;
    }
}
