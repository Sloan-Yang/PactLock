using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

// Visible, per-user startup entry only while a full boot is outstanding.
// A sign-out or fast startup must not consume the check. Remove it once
// checked (even on failure), on release, or if the record no longer matches.
// Opening the app handles a moved EXE, disabled startup and old records.
internal static class StartupCheck {
 const string Login=@"Software\Microsoft\Windows\CurrentVersion\Run";
 const string Label="PactLock - Verify game protection";
 internal static string Arguments(string id){
   if(!DevicePackets.PactId(id))throw new InvalidDataException("委托编号无效。");
   return " /check-after-boot "+id;
 }
 internal static bool Schedule(string id){
   try{
     string command="\""+Forms.Application.ExecutablePath+"\""+Arguments(id);
     if(command.Length>260)return false;
     using(var key=Registry.CurrentUser.CreateSubKey(Login)){
       key.SetValue(Label,command,RegistryValueKind.String);
       return command==key.GetValue(Label) as string;
     }
   }catch(Exception){return false;}
 }
 internal static void Cancel(string id){
   try{
     using(var key=Registry.CurrentUser.OpenSubKey(Login,true)){
       string command=key==null?null:key.GetValue(Label) as string;
       if(command!=null&&command.EndsWith(Arguments(id),StringComparison.Ordinal))key.DeleteValue(Label,false);
     }
   }catch(Exception){/* An obsolete command checks the current delegation before doing anything. */}
 }
 internal static int Check(string id){
   if(!DevicePackets.PactId(id))return 1;
   bool sameBoot=false;
   try{
     var game=League.Current();
     if(game==null||game.record.id!=id)return 0;
     var flow=new SignedProtection(game);
     if(!flow.NeedsObservation)return 0;
     try{sameBoot=!flow.ObserveLock();}
     catch(Exception){
       // The user may be opening the app at the same time, or Windows may
       // still be bringing the event log and the game volume online.
       Thread.Sleep(3000);
       var current=League.Current();
       if(current==null||current.record.id!=id||!flow.NeedsObservation)return 0;
       sameBoot=!flow.ObserveLock();
     }
     return 0;
   }catch(Exception){
     Forms.MessageBox.Show("未能确认重启后英雄联盟防护仍然有效。请打开 PactLock 查看原委托并重新检查。没有更改游戏文件或系统策略。",
       "PactLock · 防护待核对",Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon.Warning);
     return 1;
   }finally{if(!sameBoot)Cancel(id);}
 }
}
sealed partial class App {
 string scheduleError;
 bool observing;
 void ScheduleObservation(League game){
   scheduleError=StartupCheck.Schedule(game.record.id)?null:game.record.id;
 }
 async void CheckOnOpen(){
   if(observing||quitting)return;
   observing=true;
   League game=null;
   try{
     game=League.Current();
     if(game==null)return;
     var flow=new SignedProtection(game);
     if(!flow.NeedsObservation)return;
     bool done=await Task.Run(()=>flow.ObserveLock());
     if(quitting||busy||flow.Restoring||flow.HasPermit||File.Exists(game.record.file+".done"))return;
     failedId=null;
     if(done)StartupCheck.Cancel(game.record.id);
     else ScheduleObservation(game);
     FriendUnlock.Wake();
   }catch(Exception e){
     System.Diagnostics.Trace.TraceWarning("PactLock observation: {0}",e.GetType().Name);
     if(game!=null&&!quitting&&!busy&&failedId!=game.record.id){
       failedId=game.record.id;
       StartupCheck.Cancel(game.record.id);
       Balloon("英雄联盟防护复查未通过。请在原委托中核对签名策略和游戏原件。",0);
     }
   }finally{
     observing=false;
     if(!quitting&&!busy)Render();
   }
 }
}
