using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;

// Only an issued guard bound to this PC and delegation can start installation.
// Preparing the request or caching a valid guard does not commit the lock.
// Record intent before the OS call, and separately record successful readback.
// This also covers the interval in which the app may exit or the PC may reboot.
internal sealed partial class SignedProtection {
 internal const int Restart=4, NotInstalled=5, ExportPolicy=6, RetirePolicy=7, LockedNow=8, UnlockedNow=9;
 readonly League game;
 readonly IPolicyHost host;
 Pact Record {get{return game.record;}}
 string PathFor(string suffix){return Record.file+".wdac-"+suffix;}
 internal string RequestFile {get{return PathFor("request");}}
 internal string GuardFile {get{return SignedLeague.Receipt(Record);}}
 internal string RecoveryFile {get{return PathFor("recovery");}}
 // Use the existing barrier so a legacy client still sees a committed delegation.
 // It rejects the extended record instead of resubmitting it through CiTool.
 const string ManagedSuffix="|managed";
 string Intent {get{return PathFor("started");}}
 internal bool Managed {
   get{
     if(!File.Exists(Intent))return false;
     try{return SignedLeague.ReadText(Intent).EndsWith(ManagedSuffix,StringComparison.Ordinal);}
     catch(IOException){return false;} // ValidateBundle fails closed before any operation.
     catch(InvalidDataException){return false;}
     catch(UnauthorizedAccessException){return false;}
     catch(DecoderFallbackException){return false;}
   }
 }
 string Installed {get{return PathFor("installed");}}
 string Live {get{return PathFor("live");}}
 string BootCheck {get{return PathFor("boot");}}
 string Checked {get{return PathFor("checked");}}
 string Recovering {get{return PathFor("recovering");}}
 string Restored {get{return PathFor("restored");}}
 string Retired {get{return PathFor("retired");}}
 internal bool Started {get{return File.Exists(Intent)||File.Exists(Installed)||File.Exists(Checked)||Restoring;}}
 internal bool HasReadback {get{return File.Exists(Installed);}}
 // "installed" predates the original-file and block checks. It must never
 // suffice on its own. The live and later boot observations are independent
 // of the privileged file checks used for deployment and removal.
 internal bool Locked {
   get{
     if(Verified)return true;
     if(Managed||Restoring||!File.Exists(Live)||!File.Exists(Intent)||!File.Exists(game.Marker))return false;
     try{
       var guard=ReadBundle(GuardFile,false);
       Record.Verify(game.Marker,false);
       return ReadCheckpoint(Live,guard)>=ReadCheckpoint(Installed,guard);
     }catch(Exception){return false;}
   }
 }
 internal bool BootVerified {
   get{
     if(Verified)return true;
     if(!Locked||!File.Exists(BootCheck))return false;
     try{
       var b=ReadBundle(GuardFile,false);
       return ReadCheckpoint(BootCheck,b)>ReadCheckpoint(Live,b);
     }catch(Exception){return false;}
   }
 }
 internal bool NeedsObservation {
   get{return HasReadback&&!Managed&&!Restoring&&!HasPermit&&!BootVerified;}
 }
 internal bool HasRestoreReadback {get{return File.Exists(Restored);}}
 internal bool Restoring {get{return File.Exists(Recovering)||File.Exists(Restored)||File.Exists(Retired);}}
 internal bool AwaitingRetirement {get{return Managed&&File.Exists(Restored)&&!File.Exists(Retired);}}
 internal bool NeedsManagement {get{return Started?Managed:host.Managed;}}
 internal bool Verified {
   get{
     if(Restoring||!File.Exists(Checked)||!File.Exists(Installed)||!File.Exists(Intent)||!File.Exists(GuardFile))return false;
     try{
       var b=ReadBundle(GuardFile,false);
       return SignedLeague.ReadText(Checked)==Binding(b)&&ReadCheckpoint(Installed,b)>0;
     }catch(Exception){return false;}
   }
 }
 internal bool HasPermit {get{return Record.ValidToken(game.Permit,true)||Record.Received(true)!=null;}}
 // User-facing observation only. It cannot retire a policy, authorize an
 // unlock, mark the delegation done or replace the elevated release checks.
 internal sealed class RecoveryProgress {
   internal bool Loaded,Executable,Legacy,AccessVerified,Invalid;
   internal int Restricted=-1,Missing,Updated;
   internal bool? Restarted;
   internal bool Allowed {get{return Loaded&&Executable&&Restricted==0&&Missing==0&&!Invalid&&!Legacy;}}
 }
 internal RecoveryProgress InspectRecovery(){
   var status=new RecoveryProgress();
   if(Managed||!HasRestoreReadback||File.Exists(Retired))return status;
   try{
     Authorize(true);
     var recovery=ReadBundle(RecoveryFile,true);
     if(!File.Exists(Intent)||SignedLeague.ReadText(Recovering)!=Binding(recovery))return status;
     long since=ReadCheckpoint(Restored,recovery),boot=host.LastStartup();
     if(boot<=0)return status;
     status.Restarted=boot>since;
     status.Legacy=CopyPolicy.Requested(game);
     // A partially written or inaccessible EXE can fail the scan itself.
     // Keep that distinct from a missing Windows activation event.
     status.Invalid=true;
     var files=game.InspectRelease();
     status.Restricted=files.Restricted;
     status.Missing=files.Missing;
     status.Updated=files.Updated;
     status.Invalid=files.Invalid;
     status.Executable=!status.Legacy&&files.Executable;
     // An unelevated window can check the signed-image hash in event 3099
     // without opening the protected EFI volume or running a game/probe.
     host.CheckActivation(recovery,boot,true);
     status.Loaded=true;
     status.AccessVerified=status.Allowed&&File.Exists(Access)&&SignedLeague.ReadText(Access)==Binding(recovery);
   }catch(Exception e){
     // Missing records or unreadable logs cannot establish that access was
     // restored. Keep the normal authorized verification path available.
     System.Diagnostics.Trace.TraceWarning("PactLock recovery status: {0}",e.GetType().Name);
   }
   return status;
 }
 internal bool WaitingForRecovery {
   get{return Started&&!Restoring&&Record.export==""&&HasPermit&&!File.Exists(RecoveryFile);}
 }
 internal string RecoveryBinding(){
   Require(Started&&File.Exists(Intent)&&!Restoring,"找不到本次委托的签名策略交接记录。");
   if(File.Exists(GuardFile))return Binding(ReadBundle(GuardFile,false));
   // The public guard can be missing after an interrupted update. Only use
   // the persisted digest to request an archive. Both signatures and the
   // checkpoint are still verified from the returned pair before use.
   string digest=SignedLeague.ReadText(Intent).Split('|')[0];
   Require(digest.Length==64&&digest.All(Uri.IsHexDigit)&&digest==digest.ToUpperInvariant(),
     "无法核对原委托与恢复包的关联。请保留原记录。");
   return digest;
 }
 internal SignedProtection(League g):this(g,new CopyPolicy()){}
 internal SignedProtection(League g,IPolicyHost platform){game=g;host=platform;}
 static void Require(bool ok,string message){SignedLeague.Require(ok,message);}
 static string Binding(SignedLeague.Bundle b){return SignedLeague.Digest(Encoding.UTF8.GetBytes(b.Pair));}
 static void SaveNew(string path,string text){
   string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
   try{Pact.Save(tmp,text);File.Move(tmp,path);}
   finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 static void Bind(string path,SignedLeague.Bundle b){
   string text=Binding(b);
   if(!File.Exists(path))SaveNew(path,text);
   Require(SignedLeague.ReadText(path)==text,"策略交接记录与原委托不一致，请保留文件并核对原防护包。");
 }
 long ReadCheckpoint(string path,SignedLeague.Bundle b){
   string raw=SignedLeague.ReadText(path);
   if(path==Intent&&raw.EndsWith(ManagedSuffix,StringComparison.Ordinal))
     raw=raw.Substring(0,raw.Length-ManagedSuffix.Length);
   var parts=raw.Split('|');
   long ticks=0;
   Require(parts.Length==2&&parts[0]==Binding(b)&&
     Int64.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out ticks)&&ticks>0&&ticks<DateTime.MaxValue.Ticks,
     "无法核对策略的部署时间和来源。请保留本机记录并联系管理员。");
   return ticks;
 }
 static void Checkpoint(string path,SignedLeague.Bundle b,long ticks=0,bool managed=false){
   SaveNew(path,Binding(b)+"|"+(ticks>0?ticks:DateTime.UtcNow.Ticks).ToString(CultureInfo.InvariantCulture)
     +(managed?ManagedSuffix:""));
 }
 internal string Request(){
   Authorize(false);
   Require(!Started,"已开始部署，只能继续原次委托或由原保管人授权恢复。");
   host.RequirePlatform();
   host.LastStartup();
   return SignedLeague.Request(Record,host.Device(Record));
 }
 internal void Authorize(bool release){
   Require(!game.Standard,"普通锁定不使用签名策略。");
   Record.RequireCurrent();
   Record.Verify(File.Exists(game.Marker)?game.Marker:game.Pending,false);
   if(release){Record.Verify(game.Permit,true);return;}
   Require(!HasPermit&&!Restoring,"已经收到解锁许可，请继续原解锁流程。");
   Require(!File.Exists(Record.export),"请先将密钥交给朋友并移走本机副本。");
 }
 internal SignedLeague.Bundle ReadBundle(string path,bool recovery){
   return ValidateBundle(SignedLeague.ReadText(path),recovery);
 }
 internal SignedLeague.Bundle ValidateBundle(string raw,bool recovery){
   string tag=host.Device(Record);
   var bundle=recovery?SignedLeague.OpenRestore(Record,raw,tag):SignedLeague.Parse(Record,raw,tag,false);
   if(File.Exists(Intent))ReadCheckpoint(Intent,bundle);
   if(recovery&&File.Exists(Installed))ReadCheckpoint(Installed,bundle);
   return bundle;
 }
 internal void Cache(string path,bool recovery){
   CacheText(SignedLeague.ReadText(path),recovery);
 }
 internal void CacheText(string raw,bool recovery,string pairedRequest=null){
   using(Pact.Changes()){
     if(pairedRequest!=null){
       Require(!recovery&&!Started&&Record.export==""&&Record.Received(false)!=null&&
         pairedRequest==SignedLeague.Request(Record,host.Device(Record))&&SignedLeague.ReadText(RequestFile)==pairedRequest,
         "签名请求已变化，未导入远程防护包。");
     }
     if(!recovery&&Started){
       Record.RequireCurrent();
       Record.Verify(File.Exists(game.Marker)?game.Marker:game.Pending,false);
       Require(File.Exists(Intent),"缺少原始签名策略交接记录。");
     }else Authorize(recovery);
     var b=ValidateBundle(raw,recovery);
     if(!recovery&&!Started)host.RequireCustody(b,true);
     if(recovery)Require(Started,"此委托未开始安装签名策略。");
     string dest=recovery?RecoveryFile:GuardFile;
     // Interrupted file saves must not replace a previously usable package.
     if(File.Exists(dest)&&new FileInfo(dest).Length==b.Text.Length&&SignedLeague.Read(dest).SequenceEqual(Encoding.UTF8.GetBytes(b.Text)))return;
     Require(pairedRequest==null||!File.Exists(dest),"已有不同的防护包，未自动替换。请先核对保管人和签名。");
     string tmp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
     try{
       Pact.Save(tmp,b.Text);
       if(File.Exists(dest))File.Replace(tmp,dest,null);else File.Move(tmp,dest);
     }finally{if(File.Exists(tmp))File.Delete(tmp);}
   }
 }
 long VerifyLive(SignedLeague.Bundle b){
   if(Managed)host.CheckActivation(b,host.LastStartup(),true);
   else SignedLeague.CheckInventory(Record,host.List(),b);
   return host.CheckFile(b);
 }
 void RequireAbsent(){
   SignedLeague.RequireRetired(Record,host.List());
   Require(!host.OnDisk(SignedLeague.Id(Record)),"策略文件仍在 Windows 中。请重启后复查。");
 }
 internal void Inspect(){
   Record.RequireCurrent();
   Record.Verify(File.Exists(game.Marker)?game.Marker:game.Pending,false);
   host.RequirePlatform();
   var b=ReadBundle(GuardFile,false);
   Require(Started&&!Restoring,"本次签名防护尚未开始或正在恢复。");
   host.RequireCustody(b,false);
   long fileTime=VerifyLive(b);
   Require(File.Exists(Installed)&&ReadCheckpoint(Installed,b)>0&&fileTime>0,"未确认策略已部署。");
   host.Probe(true);
   game.CheckOriginals();
 }
 void MarkLive(SignedLeague.Bundle b,long observed){
   Require(!Managed&&observed>=ReadCheckpoint(Installed,b),"本次部署的回读记录不匹配。");
   if(!File.Exists(Live))Checkpoint(Live,b,observed);
   Require(ReadCheckpoint(Live,b)>=ReadCheckpoint(Installed,b),"本次防护记录不匹配。");
   if(!File.Exists(game.Marker))File.Move(game.Pending,game.Marker);
 }
 // No UAC, network, ACL writes, policy deployment or EFI access. At logon
 // Windows' signed-image load event must match the exact policy bytes.
 // Older clients stopped after readback; upgrade those records only after
 // proving the policy, the block test and all six original restrictions.
 internal bool ObserveLock(){
   using(Pact.Changes()){
     Authorize(false);
     Require(!Managed&&File.Exists(Intent)&&HasReadback,"本次锁定尚未完成系统回读。");
     var b=ReadBundle(GuardFile,false);
     long since=ReadCheckpoint(Installed,b);
     if(File.Exists(Live))since=Math.Max(since,ReadCheckpoint(Live,b));
     long boot=host.LastStartup();
     Require(boot>0,"无法确认 Windows 启动时间。");
     if(boot<=since&&Locked)return false;
     host.RequirePlatform();
     host.RequireCustody(b,false);
     host.CheckActivation(b,boot,true);
     host.Probe(true);
     game.CheckOriginals();
     host.CheckActivation(b,boot,true);
     Authorize(false);
     MarkLive(b,since);
     if(boot<=since)return false;
     if(!File.Exists(BootCheck))Checkpoint(BootCheck,b,boot);
     Require(ReadCheckpoint(BootCheck,b)>since,"重启核验记录与委托不匹配。");
     return true;
   }
 }
 // The legacy privileged verification command can record success but
 // cannot deploy a policy, repair ACLs or start another lock.
 internal int VerifyAfterRestart(string approvedPair){
   using(Pact.Changes()){
     Authorize(false);
     Require(!Managed&&File.Exists(Intent)&&HasReadback&&!Restoring,"签名策略回读尚未完成，请先继续锁定。");
     var b=ReadBundle(GuardFile,false);
     Require(approvedPair==b.Pair,"防护包已变化，请重新核对。");
     host.RequirePlatform();
     host.RequireCustody(b,false);
     long installed=ReadCheckpoint(Installed,b),boot=host.LastStartup();
     if(boot<=Math.Max(installed,VerifyLive(b)))return Restart;
     host.Probe(true);
     game.CheckOriginals();
     if(boot<=VerifyLive(b))return Restart;
     Bind(Checked,b);
     return 0;
   }
 }
 // For managed deployment, the elevated process only checks readiness. The
 // UI writes a fixed, signed file to a new destination after the save dialog.
 // Cancelling the dialog leaves an uncommitted draft replaceable.
 internal string PolicyFileName {
   get{return new Guid(SignedLeague.Id(Record)).ToString("B").ToUpperInvariant()+".cip";}
 }
 internal string ExportManaged(string path,bool recovery,string approvedPair){
   using(Pact.Changes()){
     Authorize(recovery);
     Require(NeedsManagement&&(!recovery||Managed),"当前委托不能导出管理员部署文件。");
     var b=ReadBundle(recovery?RecoveryFile:GuardFile,recovery);
     Require(b.Pair==approvedPair,"确认后策略已变化，请重新核对。");
     Require(String.Equals(Path.GetFileName(path),PolicyFileName,StringComparison.OrdinalIgnoreCase),
       "请保留策略编号作为文件名。恢复策略请选择另一个空目录。");
     // ManagedLock / ManagedRelease check BOTH protected stores while
     // elevated before returning ExportPolicy. The normal user can only
     // export that exact signed pair to a new file, never access the ESP.
     if(recovery){
       Require(!File.Exists(Restored)&&!File.Exists(Retired),"恢复策略已经核验。");
     }else{
       Require(!File.Exists(Installed)&&!File.Exists(Checked),"该编号已经部署，请直接核验。");
       host.RequireCustody(b,!Started);
     }
     string marker=recovery?Recovering:Intent;
     using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
       // Persist the binding before any signed bytes leave the process.
       if(File.Exists(marker))ReadCheckpoint(marker,b);else Checkpoint(marker,b,managed:!recovery);
       output.Write(b.Policy,0,b.Policy.Length);
       output.Flush(true);
     }
     Require(SignedLeague.Read(path).SequenceEqual(b.Policy),"部署文件未通过回读，请重新导出。");
     return SignedLeague.Digest(b.Policy);
   }
 }
 void CheckManagedAbsent(SignedLeague.Bundle b,long boot){
   Require(!host.OnDisk(b.PolicyId),"Windows 仍有此委托的策略文件，请核实部署状态。");
   host.CheckActivation(b,boot,false);
   if(!CopyPolicy.Requested(game))host.Probe(false);
 }
 int ManagedLock(SignedLeague.Bundle b,long boot){
   if(!Started){
     game.Preflight();
     host.RequireCustody(b,true);
     CheckManagedAbsent(b,boot);
     return ExportPolicy;
   }
   long sent=ReadCheckpoint(Intent,b);
   if(!host.OnDisk(b.PolicyId)){
     Require(!File.Exists(Installed)&&!File.Exists(Checked),"已核验的策略文件缺失，请联系原部署管理员。");
     if(boot<=sent)return ExportPolicy;
     CheckManagedAbsent(b,boot);
     File.Delete(Intent);
     return NotInstalled;
   }
   host.RequireCustody(b,false);
   if(boot<=Math.Max(sent,host.CheckFile(b)))return Restart;
   VerifyLive(b);
   if(!File.Exists(Installed))Checkpoint(Installed,b,sent);
   else Require(ReadCheckpoint(Installed,b)==sent,"签名策略部署记录不匹配。");
   host.Probe(true);
   game.Preflight();
   game.Update(false);
   game.CheckOriginals();
   VerifyLive(b);
   Bind(Checked,b);
   return 0;
 }
 // Administrator-managed policies stay in their original management channel.
 // A live, verified v2 can restore access. Only a full boot with v2 can
 // authorize retirement, and the following boot must confirm its absence.
 int ManagedRelease(SignedLeague.Bundle restore,long boot){
   long sent=ReadCheckpoint(Intent,restore);
   if(!host.OnDisk(restore.PolicyId)){
     if(File.Exists(Restored)){
       if(boot<=ReadCheckpoint(Restored,restore))return Restart;
     }else{
       Require(!File.Exists(Installed)&&!File.Exists(Checked)&&!File.Exists(Recovering),
         "尚未核验签名恢复策略，不能确认撤回。请联系原部署管理员。");
       if(boot<=sent)return Restart;
     }
     CheckManagedAbsent(restore,boot);
     return 0;
   }
   Require(!File.Exists(Retired),"已撤回的策略再次出现，请联系原部署管理员。");
   if(host.Matches(restore.Original)){
     Require(!File.Exists(Restored),"恢复后发现旧策略，已停止。");
     if(boot<=Math.Max(sent,host.CheckFile(restore.Original)))return Restart;
     VerifyLive(restore.Original);
     return ExportPolicy;
   }
   Require(File.Exists(Recovering),"缺少本次恢复策略的交接记录。");
   long issued=ReadCheckpoint(Recovering,restore);
   if(boot<=Math.Max(issued,host.CheckFile(restore))){
     if(File.Exists(Restored))return Restart;
     return RestoreAccess(restore,boot);
   }
   if(!CopyPolicy.Requested(game)&&!File.Exists(Access))RestoreAccess(restore,boot);
   else VerifyLive(restore);
   if(!File.Exists(Restored))Checkpoint(Restored,restore);
   else ReadCheckpoint(Restored,restore);
   return RetirePolicy;
 }
 internal int Lock(string approvedPair){
   using(Pact.Changes()){
     Authorize(false);
     var b=ReadBundle(GuardFile,false);
     Require(approvedPair==b.Pair,"防护包已变化，请重新核对证书。");
     host.RequirePlatform();
     long boot=host.LastStartup();
     Require(boot>0,"无法确认 Windows 启动时间。");
     if(NeedsManagement)return ManagedLock(b,boot);
     // A timed-out CiTool may outlive the parent. Only a later, full boot
     // and BOTH absence checks can prove an unconfirmed attempt never stuck.
     if(Started&&!File.Exists(Installed)&&!File.Exists(Checked)&&File.Exists(Intent)&&
        boot>ReadCheckpoint(Intent,b)&&SignedLeague.Lookup(Record,host.List())==null){
       RequireAbsent();
       File.Delete(Intent);
       return NotInstalled;
     }
     game.Preflight();
     host.RequireCustody(b,!Started);
     if(!Started){
       RequireAbsent();
       // For a legacy upgrade the old policy already denies the probe.
       // It stays in place until this same custodian authorizes release.
       if(!CopyPolicy.Requested(game))host.Probe(false);
       Checkpoint(Intent,b);
       try{host.Deploy(b);}
       catch(TimeoutException){throw;}
       catch{
         // A definite failure before installation must not strand a draft.
         // Uncertain or partial installation always keeps its recovery path.
         RequireAbsent();
         File.Delete(Intent);
         throw;
       }
     }else{
       Require(File.Exists(Intent),"缺少策略交接记录。请核对原备份后再试。");
       ReadCheckpoint(Intent,b);
     }
     long fileTime=VerifyLive(b);
     bool first=!File.Exists(Installed);
     if(first)Checkpoint(Installed,b);
     host.Probe(true);
     // Never grant an ACL-only success. A failure here leaves the signed
     // package, authorization and intent available for continuation/recovery.
     game.Update(false);
     game.CheckOriginals();
     fileTime=Math.Max(fileTime,VerifyLive(b));
     long since=Math.Max(fileTime,ReadCheckpoint(Installed,b));
     if(first||boot<=since){
       MarkLive(b,since);
       return LockedNow;
     }
     Bind(Checked,b);
     return 0;
   }
 }
 int DirectRelease(SignedLeague.Bundle restore,long boot){
   var current=SignedLeague.Lookup(Record,host.List());
   if(current!=null){
     Require(!File.Exists(Retired),"此前已撤回的策略再次出现，请联系设备管理员。");
     object name;
     if(current.TryGetValue("FriendlyName",out name)&&SignedLeague.LockName.Equals(name)){
       Require(!File.Exists(Restored),"恢复后发现旧策略，停止处理。");
       VerifyLive(restore.Original);
       Bind(Recovering,restore);
       host.Deploy(restore);
     }
     Require(File.Exists(Recovering),"未找到本次委托的恢复操作记录，未撤回系统策略。");
     Bind(Recovering,restore);
     long fileTime=VerifyLive(restore);
     if(!File.Exists(Restored)){
       Checkpoint(Restored,restore);
       return RestoreAccess(restore,boot);
     }
     long since=ReadCheckpoint(Restored,restore);
     if(boot<=Math.Max(fileTime,since))return RestoreAccess(restore,boot);
     host.CheckActivation(restore,boot,true);
     host.RemoveRecovery(game,restore,since);
   }else{
     if(File.Exists(Restored)&&boot<=ReadCheckpoint(Restored,restore))return Restart;
     if(!File.Exists(Installed)&&File.Exists(Intent)&&boot<=ReadCheckpoint(Intent,restore))return Restart;
   }
   RequireAbsent();
   return 0;
 }
 internal int Release(string approvedPair){
   using(Pact.Changes()){
     Authorize(true);
     if(Started){
       var restore=ReadBundle(RecoveryFile,true);
       Require(approvedPair==restore.Pair,"恢复包已变化，请重新核对。");
       host.RequirePlatform();
       long boot=host.LastStartup();
       Require(boot>0,"无法核实 Windows 完整启动时间。");
       int result=Managed?ManagedRelease(restore,boot):DirectRelease(restore,boot);
       if(result!=0)return result;
       Bind(Retired,restore);
     }else Require(approvedPair==null,"本次委托的签名防护状态已变化。");
     // A managed handoff already checked the file, loading log and sample.
     // Consult CiTool only for the separate, pre-existing unsigned policy.
     if(!Managed||CopyPolicy.Requested(game))host.ReleaseLegacy(game);
     // Once access was granted, a later cleanup must never remove a deny
     // rule that might belong to a different application or a newer lock.
     if(!File.Exists(Access))game.Update(true);
     return 0;
   }
 }
 internal void Finish(bool release){
   using(Pact.Changes()){
     Record.RequireCurrent();
     var receipt=File.Exists(game.Marker)?game.Marker:game.Pending;
     Record.Verify(receipt,false);
     ConfirmCompletion(release);
     if(release){
       int missing;
       if(game.Count(out missing)!=0)throw new Exception("仍有文件未解除，请保留委托。");
       File.Move(receipt,Record.file+".done");
     }else{
       game.CheckOriginals();
       if(!File.Exists(game.Marker))File.Move(game.Pending,game.Marker);
     }
   }
 }
 void ConfirmCompletion(bool release){
   if(release){
     Record.Verify(game.Permit,true);
     if(Started){
       var restore=ReadBundle(RecoveryFile,true);
       Require(File.Exists(Retired)&&SignedLeague.ReadText(Retired)==Binding(restore),"尚未确认签名策略已撤回。");
     }
     Require(!CopyPolicy.Requested(game),"旧版副本策略尚未解除。");
   }else{
     Require(Verified,"尚未确认签名策略和重启结果。");
     var b=ReadBundle(GuardFile,false);
     Require(SignedLeague.ReadText(Checked)==Binding(b),"策略复查记录不匹配。");
     ReadCheckpoint(Installed,b);
   }
 }
}
