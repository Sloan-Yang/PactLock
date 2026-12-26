using System;
using System.IO;
using System.Diagnostics;
using System.ComponentModel;
using System.Collections.Generic;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Diagnostics.Eventing.Reader;
using System.Collections;
using Microsoft.Win32;
using System.Web.Script.Serialization;

// The test implementation lives only in the isolated test executable. Production
// always constructs CopyPolicy and exposes no switch to override the host.
interface IPolicyHost {
 string Device(Pact p);
 bool Managed {get;}
 void RequirePlatform();
 void RequireCustody(SignedLeague.Bundle guard,bool current);
 long LastStartup();
 IList List();
 bool OnDisk(string id);
 bool Matches(SignedLeague.Bundle b);
 void CheckActivation(SignedLeague.Bundle b,long boot,bool expected);
 long CheckFile(SignedLeague.Bundle b);
 void Probe(bool blocked);
 void Deploy(SignedLeague.Bundle b);
 void RemoveRecovery(League g,SignedLeague.Bundle recovery,long installed);
 void ReleaseLegacy(League g);
}

sealed class CopyPolicy : IPolicyHost {
 internal const string Id="53556c10-0407-4a56-8410-ee95c104aab8";
 internal const string Name="PactLock League CN 1";
 internal const string Scope="签名 WDAC 策略覆盖全机所有账户，按 5 个内部文件名限制游戏、国服登录器和 3 个 LeagueClient 程序，可能影响其他区服。通用 TCLS 只锁原件。";
 internal const string Requirements="当前系统不支持高级防护。需要 64 位 Windows 10 1903 或更新版本。";
 internal const string HandoffNotice="本机需要管理员部署签名 .cip 文件。请先确认可通过同一管理渠道完成部署、更新和撤回。";
 static string Tool {get{return Path.Combine(Environment.SystemDirectory,"CiTool.exe");}}
 // A supported policy format and a safe live activation method are distinct.
 // Use reboot-based deployment before 24H2 even when early CiTool is present.
 // Never change the deployment channel after an ambiguous CiTool failure.
 internal static bool UseManagement(int build,bool x64,bool tool){
   if(!x64||build<18362)throw new InvalidOperationException(Requirements);
   if(build<26100)return true;
   if(!tool)throw new InvalidOperationException("未找到 Windows 的 CiTool，本机无法自动部署高级防护。");
   return false;
 }
 public bool Managed {
   get{
     int build=FileVersionInfo.GetVersionInfo(Path.Combine(Environment.SystemDirectory,"ntoskrnl.exe")).FileBuildPart;
     return UseManagement(build,Environment.Is64BitProcess,File.Exists(Tool));
   }
 }
 static string Stamp(League g){return g.record.file+".copy-v1";}
 public static bool Requested(League g){return g!=null&&File.Exists(Stamp(g));}
 static string Run(string args){
   if(!Environment.Is64BitProcess||!File.Exists(Tool))throw new Exception("此委托需要 Windows 的 CiTool 才能核对原策略。请在原系统上继续。");
   var start=new ProcessStartInfo(Tool,args+" -json"){
     WorkingDirectory=Environment.SystemDirectory,UseShellExecute=false,
     CreateNoWindow=true,RedirectStandardOutput=true};
   using(var p=Process.Start(start)){
     var r=p.StandardOutput.ReadToEndAsync();
     if(!p.WaitForExit(30000))throw new TimeoutException("Windows 返回超时。请稍后重新核对，不要删除记录。");
     string json=r.GetAwaiter().GetResult().Trim().TrimStart('\uFEFF');
     if(p.ExitCode!=0)throw new Exception("Windows 应用控制请求失败。错误码 "+p.ExitCode);
     var result=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json);
     object code;
     if(result==null||!result.TryGetValue("OperationResult",out code)||!0.Equals(code))
       throw new Exception("Windows 无法确认应用控制操作结果。请保留委托并复查。");
     return json;
   }
 }
 internal static System.Collections.IList Inventory(){
   var list=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(Run("-lp"));
   object policies;
   if(!list.TryGetValue("Policies",out policies)||!(policies is System.Collections.IList))throw new Exception("无法确认 Windows 策略列表。");
   return (System.Collections.IList)policies;
 }
 static bool Present(){
   foreach(object row in Inventory()){
     var map=row as Dictionary<string,object>;object val;
     if(map==null||!map.TryGetValue("PolicyID",out val))throw new Exception("无法识别策略编号。");
     if(!String.Equals(Convert.ToString(val).Trim('{','}'),Id,StringComparison.OrdinalIgnoreCase))continue;
     object sys,sign,friendly,baseId;
     if(!map.TryGetValue("IsSystemPolicy",out sys)||!false.Equals(sys)||
        !map.TryGetValue("IsSignedPolicy",out sign)||!false.Equals(sign)||
        !map.TryGetValue("FriendlyName",out friendly)||!Name.Equals(friendly)||
        !map.TryGetValue("BasePolicyID",out baseId)||!String.Equals(Convert.ToString(baseId).Trim('{','}'),Id,StringComparison.OrdinalIgnoreCase))
       throw new Exception("该策略无法确认为本工具的独立策略。未修改任何策略。");
     return true;
   }
   return false;
 }
 static void WriteResource(string resource,string f){
   using(var src=typeof(CopyPolicy).Assembly.GetManifestResourceStream(resource)){
     if(src==null)throw new Exception("此版本未包含验证资源。");
     using(var dest=new FileStream(f,FileMode.CreateNew,FileAccess.Write,FileShare.None)){src.CopyTo(dest);dest.Flush(true);}
   }
 }
 // Only the bundled, return-code-only test image may run here. Never run an external program as a probe.
 static bool Refused(string f){
   try{
    using(var p=Process.Start(new ProcessStartInfo(f){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory})){
      if(!p.WaitForExit(6000)||p.ExitCode!=68)throw new Exception("测试样本未正常返回。");
      return false;
    }
   }catch(Win32Exception e){
    if(new[]{5,577,1260,4551,4550}.Contains(e.NativeErrorCode))return true;
    throw;
   }
 }
 internal static bool CheckNotice(){
   string dir=Path.Combine(Path.GetTempPath(),"PactLockNotice-"+Guid.NewGuid().ToString("N"));
   Directory.CreateDirectory(dir);
   string probe=Path.Combine(dir,"PactLock-Notice-Test.exe");
   try{
     WriteResource("LeagueProbe",probe);
     using(var file=new FileStream(probe,FileMode.Open,FileAccess.Read,FileShare.Read))
     using(var src=typeof(CopyPolicy).Assembly.GetManifestResourceStream("LeagueProbe")){
       if(file.Length!=src.Length)return false;
       for(int i=0;i<file.Length;i++)if(file.ReadByte()!=src.ReadByte())return false;
       return Refused(probe);
     }
   }finally{
     try{File.Delete(probe);Directory.Delete(dir);}catch(IOException){}
   }
 }
 static string Tmp(){
   var acl=new DirectorySecurity();
   acl.SetAccessRuleProtection(true,false);
   foreach(var who in new[]{WellKnownSidType.BuiltinAdministratorsSid,WellKnownSidType.LocalSystemSid})
     acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(who,null),FileSystemRights.FullControl,
       InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
   string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"PactLockTest-"+Guid.NewGuid().ToString("N"));
   if(Directory.Exists(folder))throw new Exception("测试目录已存在。");
   Directory.CreateDirectory(folder,acl);return folder;
 }
 // No new unsigned installation path. A pre-upgrade policy is retained
 // alongside its new independent, signed policy until authorized release.
 public void ReleaseLegacy(League g){
   g.record.Verify(g.Permit,true);
   if(!Requested(g)&&!File.Exists(Tool))return;
   SignedLeague.RequireRetired(g.record,Inventory());
   if(!Requested(g))return;
   if(File.ReadAllText(Stamp(g))!=Id)throw new Exception("旧版副本策略记录异常，请检查备份。");
   if(Present())Run("-rp {"+Id+"}");
   if(Present())throw new Exception("Windows 尚未卸载原有副本策略。请重启后继续解锁。");
   File.Delete(Stamp(g));
 }
 public string Device(Pact p){return SignedLeague.LocalTag(p);}
 public IList List(){return Inventory();}
 internal enum BootState { Enabled, Disabled, Legacy, Unknown }
 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool GetFirmwareType(out uint type);
 internal static BootState BootStatus(uint firmware,object enabled){
   if(firmware==1)return BootState.Legacy;
   if(1.Equals(enabled))return BootState.Enabled;
   if(0.Equals(enabled))return BootState.Disabled;
   return BootState.Unknown;
 }
 internal static BootState ReadBoot(){
   uint firmware=0;
   try{if(!GetFirmwareType(out firmware))firmware=0;}
   catch(EntryPointNotFoundException){/* Older Windows. */}
   object enabled=null;
   try{
     enabled=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\SecureBoot\State","UEFISecureBootEnabled",null);
   }catch(UnauthorizedAccessException){}
    catch(System.Security.SecurityException){}
    catch(IOException){}
   return BootStatus(firmware,enabled);
 }
 internal static string BootIssue(BootState state){
   switch(state){
     case BootState.Enabled:return null;
     case BootState.Legacy:return "当前使用传统 BIOS 启动，无法使用 UEFI 安全启动。";
     case BootState.Disabled:return "本机未开启 UEFI 安全启动。";
     default:return "Windows 未能读取安全启动状态。";
   }
 }
 public void RequirePlatform(){
   bool managed=Managed;
   var state=ReadBoot();
   bool admin=new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
   if(state==BootState.Legacy||state==BootState.Disabled||!admin&&state!=BootState.Enabled)
     throw new InvalidOperationException(BootIssue(state));
   // An elevated transition must obtain a positive answer from firmware,
   // even if the registry says enabled. An absent value is not "disabled".
   if(admin){
     string home=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0");
     const string command=@"$ErrorActionPreference='Stop'; Import-Module ($PSHOME+'\Modules\SecureBoot\SecureBoot.psd1'); $state=SecureBoot\Confirm-SecureBootUEFI; if ($state -isnot [bool]) { exit 1 }; if ($state) { exit 0 }; exit 2";
     var check=new ProcessStartInfo(Path.Combine(home,"powershell.exe"),"-NoProfile -NonInteractive -Command \""+command+"\""){
       WorkingDirectory=Environment.SystemDirectory,UseShellExecute=false,CreateNoWindow=true};
     check.EnvironmentVariables["PSModulePath"]=Path.Combine(home,"Modules");
     using(var ps=Process.Start(check)){
       if(ps==null||!ps.WaitForExit(15000))throw new TimeoutException("安全启动检查超时。");
       if(ps.ExitCode==2)throw new InvalidOperationException(BootIssue(BootState.Disabled));
       if(ps.ExitCode!=0)throw new InvalidOperationException(BootIssue(BootState.Unknown));
     }
   }
   if(managed)PolicyActivation.RequireLog();
 }
 public void RequireCustody(SignedLeague.Bundle guard,bool current){SignedLeague.RequireExternal(guard,current);}
 // Use the most recent full kernel start, not a logout, sleep or fast startup.
 // An unavailable log cannot authorize completion of either transition.
 public long LastStartup(){
   var q=new EventLogQuery("System",PathType.LogName,
     "*[System[Provider[@Name='Microsoft-Windows-Kernel-Boot'] and EventID=27] and EventData[Data[@Name='BootType']='0']]"){ReverseDirection=true};
   using(var reader=new EventLogReader(q))
   using(var e=reader.ReadEvent(TimeSpan.FromSeconds(5))){
     if(e==null||!e.TimeCreated.HasValue)throw new InvalidOperationException("无法核实 Windows 完整启动时间。");
     return e.TimeCreated.Value.ToUniversalTime().Ticks;
   }
 }
 public bool OnDisk(string id){return PolicyFiles.Find(id)!=null;}
 public bool Matches(SignedLeague.Bundle b){
   var current=PolicyFiles.Find(b.PolicyId);
   return current!=null&&current.Bytes.SequenceEqual(b.Policy);
 }
 public void CheckActivation(SignedLeague.Bundle b,long boot,bool expected){
   PolicyActivation.Check(b,boot,expected);
 }
 public long CheckFile(SignedLeague.Bundle b){
   return PolicyFiles.Check(PolicyFiles.Find(b.PolicyId),b.Policy);
 }
 public void Probe(bool blocked){
   if(blocked&&!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)){
     SignedLeague.Require(CheckNotice(),"Windows 未拦截内置测试样本，请核对签名防护。");
     return;
   }
   string dir=Tmp(),probe=Path.Combine(dir,"PactLock-Probe.exe");
   try{
     WriteResource("LeagueProbe",probe);
     using(var freeze=new FileStream(probe,FileMode.Open,FileAccess.Read,FileShare.Read)){
       if(Refused(probe)!=blocked)
         throw new Exception(blocked?"Windows 尚未拦截内置测试样本，请复查。":"内置样本仍被拦截，无法确认游戏能否启动。请稍后重试或核对其他策略。");
     }
   }finally{
     try{File.Delete(probe);Directory.Delete(dir);}catch(IOException){}
   }
 }
 public void Deploy(SignedLeague.Bundle b){
   SignedLeague.Require(!Managed,"本机须由管理员部署签名策略后重启。");
   string dir=Tmp(),cip=Path.Combine(dir,new Guid(b.PolicyId).ToString("B")+".cip");
   try{
     // Only bytes validated in this elevated process. Never pass the user's
     // file name, XML, command line or an executable received from a peer.
     SignedLeague.Write(cip,b.Policy);
     using(var freeze=File.Open(cip,FileMode.Open,FileAccess.Read,FileShare.Read)){
       SignedLeague.Require(SignedLeague.Read(cip).SequenceEqual(b.Policy),"签名策略暂存失败。");
       Run("-up \""+cip+"\"");
     }
   }finally{
     try{File.Delete(cip);Directory.Delete(dir);}catch(IOException){}
   }
 }
 public void RemoveRecovery(League g,SignedLeague.Bundle b,long installed){
   g.record.Verify(g.Permit,true);
   RequirePlatform();
   SignedLeague.Require(!Managed,"请由原部署渠道撤回已核验的恢复策略。");
   SignedLeague.Require(b.Recovery,"不能直接撤回签名锁定策略。");
   SignedLeague.CheckInventory(g.record,Inventory(),b);
   long fileTime=CheckFile(b);
   long boot=LastStartup();
   SignedLeague.Require(boot>installed&&boot>fileTime,
      "尚未确认恢复策略部署后的完整重启。请在下次正常重启后继续清理。");
   // Only the matched v2 recovery package can reach this point.
   Run("-rp {"+SignedLeague.Id(g.record)+"}");
 }
}
