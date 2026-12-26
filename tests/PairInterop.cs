using System;
using System.IO;
using System.Threading;
using System.Collections.Generic;
using System.Diagnostics;

// A real PairBridge, temporary records and (for local tests only) six
// purpose-built fixtures. Playwright clients must supply valid WebCrypto replies.
class PairInterop {
 // These fixtures test transport only. A second logical owner has a different
 // device tag; no privilege, installer or system-policy operation is allowed.
 sealed class RequestHost : IPolicyHost {
   public string Device(Pact p){return new string('A',64);}
   public void RequirePlatform(){}
   public long LastStartup(){return 1;}
   public bool Managed{get{throw new InvalidOperationException();}}
   public void RequireCustody(SignedLeague.Bundle b,bool current){throw new InvalidOperationException();}
   public System.Collections.IList List(){throw new InvalidOperationException();}
   public bool OnDisk(string id){throw new InvalidOperationException();}
   public long CheckFile(SignedLeague.Bundle b){throw new InvalidOperationException();}
   public bool Matches(SignedLeague.Bundle b){throw new InvalidOperationException();}
   public void CheckActivation(SignedLeague.Bundle b,long boot,bool expected){throw new InvalidOperationException();}
   public void Probe(bool blocked){throw new InvalidOperationException();}
   public void Deploy(SignedLeague.Bundle b){throw new InvalidOperationException();}
   public void RemoveRecovery(League g,SignedLeague.Bundle b,long installed){throw new InvalidOperationException();}
   public void ReleaseLegacy(League g){throw new InvalidOperationException();}
 }
 static void PolicyOwner(bool web){
   RequireTemp();
   var draft=Delegation.Begin(League.Inspect(Path.GetFullPath("fixture-game")).Draft(),true,null);
   Exchange(draft,false);
   var game=League.Current();
   var flow=new SignedProtection(game,new RequestHost());
   string alias;
   Func<string> phase=()=>FriendUnlock.PolicyStatus(game.record,out alias);
   FriendUnlock.RequestPolicy(game,flow);
   if(phase()!="queued")throw new Exception("Request should remain durable while disconnected");
   using(var inbox=new DeviceInbox(()=>{})){
     Action<string> wait=state=>{
       if(!SpinWait.SpinUntil(()=>phase()==state,35000))throw new Exception("Owner expected "+state+", got "+phase());
       Console.WriteLine(state);
     };
     if(web)wait("windows");
     else{
       wait("sent");wait("review");wait("declined");
       if(Console.ReadLine()!="retry")throw new Exception("Missing manual retry");
       FriendUnlock.RequestPolicy(game,flow);
       wait("review");
     }
     int missing;
     if(flow.Started||File.Exists(flow.GuardFile)||game.Count(out missing)!=0)
       throw new Exception("Activity before signing changed a local restriction");
     if(Console.ReadLine()!="done")throw new Exception("Expected final status");
   }
 }
 static void PolicyKeeper(){
   RequireTemp();
   using(var bridge=new PairBridge("",null,state=>{})){
     Console.WriteLine(bridge.Url);
     if(Console.ReadLine()!="sync")throw new Exception("Missing invitation");
     using(var inbox=new DeviceInbox(()=>{})){
       Func<int,FriendUnlock.View> wait=serial=>{
         FriendUnlock.View item=null;
         if(!SpinWait.SpinUntil(()=>{
            item=FriendUnlock.List()[0];return item.signing=="review"&&item.serial==serial;
          },35000))throw new Exception("No valid request for guardian");
         string request,secret;
         var p=FriendUnlock.OnlineSigningKey(item,out secret,out request);
         if(p.id!=item.id||request!=SignedLeague.Request(p,new string('A',64)))throw new Exception("Wrong signer selection");
         Console.WriteLine("review");
         return item;
       };
       var first=wait(1);
       if(Console.ReadLine()!="decline")throw new Exception("Expected decline");
       FriendUnlock.DeclinePolicy(first);
       wait(2);
       bool blocked=false;
       try{FriendUnlock.DeclinePolicy(first);}catch(InvalidDataException){blocked=true;}
       if(!blocked)throw new Exception("Stale approval prompt was accepted");
       if(Console.ReadLine()!="done")throw new Exception("Expected final status");
     }
   }
 }
 static void Exchange(Pact pact,bool release){
   int received=0;
   string shown=null;
   bool cleared=false,bound=false;
   using(var bridge=new PairBridge(pact.Request(release),raw=>{
     Delegation.Accept(pact,!pact.IsTrial&&pact.label==League.Title,release,raw);
     Interlocked.Increment(ref received);
   },state=>{
     if(state.Length==12)shown=state;
     if(state=="bound"||state=="paired")bound=true;
     if(state=="compare"&&shown!=null)cleared=true;
   })){
     Console.WriteLine(bridge.Url);
     string result=Console.ReadLine();
     if(received!=1||!bound||(release?(shown!=null||result!="done bound"):(shown==null||!cleared||result!="next "+shown)))
       throw new Exception("The invitation, desktop code or signed reply did not match");
     Console.Error.WriteLine(release?"PASS release reuses the persistent binding":"PASS desktop and browser codes match and are retired on join");
     string profile=File.ReadAllText(Path.Combine(DeviceVault.Folder,"profile.dpapi"));
     if(profile.Contains("Pact1-")||profile.Contains("agreement")||profile.Contains("signing"))
       throw new Exception("Unprotected device profile");
   }
   if(pact.IsTrial){
     if(pact.pub==null||pact.TrialComplete!=release||pact.file!=null||pact.path!=null||Directory.Exists(Pact.Store))
       throw new Exception("Trial must never create a file or target");
     return;
   }
   var disk=Pact.Load(pact.file);
   if(disk.export!=""||File.ReadAllText(pact.file).Contains("Pact1-key")||Directory.GetFiles(Pact.Store,"*.pkey",SearchOption.AllDirectories).Length>0)
     throw new Exception("Requester should only have the public key");
   disk.Verify(disk.Inbox(release),release);
   bool duplicate=false;
   try{disk.Receive(File.ReadAllText(disk.Inbox(release)),release);}
   catch{duplicate=true;}
   if(!duplicate)throw new Exception("Unexpected second reply");
   if(release){
     // A torn cache entry must never count as a permit or prevent a
     // subsequent valid delivery. Exercise both recovery and rejection.
     string permit=File.ReadAllText(disk.Received(true));
     File.WriteAllText(disk.Inbox(true),"broken");
     if(disk.Received(true)!=null)throw new Exception("Damaged permit accepted");
     bool rejected=false;
     try{disk.Receive(File.ReadAllText(disk.Inbox(false)),true);}catch{rejected=true;}
     if(!rejected||File.ReadAllText(disk.Inbox(true))!="broken")throw new Exception("Invalid replacement accepted");
     disk.Receive(permit,true);
     disk.Verify(disk.Received(true),true);
     Console.Error.WriteLine("PASS damaged cache recovery requires a valid permit");
   }
 }
 static void RequireTemp(){
   string temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\');
   var work=new DirectoryInfo(Environment.CurrentDirectory);
   Guid unique;
   if(work.Parent==null||!String.Equals(work.Parent.FullName,temp,StringComparison.OrdinalIgnoreCase)||
      !work.Name.StartsWith("PactInterop-")||!Guid.TryParseExact(work.Name.Substring(12),"N",out unique))
     throw new Exception("Expected an isolated PactInterop directory");
 }
 static void DirectOwner(bool running,bool request=false){
   RequireTemp();
   string exe=Path.GetFullPath("FriendFixture-"+Guid.NewGuid().ToString("N")+".exe");
   File.Copy(typeof(PairInterop).Assembly.Location,exe);
   var holds=new Dictionary<string,Target>();
   try{
     Pact draft;
     using(var t=new Target(exe,false))draft=Delegation.Begin(Pact.Draft(t.id,Path.GetFileName(exe),exe,Pact.Store),false,null);
     Exchange(draft,false);
     var p=Pact.Load(draft.file);
     if(!Target.CanExecute(exe))throw new Exception("Unexpected pre-existing restriction");
     if(running)holds.Add(p.id,p.Hold(p.Received(false),false));
     else{
       p.Apply(p.Received(false),false,p.path);
       if(Target.CanExecute(exe))throw new Exception("Temporary fixture was not restricted");
     }
     Console.WriteLine("locked");
     Exception failed=null;
     using(var done=new ManualResetEventSlim(false))
     using(var monitor=new DeviceInbox(()=>{},null,permit=>{
       try{
         if(permit.pact.id!=p.id||permit.game||permit.pact.export!="")throw new Exception("Unexpected record");
         string token=FriendUnlock.Take(permit);
         if(token==null)throw new Exception("Missing verified direct permit");
         if(File.Exists(p.file+".done")||(running?holds.Count!=1:Target.CanExecute(exe))||FriendUnlock.Take(permit)!=null)
           throw new Exception("Receiving a permit must keep the lock and reject a replay");
       }catch(Exception error){failed=error;}
       done.Set();
     },interactive:request)){
       if(request){
         DeviceVault.RememberOwner(p,false,true);
         NativeMail.Edit(s=>s.Send(p,true,System.Linq.Enumerable.Single(s.me.contacts.Keys)));
         FriendUnlock.Wake();
       }
       if(!done.Wait(TimeSpan.FromSeconds(55)))throw new Exception("No direct grant received by Windows");
       if(failed!=null)throw failed;
       Console.WriteLine("pending");
       if(Console.ReadLine()!="confirm")throw new Exception("Missing local confirmation");
       if(File.Exists(p.file+".done")||(running?holds.Count!=1:Target.CanExecute(exe)))
         throw new Exception("Lock changed before confirmation");
       p.ConfirmRelease(p.Received(true),exe,holds);
       FriendUnlock.Wake();
       if(!Target.CanExecute(exe)||holds.Count!=0||!p.ValidToken(p.file+".done",false))
         throw new Exception("Local confirmation failed");
       Console.WriteLine("restored");
       if(Console.ReadLine()!="done")throw new Exception("Missing confirmation on guardian");
     }
     Console.Error.WriteLine("PASS Windows keeps the lock until local confirmation, replay ignored");
   }finally{
     foreach(var handle in holds.Values)handle.Dispose();
     File.Delete(exe);
   }
 }
 static void DirectGuardian(){
   RequireTemp();
   using(var monitor=new DeviceInbox(()=>{})){
     using(var bridge=new PairBridge("",null,state=>{})){
       Console.WriteLine(bridge.Url);
       if(Console.ReadLine()!="saved")throw new Exception("Missing invitation");
       var rows=FriendUnlock.List();
       if(rows.Length!=1||!rows[0].hasKey||rows[0].phase!="waiting")throw new Exception("Local key not saved");
       if(DevicePackets.Utf.GetString(DeviceVault.Load()).Contains("Pact1-key|")||
          File.ReadAllText(Path.Combine(DeviceVault.Folder,"custody.dpapi")).Contains("Pact1-key|"))
         throw new Exception("Key exposed in profile or on disk");
       bool denied=false;
       try{FriendUnlock.Give(rows[0].link,rows[0].id);}catch(InvalidDataException){denied=true;}
       if(!denied)throw new Exception("Premature grant");
     }
     Console.WriteLine("closed");
     if(!SpinWait.SpinUntil(()=>FriendUnlock.List()[0].phase=="locked",30000))throw new Exception("Missing announcement");
     // A new random loopback origin uses the same DPAPI key.
     using(var bridge=new PairBridge("",null,state=>{})){
       Console.WriteLine(bridge.Url);
       if(Console.ReadLine()!="done"||FriendUnlock.List()[0].phase!="released")throw new Exception("No release acknowledgement");
     }
   }
   Console.Error.WriteLine("PASS Windows guardian retained the key across origins, sent one grant and received completion");
 }
 static void GameExchange(){
   RequireTemp();
   var game=League.Inspect(Path.GetFullPath("fixture-game"));
   var draft=Delegation.Begin(game.Draft(),true,null);
   if(Directory.Exists(Pact.Store))throw new Exception("Draft must stay in memory");
   Exchange(draft,false);
   var g=League.Current();
   if(g==null||g.record.id!=draft.id||File.Exists(g.Marker)||File.Exists(g.Pending))
     throw new Exception("Receipt must not change access until local confirmation");
   string receipt=g.record.Received(false);
   g.Prepare(false,receipt);
   bool needsSigner=false;
   try{new SignedProtection(g).Lock(null);}catch(FileNotFoundException){needsSigner=true;}
   if(!needsSigner||File.Exists(g.Marker))throw new Exception("A paired receipt alone must not lock the game");
   // The remote compatibility fixture represents an existing v1 ACL-only
   // delegation. Signed OS transitions are exercised separately in custody CI.
   g.Update(false);g.CheckOriginals();
   File.Move(g.Pending,g.Marker);
   g=League.Current();
   int lost;
   if(g.Count(out lost)!=6||!File.Exists(g.Marker))throw new Exception("Missing game restrictions");
   bool rejected=false;
   try{g.Prepare(true,receipt);}catch{rejected=true;}
   if(!rejected||File.Exists(g.Permit))throw new Exception("Receipt cannot authorize release");
   Exchange(g.record,true);
   if(g.Count(out lost)!=6)throw new Exception("Remote side changed access without local confirmation");
   g.Prepare(true,g.record.Received(true));
   g.record.Verify(g.Permit,true);
   g.Update(true);
   g.Finish(true);
   if(League.Current()!=null||g.Count(out lost)!=0||lost!=0)throw new Exception("Release did not finish");
   Console.Error.WriteLine("PASS paired game receipt, six real temporary locks and signed restore");
 }
 static int Main(string[] args){
   Trace.Listeners.Add(new TextWriterTraceListener(Console.Error));Trace.AutoFlush=true;
   Pact.Store=Path.Combine(Environment.CurrentDirectory,"paired-"+Guid.NewGuid().ToString("N"));
   try{
     if(args.Length==1&&args[0].StartsWith("--native"))return NativeInterop.Run(args[0]);
     if(args.Length==1&&args[0]=="--direct-owner"){DirectOwner(false);return 0;}
     if(args.Length==1&&args[0]=="--direct-request"){DirectOwner(false,true);return 0;}
     if(args.Length==1&&args[0]=="--direct-running"){DirectOwner(true);return 0;}
     if(args.Length==1&&args[0]=="--direct-guardian"){DirectGuardian();return 0;}
     if(args.Length==1&&args[0]=="--direct-policy"){PolicyOwner(false);return 0;}
     if(args.Length==1&&args[0]=="--direct-policy-web"){PolicyOwner(true);return 0;}
     if(args.Length==1&&args[0]=="--direct-policy-keeper"){PolicyKeeper();return 0;}
     if(args.Length>0&&args[0]=="--trial"){
       var demo=Pact.Trial();
       Exchange(demo,false);
       if(Array.IndexOf(args,"--notify")>=0){
         using(var eventReceived=new ManualResetEventSlim(false))
         using(var monitor=new DeviceInbox(()=>eventReceived.Set())){
           Console.WriteLine("watching");
           if(eventReceived.Wait(TimeSpan.FromMilliseconds(1500)))throw new Exception("Duplicate notification");
           Console.WriteLine("ready");
           if(!eventReceived.Wait(TimeSpan.FromSeconds(20)))throw new Exception("Foreground notification missing");
           Console.Error.WriteLine("PASS native Windows notification with page closed");
         }
       }
       Exchange(demo,true);
       Console.Error.WriteLine("PASS in-memory pairing rehearsal, no program or record created");
       return 0;
     }
     if(args.Length==1&&args[0]=="--fixtures"){GameExchange();return 0;}
     var pact=Pact.Draft(new string('0',24),"示例程序.exe","example.exe",Pact.Store);
     DeviceVault.Resume(pact);
     var reopened=Pact.Draft(new string('0',24),"示例程序.exe","example.exe",Pact.Store);
     DeviceVault.Resume(reopened);
     if(pact.id!=reopened.id||pact.file!=reopened.file)throw new Exception("Lost offline draft");
     Exchange(pact,false);
     DeviceVault.Finish(pact);
     var loaded=Pact.Load(pact.file);
     Exchange(loaded,true);
     loaded.Verify(loaded.Inbox(false),false);
     return 0;
   }catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}
 }
}
