using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Web.Script.Serialization;

// The original file ID is still needed to undo our ACL. Copies are matched
// separately. A display name, path, package directory or publisher on its own
// must never select a different product for enforcement.
internal sealed class ProgramIdentity {
 public string id,sha256,product,original,publisher;
 public long bytes;
 public int part;
 internal static string Clean(string value){
   return value==null||value.Length>256||value.Any(Char.IsControl)?"":value.Trim();
 }
 internal static bool Same(string left,string right){
   return !String.IsNullOrEmpty(left)&&String.Equals(left,right,StringComparison.OrdinalIgnoreCase);
 }
 internal static ProgramIdentity Capture(string path,string id,int part){
   using(var target=new Target(path,false)){
     if(target.id!=id)throw new IOException("程序已更换，未启用副本拦截。");
     var v=FileVersionInfo.GetVersionInfo(path);
     if(Same(v.ProductName,"PactLock")||Same(v.OriginalFilename,"PactLock.exe"))
       throw new InvalidOperationException("不能给 PactLock 本身设置副本拦截。");
     return new ProgramIdentity{id=id,part=part,bytes=target.Size,sha256=target.Fingerprint(),
       product=Clean(v.ProductName),original=Clean(v.OriginalFilename),publisher=FilePublisher.Read(path)};
   }
 }
 internal bool SameProduct(FileVersionInfo v){
   return Same(original,Clean(v.OriginalFilename))&&Same(product,Clean(v.ProductName));
 }
 internal bool CanUpdate{
   get{return !String.IsNullOrWhiteSpace(publisher)&&!String.IsNullOrWhiteSpace(original)&&!String.IsNullOrWhiteSpace(product);}
 }
 // The generic Tencent login component is shared with unrelated games.
 // It must be inside a League installation even on a content match.
 static bool LeagueFolder(string path,int index){
   var folder=Directory.GetParent(path);
   if(folder==null||folder.Parent==null||!Same(folder.Name,Path.GetDirectoryName(League.Parts[index])))return false;
   string root=folder.Parent.FullName;
   for(int j=0;j<4;j++){
     if(j==index)continue;
     string sibling=Path.Combine(root,League.Parts[j]);
     if(!File.Exists(sibling))return false;
     var v=FileVersionInfo.GetVersionInfo(sibling);
     if(!Same(v.OriginalFilename,Path.GetFileName(sibling))||
       !(v.ProductName??"").StartsWith("League of Legends",StringComparison.OrdinalIgnoreCase))return false;
   }
   return true;
 }
 internal static ProgramIdentity Match(string candidate,IEnumerable<ProgramIdentity> rules){
   using(var target=new Target(candidate,false)){
     var v=FileVersionInfo.GetVersionInfo(target.path);
     if(Same(v.ProductName,"PactLock")||Same(v.OriginalFilename,"PactLock.exe"))return null;
     string hash=null,signer=null;
     foreach(var rule in rules){
       if(rule.part==5&&!LeagueFolder(target.path,5))continue;
       if(rule.bytes==target.Size){
         if(hash==null)hash=target.Fingerprint();
         if(Same(rule.sha256,hash))return rule;
       }
       if(!rule.SameProduct(v))continue;
       if(rule.CanUpdate){
         if(signer==null)signer=FilePublisher.Read(target.path);
         if(String.Equals(rule.publisher,signer,StringComparison.Ordinal))return rule;
       }
       // Unsigned League builds can only match a verified multi-file installation.
       // Never match a generic Client.exe by filename or untrusted version text alone.
       if(rule.part>=0&&rule.part<6&&String.IsNullOrEmpty(rule.publisher)&&LeagueFolder(target.path,rule.part))
         return rule;
     }
   }
   return null;
 }
}

internal static class FilePublisher {
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
 struct FileInfoNative {
   public uint size;
   [MarshalAs(UnmanagedType.LPWStr)] public string path;
   public IntPtr handle,subject;
 }
 [StructLayout(LayoutKind.Sequential)]
 struct TrustData {
   public uint size;
   public IntPtr callbacks,sip;
   public uint ui,revocation,choice;
   public IntPtr file;
   public uint action;
   public IntPtr state,url;
   public uint flags,context;
   public IntPtr signature;
 }
 [DllImport("wintrust.dll",ExactSpelling=true)]
 static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);
 internal static string Read(string path){
   try{
     // Resolve only local, embedded Authenticode signatures. No upload,
     // certificate download or interactive Windows trust prompt.
     using(var cert=new X509Certificate2(X509Certificate.CreateFromSignedFile(path))){
       var info=new FileInfoNative{size=(uint)Marshal.SizeOf(typeof(FileInfoNative)),path=path};
       IntPtr pointer=Marshal.AllocHGlobal((int)info.size);
       try{
         Marshal.StructureToPtr(info,pointer,false);
         var action=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
         var trust=new TrustData{size=(uint)Marshal.SizeOf(typeof(TrustData)),ui=2,choice=1,file=pointer,flags=0x1000};
         if(WinVerifyTrust(new IntPtr(-1),ref action,ref trust)!=0)return "";
         return Convert.ToBase64String(cert.SubjectName.RawData);
       }finally{Marshal.DestroyStructure(pointer,typeof(FileInfoNative));Marshal.FreeHGlobal(pointer);}
     }
   }catch(CryptographicException){return "";}
 }
}

