using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// An approved release has two distinct lifetimes. Once Windows is actually
// running the signed recovery image, League can be used in this session.
// Removing that base policy from Windows must still wait for a full boot.
internal sealed partial class SignedProtection {
 string Access {get{return PathFor("access");}}

 // CiTool can finish before Code Integrity publishes the update event.
 // Retry only the read. Never resubmit the policy or assume it loaded.
 void CheckRecoveryActivation(SignedLeague.Bundle restore,long boot){
   for(int retry=0;;retry++){
     try{host.CheckActivation(restore,boot,true);return;}
     catch(InvalidDataException){
       if(retry==3)throw;
       System.Threading.Thread.Sleep(200<<retry);
     }
   }
 }

 // Called under Pact.Changes in the original, explicitly approved admin
 // operation. No shipping path executes the user's game as a test.
 int RestoreAccess(SignedLeague.Bundle restore,long boot){
   if(CopyPolicy.Requested(game))return Restart;
   Require(restore.Recovery&&File.Exists(Recovering),"缺少原恢复策略记录，请保留本次委托。");
   if(Managed)ReadCheckpoint(Recovering,restore);
   else{
     Bind(Recovering,restore);
     ReadCheckpoint(Restored,restore);
   }
   // A successful update, or a signed file on disk, does not by itself
   // prove that the policy is active. Check the current boot's load event
   // and the bundled, harmless executable before changing any permission.
   // DirectRelease has just checked the inventory and the exact bytes on
   // disk. A managed update is verified via its file and activation log.
   if(Managed)VerifyLive(restore);
   else CheckRecoveryActivation(restore,boot);
   host.Probe(false);
   Authorize(true);
   var files=game.InspectRelease();
   if(files.Missing!=0||Managed&&files.Updated!=0)return Restart;
   Require(!files.Invalid,"当前游戏文件的程序属性或执行权限不符合要求。请检查安装目录，未修改新版文件。");
   if(File.Exists(Access)){
     Require(SignedLeague.ReadText(Access)==Binding(restore),"原件恢复记录不匹配。");
   }else if(files.Restricted!=0){
     game.Update(true);
   }
   Require(Managed?game.OriginalsExecutable():game.InspectRelease().Executable,
     "尚未确认 6 个游戏文件的执行权限，请检查文件和其他限制。");
   VerifyLive(restore);
   Authorize(true);
   Bind(Access,restore);
   return UnlockedNow;
 }

 // Check execution as the actual desktop user after the administrator
 // returns. This also resumes a process interrupted after the ACL readback.
 // A normal .done receipt makes the launcher, the paired phone and a new
 // delegation usable immediately. Cleanup never reopens this delegation.
 internal void FinishAccess(){
   using(Pact.Changes()){
     var progress=InspectRecovery();
     Require(progress.AccessVerified,"还未确认恢复策略和 6 个游戏文件均已放行。请在原委托中重试。");
     Authorize(true);
     string receipt=File.Exists(game.Marker)?game.Marker:game.Pending;
     File.Move(receipt,Record.file+".done");
   }
 }

 // Managed releases remain in the original administrator channel until
 // post-restart retirement. The application cannot retire them via CiTool.
 internal bool ManagedAccess(){
   if(!Managed||!File.Exists(Access)||File.Exists(Retired)||CopyPolicy.Requested(game))return false;
   try{
     Authorize(true);
     var b=ReadBundle(RecoveryFile,true);
     ReadCheckpoint(Recovering,b);
     if(SignedLeague.ReadText(Access)!=Binding(b))return false;
     host.CheckActivation(b,host.LastStartup(),true);
     return game.OriginalsExecutable();
   }catch(Exception){return false;}
 }

 internal static IEnumerable<string> Deferred(){
   if(!Directory.Exists(League.Folder))yield break;
   const string suffix=".wdac-access";
   foreach(string path in Directory.GetFiles(League.Folder,"*.pact"+suffix)){
     string file=path.Substring(0,path.Length-suffix.Length);
     string id=Path.GetFileNameWithoutExtension(file);
     if(id.Length==56&&id.All(Uri.IsHexDigit)&&File.Exists(file+".done")&&
        !File.Exists(file+".wdac-retired")&&!File.Exists(file+".cancelled")&&File.Exists(file+".wdac-restored"))
       yield return file;
   }
 }

 // Only ever touch the archived recovery image. In particular never call
 // League.Update, inspect a current game's ACL, or deploy a replacement.
 internal bool RetireClosed(){
   using(Pact.Changes()){
     var saved=League.Load(Record.file).record;
     Require(saved.file==Record.file&&saved.id==Record.id&&saved.pub==Record.pub&&saved.path==Record.path&&
       !Managed&&!host.Managed&&!File.Exists(game.Marker)&&!File.Exists(game.Pending)&&
       !File.Exists(Record.file+".cancelled")&&!CopyPolicy.Requested(game),
       "无法核对已解锁的委托，未清理。");
     Record.Verify(Record.file+".done",false);
     Record.Verify(game.Permit,true);
     var recovery=ReadBundle(RecoveryFile,true);
     ReadCheckpoint(Intent,recovery);
     string binding=Binding(recovery);
     Require(SignedLeague.ReadText(Access)==binding&&SignedLeague.ReadText(Recovering)==binding,
       "恢复策略与已结束的委托不符，未清理。");
     if(File.Exists(Retired)){
       Require(SignedLeague.ReadText(Retired)==binding,"清理记录不匹配。");
       return true;
     }
     long since=ReadCheckpoint(Restored,recovery),boot=host.LastStartup();
     if(boot<=since)return false;
     host.RequirePlatform();
     if(SignedLeague.Lookup(Record,host.List())!=null){
       if(boot<=VerifyLive(recovery))return false;
       host.CheckActivation(recovery,boot,true);
       host.RemoveRecovery(game,recovery,since);
     }
     // Recover if CiTool completed but the application stopped before the
     // final readback. Missing inventory alone is never enough.
     RequireAbsent();
     Bind(Retired,recovery);
     return true;
   }
 }
}
