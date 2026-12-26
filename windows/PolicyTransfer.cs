using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

// These are inner messages of the existing v2 authenticated envelope.
// Only the public PactWD2 request and the approved v1 guard travel here.
// A v2 recovery and a release still require the separate unlock action.
internal static class PolicyWire {
 internal static bool Handles(string type){
   return type=="wdac-request"||type=="wdac-status"||type=="wdac-guard";
 }
 static void Check(bool ok){SignedLeague.Require(ok,"签名申请或防护包消息无效。");}
 internal static string Validate(Map data){
   Check(data!=null&&data.ContainsKey("type")&&data["type"] is string&&data.ContainsKey("raw")&&
     data["raw"] is string&&data.ContainsKey("serial"));
   string type=(string)data["type"],raw=(string)data["raw"];
   Check(Handles(type)&&data["serial"] is int&&(int)data["serial"]>0&&raw!=null&&raw.Length<=180);
   var a=raw.Split('|');Guid id;
   Check(a.Length==4&&a[0]=="PactWD2"&&DevicePackets.PactId(a[1])&&
     Guid.TryParseExact(a[2],"D",out id)&&id.ToString("D")==a[2]&&DevicePackets.HexDigest(a[3]));
   if(type=="wdac-request")Check(data.Count==3);
   else if(type=="wdac-status"){
     Check(data.Count==4&&data.ContainsKey("status")&&new[]{"review","declined","saved","windows"}.Contains(data["status"] as string));
   }else{
     Check(data.Count==7&&data.ContainsKey("part")&&data.ContainsKey("count")&&data.ContainsKey("text")&&
       data["text"] is string&&data.ContainsKey("digest")&&data["digest"] is string);
     RecoveryParts.ValidateChunk(data,false);
     string text=(string)data["text"];
     Check(!text.Contains("Pact1-key|")&&!text.Contains("PactRestore2")&&!text.Contains("|recovery|"));
   }
   return a[1];
 }
 internal static Map Message(string raw,int serial,string status=null){
   var data=new Map{{"raw",raw},{"serial",serial},{"type",status==null?"wdac-request":"wdac-status"}};
   if(status!=null)data["status"]=status;
   Validate(data);
   return data;
 }
 internal static IEnumerable<Map> Guard(SignedLeague.Bundle guard,string request,int serial){
   Check(!guard.Recovery&&guard.Text.StartsWith(request+"|",StringComparison.Ordinal)&&
     guard.Text.Split('|').Length==12&&guard.Text.Split('|')[7]=="lock");
   string text=guard.Text,digest=SignedLeague.Digest(DevicePackets.Utf.GetBytes(text));
   int size=RecoveryParts.Size,count=(text.Length+size-1)/size;
   for(int i=0;i<count;i++){
     var part=new Map{{"type","wdac-guard"},{"raw",request},{"serial",serial},{"digest",digest},
       {"count",count},{"part",i},{"text",text.Substring(i*size,Math.Min(size,text.Length-i*size))}};
     Validate(part);
     yield return part;
   }
 }
}

