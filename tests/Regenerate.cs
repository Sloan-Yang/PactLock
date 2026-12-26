using System;
using System.IO;

// Runs only against the disposable fixtures created by Persistence.ps1.
static class Regenerate {
 static void Check(bool ok,string test){
   if(!ok)throw new Exception(test);
   Console.WriteLine("PASS "+test);
 }
 static void Refuse(Action action,string test){
   try{action();}
   catch(Exception){Console.WriteLine("PASS "+test);return;}
   throw new Exception(test);
 }
 static string Sign(string key,string name){
   string secret;
   var friend=Pact.Friend(key,out secret);
   string receipt=friend.Sign(secret,false);
   Pact.Save(name+".receipt",receipt);
   Pact.Save(name+".release",friend.Sign(secret,true));
   return "Pact1-paired|"+friend.id+"|"+friend.pub+"|"+receipt.Split('|')[2];
 }
 static string Reply(Pact draft,string name){
   new Pact{id=draft.id,label=draft.label}.ExportKey(name+".pkey");
   return Sign(name+".pkey",name);
 }
 static Pact Draft(Pact p){
   return Pact.Draft(p.id.Substring(32),p.label,p.path,Path.GetDirectoryName(p.file));
 }
 internal static void Run(string folder){
   Pact.Store=Path.GetFullPath("replacement-records");
   string exe=Path.GetFullPath("ReplaceFixture.exe");
   foreach(var part in League.Parts)
     Refuse(()=>League.RequireOtherProgram(Path.Combine(folder,part)),"League must use the signed flow: "+part);
   var copy=Path.GetFullPath("renamed-game.exe");
   File.Copy(Path.Combine(folder,League.Parts[0]),copy);
   Refuse(()=>League.RequireOtherProgram(copy),"known internal game name cannot opt out via generic EXE");
   File.Copy(typeof(Regenerate).Assembly.Location,exe);
   Pact old;
   using(var t=new Target(exe,false))old=Pact.Create(t,Path.GetFullPath("old.pkey"));
   Sign("old.pkey","old");
   File.Delete("old.pkey");
   old=Pact.Load(old.file);
   Refuse(()=>Delegation.Begin(Draft(old),false,"old.receipt",old),"failed export cannot overwrite an existing file");
   Check(File.Exists(old.file)&&old.ValidToken("old.receipt",false),"old receipt remains usable on export failure");
   var next=Delegation.Begin(Draft(old),false,Path.GetFullPath("next.pkey"),old);
   Check(next.id!=old.id&&next.pub!=old.pub&&!File.Exists(old.file)&&
     Directory.GetFiles(Pact.Store,"*.pact").Length==1,"replace a lost export after restart without duplicating records");
   Sign("next.pkey","next");
   File.Move("next.pkey","friend-next.pkey");
   Refuse(()=>next.Apply("old.receipt",false,exe),"new record rejects original receipt");
   Refuse(()=>old.Apply("old.receipt",false,exe),"stale window cannot lock a retired record");
   Refuse(()=>old.Hold("old.receipt",false),"stale window cannot resurrect a temporary lock");
   Check(Target.CanExecute(exe),"changing a key never modifies execution permission");
   next.Apply("next.receipt",false,exe);
   Refuse(()=>Delegation.Begin(Draft(next),false,null,next),"active lock cannot switch to a new custodian");
   Refuse(()=>Delegation.Cancel(next,false),"active lock cannot be cancelled");
   Refuse(()=>next.Apply("old.release",true,exe),"old key cannot authorize release");
   Check(!Target.CanExecute(exe),"denied regeneration leaves the active lock intact");
   next.Apply("next.release",true,exe);
   Check(Target.CanExecute(exe),"new custodian authorizes release");

   var cancel=Delegation.Begin(Draft(old),false,Path.GetFullPath("cancel.pkey"));
   Sign("cancel.pkey","cancel");
   Delegation.Cancel(cancel,false);
   Check(File.Exists("cancel.pkey")&&File.Exists(cancel.file+".cancelled")&&!File.Exists(cancel.file)&&Target.CanExecute(exe),
     "cancel leaves the exported key and EXE intact, and retires the draft");
   Refuse(()=>cancel.Apply("cancel.receipt",false,exe),"a cancelled offline record cannot accept a late receipt");
   var pending=Delegation.Begin(Draft(old),false,null);
   DeviceVault.RememberOwner(pending,false,false);
   string late=Reply(pending,"cancel-late");
   Delegation.Cancel(pending,false);
   bool ownerGame,release;
   Check(DeviceVault.LastOwner(out ownerGame,out release)==null&&DeviceVault.Drafts()=="","cancel prevents remote resume after restart");
   Refuse(()=>Delegation.Accept(pending,false,false,late),"cancel rejects a delayed online approval");
   var confirmed=Delegation.Begin(Draft(old),false,null);
   Delegation.Accept(confirmed,false,false,Reply(confirmed,"cancel-ready"));
   confirmed=Pact.Load(confirmed.file);
   Check(confirmed.Received(false)!=null,"paired receipt is ready before confirmation");
   Delegation.Cancel(confirmed,false);
   Check(!File.Exists(confirmed.file)&&Target.CanExecute(exe),"cancel after receiving a receipt leaves the EXE runnable");
   var remote=Delegation.Begin(Draft(old),false,null);
   Check(remote.id!=pending.id&&remote.id!=confirmed.id,"restart after cancellation creates a fresh invitation");
   string delayed=Reply(remote,"late");
   var resumed=Delegation.Begin(Draft(old),false,null);
   Check(resumed.id==remote.id,"normal reopen retains the pending remote ID");
   var fresh=Delegation.Begin(Draft(old),false,null,resumed);
   Check(fresh.id!=resumed.id,"explicit replacement rotates a pending remote ID");
   Check(DeviceVault.Drafts()==fresh.id,"only the new invitation remains eligible for queued delivery");
   Refuse(()=>Delegation.Accept(remote,false,false,delayed),"late reply cannot revive an abandoned remote request");
   Refuse(()=>Delegation.Accept(fresh,false,false,delayed),"late reply does not match the new request");
   Delegation.Accept(fresh,false,false,Reply(fresh,"remote"));
   Check(DeviceVault.Drafts()=="","verified receipt retires the pending invitation");
   var temp=Delegation.Begin(Draft(fresh),false,Path.GetFullPath("held.pkey"),Pact.Load(fresh.file));
   Check(temp.Received(false)==null&&File.Exists("remote.pkey"),"replace verified remote receipt without deleting a custodian key");
   Sign("held.pkey","held");
   File.Move("held.pkey","friend-held.pkey");
   using(var hold=temp.Hold("held.receipt",false))
     Refuse(()=>Delegation.Begin(Draft(temp),false,null,temp),"temporary hold cannot be replaced");
   Refuse(()=>Delegation.Cancel(temp,false),"stopped temporary hold still needs the custodian");
   temp.ReleaseHold("held.release",null);

   var game=League.Inspect(folder);
   game.Issue(Path.GetFullPath("game.pkey"));
   Sign("game.pkey","game");
   File.Delete("game.pkey");
   game=League.Current();
   game.Prepare(false,"game.receipt");
   var before=new SignedProtection(game);
   Pact.Save(before.RequestFile,"prepared");
   Pact.Save(before.GuardFile,"not installed");
   var replacement=Delegation.Begin(game.Draft(),true,null,game.record);
   Check(League.Current()==null,"game can restart after a staged receipt and cancelled administrator prompt");
   Refuse(()=>new SignedProtection(game).Lock(null),"stale administrator prompt cannot lock a replaced game");
   Delegation.Accept(replacement,true,false,Reply(replacement,"game-remote"));
   game=League.Current();
   game.Prepare(false,game.record.Received(false));
   using(var part=new Target(game.PathAt(0),true))part.Change(true);
   try{
     Refuse(()=>Delegation.Begin(game.Draft(),true,null,game.record),"partial game restriction prevents regeneration");
   }finally{using(var part=new Target(game.PathAt(0),true))part.Change(false);}
   Pact.Save(game.record.file+".copy-v1",CopyPolicy.Id);
   Refuse(()=>Delegation.Cancel(game.record,true),"copy protection prevents cancellation");
   File.Delete(game.record.file+".copy-v1");
   string intent=game.record.file+".wdac-started";
   Pact.Save(intent,"interrupted");
   Refuse(()=>Delegation.Cancel(game.record,true),"WDAC submission prevents regeneration even before ACLs");
   File.Delete(intent);
   // Simulate a legacy active record without deploying a Windows policy.
   game.Update(false);
   File.Move(game.Pending,game.Marker);
   Refuse(()=>Delegation.Begin(game.Draft(),true,"blocked.pkey",game.record),"locked game cannot be reissued");
   Check(!File.Exists("blocked.pkey"),"no replacement key exported after locking");
   game.Prepare(true,"game-remote.release");
   game.Update(true);
   game.Finish(true);
   Check(League.Current()==null,"new remote key releases all game fixtures");
 }
}
