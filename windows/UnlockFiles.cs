using System;
using System.IO;
using System.Linq;

// Preserve both existing formats. A matched .release and .plrestore can be
// opened by older clients, and the current owner can select either file.
internal static class UnlockFiles {
 internal static string Companion(string file){
   if(file==null)return null;
   string ext=Path.GetExtension(file);
   if(String.Equals(ext,".release",StringComparison.OrdinalIgnoreCase))return Path.ChangeExtension(file,".plrestore");
   if(String.Equals(ext,".plrestore",StringComparison.OrdinalIgnoreCase))return Path.ChangeExtension(file,".release");
   return null;
 }
 internal static string BesideKey(Pact p,string keyFile){
   if(String.IsNullOrEmpty(keyFile))return null;
   // Look only for the historical default names beside the selected key.
   // The 8-character prefix is a hint, never an identity check.
   string dir=Path.GetDirectoryName(Path.GetFullPath(keyFile)),id=p.id.Substring(0,8);
   var paths=new[]{Path.Combine(dir,"Keep-"+id+".plrestore"),Path.Combine(dir,id+".plrestore"),
     Path.ChangeExtension(keyFile,".plrestore")};
   string found=null;
   foreach(string path in paths.Distinct(StringComparer.OrdinalIgnoreCase)){
     if(!File.Exists(path))continue;
     try{
       if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)continue;
       string text=SignedLeague.ReadText(path);
       RecoveryParts.Verify(p,text,null);
       if(found!=null&&found!=text)return null;
       found=text;
     }catch(Exception){/* A stale or malformed neighbor is never a substitute for the original. */}
   }
   return found;
 }
 internal static string Save(Pact p,string secret,string archive,string destination){
   SignedLeague.Require(String.Equals(Path.GetExtension(destination),".plrestore",StringComparison.OrdinalIgnoreCase),
     "请保留 .plrestore 后缀。");
   string path=Path.GetFullPath(destination),token=Companion(path);
   string binding=RecoveryParts.Verify(p,archive,null);
   // Verify the signing key and both original policies before publishing
   // any output. Never replace the keeper's only copy or a sibling file.
   string proof=p.Sign(secret,true);
   p.VerifyText(proof,true);
   SignedLeague.Require(!File.Exists(path)&&!Directory.Exists(path)&&!Directory.Exists(token),
     "目标已存在，请换一个新文件名。");
   bool reuse=File.Exists(token);
   if(reuse)SignedLeague.Require(p.ValidToken(token,true),"同名许可不属于本次委托，请换一个新文件名。");
   string dir=Path.GetDirectoryName(path);
   string temp=Path.Combine(dir,"."+Guid.NewGuid().ToString("N")+".tmp"),signature=temp+".sig";
   try{
     if(!reuse){
       Pact.Save(signature,proof);
       p.Verify(signature,true);
     }
     Pact.Save(temp,archive);
     RecoveryParts.Verify(p,SignedLeague.ReadText(temp),binding);
     File.Move(temp,path);
     if(!reuse)File.Move(signature,token);
     p.Verify(token,true);
     SignedLeague.Require(SignedLeague.ReadText(path)==archive,"恢复包回读失败，请勿发送，换一个目录重新导出。");
     return token;
   }finally{
     if(File.Exists(temp))File.Delete(temp);
     if(File.Exists(signature))File.Delete(signature);
   }
 }
 // No deployment or elevation. Validate the entire delivery before caching
 // either half. An existing valid approval is retained on duplicate imports.
 internal static void Import(League g,SignedProtection flow,string token,string recovery){
   var p=g.record;
   p.RequireCurrent();
   p.Verify(token,true);
   string archive=SignedLeague.ReadText(recovery);
   SignedLeague.Require(flow.Started,"本次委托没有提交签名策略。");
   flow.ValidateBundle(archive,true);
   g.Prepare(true,token);
   flow.CacheText(archive,true);
   flow.ReadBundle(flow.RecoveryFile,true);
 }
}

