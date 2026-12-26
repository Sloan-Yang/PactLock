using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Pending work is derived from the custody inbox. The UI remembers only IDs,
// never the key, message body, approval callback or a second copy of the inbox.
sealed partial class App {
 sealed class RequestNotice {
   internal string key,sender,action,label,icon,number;
   internal long expires;
 }
 readonly DispatcherTimer requestExpiry=new DispatcherTimer();
 HashSet<string> pendingIds=new HashSet<string>();
 string bannerRequest,reviewTarget;
 bool refreshAfterWork;
 bool ReviewingAllowed {get{return !busy&&!StarVisible&&trial==null&&(pairing==null||!pairing.IsTrial);}}

 void ConfigureRequests(){
   Get<Button>("ViewRequest").Click+=(s,e)=>OpenRequest(bannerRequest);
   Get<Button>("DismissRequest").Click+=(s,e)=>DismissRequest();
   requestExpiry.Tick+=(s,e)=>{requestExpiry.Stop();RefreshFriends();};
   window.Closed+=(s,e)=>requestExpiry.Stop();
 }
 static string SignatureId(FriendUnlock.View item){
   return "sign/"+item.link+"/"+item.id+"/"+item.serial;
 }
 static string RequestLabel(string label){
   return label==League.Title?"英雄联盟 · 国服":label;
 }
 // Use the same filtering as the actual rows, including expiry, unbinding,
 // answered invitations and requests superseded by a queued release.
 bool UpdateRequests(NativeMail mail,Map[] incoming,FriendUnlock.View[] managed){
   var notices=new List<RequestNotice>();
   foreach(var row in incoming){
     string link=NativeMail.Text(row,"link");
     var pact=NativeMail.Parse(NativeMail.Text(row,"raw"));
     bool release=pact.pub!=null;
     notices.Add(new RequestNotice{key=NativeMail.Text(row,"id"),sender=mail.me.contacts[link].alias,
       action=release?"申请解锁":pact.label==League.Title?"邀请你保管并签发":"邀请你保管",
       label=RequestLabel(pact.label),number=ShortId(pact),icon=release?"Unlock":"Key",
       expires=NativeMail.Number(row,"expires")});
   }
   foreach(var item in managed){
     if(item.signing!="review"||!item.hasKey||(item.phase!="waiting"&&item.phase!="locked"))continue;
     notices.Add(new RequestNotice{key=SignatureId(item),sender=item.alias,
       action=item.canResend?"请求重新发送防护包":"申请签发防护策略",label=RequestLabel(item.label),
       number=item.id.Substring(0,8),icon="Shield",expires=item.signingExpires});
   }
   var fresh=notices.LastOrDefault(n=>!pendingIds.Contains(n.key));
   pendingIds=new HashSet<string>(notices.Select(n=>n.key));
   if(!pendingIds.Contains(reviewTarget))reviewTarget=null;
   int count=pendingIds.Count;
   var badge=Get<Border>("RequestBadge");
   badge.Visibility=Show(count>0);
   Get<TextBlock>("RequestCount").Text=count==0?"":count>99?"99+":count.ToString();
   string pending=count+" 条待处理申请";
   var tab=(TabItem)roles.Items[1];
   tab.ToolTip=count>0?pending:null;
   AutomationProperties.SetName(tab,count>0?"代管朋友程序，"+pending:"代管朋友程序");

   requestExpiry.Stop();
   long next=notices.Where(n=>n.expires>0).Select(n=>n.expires).DefaultIfEmpty(0).Min();
   if(next>0){
     requestExpiry.Interval=TimeSpan.FromSeconds(Math.Max(1,Math.Min(86400,next-DevicePackets.Now)));
     requestExpiry.Start();
   }

   // Dismissal affects only the banner. Repeated syncs of the same pending
   // IDs cannot re-open it or cause a second Windows notification.
   var current=fresh??notices.FirstOrDefault(n=>n.key==bannerRequest);
   if(current==null)DismissRequest();
   else{
     bannerRequest=current.key;
     var banner=Get<Border>("RequestBanner");
     var sender=Get<TextBlock>("RequestSender");
     sender.Text=current.sender;sender.ToolTip=current.sender;
     Get<TextBlock>("RequestAction").Text=current.action;
     var detail=Get<TextBlock>("RequestDetail");
     detail.Text=current.label+"  ·  委托 "+current.number;
     detail.ToolTip=detail.Text;
     Get<System.Windows.Shapes.Path>("RequestIcon").Data=Icon(current.icon);
     AutomationProperties.SetName(banner,current.sender+current.action+current.label+"，"+pending);
     banner.Visibility=Visibility.Visible;
     if(fresh!=null)NotifyRequest(fresh.key);
   }
   return count>0;
 }
 void RefreshRequests(){
   try{
     var mail=NativeMail.View();
     var all=FriendUnlock.List();
     var incoming=mail==null?new Map[0]:mail.Requests(all).ToArray();
     UpdateRequests(mail,incoming,ManagedInbox(all,incoming));
   }catch(Exception){/* Keep the last valid snapshot. The custody page reports read errors. */}
 }
 void DismissRequest(){
   bannerRequest=null;
   Get<Border>("RequestBanner").Visibility=Visibility.Collapsed;
 }
 void OpenRequest(string key){
   if(!ReviewingAllowed||quitting||key==null||!pendingIds.Contains(key))return;
   // Only an explicit click changes tabs. Retain any local lock setup and
   // re-read the inbox; navigation alone must never approve a request.
   reviewTarget=key;
   if(bannerRequest==key)DismissRequest();
   friend=null;friendFile=null;devicesOpen=false;
   if(roles.SelectedIndex==1)Render();
   else roles.SelectedIndex=1;
   window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
     if(reviewTarget!=key||roles.SelectedIndex!=1||!ReviewingAllowed)return;
     var row=rows.Children.OfType<Grid>().FirstOrDefault(x=>Equals(x.Tag,key));
     if(row!=null)row.BringIntoView();
   }));
 }
 void MarkRequest(string key){
   var row=(Grid)rows.Children[rows.Children.Count-1];
   row.Tag=key;
   if(reviewTarget!=key)return;
   var disc=(Border)row.FindName("Disc");
   disc.Background=ColorOf("Accent");
   ((System.Windows.Shapes.Path)row.FindName("Symbol")).Stroke=System.Windows.Media.Brushes.White;
   ((TextBlock)row.FindName("Title")).Foreground=ColorOf("Accent");
 }
}
