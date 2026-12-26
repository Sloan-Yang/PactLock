using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

// A keeper can explicitly approve the two protocol steps in one click.
// Consent is in memory, limited to the first request for the exact key and
// peer, and consumed before certificate creation. Retries need fresh consent.
sealed class SigningConsent {
 readonly string id,peer,link,raw;
 readonly Stopwatch age=Stopwatch.StartNew();
 bool consumed;
 internal SigningConsent(FriendUnlock.View saved){
   SignedLeague.Require(saved.phase=="waiting"&&saved.label==League.Title&&saved.hasKey&&!saved.hasRecovery&&
     saved.serial==0&&saved.signing==null,"当前委托已变化，请单独核对签名申请。");
   id=saved.id;peer=saved.peer;link=saved.link;raw=saved.raw;
 }
 internal bool Expired {get{return consumed||age.Elapsed>=TimeSpan.FromMinutes(2);}}
 internal bool Consume(FriendUnlock.View row){
   if(Expired||row.id!=id||row.link!=link||row.peer!=peer||row.raw!=raw||row.label!=League.Title||
     !row.hasKey||row.hasRecovery||row.phase!="waiting"||row.signing!="review"||row.serial!=1||row.canResend)return false;
   consumed=true;return true;
 }
}

// The owner receives signed data files only. The RSA signing operation and
// the pre-issued, independent restore package stay on the custodian's PC.
sealed partial class App {
 readonly Dictionary<string,SigningConsent> approvedGames=new Dictionary<string,SigningConsent>();
 void ApprovedGame(Pact p,PairedContact c){
   var saved=FriendUnlock.List().SingleOrDefault(x=>x.id==p.id&&x.label==League.Title&&x.peer==c.peer&&x.link==c.id);
   if(saved!=null&&saved.phase=="waiting"&&saved.signing==null&&!saved.hasRecovery)
     approvedGames[p.id]=new SigningConsent(saved);
 }
 bool ContinueApprovedGame(){
   if(approvedGames.Count==0||busy||quitting||StarVisible)return false;
   foreach(var id in approvedGames.Keys.ToArray())if(approvedGames[id].Expired)approvedGames.Remove(id);
   foreach(var row in FriendUnlock.List()){
     SigningConsent permission;
     if(row.signing!="review"||!approvedGames.TryGetValue(row.id,out permission))continue;
     approvedGames.Remove(row.id);
     IssuePairedPolicy(row,permission);
     return true;
   }
   return false;
 }
 static string PolicyTitle(string status){
   switch(status){
     case "queued":return "请求待发送";
     case "sent":return "等待朋友接收";
     case "review":return "等待朋友签发";
     case "receiving":return "正在接收防护包";
     case "declined":return "朋友已拒绝";
     case "windows":return "需 Windows 签发";
     case "invalid":return "防护包未通过验证";
     case "unavailable":return "无法读取配对资料";
     case "paused":return "同步已暂停";
     case "expired":return "申请已过期";
     case "unlinked":return "未连接保管设备";
     default:return "已收到回执";
   }
 }
 void OnlinePolicyStep(League g,string status,string alias){
   string who=String.IsNullOrEmpty(alias)?"原保管设备":"「"+alias+"」";
   Action send=()=>SendPolicyRequest(g);
   if(status=="queued"||status=="sent"||status=="review"||status=="receiving"){
     string text=status=="queued"?"联网后自动发送给"+who+"。":
       status=="review"?who+"已收到请求。签发后自动回传。":
       status=="receiving"?"收到完整防护包后会自动验证。":
       "请让朋友打开新版 Windows 端的「代管朋友程序」。";
     Step("Shield",PolicyTitle(status),text);
   }else if(status=="paused"){
     Step("Info","恢复设备同步","使用原来的设备和账号连接。","打开朋友设备","Users",OpenCompanion);
   }else if(status=="windows"||status=="unlinked"||status=="unavailable"){
     Step("Info",PolicyTitle(status),"请让保管人在另一台 Windows 签发，或重新选择设备。","离线导出请求","File",()=>ExportPolicyRequest(g));
   }else{
     bool retry=status=="expired"||status=="declined"||status=="invalid";
     Step("Shield",retry?PolicyTitle(status):"向朋友申请策略签名",
       status=="invalid"?"未导入，请核对保管设备与签名证书。":retry?"请与朋友确认后重新申请。":"直接发给"+who+"，签发后自动回传。",
       retry?"重新申请签名":"发送签名请求","Shield",send);
   }
 }
 void ManagedSigning(FriendUnlock.View item,string title,string prefix){
   string state=item.signing;
   if(state=="saved"&&item.hasRecovery){
     Step("Unlock",title,prefix+"防护包已送达，可回传许可和恢复包","给朋友解锁","Unlock",()=>SendSignedRelease(item));
   }else if(state=="review"&&!item.canResend){
     var sign=Step("Shield",title,prefix+"签发后自动回传，恢复包留在这台电脑","签发并回传","Shield",()=>IssuePairedPolicy(item));
     Alternate(sign,"拒绝",()=>{
       if(Ask("拒绝「"+item.alias+"」的本次签名请求？保管密钥会保留。"))FriendUnlock.DeclinePolicy(item);
     });
   }else{
     string note=state=="declined"?"已拒绝签名申请":state=="expired"?"申请已过期，请朋友重新申请":
       state=="returning"?"正在回传防护包":state=="returned"?"已回传，等待朋友接收":
       state=="saved"?"对方已收到，等待确认锁定":"朋友请求再次发送防护包";
     bool resend=item.canResend&&state!="expired"&&state!="returning"&&state!="saved";
     Step("Shield",title,prefix+note,resend?"重新回传":null,"Retry",resend?(Action)(()=>FriendUnlock.ReturnPolicy(item)):null,false);
   }
 }
 void PolicyNotice(string state){
   if(quitting)return;
   if(state=="recovery"){
     try{
       var g=League.Current();
       if(g!=null&&File.Exists(new SignedProtection(g).RecoveryFile)){
         if(pairing!=null&&requestingRelease&&pairing.id==g.record.id)StopPair();
         RefreshFriends();
       }
     }catch(Exception error){System.Diagnostics.Trace.TraceWarning("PactLock recovery notice: {0}",error.GetType().Name);}
     return;
   }
   if(state=="wdac-request"){
     RefreshFriends();
     return;
   }
   if(state=="wdac-guard")Balloon("朋友的防护包已通过验证。请核对证书并在本机确认锁定。",0);
   if(state=="declined")Balloon("朋友拒绝了签名请求，尚未锁定。",0);
   if(state=="windows")Balloon("保管设备无法直接签发，请使用另一台 Windows。",0);
   if(state=="invalid")Balloon("防护包未通过验证。请核对保管设备和签名证书后重新申请。",0);
 }
 async void SendPolicyRequest(League g){
   if(busy||quitting)return;
   Working("正在向原保管设备发送签名请求…");
   try{await Task.Run(()=>FriendUnlock.RequestPolicy(g,new SignedProtection(g)));}
   catch(Exception e){Warn("保管回执已保留，签名请求未提交。可在主界面重试，或按 Ctrl+S 导出签名请求。\r\n\r\n"+e.Message);}
   finally{Working(null);Render();}
 }
 void ExportPolicyRequest(League g){
   var p=g.record;
   string token=File.Exists(g.Marker)?g.Marker:p.ValidToken(g.Pending,false)?g.Pending:p.Received(false)??
     Pick("选择朋友的保管回执","receipt");
   if(token==null)return;
   g.Prepare(false,token);
   var flow=new SignedProtection(g);
   string request=flow.Request();
   string path=Pick("把签名请求发给原保管人","plwdac",true,"League-"+ShortId(p)+".plwdac");
   if(path==null)return;
   using(Pact.Changes()){
     flow.Authorize(false);
     SignedLeague.Require(!flow.Started,"策略已开始部署。");
     Pact.Save(path,request);
     if(!File.Exists(flow.RequestFile))Pact.Save(flow.RequestFile,request);
   }
   MessageBox.Show(window,"将 .plwdac 交给保管人。请对方在另一台 Windows 的代管页找到这项委托或打开原 .pkey，点击「签发 WDAC 策略」，只发回 .plguard。\r\n\r\n委托 "+ShortId(p)+"  ·  本次没有更改系统策略。","PactLock · 签名请求已保存");
 }
 static string ShowPin(string pin){return pin.Substring(0,32)+"\r\n"+pin.Substring(32);}
 bool ImportPolicy(SignedProtection flow,bool recovery,bool force=false){
   string dest=recovery?flow.RecoveryFile:flow.GuardFile;
   if(!force&&File.Exists(dest)){
     try{flow.ReadBundle(dest,recovery);return true;}
     catch(Exception e){Warn("已保存的策略包无法核对，请重新选择原文件。\r\n"+e.Message);}
   }
   string path=Pick(recovery?"选择保管人同意解锁后发来的配套恢复包":"选择保管人签发的防护包",recovery?"plrestore":"plguard");
   if(path==null)return false;
   flow.Cache(path,recovery);
   return true;
 }
 FrameworkElement SigningPanel(string title){
   var panel=(FrameworkElement)((DataTemplate)window.FindResource("SigningSetup")).LoadContent();
   ((TextBlock)panel.FindName("Delegation")).Text=title;
   return panel;
 }
 async Task<X509Certificate2> ChooseSigner(Pact p,string request,string title){
   SignedLeague.AcceptRequest(p,request,SignedLeague.LocalTag(p));
   Working("正在查找这份委托的签名证书…");
   var cert=await Task.Run(()=>PolicyCertificate.Find(p));
   if(cert!=null)return cert;
   Working(null);
   var panel=SigningPanel(title);
   var dialog=new Window{Owner=window,Title="PactLock · 保管端签名",Icon=window.Icon,Content=panel,
     Background=System.Windows.Media.Brushes.White,Foreground=window.Foreground,FontFamily=window.FontFamily,
     FontSize=14,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,
     Width=504,MaxHeight=SystemParameters.WorkArea.Height,SizeToContent=SizeToContent.Height,
     ShowInTaskbar=false,UseLayoutRounding=true};
   ((Button)panel.FindName("PickExisting")).Click+=(s,e)=>{
     try{
       var list=PolicyCertificate.OtherSigners();
       if(list.Count==0){
         MessageBox.Show(dialog,"当前账户没有其他可用的代码签名证书。可直接点「创建证书」，也可由管理员配置带不可导出 RSA 私钥的专用证书。","PactLock · 选择证书");
         return;
       }
       var selected=X509Certificate2UI.SelectFromCollection(list,"PactLock · 保管端","仅选择专用于本次委托的策略签名证书。",
         X509SelectionFlag.SingleSelection,new WindowInteropHelper(dialog).Handle);
       if(selected.Count==1){cert=selected[0];dialog.DialogResult=true;}
     }catch(Exception ex){MessageBox.Show(dialog,"无法打开证书列表。\r\n"+ex.Message,"PactLock");}
   };
   ((Button)panel.FindName("Proceed")).Click+=(s,e)=>dialog.DialogResult=true;
   ((Button)panel.FindName("Later")).Click+=(s,e)=>dialog.DialogResult=false;
   if(dialog.ShowDialog()!=true)return null;
   if(cert!=null)return cert;
   Working("正在本机创建专用证书并核对不可导出私钥…");
   try{return await Task.Run(()=>PolicyCertificate.GetOrCreate(p,request));}
   catch(Exception ex){
     throw new InvalidDataException("Windows 未能创建或核对专用证书。原申请已保留。请检查当前账户的个人证书库权限和系统时间，或联系设备管理员。\r\n\r\n"+ex.Message,ex);
   }
 }
 // One explicit decision for this exact signer, delegation and request.
 // The keeper vault commits the recovery archive before the guard can leave.
 async void IssuePairedPolicy(FriendUnlock.View row,SigningConsent consent=null){
   if(busy||quitting)return;
   try{
     string secret,request;
     var p=FriendUnlock.OnlineSigningKey(row,out secret,out request);
     string owner=SignedLeague.AcceptRequest(p,request,SignedLeague.LocalTag(p));
     if((consent==null||!consent.Consume(row))&&!Ask("为「"+row.alias+"」签发并回传英雄联盟防护？\r\n\r\n委托 "+ShortId(p)+
       " · 将用本机专用证书签发 5 条内置游戏规则，作用于对方整台电脑。若还没有此委托的证书，将在当前 Windows 账户中自动创建。"+
       "\r\n\r\n私钥和恢复包留在这台电脑。只有你同意解锁后才会发送恢复包。更换设备前请从「更多」备份。"))return;
     Working("正在签发防护并加密保存恢复包…");
     await Task.Run(()=>{
       string key,original;
       var current=FriendUnlock.OnlineSigningKey(row,out key,out original);
       SignedLeague.Require(current.id==p.id&&original==request,"委托已变化，请重新核对。");
       using(var cert=PolicyCertificate.GetOrCreate(current,original)){
         PolicyCertificate.CheckScope(current,cert);
         SignedLeague.RequireSigningKey(cert);
         var pair=SignedLeague.Issue(current,key,owner,cert);
         var saved=SignedLeague.OpenRestore(current,SignedLeague.Archive(pair),owner);
         SignedLeague.Match(pair[0],saved);
         FriendUnlock.ReturnPolicy(row,saved.Text);
       }
     });
   }catch(Exception e){Warn(e.Message);}
   finally{Working(null);Render();}
 }
 void RecoveryMenu(FriendUnlock.View item){
   string shortId=item.id.Substring(0,8);
   Menu("查看签名证书指纹 · "+shortId,()=>{
     string pin=FriendUnlock.ReadRecovery(item,null);
     MessageBox.Show(window,"请与朋友核对本次委托 "+shortId+" 的证书 SHA-256。\r\n\r\n"+ShowPin(pin),"PactLock · 签名证书");
   });
   Menu("备份恢复包 · "+shortId,()=>{
     string path=Pick("仅由保管人保存，勿提前交给对方","plrestore",true,"Keep-"+shortId+".plrestore");
     if(path!=null)FriendUnlock.ReadRecovery(item,path);
   });
   Menu("离线导出解锁文件 · "+shortId,()=>ExportSignedFiles(item.id,path=>FriendUnlock.ExportSigned(item,path)));
 }
 void IssueSignedPolicy(){IssueSignedPolicy(null);}
 async void IssueSignedPolicy(FriendUnlock.View row){
   if(busy||quitting)return;
   try{
     string secret=null;
     var p=row==null?friend:FriendUnlock.SigningKey(row,out secret);
     string raw=Pick("打开本次委托的签名策略请求","plwdac");if(raw==null)return;
     string request=SignedLeague.ReadText(raw);
     string owner=SignedLeague.AcceptRequest(p,request,SignedLeague.LocalTag(p));
     string title="英雄联盟 · 委托 "+ShortId(p);
     using(var cert=await ChooseSigner(p,request,title)){
       if(cert==null)return;
       Working(null);
       SignedLeague.Require(SignedLeague.AcceptRequest(p,request,SignedLeague.LocalTag(p))==owner,"委托已变化，请重新核对。");
       PolicyCertificate.CheckScope(p,cert);
       SignedLeague.RequireSigningKey(cert);
       string pin=SignedLeague.Digest(cert.RawData);
       if(!Ask("为"+title+" 签发全机策略？\r\n\r\n"+
         (PolicyCertificate.Dedicated(cert)?"将使用本次委托的自签名测试证书。":"将使用所选代码签名证书。")+
         "此证书独占策略更新权。只签发内置的 5 条游戏规则及其恢复包，不会在这里安装策略。请保留私钥，单独备份恢复包。\r\n\r\n策略证书 SHA-256\r\n"+ShowPin(pin)))return;
       string recovery=Pick("先保存恢复包，留在保管端并另做离线备份","plrestore",true,"Keep-"+ShortId(p)+".plrestore");
       if(recovery==null)return;
       if(row==null)secret=FriendSecret();
       Working("正在本机签发并验证恢复包和防护包…");
       var pair=await Task.Run(()=>SignedLeague.Issue(p,secret,owner,cert));
       Pact.Save(recovery,SignedLeague.Archive(pair));
       var saved=SignedLeague.OpenRestore(p,SignedLeague.ReadText(recovery),owner);
       SignedLeague.Match(pair[0],saved);
       if(row!=null)FriendUnlock.RememberRecovery(row.link,row.id,saved.Text);
       else FriendUnlock.KeepOffline(p,saved.Text);
       if(!Ask("恢复包已回读验证。它包含已签名的撤回策略，请另做离线备份。仅在同意解锁时交给对方。\r\n\r\n确认已保存，并继续导出给对方的防护包？"))return;
       string lockFile=Pick("只向申请人发送防护包","plguard",true,"Send-"+ShortId(p)+".plguard");
       if(lockFile==null)return;
       Pact.Save(lockFile,pair[0].Text);
       SignedLeague.Match(SignedLeague.Parse(p,SignedLeague.ReadText(lockFile),owner,false),saved);
       MessageBox.Show(window,"只发送 .plguard。请通过另一条可信渠道核对下列证书指纹。\r\n\r\n"+ShowPin(pin)+
         (row==null?"\r\n\r\n恢复包已在当前账户加密保存。需要解锁时打开原密钥，许可和恢复包将一起发送或导出。":
         "\r\n\r\n恢复包已在本机关联。朋友锁定后点击「给朋友解锁」，将一起发送恢复包和许可。"),"PactLock · 签发完成");
     }
   }catch(Exception ex){Warn(ex.Message);}
   finally{Working(null);Render();}
 }
}
