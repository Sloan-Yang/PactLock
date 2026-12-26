using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;

// Decide before creating the first request. A failure during signing,
// deployment or recovery must never change the scope of an existing lock.
internal sealed class LeaguePlan {
 internal readonly bool Managed;
 internal readonly string Reason;
 internal readonly CopyPolicy.BootState? BootIssue;
 internal bool Standard {get{return Reason!=null;}}
 private LeaguePlan(bool managed){Managed=managed;}
 private LeaguePlan(string reason,CopyPolicy.BootState? boot=null){
   if(String.IsNullOrWhiteSpace(reason))throw new ArgumentException("缺少普通锁定原因。");
   Reason=reason;BootIssue=boot;
 }
 internal static readonly LeaguePlan Ordinary=new LeaguePlan("本次选择了普通防护。");
 internal static LeaguePlan Decide(CopyPolicy.BootState boot,Func<bool> deployment){
   string issue=CopyPolicy.BootIssue(boot);
   if(issue!=null)return new LeaguePlan(issue,boot);
   return Deployment(deployment);
 }
 static LeaguePlan Deployment(Func<bool> deployment){
   try{return new LeaguePlan(deployment());}
   catch(InvalidOperationException e){return new LeaguePlan(e.Message);}
   catch(TimeoutException){return new LeaguePlan("Windows 防护检查超时。");}
   catch(System.Diagnostics.Eventing.Reader.EventLogException){return new LeaguePlan("无法核对 Windows 启动日志。");}
   catch(InvalidDataException){return new LeaguePlan("无法核对 Windows 策略日志。");}
   catch(UnauthorizedAccessException){return new LeaguePlan("没有权限核对签名防护条件。");}
   catch(System.Security.SecurityException){return new LeaguePlan("没有权限核对签名防护条件。");}
   catch(System.ComponentModel.Win32Exception){return new LeaguePlan("无法核对 Windows 防护组件。");}
   catch(IOException){return new LeaguePlan("无法读取 Windows 防护组件。");}
 }
 internal static LeaguePlan Check(){
   var host=new CopyPolicy();
   var boot=CopyPolicy.ReadBoot();
   // Do not suggest a firmware change if this Windows build cannot deploy WDAC.
   if(boot==CopyPolicy.BootState.Disabled){
     var platform=Deployment(()=>host.Managed);
     if(platform.Standard)return platform;
   }
   return Decide(boot,()=>{
     host.RequirePlatform();host.LastStartup();
     return host.Managed;
   });
 }
 internal bool StillAvailable(LeaguePlan current){
   return Standard||(!current.Standard&&Managed==current.Managed);
 }
 internal Pact Draft(League installation){
   return Standard?installation.StandardDraft():installation.Draft();
 }
}

