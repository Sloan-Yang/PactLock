using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

internal sealed class ProtectionOffer {
 internal enum Action { Close,Ordinary,Advanced,Firmware,Recovery }
 internal readonly string Title,Heading,Note,Button;
 internal readonly string[] Steps;
 internal readonly Action Primary;
 const string Scope="WDAC 对全机生效，可能影响其他区服。解锁需许可和恢复包。";
 const string Standard="普通防护无需更改固件，朋友可用 Windows、Mac 或 Android 保管。";
 internal const string Caption="PactLock · 启用高级防护";

 ProtectionOffer(string title,string heading,string[] steps,string note,Action primary=Action.Close,string button=null){
   Title=title;Heading=heading;Steps=steps;Note=note;Primary=primary;Button=button;
 }
 internal static ProtectionOffer For(LeaguePlan plan,bool pending,bool candidate){
   if(pending)return Waiting();
   if(!plan.Standard)return new ProtectionOffer(
     plan.Managed?"高级防护需要管理员部署":"这台电脑可以启用高级防护",
     "要为这次锁定启用高级防护吗？",new[]{
       "1. 请朋友用另一台 Windows 电脑保管密钥并签发策略。",
       plan.Managed?"2. 请管理员部署策略并重启核验。撤回也需要管理员。":
         "2. 在本机确认锁定并允许管理员操作，应用会自动部署和核验。"
     },Scope,Action.Advanced,"启用高级防护");
   if(plan.BootIssue==CopyPolicy.BootState.Disabled){
     if(!candidate)return Manual(null);
     return new ProtectionOffer("这台电脑可尝试自动设置","需先开启 UEFI 安全启动",new[]{
       "1. 允许管理员检查联想固件、平台密钥和系统盘加密状态。",
       "2. 先备份资料和恢复密钥。检查通过后，经你确认再开启。",
       "3. 重启后打开 PactLock 复查，再请朋友用 Windows 签发策略。"
     },"检查不会修改固件。应用不会自动重启或关闭磁盘加密。",Action.Firmware,"检查并设置");
   }
   if(plan.BootIssue==CopyPolicy.BootState.Legacy)
     return new ProtectionOffer("当前启动模式不支持高级防护","这台电脑正使用传统 BIOS",new[]{
       "高级防护需要 UEFI 安全启动。请先让设备厂商确认系统盘与启动模式兼容，切勿直接切换启动模式。"
     },Standard);
   return new ProtectionOffer("这台电脑暂时无法启用高级防护","本机检查未通过",new[]{
     plan.Reason,"请让管理员核对系统条件，再点击「启用高级防护」重新检查。"
   },Standard);
 }
 static ProtectionOffer Manual(string failure){
   return new ProtectionOffer(failure==null?"需要手动设置才能启用高级防护":"此机型暂不支持自动启用高级防护",
     failure??"先开启 UEFI 安全启动",new[]{
       "1. 备份重要资料和 BitLocker 恢复密钥，保存手头的工作。",
       "2. 打开 Windows「恢复」，在「高级启动」下选择「立即重新启动」。",
       "3. 选「疑难解答 → 高级选项 → UEFI 固件设置 → 重启」。",
       "4. 按厂商指引开启 Secure Boot（安全启动），保存并退出。",
       "5. 回到 PactLock，点击「启用高级防护」重新检查。"
     },"打开设置不会重启。找不到选项请咨询厂商，勿直接切换启动模式。",
     Action.Recovery,"打开恢复设置");
 }
 internal static ProtectionOffer Waiting(){
   return new ProtectionOffer("重启后才能继续设置高级防护","已尝试提交请求，尚未确认生效",new[]{
     "保存工作后，在 Windows 中选择「重启」。重新打开 PactLock 核对结果，再选择高级防护。"
   },"尚未锁定。现在选普通防护，重启后这份委托仍使用普通防护。",Action.Close,"稍后再说");
 }
 internal static ProtectionOffer Failed(int result){
   if(result==SecureBootSetup.Denied)return new ProtectionOffer("没有权限自动设置高级防护","请联系设备管理员",new[]{
     "Windows 拒绝了管理员或固件访问。获得授权后可重新检查。"
   },Standard);
   if(result==SecureBootSetup.Uncertain)return new ProtectionOffer("尚未确认高级防护的设置结果","固件未确认保存成功",new[]{
     "可能已提交部分更改。请先按厂商指引核对，勿重复提交。"
   },Standard);
   if(result==SecureBootSetup.Encrypted)return Manual("系统盘已加密或无法确认状态，无法自动开启安全启动。");
   return Manual("未通过固件检查，请按厂商指引手动开启安全启动。");
 }
 internal static LeaguePlan Resolve(LeaguePlan available,Action choice){
   if(choice==Action.Ordinary)return LeaguePlan.Ordinary;
   if(choice==Action.Advanced&&!available.Standard)return available;
   return null;
 }
}

