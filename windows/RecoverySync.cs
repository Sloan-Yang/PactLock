using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using Map=System.Collections.Generic.Dictionary<string,object>;

// A browser can return the keeper's signed approval before the PC finishes
// verifying the first boot. Retrieve the matching archive using that proof.
// This exchange neither declares a completed lock nor grants a new approval.
static partial class FriendUnlock {
 sealed class RecoveryRequest {
   public string policy,proof;
   public long serial,next;
   public Map packet;
   public RecoveryParts partial;
 }
 static void QueueGrant(DeviceProfile me,PairedContact contact,Keeper k,Pact p,string raw){
   p.VerifyText(raw,true);
   using(var priv=DevicePackets.Import(me.key))
   using(var signer=new ECDsaCng(priv)){
     signer.HashAlgorithm=CngAlgorithm.Sha256;
     if(k.policy==null)k.packet=DevicePackets.Seal(me,contact,signer,"grant",raw);
     else{
       k.remaining=RecoveryParts.Split(p,raw,k.archive,k.policy).Select(part=>
         DevicePackets.SealRecovery(me,contact,signer,part)).ToList();
       k.packet=k.remaining[0];k.remaining.RemoveAt(0);
     }
   }
   k.phase="queued";
 }
 // An encrypted request, a receipt, a policy hash, or a pending invitation
 // alone is insufficient. Only an existing signed Pact1-release for this
 // keeper's exact delegated public key can retrieve its pre-signed archive.
 static bool ReturnRecovery(DeviceProfile me,PairedContact c,Map data){
   string id=RecoveryParts.ValidateRequest(data),proof=(string)data["raw"],binding=(string)data["policy"];
   long serial=Convert.ToInt64(data["serial"]);
   if(!me.enabled||serial>DevicePackets.Now+120)return false;
   bool changed=false;
   DeviceVault.Custody<State>(s=>{
     Keeper k;
     if(!s.managed.TryGetValue(Slot(me,c.peer,id),out k)||k.link!=c.id||k.peer!=c.peer||
        k.recoverySerial>=serial||
        !(k.phase=="waiting"||k.phase=="locked"||k.phase=="sent"||k.phase=="queued"))return false;
     var p=Description(k.raw);
     if(p.id!=id||p.label!=League.Title||(k.policy!=null&&k.policy!=binding))return false;
     try{p.VerifyText(proof,true);}
     catch(Exception error){
       // An invalid Pact signature is a permanent rejection. Keep actual
       // key-store or provider failures retryable.
       if(error.GetType()!=typeof(Exception)&&!(error is FormatException))throw;
       throw new InvalidDataException("补取请求中的解锁许可无效。",error);
     }
     if(k.archive==null&&!s.offline.TryGetValue(OfflineSlot(p),out k.archive))return false;
     RecoveryParts.Verify(p,k.archive,binding);
     // Keep the same ciphertext if a duplicate arrives during delivery.
     if(k.phase=="queued"&&k.policy==binding&&k.packet!=null)return false;
     k.policy=binding;
     k.signing=null;
     k.recoverySerial=serial;
     QueueGrant(me,c,k,p,proof);
     return changed=true;
   });
   return changed;
 }
 static bool MayReceive(League g,SignedProtection flow){
   var p=g.record;
   if(p.export!=""||!flow.Started||flow.Restoring||File.Exists(flow.RecoveryFile)||
      File.Exists(p.file+".done")||File.Exists(p.file+".cancelled"))return false;
   p.RequireCurrent();
   p.Verify(File.Exists(g.Marker)?g.Marker:g.Pending,false);
   return true;
 }
 static string Proof(League g,SignedProtection flow){
   var p=g.record;
   if(!MayReceive(g,flow))return null;
   string file=p.Received(true)??g.Permit;
   if(!p.ValidToken(file,true))return null;
   string raw=SignedLeague.ReadText(file);
   p.VerifyText(raw,true);
   return raw;
 }
 static void CollectRecovery(DeviceProfile me,Dictionary<string,PairedContact> active,ECDsaCng signer,List<Map> result){
   if(!me.enabled||me.custody.Count==0)return;
   try{
     var game=League.Current();
     if(game==null||game.record.export!=""||(!File.Exists(game.record.Inbox(true))&&!File.Exists(game.Permit)))return;
     var contact=active.Values.SingleOrDefault(c=>me.IsKeeper(game.record,c));
     if(contact==null)return;
     var packet=RecoveryPacket(me,contact,signer,game,new SignedProtection(game),false);
     if(packet!=null)result.Add(packet);
   }catch(Exception e){
     // A temporarily unavailable record must not stall unrelated mail.
     System.Diagnostics.Trace.TraceWarning("PactLock recovery sync: {0}",e.GetType().Name);
   }
 }
 internal static void RetryRecovery(League game){
   var me=Profile();
   var c=Custodian(me,game.record);
   SignedLeague.Require(me.enabled&&c!=null,"请在原保管设备上打开 PactLock，等待自动同步。也可按 Ctrl+O 导入恢复包。");
   using(var key=DevicePackets.Import(me.key))
   using(var signer=new ECDsaCng(key)){
     signer.HashAlgorithm=CngAlgorithm.Sha256;
     SignedLeague.Require(RecoveryPacket(me,c,signer,game,new SignedProtection(game),true)!=null,
       "这份委托已经更新，请重新查看解锁状态。");
   }
   Wake();
 }
 internal static Map RecoveryPacket(DeviceProfile me,PairedContact c,ECDsaCng signer,League g,SignedProtection flow,bool retry){
   var p=g.record;
   if(!me.enabled||!me.IsKeeper(p,c)||p.Received(false)==null)return null;
   string proof=Proof(g,flow);
   if(proof==null)return null;
   string binding=flow.RecoveryBinding();
   long now=DevicePackets.Now;
   Map packet=null;
   DeviceVault.Custody<State>(s=>{
     Owner o;
     if(!s.owners.TryGetValue(p.id,out o))s.owners[p.id]=o=new Owner{raw=p.Request(true),link=c.id,peer=c.peer};
     Require(o.peer==c.peer&&o.link==c.id&&o.raw==p.Request(true)&&o.phase!="released"&&
       (o.policy==null||o.policy==binding));
     var request=o.recovery;
     if(request!=null){
       Require(request.policy==binding&&request.proof==proof);
       if(request.packet!=null&&Convert.ToInt64(request.packet["expires"])>now){
         packet=request.packet;return false;
       }
       if(retry&&request.serial+10>now)throw new InvalidDataException("刚刚已请求恢复包，请稍后查看。");
       if(!retry&&request.next>now)return false;
     }else request=o.recovery=new RecoveryRequest{proof=proof,policy=binding};
     // A new request always returns a complete archive. Discard any
     // inconsistent or incomplete fragments left by the previous attempt.
     request.partial=null;
     request.serial=now;
     request.next=now+300;
     packet=request.packet=DevicePackets.RequestRecovery(me,c,signer,proof,binding,now);
     return true;
   });
   return packet;
 }
 internal static bool ReceiveRecovery(DeviceProfile me,PairedContact c,League g,SignedProtection flow,Map part){
   var p=g.record;
   if(!me.enabled||!me.IsKeeper(p,c)||p.Received(false)==null)return false;
   if(!MayReceive(g,flow))return false;
   string binding=flow.RecoveryBinding();
   RecoveryParts.Validate(part);
   // An explicit approval from the original keeper can also arrive before
   // the browser response. It must be a valid release for this exact Pact.
   string raw=(string)part["raw"];
   p.VerifyText(raw,true);
   string archive=null;
   bool changed=false;
   DeviceVault.Custody<State>(s=>{
     Owner o;
     if(!s.owners.TryGetValue(p.id,out o))
       s.owners[p.id]=o=new Owner{raw=p.Request(true),link=c.id,peer=c.peer,phase="preparing"};
     if(o.link!=c.id||o.peer!=c.peer||o.raw!=p.Request(true)||o.phase=="released"||
        (o.policy!=null&&o.policy!=binding))return false;
     var request=o.recovery;
     if(request!=null&&request.proof==raw){
       Require(request.policy==binding);
       if(request.partial==null)request.partial=new RecoveryParts();
       archive=request.partial.Add(part);
     }else{
       // A concurrent, separately signed approval must not destroy an
       // existing request's in-flight fragments or replace a saved permit.
       if(o.partial==null)o.partial=new RecoveryParts();
       archive=o.partial.Add(part);
     }
     if(archive!=null)Require(RecoveryParts.Binding(flow.ValidateBundle(archive,true))==binding);
     return changed=true;
   });
   if(archive==null)return changed;
   // Do not hold the custody-store mutex while entering the record lock.
   // The last fragment is not acknowledged until durable, verified storage.
   if(!MayReceive(g,flow))return false;
   using(Pact.Changes()){
     p.RequireCurrent();
     if(p.Received(true)==null&&!p.ValidToken(g.Permit,true))p.Receive(raw,true);
   }
   g.Prepare(true,p.Received(true)??g.Permit);
   flow.CacheText(archive,true);
   Require(flow.ReadBundle(flow.RecoveryFile,true).Text==archive);
   DeviceVault.Custody<State>(s=>{
     Owner o;
     if(!s.owners.TryGetValue(p.id,out o)||o.raw!=p.Request(true)||o.peer!=c.peer||o.link!=c.id)return false;
     o.recovery=null;
     o.partial=null;
     return true;
   });
   return true;
 }
}