sealed partial class App {
 // Only an explicit answer is remembered. Never persist it across delegations.
 LeaguePlan gamePlan;
 string releasedStandard;
 const string OrdinaryScope="普通防护 · 锁定 6 个原件，后台拦截副本和重装。";
 void SetGameRoot(string root){
   if(gameRoot!=null&&!String.Equals(gameRoot,root,StringComparison.OrdinalIgnoreCase))gamePlan=null;
   gameRoot=root;
 }
 void GameSetup(bool again){
   bool chosen=!String.IsNullOrEmpty(gameRoot);
   Header("英雄联盟",again?"已解锁":"尚未锁定",chosen?gameRoot:"点击选择游戏安装目录","Folder",again);
   var button=Get<Button>("GameDirectory");
   button.Visibility=Visibility.Visible;
   button.ToolTip=chosen?gameRoot+"\n点击更改游戏安装目录":"选择包含 Game 和 LeagueClient 的安装目录";
   Get<TextBlock>("ChangeDirectory").Visibility=Show(chosen);
   var detail=Get<Button>("ProtectionDetail");
   detail.Visibility=Visibility.Visible;
   bool advanced=gamePlan!=null&&!gamePlan.Standard;
   detail.Content=advanced?"更改防护方式":"启用高级防护";
   detail.ToolTip="查看本机支持的防护方式。选择后仍需朋友保管和本机确认。";
   if(advanced)Hint(gamePlan.Managed?"已选高级防护 · 需朋友签发、管理员部署和重启核验。":
     "已选高级防护 · 锁定后对所有账户生效，可能影响其他区服。");
   else if(gamePlan!=null)Hint(OrdinaryScope);
   else if(again&&releasedStandard==null)Hint("下次正常重启后，再次锁定时会清理旧策略。");
   else Hint("普通防护在后台拦截副本和重装。高级防护由 Windows 在启动前拦截。");
   if(!chosen){
     Step("1","选择游戏目录","请选择包含 Game 和 LeagueClient 的国服安装目录。","选择目录","Folder",BrowseGame,compact:true);
     Step("2","邀请朋友保管","选好目录后，再与朋友配对或发送邀请。",compact:true);
     return;
   }
   if(again)Step("Tick","游戏限制已解除","本次委托已结束。现在可以启动游戏，无需重启。",compact:true);
   StartSteps(NewGame,true,advanced&&gamePlan.Managed,again,gamePlan!=null&&gamePlan.Standard);
 }
 void RequireNewGame(){
   if(pairing!=null||settingUp||League.Current()!=null)
     throw new InvalidOperationException("已有委托，请先取消尚未锁定的委托，或在解锁后更改目录。");
 }
 void BrowseGame(){
   RequireNewGame();
   using(var d=new Forms.FolderBrowserDialog{Description="选择包含 Game 和 LeagueClient 的英雄联盟安装目录",ShowNewFolderButton=false}){
     if(gameRoot!=null&&Directory.Exists(gameRoot))d.SelectedPath=gameRoot;
     if(d.ShowDialog(this)==Forms.DialogResult.OK){
       SelectGameDirectory(d.SelectedPath);
       if(gamePlan==null){Render();ChooseProtection();}
     }
   }
 }
 void SelectGameDirectory(string path){
   if(String.IsNullOrEmpty(path))return;
   RequireNewGame();
   var dir=new DirectoryInfo(path);
   if(dir.Parent!=null&&(dir.Name.Equals("Game",StringComparison.OrdinalIgnoreCase)||
       dir.Name.Equals("LeagueClient",StringComparison.OrdinalIgnoreCase))&&League.HasParts(dir.Parent.FullName))
     path=dir.Parent.FullName;
   var selected=League.Inspect(path);
   using(Pact.Changes()){
     RequireNewGame();
     League.Remember(selected.root);
     SetGameRoot(selected.root);
     releasedStandard=null;
   }
 }
 enum GameAction { Choose,Pair,Invite,Export }
 void ChooseProtection(){PrepareGame(GameAction.Choose);}
 void NewGame(bool online){PrepareGame(online?GameAction.Invite:GameAction.Export);}
 async void PrepareGame(GameAction action){
   if(busy)return;
   string root=gameRoot,target=selectedPeer;
   Working("正在检查本机支持的防护方式…");
   try{
     RequireNewGame();
     bool choose=action==GameAction.Choose;
     if(!choose&&root==null)throw new InvalidOperationException("请先选择游戏安装目录。");
     if(choose||gamePlan==null||!gamePlan.Standard){
       var available=await Task.Run(()=>LeaguePlan.Check());
       RequireNewGame();
       if(gamePlan!=null&&!gamePlan.StillAvailable(available))gamePlan=null;
       if(choose||gamePlan==null){
         var answer=await AskProtection(available);
         if(answer==null)return;
         gamePlan=answer;
       }
     }
     if(choose)return;
     RequireNewGame();
     if(action==GameAction.Pair){StartPairing();return;}
     Working("正在核对游戏目录…");
     var install=await Task.Run(()=>League.Inspect(root));
     RequireNewGame();
     if(root!=gameRoot)throw new InvalidOperationException("游戏目录已变化，请重新核对。");
     selectedPeer=target;
     StartDelegation(gamePlan.Draft(install),true,action==GameAction.Invite);
   }catch(Exception e){Warn(e.Message);}
   finally{selectedPeer=null;Working(null);Render();}
 }
 void StandardView(League game){
   game.RequireStandard();
   var p=game.record;
   int lost,n;
   try{n=game.Count(out lost);}
   catch(Exception e){
     Header("英雄联盟","状态待核对",game.root,"Folder");
     Step("WarnIcon","暂时无法检查游戏原件",e.Message,"重新检查","Retry",RefreshRecords);
     if(File.Exists(game.Marker)||File.Exists(game.Pending))GameReleaseStep(game,new SignedProtection(game));
     Hint("请关闭游戏和更新程序后重试。请保留原委托。",true);
     return;
   }
   bool active=File.Exists(game.Marker),pending=File.Exists(game.Pending);
   bool receipt=p.ValidToken(game.Pending,false)||p.Received(false)!=null;
   bool permit=p.ValidToken(game.Permit,true)||p.Received(true)!=null;
   bool committed=active||n>0||pending&&lost>0||permit||File.Exists(game.Permit);
   bool intact=active&&n==League.Parts.Length&&p.ValidToken(game.Marker,false);
   bool protectedCopies=active&&CopyGuard.Watching(p);
   Header("英雄联盟",permit?"待确认解锁":intact?(protectedCopies?"已锁定":"仅原件已锁"):protectedCopies?"副本防护中":committed?"锁定待核对":
     receipt?"已收到回执":"等待朋友回执",game.root,"Folder",intact&&protectedCopies&&!permit);
   if(!committed){
     ShowCancel(p,true);
     if(receipt)Step("Tick","朋友已同意保管","确认后将锁定游戏并开启后台副本防护。","确认锁定","Lock",()=>GameApply(p,false));
     else{
       Step("Key","锁定密钥已生成",File.Exists(p.export)?"朋友保存 .pkey 后，请移走本机私钥。":"误删密钥可重新生成。",
         "重新生成密钥","Retry",()=>Regenerate(p,true,false),false);
       Step("2","收到回执后锁定","只需要朋友的保管回执，无需签发策略。","导入回执并锁定","Lock",()=>GameApply(p,false));
     }
   }else{
     bool retry=!active&&!permit&&pending&&lost==0;
     bool repair=active&&!protectedCopies;
     Step(intact&&protectedCopies?"Shield":"WarnIcon","原件已锁定 "+n+" / 6",
       intact?(protectedCopies?"后台副本防护运行中，关闭主窗口后仍生效。":"后台副本防护未运行。"):
       lost>0?"有 "+lost+" 个原件已更新或缺失。请保留这份委托。":"尚未通过完整核验，请保留委托。",
       retry?"继续锁定":repair?"检查防护":null,"Shield",retry?(Action)(()=>GameApply(p,false)):repair?(Action)(()=>RepairCopies(p,game)):null);
     if(permit)ConfirmStep(p,true);
     else ReleaseStep(p,true,()=>ImportGameRelease(p));
   }
   Hint(active?CopyHint(p,protectedCopies):OrdinaryScope,committed&&(!protectedCopies||!intact));
 }
 void ApplyStandardGame(League game,bool release){
   game.RequireStandard();
   var p=game.record;
   string token=release?(p.ValidToken(game.Permit,true)?game.Permit:p.Received(true)):
     (p.ValidToken(game.Pending,false)?game.Pending:p.Received(false)??Pick("朋友的保管回执","receipt"));
   if(token==null){
     if(release)throw new InvalidDataException("解锁许可已变化，请重新核对。");
     return;
   }
   game.Prepare(release,token);
   Action finish=()=>{
     p.Verify(release?p.file+".done":game.Marker,false);
     if(!release){game.CheckOriginals();CopyGuard.Start(p);}
     else CopyGuard.Finish(p);
     gameRoot=game.root;
     releasedStandard=release?game.root:null;
     FriendUnlock.Wake();
     if(!release)OfferStar(p,true);
   };
   if(game.NeedsFileAdmin(release)){
     if(!release)CopyProfile.Collect(p,game).Save();
     Elevate((release?"/originals-release ":"/originals-lock ")+p.id,"正在核对 6 个游戏原件的执行权限…",code=>{
       if(code==0)finish();
       return Task.FromResult(0);
     });
     return;
   }
   if(!Ask(game.StandardPrompt(release)))return;
   if(!release)CopyProfile.Collect(p,game).Save();
   game.ApplyStandard(release);
   finish();
 }
}
