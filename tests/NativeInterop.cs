using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Two independent Windows processes, each with an isolated DPAPI folder.
// This fixture uses only the loopback service. No game, ACL or UAC calls.
static class NativeInterop {
 static DeviceInbox inbox;
 static int notices;
 static string refreshedRequest;
 static void Refresh(){
   var mail=NativeMail.View();
   var request=mail==null?null:mail.Requests(FriendUnlock.List()).FirstOrDefault();
   if(request!=null)Volatile.Write(ref refreshedRequest,NativeMail.Text(request,"id"));
 }
 static void Assert(bool ok,string stage){if(!ok)throw new Exception("Native integration: "+stage);}
 static NativeMail Until(string stage,Func<NativeMail,bool> check){
   var watch=Stopwatch.StartNew();
   while(watch.Elapsed.TotalSeconds<28){
     var m=NativeMail.View();
     if(m!=null&&check(m))return m;
     Thread.Sleep(120);
   }
   throw new TimeoutException("Native timeout: "+stage+" ("+inbox.Connection+")");
 }
 static string Current(Map row){return NativeMail.Text(row,"state");}
 static void Disconnect(){
   if(inbox==null)return;
   inbox.Dispose();
   Assert(inbox.Stopped.Wait(12000),"inbox stopped before removing the encrypted vault");
   inbox=null;
 }
 static void Connect(){
   inbox=new DeviceInbox(()=>Interlocked.Increment(ref notices),Refresh,interactive:true);
   Until("subscription",s=>inbox.Connection=="实时在线");
 }
 static void Ready(Process child,string expected){
   var read=child.StandardOutput.ReadLineAsync();
   Assert(read.Wait(36000)&&read.Result==expected,"peer "+(expected=="done"?"completion":"confirmation"));
 }
 static void Pair(bool guest,Process child){
   if(guest)inbox.Join(Console.ReadLine()).GetAwaiter().GetResult();
   else{
     inbox.CreateCode().GetAwaiter().GetResult();
     string code=NativeMail.Text(NativeMail.View().Intent,"code");
     Assert(NativeMail.ParseCode(code)==code,"code");
     child.StandardInput.WriteLine("PACTLOCK:2:"+code);
   }
   var row=Until("fingerprint",s=>s.Pending!=null).Pending;
   string id=NativeMail.Text(row,"id"),mark=NativeMail.Text(row,"fingerprint");
   Assert(mark.Length==16,"fingerprint");
   if(guest)Console.WriteLine(mark);
   else Ready(child,mark);
   inbox.Confirm(id,mark,guest?"Owner":"Keeper").GetAwaiter().GetResult();
   var active=Until("activate",s=>s.me.contacts.ContainsKey(id)&&s.Pending==null);
   Assert(active.me.contacts[id].alias==(guest?"Owner":"Keeper"),"saved nickname");
   NativeMail.Edit(s=>s.Rename(id,"Test"));
   Assert(NativeMail.View().me.contacts[id].alias=="Test","rename");
 }
 static void Keeper(){
   Pair(true,null);
   for(int i=0;i<5;i++){
     var mail=Until("request "+i,s=>s.Requests(FriendUnlock.List()).Any());
     var request=mail.Requests(FriendUnlock.List()).Single();
     var p=NativeMail.Parse(NativeMail.Text(request,"raw"));
     Assert((p.pub!=null)==(i==2||i==4),"request type");
     string id=NativeMail.Text(request,"id");
     Until("in-app refresh "+i,s=>Volatile.Read(ref refreshedRequest)==id);
     NativeMail.Edit(s=>s.Respond(id,i!=0));
     FriendUnlock.Wake();
     Assert(!NativeMail.View().Requests(FriendUnlock.List()).Any(r=>NativeMail.Text(r,"id")==id),"already answered");
     if(i!=0)Assert(FriendUnlock.List().Any(k=>k.id==p.id&&k.hasKey),"encrypted keeper vault");
   }
   Until("outbox",s=>s.Outbox.Length==0);
   Assert(notices==0,"keeper requests refresh in-app without the generic reply callback");
   Console.WriteLine("done");
   Until("unlink",s=>s.me.contacts.Count==0);
 }
 static void Exchange(Pact p,bool release,bool deny=false,bool reconnect=false){
   string text=p.Request(release);
   string link=NativeMail.View().me.contacts.Keys.Single();
   if(!p.IsTrial)DeviceVault.RememberOwner(p,false,release);
   if(reconnect)Disconnect();
   NativeMail.Edit(s=>s.Send(p,release,link));
   FriendUnlock.Wake();
   if(reconnect){
     bool game,unlock;
     var pending=DeviceVault.LastOwner(out game,out unlock);
     Assert(!game&&!unlock&&pending.id==p.id&&pending.path==p.path,"resume draft");
     Connect();
   }
   var received=Until("reply",s=>Current(s.Latest(text))==(deny?"denied":"accepted")).Latest(text);
   if(!deny){
     Delegation.Accept(p,false,release,NativeMail.Text(received,"reply"));
     Assert(NativeMail.View().me.IsKeeper(p,NativeMail.View().me.contacts[link]),"local keeper binding");
     if(!p.IsTrial)Assert(p.Received(release)!=null,"cached signature");
   }
 }
 static void Owner(){
   var start=new ProcessStartInfo(typeof(NativeInterop).Assembly.Location,"--native-keeper"){
     UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,CreateNoWindow=true};
   using(var child=Process.Start(start)){
     try{
       Pair(false,child);
       var trial=Pact.Trial();
       Exchange(trial,false,true);
       Assert(trial.pub==null,"denial");
       Exchange(trial,false);
       Exchange(trial,true);
       Assert(trial.TrialComplete,"paired rehearsal");
       var p=Delegation.Begin(Pact.Draft(new string('A',24),"Demo.exe",typeof(NativeInterop).Assembly.Location,Pact.Store),false,null);
       Exchange(p,false,false,true);
       var current=Pact.Load(p.file);
       Assert(current.pub!=trial.pub,"different delegations use different keys");
       Exchange(current,true);
       Ready(child,"done");
       Assert(notices>0,"reply notification");
       inbox.Cancel(NativeMail.View().me.contacts.Keys.Single(),null).GetAwaiter().GetResult();
       Assert(child.WaitForExit(35000)&&child.ExitCode==0,"peer unlinked");
       Assert(NativeMail.View().me.contacts.Count==0,"unlinked");
       Console.WriteLine("PASS native Windows pairing, proof, denial, custody, reconnect, release and unlink");
     }finally{if(!child.HasExited){child.Kill();child.WaitForExit();}}
   }
 }
 // Exercise both production announcement / grant paths using only a fresh
 // temporary executable, a transient file handle and a disposable Mac app.
 static void MacFixtures(){
   string exe=Path.Combine(Path.GetDirectoryName(Pact.Store),"MacPeerFixture.exe");
   File.Copy(typeof(NativeInterop).Assembly.Location,exe);
   var holds=new System.Collections.Generic.Dictionary<string,Target>();
   try{
     Pact draft;
     using(var t=new Target(exe,false))
       draft=Delegation.Begin(Pact.Draft(t.id,Path.GetFileName(exe),exe,Pact.Store),false,null);
     Exchange(draft,false);
     var p=Pact.Load(draft.file);
     holds.Add(p.id,p.Hold(p.Received(false),false));
     FriendUnlock.Wake();
     FriendUnlock.Permit permit=null;
     Until("Swift grant",s=>{
       permit=FriendUnlock.Pending(s.me,s.me.contacts).SingleOrDefault(x=>x.pact.id==p.id);
       return permit!=null;
     });
     string token=FriendUnlock.Take(permit);
     Assert(token!=null&&holds.Count==1&&!File.Exists(p.file+".done"),"grant alone cannot close the running lock");
     p.ConfirmRelease(token,p.path,holds);
     FriendUnlock.Wake();
     Assert(holds.Count==0&&p.ValidToken(p.file+".done",false)&&FriendUnlock.Take(permit)==null,"verified Windows fixture unlock");
     Console.Error.WriteLine("PASS Windows applied the Swift grant once to the isolated executable");
   }finally{
     foreach(var handle in holds.Values)handle.Dispose();
     File.Delete(exe);
   }
   var entry=Until("Mac custody request",s=>s.Requests(FriendUnlock.List()).Any()).Requests(FriendUnlock.List()).Single();
   var app=NativeMail.Parse(NativeMail.Text(entry,"raw"));
   Assert(app.label=="Sample.app"&&app.pub==null,"Mac fixture name");
   NativeMail.Edit(s=>s.Respond(NativeMail.Text(entry,"id"),true));
   FriendUnlock.Wake();
   Until("Mac lock",s=>FriendUnlock.List().Any(k=>k.id==app.id&&k.hasKey&&k.phase=="locked"));
   FriendUnlock.Give(NativeMail.Text(entry,"link"),app.id);
   FriendUnlock.Wake();
   Until("Mac release",s=>FriendUnlock.List().Any(k=>k.id==app.id&&k.phase=="released"));
   Console.Error.WriteLine("PASS Windows retained the key and received the Mac completion notice");
 }
 static void Client(bool mac){
   inbox.CreateCode().GetAwaiter().GetResult();
   Console.WriteLine(NativeMail.Text(NativeMail.View().Intent,"code"));
   var row=Until("client fingerprint",s=>s.Pending!=null).Pending;
   var mark=NativeMail.Text(row,"fingerprint");
   Console.WriteLine(mark);
   Assert(Console.ReadLine()==mark,"compare client fingerprint");
   inbox.Confirm(NativeMail.Text(row,"id"),mark,"Mobile").GetAwaiter().GetResult();
   Until("peer connected",s=>s.me.contacts.Count==1);
   var trial=Pact.Trial();
   Exchange(trial,false);
   Exchange(trial,true);
   Assert(trial.TrialComplete,"mobile custody");
   Console.WriteLine("received");
   foreach(bool release in new[]{false,true}){
     var m=Until("client request",s=>s.Requests(FriendUnlock.List()).Any());
     var request=m.Requests(FriendUnlock.List()).Single();
     var p=NativeMail.Parse(NativeMail.Text(request,"raw"));
     Assert((p.pub!=null)==release&&p.label=="PactLock 配对测试","trial type");
     NativeMail.Edit(s=>s.Respond(NativeMail.Text(request,"id"),true));
     FriendUnlock.Wake();
   }
   Until("mobile delivery",s=>s.Outbox.Length==0);
   if(mac)MacFixtures();
   Console.WriteLine("done");
 }
 internal static int Run(string mode){
   // CI shells can write a UTF-8 BOM to the first redirected input line.
   Console.InputEncoding=Console.OutputEncoding=new System.Text.UTF8Encoding(false);
   Assert(new Uri(DeviceProfile.Service).IsLoopback,"test service");
   string root=Path.Combine(Path.GetTempPath(),"PactNative-"+Guid.NewGuid().ToString("N"));
   Pact.Store=Path.Combine(root,"records");
   try{
     Connect();
     if(mode=="--native-keeper")Keeper();else if(mode=="--native-client"||mode=="--native-mac")Client(mode=="--native-mac");else Owner();
     return 0;
   }catch(Exception e){Console.Error.WriteLine(e);return 1;}
   finally{
     Disconnect();
     if(Directory.Exists(root))Directory.Delete(root,true);
   }
 }
}
