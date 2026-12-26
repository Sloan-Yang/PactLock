using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

// A user-session guard. This is not a kernel execution policy. Only a
// verified, locally confirmed application can be closed after it launches.
internal sealed class CopyMonitor {
 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool IsProcessCritical(IntPtr process,out bool critical);
 [DllImport("advapi32.dll",SetLastError=true)]
 static extern bool OpenProcessToken(IntPtr process,uint rights,out IntPtr token);
 [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
 readonly int session,self;
 readonly SecurityIdentifier user;
 public CopyMonitor(){
   using(var process=Process.GetCurrentProcess()){session=process.SessionId;self=process.Id;}
   using(var account=WindowsIdentity.GetCurrent())user=account.User;
 }
 readonly Dictionary<int,DateTime> known=new Dictionary<int,DateTime>();
 readonly HashSet<int> inaccessible=new HashSet<int>();
 string generation="";
 internal bool Check(Process process,List<CopyProfile> profiles,bool enforce){
   if(process.SessionId!=session||process.Id==self||process.HasExited)return false;
   var started=process.StartTime.ToUniversalTime();
   var relevant=profiles.Where(p=>p.since<=started.Ticks&&p.Active()).ToArray();
   if(relevant.Length==0)return false;
   // Pin the process object before resolving its image. A recycled PID
   // must never cause a different application to be closed.
   var handle=process.Handle;
   bool critical;
   if(!IsProcessCritical(handle,out critical)||critical)return false;
   var module=process.MainModule;
   if(module==null)throw new IOException("等待应用就绪。");
   string path=module.FileName;
   if(!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||
      path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows)+"\\",StringComparison.OrdinalIgnoreCase))
     return false;
   var rule=ProgramIdentity.Match(path,relevant.SelectMany(p=>p.rules));
   if(rule==null)return false;
   IntPtr token;
   if(!OpenProcessToken(handle,8,out token))return false; // query owner only
   try{
     using(var owner=new WindowsIdentity(token))if(!user.Equals(owner.User))return false;
   }finally{CloseHandle(token);}
   CopyProfile profile=relevant.First(p=>p.rules.Contains(rule));
   using(Pact.Changes()){
     if(process.HasExited||!profile.Active())return false;
     var p=profile.record;
     var game=rule.part>=0?League.Load(p.file):null;
     var current=CopyProfile.Load(p,game);
     if(current.since!=profile.since||ProgramIdentity.Match(path,current.rules)==null||
        process.HasExited||process.StartTime.ToUniversalTime()!=started)return false;
     if(enforce)process.Kill();
   }
   return true;
 }
 internal bool Scan(List<CopyProfile> profiles){
   var tag=String.Join(",",profiles.Select(x=>x.delegation+"-"+x.since));
   if(tag!=generation){known.Clear();inaccessible.Clear();generation=tag;}
   bool stopped=false;
   var present=new HashSet<int>();
   foreach(Process process in Process.GetProcesses()){
     using(process){
       int id=process.Id;
       present.Add(id);
       if(inaccessible.Contains(id))continue;
       try{
         if(process.SessionId!=session){inaccessible.Add(id);continue;}
         DateTime created=process.StartTime;
         DateTime old;
         if(known.TryGetValue(id,out old)&&old==created)continue;
         if(Check(process,profiles,true))stopped=true;
         known[id]=created;
       }catch(IOException){ /* Image may still be opening. Revisit next scan. */ }
        catch(System.ComponentModel.Win32Exception error){
          // A newly created image can be temporarily unavailable. Skip
          // only definite access denials; tolerate a short loader race.
          if(error.NativeErrorCode==5)inaccessible.Add(id);
        }
        catch(InvalidOperationException){ /* Already closed. */ }
        catch(Exception){inaccessible.Add(id);}
     }
   }
   foreach(int id in known.Keys.Where(id=>!present.Contains(id)).ToArray())known.Remove(id);
   inaccessible.IntersectWith(present);
   return stopped;
 }
}

