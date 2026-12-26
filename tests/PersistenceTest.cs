using System;
using System.IO;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Linq;
using System.ComponentModel;
class PersistenceTest {
 static void Assert(bool check,string text){if(!check)throw new Exception(text);Console.WriteLine("PASS "+text);}
 static string Launch(string original,bool blocked){
   // Test original paths using FILE_EXECUTE. For an actual process launch
   // use a neutral name, so software watching for a game never sees a
   // process by that name. Same-directory rename preserves NTFS identity.
   if(Target.CanExecute(original)==blocked)throw new Exception("Unexpected file access: "+original);
   string name=Path.Combine(Path.GetDirectoryName(original),"PactSample-"+Guid.NewGuid().ToString("N")+".exe");
   string id;
   using(var sample=new Target(original,false))id=sample.id;
   File.Move(original,name);
   try{
     using(var sample=new Target(name,false)){
       if(sample.id!=id)throw new Exception("Unexpected sample identity");
     }
     return LaunchSample(name,blocked);
   }finally{
     File.Move(name,original);
     if(File.Exists(name+".ran"))File.Delete(name+".ran");
   }
 }
 static string LaunchSample(string name,bool blocked){
   string marker=name+".ran";
   if(File.Exists(marker))File.Delete(marker);
   try{using(var p=Process.Start(new ProcessStartInfo(name){UseShellExecute=false})){
     if(!p.WaitForExit(15000))throw new Exception("Test fixture did not exit: "+Path.GetFileName(name));
     if(blocked)throw new Exception("Unexpected launch of "+Path.GetFileName(name));
     if(p.ExitCode!=72||!File.Exists(marker))throw new Exception("Test sample did not complete normally");
     return "exit="+p.ExitCode+" ran=True";
   }}catch(Win32Exception e){
     if(blocked&&(e.NativeErrorCode!=5||File.Exists(marker)))throw;
     return "Win32="+e.NativeErrorCode;
   }
 }
 static string[] Snapshot(League g){return Enumerable.Range(0,6).Select(i=>File.GetAccessControl(g.PathAt(i)).GetSecurityDescriptorSddlForm(AccessControlSections.Access)).ToArray();}
 static void AlertTests(League g){
    string sid=System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
    string filter=BlockAlerts.Query(sid);
    var document=new System.Xml.XmlDocument();
    string sample="<Event><System><EventID>3077</EventID><Security UserID='"+sid+"'/></System><EventData><Data Name='PolicyName'>"+CopyPolicy.Name+"</Data><Data Name='PolicyGUID'>{"+CopyPolicy.Id+"}</Data><Data Name='File Name'>Client - Copy.exe</Data></EventData></Event>";
    Func<string,bool> matches=xml=>{document.LoadXml(xml);return document.SelectSingleNode(filter)!=null;};
    Assert(matches(sample),"blocked copy event");
    string signed=BlockAlerts.Query(sid,g.record);
    var signedEvent=sample.Replace(CopyPolicy.Id,SignedLeague.Id(g.record)).Replace(CopyPolicy.Name,SignedLeague.LockName);
    document.LoadXml(signedEvent);
    Assert(document.SelectSingleNode(signed)!=null&&document.SelectSingleNode(filter)==null,"per-delegation signed event only");
    Assert(!matches(sample.Replace("3077","3076")),"ignore audit-only");
    Assert(!matches(sample.Replace(CopyPolicy.Name,"Some other policy")),"ignore unrelated policy name");
    Assert(!matches(sample.Replace(CopyPolicy.Id,Guid.NewGuid().ToString())),"ignore unrelated GUID");
    Assert(!matches(sample.Replace(sid,"S-1-5-21-1-2-3-1111")),"ignore another user");
    var query=new System.Diagnostics.Eventing.Reader.EventLogQuery("Microsoft-Windows-CodeIntegrity/Operational",
        System.Diagnostics.Eventing.Reader.PathType.LogName,filter);
    using(var r=new System.Diagnostics.Eventing.Reader.EventLogReader(query))
      using(var e=r.ReadEvent(TimeSpan.FromMilliseconds(200))){}
    Console.WriteLine("PASS native Windows event query accepted");
    BlockAlerts.Register(g,true);
    Console.WriteLine("PASS task validated without registration");
 }
 static void CompatibilityTests(){
   foreach(int version in new[]{18362,18363,19041,19044,19045,22000,22621,22631})
     Assert(CopyPolicy.UseManagement(version,true,version>=22621),"managed deployment on Windows build "+version);
   Assert(!CopyPolicy.UseManagement(26100,true,true)&&!CopyPolicy.UseManagement(26200,true,true),
     "new Windows keeps live CiTool deployment");
   foreach(Action unsupported in new Action[]{()=>CopyPolicy.UseManagement(17763,true,true),
     ()=>CopyPolicy.UseManagement(19045,false,true),()=>CopyPolicy.UseManagement(26100,true,false)}){
     bool blocked=false;
     try{unsupported();}catch(InvalidOperationException){blocked=true;}
     Assert(blocked,"unsupported format, architecture or missing required system tool");
   }
   var b=new SignedLeague.Bundle{PolicyId=Guid.NewGuid().ToString("D"),Policy=new byte[]{9,1,3}};
   string digest=SignedLeague.Digest(b.Policy);
   string identity="<Data Name='PolicyGUID'>{"+b.PolicyId+"}</Data>";
   string xml="<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><EventData>"+
     identity+"<Data Name='Status'>0x0</Data><Data Name='PolicyNameBuffer'>"+SignedLeague.LockName+"</Data>"+
     "<Data Name='Options'>0x90C00004</Data><Data Name='PolicyHashSize'>32</Data>"+
     "<Data Name='PolicyHash'>"+digest+"</Data></EventData></Event>";
   Assert(PolicyActivation.Matches(xml,b,true),"current-boot provider data, exact digest, ID, name and enforced options");
   var unnamed=xml.Replace(SignedLeague.LockName,"").Replace(identity,identity+"<Data Name='PolicyNameLength'>0</Data>");
   Assert(PolicyActivation.Matches(unnamed,b,true),"empty 3099 name requires exact GUID, signed hash and success");
   Assert(PolicyActivation.Matches(xml.Replace(identity,""),b,true),"earlier event layout still requires the exact binary hash");
   Assert(!PolicyActivation.Matches(xml.Replace(b.PolicyId,Guid.NewGuid().ToString()),b,true),"ignore unrelated system policies");
   Action<string,bool> reject=(input,expected)=>{
     bool blocked=false;
     try{PolicyActivation.Matches(input,b,expected);}catch(InvalidDataException){blocked=true;}
     Assert(blocked,"reject ambiguous, mismatched, stale or non-enforcing activation");
   };
   reject(xml,false);
   reject(unnamed.Replace(digest,new string('0',64)),true);
   reject(unnamed.Replace("Length'>0","Length'>2"),true);
   Assert(!PolicyActivation.Matches(unnamed.Replace(identity,""),b,true),"unnamed event without policy GUID is not activation");
   reject(xml.Replace(digest,new string('A',64)),true);
   reject(xml.Replace("0x0<","0x1<"),true);
   reject(xml.Replace(identity,identity+identity),true);
   reject(xml.Replace("0x90C00004","0x90C10004"),true);
   reject(xml.Replace("0x90C00004","0x90C80004"),true);
   reject(xml.Replace("0x90C00004","0"),true);
   reject(xml.Replace("0x90C00004","?"),true);
   reject(xml.Replace("PolicyHashSize","SomeOtherField"),true);
   b.Recovery=true;
   reject(xml,true);
   Assert(PolicyActivation.Matches(xml.Replace("0x90C00004","0x90C80004").Replace(SignedLeague.LockName,SignedLeague.RecoveryName),b,true),
     "signed recovery has independent activation options");
   var os=new PolicyFiles.Image(b.Policy,11);
   var esp=new PolicyFiles.Image((byte[])b.Policy.Clone(),22);
   Assert(PolicyFiles.Reconcile(null,null)==null,"no policy in either store");
   Assert(PolicyFiles.Check(PolicyFiles.Reconcile(null,esp),b.Policy)==22,"read a signed policy stored only on the EFI system partition");
   Assert(PolicyFiles.Check(PolicyFiles.Reconcile(os,null),b.Policy)==11,"read a system-directory policy alone");
   Assert(PolicyFiles.Check(PolicyFiles.Reconcile(os,esp),b.Policy)==22&&PolicyFiles.Check(PolicyFiles.Reconcile(esp,os),b.Policy)==22,
     "both exact copies require a boot after the newer timestamp");
   string root=@"\\?\Volume"+Guid.NewGuid().ToString("B")+@"\";
   Assert(PolicyFiles.VolumeRoot(new[]{@"E:\",root})==root,"only canonical volume GUID paths are trusted");
   foreach(Action invalid in new Action[]{
     ()=>PolicyFiles.Check(null,b.Policy),()=>PolicyFiles.Check(os,new byte[]{1}),
     ()=>PolicyFiles.Reconcile(os,new PolicyFiles.Image(new byte[]{1},99)),
     ()=>PolicyFiles.VolumeRoot(null),()=>PolicyFiles.VolumeRoot(new[]{root,root}),
     ()=>PolicyFiles.VolumeRoot(new[]{root+"other"}),()=>PolicyFiles.VolumeRoot(new[]{@"C:\"})}){
     bool blocked=false;
     try{invalid();}catch(InvalidDataException){blocked=true;}
     Assert(blocked,"missing, conflicting or ambiguous policy storage stays unconfirmed");
   }
 }
 static void Main(string[] args){
   if(args.Length==1&&args[0]=="inspect"){
     string r=League.Find();if(r==null)throw new Exception("Game directory not found");
     var x=League.Inspect(r);
     Console.WriteLine(x.Summary());return;
   }
   if(args.Length!=1||(args[0]!="regenerate"&&args[0]!="prepare"&&args[0]!="lock"&&args[0]!="release"&&args[0]!="verify"))throw new Exception("Bad test action");
   Pact.Store=Path.GetFullPath("test-records");
   string folder=Path.GetFullPath("fixture-game");
   if(args[0]=="regenerate"){Regenerate.Run(folder);return;}
   if(args[0]=="prepare"){
     CompatibilityTests();
     var l=League.Inspect(folder);
     var baseline=League.Parts.Select(f=>Launch(Path.Combine(folder,f),false)).ToArray();
     for(int i=0;i<baseline.Length;i++)Console.WriteLine("BEFORE {0}: {1}",League.Parts[i],baseline[i]);
     File.WriteAllLines("baseline.txt",baseline);
     File.WriteAllLines("snapshot.txt",Snapshot(l));
     l.Issue(Path.GetFullPath("sample.pkey"));
     string privateKey;var k=Pact.Friend("sample.pkey",out privateKey);
     Pact.Save("ok.receipt",k.Sign(privateKey,false));Pact.Save("yes.release",k.Sign(privateKey,true));
     File.Move("sample.pkey","friend.pkey");
     var g=League.Current();
     bool rejected=false;
     try{g.Prepare(true,"ok.receipt");}catch{rejected=true;}
     Assert(rejected,"receipt cannot release");
     g.Prepare(false,"ok.receipt");
     bool premature=false;
     try{g.CheckOriginals();}catch{premature=true;}
     Assert(premature,"copy protection requires all six original restrictions");
     return;
   }
   var group=League.Current();
   int missing;
   if(args[0]=="lock"){
     var flow=new SignedProtection(group);
     bool refused=false;
     try{flow.Lock(null);}catch(FileNotFoundException){refused=true;}
     Assert(refused&&group.Count(out missing)==0&&!flow.Started,"missing external guard stops before any ACL or deployment");
     // Simulate a pre-upgrade ACL-only lock in this test process. Production
     // completion must reject a signed receipt plus ACLs without WDAC.
     group.Update(false);
     group.CheckOriginals();
     refused=false;
     try{group.Finish(false);}catch(InvalidDataException){refused=true;}
     Assert(refused&&File.Exists(group.Pending)&&!File.Exists(group.Marker),"ACL-only completion is rejected");
     File.Move(group.Pending,group.Marker);
     return;
   }
   if(args[0]=="release"){
     Assert(group.Count(out missing)==6,"new process detects all six deny rules");
     Assert(Notice.IsLocked(group),"notice recognizes signed active lock");
     group.CheckOriginals();
     Assert(!BlockAlerts.Eligible(group,group.record.id),"copy notice requires copy protection");
     Pact.Save(group.record.file+".copy-v1",CopyPolicy.Id);
     Assert(BlockAlerts.Eligible(group,group.record.id),"notice matches active receipt");
     Assert(!BlockAlerts.Eligible(group,new string('0',56)),"wrong record rejected");
     AlertTests(group);
     foreach(string f in League.Parts)Launch(Path.Combine(folder,f),true);
     Console.WriteLine("PASS six separate launches rejected with ERROR_ACCESS_DENIED after locker exit");
     group.Prepare(true,"yes.release");group.record.Verify(group.Permit,true);
     File.Delete(group.record.file+".copy-v1");
     group.Update(true);return;
   }
   group.Finish(true); Assert(!Notice.IsLocked(group),"notice clears when released");
   Assert(!BlockAlerts.Eligible(group,group.record.id),"released record rejected");
   var before=File.ReadAllLines("snapshot.txt");var after=Snapshot(group);
   // Check the order and complete content of all access entries, as well as
   // inheritance protection. Print changes to auto-inheritance bookkeeping.
   for(int i=0;i<before.Length;i++){
     if(before[i]!=after[i])Console.WriteLine("ACL {0}: {1} => {2}",i,before[i],after[i]);
   }
   Func<string,string> comparable=s=>s.StartsWith("D:AI(")?"D:"+s.Substring(4):s;
   Assert(before.Select(comparable).SequenceEqual(after.Select(comparable)),"original access entries and protection restored");
   Assert(League.Parts.All(f=>Target.CanExecute(Path.Combine(folder,f))),"NTFS grants execution again on all six original files");
   Assert(League.Current()==null,"restored and closed");
   var initial=File.ReadAllLines("baseline.txt");
   var final=League.Parts.Select(f=>Launch(Path.Combine(folder,f),false)).ToArray();
   for(int i=0;i<final.Length;i++)Console.WriteLine("AFTER {0}: {1}",League.Parts[i],final[i]);
   Assert(initial.SequenceEqual(final),"all six launch results match the pre-lock baseline");
   Assert(final.All(x=>x=="exit=72 ran=True"),"all six fixtures executed Main after release");
 }
}
