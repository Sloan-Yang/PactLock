using System;
using System.IO;
using System.Linq;
using System.Windows;
using Map=System.Collections.Generic.Dictionary<string,object>;

sealed partial class App {
 bool history;
 FriendUnlock.View[] ManagedInbox(FriendUnlock.View[] all,Map[] incoming){
   return all.Where(k=>k.label!="PactLock 配对测试"&&
     (history||k.phase!="released"&&k.phase!="revoked")&&
     !incoming.Any(r=>NativeMail.Text(r,"link")==k.link&&NativeMail.Text(r,"raw")==k.raw)).ToArray();
 }
 void CustodianInbox(){
   Menu("打开离线密钥",()=>OpenKey(null));
   var mail=NativeMail.View();
   var all=FriendUnlock.List();
   var incoming=mail==null?new Map[0]:mail.Requests(all).ToArray();
   var visible=ManagedInbox(all,incoming);
   bool review=UpdateRequests(mail,incoming,visible);
   int peers=mail==null?0:mail.me.contacts.Count;
   bool empty=visible.Length==0&&incoming.Length==0;
   if(devicesOpen||empty&&peers==0&&!all.Any(x=>x.phase=="revoked")){
     Header(peers==0?"添加朋友设备":"朋友设备",Network,peers==0?"配对一次，以后直接收发申请":"已配对 "+peers+" 台设备","Users",Network=="实时在线");
     if(mail==null)BindingView(null);else DeviceList(mail,false);
     if(devicesOpen){
       Get<System.Windows.Controls.Button>("PairBack").Visibility=Visibility.Visible;
     }
     return;
   }
   Menu("管理朋友设备",OpenCompanion);
   if(all.Any(k=>k.phase=="released"||k.phase=="revoked"))
     Menu(history?"隐藏历史委托":"显示历史委托",()=>history=!history);
   Header("我代管的程序",review?"待处理":empty?"等待委托":"已保管",
     Network+"  ·  已配对 "+peers+" 台设备","Users",!review&&!empty);
   foreach(var row in incoming)IncomingRow(mail,row,all);
   ManagedRows(visible);
   if(empty){
     var test=mail==null?null:mail.Incoming.Values.Cast<Map>()
       .Where(x=>NativeMail.Number(x,"testAt")>DevicePackets.Now-900)
       .OrderBy(x=>NativeMail.Number(x,"testAt")).LastOrDefault();
     if(test!=null){
       bool release=NativeMail.Text(test,"raw").StartsWith("Pact1-unlock|",StringComparison.Ordinal);
       bool queued=mail.Outbox.Any(pkt=>NativeMail.Text(pkt,"id")==NativeMail.Text(test,"reply"));
       Step("Tick",queued?"测试回复待发送":release?"已同意测试解锁":"测试密钥已保管",
         queued?"连接恢复后自动送达。":release?"已发回签名许可。测试不会锁定应用。":"已发回保管回执。请朋友点击「申请测试解锁」。");
     }else Step("Users","等待朋友发来申请","收到后可以在这里同意或拒绝。","管理设备","Users",OpenCompanion,false);
   }
   Hint(review?"请核对朋友、应用和委托编号。私钥和恢复包保存在本机。":
     "换电脑前请从「更多」备份密钥和恢复包。离线密钥也可以直接拖到这里。");
 }
 void IncomingRow(NativeMail mail,Map row,FriendUnlock.View[] all){
   string raw=NativeMail.Text(row,"raw"),link=NativeMail.Text(row,"link"),id=NativeMail.Text(row,"id");
   var p=NativeMail.Parse(raw);
   var contact=mail.me.contacts[link];
   bool release=p.pub!=null,gameInvite=!release&&p.label==League.Title;
   var k=all.SingleOrDefault(x=>x.link==link&&x.raw==raw);
   string title=contact.alias+" · "+RequestLabel(p.label);
   string info="委托 "+ShortId(p)+" · "+(release?"申请解锁":p.label==League.Title?"邀请保管并签发游戏防护":"邀请你保管密钥");
   bool needKey=release&&(k==null||!k.hasKey);
   bool needRecovery=release&&k!=null&&(k.needsRecovery||k.label==League.Title&&k.phase=="waiting"&&!k.hasRecovery);
   if(needKey)info+="，需原密钥";
   else if(needRecovery)info+="，请先关联原恢复包";
   else if(release&&k.hasRecovery)info+="，同意后会一并发送恢复包";
   Action accept=()=>{
     if(needRecovery&&!needKey){AssociateRecovery(link,p.id);return;}
     if(needKey&&k!=null){AssociateFriend(k);return;}
     string backup=null;
     if(needKey){
       string file=Pick("打开本次委托的原密钥","pkey");
       if(file==null)return;
       string ignored;
       if(Pact.Friend(file,out ignored).Request(true)!=raw)throw new InvalidDataException("密钥与委托不符。");
       backup=File.ReadAllText(file);
     }
     if(release&&p.label!="PactLock 配对测试"&&!Ask("同意「"+contact.alias+"」解锁 "+p.label+"？\r\n\r\n委托 "+ShortId(p)+
       (k!=null&&k.hasRecovery?" · 将一并发送配套恢复包。":"。")+"发出许可后无法撤回。"))return;
     if(gameInvite&&!Ask("同意为「"+contact.alias+"」保管并签发英雄联盟防护？\r\n\r\n委托 "+ShortId(p)+
       " · 只授权这一次。收到匹配的请求后，将在这台电脑创建专用的不可导出证书，签发内置的 5 条游戏规则。规则会影响对方电脑的所有账户，对方需在本机确认部署。"+
       "\r\n\r\n密钥和恢复包会加密保存在此 Windows 账户。只有你同意解锁后才会发回恢复包。请从「更多」做好备份。"+
       "\r\n\r\n两分钟内未收到请求、重开应用或重新申请时，会再次请你确认签名。"))return;
     NativeMail.Edit(s=>s.Respond(id,true,backup));
     if(gameInvite)ApprovedGame(p,contact);
     FriendUnlock.Wake();
   };
   var button=Step(release?"Unlock":"Key",title,info,needKey?"关联原密钥":needRecovery?"关联恢复包":release?(p.label=="PactLock 配对测试"?"同意测试解锁":"同意解锁"):gameInvite?"保管并签发":"同意保管",release?"Unlock":"Key",accept);
   MarkRequest(id);
   Alternate(button,"拒绝",()=>{
     NativeMail.Edit(s=>s.Respond(id,false));
     FriendUnlock.Wake();
   });
 }
}