internal static class CopyGuard {
 const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
 const string RunName="PactLock - 副本防护";
 internal const string Argument="/copies";
 internal const string Terms="本账户登录时启动副本防护，关闭主窗口后仍在托盘运行。匹配的副本和重装程序启动后会被关闭。请先保存并退出目标程序。";
 static string Local(string action){
   using(var user=WindowsIdentity.GetCurrent())return @"Local\PactLock-Copies-1-"+user.User.Value+"-"+action;
 }
 static string Command {get{return "\""+Forms.Application.ExecutablePath+"\" "+Argument;}}
 static bool NormalStore {get{return String.Equals(Pact.Store,Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PactLock","Records"),StringComparison.OrdinalIgnoreCase);}}
 static bool SignIn(bool enable){
   if(!NormalStore)return false;
   try{
     using(var key=enable?Registry.CurrentUser.CreateSubKey(RunKey):Registry.CurrentUser.OpenSubKey(RunKey,true)){
       if(key==null)return !enable;
       if(enable){
         if(Command.Length>260)return false;
         key.SetValue(RunName,Command,RegistryValueKind.String);
         return Command==key.GetValue(RunName) as string;
       }
       if(Command==key.GetValue(RunName) as string)key.DeleteValue(RunName,false);
       return true;
     }
   }catch(Exception){return false;}
 }
 static bool Signal(){
   try{using(var ev=EventWaitHandle.OpenExisting(Local("refresh")))return ev.Set();}
   catch(WaitHandleCannotBeOpenedException){return false;}
 }
 internal static bool Watching(Pact p){
   if(!NormalStore||!File.Exists(CopyProfile.FileName(p)))return false;
   try{using(var ready=EventWaitHandle.OpenExisting(Local(p.id)))return ready.WaitOne(0);}
   catch(Exception){return false;}
 }
 internal static void Start(Pact p){
   if(!NormalStore)return;
   // A managed computer may refuse startup entries while permitting a
   // visible guard for the current session. Still start and verify it.
   bool startsOnSignIn=SignIn(true);
   using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Local(p.id))){
     if(!Signal()){
       using(var worker=Process.Start(new ProcessStartInfo(Forms.Application.ExecutablePath,Argument){
         WorkingDirectory=Environment.SystemDirectory,UseShellExecute=false})){
         if(worker==null)throw new IOException("无法启动后台副本防护。");
       }
     }
     if(!ready.WaitOne(4500))throw new IOException("原件已受限，副本防护尚未就绪。请点击「检查防护」重试。");
   }
   if(!startsOnSignIn)Forms.MessageBox.Show("本次登录的副本防护已启动。Windows 未允许添加登录启动项。下次登录后请打开 PactLock，点「检查防护」恢复。","PactLock · 副本防护");
 }
 internal static void Finish(Pact p){
   if(!File.Exists(p.file+".done"))return;
   try{
     if(File.Exists(CopyProfile.FileName(p)))File.Delete(CopyProfile.FileName(p));
     if(!NormalStore)return;
     Signal();
     bool failed;
     if(CopyProfile.Find(out failed).Count==0&&!failed)SignIn(false);
   }catch(Exception){/* The signed completion marker takes precedence. */}
 }
 static void ShowDesktop(){
   try{using(var p=Process.Start(new ProcessStartInfo(Forms.Application.ExecutablePath){UseShellExecute=false})){}}
   catch(Exception){Forms.MessageBox.Show("无法打开主窗口。请从原位置打开 PactLock。");}
 }
 internal static int Run(){
   if(!NormalStore)return 1;
   bool created;
   using(var refresh=new EventWaitHandle(false,EventResetMode.AutoReset,Local("refresh"),out created)){
     if(!created){refresh.Set();return 0;}
     using(var icon=System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath))
     using(var tray=new Forms.NotifyIcon{Icon=icon,Text="PactLock · 副本防护"})
     using(var menu=new Forms.ContextMenu())
     using(var cancel=new ManualResetEvent(false)){
       menu.MenuItems.Add("打开 PactLock",(s,e)=>ShowDesktop());
       menu.MenuItems.Add("退出本次副本防护",(s,e)=>{
         if(Forms.MessageBox.Show("退出后，本次登录期间只保留原件限制。下次登录会再次检查。","PactLock · 副本防护",
            Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Warning,Forms.MessageBoxDefaultButton.Button2)==Forms.DialogResult.Yes)
           cancel.Set();
       });
       tray.ContextMenu=menu;tray.Click+=(s,e)=>{var mouse=e as Forms.MouseEventArgs;
         if(mouse!=null&&mouse.Button==Forms.MouseButtons.Left)ShowDesktop();};
       var profileEvents=new Dictionary<string,EventWaitHandle>();
       var profiles=new List<CopyProfile>();
       var monitor=new CopyMonitor();
       DateTime check=DateTime.MinValue,notice=DateTime.MinValue;
       bool failed=false,reported=false;
       // Never block the tray message loop while reading application files.
       using(var dispatcher=new Forms.Control()){
         // BeginInvoke needs a real window handle before the first worker notification.
         if(dispatcher.Handle==IntPtr.Zero)throw new InvalidOperationException("无法创建托盘窗口。");
         Action<string> notify=text=>dispatcher.BeginInvoke(new Action(()=>{
           tray.Visible=true;tray.ShowBalloonTip(4500,"PactLock · 副本防护",text,Forms.ToolTipIcon.Info);
         }));
         var work=new Thread(()=>{
           try{
             bool reload=true;
             while(!cancel.WaitOne(0)){
               if(reload||DateTime.UtcNow>=check){
                 profiles=CopyProfile.Find(out failed);
                 foreach(string id in profileEvents.Keys.Where(id=>!profiles.Any(p=>p.delegation==id)).ToArray()){
                   profileEvents[id].Reset();profileEvents[id].Dispose();profileEvents.Remove(id);
                 }
                 if(profiles.Count==0&&!failed){SignIn(false);break;}
                 foreach(var p in profiles)if(!profileEvents.ContainsKey(p.delegation)){
                   var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Local(p.delegation));
                   profileEvents.Add(p.delegation,ready);ready.Set();
                 }
                 if(failed&&!reported)notify("存在无法核对的防护记录。请打开主窗口检查。");
                 reported=failed;check=DateTime.UtcNow.AddSeconds(12);
               }
               if(profiles.Count>0&&monitor.Scan(profiles)&&DateTime.UtcNow>=notice){
                 notice=DateTime.UtcNow.AddSeconds(6);
                 notify("已关闭受限应用的副本。可在主窗口向朋友申请解锁。");
               }
               reload=WaitHandle.WaitAny(new WaitHandle[]{cancel,refresh},450)==1;
             }
           }catch(Exception){notify("防护检查中断。请打开 PactLock 重新检查。");}
           finally{
             foreach(var ev in profileEvents.Values){ev.Reset();ev.Dispose();}
             dispatcher.BeginInvoke(new Action(Forms.Application.ExitThread));
           }
         }){IsBackground=true};
         tray.Visible=true;
         work.Start();
         try{Forms.Application.Run();}
         finally{cancel.Set();work.Join(3000);tray.Visible=false;}
       }
     }
   }
   return 0;
 }
}