static partial class FriendUnlock {
 // Private to the encrypted custody store. The browser gets only the status.
 sealed class PolicyMail {
   public string request,phase;
   public int serial;
   public long expires;
   public bool approved;
   public List<Map> packets;
   public RecoveryParts partial;
   [ScriptIgnore] public string Status {
     get{return expires<=DevicePackets.Now&&phase!="saved"&&phase!="declined"&&phase!="windows"&&phase!="invalid"?"expired":phase;}
   }
   internal void Queue(DeviceProfile me,PairedContact c,string next,IEnumerable<Map> messages){
     using(var key=DevicePackets.Import(me.key))
     using(var signer=new ECDsaCng(key)){
       signer.HashAlgorithm=CngAlgorithm.Sha256;
       packets=messages.Select(m=>DevicePackets.SealPolicy(me,c,signer,m)).ToList();
     }
     phase=next;expires=Convert.ToInt64(packets[0]["expires"]);
   }
   internal void Reply(DeviceProfile me,PairedContact c,string status){
     Queue(me,c,status,new[]{PolicyWire.Message(request,serial,status)});
   }
 }
 static PairedContact Custodian(DeviceProfile me,Pact p){
   return me.contacts.Values.SingleOrDefault(c=>me.IsKeeper(p,c));
 }
 internal static string PolicyStatus(Pact p,out string alias){
   alias=null;
   if(p.export!=""||p.label!=League.Title)return null;
   try{
     var me=DeviceProfile.Load();
     var c=me==null?null:Custodian(me,p);
     if(c==null)return "unlinked";
     alias=c.alias;
     if(!me.enabled)return "paused";
     var s=DeviceVault.Custody<State>(state=>false);
     Owner o;
     if(!s.owners.TryGetValue(p.id,out o)||o.signing==null||o.peer!=c.peer||o.link!=c.id||o.raw!=p.Request(true))return null;
     return o.signing.Status;
   }catch(Exception){return "unavailable";}
 }
 internal static void RequestPolicy(League g,SignedProtection flow){
   var p=g.record;
   var me=Profile();
   var c=Custodian(me,p);
   SignedLeague.Require(c!=null&&p.export==""&&p.Received(false)!=null,"找不到本次委托的原保管设备。请检查配对或改用离线签名。");
   SignedLeague.Require(me.enabled,"请等待设备自动恢复连接。");
   g.Prepare(false,p.Received(false));
   string request=flow.Request();
   using(Pact.Changes()){
     flow.Authorize(false);
     SignedLeague.Require(!flow.Started&&!File.Exists(flow.GuardFile),"已有防护包或正在部署，请核对本次委托。");
     if(!File.Exists(flow.RequestFile))Pact.Save(flow.RequestFile,request);
     SignedLeague.Require(SignedLeague.ReadText(flow.RequestFile)==request,"本机的签名请求与委托不符。");
     var current=Profile();
     PairedContact confirmed;
     Require(current.id==me.id&&current.enabled&&current.contacts.TryGetValue(c.id,out confirmed)&&
       confirmed.peer==c.peer&&current.IsKeeper(p,confirmed));
     DeviceVault.Custody<State>(s=>{
       Owner o;
       if(!s.owners.TryGetValue(p.id,out o))
         s.owners[p.id]=o=new Owner{raw=p.Request(true),peer=c.peer,link=c.id,phase="preparing"};
       Require(o.raw==p.Request(true)&&o.peer==c.peer&&o.policy==null&&o.grant==null&&o.phase!="released");
       int serial=o.signing==null?1:checked(o.signing.serial+1);
       o.link=c.id;
       var mail=o.signing=new PolicyMail{request=request,serial=serial};
       mail.Queue(me,c,"queued",new[]{PolicyWire.Message(request,serial)});
       return true;
     });
   }
   Wake();
 }
 static bool CanSign(Keeper k){
   return k.key!=null&&(k.phase=="waiting"||k.phase=="locked"&&k.policy==null);
 }
 static Keeper CurrentKeeper(State s,DeviceProfile me,PairedContact c,View row){
   var k=s.managed[Slot(me,c.peer,row.id)];
   Require(me.enabled&&c.peer==row.peer&&k.link==row.link&&k.raw==row.raw&&CanSign(k));
   SignedLeague.Require(k.signing!=null&&k.signing.serial==row.serial&&k.signing.Status==row.signing,
     "申请已更新，请重新核对本次委托。");
   return k;
 }
 internal static Pact OnlineSigningKey(View row,out string secret,out string request){
   var me=Profile();var c=me.contacts[row.link];
   var k=CurrentKeeper(DeviceVault.Custody<State>(s=>false),me,c,row);
   Require(row.signing=="review"&&!k.signing.approved);
   var p=Pact.FriendText(k.key,out secret);
   Require(p.label==League.Title&&p.Request(true)==k.raw);
   request=k.signing.request;
   SignedLeague.AcceptRequest(p,request,SignedLeague.LocalTag(p));
   return p;
 }
 internal static void DeclinePolicy(View row){
   var me=Profile();var c=me.contacts[row.link];
   DeviceVault.Custody<State>(s=>{
     var k=CurrentKeeper(s,me,c,row);
     Require(k.signing.Status=="review"&&!k.signing.approved);
     k.signing.Reply(me,c,"declined");
     return true;
   });
   Wake();
 }
 // Persist the paired recovery and all sealed guard fragments atomically.
 // Re-sending always uses the previously approved pair, never a new signer.
 internal static void ReturnPolicy(View row,string approvedArchive=null){
   var me=Profile();var c=me.contacts[row.link];
   DeviceVault.Custody<State>(s=>{
     var k=CurrentKeeper(s,me,c,row);
     var mail=k.signing;
     Require(approvedArchive!=null?mail.Status=="review"&&!mail.approved:mail.approved&&k.archive!=null);
     var p=Description(k.raw);
     string tag=SignedLeague.AcceptRequest(p,mail.request,SignedLeague.LocalTag(p));
     var restore=SignedLeague.OpenRestore(p,approvedArchive??k.archive,tag);
     Require(restore.SignerTag==SignedLeague.LocalTag(p));
     k.archive=restore.Text;
     mail.approved=true;
     mail.Queue(me,c,"returning",PolicyWire.Guard(restore.Original,mail.request,mail.serial));
     return true;
   });
   Wake();
 }
 static bool KeeperRequest(DeviceProfile me,PairedContact c,string id,string request,int serial){
   bool changed=false;
   DeviceVault.Custody<State>(s=>{
     Keeper k;
     if(!s.managed.TryGetValue(Slot(me,c.peer,id),out k)||k.link!=c.id||k.peer!=c.peer||!CanSign(k))return false;
     var p=Description(k.raw);
     if(p.id!=id||p.label!=League.Title)return false;
     SignedLeague.AcceptRequest(p,request,SignedLeague.LocalTag(p));
     var old=k.signing;
     if(old!=null&&(old.request!=request||old.serial>=serial))return false;
     // A retry can request the SAME handoff. It cannot replace the signed
     // pair or authorize a new signing operation without the keeper.
     var mail=k.signing=new PolicyMail{request=request,serial=serial,approved=old!=null&&old.approved&&k.archive!=null};
     mail.Reply(me,c,"review");
     return changed=true;
   });
   return changed;
 }
 static bool GuardReceipt(DeviceProfile me,PairedContact c,string id,string raw,int serial){
   bool changed=false;
   DeviceVault.Custody<State>(s=>{
     Keeper k;
     if(!s.managed.TryGetValue(Slot(me,c.peer,id),out k)||k.link!=c.id||k.peer!=c.peer)return false;
     var mail=k.signing;
     if(mail==null||!mail.approved||mail.serial!=serial||mail.request!=raw||mail.phase=="saved")return false;
     mail.phase="saved";mail.packets=null;
     return changed=true;
   });
   return changed;
 }
 static bool ReceivePolicy(DeviceProfile me,PairedContact c,Map data){
   string id=PolicyWire.Validate(data),raw=(string)data["raw"],type=(string)data["type"];
   int serial=(int)data["serial"];
   if(!me.enabled)return false;
   if(type=="wdac-request")return KeeperRequest(me,c,id,raw,serial);
   if(type=="wdac-status"&&(string)data["status"]=="saved")return GuardReceipt(me,c,id,raw,serial);
   bool game;
   var pact=Local(id,out game);
   if(!game||pact==null||!me.IsKeeper(pact,c)||File.Exists(pact.file+".done"))return false;
   var g=League.Load(pact.file);
   return AcceptPolicyReply(me,c,g,new SignedProtection(g),data);
 }
 internal static bool AcceptPolicyReply(DeviceProfile me,PairedContact c,League g,SignedProtection flow,Map data){
   string id=PolicyWire.Validate(data),request=(string)data["raw"];
   int serial=(int)data["serial"];
   var p=g.record;
   if(!me.enabled||p.id!=id||p.export!=""||!me.IsKeeper(p,c)||p.Received(false)==null||
     flow.Started||flow.HasPermit||!File.Exists(flow.RequestFile)||SignedLeague.ReadText(flow.RequestFile)!=request)return false;
   bool changed=false;
   DeviceVault.Custody<State>(s=>{
     Owner o;
     if(!s.owners.TryGetValue(p.id,out o)||o.peer!=c.peer||o.link!=c.id||o.raw!=p.Request(true)||o.phase=="released")return false;
     var mail=o.signing;
     if(mail==null||mail.serial!=serial||mail.request!=request||mail.phase=="declined"||mail.phase=="windows"||mail.phase=="invalid")return false;
     if((string)data["type"]=="wdac-status"){
       if(mail.phase!="queued"&&mail.phase!="sent"&&mail.phase!="review")return false;
       string status=(string)data["status"];
       if(status=="saved"||mail.phase==status)return false;
       mail.phase=status;mail.packets=null;
       return changed=true;
     }
     Require((string)data["type"]=="wdac-guard");
     if(mail.phase=="saved"&&File.Exists(flow.GuardFile)){
       // A lost delivery receipt can be re-sent without re-importing.
       if((int)data["part"]!=0||SignedLeague.Digest(SignedLeague.Read(flow.GuardFile))!=(string)data["digest"])return false;
       mail.Reply(me,c,"saved");
       return true;
     }
     if(mail.partial==null)mail.partial=new RecoveryParts();
     string guard=mail.partial.AddGuard(data);
     if(guard==null){mail.phase="receiving";mail.packets=null;return true;}
     // Revalidate the signed request, packet and original delegation in the
     // same local critical section as the write. Never invoke UAC or deploy.
     flow.CacheText(guard,false,request);
     mail.partial=null;
     mail.Reply(me,c,"saved");
     return changed=true;
   });
   return changed;
 }
 // Called only after device authentication, for a permanently invalid guard.
 // Keep the receipt and original request. A new attempt gets a new serial.
 internal static bool RejectGuard(DeviceProfile me,PairedContact c,Map data){
   if((string)data["type"]!="wdac-guard")return false;
   string id;
   try{id=PolicyWire.Validate(data);}catch(InvalidDataException){return false;}
   bool game;
   var p=Local(id,out game);
   if(!game||p==null||!me.enabled||!me.IsKeeper(p,c)||File.Exists(SignedLeague.Receipt(p)))return false;
   bool changed=false;
   DeviceVault.Custody<State>(s=>{
     Owner o;
     if(!s.owners.TryGetValue(id,out o)||o.peer!=c.peer||o.link!=c.id||o.raw!=p.Request(true)||o.phase=="released")return false;
     var mail=o.signing;
     if(mail==null||mail.request!=(string)data["raw"]||mail.serial!=(int)data["serial"]||
       !(mail.phase=="queued"||mail.phase=="sent"||mail.phase=="review"||mail.phase=="receiving"))return false;
     mail.partial=null;mail.packets=null;mail.phase="invalid";
     return changed=true;
   });
   return changed;
 }
 static bool PolicyOutgoing(State s,DeviceProfile me,Dictionary<string,PairedContact> active,List<Map> result){
   bool changed=false;
   foreach(var item in s.managed){
     var k=item.Value;
     if(k.signing==null||!item.Key.StartsWith(me.id+"/",StringComparison.Ordinal))continue;
     PairedContact c;
     if(!CanSign(k)||!me.contacts.TryGetValue(k.link,out c)||c.peer!=k.peer){
       k.signing=null;changed=true;continue;
     }
     if(active.ContainsKey(k.link))changed|=CollectPolicy(k.signing,result);
   }
   foreach(var item in s.owners){
     var o=item.Value;
     if(o.signing==null)continue;
     PairedContact c;
     if(!me.contacts.TryGetValue(o.link,out c)||c.peer!=o.peer){
       o.signing=null;changed=true;continue;
     }
     if(!active.ContainsKey(o.link))continue;
     try{
       bool game;
       var p=Local(item.Key,out game);
       if(p==null||!game||!me.IsKeeper(p,c)||o.raw!=p.Request(true)||File.Exists(p.file+".done")){
         o.signing=null;changed=true;continue;
       }
       if(o.signing.phase=="queued"&&File.Exists(SignedLeague.Receipt(p))){
         o.signing=null;changed=true;continue;
       }
       changed|=CollectPolicy(o.signing,result);
     }catch(Exception){continue;} // An unavailable target must not block other outboxes.
   }
   return changed;
 }
 static bool CollectPolicy(PolicyMail mail,List<Map> result){
   if(mail.packets==null||mail.packets.Count==0)return false;
   if(mail.expires<=DevicePackets.Now){mail.packets=null;return true;}
   result.AddRange(mail.packets.Take(6));
   return false;
 }
 static bool PolicySent(State state,string packetId){
   foreach(var m in state.owners.Values.Select(o=>o.signing).Concat(state.managed.Values.Select(k=>k.signing))){
     if(m==null||m.packets==null||m.packets.RemoveAll(p=>(string)p["id"]==packetId)==0)continue;
     if(m.packets.Count>0)Wake();
     else{
       m.packets=null;
       if(m.phase=="queued")m.phase="sent";
       else if(m.phase=="returning")m.phase="returned";
     }
     return true;
   }
   return false;
 }
}
