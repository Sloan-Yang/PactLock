using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using Forms=System.Windows.Forms;

sealed partial class App {
 Forms.NotifyIcon tray;
 int noticeTab=-1;
 string trayRequest;
 bool quitting,hinted;
 WindowState restoreState=WindowState.Normal;
 readonly Stopwatch lastNotice=new Stopwatch();

 [DllImport("user32.dll",CharSet=CharSet.Unicode)]
 static extern IntPtr FindWindow(string className,string title);
 [DllImport("user32.dll")]
 static extern bool IsWindowEnabled(IntPtr window);

 // Only the interactive entry point participates. Probes, elevated operations
 // and block notices must still be able to finish in separate processes.
 static int RunDesktop(){
   bool first;
   string name;
   using(var user=System.Security.Principal.WindowsIdentity.GetCurrent())
     name=@"Local\PactLock-Desktop-"+user.User.Value;
   using(var reopen=new EventWaitHandle(false,EventResetMode.AutoReset,name,out first)){
     if(!first){reopen.Set();return 0;}
     var application=new Application();
     var desktop=new App();
     application.SessionEnding+=(s,e)=>desktop.quitting=true;
     var listener=ThreadPool.RegisterWaitForSingleObject(reopen,(s,timeout)=>{
       desktop.window.Dispatcher.BeginInvoke(new Action(desktop.ShowDesktop));
     },null,Timeout.Infinite,false);
     try{return application.Run(desktop.window);}
     finally{listener.Unregister(null);desktop.StopTray();}
   }
 }
 void StartTray(){
   if(tray!=null)return;
   try{
     tray=new Forms.NotifyIcon{Text="PactLock"};
     tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(typeof(App).Assembly.Location);
     if(tray.Icon==null){StopTray();return;}
     tray.ContextMenu=new Forms.ContextMenu();
     tray.ContextMenu.MenuItems.Add("显示主窗口",(s,e)=>ShowDesktop());
     var usage=new Forms.MenuItem("分享使用统计"){Checked=System.IO.File.Exists(DeviceInbox.MetricsChoice)};
     usage.Click+=(s,e)=>{
       var file=DeviceInbox.MetricsChoice;
       try{
         if(System.IO.File.Exists(file))System.IO.File.Delete(file);
         else{
           if(Forms.MessageBox.Show("允许 PactLock 通过现有设备连接上报系统、版本和锁定成功次数吗？不含应用名称、路径、消息或密钥。可在此随时关闭。",
              "分享使用统计",Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Question,Forms.MessageBoxDefaultButton.Button2)!=Forms.DialogResult.Yes)return;
           System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
           System.IO.File.WriteAllText(file,"1");
           if(inbox!=null)inbox.ReportUsage(false);
         }
       }catch(Exception){Forms.MessageBox.Show("无法保存偏好，请检查本机存储权限。","PactLock");}
       usage.Checked=System.IO.File.Exists(file);
     };
     tray.ContextMenu.MenuItems.Add(usage);
     tray.ContextMenu.MenuItems.Add("-");
     tray.ContextMenu.MenuItems.Add("退出 PactLock",(s,e)=>QuitDesktop());
     tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)ShowDesktop();};
     tray.BalloonTipClicked+=(s,e)=>{
       string request=trayRequest;
       ShowDesktop();
       if(request!=null&&request.StartsWith("release/",StringComparison.Ordinal)){
         OpenRelease(request.Substring(8));return;
       }
       if(request!=null){OpenRequest(request);return;}
       if(noticeTab>=0){
         if(ReviewingAllowed){
           if(noticeTab==1){friend=null;friendFile=null;devicesOpen=false;}
           roles.SelectedIndex=noticeTab;
           if(noticeTab==0&&pairing==null)programs.SelectedIndex=0;
           Render();
         }
         return;
       }
     };
     tray.Visible=true;
     window.StateChanged+=TrackWindowState;
   }catch(Exception error){
     Trace.TraceWarning("PactLock tray: {0}",error.Message);
     StopTray();
   }
 }
 void StopTray(){
   if(tray==null)return;
   window.StateChanged-=TrackWindowState;
   var icon=tray.Icon;
   var actions=tray.ContextMenu;
   tray.Dispose();
   tray=null;
   if(actions!=null)actions.Dispose();
   if(icon!=null)icon.Dispose();
 }
 void TrackWindowState(object sender,EventArgs args){
   if(window.WindowState==WindowState.Minimized)HideToTray();
   else restoreState=window.WindowState;
 }
 bool HideToTray(){
   // Keep normal window controls usable on a desktop without Explorer.
   if(tray==null||!tray.Visible||FindWindow("Shell_TrayWnd",null)==IntPtr.Zero)return false;
   window.Hide();
   if(!hinted&&!lastNotice.IsRunning){
     hinted=true;
     Balloon("PactLock 仍在运行。单击托盘图标恢复窗口，右键可退出。");
   }
   return true;
 }
 void ShowDesktop(){
   if(quitting||!window.IsLoaded)return;
   bool hidden=!window.IsVisible||window.WindowState==WindowState.Minimized;
   if(window.WindowState==WindowState.Minimized)window.WindowState=restoreState;
   if(!window.IsVisible)window.Show();
   window.Activate();
   if(hidden)RefreshFriends();
 }
 void QuitDesktop(){
   // A modal dialog already owns the window. Never bypass its confirmation.
   if(quitting||!IsWindowEnabled(Handle))return;
   if(busy||holds.Count>0)ShowDesktop();
   quitting=true;
   try{window.Close();}
   finally{quitting=false;} // Close can be cancelled by the existing guards.
 }
 void Balloon(string text,int tab=-1,string request=null){
   if(tray==null)return;
   noticeTab=tab;
   trayRequest=request;
   try{tray.ShowBalloonTip(6000,"PactLock",text,Forms.ToolTipIcon.Info);}
   catch(Exception error){Trace.TraceWarning("PactLock notification: {0}",error.Message);}
 }
 bool CanNotify(){
   return tray!=null&&(!window.IsVisible||window.WindowState==WindowState.Minimized||!window.IsActive)&&
     (!lastNotice.IsRunning||lastNotice.Elapsed.TotalSeconds>=8);
 }
 void NotifyRelease(string id){
   if(!CanNotify())return;
   lastNotice.Restart();
   Balloon("收到解锁授权。请在 PactLock 中查看并确认。",0,"release/"+id);
 }
 void NotifyRequest(string key){
   if(!CanNotify())return;
   lastNotice.Restart();
   // Keep the sender / app name inside PactLock, not on the lock screen.
   Balloon("有新的待处理申请，点击查看。",1,key);
 }
 void Notify(){
   if(requestingRelease&&pairing!=null&&!pairing.IsTrial){
     // Resolve signed replies first so a click opens the correct program,
     // even when the generic reply callback precedes the normal refresh.
     string id=pairing.id;
     RefreshFriends();
     if(approvals.Exists(x=>x.pact.id==id))return;
   }
   if(!CanNotify())return;
   lastNotice.Restart();
   Balloon("朋友已回复你的申请，点击打开 PactLock。",0);
 }
}