sealed partial class App {
 bool awaitingFirmware;
 FrameworkElement ProtectionPanel(ProtectionOffer offer){
   var panel=(FrameworkElement)((DataTemplate)window.FindResource("ProtectionSetup")).LoadContent();
   ((TextBlock)panel.FindName("ProtectionTitle")).Text=offer.Title;
   ((TextBlock)panel.FindName("NextTitle")).Text=offer.Heading;
   ((ItemsControl)panel.FindName("NextSteps")).ItemsSource=offer.Steps;
   ((TextBlock)panel.FindName("ProtectionNote")).Text=offer.Note;
   var next=(Button)panel.FindName("Proceed");
   next.Content=offer.Button;
   next.Visibility=Show(offer.Button!=null);
   if(offer.Primary==ProtectionOffer.Action.Recovery)next.Tag=Icon("Computer");
   if(offer.Primary==ProtectionOffer.Action.Close){
     next.Tag=Icon("LaterClock");
     ((Button)panel.FindName("Ordinary")).Style=(Style)window.FindResource("Action");
     next.Style=(Style)window.FindResource("Secondary");
   }
   return panel;
 }
 ProtectionOffer.Action ShowProtection(ProtectionOffer offer){
   var panel=ProtectionPanel(offer);
   var dialog=new Window{Owner=window,Title=ProtectionOffer.Caption,Icon=window.Icon,Content=panel,
     Background=System.Windows.Media.Brushes.White,Foreground=window.Foreground,FontFamily=window.FontFamily,
     FontSize=14,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,
     Width=Math.Min(526,SystemParameters.WorkArea.Width),MaxHeight=SystemParameters.WorkArea.Height,
     SizeToContent=SizeToContent.Height,ShowInTaskbar=false,UseLayoutRounding=true};
   var choice=ProtectionOffer.Action.Close;
   ((Button)panel.FindName("Ordinary")).Click+=(s,e)=>{choice=ProtectionOffer.Action.Ordinary;dialog.Close();};
   ((Button)panel.FindName("Proceed")).Click+=(s,e)=>{choice=offer.Primary;dialog.Close();};
   dialog.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;dialog.Close();}};
   Get<Grid>("Busy").Visibility=Visibility.Collapsed;
   dialog.ShowDialog();
   return choice;
 }
 async Task<LeaguePlan> AskProtection(LeaguePlan available){
   var offer=ProtectionOffer.For(available,awaitingFirmware||File.Exists(SecureBootSetup.Pending),
     available.BootIssue==CopyPolicy.BootState.Disabled&&SecureBootSetup.Candidate());
   var choice=ShowProtection(offer);
   if(choice==ProtectionOffer.Action.Firmware){
     RequireNewGame();
     Working("正在核对固件和系统盘状态…");
     int result;
     try{result=await RunElevated("/secure-boot-setup");}
     catch(Win32Exception e){if(e.NativeErrorCode!=5)throw;result=SecureBootSetup.Denied;}
     if(result==League.Cancelled)return null;
     if(result==0||result==SecureBootSetup.Uncertain){
       awaitingFirmware=true;
       try{SecureBootSetup.MarkSubmitted();}
       catch(Exception){Warn("固件设置结果待核对，无法保存复查提醒。请勿重复提交，重启后重新检查高级防护条件。");return null;}
     }
     choice=ShowProtection(result==0?ProtectionOffer.Waiting():ProtectionOffer.Failed(result));
   }
   if(choice==ProtectionOffer.Action.Recovery)
     Process.Start(new ProcessStartInfo("ms-settings:recovery"){UseShellExecute=true});
   return ProtectionOffer.Resolve(available,choice);
 }
}