static partial class FriendUnlock {
 // Non-secret UI metadata only. Reopen and validate the protected record
 // on every transfer, even if the user selected a backup .pkey manually.
 internal static View OriginalKeeper(Pact p){
   if(p==null||p.label!=League.Title||p.pub==null)return null;
   var me=DeviceProfile.Load();
   if(me==null||!me.enabled)return null;
   var matches=List().Where(x=>x.raw==p.Request(true)&&x.hasKey&&x.phase!="revoked"&&
     x.phase!="released"&&me.contacts.ContainsKey(x.link)&&me.contacts[x.link].peer==x.peer).ToArray();
   return matches.Length==1?matches[0]:null;
 }
 static string OfflineSlot(Pact p){return SignedLeague.Digest(DevicePackets.Utf.GetBytes(p.Request(true)));}
 internal static void KeepOffline(Pact p,string archive){
   RecoveryParts.Verify(p,archive,null);
   DeviceVault.Custody<State>(s=>{
     s.offline[OfflineSlot(p)]=archive;
     return true;
   });
 }
 internal static string SavedArchive(Pact p){
   if(p.label!=League.Title||p.pub==null||!Directory.Exists(DeviceVault.Folder))return null;
   var state=DeviceVault.Custody<State>(s=>false);
   var matches=state.managed.Values.Where(k=>k.raw==p.Request(true)&&k.archive!=null&&k.phase!="released")
     .Select(k=>k.archive).Distinct().ToList();
   string offline;
   if(state.offline.TryGetValue(OfflineSlot(p),out offline)&&!matches.Contains(offline))matches.Add(offline);
   if(matches.Count!=1)return null;
   RecoveryParts.Verify(p,matches[0],null);
   return matches[0];
 }
 static Keeper ConfirmKeeper(State s,DeviceProfile me,View item,out Pact p,out string secret){
   Keeper k;
   if(!s.managed.TryGetValue(Slot(me,item.peer,item.id),out k)||k.link!=item.link||k.peer!=item.peer||
      k.raw!=item.raw||k.key==null||k.phase=="released")throw new InvalidDataException("委托已变化，请重新核对。");
   p=Pact.FriendText(k.key,out secret);
   Require(p.label==League.Title&&p.id==item.id&&p.Request(true)==k.raw);
   return k;
 }
 internal static string ReadRecovery(View item,string path){
   var me=Profile();
   Pact p;string secret;
   var k=ConfirmKeeper(DeviceVault.Custody<State>(s=>false),me,item,out p,out secret);
   RecoveryParts.Verify(p,k.archive,k.policy);
   if(path!=null){
     Pact.Save(path,k.archive);
     Require(SignedLeague.ReadText(path)==k.archive);
   }
   return SignedLeague.OpenRestore(p,k.archive,k.archive.Split('\n')[1].Split('|')[3]).Pin;
 }
 internal static string ExportSigned(View item,string path){
   var me=Profile();
   Pact p;string secret;
   var k=ConfirmKeeper(DeviceVault.Custody<State>(s=>false),me,item,out p,out secret);
   RecoveryParts.Verify(p,k.archive,k.policy);
   return UnlockFiles.Save(p,secret,k.archive,path);
 }
 // A guard can already have been applied by Windows even though the
 // "locked" notification is still pending. Explicit custodian approval
 // may send the original pair in this interval. Never infer approval.
 internal static void GiveSigned(View item,string archive=null){
   var me=Profile();
   PairedContact c;
   if(!me.enabled||!me.contacts.TryGetValue(item.link,out c)||c.peer!=item.peer)
     throw new InvalidDataException("原设备未连接，请恢复原配对或选择离线导出。");
   DeviceVault.Custody<State>(s=>{
     Pact p;string secret;
     var k=ConfirmKeeper(s,me,item,out p,out secret);
     SignedLeague.Require(k.phase=="waiting"||k.phase=="locked"||k.phase=="sent"&&k.retry<=DevicePackets.Now,
       "正在向原设备发送。请保持联网，稍后再查看。");
     if(k.archive!=null&&archive!=null)Require(k.archive==archive);
     string text=k.archive??archive;
     string binding=RecoveryParts.Verify(p,text,k.policy);
     if(k.signing!=null){
       string owner=SignedLeague.AcceptRequest(p,k.signing.request,SignedLeague.LocalTag(p));
       SignedLeague.OpenRestore(p,text,owner);
     }
     k.policy=binding;
     k.archive=text;
     k.signing=null;
     QueueGrant(me,c,k,p,p.Sign(secret,true));
     return true;
   });
   Wake();
 }
}
