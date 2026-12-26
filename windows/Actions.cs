using System;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Threading.Tasks;
using System.Windows;
using Forms=System.Windows.Forms;

sealed partial class App {
 string Pick(string desc,string ext,bool save=false,string name=""){
   using(Forms.FileDialog d=save?(Forms.FileDialog)new Forms.SaveFileDialog{OverwritePrompt=true}:new Forms.OpenFileDialog()){
     d.Title=desc;d.Filter=desc+"|*."+ext;d.DefaultExt=ext.Split(';')[0];d.FileName=name;d.RestoreDirectory=true;d.AddExtension=true;
     if(d.ShowDialog(this)!=Forms.DialogResult.OK)return null;
     if(save&&File.Exists(d.FileName))throw new Exception("请使用新文件名，避免覆盖已有密钥或签名。");
     return d.FileName;
   }
 }
 void RefreshRecords(){
   var p=records.SelectedItem as Pact;
   Reload(p==null?null:p.id);
   if(League.Current()==null)SetGameRoot(League.Find());
 }
 void Reload(string id,bool selectNewest=false){
   loading=true;
   try{
     records.Items.Clear();
     unreadable=false;
     if(Directory.Exists(Pact.Store)){
       foreach(string path in Directory.GetFiles(Pact.Store,"*.pact").OrderByDescending(File.GetCreationTimeUtc)){
         try{
           var p=Pact.Load(path);
           records.Items.Add(p);if(id==p.id)records.SelectedItem=p;
         }catch{unreadable=true;}
       }
     }
     if(selectNewest&&records.HasItems)records.SelectedIndex=0;
     if(records.SelectedItem!=null)programPath=programId=null;
   }finally{loading=false;}
 }
 void StartDelegation(Pact draft,bool game,bool online,Pact previous=null){
   string path=null;
   if(!online){
     path=Pick("将锁定密钥保存给朋友","pkey",true,(game?"League-":"Pact-")+ShortId(draft)+".pkey");
     if(path==null)return;
   }
   var next=Delegation.Begin(draft,game,path,previous);
   if(game)gamePlan=null;
   if(pairing!=null)StopPair();
   if(!game){
     programPath=programId=null;
     Reload(next.id);
   }
   if(online)Pair(next,game,false);
 }
 void Regenerate(Pact previous,bool game,bool online){
   if(!Ask("为「"+previous.label+"」重新生成密钥？\r\n\r\n程序尚未锁定。原委托 "+ShortId(previous)+
     " 的密钥和回执将不能用于新委托。已保存的文件和朋友设备绑定会保留。\r\n\r\n请让朋友只处理新编号。"))return;
   if(game){
     var next=League.Inspect(previous.path.Split('\n')[0]);
     gameRoot=next.root;
     StartDelegation(previous.label==League.StandardTitle?next.StandardDraft():next.Draft(),true,online,previous);
   }else{
     using(var t=new Target(previous.path,false)){
       if(t.Locked())throw new Exception("程序已受限，不能重新生成密钥。");
       StartDelegation(Pact.Draft(t.id,Path.GetFileName(t.path),t.path,Pact.Store),false,online,previous);
     }
   }
 }
 // Import only. Even choosing an offline file must leave the final
 // Windows operation behind the same explicit confirmation button.
 void ImportGameRelease(Pact expected,bool offlineArchive=false){
   var g=League.Current();
   if(g==null||g.record.id!=expected.id)throw new Exception("委托已变化，请按 F5 刷新后再试。");
   var flow=new SignedProtection(g);
   string token=g.record.ValidToken(g.Permit,true)?g.Permit:g.record.Received(true);
   if(token==null&&flow.Started){
     string selected=Pick("打开朋友的解锁许可或配套恢复包","release;*.plrestore");
     if(selected==null)return;
     bool restore=Path.GetExtension(selected).Equals(".plrestore",StringComparison.OrdinalIgnoreCase);
     token=restore?UnlockFiles.Companion(selected):selected;
     string archive=restore?selected:UnlockFiles.Companion(selected);
     if(restore&&!File.Exists(token))token=Pick("选择与此恢复包配套的解锁许可","release");
     if(token==null)return;
     if(File.Exists(archive))UnlockFiles.Import(g,flow,token,archive);
   }
   if(token==null)token=Pick("朋友的解锁许可","release");
   if(token==null)return;
   g.Prepare(true,token);
   if(flow.Started&&(!flow.WaitingForRecovery||offlineArchive))ImportPolicy(flow,true);
   FriendUnlock.Wake();
 }
 void GameApply(Pact expected,bool release,bool verifyOnly=false){
   var g=League.Current();
   if(g==null||g.record.id!=expected.id)throw new Exception("委托已变化，请按 F5 刷新后再试。");
   if(g.Standard){ApplyStandardGame(g,release);return;}
   var flow=new SignedProtection(g);
   bool upgrade=File.Exists(g.Marker);
   if(release){
     string token=g.record.ValidToken(g.Permit,true)?g.Permit:g.record.Received(true);
     if(token==null)throw new InvalidDataException("解锁许可已变化，请重新核对。");
     g.Prepare(true,token);
   }else{
     if(!flow.Started&&!File.Exists(flow.RequestFile)){
       if(g.record.export==""&&g.record.Received(false)!=null)SendPolicyRequest(g);
       else ExportPolicyRequest(g);
       return;
     }
     flow.Authorize(false);
     if(!ImportPolicy(flow,false))return;
   }
   string pair=release&&!flow.Started?null:flow.ReadBundle(release?flow.RecoveryFile:flow.GuardFile,release).Pair;
   Elevate((release?"/league-release ":verifyOnly?"/league-verify ":"/league-lock ")+g.record.id,
     release?"正在核实解锁授权与策略状态…":"正在核对外部签名、系统策略和原件锁…",async code=>{
       if(code==SignedProtection.ExportPolicy){
         string path=Pick(release?"将签名恢复策略另存到新目录":"保存给管理员部署的签名防护策略","cip",true,flow.PolicyFileName);
         if(path==null)return;
         string digest=flow.ExportManaged(path,release,pair);
         MessageBox.Show(window,(release?
           "请让管理员更新并激活这份签名恢复策略，再点「继续解锁」。若暂未生效，正常重启后再试。":
           "防护尚未生效。请让管理员部署此签名策略，使用 Windows「重启」，然后点击「核验或导出」。")+
           "\r\n\r\n保留文件名，请管理员核对文件 SHA-256\r\n"+ShowPin(digest)+"\r\n\r\n"+path,
           "PactLock · 等待管理员部署");
         return;
       }
       if(code==SignedProtection.RetirePolicy){
         MessageBox.Show(window,"签名恢复策略已通过重启核验。请让管理员通过原部署渠道撤回本次恢复策略，下次正常重启后再完成清理。\r\n\r\n仅限 PactLock League Recovery 2\r\n"+flow.PolicyFileName,
           "PactLock · 等待管理员撤回恢复策略");
         return;
       }
       if(code==SignedProtection.NotInstalled){
         Warn("重启后已确认 Windows 没有安装本次签名策略。可以重新提交。原件尚未受限的委托也可重新生成密钥。");
         return;
       }
       if(!release&&code==SignedProtection.LockedNow){
         if(!flow.Locked)throw new InvalidDataException("本次锁定记录不完整，请核对签名防护。");
         g.CheckOriginals();
         failedId=null;gameRoot=g.root;
         FriendUnlock.Wake();
         ScheduleObservation(g);
         OfferStar(g.record,!upgrade);
         return;
       }
       if(release&&code==SignedProtection.UnlockedNow){
         if(!flow.Managed)await Task.Run(()=>flow.FinishAccess());
         else if(!await Task.Run(()=>flow.ManagedAccess()))throw new InvalidDataException("未能确认当前账户可启动游戏，请重新核对。");
         StartupCheck.Cancel(g.record.id);
         failedId=null;gameRoot=g.root;
         FriendUnlock.Wake();
         if(!window.IsVisible)Balloon("英雄联盟已解锁，现在可以启动游戏。",0);
         return;
       }
       if(code==SignedProtection.Restart){
         if(release&&!flow.Managed){
           // The recovery card explains any outstanding legacy policy or
           // changed file. Never present a blanket restart dialog here.
           return;
         }
         MessageBox.Show(window,flow.Managed?
           "请使用 Windows 开始菜单的「重启」。回到 PactLock，点击「"+(release?"继续解锁":"核验或导出")+"」。当前尚未完成。":
           "尚未检测到完整重启，下次登录时会自动复查。",
           "PactLock · 需要完整重启");
         return;
       }
       if(code!=0)return;
       g.Finish(release);
       StartupCheck.Cancel(g.record.id);
       FriendUnlock.Wake();
       if(release&&flow.Started)Balloon("本次英雄联盟恢复策略已撤回，委托已结束。",0);
       failedId=null;
       gameRoot=g.root;
       OfferStar(g.record,!release&&!upgrade);
     });
 }
 void CheckCopies(League g){
   Elevate("/inspect-wdac "+g.record.id,"正在复查签名策略与原件…",code=>{
     failedId=code!=0?g.record.id:null;
     return Task.FromResult(0);
   });
 }
 void CheckProgram(Target t){
   League.RequireOtherProgram(t.path);
   foreach(var old in records.Items.OfType<Pact>()){
     if(old.id.EndsWith(t.id,StringComparison.Ordinal)&&!File.Exists(old.file+".done"))
       throw new Exception("这个文件已有未结束的委托，请在程序列表中选择。");
   }
   if(t.Locked())throw new Exception("文件已受限，不重复创建。");
 }
 // A selection is a preview. Do not create a delegation or contact a
 // custodian until the user starts the invitation or offline export.
 void SelectProgram(string file){
   if(file==null)return;
   using(var t=new Target(file,false)){
     CheckProgram(t);
     programPath=t.path;
     programId=t.id;
   }
   records.SelectedIndex=-1;
   Get<System.Windows.Controls.ScrollViewer>("Scroll").ScrollToTop();
 }
 void NewLock(bool online){
   string file=programPath??Pick(online?"选择要委托的程序，仅发送程序名称和委托编号":"选择要锁定的本机程序","exe");
   if(file==null)return;
   using(var t=new Target(file,false)){
     if(programId!=null&&t.id!=programId)throw new Exception("所选程序已更换，请重新选择程序。");
     CheckProgram(t);
     if(!online&&!Ask("只选择自己的非关键应用。请勿锁定系统、驱动、安全、登录或远程管理组件。\r\n\r\n"+file+
       "\r\n\r\n现在只生成密钥，收到朋友的回执后才能锁定。确定继续？"))return;
     StartDelegation(Pact.Draft(t.id,Path.GetFileName(t.path),t.path,Pact.Store),false,online);
   }
 }
 void Live(Pact p,string receipt){
   bool resume=File.Exists(p.file+".hold");
   if(!Ask("运行期模式将独占以下文件，其他用户也不能启动、复制或更新。关掉工具、注销或重启后失效，需要手动恢复。确认开始？\r\n\r\n"+p.path))return;
   Probe(true);
   holds.Add(p.id,p.Hold(receipt,resume));
   FriendUnlock.Wake();
   OfferStar(p,!resume);
 }
 void ApplyLock(Pact p){
   League.RequireOtherProgram(p.path);
   string token=p.Received(false)??Pick("朋友的保管回执","receipt");
   if(token==null)return;
   p.Verify(token,false);
   string custody=String.IsNullOrEmpty(p.export)?"已验证朋友的保管回执。":"请确认私钥已交给朋友，且已移除本机、回收站和同步盘中的私钥副本。";
   if(!Ask(custody+"将禁止所有用户执行以下文件。\r\n\r\n"+p.path+"\r\n\r\n"+CopyGuard.Terms))return;
   try{Probe();}catch(Exception e){
     throw new Exception("权限自检失败，程序尚未锁定。请检查文件权限后重试。\r\n"+e.Message);
   }
   CopyProfile.Collect(p,null).Save();
   p.Apply(token,false,p.path);
   CopyGuard.Start(p);
   FriendUnlock.Wake();
   OfferStar(p,true);
 }
 void ImportRelease(Pact p){
   string file=Pick("朋友的解锁许可","release");
   if(file==null)return;
   using(Pact.Changes()){
     p.RequireCurrent();
     p.Verify(file,true);
     if(p.Received(true)==null)p.Receive(File.ReadAllText(file),true);
   }
   FriendUnlock.Wake();
 }
 void UnlockApproved(Pact p){
   string token=p.Received(true);
   if(token==null)throw new InvalidDataException("解锁许可已变化，请重新核对。");
   string file=p.path;
   if(!File.Exists(p.file+".hold")){
     bool original=false;
     if(File.Exists(file))try{
       using(var t=new Target(file,false))original=p.id.EndsWith(t.id,StringComparison.Ordinal);
     }catch(Exception){/* The old path may be occupied by another file. */}
     if(!original){
       var choice=System.Windows.MessageBox.Show(window,"最初的程序已移动、卸载或重装。\r\n\r\n是　选择已移动的原件并恢复其执行权限。\r\n否　原件已卸载，只结束本次防护，不改动新文件。\r\n取消　保留本次锁定。","PactLock · 确认原件状态",
         System.Windows.MessageBoxButton.YesNoCancel,System.Windows.MessageBoxImage.Question,System.Windows.MessageBoxResult.Cancel);
       if(choice==System.Windows.MessageBoxResult.Cancel)return;
       if(choice==System.Windows.MessageBoxResult.No){
         p.CompleteUninstalled(token);
         CopyGuard.Finish(p);
         FriendUnlock.Wake();
         return;
       }
       file=Pick("重新选择已移动的原程序","exe");
       if(file==null||!Ask("确认解除原程序在新位置的执行限制？\r\n\r\n"+file))return;
     }
   }
   p.ConfirmRelease(token,file,holds);
   CopyGuard.Finish(p);
   FriendUnlock.Wake();
 }
 void Drop(Pact p,bool game){
   string note=String.IsNullOrEmpty(p.export)?"保留朋友配对。已送达的邀请无法收回，后续回执会被忽略。":"已导出的密钥文件会保留，旧回执将失效。";
   if(!Ask("取消锁定「"+p.label+"」？\r\n\r\n"+note+"可以随时重新发起锁定。"))return;
   CancelDraft(p,game);
 }
 void CancelDraft(Pact p,bool game){
   // Recheck the current record and permissions after the confirmation.
   // A reply arriving in the meantime must never reactivate this request.
   Delegation.Cancel(p,game);
   if(pairing!=null&&pairing.id==p.id)StopPair();
   if(game)gameRoot=p.path.Split('\n')[0];
   else{programPath=programId=null;Reload(null);}
   if(String.IsNullOrEmpty(p.export)&&DeviceVault.Exists){
     NativeMail.Edit(s=>s.WithdrawDraft(p));
     FriendUnlock.Wake();
   }
 }
 static void Probe(bool exclusive=false){
  string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"PL"+Guid.NewGuid().ToString("N").Substring(0,10))).FullName;
  string f=Path.Combine(dir,"TestApp.exe");File.Copy(Forms.Application.ExecutablePath,f);
  try{
    Func<bool> run=delegate{
     try{using(var proc=Process.Start(new ProcessStartInfo(f,"/probe"){UseShellExecute=false})){
       if(!proc.WaitForExit(6000)||proc.ExitCode!=42)throw new Exception("无法验证测试副本。");return true;}}
     catch(Win32Exception e){if(e.NativeErrorCode==(exclusive?32:5))return false;throw;}
    };
    if(!run())throw new Exception("系统已拒绝运行测试副本。");
    if(exclusive){
     using(var h=new Target(f,false,true)){if(run())throw new Exception("独占测试未拦截启动。");}
     if(!run())throw new Exception("独占测试未正常释放。");return;
    }
    string before=File.GetAccessControl(f).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
    using(var t=new Target(f,true)){if(t.Locked())throw new Exception("测试文件已有权限限制。");t.Change(true);}
    if(run())throw new Exception("测试副本仍能运行，未启用限制。");
    using(var t=new Target(f,true))t.Change(false);
        string after=File.GetAccessControl(f).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
    if(!run()||(before!=after&&after!="D:AI"+before.Substring(2)))throw new Exception("解除测试失败，请勿启用。");
  }finally{try{File.Delete(f);Directory.Delete(dir);}catch{}}
 }

 void RefreshFriends(){
   if(quitting)return;
   if(busy){refreshAfterWork=true;return;}
   try{
     if(pairing!=null)ReadReply(NativeMail.View());
     if(ContinueApprovedGame())return;
   }
   catch(Exception error){Trace.TraceWarning("PactLock inbox: {0}",error.GetType().Name);}
   if(roles.SelectedIndex!=1||friend!=null)RefreshRequests();
   if(busy)return;
   var editing=pairInput!=null&&pairInput.IsKeyboardFocusWithin?pairInput:null;
   Render();
   // Keep typing through background sync and connectivity updates.
   if(editing!=null&&pairInput!=null&&Equals(editing.Tag,pairInput.Tag)){
     pairInput.Focus();
     pairInput.Select(Math.Min(editing.SelectionStart,pairInput.Text.Length),editing.SelectionLength);
   }
 }
 void BackupFriend(string link,string id){
   string path=Pick("备份保管密钥","pkey",true,"Pact-"+id.Substring(0,8)+".pkey");
   if(path!=null)FriendUnlock.Backup(link,id,path);
 }
 void AssociateFriend(FriendUnlock.View item){
   string path=Pick("关联原密钥","pkey");
   if(path==null)return;
   string ignored;
   var p=Pact.Friend(path,out ignored);
   if(p.Request(true)!=item.raw)throw new Exception("请选择此次委托的原密钥。");
   FriendUnlock.Save(item.link,File.ReadAllText(path));
 }
 void AssociateRecovery(string link,string id){
   string path=Pick("关联本次委托的签名恢复包","plrestore");
   if(path!=null)FriendUnlock.RememberRecovery(link,id,SignedLeague.ReadText(path));
 }
 // A message may only stage a verified permit. In particular, never invoke
 // UnlockApproved, GameApply, a UAC prompt or a live-handle release here.
 void ReceiveFriendPermit(FriendUnlock.Permit item){
   if(quitting)return;
   // Persist even during a long-running UI operation. RefreshFriends defers
   // rendering until the operation ends, without needing another sync.
   try{
     if(FriendUnlock.Take(item)==null)return;
     if(pairing!=null&&requestingRelease&&pairing.id==item.pact.id)StopPair();
   }catch(Exception error){
     Trace.TraceWarning("PactLock release: {0}",error.GetType().Name);
     Balloon("未能完整保存解锁授权。请打开 PactLock 查看，当前限制未改变。");
   }
   RefreshFriends();
 }
 void OpenKey(string file){
   if(file==null)file=Pick("打开朋友的锁定密钥","pkey");
   if(file==null)return;
   string ignored;
   friend=Pact.Friend(file,out ignored);
   friendFile=file;
 }
 string FriendSecret(){
   string secret;var p=Pact.Friend(friendFile,out secret);
   if(friend==null||p.id!=friend.id||p.pub!=friend.pub||p.label!=friend.label)
     throw new Exception("密钥文件已变化，请重新打开。");
   return secret;
 }
 void FriendAction(bool release,bool legacy=false){
   if(release&&friend.label==League.Title&&!legacy){
     DeliverLeagueFiles(false);
     return;
   }
   string secret=FriendSecret();
   if(!Ask(friend+"\r\n\r\n"+(legacy?"仅适用于从未签发 WDAC 策略的旧版原件锁。此许可无法单独解除签名策略。\r\n":"")+
     (release?"同意永久结束本次委托？发出的许可无法撤回。":"确认已独立保存私钥并做好备份？保管回执只允许对方开始锁定。")))return;
   string ext=release?"release":"receipt";
   string path=Pick(release?"保存解锁许可":"保存保管回执",ext,true,ShortId(friend)+"."+ext);
   if(path==null)return;
   Pact.Save(path,friend.Sign(secret,release));
   friend.Verify(path,release);
   MessageBox.Show(window,"签名已验证。只把 ."+ext+" 文件发给对方。请妥善保管 .pkey。","PactLock");
 }
 void SendSignedRelease(FriendUnlock.View item,string archive=null){
   if(!Ask("同意「"+item.alias+"」永久解除英雄联盟限制？\r\n\r\n委托 "+item.id.Substring(0,8)+
     " · 解锁许可和配套恢复包会一起加密发送。请确认朋友已提交本次签名策略。许可发出后无法撤回。"))return;
   FriendUnlock.GiveSigned(item,archive);
   Balloon("解锁许可和配套恢复包已加入发送队列，联网后自动送达。",1);
 }
 void ExportSignedFiles(string id,Func<string,string> save){
   if(!Ask("同意永久结束英雄联盟委托 "+id.Substring(0,8)+"？\r\n\r\n将同时导出解锁许可和配套恢复包。请只交给原委托人，授权无法撤回。"))return;
   string dest=Pick("导出恢复包和同名解锁许可","plrestore",true,id.Substring(0,8)+".plrestore");
   if(dest==null)return;
   string token=save(dest);
   MessageBox.Show(window,"两份文件均已验签。请一起交给朋友，保留自己的 .pkey。\r\n\r\n"+
     Path.GetFileName(dest)+"\r\n"+Path.GetFileName(token)+"\r\n\r\n对方放在同一文件夹后，选择其中一份即可。已有许可时只需导入恢复包。",
     "PactLock · 已导出解锁文件");
 }
 FriendUnlock.View PairedKeyHolder(){
   try{return FriendUnlock.OriginalKeeper(friend);}
   catch(Exception ex){
     Trace.TraceWarning("PactLock signed handoff: {0}",ex.GetType().Name);
     return null; // A missing or unreadable profile must still allow offline delivery.
   }
 }
 void DeliverLeagueFiles(bool offline){
   FriendSecret(); // Recheck the actual .pkey before resolving the peer.
   var item=offline?null:PairedKeyHolder();
   if(item!=null&&item.hasRecovery){SendSignedRelease(item);return;}
   string text=null;
   try{text=FriendUnlock.SavedArchive(friend);}
   catch(Exception ex){Trace.TraceWarning("PactLock local recovery: {0}",ex.GetType().Name);}
   if(text==null)text=UnlockFiles.BesideKey(friend,friendFile);
   if(text==null){
     string name="Keep-"+ShortId(friend)+".plrestore";
     if(!Ask("还没找到这份委托的恢复包。请在原签发账户中选择当时另存的 "+name+"。\r\n\r\n"+
       "单独的 .release 无法恢复签名策略。请保留原密钥和证书，无需重新签发。现在选择原恢复包？"))return;
     string file=Pick("选择签发时保存的恢复包（通常叫 "+name+"）","plrestore");
     if(file==null)return;
     text=SignedLeague.ReadText(file);
     RecoveryParts.Verify(friend,text,null);
   }
   if(item!=null)SendSignedRelease(item,text);
   else ExportSignedFiles(friend.id,path=>UnlockFiles.Save(friend,FriendSecret(),text,path));
 }
 void Reveal(){
   string secret=FriendSecret();
   if(!Ask("即将显示完整私钥。请避免旁人观看、截图或复制到同步剪贴板。确定继续？"))return;
   using(var d=new Forms.Form{Text="私钥 · "+friend,StartPosition=Forms.FormStartPosition.CenterParent,ClientSize=new System.Drawing.Size(540,145)}){
     d.Controls.Add(new Forms.TextBox{Dock=Forms.DockStyle.Fill,Text=secret,ReadOnly=true,Multiline=true,Font=new System.Drawing.Font("Consolas",14),ShortcutsEnabled=false});
     d.ShowDialog(this);
   }
 }
}
