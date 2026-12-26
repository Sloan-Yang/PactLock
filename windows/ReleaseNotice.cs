using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

// A permit is a durable option to unlock. Neither the notification nor the
// selected tab owns it. Only the button on the matching local record can
// change access, after re-reading the record and checking the signature.
sealed partial class App {
 sealed class ReleaseNotice {
   internal Pact pact;
   internal bool game,ready;
 }
 List<ReleaseNotice> approvals=new List<ReleaseNotice>();
 readonly HashSet<string> deferredReleases=new HashSet<string>();
 string bannerRelease;

 // The encrypted inbox can commit a grant just before shutdown, before
 // the UI dispatcher gets to stage it. Recover that gap even when offline.
 void ResumeSavedPermits(){
   try{
     var me=DeviceProfile.Load();
     if(me==null||!me.enabled||me.contacts.Count==0)return;
     foreach(var permit in FriendUnlock.Pending(me,me.contacts))ReceiveFriendPermit(permit);
   }catch(Exception e){System.Diagnostics.Trace.TraceWarning("PactLock pending releases: {0}",e.GetType().Name);}
 }
 void ConfigureReleases(){
   var badge=Get<Button>("ReleaseBadge");
   var tab=(TabItem)roles.Items[0];
   tab.SizeChanged+=(s,e)=>badge.Margin=new Thickness(Math.Max(0,tab.ActualWidth-17),11,0,0);
   badge.Click+=(s,e)=>{
     if(approvals.Count==1){OpenRelease(approvals[0].pact.id);return;}
     var list=new ContextMenu{PlacementTarget=badge,Placement=PlacementMode.Bottom,FontFamily=window.FontFamily};
     foreach(var item in approvals){
       string id=item.pact.id;
       var row=new MenuItem{Header=RequestLabel(item.pact.label)+"  ·  "+ShortId(item.pact)};
       row.Click+=(sender,args)=>OpenRelease(id);
       list.Items.Add(row);
     }
     if(list.HasItems)list.IsOpen=true;
   };
   Get<Button>("ViewRelease").Click+=(s,e)=>OpenRelease(bannerRelease);
   Get<Button>("LaterRelease").Click+=(s,e)=>Run(()=>DeferRelease(bannerRelease));
 }
 void DeferRelease(string id){
   if(id!=null)deferredReleases.Add(id);
 }
 bool ViewingRelease(ReleaseNotice item){
   if(roles.SelectedIndex!=0||pairing!=null||trial!=null||settingUp)return false;
   if(item.game)return programs.SelectedIndex==0;
   var p=records.SelectedItem as Pact;
   return programs.SelectedIndex==1&&p!=null&&p.id==item.pact.id;
 }
 void OpenRelease(string id){
   if(!ReviewingAllowed||quitting||pairing!=null)return;
   var item=approvals.FirstOrDefault(x=>x.pact.id==id);
   if(item==null)return;
   Run(()=>{
     item.pact.RequireCurrent();
     deferredReleases.Remove(id);
     settingUp=false;
     loading=true;
     try{
       roles.SelectedIndex=0;
       programs.SelectedIndex=item.game?0:1;
       if(!item.game){programPath=programId=null;records.SelectedItem=item.pact;}
     }finally{loading=false;}
     Get<ScrollViewer>("Scroll").ScrollToTop();
   });
 }
 // Done, replaced, cancelled and unverified records never become actions.
 // Avoid loading or verifying old receipts on every mailbox refresh.
 List<ReleaseNotice> PendingReleases(){
   var result=new List<ReleaseNotice>();
   foreach(var p in records.Items.OfType<Pact>()){
     if(!File.Exists(p.Inbox(true))||File.Exists(p.file+".done")||File.Exists(p.file+".cancelled"))continue;
     try{
       if(p.Received(true)==null||!p.ValidToken(p.file+".active",false)&&!p.ValidToken(p.file+".hold",false))continue;
       p.RequireCurrent();
       result.Add(new ReleaseNotice{pact=p,ready=true});
     }catch(Exception){/* A damaged record must not hide other approvals. */}
   }
   try{
     var game=League.Current();
     if(game!=null){
       var flow=new SignedProtection(game);
       if(!flow.Restoring&&flow.HasPermit&&game.record.ValidToken(File.Exists(game.Marker)?game.Marker:game.Pending,false))
         result.Add(new ReleaseNotice{pact=game.record,game=true,ready=!flow.Started||File.Exists(flow.RecoveryFile)});
     }
   }catch(Exception){/* The League detail page reports read/verification errors. */}
   return result;
 }
 void UpdateReleases(){
   var next=PendingReleases();
   var fresh=next.FirstOrDefault(x=>!approvals.Any(old=>old.pact.id==x.pact.id&&old.ready==x.ready));
   approvals=next;
   deferredReleases.RemoveWhere(id=>!next.Any(x=>x.pact.id==id));
   if(fresh!=null){
     deferredReleases.Remove(fresh.pact.id);
     if(window.IsLoaded)NotifyRelease(fresh.pact.id);
   }
   int count=next.Count;
   var badge=Get<Button>("ReleaseBadge");
   badge.Visibility=Show(count>0);
   badge.Content=count>99?"99+":count.ToString();
   string summary="查看 "+count+" 份解锁授权";
   AutomationProperties.SetName(badge,summary);
   var tab=(TabItem)roles.Items[0];
   AutomationProperties.SetName(tab,count>0?"锁定本机程序，"+summary:"锁定本机程序");
   var view=Get<Button>("ViewRelease");
   bool canOpen=trial==null&&pairing==null;
   badge.IsEnabled=view.IsEnabled=canOpen;
   view.ToolTip=canOpen?null:"请先完成或退出当前配对";
   badge.ToolTip=canOpen?summary:view.ToolTip;
   ToolTipService.SetShowOnDisabled(view,true);
   ToolTipService.SetShowOnDisabled(badge,true);
   // The selected program has its own confirmation row. Elsewhere use
   // navigation only, so an unrelated click can never approve a new grant.
   var current=next.Where(x=>!ViewingRelease(x)&&!deferredReleases.Contains(x.pact.id))
     .OrderByDescending(x=>x==fresh?2:x.pact.id==bannerRelease?1:0).FirstOrDefault();
   var banner=Get<Border>("ReleaseBanner");
   banner.Visibility=Show(current!=null);
   bannerRelease=current==null?null:current.pact.id;
   if(current==null)return;
   string title=current.ready?"已获授权，等待你确认":"已获授权，等待恢复包";
   string detail=RequestLabel(current.pact.label)+"  ·  委托 "+ShortId(current.pact);
   Get<TextBlock>("ReleaseTitle").Text=title;
   var text=Get<TextBlock>("ReleaseDetail");
   text.Text=detail;text.ToolTip=detail;
   AutomationProperties.SetName(banner,title+"，"+detail);
 }
 void ConfirmStep(Pact p,bool game){
   bool deferred=deferredReleases.Contains(p.id);
   var confirm=Step("Unlock",deferred?"解锁许可已保留":"已获授权，等待你确认",
     game&&p.label==League.Title?"确认后将核对防护策略并恢复游戏权限。":"确认后解除限制，结束本次委托。",
     "确认解锁","Unlock",()=>{
       var current=PendingReleases().FirstOrDefault(x=>x.pact.id==p.id&&x.game==game&&x.ready);
       if(current==null||!ViewingRelease(current)){
         Render();return;
       }
       p.RequireCurrent();
       if(game)GameApply(p,true);
       else UnlockApproved(p);
     },!deferred);
   if(!deferred)Alternate(confirm,"稍后",()=>DeferRelease(p.id));
 }
}
