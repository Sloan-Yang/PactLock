using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// CiTool can put a signed policy on the EFI system partition only. Read
// precisely this policy's two Windows locations. Never mount, scan, write,
// or delete files on either volume. A failed read is not evidence of absence.
internal static class PolicyFiles {
 const string EspType="c12a7328-f81f-11d2-ba4b-00a0c93ec93b";
 const string VolumePrefix=@"\\?\Volume";
 const string Unavailable="无法只读核对 EFI 系统分区。请保留原委托和恢复包，由管理员检查系统分区和 Windows 存储服务。";
 const string Conflict="Windows 中的策略文件与本次签发原件不一致。请保留委托和恢复包，由管理员核对。";
 internal static string VolumeRoot(string[] paths){
   string root=null;
   foreach(string path in paths??new string[0]){
     if(String.IsNullOrEmpty(path)||!path.StartsWith(VolumePrefix,StringComparison.OrdinalIgnoreCase))continue;
     Guid volume;
     SignedLeague.Require(path.Length==VolumePrefix.Length+39&&path.EndsWith(@"\",StringComparison.Ordinal)&&
       Guid.TryParseExact(path.Substring(VolumePrefix.Length,38),"B",out volume)&&volume!=Guid.Empty&&root==null,Unavailable);
     root=path;
   }
   SignedLeague.Require(root!=null,Unavailable);
   return root;
 }
 static string SystemPartition(){
   // Use the system ESP reported by Windows, never an ESP on a different
   // disk, a drive letter, a path supplied by a peer, or a temporary mount.
   string root=null;
   try{
     using(var query=new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage",
       "SELECT AccessPaths,GptType FROM MSFT_Partition WHERE IsSystem=TRUE")){
       query.Options.Timeout=TimeSpan.FromSeconds(10);
       using(var parts=query.Get()){
         foreach(ManagementObject part in parts)using(part){
           Guid type;
           SignedLeague.Require(root==null&&Guid.TryParse(part["GptType"] as string,out type)&&type==new Guid(EspType),Unavailable);
           root=VolumeRoot(part["AccessPaths"] as string[]);
         }
       }
     }
   }catch(ManagementException e){throw new InvalidDataException(Unavailable,e);}
   catch(COMException e){throw new InvalidDataException(Unavailable,e);}
   catch(UnauthorizedAccessException e){throw new InvalidDataException(Unavailable,e);}
   SignedLeague.Require(root!=null,Unavailable);
   return root;
 }
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr sa,uint mode,uint flags,IntPtr template);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern uint GetFileAttributes(string path);
 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool GetFileTime(SafeFileHandle file,IntPtr creation,IntPtr access,out long writeTime);

 internal sealed class Image {
   internal readonly byte[] Bytes;
   internal readonly long Time;
   internal Image(byte[] bytes,long ticks){Bytes=bytes;Time=ticks;}
 }
 static Image Read(string baseDir,string file){
   string path=baseDir+@"\CiPolicies\Active\"+file;
   // Read and timestamp the same open file. Use a Win32 handle so legacy
   // .NET Framework path normalization cannot rewrite a volume GUID path.
   const uint read=0x80000000,shareRead=1,openExisting=3,noFollow=0x00200000;
   using(var handle=CreateFile(path,read,shareRead,IntPtr.Zero,openExisting,noFollow,IntPtr.Zero)){
     if(handle.IsInvalid){
       int code=Marshal.GetLastWin32Error();
       if(code==2||code==3){
         uint attrs=GetFileAttributes(baseDir);
         if(attrs!=0xFFFFFFFF&&(attrs&0x10)!=0)return null;
       }
       throw new InvalidDataException("无法读取 Windows 签名策略。请保留原委托并核对系统分区的读取权限。错误码 "+code,
         new Win32Exception(code));
     }
     using(var stream=new FileStream(handle,FileAccess.Read)){
       long write;
       SignedLeague.Require(GetFileTime(handle,IntPtr.Zero,IntPtr.Zero,out write)&&write>0,"无法核对策略文件的写入时间。");
       long length=stream.Length;
       SignedLeague.Require(length>0&&length<=196608,Conflict);
       var bytes=new BinaryReader(stream).ReadBytes((int)length);
       SignedLeague.Require(bytes.Length==length,Conflict);
       return new Image(bytes,DateTime.FromFileTimeUtc(write).Ticks);
     }
   }
 }
 internal static Image Reconcile(Image os,Image efi){
   if(os==null)return efi;
   if(efi==null)return os;
   SignedLeague.Require(os.Bytes.SequenceEqual(efi.Bytes),"Windows 系统目录与 EFI 中的同编号策略内容不同。请保留原委托和恢复包，暂勿重复提交。");
   return os.Time>=efi.Time?os:efi;
 }
 internal static Image Find(string id){
   string file=new Guid(id).ToString("B")+".cip";
   string os=Path.Combine(Environment.SystemDirectory,"CodeIntegrity");
   string efi=SystemPartition()+@"EFI\Microsoft\Boot";
   return Reconcile(Read(os,file),Read(efi,file));
 }
 internal static long Check(Image image,byte[] expected){
   SignedLeague.Require(image!=null,"尚未在 Windows 系统目录或 EFI 系统分区读到本次签名策略。请保留原委托和恢复包，稍后重试核对。");
   SignedLeague.Require(image.Bytes.SequenceEqual(expected),Conflict);
   return image.Time;
 }
}
