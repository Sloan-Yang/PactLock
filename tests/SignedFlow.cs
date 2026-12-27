using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Security.Cryptography.X509Certificates;

// Test-only substitute for CiTool, the two devices and the boot log. Both the
// signatures and all six file permissions use the real Windows primitives.
static partial class SignedFlow {
 sealed class Machine : IPolicyHost {
   internal bool Secure=true,External=true,Fail,Timeout,BadDisk,Unexpected,Legacy;
   public bool Managed {get;set;}
   internal bool BadLog,Blocked;
   internal long Boot=1,FileTime=1;
   internal int Applied,Removed,DelayedEvents;
   internal SignedLeague.Bundle Active;
   internal Pact Owner;
   public string Device(Pact p){return new string('A',64);}
   public void RequirePlatform(){if(!Secure)throw new InvalidDataException("secure boot");}
   public void RequireCustody(SignedLeague.Bundle b,bool current){if(!External)throw new InvalidDataException("private key found");}
   public long LastStartup(){return Boot;}
   public IList List(){
     if(Managed)throw new Exception("CiTool is unavailable on this system");
     if(Active==null)return new object[0];
     var row=CustodyTest.Entry(Owner,Active.Recovery);
     if(Unexpected)row["IsSystemPolicy"]=true;
     return new object[]{row};
   }
   public bool OnDisk(string id){return Active!=null;}
   public bool Matches(SignedLeague.Bundle b){return !BadDisk&&Active!=null&&Active.Policy.SequenceEqual(b.Policy);}
   public void CheckActivation(SignedLeague.Bundle b,long boot,bool expected){
     if(DelayedEvents>0){DelayedEvents--;throw new InvalidDataException("activation not published yet");}
     if(BadLog||boot!=Boot||expected!=(Active!=null)||expected&&!Matches(b))
       throw new InvalidDataException("missing or conflicting activation event");
   }
   public long CheckFile(SignedLeague.Bundle b){
     if(BadDisk||Active==null||!Active.Policy.SequenceEqual(b.Policy))throw new InvalidDataException("disk mismatch");
     return FileTime;
   }
   public void Probe(bool blocked){
     if(blocked!=(Blocked||Active!=null&&!Active.Recovery))throw new InvalidDataException("probe mismatch");
   }
   public void Deploy(SignedLeague.Bundle b){
     if(Managed)throw new Exception("No direct submission during managed deployment");
     if(Fail)throw new IOException("test deployment refused");
     if(b.Recovery!=(Active!=null)||Active!=null&&Active.Recovery)throw new Exception("Unexpected policy replacement");
     Active=b;Applied++;
     if(Timeout)throw new TimeoutException("simulated process interruption");
   }
   public void RemoveRecovery(League g,SignedLeague.Bundle b,long installed){
     if(Managed)throw new Exception("No direct deletion during managed deployment");
     g.record.Verify(g.Permit,true);
     if(!b.Recovery||!Active.Recovery||Boot<=installed)throw new Exception("unsafe retirement");
     CheckFile(b);Active=null;Removed++;
   }
   public void ReleaseLegacy(League g){
     if(Active!=null||Legacy!=CopyPolicy.Requested(g))throw new Exception("premature legacy change");
     if(Legacy)File.Delete(g.record.file+".copy-v1");
   }
 }
 static void Check(bool ok,string text){
   if(!ok)throw new Exception(text);
   Console.WriteLine("PASS "+text);
 }
 static void Reject<T>(Action work,string text) where T:Exception {
   try{work();}catch(T){Check(true,text);return;}
   throw new Exception("Unexpected acceptance: "+text);
 }
 static void RunManaged(string work,League g,Machine host,SignedProtection flow,SignedLeague.Bundle[] pair,
                        string guard,string restore,string permit){
   int missing;
   string binding=pair[0].Pair;
   string file=Path.Combine(work,flow.PolicyFileName);
   string folder=Directory.CreateDirectory(Path.Combine(work,"approved")).FullName;
   string replacement=Path.Combine(folder,flow.PolicyFileName);
   flow.Cache(guard,false);
   host.Secure=false;
   Reject<InvalidDataException>(()=>flow.Lock(binding),"managed path still requires Secure Boot");
   host.Secure=true;host.External=false;
   Reject<InvalidDataException>(()=>flow.Lock(binding),"managed path still requires an external custodian");
   host.External=true;
   Check(flow.Lock(binding)==SignedProtection.ExportPolicy&&!flow.Started,"cancel managed save dialog leaves replaceable draft");
   Reject<InvalidDataException>(()=>flow.ExportManaged(file,false,"wrong"),"handoff cannot switch after confirmation");
   Reject<InvalidDataException>(()=>flow.ExportManaged(file+".tmp",false,binding),"handoff requires prescribed policy file name");
   Check(!flow.Started&&!File.Exists(file),"rejected exports do not commit the draft");
   string digest=flow.ExportManaged(file,false,binding);
   string intent=g.record.file+".wdac-started";
   Check(File.Exists(intent)&&File.ReadAllText(intent).EndsWith("|managed"),"old clients see the commitment barrier");
   string state=File.ReadAllText(intent);
   File.WriteAllText(intent,state.Replace("|managed","|unsupported"));
   Reject<InvalidDataException>(()=>flow.Lock(binding),"unknown deployment channel cannot select a different installer");
   File.WriteAllText(intent,state);
   Check(flow.Managed&&digest==SignedLeague.Digest(pair[0].Policy)&&SignedLeague.Read(file).SequenceEqual(pair[0].Policy),
     "handoff contains only exact previously signed lock bytes");
   Reject<IOException>(()=>flow.ExportManaged(file,false,binding),"no overwriting of previous handoffs");
   Check(flow.Lock(binding)==SignedProtection.ExportPolicy&&g.Count(out missing)==0&&!flow.Verified,"no ACL changes on export alone");
   Reject<Exception>(()=>Delegation.Cancel(g.record,true),"keep recovery path while management may have installed the policy");
   host.Boot=DateTime.UtcNow.AddMinutes(1).Ticks;
   host.BadLog=true;
   Reject<InvalidDataException>(()=>flow.Lock(binding),"ambiguous post-reboot absence retains handoff");
   host.BadLog=false;
   Check(flow.Lock(binding)==SignedProtection.NotInstalled&&!flow.Started,"verified absent installation can be retried");
   File.Delete(file);
   host.Boot=1;
   Check(flow.Lock(binding)==SignedProtection.ExportPolicy,"ready for managed retry");
   flow.ExportManaged(file,false,binding);
   host.Active=pair[0];
   Check(flow.Lock(binding)==SignedProtection.Restart&&!flow.Verified&&g.Count(out missing)==0,"disk file alone cannot activate a managed lock");
   host.Boot=DateTime.UtcNow.AddMinutes(2).Ticks;
   host.BadDisk=true;
   Reject<InvalidDataException>(()=>flow.Lock(binding),"reject managed disk mismatch");
   host.BadDisk=false;host.BadLog=true;
   Reject<InvalidDataException>(()=>flow.Lock(binding),"reject managed file without matching boot activation");
   host.BadLog=false;
   flow=new SignedProtection(g,host);
   Check(flow.Lock(binding)==0&&flow.Verified&&g.Count(out missing)==6,"fresh managed activation seals all originals");
   flow.Finish(false);flow.Inspect();
   Reject<Exception>(()=>flow.ExportManaged(replacement,true,binding),"managed recovery cannot leave before authorization");
   g.Prepare(true,permit);
   Reject<FileNotFoundException>(()=>flow.Release(binding),"managed recovery still requires the paired signed archive");
   flow.Cache(restore,true);
   host.Active=null;
   Reject<InvalidDataException>(()=>flow.Release(binding),"missing active policy is not an approved retirement");
   host.Active=pair[0];
   Check(flow.Release(binding)==SignedProtection.ExportPolicy&&g.Count(out missing)==6,"approved handoff still leaves six restrictions");
   flow.ExportManaged(replacement,true,binding);
   Check(SignedLeague.Read(replacement).SequenceEqual(pair[1].Policy)&&flow.Restoring,"exact signed v2 handed off separately");
   host.Active=pair[1];host.Boot=1;
   host.BadLog=true;
   Reject<InvalidDataException>(()=>flow.Release(binding),"managed recovery on disk without live activation cannot release");
   Check(g.Count(out missing)==6&&!flow.ManagedAccess(),"no early managed green status or ACL change");
   host.BadLog=false;
   Check(flow.Release(binding)==SignedProtection.UnlockedNow&&flow.ManagedAccess()&&g.Count(out missing)==0&&!flow.AwaitingRetirement,
     "managed live v2 permits access before the next boot but cannot retire");
   Reject<InvalidDataException>(()=>flow.FinishAccess(),"managed retirement cannot become a direct cleanup");
   host.Boot=DateTime.UtcNow.AddMinutes(3).Ticks;host.BadLog=true;
   Reject<InvalidDataException>(()=>flow.Release(binding),"unverified update is never marked ready for retirement");
   host.BadLog=false;
   Check(flow.Release(binding)==SignedProtection.RetirePolicy&&flow.AwaitingRetirement&&g.Count(out missing)==0,
     "only verified recovery becomes eligible for managed retirement");
   Check(!flow.InspectRecovery().Allowed,"managed retirement never shows direct-cleanup status");
   host.Active=null;host.Boot=1;
   Check(flow.Release(binding)==SignedProtection.Restart,"managed retirement needs its own reboot");
   host.Boot=DateTime.UtcNow.AddMinutes(4).Ticks;host.BadLog=true;
   Reject<InvalidDataException>(()=>flow.Release(binding),"stale activation prevents false policy retirement");
   host.BadLog=false;host.Managed=false;
   flow=new SignedProtection(g,host);
   Check(flow.Managed&&flow.Release(binding)==0&&host.Applied==0&&host.Removed==0&&g.Count(out missing)==0,
     "managed release keeps its channel across OS upgrades and restores originals with no CiTool writes");
   flow.Finish(true);
   Check(League.Current()==null,"managed signed flow completed");
 }
 // A second delegation on the same six files must not be affected by
 // delayed cleanup, including after a crash or a repeated cleanup request.
 static void CheckNextLock(string work,X509Certificate2 cert,Machine old,SignedProtection previous,League prior){
   var next=League.Inspect(Path.GetFullPath("fixture-game"));
   string key=Path.Combine(work,"second.pkey"),secret;
   next.Issue(key);
   var keeper=Pact.Friend(key,out secret);
   File.Move(key,key+".saved");
   string receipt=key+".receipt",permit=key+".release";
   Pact.Save(receipt,keeper.Sign(secret,false));Pact.Save(permit,keeper.Sign(secret,true));
   next.Prepare(false,receipt);
   var host=new Machine{Owner=next.record};
   var flow=new SignedProtection(next,host);
   var request=flow.Request();
   Pact.Save(flow.RequestFile,request);
   string tag=SignedLeague.AcceptRequest(keeper,request,SignedLeague.LocalTag(keeper));
   var pair=SignedLeague.Issue(keeper,secret,tag,cert);
   string guard=key+".plguard";Pact.Save(guard,pair[0].Text);
   flow.Cache(guard,false);
   int missing;
   Check(SignedLeague.Id(prior.record)!=SignedLeague.Id(next.record)&&
     flow.Lock(pair[0].Pair)==SignedProtection.LockedNow&&next.Count(out missing)==6,
     "second signed lock in the same session uses its own authority and restores all six denies");
   Reject<Exception>(()=>next.Prepare(true,prior.Permit),"prior release cannot unlock a new delegation");
   Check(!previous.RetireClosed()&&old.Removed==0,"a new lock cannot cause same-boot retirement");
   old.Boot=DateTime.UtcNow.AddMinutes(3).Ticks;old.FileTime=old.Boot+1;
   Check(!previous.RetireClosed()&&old.Removed==0,"OS file newer than boot prevents cleanup");
   old.FileTime=1;old.BadLog=true;
   Reject<InvalidDataException>(()=>previous.RetireClosed(),"cleanup requires exact recovery activation at boot");
   old.BadLog=false;old.Unexpected=true;
   Reject<InvalidDataException>(()=>previous.RetireClosed(),"a system policy cannot be mistaken for the archived image");
   old.Unexpected=false;old.BadDisk=true;
   Reject<InvalidDataException>(()=>previous.RetireClosed(),"wrong recovery bytes cannot be removed");
   old.BadDisk=false;
   File.Move(prior.Permit,prior.Permit+".missing");
   try{Reject<Exception>(()=>previous.RetireClosed(),"cleanup requires the original keeper's signed permit");}
   finally{File.Move(prior.Permit+".missing",prior.Permit);}
   Check(old.Removed==0&&previous.RetireClosed()&&previous.RetireClosed()&&old.Removed==1&&
     !SignedProtection.Deferred().Any()&&flow.Locked&&next.Count(out missing)==6&&League.Current().record.id==next.record.id,
     "idempotent old cleanup never touches the new signed lock or any original ACL");
   next.Prepare(true,permit);
   flow.CacheText(SignedLeague.Archive(pair),true);
   Check(flow.Release(pair[0].Pair)==SignedProtection.UnlockedNow&&host.Removed==0,
     "a second keeper can release the new lock immediately");
   flow.FinishAccess();
   host.Boot=DateTime.UtcNow.AddMinutes(4).Ticks;
   Check(flow.RetireClosed()&&League.Current()==null&&next.OriginalsExecutable(),"both authorized releases finish independently");
 }
 // Simulate a game patch by giving existing EXEs fresh NTFS identities.
 // Keep the old files openable by name so we can verify their ACLs later.
 static void PatchGame(League g,Machine host,SignedProtection flow,string binding,int updated){
   for(int i=0;i<updated;i++){
     string path=g.PathAt(i);
     File.Move(path,path+".old");
     File.WriteAllBytes(path,File.ReadAllBytes(path+".old"));
   }
   int lost;
   Check(g.Count(out lost)==League.Parts.Length-updated&&lost==updated&&!g.OriginalsExecutable(),
     "updated files are not accepted as the originals for lock verification");
   string first=g.PathAt(0);
   File.WriteAllBytes(first,new byte[0]);
   var incomplete=flow.InspectRecovery();
   Check(incomplete.Invalid&&!incomplete.Allowed,"an incomplete patch cannot trigger completion");
   File.WriteAllBytes(first,File.ReadAllBytes(g.PathAt(1)));
   Check(flow.InspectRecovery().Invalid&&!flow.InspectRecovery().Allowed,"unrelated product in a game slot cannot complete recovery");
   Reject<InvalidDataException>(()=>flow.Release(binding),"mismatched replacement blocks immediate release");
   File.WriteAllBytes(first,File.ReadAllBytes(first+".old"));
   using(var t=new Target(first,true))t.Change(true);
   try{
     Reject<InvalidDataException>(()=>flow.Release(binding),"a different file's deny rule is never removed");
     Check(!Target.CanExecute(first)&&!flow.InspectRecovery().Allowed,"restricted replacement remains untouched");
   }finally{using(var t=new Target(first,true))t.Change(false);}
   var status=flow.InspectRecovery();
   Check(status.Updated==updated&&status.Missing==0&&status.Restricted==League.Parts.Length-updated&&
     status.Allowed==(updated==League.Parts.Length)&&!status.AccessVerified,"distinguish updated game files from missing ones");
   Reject<InvalidDataException>(()=>flow.FinishAccess(),"the status display alone cannot close the old delegation");
   host.Blocked=true;
   try{Reject<InvalidDataException>(()=>flow.Release(binding),"updated files still need the live probe");}
   finally{host.Blocked=false;}
   Check(!File.Exists(g.record.file+".wdac-access")&&g.Count(out lost)==League.Parts.Length-updated,
     "rejected release leaves original restrictions and the pending record intact");
 }
 internal static void Run(string temp,X509Certificate2 cert,bool upgrade,bool managed=false,int updated=0){
   string work=Path.Combine(temp,managed?"managed":upgrade?"upgrade":"new"+updated);
   Directory.CreateDirectory(work);
   Pact.Store=Path.Combine(work,"records");
   string key=Path.Combine(work,"export.pkey");
   var game=League.Inspect(Path.GetFullPath("fixture-game"));
   game.Issue(key);
   var g=League.Current();var p=g.record;
   string secret;var friend=Pact.Friend(key,out secret);
   File.Move(key,Path.Combine(work,"custodian.pkey"));
   string receipt=Path.Combine(work,"friend.receipt"),permit=Path.Combine(work,"friend.release");
   Pact.Save(receipt,friend.Sign(secret,false));
   Pact.Save(permit,friend.Sign(secret,true));
   g.Prepare(false,receipt);
   if(upgrade){
     g.Update(false);File.Move(g.Pending,g.Marker);
     Pact.Save(p.file+".copy-v1",CopyPolicy.Id);
   }
   var host=new Machine{Owner=p,Legacy=upgrade,Managed=managed};
   var flow=new SignedProtection(g,host);
   string request=flow.Request();
   Pact.Save(flow.RequestFile,request);
   var tag=SignedLeague.AcceptRequest(friend,request,SignedLeague.LocalTag(friend));
   var pair=SignedLeague.Issue(friend,secret,tag,cert);
   string guard=Path.Combine(work,"out.plguard"),restore=Path.Combine(work,"held.plrestore");
   Pact.Save(guard,pair[0].Text);Pact.Save(restore,SignedLeague.Archive(pair));
   if(managed){RunManaged(work,g,host,flow,pair,guard,restore,permit);return;}
   string binding=pair[0].Pair;
   int missing;
   host.External=false;
   Reject<InvalidDataException>(()=>flow.Cache(guard,false),"local copy of policy signing key rejected");
   host.External=true;
   flow.Cache(guard,false);
   Check(!flow.Started&&!flow.Verified&&g.Count(out missing)==(upgrade?6:0),"guard import is not installation");
   Reject<InvalidDataException>(()=>flow.Lock("wrong"),"changed guard at confirmation");
   host.Secure=false;
   Reject<InvalidDataException>(()=>flow.Lock(binding),"secure boot required before any Windows change");
   host.Secure=true;host.External=false;
   Reject<InvalidDataException>(()=>flow.Lock(binding),"pending guard rechecked at activation");
   host.External=true;
   host.Active=pair[0];
   Reject<InvalidDataException>(()=>flow.Lock(binding),"foreign deployment with coincident identity is not overwritten");
   host.Active=null;host.Fail=true;
   Reject<IOException>(()=>flow.Lock(binding),"failed deployment does not fall back to ACL lock");
   Check(!flow.Started&&host.Applied==0&&g.Count(out missing)==(upgrade?6:0),"definite pre-install error leaves initial state unchanged");
   host.Fail=false;
   if(!upgrade){
     host.Timeout=true;
     Reject<TimeoutException>(()=>flow.Lock(binding),"timeout after submission");
     host.Active=null;host.Applied=0;
     Reject<InvalidDataException>(()=>flow.Lock(binding),"same-boot absence is not proof of failure");
     host.Boot=DateTime.UtcNow.AddMinutes(1).Ticks;
     Check(flow.Lock(binding)==SignedProtection.NotInstalled&&!flow.Started,"a failed attempt can be reset after verified absence on next boot");
     host.Boot=1;
     Reject<TimeoutException>(()=>flow.Lock(binding),"timeout after actual installation");
     host.Timeout=false;
     Check(flow.Started&&host.Applied==1&&g.Count(out missing)==0,"ambiguous result keeps custody before any ACL edits");
     Reject<InvalidDataException>(()=>flow.VerifyAfterRestart(binding),"verification cannot resume an interrupted install or change ACLs");
     Reject<Exception>(()=>Delegation.Cancel(p,true),"cannot cancel submitted guard");
   }
   flow=new SignedProtection(League.Current(),host);
   Check(flow.Lock(binding)==SignedProtection.LockedNow&&host.Applied==1&&flow.Locked&&!flow.Verified,"confirmed live lock without restart or duplicate install");
   Check(File.Exists(g.Marker)&&!File.Exists(g.Pending)&&!flow.BootVerified&&flow.NeedsObservation,"live state and deferred check");
   Check(App.TestBanner(g,flow,false),"WPF shows green immediately, no reboot action and a usable unlock control");
   Check(!flow.ObserveLock()&&flow.NeedsObservation&&host.Applied==1,"same boot does not certify persistence");
   Check(g.Count(out missing)==6&&CopyPolicy.Requested(g)==upgrade,"six real restrictions and old policy preserved");
   Reject<InvalidDataException>(()=>flow.Finish(false),"cannot finalize before restart");
   Check(flow.VerifyAfterRestart(binding)==SignedProtection.Restart&&host.Applied==1,"same boot retry stays pending");
   host.Boot=DateTime.UtcNow.AddMinutes(1).Ticks;
   host.FileTime=host.Boot+1;
   Check(flow.VerifyAfterRestart(binding)==SignedProtection.Restart,"OS policy timestamp is checked independently of the user record");
   host.FileTime=1;
   host.BadDisk=true;
   Reject<InvalidDataException>(()=>flow.Lock(binding),"modified installed file");
   host.BadDisk=false;host.Unexpected=true;
   Reject<InvalidDataException>(()=>flow.Lock(binding),"system policy must not be touched");
   host.Unexpected=false;
   Reject<InvalidDataException>(()=>flow.VerifyAfterRestart("other"),"reboot verification binds to approved pair");
   host.BadLog=true;
   Reject<InvalidDataException>(()=>flow.ObserveLock(),"no boot attestation on missing activation");
   Check(App.TestBanner(g,flow,true),"failed boot verification replaces green status and provides a recheck");
   host.BadLog=false;host.Secure=false;
   Reject<InvalidDataException>(()=>flow.ObserveLock(),"secure boot still required after restart");
   host.Secure=true;
   Check(!flow.BootVerified&&flow.ObserveLock()&&flow.BootVerified&&!flow.NeedsObservation&&!flow.Verified&&host.Applied==1,
     "post-login observation verifies the reboot without redeploying or claiming a privileged disk check");
   Check(App.TestBanner(g,flow,false),"WPF status stays green after successful silent observation");
   Check(flow.VerifyAfterRestart(binding)==0&&flow.Verified&&host.Applied==1,"signed policy and originals confirmed after reboot without redeployment");
   flow.Finish(false);flow.Inspect();
   Check(File.Exists(g.Marker)&&!File.Exists(g.Pending)&&BlockAlerts.Eligible(g,p.id,flow),"signed active marker and block alerts");
   Reject<Exception>(()=>flow.Release(binding),"recovery requires original signed permission");
   g.Prepare(true,permit);
   Reject<FileNotFoundException>(()=>flow.Release(binding),"ordinary release alone cannot withdraw a signed policy");
   Reject<InvalidDataException>(()=>flow.Cache(guard,true),"enforcement file is not a restore file");
   if(!upgrade){
     File.Delete(flow.GuardFile);
     Check(!flow.Verified,"missing public cache is not treated as verified");
   }
   // The same signed and externally held archive is transported in bounded
   // chunks. Duplicate/out-of-order delivery, a torn fragment, a changed pin
   // and receipt substitution must not advance OS state.
   string archive=SignedLeague.ReadText(restore),proof=File.ReadAllText(permit);
   string pin=RecoveryParts.Binding(pair[0]);
   var parts=RecoveryParts.Split(p,proof,archive,pin).ToArray();
   Check(parts.Length>1&&parts.All(part=>DevicePackets.Utf.GetByteCount(DevicePackets.Json().Serialize(part))<=6128),
     "signed recovery fits authenticated mailbox envelopes");
   Reject<InvalidDataException>(()=>RecoveryParts.Split(p,proof,archive,new string('0',64)).ToArray(),"wrong policy binding rejected");
   Reject<Exception>(()=>RecoveryParts.Split(p,File.ReadAllText(receipt),archive,pin).ToArray(),"receipt cannot send a restore");
   var receiving=new RecoveryParts();
   foreach(var part in parts.Skip(1).Reverse()){
     if(receiving.Add(part)!=null||receiving.Add(part)!=null)throw new Exception("Accepted incomplete recovery");
   }
   var modified=new System.Collections.Generic.Dictionary<string,object>(parts[1]);
   modified["text"]=new string('Z',((string)parts[1]["text"]).Length);
   Reject<InvalidDataException>(()=>receiving.Add(modified),"inconsistent duplicate chunk rejected");
   var saved=DevicePackets.Json().Serialize(receiving);
   var resumed=DevicePackets.Json().Deserialize<RecoveryParts>(saved);
   Check(!File.Exists(flow.RecoveryFile)&&host.Applied==1,"partial transfer does not authorize a change");
   string complete=resumed.Add(parts[0]);
   Check(complete==archive&&RecoveryParts.Verify(p,complete,pin)==pin,"complete archive reconstructed after restart");
   if(upgrade)flow.Cache(restore,true);
   else flow.CacheText(complete,true);
   Check(flow.ReadBundle(flow.RecoveryFile,true).Original.Text==pair[0].Text,"custodian archive preserves original signed comparison bytes");
   Reject<InvalidDataException>(()=>flow.Release("foreign"),"wrong recovery pair");
   Reject<InvalidDataException>(()=>flow.Lock(binding),"no new deployment after release consent");
   host.Boot=1;
   if(!upgrade){
     host.BadLog=true;
     Reject<InvalidDataException>(()=>flow.Release(binding),"a recovery readback alone cannot restore execute permissions");
     Check(host.Applied==2&&host.Removed==0&&flow.HasRestoreReadback&&g.Count(out missing)==6,
       "interruption after a signed update leaves the older pending state recoverable");
     host.BadLog=false;host.Blocked=true;
     Reject<InvalidDataException>(()=>flow.Release(binding),"a blocked live probe prevents immediate release");
     Check(!flow.InspectRecovery().Allowed&&g.Count(out missing)==6,"failed live checks preserve all six restrictions");
     host.Blocked=false;host.BadDisk=true;
     Reject<InvalidDataException>(()=>flow.Release(binding),"a mismatching recovery file is not authorization");
     host.BadDisk=false;
     string original=g.PathAt(0),moved=original+".absent";
     File.Move(original,moved);
     try{
       Check(flow.Release(binding)==SignedProtection.Restart&&!flow.InspectRecovery().Allowed&&
         g.Count(out missing)==5&&missing==1,"an absent original cannot produce a partial or false immediate unlock");
     }finally{File.Move(moved,original);}
     if(updated!=0)PatchGame(g,host,flow,binding,updated);
     Check(flow.Release(binding)==SignedProtection.UnlockedNow&&host.Applied==2&&host.Removed==0&&g.Count(out missing)==0,
       "upgrade a six-file pending legacy release in place without reboot or duplicate deployment");
     var current=flow.InspectRecovery();
     Check(current.AccessVerified&&!current.Restarted.Value&&current.Updated==updated&&g.InspectRelease().Executable,
       "matching signed recovery and all six current executables verified, updated = "+updated);
     if(updated==0)Check(g.OriginalsExecutable(),"unchanged originals remain executable");
     for(int i=0;i<updated;i++){
       string old=g.PathAt(i)+".old";
       Check(!Target.CanExecute(old),"displaced ACL not touched");
       File.Delete(old);
     }
     Reject<InvalidDataException>(()=>flow.Finish(true),"cannot mark the policy retired on live access");
     host.BadLog=true;
     Reject<InvalidDataException>(()=>flow.FinishAccess(),"the desktop independently checks the recovery event");
     Check(League.Current()!=null&&!SignedProtection.Deferred().Any(),"unverified access cannot retire or announce completion");
     host.BadLog=false;
     flow=new SignedProtection(League.Current(),host);
     flow.FinishAccess();
     Check(League.Current()==null&&SignedProtection.Deferred().Single()==p.file&&host.Removed==0,
       "resume after admin exit, close the delegation and retain the restoration record");
     Reject<Exception>(()=>flow.Release(binding),"a closed approval cannot be applied twice");
     Check(!flow.RetireClosed()&&host.Removed==0,"same-boot cleanup does nothing");
     Check(App.TestReleased(),"the completed Windows view is green and a new invitation is possible");
     File.Move(original,moved);
     try{Check(!App.TestReleased(),"a past receipt cannot claim a missing game is currently executable");}
     finally{File.Move(moved,original);}
     CheckNextLock(work,cert,host,flow,g);
     return;
   }
   Check(flow.Release(binding)==SignedProtection.Restart&&host.Applied==2&&host.Removed==0,"only signed v2 is installed before reboot");
   var observed=flow.InspectRecovery();
   Check(observed.Loaded&&!observed.Allowed&&observed.Restricted==6&&observed.Restarted==false&&observed.Legacy==upgrade,
     "recovery activation cannot mark a fully locked or legacy installation as available");
   Check(flow.Release(binding)==SignedProtection.Restart&&host.Applied==2&&g.Count(out missing)==6,"no early removal or ACL release");
   Reject<InvalidDataException>(()=>flow.Finish(true),"cannot complete pending recovery");
   host.Boot=DateTime.UtcNow.AddMinutes(2).Ticks;
   host.FileTime=host.Boot+1;
   Check(flow.Release(binding)==SignedProtection.Restart&&host.Removed==0,"recovery file newer than last restart cannot be retired");
   host.FileTime=1;
   host.Unexpected=true;
   Reject<InvalidDataException>(()=>flow.Release(binding),"refuse unowned recovery policy");
   host.Unexpected=false;
   flow=new SignedProtection(League.Current(),host);
   Check(flow.Release(binding)==0&&host.Removed==1&&host.Active==null,"matched recovery retired after restart");
   Check(g.Count(out missing)==0&&missing==0&&!CopyPolicy.Requested(g),"all original ACLs restored");
   flow.Finish(true);
   Check(League.Current()==null,upgrade?"legacy upgrade completed":"new signed flow completed");
   Reject<Exception>(()=>flow.Release(binding),"closed delegation cannot replay");
 }
}
