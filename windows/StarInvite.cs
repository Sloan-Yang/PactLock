using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

sealed partial class App {
 const string ProjectUrl="https://github.com/Sloan-Yang/PactLock";
 string starMarker=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
   "PactLock","Preferences","star-invite-shown");
 Action<string> visitProject=url=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
 bool StarVisible {get{return Get<Grid>("StarInvite").Visibility==Visibility.Visible;}}
 void ConfigureStarInvite(){
   Get<Button>("StarEntry").Click+=(s,e)=>ShowStarInvite();
   var open=Get<Button>("OpenStar");
   open.ToolTip=ProjectUrl;
   open.Click+=(s,e)=>{
     if(!StarVisible)return;
     DismissStar();
     try{visitProject(ProjectUrl);}
     catch(Exception){
       MessageBox.Show(window,"无法打开浏览器。可手动访问以下项目主页。\r\n\r\n"+ProjectUrl,"PactLock");
     }
   };
   Get<Button>("SkipStar").Click+=(s,e)=>DismissStar();
   Get<Border>("StarShade").MouseLeftButtonDown+=(s,e)=>{e.Handled=true;DismissStar();};
 }
 // A local preference only. Failure to save it must never interrupt a lock,
 // and two open windows must not invite the same Windows user twice.
 void OfferStar(Pact pact,bool completedLock){
   if(!completedLock||pact.IsTrial)return;
   if(inbox!=null)inbox.ReportUsage(true);
   if(StarVisible)return;
   try{
     Directory.CreateDirectory(Path.GetDirectoryName(starMarker));
     using(File.Open(starMarker,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
   }catch(IOException){return;}
    catch(UnauthorizedAccessException){return;}
    catch(System.Security.SecurityException){return;}
   ShowStarInvite();
 }
 // Explicit opens remain available after the automatic invitation is skipped.
 void ShowStarInvite(){
   if(StarVisible)return;
   Get<DockPanel>("Main").IsEnabled=false;
   Get<Grid>("StarInvite").Visibility=Visibility.Visible;
   Get<Button>("SkipStar").Focus();
 }
 void DismissStar(){
   Get<Grid>("StarInvite").Visibility=Visibility.Collapsed;
   Get<DockPanel>("Main").IsEnabled=!busy;
   Get<Button>("StarEntry").Focus();
 }
}