sealed partial class App {
 string CopyHint(Pact p,bool active){
   if(!active)return "后台副本防护未就绪。点击「检查防护」核对后继续。";
   return "副本和可识别的重装将在启动后关闭。需保持本账户的副本防护运行。";
 }
 void RepairCopies(Pact p,League game){
   p.RequireCurrent();
   p.Verify(p.file+".active",false);
   if(!Ask(CopyGuard.Terms+"\r\n\r\n为本次委托启动副本防护？"))return;
   bool rebuild=!File.Exists(CopyProfile.FileName(p));
   if(!rebuild){
     try{CopyProfile.Load(p,game);}
     catch(System.Security.Cryptography.CryptographicException){rebuild=true;}
     catch(InvalidDataException){rebuild=true;}
   }
   if(rebuild){
     using(Pact.Changes()){
       p.RequireCurrent();
       p.Verify(p.file+".active",false);
       if(game!=null)game.CheckOriginals();
       else using(var t=new Target(p.path,false))if(!t.Locked()||!p.id.EndsWith(t.id,StringComparison.Ordinal))
         throw new IOException("找不到受限原件，无法为旧委托建立副本防护。");
       CopyProfile.Collect(p,game).Save();
       CopyProfile.Load(p,game);
     }
   }
   CopyGuard.Start(p);
 }
}
