using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

// Device profiles and draft identifiers never hold a .pkey. Custody and
// local paths are stored separately from the transferable protocol data.
static class DeviceVault {
 internal const int Limit=4194304;
 internal static string Folder {get{return Path.GetFullPath(Pact.Store)+".devices";}}
 static string Profile {get{return Path.Combine(Folder,"profile.dpapi");}}
 internal static bool Exists {get{return File.Exists(Profile);}}
 internal static DateTime Changed {get{return File.GetLastWriteTimeUtc(Profile);}}
 static readonly UTF8Encoding Utf=new UTF8Encoding(false,true);
 static readonly byte[] Context=Utf.GetBytes("PactLock/Devices/v2");
 static FileStream Guard(){
   Directory.CreateDirectory(Folder);
   // A concurrent sync can be flushing a protected file when a reader
   // arrives. Retry only sharing/lock violations, never permission errors.
   var elapsed=System.Diagnostics.Stopwatch.StartNew();
   for(int attempt=0;;attempt++){
     try{return new FileStream(Path.Combine(Folder,"access.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
     catch(IOException error){
       int code=error.HResult&65535;
       if(elapsed.ElapsedMilliseconds>=2000||(code!=32&&code!=33))throw;
       System.Threading.Thread.Sleep(Math.Min(60,10+attempt*5));
     }
   }
 }
 static byte[] Read(string file){
   if(new FileInfo(file).Length>Limit+4096)throw new InvalidDataException("设备资料过大。");
   return ProtectedData.Unprotect(File.ReadAllBytes(file),Context,DataProtectionScope.CurrentUser);
 }
 static void Replace(string file,byte[] bytes){
   string tmp=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp");
   byte[] encrypted=ProtectedData.Protect(bytes,Context,DataProtectionScope.CurrentUser);
   try{
     using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
       output.Write(encrypted,0,encrypted.Length);
       output.Flush(true);
     }
     if(File.Exists(file))File.Replace(tmp,file,null);
     else File.Move(tmp,file);
   }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 internal static byte[] Load(){
   using(Guard())return File.Exists(Profile)?Read(Profile):Utf.GetBytes("null");
 }
 internal static T Custody<T>(Func<T,bool> edit) where T:class,new(){
   string file=Path.Combine(Folder,"custody.dpapi");
   using(Guard()){
     var serializer=new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=20};
     T state;
     if(File.Exists(file)){
       byte[] plain=Read(file);
       try{state=serializer.Deserialize<T>(Utf.GetString(plain));}
       finally{Array.Clear(plain,0,plain.Length);}
       if(state==null)throw new InvalidDataException("保管记录不可用。");
     }else state=new T();
     if(edit(state)){
       byte[] bytes=Utf.GetBytes(serializer.Serialize(state));
       try{
         if(bytes.Length>Limit)throw new InvalidDataException("保管记录过大。");
         Replace(file,bytes);
       }finally{Array.Clear(bytes,0,bytes.Length);}
     }
     return state;
   }
 }
 static int Version(string json){
   var serializer=new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=20};
   var record=serializer.Deserialize<Dictionary<string,object>>(json);
   if(record==null||!record.ContainsKey("key")||!record.ContainsKey("dh")||!record.ContainsKey("data")||
     !record.ContainsKey("version")||!(record["version"] is int)||json.Contains("Pact1-key|"))
       throw new InvalidDataException("设备资料格式错误。");
   return (int)record["version"];
 }
 internal static bool Save(byte[] request){
   string text=Utf.GetString(request);
   int split=text.IndexOf('\n'),expected;
   if(split<1||split>10||!Int32.TryParse(text.Substring(0,split),out expected)||expected<0)
     throw new InvalidDataException();
   string json=text.Substring(split+1);
   if(Version(json)!=checked(expected+1))throw new InvalidDataException();
   using(Guard()){
     int current=File.Exists(Profile)?Version(Utf.GetString(Read(Profile))):0;
     if(expected!=current)return false; // Do not race another open desktop window.
     Replace(Profile,Utf.GetBytes(json));
     return true;
   }
 }
 static string Owner {get{return Path.Combine(Folder,"owner.dpapi");}}
 internal static void RememberOwner(Pact p,bool game,bool release){
   if(p.IsTrial)return;
   byte[] bytes=Utf.GetBytes(new JavaScriptSerializer().Serialize(new{p.id,p.path,p.label,game,release}));
   using(Guard())Replace(Owner,bytes);
 }
 internal static Pact LastOwner(out bool game,out bool release){
   game=release=false;
   string json;
   using(Guard()){
     if(!File.Exists(Owner))return null;
     json=Utf.GetString(Read(Owner));
   }
   var details=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json);
   game=(bool)details["game"];release=(bool)details["release"];
   string id=(string)details["id"];
   if(!System.Text.RegularExpressions.Regex.IsMatch(id,@"\A[0-9a-fA-F]{56}\z"))return null;
   string file=Path.Combine(game?League.Folder:Pact.Store,id+".pact");
   if(File.Exists(file+".done")||File.Exists(file+".cancelled"))return null;
   if(release){
     if(!File.Exists(file))return null;
     var existing=Pact.Load(file);
     if(existing.id!=id||existing.path!=(string)details["path"]||existing.label!=(string)details["label"]||
        existing.Received(true)!=null)return null;
     existing.RequireCurrent();
     return existing;
   }
   if(File.Exists(file))return null;
   var pending=new Pact{id=id,path=(string)details["path"],label=(string)details["label"],file=file,export=""};
   // An obsolete last-owner pointer is harmless after cancelling or
   // replacing a draft. Never resume another request for the same target.
   using(Guard()){
     string path=Pending(pending);
     return File.Exists(path)&&Utf.GetString(Read(path))==id?pending:null;
   }
 }
 static string Pending(Pact p){
   using(var sha=SHA256.Create()){
     byte[] key=sha.ComputeHash(Utf.GetBytes(p.id.Substring(32)+"\n"+p.label+"\n"+p.path));
     return Path.Combine(Folder,BitConverter.ToString(key).Replace("-","")+".pending");
   }
 }
 internal static void Resume(Pact p,bool fresh=false){
   if(p.IsTrial||p.pub!=null)return;
   using(Guard()){
     string path=Pending(p);
     if(!fresh&&File.Exists(path)){
       string id=Utf.GetString(Read(path));
       if(!System.Text.RegularExpressions.Regex.IsMatch(id,@"\A[0-9a-fA-F]{56}\z")||
          id.Substring(32)!=p.id.Substring(32))throw new InvalidDataException("委托草稿编号不匹配。");
       string file=Path.Combine(Path.GetDirectoryName(p.file),id+".pact");
       if(!File.Exists(file)&&!File.Exists(file+".done")&&!File.Exists(file+".cancelled")){
         p.id=id;p.file=file;return;
       }
     }
     Replace(path,Utf.GetBytes(p.id));
   }
 }
 internal static void RequirePending(Pact p){
   using(Guard()){
     string path=Pending(p);
     if(!File.Exists(path)||Utf.GetString(Read(path))!=p.id)
       throw new Exception("这份委托已被替换，请使用最新的委托。");
   }
 }
 // Superseded invitations can be discarded without sharing any target paths.
 internal static string Drafts(){
   var ids=new List<string>();
   using(Guard()){
     foreach(string path in Directory.GetFiles(Folder,"*.pending")){
       string id=Utf.GetString(Read(path));
       if(System.Text.RegularExpressions.Regex.IsMatch(id,@"\A[0-9a-fA-F]{56}\z"))ids.Add(id);
     }
   }
   return String.Join("\n",ids);
 }
 internal static void ForgetPending(Pact p){
   string path=Pending(p);
   if(File.Exists(path))using(Guard())File.Delete(path);
 }
 internal static void Finish(Pact p){
   if(p.IsTrial)return;
   try{
     using(Guard()){
       string path=Pending(p);
       if(File.Exists(path)&&Utf.GetString(Read(path))==p.id)File.Delete(path);
     }
   }catch(IOException){}catch(UnauthorizedAccessException){}catch(CryptographicException){}
 }
}
