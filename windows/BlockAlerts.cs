using System;
using System.IO;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Threading;

// The helper is a visible, opt-in, event-only task for this interactive account.
// No logon trigger, passwords, network, command shell, or event-supplied arguments.
static class BlockAlerts {
 const string Channel="Microsoft-Windows-CodeIntegrity/Operational";
 const string Author="PactLock / League block notice";
 const string Command="/blocked-league ";
 static string Sid {get{return WindowsIdentity.GetCurrent().User.Value;}}
 static string TaskName {get{return "PactLock - League notice - "+Sid;}}
 static string Tag(League g){return g.record.file+".alerts";}
 static string LastSeen(League g){return g.record.file+".notice-seen";}
 public static bool Enabled(League g){return g!=null && File.Exists(Tag(g));}
 internal static string Query(string user,Pact signed=null){
   string id=signed==null?CopyPolicy.Id:SignedLeague.Id(signed),name=signed==null?CopyPolicy.Name:SignedLeague.LockName;
   string sid=new SecurityIdentifier(user).Value;
   return "*[System[EventID=3077 and (Security[@UserID='"+sid+"'] or Security[@UserID='S-1-5-18'])] and EventData[Data[@Name='PolicyName']='"+name+"' and (Data[@Name='PolicyGUID']='{"+id+"}' or Data[@Name='PolicyGUID']='{"+id.ToUpperInvariant()+"}')]]";
 }
 static string Subscription(League g){
   return "<QueryList><Query Id=\"0\" Path=\""+Channel+"\"><Select Path=\""+Channel+"\">"+Query(Sid,CopyPolicy.Requested(g)?null:g.record)+"</Select></Query></QueryList>";
 }
 static dynamic Service(){
   dynamic svc=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));svc.Connect();return svc;
 }
 static dynamic Lookup(dynamic folder){
   try{return folder.GetTask(TaskName);}
   catch(COMException e){if((uint)e.ErrorCode==0x80070002u)return null;throw;}
   catch(FileNotFoundException){return null;}
 }
 static void Owned(dynamic task,League g){
   OwnedDefinition(task.Definition,g.record.id);
 }
 static void OwnedDefinition(dynamic def,string id){
   if(def.RegistrationInfo.Author!=Author || def.Actions.Count!=1 ||
      def.Actions[1].Arguments!=Command+id || def.Principal.RunLevel!=0)
     throw new Exception("同名任务不属于本次委托，未做修改。");
 }
 internal static void Register(League g,bool validateOnly){
   dynamic svc=Service();dynamic folder=svc.GetFolder(@"\");
   dynamic previous=Lookup(folder);int flag=2;
   if(previous!=null){Owned(previous,g);flag=4;}
   dynamic def=svc.NewTask(0);
   def.RegistrationInfo.Author=Author;
   def.RegistrationInfo.Description="仅在 PactLock 英雄联盟策略阻止启动时显示解锁提示。可在 PactLock 的英雄联盟页关闭。";
   def.Principal.UserId=Sid;def.Principal.LogonType=3;def.Principal.RunLevel=0;
   def.Settings.Hidden=false;def.Settings.Enabled=true;def.Settings.MultipleInstances=2;
   def.Settings.DisallowStartIfOnBatteries=false;def.Settings.StopIfGoingOnBatteries=false;
   def.Settings.StartWhenAvailable=false;def.Settings.ExecutionTimeLimit="PT0S";
   dynamic t=def.Triggers.Create(0);
   t.Subscription=Subscription(g);t.Enabled=true;
   dynamic a=def.Actions.Create(0);
   a.Path=Application.ExecutablePath;
   a.Arguments=Command+g.record.id;
   a.WorkingDirectory=Application.StartupPath;
   if(validateOnly){
     OwnedDefinition(def,g.record.id);
     folder.RegisterTaskDefinition(TaskName,def,1,Sid,null,3);
     return;
   }
   dynamic registered=folder.RegisterTaskDefinition(TaskName,def,flag,Sid,null,3);
   Owned(registered,g);
   if(!registered.Enabled)throw new Exception("任务未启用。");
   if(!Enabled(g)){try{Pact.Save(Tag(g),Sid);}catch{if(previous==null)folder.DeleteTask(TaskName,0);throw;}}
 }
 public static void Remove(League g){
   if(!Enabled(g))return;
   if(File.ReadAllText(Tag(g))!=Sid)throw new Exception("请使用开启提醒的 Windows 账户关闭提醒。");
   dynamic svc=Service();dynamic folder=svc.GetFolder(@"\");dynamic task=Lookup(folder);
   if(task!=null){Owned(task,g);folder.DeleteTask(TaskName,0);}
   File.Delete(Tag(g));
   if(File.Exists(LastSeen(g)))File.Delete(LastSeen(g));
 }
 public static bool Eligible(League g,string id,SignedProtection flow=null){
   if(g==null||g.record.id!=id||(!CopyPolicy.Requested(g)&&!(flow??new SignedProtection(g)).Locked)||!File.Exists(g.Marker)||
      File.Exists(g.record.file+".done")||File.Exists(g.record.file+".cancelled"))return false;
   try{g.record.Verify(g.Marker,false);return true;}catch{return false;}
 }
 public static bool OnBlocked(string id){
   try{
     var g=League.Current();
     if(!Eligible(g,id)||!Enabled(g)||File.ReadAllText(Tag(g))!=Sid)return false;
     if(new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))return false;
     bool first;
     using(var single=new Mutex(true,@"Local\PactLock-Notice-"+id,out first)){
       if(!first)return false;
       string f=LastSeen(g);
       if(File.Exists(f)&&(DateTime.UtcNow-File.GetLastWriteTimeUtc(f)).TotalSeconds<4)return false;
       return Notice.ShowBlocked(()=>{
         try{if(File.Exists(f))File.SetLastWriteTimeUtc(f,DateTime.UtcNow);else Pact.Save(f,"");}
         catch(IOException){}catch(UnauthorizedAccessException){}
       });
     }
   }catch{return false;}
 }
 public static int Configure(string id,bool enable){
   try{
     var g=League.Current();
     if(g==null||id!=g.record.id)throw new Exception("原委托已结束，未修改提醒。");
     if(enable){
       if(!Eligible(g,id))throw new Exception("请先确认副本防护和保管回执有效。");
       if(MessageBox.Show("为当前用户添加可见的 Windows 事件提醒任务？\r\n\r\n只有 PactLock 的英雄联盟策略产生 3077 拦截事件时，才会以普通权限打开本程序的提醒。关闭主窗口仍可提示。Windows 自己的提示可能同时出现。\r\n\r\n请保留此文件的位置。随时可点“关闭拦截提醒”移除任务。",
          "PactLock · 开启拦截提醒",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return 2;
       Register(g,false);
     }else Remove(g);
     return 0;
   }catch(Exception e){MessageBox.Show(e.Message,"PactLock · 提醒设置失败",MessageBoxButtons.OK,MessageBoxIcon.Warning);return 1;}
 }
 public static void Toggle(IWin32Window owner){
   var g=League.Current();
   if(g==null)throw new Exception("当前没有生效的委托。");
   bool enable=!Enabled(g);
   var ps=new ProcessStartInfo(Application.ExecutablePath,(enable?"/enable-notice ":"/disable-notice ")+g.record.id){Verb="runas",UseShellExecute=true};
   using(var p=Process.Start(ps)){if(p==null)return;p.WaitForExit();if(p.ExitCode!=0)return;}
   if(!enable){MessageBox.Show(owner,"已关闭拦截提醒。游戏锁定不变。");return;}
   // A real block of the bundled harmless sample exercises the OS event path.
   // No game, user-supplied image, or change to the existing policy is involved.
   try{
    var start=DateTime.UtcNow;
    if(!CopyPolicy.CheckNotice())throw new Exception("测试样本未被系统拦截，请检查副本防护。");
    for(int i=0;i<36;i++){
      if(File.Exists(LastSeen(g))&&File.GetLastWriteTimeUtc(LastSeen(g))>=start)return;
      Thread.Sleep(200);
    }
    throw new Exception("尚未确认弹窗送达。可直接打开副本测试，或改用“添加提示入口”。");
   }catch(Exception ex){MessageBox.Show(owner,"已注册提醒任务。"+ex.Message,"PactLock · 实测未通过",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
 }
}