// Keep fingerprints on this computer. Bind them to the local delegation.
// Only a verified active receipt can activate any matching rule.
internal sealed class CopyProfile {
 public string delegation;
 public long since;
 public ProgramIdentity[] rules;
 [ScriptIgnore] internal Pact record;
 const string Suffix=".copies-v1";
 internal static string FileName(Pact pact){return pact.file+Suffix;}
 static byte[] Context(Pact p){return Encoding.UTF8.GetBytes("PactLock/local-copies/v1/"+p.id+"/"+p.pub);}
 internal static CopyProfile Collect(Pact p,League game){
   p.RequireCurrent();
   if(game!=null)game.RequireStandard();
   var result=new CopyProfile{delegation=p.id,record=p,since=DateTime.UtcNow.Ticks,
     rules=game==null?new[]{ProgramIdentity.Capture(p.path,p.id.Substring(32),-1)}:
       League.Parts.Select((name,i)=>ProgramIdentity.Capture(game.PathAt(i),game.ids[i],i)).ToArray()};
   return result;
 }
 internal void Save(){
   string output=FileName(record),tmp=output+"."+Guid.NewGuid().ToString("N")+".tmp";
   var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this));
   try{
     using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
       var data=ProtectedData.Protect(bytes,Context(record),DataProtectionScope.CurrentUser);
       stream.Write(data,0,data.Length);stream.Flush(true);
     }
     if(File.Exists(output))File.Replace(tmp,output,null);else File.Move(tmp,output);
   }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 internal static CopyProfile Load(Pact p,League game){
   p.RequireCurrent();
   if(game!=null)game.RequireStandard();
   p.Verify(p.file+".active",false);
   string file=FileName(p);
   if(new FileInfo(file).Length>65536)throw new InvalidDataException("副本拦截记录过大。");
   var bytes=ProtectedData.Unprotect(File.ReadAllBytes(file),Context(p),DataProtectionScope.CurrentUser);
   var profile=new JavaScriptSerializer().Deserialize<CopyProfile>(Encoding.UTF8.GetString(bytes));
   if(profile==null||profile.since<=0||profile.delegation!=p.id||profile.rules==null||profile.rules.Length!=(game==null?1:League.Parts.Length))
     throw new InvalidDataException("副本拦截记录不匹配。");
   for(int i=0;i<profile.rules.Length;i++){
     var entry=profile.rules[i];
     if(entry==null||entry.part!=(game==null?-1:i)||entry.id!=(game==null?p.id.Substring(32):game.ids[i])||
       entry.sha256==null||entry.sha256.Length!=64||!entry.sha256.All(Uri.IsHexDigit)||entry.bytes<2)
       throw new InvalidDataException("原件身份不匹配。");
   }
   profile.record=p;
   return profile;
 }
 internal bool Active(){
   return File.Exists(record.file+".active")&&!File.Exists(record.file+".done")&&
     !File.Exists(record.file+".cancelled")&&File.Exists(FileName(record));
 }
 internal static List<CopyProfile> Find(out bool failed){
   failed=false;
   var result=new List<CopyProfile>();
   foreach(var dir in new[]{Pact.Store,League.Folder}){
     if(!Directory.Exists(dir))continue;
     foreach(var marker in Directory.GetFiles(dir,"*.pact.active")){
       string path=marker.Substring(0,marker.Length-7);
       if(!File.Exists(path+Suffix)||File.Exists(path+".done")||File.Exists(path+".cancelled"))continue;
       try{
         League game=dir==League.Folder?League.Load(path):null;
         if(game!=null&&!game.Standard)continue;
         var pact=game==null?Pact.Load(path):game.record;
         if(Path.GetFileName(path)!=pact.id+".pact")throw new InvalidDataException();
         result.Add(Load(pact,game));
       }catch(Exception){failed=true;}
     }
   }
   return result;
 }
}
