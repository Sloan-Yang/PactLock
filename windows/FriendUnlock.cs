using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The profile exposed to the embedded page contains the device keys only.
// Application keys never leave this DPAPI store except by explicit backup.
static partial class FriendUnlock {
 sealed class State {
   public Dictionary<string,Keeper> managed=new Dictionary<string,Keeper>();
   public Dictionary<string,Owner> owners=new Dictionary<string,Owner>();
   public Dictionary<string,string> offline=new Dictionary<string,string>();
 }
 sealed class Keeper {
   public string link,peer,alias,raw,key,phase;
   public string policy,archive;
   public long retry;
   public long recoverySerial;
   public Map packet;
   public List<Map> remaining;
   public PolicyMail signing;
 }
 sealed class Owner {
   public string link,peer,raw,phase,grant,handled;
   public string watch,answered;
   public string policy,archive;
   public RecoveryParts partial;
   public RecoveryRequest recovery;
   public PolicyMail signing;
   public long refresh;
   public Map packet;
 }
 // Only these non-secret fields may be shown in the window/companion.
 internal sealed class View {
   public string id,label,link,peer,alias,raw,phase,signing;
   public int serial;
   public bool hasKey,needsRecovery,canResend,hasRecovery;
   public long retry,signingExpires;
 }
 internal sealed class Permit {
   internal Pact pact;
   internal bool game;
   internal string raw,link,archive;
 }
 static int revision;
 // A previous client may have acknowledged a lock notice before upgrading
 // to a version that understands it. Repeat it once on owner restart.
 static readonly HashSet<string> announced=new HashSet<string>();
 internal static int Revision {get{return Volatile.Read(ref revision);}}
 internal static void Wake(){Interlocked.Increment(ref revision);}
 static void Require(bool ok){DevicePackets.Require(ok);}
 static string Slot(DeviceProfile me,string peer,string id){return me.id+"/"+peer+"/"+id;}
 static DeviceProfile Profile(){
   var me=DeviceProfile.Load();
   if(me==null)throw new InvalidDataException("请先连接朋友设备。");
   return me;
 }
 internal static Pact Description(string raw,bool allowTrial=false){
   var a=raw.Split('|');
   Require(a.Length==4&&a[0]=="Pact1-unlock"&&DevicePackets.PactId(a[1])&&raw.Length<=2048);
   string label=DevicePackets.Utf.GetString(Convert.FromBase64String(a[2]));
   Require(label.Length>0&&label.Length<=255&&(allowTrial||label!="PactLock 配对测试")&&!label.Any(c=>
     c=='/'||c=='\\'||Char.IsControl(c)||Char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format));
   byte[] pub=Convert.FromBase64String(a[3]);
   Require(pub.Length==72&&Convert.ToBase64String(pub)==a[3]&&pub.Take(8).SequenceEqual(new byte[]{69,67,83,49,32,0,0,0}));
   using(var point=CngKey.Import(pub,CngKeyBlobFormat.EccPublicBlob)){}
   var p=new Pact{id=a[1],label=label,pub=a[3]};
   Require(p.Request(true)==raw);
   return p;
 }
 internal static void Save(string link,string doc){
   var me=Profile();var contact=me.contacts[link];
   string secret;
   var p=Pact.FriendText(doc,out secret);
   var raw=p.Request(true);
   Description(raw,true);
   string slot=Slot(me,contact.peer,p.id);
   DeviceVault.Custody<State>(s=>{
     Keeper k;
     if(!s.managed.TryGetValue(slot,out k)){
       // A page may associate only an existing announcement or an actual
       // pending invitation from this contact, never a stand-alone key.
       string request="Pact1-request|"+p.id+"|"+raw.Split('|')[2];
       Require(me.incoming.Values.Cast<Map>().Any(x=>(string)x["link"]==link&&(string)x["raw"]==request&&
         !x.ContainsKey("done")&&Convert.ToInt64(x["expires"])>DevicePackets.Now));
       k=s.managed[slot]=new Keeper{link=link,peer=contact.peer,raw=raw,alias=contact.alias,
          phase=p.label=="PactLock 配对测试"?"test":"waiting"};
     }
     Require(k.link==link&&k.raw==raw&&(k.key==null||k.key==doc));
     k.key=doc;
     return true;
   });
   Wake();
 }
 internal static View[] List(){
   var me=DeviceProfile.Load();
   if(me==null)return new View[0];
   var views=new List<View>();
   DeviceVault.Custody<State>(s=>{
     foreach(var pair in s.managed){
       var k=pair.Value;
       if(!pair.Key.StartsWith(me.id+"/",StringComparison.Ordinal))continue;
       var p=Description(k.raw,true);
       PairedContact c;
       bool live=me.contacts.TryGetValue(k.link,out c)&&c.peer==k.peer;
       if(!live&&k.key==null)continue;
       views.Add(new View{id=p.id,label=p.label,link=k.link,peer=k.peer,alias=live?c.alias:k.alias,
          raw=k.raw,phase=!live?"revoked":k.phase,hasKey=k.key!=null,retry=k.retry,
          signingExpires=k.signing==null?0:k.signing.expires,
          signing=live&&k.signing!=null?k.signing.Status:null,serial=k.signing==null?0:k.signing.serial,
          canResend=live&&k.signing!=null&&k.archive!=null&&k.signing.approved,
          hasRecovery=k.archive!=null,
          needsRecovery=k.policy!=null&&k.archive==null});
     }
     return false;
   });
   return views.OrderBy(x=>x.signing=="review"?-1:Array.IndexOf(new[]{"locked","queued","sent","waiting","revoked","released"},x.phase)).ToArray();
 }
 internal static void Backup(string link,string id,string path){
   var me=Profile();
   Require(DevicePackets.HexId(link)&&DevicePackets.PactId(id));
   DeviceVault.Custody<State>(s=>{
     var row=s.managed.Single(x=>x.Key.StartsWith(me.id+"/",StringComparison.Ordinal)&&x.Value.link==link&&
       x.Key.EndsWith("/"+id,StringComparison.Ordinal)).Value;
     string secret;
     Require(row.key!=null&&Pact.FriendText(row.key,out secret).Request(true)==row.raw);
     Pact.Save(path,row.key);
     return false;
   });
 }
 internal static Pact SigningKey(View row,out string secret){
   var me=Profile();var c=me.contacts[row.link];
   var s=DeviceVault.Custody<State>(state=>false);
   Keeper k=s.managed[Slot(me,c.peer,row.id)];
   Require(k.link==row.link&&k.raw==row.raw&&k.phase=="waiting");
   var p=Pact.FriendText(k.key,out secret);
   Require(p.label==League.Title&&p.Request(true)==k.raw);
   return p;
 }
 internal static void RememberRecovery(string link,string id,string archive){
   var me=Profile();var c=me.contacts[link];
   DeviceVault.Custody<State>(s=>{
     Keeper k=s.managed[Slot(me,c.peer,id)];
     Require(k.link==link&&k.key!=null&&(k.phase=="waiting"||k.phase=="locked"||k.phase=="sent"));
     var p=Description(k.raw);
     RecoveryParts.Verify(p,archive,k.policy);
     k.archive=archive;
     return true;
   });
   Wake();
 }
 internal static void Give(string link,string id){
   var me=Profile();var contact=me.contacts[link];
   if(!me.enabled)throw new Exception("正在恢复设备连接，请稍后再试。");
   Require(DevicePackets.PactId(id));
   DeviceVault.Custody<State>(s=>{
     var k=s.managed[Slot(me,contact.peer,id)];
     Require(k.link==link&&k.peer==contact.peer&&(k.phase=="locked"||k.phase=="sent"&&k.retry<=DevicePackets.Now));
     string secret;
     var p=Pact.FriendText(k.key,out secret);
     Require(p.id==id&&p.Request(true)==k.raw);
     string raw=p.Sign(secret,true);
     p.VerifyText(raw,true);
     QueueGrant(me,contact,k,p,raw);
     return true;
   });
   Wake();
 }
 // A retry after a crash must reuse the key already committed for this
 // invitation, never replace it with a second, incompatible key.
 internal static string AcceptInvitation(Pact invitation,PairedContact contact,string request,string existing=null){
   var me=Profile();
   var src=(Map)me.incoming[request];
   Require((string)src["link"]==contact.id&&!src.ContainsKey("done")&&
     Convert.ToInt64(src["expires"])>DevicePackets.Now&&(string)src["raw"]==invitation.Request(false));
   string slot=Slot(me,contact.peer,invitation.id);
   Keeper held;
   if(!DeviceVault.Custody<State>(s=>false).managed.TryGetValue(slot,out held)){
     var key=existing??invitation.CreateKeeperKey();
     Save(contact.id,key);
     held=DeviceVault.Custody<State>(s=>false).managed[slot];
   }
   string secret;
   var pact=Pact.FriendText(held.key,out secret);
   Require(held.link==contact.id&&held.peer==contact.peer&&pact.id==invitation.id&&pact.label==invitation.label&&
     held.raw==pact.Request(true)&&(held.phase=="waiting"||held.phase=="test")&&(existing==null||held.key==existing));
   return "Pact1-paired|"+pact.id+"|"+pact.pub+"|"+pact.Sign(secret,false).Split('|')[2];
 }
 internal static string Reply(string link,string request){
   var me=Profile();var c=me.contacts[link];var row=(Map)me.incoming[request];
   Require((string)row["link"]==link&&!row.ContainsKey("done")&&Convert.ToInt64(row["expires"])>DevicePackets.Now);
   var p=Description((string)row["raw"],true);
   var state=DeviceVault.Custody<State>(s=>false);
   var k=state.managed[Slot(me,c.peer,p.id)];
   Require(k.link==link&&(k.phase=="waiting"||k.phase=="test")&&k.raw==p.Request(true));
   string secret;
   Require(Pact.FriendText(k.key,out secret).Request(true)==k.raw);
   string raw=p.Sign(secret,true);
   p.VerifyText(raw,true);
   return raw;
 }
 static bool Status(DeviceProfile me,PairedContact contact,string type,string raw,string policy){
   var p=Description(raw);
   if(policy!=null)Require(type=="locked"&&p.label==League.Title&&DevicePackets.HexDigest(policy));
   string slot=Slot(me,contact.peer,p.id);
   bool changed=false;
   DeviceVault.Custody<State>(s=>{
     Keeper k;
     if(!s.managed.TryGetValue(slot,out k))k=s.managed[slot]=new Keeper{raw=raw,peer=contact.peer};
     if(k.raw!=raw||k.phase=="released")return false;
     if(type=="locked"&&k.link==contact.id&&k.phase!="waiting"&&k.policy==policy)return false;
     if(type=="locked"&&k.policy!=null&&k.policy!=policy)return false;
     if(policy!=null&&k.archive!=null){
       try{RecoveryParts.Verify(p,k.archive,policy);}
       catch(InvalidDataException){k.archive=null;}
     }
     if(type=="released")k.archive=null;
     if(type=="released"||policy!=null||k.link!=contact.id)k.signing=null;
     k.link=contact.id;k.alias=contact.alias;k.phase=type;k.packet=null;k.remaining=null;k.policy=policy;
     return changed=true;
   });
   return changed;
 }
 // Only locally selected, currently active, paired records can be acted on.
 // The wire never supplies a file path. The signed marker identifies the
 // exact saved receipt for both persistent and running-session restrictions.
 static Pact Local(string id,out bool game){
   Require(DevicePackets.PactId(id));
   string file=Path.Combine(Pact.Store,id+".pact");
   game=!File.Exists(file);
   if(game)file=Path.Combine(League.Folder,id+".pact");
   if(!File.Exists(file)||File.Exists(file+".cancelled"))return null;
   var p=game?League.Load(file).record:Pact.Load(file);
   return p.id==id&&p.export==""&&!p.IsTrial&&p.Received(false)!=null?p:null;
 }
 static bool Active(Pact p,bool game){
   if(p==null||File.Exists(p.file+".done"))return false;
   if(!p.ValidToken(p.file+".active",false)&&(game||!p.ValidToken(p.file+".hold",false)))return false;
   p.RequireCurrent();
   return true;
 }
 static bool Grant(DeviceProfile me,PairedContact contact,string raw,Map part){
   string[] a=raw.Split('|');
   Require(raw.Length<=160&&a.Length==3&&a[0]=="Pact1-release"&&DevicePackets.PactId(a[1]));
   bool game;
   Pact p=Local(a[1],out game);
   if(part!=null&&game&&p!=null&&me.IsKeeper(p,contact)){
     // A paired approval can beat the outbound "locked" announcement.
     // In that interval verify it against the local signed guard as in the
     // interrupted-installation path, rather than dropping its first parts.
     Owner existing;
     bool announcedLock=DeviceVault.Custody<State>(s=>false).owners.TryGetValue(p.id,out existing)&&
       existing.phase=="locked"&&existing.policy!=null;
     if(!announcedLock||!p.ValidToken(p.file+".active",false)||p.Received(true)!=null||p.ValidToken(p.file+".permit",true)){
       var g=League.Load(p.file);
       return ReceiveRecovery(me,contact,g,new SignedProtection(g),part);
     }
   }
   if(!Active(p,game)||!me.IsKeeper(p,contact))return false;
   p.VerifyText(raw,true);
   bool changed=false;
   DeviceVault.Custody<State>(s=>{
     Owner row;
     if(!s.owners.TryGetValue(p.id,out row)||row.phase!="locked"||row.link!=contact.id||
       row.peer!=contact.peer||row.raw!=p.Request(true)||row.grant!=null||row.handled==raw)return false;
     if(part!=null){
       if(!game||row.policy==null)return false;
       if(row.partial==null)row.partial=new RecoveryParts();
       string archive=row.partial.Add(part);
       if(archive==null)return true;
       var flow=new SignedProtection(League.Load(p.file));
       Require(flow.Started&&RecoveryParts.Binding(flow.ValidateBundle(archive,true))==row.policy);
       row.archive=archive;
     }
     row.partial=null;
     row.grant=raw;
     return changed=true;
   });
   return changed;
 }
 // Optional delivery receipt for newer keepers. The query contains only
 // the existing public request and a correlation ID, never an authorization.
 static bool Watch(DeviceProfile me,PairedContact c,Map data){
   string reference=NativeMail.Text(data,"ref"),raw=NativeMail.Text(data,"raw");
   if(data.Count!=3||reference==null||!DevicePackets.HexId(reference)||raw==null)return false;
   var request=Description(raw);
   bool game;
   var p=Local(request.id,out game);
   if(!Active(p,game)||!me.IsKeeper(p,c)||p.Request(true)!=raw)return false;
   bool changed=false;
   DeviceVault.Custody<State>(s=>{
     Owner row;
     if(!s.owners.TryGetValue(p.id,out row))
       s.owners[p.id]=row=new Owner{raw=raw,peer=c.peer,link=c.id};
     if(row.link!=c.id||row.peer!=c.peer||row.raw!=raw||row.phase=="released"||
       row.watch==reference||row.answered==reference)return false;
     row.watch=reference;
     return changed=true;
   });
   return changed;
 }
 internal static bool Receive(DeviceProfile me,PairedContact contact,Map data,out bool changed){
   changed=false;
   string type=(string)data["type"];
   if(type=="unlock-watch"){
     changed=Watch(me,contact,data);
     return true;
   }
   if(type==RecoveryParts.RequestKind){
     changed=ReturnRecovery(me,contact,data);
     return true;
   }
   if(PolicyWire.Handles(type)){
     changed=ReceivePolicy(me,contact,data);
     return true;
   }
   if(type!="grant"&&type!="locked"&&type!="released"&&type!="recovery")return false;
   string policy=null;
   if(type=="recovery")RecoveryParts.Validate(data);
   else if(type=="locked"&&data.Count==3){policy=(string)data["policy"];Require(policy!=null);}
   else Require(data.Count==2);
   Require(data["raw"] is string);
   string raw=(string)data["raw"];
   changed=type=="grant"||type=="recovery"?Grant(me,contact,raw,type=="recovery"?data:null):
     Status(me,contact,type,raw,policy);
   return true;
 }
 internal static Permit[] Pending(DeviceProfile me,Dictionary<string,PairedContact> active){
   var permits=new List<Permit>();
   var state=DeviceVault.Custody<State>(s=>false);
   foreach(var pair in state.owners){
     var row=pair.Value;
     PairedContact contact;
     if(row.grant==null||!active.TryGetValue(row.link,out contact)||contact.peer!=row.peer)continue;
     try{
       bool game;
       var p=Local(pair.Key,out game);
       if(!Active(p,game)||!me.IsKeeper(p,contact)||p.Request(true)!=row.raw)continue;
       p.VerifyText(row.grant,true);
       permits.Add(new Permit{pact=p,game=game,link=contact.id,raw=row.grant,archive=row.archive});
     }catch(Exception e){
       // An unavailable or damaged target cannot block other approvals.
       System.Diagnostics.Trace.TraceWarning("PactLock pending release: {0}",e.GetType().Name);
     }
   }
   return permits.ToArray();
 }
 // Stage the verified permit before acknowledging the work item. A game
 // archive must also survive a restart. Never enter Pact.Changes while
 // holding the custody mutex, and recheck the item before retiring it.
 static Owner MatchingGrant(State s,Permit permit,PairedContact contact){
   Owner item;
   if(!s.owners.TryGetValue(permit.pact.id,out item)||item.phase!="locked"||item.link!=contact.id||
     item.peer!=contact.peer||item.grant!=permit.raw||item.raw!=permit.pact.Request(true)||item.archive!=permit.archive)return null;
   return item;
 }
 internal static string Take(Permit permit){
   var me=Profile();
   PairedContact contact;
   if(!me.enabled||!me.contacts.TryGetValue(permit.link,out contact))return null;
   var p=permit.pact;
   if(!Active(p,permit.game)||!me.IsKeeper(p,contact)||p.export!="")return null;
   p.VerifyText(permit.raw,true);
   if(MatchingGrant(DeviceVault.Custody<State>(s=>false),permit,contact)==null)return null;
   string token;
   using(Pact.Changes()){
     p.RequireCurrent();
     if(p.Received(true)==null)p.Receive(permit.raw,true);
     token=p.Received(true);
     if(token==null)throw new InvalidDataException("无法保存朋友的许可。");
   }
   if(permit.game&&permit.archive!=null){
     var g=League.Load(p.file);
     g.Prepare(true,token);
     new SignedProtection(g).CacheText(permit.archive,true);
   }
   DeviceVault.Custody<State>(s=>{
     var item=MatchingGrant(s,permit,contact);
     if(item==null)return false;
     item.handled=item.grant;item.grant=null;item.archive=null;
     return true;
   });
   Wake();
   return token;
 }
 static void Announce(DeviceProfile me,Dictionary<string,PairedContact> active,ECDsaCng signer){
   long now=DevicePackets.Now;
   foreach(var id in me.custody.Keys){
     if(!DevicePackets.PactId(id))continue;
     bool game;
     Pact p;
     try{p=Local(id,out game);}catch(Exception){continue;}
     if(p==null)continue;
     var c=active.Values.FirstOrDefault(peer=>me.IsKeeper(p,peer));
     if(c==null)continue;
     bool done;
     try{
       done=p.ValidToken(p.file+".done",false);
       if(!done&&!Active(p,game))continue;
     }catch(Exception){continue;} // An unavailable target must not block other records.
     DeviceVault.Custody<State>(s=>{
       Owner row;
       if(!s.owners.TryGetValue(id,out row)){
         if(done)return false;
         s.owners[id]=row=new Owner{raw=p.Request(true),peer=c.peer};
       }
       if(row.peer!=c.peer||row.raw!=p.Request(true))return false;
       string phase=done?"released":"locked";
       if(row.phase=="released"&&!done)return false;
       // This receipt confirms local validation, not restoration. Keep the
       // original lock and its policy binding intact until a real .done.
       if(!done&&row.watch!=null&&row.link==c.id&&row.phase=="locked"&&row.packet==null&&
          p.Received(true)!=null&&(!game||!new SignedProtection(League.Load(p.file)).WaitingForRecovery)){
         row.packet=DevicePackets.SealReady(me,c,signer,row.raw,row.watch);
         row.answered=row.watch;row.watch=null;
         row.refresh=now+5*86400;
         return true;
       }
       // A fast release can finish before the first lock notice. Its
       // acknowledgement needs no policy field and must stop after delivery.
       if(row.phase==phase&&row.link==c.id&&(done||!game||row.policy!=null||!File.Exists(p.file+".wdac-checked")&&!File.Exists(p.file+".wdac-live"))){
         if(done&&row.packet==null)return false;
         if(row.refresh>now&&(row.packet!=null||announced.Contains(id))){
           announced.Add(id);
           return false;
         }
       }
       if(done||row.link!=c.id){row.watch=null;row.answered=null;row.grant=null;row.partial=null;row.archive=null;row.recovery=null;}
       if(!done&&game){
         try{
           var flow=new SignedProtection(League.Load(p.file));
           if(flow.Started){
             if(!flow.Locked)return false;
             row.policy=RecoveryParts.Binding(flow.ReadBundle(flow.GuardFile,false));
           }
         }catch(Exception){return false;} // Never announce a damaged signed record as an ordinary lock.
       }
       if(done||row.policy!=null||row.link!=c.id)row.signing=null;
       row.link=c.id;row.phase=phase;
       row.packet=DevicePackets.Seal(me,c,signer,phase,row.raw,done?null:row.policy);
       announced.Add(id);
       row.refresh=now+5*86400;
       return true;
     });
   }
 }
 internal static List<Map> Outgoing(DeviceProfile me,Dictionary<string,PairedContact> active,ECDsaCng signer){
   Announce(me,active,signer);
   var result=new List<Map>();
   CollectRecovery(me,active,signer,result);
   DeviceVault.Custody<State>(s=>{
     bool changed=false;
     changed|=PolicyOutgoing(s,me,active,result);
     foreach(var pair in s.managed){
       var row=pair.Value;
       if(row.packet==null||!pair.Key.StartsWith(me.id+"/",StringComparison.Ordinal))continue;
       PairedContact c;
       if(!active.TryGetValue(row.link,out c)||c.peer!=row.peer||Convert.ToInt64(row.packet["expires"])<=DevicePackets.Now){
         row.packet=null;row.remaining=null;row.phase="locked";changed=true;
       }else{
         result.Add(row.packet);
         if(row.remaining!=null)result.AddRange(row.remaining.Take(5));
       }
     }
     foreach(var row in s.owners.Values){
       PairedContact c;
       if(row.packet!=null&&active.TryGetValue(row.link,out c)&&c.peer==row.peer)result.Add(row.packet);
     }
     return changed;
   });
   return result;
 }
 internal static bool Sent(string id){
   bool changed=false;
   DeviceVault.Custody<State>(s=>{
     if(PolicySent(s,id))return changed=true;
     foreach(var k in s.managed.Values)if(k.packet!=null&&(string)k.packet["id"]==id){
       if(k.remaining!=null&&k.remaining.Count>0){
         k.packet=k.remaining[0];k.remaining.RemoveAt(0);Wake();
         return true;
       }
       k.packet=null;k.remaining=null;k.phase="sent";k.retry=DevicePackets.Now+30;
       return changed=true;
     }
     foreach(var o in s.owners.Values){
       if(o.recovery!=null&&o.recovery.packet!=null&&(string)o.recovery.packet["id"]==id){
         o.recovery.packet=null;return changed=true;
       }
       if(o.packet!=null&&(string)o.packet["id"]==id){o.packet=null;if(o.watch!=null)Wake();return true;}
     }
     return false;
   });
   return changed;
 }
}
