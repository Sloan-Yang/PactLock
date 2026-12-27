using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

sealed partial class App {
 bool ShowReleased(string[] files){
   string file=files.OrderByDescending(f=>File.GetLastWriteTimeUtc(f+".wdac-access")).First();
   try{
     var old=League.Load(file);
     if(gameRoot!=null&&!String.Equals(gameRoot,old.root,StringComparison.OrdinalIgnoreCase))return false;
     var p=old.record;
     p.Verify(file+".done",false);
     p.Verify(old.Permit,true);
     if(File.Exists(old.Marker)||File.Exists(old.Pending)||CopyPolicy.Requested(old)||!old.InspectRelease().Executable)return false;
     if(gameRoot==null)gameRoot=old.root;
     DrawReleased(old.root);
     return true;
   }catch(Exception e){
     System.Diagnostics.Trace.TraceWarning("PactLock previous release: {0}",e.GetType().Name);
     return false;
   }
 }
 void DrawReleased(string root){
   gameRoot=root;
   GameSetup(true);
 }
 void DrawManagedRelease(League game,bool retiredNext){
   Header("英雄联盟","已解锁",game.root,"Folder",true);
   Step("Tick","游戏限制已解除","当前账户已恢复执行权限，可以启动游戏。",compact:true);
   Step("Shield",retiredNext?"等待管理员撤回策略":"交由管理员清理策略",
     retiredNext?"请管理员撤回恢复策略，下次重启后再核对。":"下次正常重启后核验恢复策略，再由管理员撤回。",
     "核对清理进度","Shield",()=>GameApply(game.record,true),compact:true);
   Hint("清理不影响游戏使用。请保留原委托，直到管理员完成撤回。");
 }

 // Older releases left the six execute restrictions in place until policy
 // retirement. Offer the same authorized live-access path on upgrade.
 void DrawRecovery(League game,SignedProtection.RecoveryProgress progress){
   rows.Children.Clear();
   bool allowed=progress.Allowed;
   bool legacy=progress.Legacy,waitLegacy=legacy&&progress.Restarted==false;
   bool fileIssue=progress.Missing>0||progress.Invalid;
   bool ordinary=progress.Loaded&&!legacy&&!fileIssue&&progress.Restricted>0;
   string state=allowed?"已放行":legacy?"旧版防护待清理":ordinary?"可以解锁":"恢复待核对";
   Header("英雄联盟",state,game.root,"Folder",allowed);
   string title,detail;
   if(legacy){
     title="旧版副本防护仍待解除";
     detail="这份旧委托还需要撤回原副本策略。";
   }else if(progress.Missing>0){
     title="安装目录中缺失 "+progress.Missing+" 个游戏文件";
     detail="请等待更新完成或修复游戏后刷新。已卸载可在正常重启后清理。";
   }else if(progress.Invalid){
     title="游戏文件或执行权限异常";
     detail="请检查游戏安装和文件权限。不会更改替换文件的权限。";
   }else if(allowed){
     title="游戏限制已解除";
     detail=progress.Updated>0?"游戏已更新，当前 6 个文件均可执行。":"6 个游戏原件均有执行权限。现在可以启动游戏。";
   }else if(ordinary){
     title="仍有 "+progress.Restricted+" 个游戏原件受限";
     detail="恢复策略已生效。确认后可立即恢复原件权限。";
   }else{
     title="暂未确认游戏已放行";
     detail="请核对恢复策略及原件权限。系统尚未加载时可稍后再试。";
   }
   Step(allowed?"Tick":"Info",title,detail,compact:true);
   if(!legacy&&fileIssue&&progress.Restarted==false){
     Step("Shield","等待游戏文件就绪","已保留朋友的许可和恢复包。文件就绪后请刷新。",
       "刷新状态","Retry",RefreshRecords,compact:true);
     Hint("请先退出游戏和更新程序，再检查安装目录。",true);
     return;
   }
   string next=waitLegacy?"等待正常重启":allowed?"结束本次委托":ordinary?"恢复游戏权限":"核对系统状态";
   string step=waitLegacy?"使用 Windows 的「重启」后，回到这里继续解锁。":
     allowed&&progress.Updated>0?"确认后即可再次锁定，无需朋友重新批准解锁。":
     allowed?"核对并保存结果，无需朋友再次授权。":
     ordinary?"保管人的许可和恢复包已保留，无需重新申请。":"保留原委托和恢复包，确认后继续核验。";
   string label=waitLegacy?null:allowed?(progress.Restarted==true?"完成清理":"完成解锁"):
     ordinary||legacy?"继续解锁":"继续核对";
   Step("Shield",next,step,label,allowed?"Shield":"Unlock",
     label==null?null:(Action)(()=>GameApply(game.record,true)),compact:true);
   Hint(legacy?"本次委托包含旧版副本防护，请按原流程完成清理。":
     allowed?"旧策略可稍后清理，不影响再次锁定。":
     ordinary?"原件放行即可启动游戏。系统策略可以稍后清理。":
     "系统核验未通过时不会显示解锁成功。",!allowed&&!ordinary);
 }
 void ReadRecovery(League game,SignedProtection flow){
   Header("英雄联盟","核对恢复进度",game.root,"Folder");
   Step("Info","正在核对恢复策略和游戏文件","核对 Windows 记录和执行权限。");
   Hint("核对期间不会启动游戏或修改策略。");
   var placeholder=rows.Children[0];
   Task.Run(()=>{
     var progress=flow.InspectRecovery();
     window.Dispatcher.BeginInvoke(new Action(()=>{
       if(quitting||busy||!rows.Children.Contains(placeholder))return;
       if(File.Exists(game.record.file+".done")||File.Exists(game.record.file+".cancelled")){Render();return;}
       if(progress.AccessVerified){
         try{
           flow.FinishAccess();
           StartupCheck.Cancel(game.record.id);
           FriendUnlock.Wake();
           Render();
           return;
         }catch(Exception e){
           System.Diagnostics.Trace.TraceWarning("PactLock resume release: {0}",e.GetType().Name);
         }
       }
       DrawRecovery(game,progress);
     }));
   });
 }
}
