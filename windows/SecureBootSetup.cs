using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

// Firmware setup is independent of the ordinary lock and is never invoked by
// a network message. Only the documented local ThinkPad enable command exists.
// https://docs.lenovocdrt.com/ref/bios/settings/thinkpad/secureboot/
// https://docs.lenovocdrt.com/ref/bios/wmi/wmi_guide/
internal static class SecureBootSetup {
 const string Bios=@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS";
 const string Provider=@"root\wmi";
 internal static bool Supported(string manufacturer,string family,CopyPolicy.BootState boot){
   return boot==CopyPolicy.BootState.Disabled&&"LENOVO".Equals(manufacturer,StringComparison.OrdinalIgnoreCase)&&
     (family??"").StartsWith("ThinkPad ",StringComparison.OrdinalIgnoreCase);
 }
 internal static bool Candidate(){
   try{
     return Supported(Registry.GetValue(Bios,"SystemManufacturer",null) as string,
       Registry.GetValue(Bios,"SystemFamily",null) as string,CopyPolicy.ReadBoot());
   }catch(Exception){return false;}
 }
 internal static bool Eligible(bool candidate,bool keysReady,bool plainVolume,string current,string allowed,object password){
   return candidate&&keysReady&&plainVolume&&password!=null&&Convert.ToString(password)=="0"&&
     current=="SecureBoot,Disable"&&(allowed??"").Split(',').Select(x=>x.Trim()).Contains("Enable");
 }
 // A pending attempt (including an ambiguous save) requires Windows
 // readback after reboot. Relaunching PactLock cannot verify it.
 internal static string Pending {get{return Path.Combine(Pact.Store,"secure-boot.pending");}}
 static string BootStamp(){
   using(var os=One(@"root\CIMV2","SELECT LastBootUpTime FROM Win32_OperatingSystem"))
     return Convert.ToString(os["LastBootUpTime"]);
 }
 internal static string CheckResult(string submitted,string current,CopyPolicy.BootState state){
   if(String.IsNullOrEmpty(submitted)||String.IsNullOrEmpty(current)||submitted==current)return null;
   return state==CopyPolicy.BootState.Enabled?
     "已确认安全启动已开启。新建锁定时，点击「启用高级防护」继续检查。已有委托保持不变。":
     "重启后仍未确认安全启动已开启。此机型暂时无法自动启用高级防护，请按厂商指引核对。仍可使用普通防护。";
 }
 internal static void MarkSubmitted(){
   Directory.CreateDirectory(Pact.Store);
   var stamp=BootStamp();
   if(String.IsNullOrEmpty(stamp))throw new IOException("未能读取本次启动时间。");
   Pact.Save(Pending,stamp);
 }
 internal static string Review(){
   if(!File.Exists(Pending)||new FileInfo(Pending).Length>128)return null;
   string message=CheckResult(File.ReadAllText(Pending),BootStamp(),CopyPolicy.ReadBoot());
   if(message!=null)File.Delete(Pending);
   return message;
 }
 static ManagementObject One(string scope,string query){
   using(var search=new ManagementObjectSearcher(scope,query))
   using(var rows=search.Get()){
     var row=rows.Cast<ManagementObject>().SingleOrDefault();
     if(row==null)throw new InvalidOperationException("未找到所需的固件管理接口。");
     return row;
   }
 }
 static bool KeysReady(){
   string dir=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0");
   const string test=@"$ErrorActionPreference='Stop'; Import-Module ($PSHOME+'\Modules\SecureBoot\SecureBoot.psd1'); if ((SecureBoot\Confirm-SecureBootUEFI) -ne $false) { exit 1 }; $setup=SecureBoot\Get-SecureBootUEFI -Name SetupMode; $pk=SecureBoot\Get-SecureBootUEFI -Name PK; if ($setup.Bytes.Length -ne 1 -or $setup.Bytes[0] -ne 0 -or $pk.Bytes.Length -lt 1) { exit 1 }; exit 0";
   var start=new ProcessStartInfo(Path.Combine(dir,"powershell.exe"),"-NoProfile -NonInteractive -Command \""+test+"\""){
     CreateNoWindow=true,UseShellExecute=false,WorkingDirectory=Environment.SystemDirectory};
   start.EnvironmentVariables["PSModulePath"]=Path.Combine(dir,"Modules");
   using(var process=Process.Start(start))return process!=null&&process.WaitForExit(15000)&&process.ExitCode==0;
 }
 static bool PlainSystemVolume(){
   string drive=Path.GetPathRoot(Environment.SystemDirectory).Substring(0,2);
   using(var volume=One(@"root\CIMV2\Security\MicrosoftVolumeEncryption","SELECT * FROM Win32_EncryptableVolume WHERE DriveLetter='"+drive+"'"))
   using(var protection=volume.InvokeMethod("GetProtectionStatus",null,null))
   using(var conversion=volume.InvokeMethod("GetConversionStatus",null,null)){
     return Convert.ToString(protection["ReturnValue"])=="0"&&Convert.ToString(protection["ProtectionStatus"])=="0"&&
       Convert.ToString(conversion["ReturnValue"])=="0"&&Convert.ToString(conversion["ConversionStatus"])=="0";
   }
 }
 static string Invoke(ManagementObject target,string operation,string parameter,string value){
   using(var input=target.GetMethodParameters(operation)){
     if(input!=null&&parameter!=null)input[parameter]=value;
     using(var result=target.InvokeMethod(operation,input,null)){
       if(operation=="GetBiosSelections")return Convert.ToString(result["Selections"]);
       return Convert.ToString(result["return"]);
     }
   }
 }
 internal const int Unsupported=1,Denied=10,Uncertain=11,Encrypted=12;
 // A failed setter must not trigger SaveBiosSettings, which would also
 // commit unrelated changes already pending in the vendor interface.
 internal static int SetterResult(string value){
   switch(value){
     case "Success":return 0;
     case "Access Denied":return Denied;
     case "Not Supported":case "Invalid Parameter":case "Item is show only, inaccessible":return Unsupported;
     default:return Uncertain;
   }
 }
 static int Check(){
   if(!Candidate()||!KeysReady())return Unsupported;
   if(!PlainSystemVolume())return Encrypted;
   using(var state=One(Provider,"SELECT * FROM Lenovo_BiosPasswordSettings"))
   using(var query=One(Provider,"SELECT * FROM Lenovo_GetBiosSelections"))
   using(var setting=One(Provider,"SELECT * FROM Lenovo_BiosSetting WHERE CurrentSetting LIKE 'SecureBoot,%'")){
     return Eligible(true,true,true,Convert.ToString(setting["CurrentSetting"]),
       Invoke(query,"GetBiosSelections","Item","SecureBoot"),state["PasswordState"])?0:Unsupported;
   }
 }
 internal static int ConfirmAndEnable(){
   if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))return Denied;
   bool submitted=false;
   try{
     if(File.Exists(Pending))return League.Cancelled;
     int result=Check();
     if(result!=0)return result;
     const string question="即将通过联想固件接口请求开启安全启动。此设置影响整台电脑，可能影响双系统、其他启动盘和磁盘恢复。\r\n\r\n请先备份资料，确认系统支持安全启动且没有其他待保存的固件改动。PactLock 不会自动重启，也不会更改密钥或关闭磁盘加密。\r\n\r\n确认在这台 ThinkPad 上开启安全启动？";
     if(MessageBox.Show(question,ProtectionOffer.Caption,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return League.Cancelled;
     result=Check();
     if(result!=0)return result;
     if(File.Exists(Pending))return League.Cancelled;
     using(var setter=One(Provider,"SELECT * FROM Lenovo_SetBiosSetting"))
     using(var saver=One(Provider,"SELECT * FROM Lenovo_SaveBiosSettings")){
       submitted=true;
       result=SetterResult(Invoke(setter,"SetBiosSetting","parameter","SecureBoot,Enable"));
       if(result!=0)return result;
       if(Invoke(saver,"SaveBiosSettings",null,null)!="Success")return Uncertain;
     }
     return 0;
   }catch(UnauthorizedAccessException){return submitted?Uncertain:Denied;}
    catch(ManagementException e){
     if(submitted)return Uncertain;
     return e.ErrorCode==ManagementStatus.AccessDenied?Denied:Unsupported;
   }catch(Exception){return submitted?Uncertain:Unsupported;}
 }
}
sealed partial class App {
 async void VerifyBootRequest(){
   if(!File.Exists(SecureBootSetup.Pending))return;
   try{
     var text=await Task.Run(()=>SecureBootSetup.Review());
     if(text!=null&&window.IsLoaded){
       MessageBox.Show(window,text,ProtectionOffer.Caption,MessageBoxButton.OK,MessageBoxImage.Information);
       if(!busy)Render();
     }
   }catch(Exception){/* Keep the pending marker for the next successful read. */}
 }
}
