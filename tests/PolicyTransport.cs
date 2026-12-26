using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Map=System.Collections.Generic.Dictionary<string,object>;

static partial class SignedFlow {
 // Two separate DPAPI stores, CNG device keys and application identities.
 // CI also builds the real signed packages. No OS policy is activated.
 sealed class Station {
   internal string folder,signing,agreement,id,link;
   Map key,dh;
   static Map Export(CngKey k,out string point){
     var b=k.Export(CngKeyBlobFormat.EccPrivateBlob);
     try{
       point=DevicePackets.Url64(new byte[]{4}.Concat(b.Skip(8).Take(64)).ToArray());
       return new Map{{"kty","EC"},{"crv","P-256"},{"x",DevicePackets.Url64(b.Skip(8).Take(32).ToArray())},
         {"y",DevicePackets.Url64(b.Skip(40).Take(32).ToArray())},{"d",DevicePackets.Url64(b.Skip(72).ToArray())}};
     }finally{Array.Clear(b,0,b.Length);}
   }
   internal Station(string work,string name,string binding){
     folder=Path.Combine(work,name);link=binding;
     using(var sign=new ECDsaCng(256))key=Export(sign.Key,out signing);
     using(var agree=new ECDiffieHellmanCng(256))dh=Export(agree.Key,out agreement);
     id=DevicePackets.Identity(signing,agreement);
   }
   internal DeviceProfile Here(){Pact.Store=folder;return DeviceProfile.Load();}
   internal void Pair(Station peer,Pact p,string request){
     Pact.Store=folder;
     bool keeper=request!=null;
     var contacts=new Map{{link,new{id=link,peer=peer.id,alias="Friend",active=true,invitation=link,
       owner=keeper?peer.id:id,guest=keeper?id:peer.id,signing=peer.signing,agreement=peer.agreement}}};
     var incoming=new Map();var custody=new Map();
     if(keeper)incoming.Add(link,new{link,raw=request,expires=DevicePackets.Now+600});
     else if(p.pub!=null)custody.Add(p.id,new{peer=peer.id,pub=p.pub});
     var data=new{endpoint="ssh",enabled=true,seen=new Map(),contacts,incoming,custody};
     var profile=new{version=1,signing,agreement,key,dh,data};
     Check(DeviceVault.Save(DevicePackets.Utf.GetBytes("0\n"+DevicePackets.Json().Serialize(profile))),"new device profile");
   }
   internal List<Map> Out(){
     var me=Here();
     using(var k=DevicePackets.Import(me.key))
     using(var signer=new ECDsaCng(k)){
       signer.HashAlgorithm=CngAlgorithm.Sha256;
       return FriendUnlock.Outgoing(me,me.contacts,signer);
     }
   }
   internal List<Map> Deliver(Station peer){
     var result=new List<Map>();
     for(int n=0;n<30;n++){
       var batch=Out();
       if(batch.Count==0)return result;
       foreach(var packet in batch){
         var recipient=peer.Here();
         result.Add(DevicePackets.Open(recipient,recipient.contacts[link],new Map{{"packet",packet},{"sender",id}}));
         Here();FriendUnlock.Sent((string)packet["id"]);
       }
     }
     throw new Exception("Unbounded delivery loop");
   }
   internal bool Receive(Map packet){
     var me=Here();bool changed;
     if(!FriendUnlock.Receive(me,me.contacts[link],packet,out changed))throw new Exception("No handler");
     return changed;
   }
 }
 internal static void RunTransport(string temp,X509Certificate2 cert,bool interrupted=false){
   if(!interrupted){CancelCase(temp);OriginalsCase(temp);TransportCase(temp,cert,"standard");return;}
   foreach(var mode in new[]{"automatic","direct","files","old-permit","live"})
     TransportCase(Directory.CreateDirectory(Path.Combine(temp,"interrupt-"+mode)).FullName,cert,mode);
 }
 // A PC without Secure Boot still goes through the same two independent
 // device vaults. Only the six fresh Samples.ps1 images may be touched.
 static void OriginalsCase(string temp){
   string link=Guid.NewGuid().ToString("N");
   var owner=new Station(temp,"originals-owner",link);
   var keeper=new Station(temp,"originals-keeper",link);
   owner.Here();
   var install=League.Inspect(Path.GetFullPath("fixture-game"));
   var plan=LeaguePlan.Decide(CopyPolicy.BootState.Disabled,()=>{throw new Exception("Unexpected WDAC action");});
   var draft=Delegation.Begin(plan.Draft(install),true,null);
   string invite=draft.Request(false);
   var invitation=NativeMail.Parse(invite);
   keeper.Pair(owner,invitation,invite);
   string reply=FriendUnlock.AcceptInvitation(invitation,keeper.Here().contacts[link],link);
   owner.Pair(keeper,invitation,null);
   Delegation.Accept(draft,true,false,reply);
   var game=League.Current();
   Check(game.Standard&&game.OriginalsExecutable()&&owner.Out().Count==0,
     "an ordinary game receipt cannot start WDAC or restrict access without confirmation");
   game.Prepare(false,game.record.Received(false));
   Reject<InvalidDataException>(()=>new SignedProtection(game).Authorize(false),
     "a valid ordinary receipt is never a signed-policy authorization");
   game.ApplyStandard(false);
   var locked=owner.Deliver(keeper).Single();
   Check((string)locked["type"]=="locked"&&!locked.ContainsKey("policy")&&keeper.Receive(locked)&&
     FriendUnlock.List().Single().phase=="locked"&&!FriendUnlock.List().Single().needsRecovery,
     "a paired keeper sees a live ordinary lock with no policy request or recovery package");
   FriendUnlock.Give(link,draft.id);
   var grant=keeper.Deliver(owner).Single();
   var me=owner.Here();
   Check((string)grant["type"]=="grant"&&owner.Receive(grant)&&!owner.Receive(grant),"authenticated ordinary grant accepted once");
   var pending=FriendUnlock.Pending(me,me.contacts).Single();
   string token=FriendUnlock.Take(pending);
   Check(pending.game&&pending.archive==null&&token!=null&&FriendUnlock.Take(pending)==null&&owner.Out().Count==0,
     "direct ordinary approval is durable and sends no unlock acknowledgement before confirmation");
   game=League.Current();
   game.CheckOriginals();
   game.Prepare(true,token);
   game.ApplyStandard(true);
   var report=owner.Deliver(keeper).Single();
   Check(game.OriginalsExecutable()&&(string)report["type"]=="released"&&keeper.Receive(report)&&
     FriendUnlock.List().Single().phase=="released"&&owner.Out().Count==0,
     "confirmed ordinary release restores all originals and reaches the original keeper");
 }
 static void CancelCase(string temp){
   var link=Guid.NewGuid().ToString("N");
   var owner=new Station(temp,"cancel-owner",link);
   var keeper=new Station(temp,"cancel-keeper",link);
   string file=Path.Combine(temp,"cancel-sample.exe");
   File.Copy(typeof(SignedFlow).Assembly.Location,file);
   owner.Here();
   Func<Pact> add=()=>{
     using(var t=new Target(file,false))return Delegation.Begin(Pact.Draft(t.id,Path.GetFileName(file),file,Pact.Store),false,null);
   };
   var draft=add();
   owner.Pair(keeper,draft,null);
   DeviceVault.RememberOwner(draft,false,false);
   var before=NativeMail.Edit(mail=>mail.Send(draft,false,link));
   string raw=draft.Request(false),refId=NativeMail.Text(before.Latest(raw),"id");
   Check(before.Outbox.Length==1&&App.TestCancel(draft),"cancel an unsent paired invitation from the main window");
   var after=NativeMail.View();
   Check(after.Outbox.Length==0&&NativeMail.Text(after.Latest(raw),"state")=="withdrawn"&&
     after.me.contacts.ContainsKey(link)&&Target.CanExecute(file),"cancel drains only this queue entry and keeps the pairing and access");
   Check(!after.Receive(after.me.contacts[link],new Map{{"link",link},{"id",Guid.NewGuid().ToString("N")}},
     new Map{{"type","response"},{"ref",refId},{"raw","late"}}),"late replies cannot restore a cancelled draft");
   var next=add();
   string key=Path.Combine(temp,"cancel-keeper.pkey"),secret;
   new Pact{id=next.id,label=next.label}.ExportKey(key);
   var p=Pact.Friend(key,out secret);
   Delegation.Accept(next,false,false,"Pact1-paired|"+next.id+"|"+p.pub+"|"+p.Sign(secret,false).Split('|')[2]);
   Check(App.TestCancel(Pact.Load(next.file))&&File.Exists(next.file+".cancelled")&&File.Exists(key)&&Target.CanExecute(file),
     "cancel a verified receipt and return to the program picker while the saved key remains intact");
 }
 static void TransportCase(string temp,X509Certificate2 cert,string mode){
   bool interrupted=mode!="standard";
   string link=Guid.NewGuid().ToString("N");
   var owner=new Station(temp,"online-owner",link);
   var keeper=new Station(temp,"online-keeper",link);
   owner.Here();
   var draft=Delegation.Begin(League.Inspect(Path.GetFullPath("fixture-game")).Draft(),true,null);
   string invite=draft.Request(false),file=Path.Combine(temp,"keeper.pkey"),secret;
   new Pact{id=draft.id,label=League.Title}.ExportKey(file);
   var friend=Pact.Friend(file,out secret);
   keeper.Pair(owner,friend,invite);
   FriendUnlock.Save(link,File.ReadAllText(file));
   owner.Pair(keeper,friend,null);
   Delegation.Accept(draft,true,false,"Pact1-paired|"+draft.id+"|"+friend.pub+"|"+friend.Sign(secret,false).Split('|')[2]);
   var game=League.Current();var p=game.record;
   var host=new Machine{Owner=p};var flow=new SignedProtection(game,host);
   Func<Map,bool> accept=data=>{
     var me=owner.Here();
     return FriendUnlock.AcceptPolicyReply(me,me.contacts[link],game,flow,data);
   };
   FriendUnlock.RequestPolicy(game,flow);
   string request=SignedLeague.ReadText(flow.RequestFile),alias;
   var first=owner.Out().Single();
   Check((string)owner.Out().Single()["id"]==(string)first["id"]&&!DevicePackets.Json().Serialize(first).Contains(request),
     "encrypted outbox survives restart with stable packet ID");
   var original=owner.Deliver(keeper).Single();
   var invalid=new Map(original);invalid.Remove("raw");
   Reject<InvalidDataException>(()=>PolicyWire.Validate(invalid),"policy message requires its exact fields");
   var noPeer=keeper.Here();
   var other=new PairedContact{id=link,peer=new string('0',64)};
   bool updated;
   Check(FriendUnlock.Receive(noPeer,other,original,out updated)&&!updated&&FriendUnlock.List().Single().signing==null,
     "a different contact cannot request a signature for the same delegation");
   var savedInvitation=FriendUnlock.List().Single();
   var approvalOnce=new SigningConsent(savedInvitation);
   var approvalRetry=new SigningConsent(savedInvitation);
   Check(keeper.Receive(original)&&!keeper.Receive(original),"only the first copy of a request opens review");
   var stale=FriendUnlock.List().Single();
   string pinned=stale.peer;stale.peer=new string('0',64);
   Check(!approvalOnce.Consume(stale),"combined custody consent cannot move to another peer");
   stale.peer=pinned;
   Check(approvalOnce.Consume(stale)&&!approvalOnce.Consume(stale),"first matching request consumes the keeper decision once");
   Check(accept(keeper.Deliver(owner).Single())&&FriendUnlock.PolicyStatus(p,out alias)=="review","confirmed receipt by keeper");
   owner.Here();FriendUnlock.RequestPolicy(game,flow);
   Check(!accept(PolicyWire.Message(request,1,"declined")),"stale denial cannot override a newer request");
   var retry=owner.Deliver(keeper).Single();
   Check(keeper.Receive(retry)&&!keeper.Receive(original),"retry supersedes earlier request");
   Reject<InvalidDataException>(()=>FriendUnlock.DeclinePolicy(stale),"old window cannot act on superseded request");
   var row=FriendUnlock.List().Single();
   Check(!approvalRetry.Consume(row),"a retry needs a new signing decision");
   string key,raw;
   var signing=FriendUnlock.OnlineSigningKey(row,out key,out raw);
   Check(raw==request&&key==secret&&signing.id==p.id&&!DevicePackets.Json().Serialize(row).Contains(secret),
     "request tied to original custodian without exposing application key");
   Reject<InvalidDataException>(()=>FriendUnlock.Give(link,p.id),"cannot release an uncommitted delegation");
   Check(accept(keeper.Deliver(owner).Single()),"retry review acknowledged");
   var badGuard=new Map{{"type","wdac-guard"},{"raw",request},{"serial",2},{"part",0},{"count",1},
     {"text","abc"},{"digest",new string('F',64)}};
   Reject<InvalidDataException>(()=>accept(badGuard),"a bad digest cannot create a guard");
   var local=owner.Here();
   Check(FriendUnlock.RejectGuard(local,local.contacts[link],badGuard)&&FriendUnlock.PolicyStatus(p,out alias)=="invalid"&&
      !File.Exists(flow.GuardFile)&&!flow.Started,"failed validation stays visible without installing anything");
   FriendUnlock.RequestPolicy(game,flow);
   Check(!FriendUnlock.RejectGuard(local,local.contacts[link],badGuard),"late invalid reminder cannot break retry");
   Check(keeper.Receive(owner.Deliver(keeper).Single()),"fresh review after invalid delivery");
   row=FriendUnlock.List().Single();
   Check(row.serial==3&&accept(keeper.Deliver(owner).Single()),"recovered request uses a fresh serial");
   if(cert==null){
     Delegation.Cancel(p,true);
     Check(!owner.Receive(PolicyWire.Message(request,3,"declined"))&&owner.Out().Count==0,"cancelled delegation ignores late reply");
     return;
   }
   keeper.Here();
   var pair=SignedLeague.Issue(signing,key,SignedLeague.AcceptRequest(signing,raw,SignedLeague.LocalTag(signing)),cert);
   Reject<InvalidDataException>(()=>PolicyWire.Guard(pair[1],raw,3).ToArray(),"cannot place a recovery on the signing channel");
   FriendUnlock.ReturnPolicy(row,SignedLeague.Archive(pair));
   string copy=Path.Combine(temp,"Backup-"+p.id+".plrestore");
   Check(FriendUnlock.ReadRecovery(row,copy)==pair[0].Pin&&SignedLeague.ReadText(copy)==SignedLeague.Archive(pair)&&
     !File.Exists(Path.ChangeExtension(copy,".release")),"backup preserves the exact recovery without granting release");
   var chunks=keeper.Deliver(owner);
   Check(chunks.Count>1&&String.Concat(chunks.Select(x=>(string)x["text"]))==pair[0].Text&&
     chunks.All(x=>(string)x["type"]=="wdac-guard"&&(int)x["serial"]==3),"only the approved lock package crosses the signing channel");
   var resent=FriendUnlock.List().Single();
   Check(resent.canResend&&resent.signing=="returned","keeper retains recovery while waiting for delivery");
   FriendUnlock.ReturnPolicy(resent);
   Check(keeper.Deliver(owner).Select(x=>(string)x["text"]).SequenceEqual(chunks.Select(x=>(string)x["text"])),
     "resend reuses exact approved pair");
   var old=new Map(chunks[0]);old["serial"]=1;
   Check(!accept(old)&&!File.Exists(flow.GuardFile),"late guard for previous request ignored");
   var wrong=new Map(chunks[0]);wrong["raw"]=SignedLeague.Request(p,new string('B',64));
   Check(!accept(wrong),"different owner binding ignored");
   chunks.Reverse();
   accept(chunks[0]);accept(chunks[0]);
   foreach(var part in chunks.Skip(1).Take(chunks.Count-2))accept(part);
   Check(!File.Exists(flow.GuardFile)&&FriendUnlock.PolicyStatus(p,out alias)=="receiving","duplicate and incomplete fragments do not import");
   var changed=new Map(chunks.Last());changed["text"]=new string('A',RecoveryParts.Size);
   Reject<InvalidDataException>(()=>accept(changed),"corrupted fragment cannot finalize guard");
   host.External=false;
   Reject<InvalidDataException>(()=>accept(chunks.Last()),"remote import requires external signing custody");
   host.External=true;
   Check(accept(chunks.Last())&&flow.ReadBundle(flow.GuardFile,false).Text==pair[0].Text&&
     FriendUnlock.PolicyStatus(p,out alias)=="saved","out-of-order delivery imports and independently checks approved guard");
   int missing;
   Check(!File.Exists(flow.RecoveryFile)&&!flow.Started&&!flow.HasPermit&&host.Applied==0&&game.Count(out missing)==0,
     "receipt cannot deploy, grant release, or touch ACLs before confirmation");
   var saved=owner.Deliver(keeper).Single();
   Check(keeper.Receive(saved)&&!keeper.Receive(saved)&&FriendUnlock.List().Single().signing=="saved",
     "idempotent delivery confirmation visible to keeper");
   if(mode=="live"){
     owner.Here();
     Check(flow.Lock(pair[0].Pair)==SignedProtection.LockedNow&&flow.NeedsObservation&&App.TestBanner(game,flow,false),
       "online lock is usable before the next restart");
     keeper.Here();
     FriendUnlock.GiveSigned(FriendUnlock.List().Single());
     var direct=keeper.Deliver(owner);
     var agent=owner.Here();
     Check(direct.Count>1&&direct.All(x=>(string)x["type"]=="recovery"),"paired approval bundles the original recovery");
     foreach(var part in direct)Check(FriendUnlock.ReceiveRecovery(agent,agent.contacts[link],game,flow,part),
       "an immediate approval can arrive before the lock notice");
     Check(flow.HasPermit&&!flow.NeedsObservation&&File.Exists(flow.RecoveryFile),"permission stops outstanding login observation");
     Check(App.TestPendingRelease(game,flow)&&game.Count(out missing)==League.Parts.Length&&missing==0&&
       !flow.Restoring&&host.Applied==1&&host.Removed==0&&!File.Exists(p.file+".done"),
       "the paired grant shows a local confirmation without releasing any original or starting recovery");
     host.DelayedEvents=1;
     Check(flow.Release(pair[0].Pair)==SignedProtection.UnlockedNow&&host.DelayedEvents==0&&host.Applied==2,
       "same-session paired release tolerates delayed activation without redeployment or restart");
     Check(game.Count(out missing)==0&&game.OriginalsExecutable()&&host.Removed==0,
       "all six originals usable before policy retirement");
     flow.FinishAccess();
     Check(League.Current()==null&&p.ValidToken(p.file+".done",false),"ordinary completion recorded immediately");
     var completion=owner.Out().Single();
     Check((string)owner.Out().Single()["id"]==(string)completion["id"],"immediate completion retries reuse the queued receipt");
     var report=owner.Deliver(keeper);
     Check(report.Count==1&&(string)report[0]["type"]=="released"&&keeper.Receive(report[0])&&
       FriendUnlock.List().Single().phase=="released","keeper sees success without any reboot or second approval");
     Check(owner.Out().Count==0,"no duplicate completion after delivery even when the lock notice was skipped");
     owner.Here();
     Check(!FriendUnlock.ReceiveRecovery(agent,agent.contacts[link],game,flow,direct.Last()),
       "a late recovery packet cannot reopen an unlocked game");
     Check(!flow.RetireClosed()&&host.Removed==0,"immediate release cannot retire a signed policy early");
     host.Boot=DateTime.UtcNow.AddMinutes(2).Ticks;
     Check(flow.RetireClosed()&&host.Removed==1,"retirement is independent of earlier user access");
     return;
   }
   if(interrupted){
     // A legacy client wrote an intent, Windows loaded the policy, but the old
     // reader stopped before its installed marker, ACLs or any lock notice.
     owner.Here();host.Timeout=true;
     Reject<TimeoutException>(()=>flow.Lock(pair[0].Pair),"simulate interrupted initial OS readback");
     host.Timeout=false;
     Check(!flow.HasReadback&&!File.Exists(game.Marker)&&!flow.HasPermit&&host.Applied==1&&owner.Out().Count==0,
       "no false lock notice or recovery request before approval");
     keeper.Here();
     var keeperView=FriendUnlock.OriginalKeeper(friend);
     Check(keeperView!=null&&keeperView.hasRecovery&&keeperView.signing=="saved"&&
       FriendUnlock.SavedArchive(friend)==SignedLeague.Archive(pair),"an opened .pkey finds the matching paired archive before a lock announcement");
     var impostor=new Pact{id=p.id,label=League.Title};
     impostor.ExportKey(Path.Combine(temp,"other.pkey"));
     Check(FriendUnlock.OriginalKeeper(impostor)==null&&FriendUnlock.SavedArchive(impostor)==null,
       "matching identifier without the right public key never selects a peer or recovery file");
     string export=Path.Combine(temp,p.id.Substring(0,8)+".plrestore");
     string sibling=UnlockFiles.Companion(export);
     if(mode=="files"){
       string text=SignedLeague.Archive(pair);
       string token=FriendUnlock.ExportSigned(keeperView,export);
       Check(token==sibling&&UnlockFiles.Companion(token)==export&&p.ValidToken(token,true)&&SignedLeague.ReadText(export)==text&&
         !File.ReadAllText(token).Contains(secret)&&!text.Contains(secret),"paired export writes matching verified .release and .plrestore without private keys");
       Reject<InvalidDataException>(()=>FriendUnlock.ExportSigned(keeperView,export),"never overwrite a matching archive or the original backup");
       string backup=Path.Combine(temp,"Keep-"+p.id.Substring(0,8)+".plrestore");
       Pact.Save(backup,text);
       File.Delete(export);
       Check(UnlockFiles.BesideKey(friend,file)==text&&UnlockFiles.BesideKey(impostor,file)==null,
         "previous Keep-xxxxxxxx backup located only for the original key");
       Pact.Store=Path.Combine(temp,"standalone-keeper");
       Check(FriendUnlock.SavedArchive(friend)==null,"a fresh standalone profile cannot see paired recovery material");
       FriendUnlock.KeepOffline(friend,text);
       Check(FriendUnlock.SavedArchive(friend)==text&&FriendUnlock.SavedArchive(impostor)==null,
         "standalone signed pair retained by the keeper in a protected store across restarts");
       string before=File.ReadAllText(token);
       UnlockFiles.Save(friend,secret,FriendUnlock.SavedArchive(friend),export);
       Check(before==File.ReadAllText(token)&&File.ReadAllText(export)==text,
         "open-key export supplies the missing .plrestore and preserves an existing authentic .release");
       string otherFile=Path.Combine(temp,"other.plrestore");
       Pact.Save(UnlockFiles.Companion(otherFile),"invalid");
       Reject<InvalidDataException>(()=>UnlockFiles.Save(friend,secret,text,otherFile),"wrong sibling cannot be overwritten");
       Check(!File.Exists(otherFile),"no recovery published beside a mismatching approval");
       Reject<InvalidDataException>(()=>UnlockFiles.Save(friend,secret,pair[0].Text,Path.Combine(temp,"wrong.plrestore")),
         "a guard or renamed permit cannot replace a recovery");
       owner.Here();
       Reject<InvalidDataException>(()=>UnlockFiles.Import(game,flow,token,token),"renaming a .release cannot create a recovery");
       Check(!flow.HasPermit&&!File.Exists(flow.RecoveryFile),"failed combined import cannot cache only a permit");
       UnlockFiles.Import(game,flow,token,export);
       Check(flow.HasPermit&&flow.ReadBundle(flow.RecoveryFile,true).Text==text&&!flow.WaitingForRecovery&&host.Applied==1,
         "selecting the paired files imports both without another transfer or OS change");
       Check(flow.Release(pair[0].Pair)==SignedProtection.UnlockedNow,"both exported files authorize the original interrupted installation");
       host.Boot=DateTime.UtcNow.AddMinutes(2).Ticks;
       Check(flow.Release(pair[0].Pair)==0,"offline recovery can still retire after a simulated reboot");
       flow.Finish(true);
       return;
     }
     if(mode=="direct"){
       FriendUnlock.GiveSigned(keeperView);
       var direct=keeper.Deliver(owner);
       Check(direct.Count>1&&direct.All(x=>(string)x["type"]=="recovery")&&
         String.Concat(direct.Select(x=>(string)x["text"]))==SignedLeague.Archive(pair),
         "open-key release sends the original recovery together with approval to the paired computer");
       direct.Reverse();
       var agent=owner.Here();
       foreach(var fragment in direct.Take(direct.Count-1)){
         Check(FriendUnlock.ReceiveRecovery(agent,agent.contacts[link],game,flow,fragment)&&!flow.HasPermit&&
           !File.Exists(flow.RecoveryFile),"a partial direct release cannot commit either file");
       }
       Check(FriendUnlock.ReceiveRecovery(agent,agent.contacts[link],game,flow,direct.Last())&&
         p.Received(true)!=null&&flow.HasPermit&&File.Exists(flow.RecoveryFile)&&!flow.WaitingForRecovery&&host.Applied==1,
         "keeper approval works before the owner has any .release, without applying a policy");
       Check(!flow.InspectRecovery().Allowed,"a valid permit and signed archive alone cannot show the game as available");
       Check(flow.Release(pair[0].Pair)==SignedProtection.UnlockedNow,"direct approval matches the interrupted deployment");
       var status=flow.InspectRecovery();
       Check(status.Allowed&&status.Restarted==false&&status.Loaded&&status.Restricted==0&&status.Executable&&
         host.Removed==0&&host.Applied==2&&League.Current()!=null,
         "live recovery plus six executable originals shows access before reboot without retiring the policy");
       Reject<InvalidDataException>(()=>flow.Finish(true),"game access alone cannot claim policy retirement");
       host.BadLog=true;
       Check(!flow.InspectRecovery().Allowed,"unverified recovery event cannot claim that access has returned");
       host.BadLog=false;
       string marker=p.file+".wdac-restored",checkpoint=File.ReadAllText(marker);
       try{
         File.WriteAllText(marker,new string('0',64)+"|1");
         Check(!flow.InspectRecovery().Allowed,"a foreign recovery checkpoint is not proof of access");
       }finally{File.WriteAllText(marker,checkpoint);}
       string inactive=game.Permit+".test";
       File.Move(game.Permit,inactive);
       try{Check(!flow.InspectRecovery().Allowed,"missing committed permission suppresses a false cleanup status");}
       finally{File.Move(inactive,game.Permit);}
       Check(flow.Release(pair[0].Pair)==SignedProtection.UnlockedNow&&host.Removed==0&&host.Applied==2,
         "access before reboot cannot trigger premature retirement or another deployment");
       host.Boot=DateTime.UtcNow.AddMinutes(2).Ticks;
       var after=new SignedProtection(League.Current(),host).InspectRecovery();
       Check(after.Allowed&&after.Restarted==true&&host.Removed==0,"an interrupted recovery can be finalized after reboot");
       Check(flow.Release(pair[0].Pair)==0,"direct approval completes after simulated restart");
       flow.Finish(true);
       Check(!flow.InspectRecovery().Allowed&&League.Current()==null,"closed recovery cannot show stale cleanup instructions");
       return;
     }
     owner.Here();
     string approval=friend.Sign(secret,true);
     if(mode=="old-permit"){
       Pact.Save(sibling,approval);
       game.Prepare(true,sibling);
       Check(p.Received(true)==null&&p.ValidToken(game.Permit,true),"a legacy .release from disk is enough proof for automatic collection");
     }else Delegation.Accept(p,true,true,approval);
     Check(flow.WaitingForRecovery&&!File.Exists(flow.RecoveryFile),"a valid permission alone waits for signed recovery");
     Func<Map> pull=()=>{
       var me=owner.Here();
       using(var dev=DevicePackets.Import(me.key))
       using(var signer=new ECDsaCng(dev)){
         signer.HashAlgorithm=CngAlgorithm.Sha256;
         return FriendUnlock.RecoveryPacket(me,me.contacts[link],signer,game,new SignedProtection(game,host),false);
       }
     };
     var sealedRequest=pull();
     Check(sealedRequest!=null&&(string)sealedRequest["id"]==(string)pull()["id"]&&
       !DevicePackets.Json().Serialize(sealedRequest).Contains(approval),"offline request persisted as stable encrypted envelope");
     var meKeeper=keeper.Here();
     var get=DevicePackets.Open(meKeeper,meKeeper.contacts[link],new Map{{"sender",owner.id},{"packet",sealedRequest}});
     Check((string)get["type"]==RecoveryParts.RequestKind&&(string)get["raw"]==approval,
       "existing approval used instead of a second user decision");
     owner.Here();
     Check(FriendUnlock.Sent((string)sealedRequest["id"])&&pull()==null,"no polling storm after durable send");
     var extra=new Map(get);extra["private"]="unexpected";
     Reject<InvalidDataException>(()=>keeper.Receive(extra),"reject additional recovery request fields");
     var tampered=new Map(get);tampered["raw"]="Pact1-release|"+p.id+"|"+friend.Sign(secret,false).Split('|')[2];
     Reject<InvalidDataException>(()=>keeper.Receive(tampered),"receipt cannot authorize recovery");
     var mismatch=new Map(get);mismatch["policy"]=new string('A',64);
     Reject<InvalidDataException>(()=>keeper.Receive(mismatch),"wrong signed pair cannot retrieve an archive");
     Check(FriendUnlock.Receive(keeper.Here(),other,get,out updated)&&!updated&&keeper.Out().Count==0,
       "unrelated peer cannot retrieve an approved recovery");
     Check(keeper.Receive(get)&&!keeper.Receive(get),"only one return queued for repeated approval requests");
     var returned=keeper.Deliver(owner);
     Check(returned.Count>1&&returned.All(x=>(string)x["type"]=="recovery"&&(string)x["raw"]==approval)&&
       !keeper.Receive(get)&&keeper.Out().Count==0,"original paired holder automatically returns only the approved archive");
     Func<Map,bool> receive=part=>{
       var me=owner.Here();
       return FriendUnlock.ReceiveRecovery(me,me.contacts[link],game,new SignedProtection(game,host),part);
     };
     returned.Reverse();
     var otherProof=new Map(returned[0]);otherProof["raw"]=friend.Sign(secret,true);
     Check(receive(otherProof)&&!File.Exists(flow.RecoveryFile),"a concurrent approval cannot mix with the requested archive");
     Check(receive(returned[0])&&receive(returned[0]),"interrupted recovery accepts duplicate encrypted chunks");
     foreach(var part in returned.Skip(1).Take(returned.Count-2))receive(part);
     Check(!File.Exists(flow.RecoveryFile)&&flow.WaitingForRecovery,"partial recovery does not trigger Windows changes");
     var broken=new Map(returned.Last());broken["text"]=new string('B',RecoveryParts.Size);
     Reject<InvalidDataException>(()=>receive(broken),"corrupt recovery chunk cannot finish a transfer");
     Check(receive(returned.Last())&&!receive(returned.Last())&&pull()==null&&
       flow.ReadBundle(flow.RecoveryFile,true).Text==SignedLeague.Archive(pair)&&p.ValidToken(game.Permit,true)&&
       !flow.WaitingForRecovery&&host.Applied==1&&host.Removed==0&&game.Count(out missing)==0,
       "complete recovery stored and verified without UAC, policy changes or manual file transfer");
     Reject<Exception>(()=>flow.Lock(pair[0].Pair),"approved recovery cannot turn into a new lock");
     Check(flow.Release(pair[0].Pair)==SignedProtection.UnlockedNow&&host.Applied==2&&host.Removed==0,
       "approved partial lock is usable while waiting for safe retirement");
     host.Boot=DateTime.UtcNow.AddMinutes(2).Ticks;
     Check(flow.Release(pair[0].Pair)==0&&host.Removed==1,"only matching recovery can retire after simulated boot");
     flow.Finish(true);
     Check(League.Current()==null&&!receive(returned[0]),"closed interrupted delegation stays closed");
     return;
   }
   var locked=new Map{{"type","locked"},{"raw",p.Request(true)},{"policy",RecoveryParts.Binding(pair[0])}};
   Check(keeper.Receive(locked)&&!FriendUnlock.List().Single().needsRecovery&&FriendUnlock.List().Single().signing==null,
     "later signed lock notice finds its matching saved recovery");
   FriendUnlock.Give(link,p.id);
   var recovered=keeper.Deliver(owner);
   Check(recovered.Count>0&&recovered.All(x=>(string)x["type"]=="recovery")&&
     String.Concat(recovered.Select(x=>(string)x["text"]))==SignedLeague.Archive(pair),"only explicit separate unlock sends the recovery");
   owner.Here();
   Delegation.Cancel(p,true);
   Check(!owner.Receive(chunks.Last())&&League.Current()==null,"cached guard stays replaceable until explicit owner commitment");
 }
}
