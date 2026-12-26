using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.ComponentModel;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Forms=System.Windows.Forms;
using ShapePath=System.Windows.Shapes.Path;

[assembly:System.Reflection.AssemblyTitle("PactLock")]
[assembly:System.Reflection.AssemblyProduct("PactLock")]
[assembly:System.Reflection.AssemblyDescription("由朋友保管密钥的应用锁")]
[assembly:System.Reflection.AssemblyVersion("0.7.0.0")]
[assembly:System.Reflection.AssemblyFileVersion("0.7.0.23")]
[assembly:System.Reflection.AssemblyInformationalVersion("0.7.0")]

sealed partial class App : Forms.IWin32Window {
 readonly Dictionary<string,Target> holds=new Dictionary<string,Target>();
 readonly Window window;
 readonly TabControl roles,programs;
 readonly ComboBox records;
 readonly Button more,newProgram;
 readonly StackPanel rows;
 ContextMenu menu;
 Action openOffline,saveOffline;
 bool loading,busy,unreadable;
 string gameRoot,friendFile,failedId,programPath,programId;
 Pact friend;
 public IntPtr Handle {get{return new WindowInteropHelper(window).Handle;}}
 T Get<T>(string name) where T:FrameworkElement {return (T)window.FindName(name);}
 Brush ColorOf(string name){return (Brush)window.FindResource(name);}
 Geometry Icon(string name){return (Geometry)window.FindResource(name);}
 static object Load(string resource){
   using(var source=typeof(App).Assembly.GetManifestResourceStream(resource)){
     if(source==null)throw new IOException("安装包中缺少 "+resource+"。");
     return XamlReader.Load(source);
   }
 }
 static Visibility Show(bool value){return value?Visibility.Visible:Visibility.Collapsed;}
 static string ShortId(Pact pact){return pact.id.Substring(0,8);}
 internal App(bool discover=true){
   window=(Window)Load("PactWindow");
   window.Icon=(ImageSource)window.FindResource("Brand");
   window.Height=Math.Min(window.Height,SystemParameters.WorkArea.Height);
   Get<ContentControl>("Landscape").Content=Load("PactLandscape");
   var hero=Get<Grid>("Hero");
   hero.SizeChanged+=(s,e)=>hero.Clip=new RectangleGeometry(new Rect(e.NewSize),17,17);
   // Give up illustration height first on small or high-DPI displays.
   Get<ScrollViewer>("Scroll").SizeChanged+=(s,e)=>{
     hero.Height=Math.Min(174,Math.Max(134,e.NewSize.Height-372));
     Get<Grid>("Navbar").Margin=new Thickness(e.NewSize.Width<730?22:36,0,36,0);
   };
   roles=Get<TabControl>("Roles");
   programs=Get<TabControl>("Programs");
   records=Get<ComboBox>("Records");
   Get<Button>("ProtectionDetail").Click+=(s,e)=>Run(ChooseProtection);
   Get<Button>("GameDirectory").Click+=(s,e)=>Run(BrowseGame);
   newProgram=Get<Button>("NewProgram");
   newProgram.Click+=(s,e)=>Run(()=>SelectProgram(Pick("选择要锁定的本机程序","exe")));
   rows=Get<StackPanel>("Rows");
   more=Get<Button>("More");
   more.Click+=(s,e)=>menu.IsOpen=true;
   var cancel=Get<Button>("CancelLock");
   cancel.Click+=(s,e)=>{
     var handler=cancel.Tag as Action;
     if(handler!=null)Run(handler);
   };
   Get<Button>("PairBack").Click+=(s,e)=>Run(()=>{
     if(adding&&roles.SelectedIndex==0&&pairing!=null)adding=false;
     else if(settingUp)settingUp=false;
     else if(roles.SelectedIndex==1)devicesOpen=false;
     else StopPair();
     adding=false;renaming=null;peerName="";joinCode="";
   });
   var reset=Get<Button>("PairReset");
   reset.Click+=(s,e)=>{
     var p=pairing;
     if(p!=null&&!p.IsTrial&&!requestingRelease)
       Run(()=>Regenerate(p,pairGame,true));
   };
   ConfigureStarInvite();
   ConfigureRequests();
   ConfigureReleases();
   window.PreviewKeyDown+=(s,e)=>{
     if(e.Key==Key.Q&&Keyboard.Modifiers==ModifierKeys.Control){
       e.Handled=true;QuitDesktop();return;
     }
     if(StarVisible){
       if(e.Key==Key.Escape){e.Handled=true;DismissStar();}
       else if(e.Key==Key.F5||e.Key==Key.F10)e.Handled=true;
       return;
     }
     if(!busy&&e.Key==Key.F5){e.Handled=true;Run(RefreshRecords);}
     if(!busy&&e.Key==Key.F10&&menu!=null&&menu.HasItems){e.Handled=true;menu.IsOpen=true;}
     if(!busy&&Keyboard.Modifiers==ModifierKeys.Control){
       var file=e.Key==Key.O?openOffline:e.Key==Key.S?saveOffline:null;
       if(file!=null){e.Handled=true;Run(file);}
     }
   };
   SelectionChangedEventHandler change=(s,e)=>{
     if(loading)return;
     Get<ScrollViewer>("Scroll").ScrollToTop();
     Render();
   };
   roles.SelectionChanged+=change;
   programs.SelectionChanged+=change;
   records.SelectionChanged+=(s,e)=>{
     if(loading)return;
     if(records.SelectedItem!=null)programPath=programId=null;
     Render();
   };
   var drop=Get<Border>("Card");
   drop.DragOver+=(s,e)=>{
     e.Effects=FileDrop(e)==null?DragDropEffects.None:DragDropEffects.Copy;
     e.Handled=true;
   };
   drop.Drop+=(s,e)=>{
     string file=FileDrop(e);
     if(file!=null)Run(()=>OpenKey(file));
   };
   window.Closing+=(s,e)=>{
     if(busy){e.Cancel=true;return;}
     if(!quitting&&HideToTray()){e.Cancel=true;return;}
     if(holds.Count>0&&!Ask("退出会停止运行期拦截。确定退出 PactLock？"))e.Cancel=true;
   };
   window.Loaded+=(s,e)=>{
     StartTray();
     if(discover){RefreshRequests();CheckOnOpen();VerifyBootRequest();}
     if(discover&&inbox==null)inbox=new DeviceInbox(
       ()=>window.Dispatcher.BeginInvoke(new Action(Notify)),
       ()=>window.Dispatcher.BeginInvoke(new Action(RefreshFriends)),
       permit=>window.Dispatcher.BeginInvoke(new Action(()=>ReceiveFriendPermit(permit))),
       status=>window.Dispatcher.BeginInvoke(new Action(()=>PolicyNotice(status))),interactive:true);
     if(discover){ResumeRequest();ResumeSavedPermits();Render();}
   };
   window.Closed+=(s,e)=>{StopTray();if(inbox!=null)inbox.Dispose();StopPair();foreach(var h in holds.Values)h.Dispose();};
   if(discover)gameRoot=League.Find();
   Reload(null,true);
   Render();
 }
 static string FileDrop(DragEventArgs e){
   var files=e.Data.GetData(DataFormats.FileDrop) as string[];
   return files!=null&&files.Length==1&&files[0].EndsWith(".pkey",StringComparison.OrdinalIgnoreCase)?files[0]:null;
 }
 void Warn(string message){
   MessageBox.Show(window,message,"PactLock · 操作未完成",MessageBoxButton.OK,MessageBoxImage.Warning);
 }
 bool Ask(string message){
   return MessageBox.Show(window,message,"PactLock · 请核对",MessageBoxButton.YesNo,
     MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
 }
 void Run(Action work){
   if(busy||StarVisible)return;
   try{work();}
   catch(Exception ex){Warn(ex.Message);}
   finally{if(!busy)Render();}
 }
 void Working(string text){
   busy=text!=null;
   Get<DockPanel>("Main").IsEnabled=!busy&&!StarVisible;
   Get<Grid>("Busy").Visibility=Show(busy);
   Get<TextBlock>("Progress").Text=text;
   if(!busy&&refreshAfterWork){
     refreshAfterWork=false;
     window.Dispatcher.BeginInvoke(new Action(RefreshFriends));
   }
 }
 // Do not block the window while UAC, CiTool and the probe complete.
 static Task<int> RunElevated(string command){
   return Task.Run(()=>{
     try{
       var start=new ProcessStartInfo(Forms.Application.ExecutablePath,command){UseShellExecute=true,Verb="runas"};
       using(var p=Process.Start(start)){
         if(p==null)throw new Exception("管理员进程未启动。");
         p.WaitForExit();return p.ExitCode;
       }
     }catch(Win32Exception ex){if(ex.NativeErrorCode==1223)return League.Cancelled;throw;}
   });
 }
 async void Elevate(string command,string text,Func<int,Task> finish){
   Working(text);
   try{
     int code=await RunElevated(command);
     if(code!=League.Cancelled)await finish(code);
   }catch(Win32Exception ex){if(ex.NativeErrorCode!=1223)Warn(ex.Message);}
    catch(Exception ex){Warn(ex.Message);}
   finally{Working(null);Render();}
 }
 void Menu(string label,Action action,string shortcut=""){
   var item=new MenuItem{Header=label,Padding=new Thickness(9,6,18,6),InputGestureText=shortcut};
   item.Click+=(s,e)=>Run(action);
   menu.Items.Add(item);
 }
 void Header(string subject,string state,string description,string glyph,bool confirmed=false){
   ShowCancel(null,false);
   Get<Button>("GameDirectory").Visibility=Visibility.Collapsed;
   Get<TextBlock>("ChangeDirectory").Visibility=Visibility.Collapsed;
   var title=Get<TextBlock>("Subject");
   title.Text=subject;title.ToolTip=subject;
   Get<TextBlock>("State").Text=state;
   Get<TextBlock>("State").Foreground=confirmed?Brushes.PaleGreen:Brushes.White;
   Get<System.Windows.Shapes.Ellipse>("Dot").Fill=confirmed?Brushes.PaleGreen:Brushes.Wheat;
   var context=Get<TextBlock>("Context");
   context.Text=description;
   context.ToolTip=subject=="英雄联盟"&&glyph=="Folder"?description+"\n委托期间目录固定，取消委托或解锁后可更改。":description;
   Get<ShapePath>("ContextIcon").Data=Icon(glyph);
 }
 void Hint(string text,bool warn=false){
   var note=Get<TextBlock>("Hint");
   note.Text=text;
   note.Foreground=ColorOf(warn?"Warn":"Muted");
   var icon=Get<ShapePath>("HintIcon");
   icon.Data=Icon(warn?"WarnIcon":"Shield");icon.Stroke=note.Foreground;
 }
 Button Step(string symbol,string title,string description,string label=null,string icon=null,Action work=null,bool primary=true,double titleSize=16,bool compact=false){
   if(rows.Children.Count>0)rows.Children.Add(new Border{
     Height=1,Background=ColorOf("Line"),Margin=new Thickness(26,0,26,0)});
   var row=(Grid)((DataTemplate)window.FindResource("Step")).LoadContent();
   if(compact||(roles.SelectedIndex==1&&friend!=null&&friend.label==League.Title))row.MinHeight=78;
   rows.Children.Add(row);
   var disc=(Border)row.FindName("Disc");
   if(symbol=="1"||symbol=="2"){
     var number=(TextBlock)row.FindName("Number");
     number.Text=symbol;
     if(work==null){disc.Background=Brushes.WhiteSmoke;number.Foreground=ColorOf("Muted");}
   }else{
     var mark=(ShapePath)row.FindName("Symbol");
     mark.Data=Icon(symbol);
     if(symbol=="WarnIcon"){
       mark.Stroke=ColorOf("Warn");disc.Background=Brushes.OldLace;
     }
   }
   var heading=(TextBlock)row.FindName("Title");
   heading.Text=title;heading.FontSize=titleSize;
   ((TextBlock)row.FindName("Detail")).Text=description;
   var button=(Button)row.FindName("Do");
   button.Visibility=Show(label!=null);
   button.IsEnabled=work!=null;
   if(label!=null){
     button.Content=label;button.Tag=Icon(icon);
     if(!primary)button.Style=(Style)window.FindResource("Secondary");
     if(work!=null)button.Click+=(s,e)=>Run(work);
   }
   return button;
 }
 void Render(){
   if(loading)return;
   openOffline=saveOffline=null;
   UpdateReleases();
   bool local=roles.SelectedIndex==0,game=local&&programs.SelectedIndex==0;
   bool testing=trial!=null||(pairing!=null&&pairing.IsTrial);
   Get<Grid>("Local").Visibility=Show(local&&!testing);
   Get<TextBlock>("Region").Visibility=Show(game&&!testing);
   bool other=local&&!game&&!testing;
   newProgram.Visibility=Show(other);
   records.Visibility=Show(other&&records.HasItems);
   Get<TextBlock>("HistoryPrompt").Visibility=Show(other&&records.HasItems&&records.SelectedIndex<0);
   pairInput=null;
   Get<Border>("Card").AllowDrop=!local;
   rows.Children.Clear();
   menu=new ContextMenu{
     PlacementTarget=more,Placement=PlacementMode.Bottom,HorizontalOffset=local?-120:-140,VerticalOffset=5,
     MinWidth=local?164:190,FontFamily=window.FontFamily,FontSize=14,Padding=new Thickness(3,6,3,6)
   };
   if(local&&!testing)Menu("刷新状态",RefreshRecords,"F5");
   more.ContextMenu=menu;
   more.ToolTip=local?"刷新状态 · F5":"更多操作 · 管理委托";
   roles.IsEnabled=!testing;
   var view=Get<Button>("ViewRequest");
   view.IsEnabled=!testing;
   view.ToolTip=testing?"请先完成或退出当前配对测试":null;
   ToolTipService.SetShowOnDisabled(view,true);
   if(local||devicesOpen||friend!=null)reviewTarget=null;
   programs.IsEnabled=records.IsEnabled=newProgram.IsEnabled=pairing==null&&!testing;
   Get<Button>("ProtectionDetail").Visibility=Visibility.Collapsed;
   Get<TextBlock>("Hint").ToolTip=null;
   Get<Button>("PairReset").Visibility=Visibility.Collapsed;
   Get<Button>("PairBack").Visibility=Visibility.Collapsed;
   try{
     if(local&&settingUp){
       var mail=NativeMail.View();
       if(mail==null||mail.me.contacts.Count==0){
         Header("添加朋友设备",Network,"只需配对一次 · 配对不会锁定程序","Users",Network=="实时在线");
         Get<TextBlock>("Region").Visibility=Visibility.Collapsed;
         BindingView(mail);
         Get<Button>("PairBack").Visibility=Visibility.Visible;
         newProgram.IsEnabled=records.IsEnabled=false;
         more.Visibility=Visibility.Visible;
         return;
       }
       settingUp=false;
     }
     if(local&&pairing!=null){
       PairView(pairGame);
       more.Visibility=Show(menu.HasItems);
       return;
     }
     if(testing){
       TrialView();
       more.Visibility=Visibility.Collapsed;
       return;
     }
     if(game)GameView();
     else if(local)OtherView();
     else FriendView();
   }catch(Exception ex){
     openOffline=saveOffline=null;
     rows.Children.Clear();
     Header(!local?"代管朋友程序":game?"英雄联盟":"本机程序","状态待核对","暂时无法读取记录","WarnIcon");
     Step("WarnIcon","无法确认当前状态",ex.Message,"重新检查","Retry",RefreshRecords);
     Hint("请保留记录文件和朋友保存的密钥。",true);
   }
   more.Visibility=Show(menu.HasItems);
 }
 void StartPairing(){
   NativeMail.Start();
   settingUp=true;
   FriendUnlock.Wake();
 }
 void StartSteps(Action<bool> create,bool league,bool managed=false,bool again=false,bool standard=false){
   PairedContact only=null;
   int count=0;
   try{
     var state=NativeMail.View();
     if(state!=null){
       count=state.me.contacts.Count;
       if(count==1)only=state.me.contacts.Values.Single();
     }
   }catch(Exception){/* Still offer the file workflow if the device profile is unreadable. */}
   string title=only==null?"邀请朋友保管":"邀请「"+only.alias+"」保管";
   string note=count==0?"首次使用需与朋友配对，之后可直接邀请。":
     only!=null?"仅向这台设备发送本次委托 · "+only.peer.Substring(0,12):
     "从已配对设备中选择本次保管人。";
   if(again){
     title=only==null?(league?"再次锁定游戏":"锁定其他程序"):"再次邀请「"+only.alias+"」保管";
     if(count==0)note="先与朋友配对，再发起新的委托。";
   }
   var invite=Step(again?"Users":"1",title,note,count==0?"配对朋友":only==null?"选择朋友":"邀请保管","Users",()=>{
     if(count==0){
       if(league&&gamePlan==null)PrepareGame(GameAction.Pair);
       else StartPairing();
       return;
     }
     try{selectedPeer=only==null?null:only.id;create(true);}finally{selectedPeer=null;}
   },compact:again||league);
   if(!again)Step("2","确认锁定",league&&gamePlan==null?"邀请前选择防护方式，朋友同意后在这里确认锁定。":
     standard?"同时保护 6 个游戏原件，后台拦截副本和重装。":
     league?(managed?"由朋友在 Windows 签发，管理员部署后再核验。":"请用另一台 Windows 保管。朋友签发后，在这里确认锁定。"):
     "朋友同意后，回执会自动送达这里。",compact:league);
   saveOffline=()=>create(false);
   invite.ToolTip="离线委托可按 Ctrl+S 导出锁定密钥";
 }
 void ShowCancel(Pact p,bool game){
   var button=Get<Button>("CancelLock");
   button.Tag=p==null?null:(Action)(()=>Drop(p,game));
   button.Visibility=Show(p!=null);
 }
 void PendingSteps(Pact p,string details){
   bool received=p.Received(false)!=null;
   bool invalid=!received&&String.IsNullOrEmpty(p.export);
   string title=received?"已收到朋友的保管回执":invalid?"无法验证已收回执":"锁定密钥已生成";
   string note=received?"尚未锁定。确认前可以更换保管人或密钥。":
     invalid?"请朋友重新签发 .receipt，或重新生成密钥。":
     File.Exists(p.export)?"请朋友保存 .pkey 并发回 .receipt，随后移走本机私钥。":
     "已交给朋友就导入回执，误删了可重新生成。";
   if(received)Step("Tick",title,details,"确认锁定","Lock",()=>ApplyLock(p));
   else{
     Step(invalid?"WarnIcon":"Key",title,note,"重新生成密钥","Retry",()=>Regenerate(p,false,false),false);
     Step("2","收到回执后锁定",details,"导入回执并锁定","Lock",()=>ApplyLock(p));
   }
   ShowCancel(p,false);
 }
 void OnlineRelease(Pact p,bool game,Action offline){
   var request=Step("Unlock","向原保管人申请解锁",game&&p.label==League.Title?"收到许可和恢复包后，请在本机确认解锁。":"朋友同意后，仍需你在本机点「确认解锁」。",
     "申请解锁","Unlock",()=>Pair(p,game,true));
   openOffline=offline;
   request.ToolTip="已有解锁文件可按 Ctrl+O 导入，导入后仍需确认";
 }
 void ReleaseStep(Pact pact,bool league,Action release){
   if(pact.Received(true)!=null){
     ConfirmStep(pact,league);
   }else if(!String.IsNullOrEmpty(pact.export)){
     Step("Unlock","离线解锁","请让朋友用原密钥签发 .release 文件，再导入许可。","导入解锁许可","File",release);
   }else OnlineRelease(pact,league,release);
 }
 void GameView(){
   var g=League.Current();
   if(g==null){
     if(releasedStandard!=null&&releasedStandard==gameRoot){DrawReleased(gameRoot);return;}
     var pending=SignedProtection.Deferred().ToArray();
     if(pending.Length>0&&ShowReleased(pending))return;
     GameSetup(false);
     return;
   }
   gamePlan=null;
   if(g.Standard){StandardView(g);return;}
   var flow=new SignedProtection(g);
   if(flow.Managed&&flow.Restoring&&flow.HasPermit&&flow.ManagedAccess()){
     DrawManagedRelease(g,flow.AwaitingRetirement);
     return;
   }
   if(flow.HasRestoreReadback&&!flow.Managed&&flow.HasPermit&&File.Exists(flow.RecoveryFile)){
     ReadRecovery(g,flow);
     return;
   }
   int n,lost;
   try{n=g.Count(out lost);}
   catch(Exception ex){
     Header("英雄联盟","状态待核对",g.root,"Folder");
     Step("WarnIcon","暂时无法检查原件",ex.Message,"重新检查","Retry",RefreshRecords);
     if(File.Exists(g.Marker)||File.Exists(g.Pending))GameReleaseStep(g,new SignedProtection(g));
     Hint("请关闭游戏和更新程序后重试。保留原委托和朋友的密钥。",true);
     return;
   }
   GameRecordView(g,n,lost,File.Exists(g.Marker),File.Exists(g.Pending),CopyPolicy.Requested(g));
 }
 void GameReleaseStep(League g,SignedProtection flow){
   var p=g.record;
   Action release=()=>ImportGameRelease(p);
   if(!flow.Started){
     if(p.ValidToken(g.Permit,true))ConfirmStep(p,true);
     else ReleaseStep(p,true,release);
     return;
   }
   if(flow.HasPermit){
     bool saved=File.Exists(flow.RecoveryFile);
     if(flow.WaitingForRecovery){
       Step("Unlock","等待恢复包","请让原保管设备打开新版 PactLock，联网后自动回传。",
         "重新请求","Retry",()=>{
           FriendUnlock.RetryRecovery(g);
           Balloon("已重新请求恢复包。请保持两台设备联网。",0);
         },false);
       openOffline=()=>ImportGameRelease(p,true);
       return;
     }
     if(saved&&!flow.Restoring){
       ConfirmStep(p,true);
       openOffline=()=>ImportPolicy(flow,true,true);
       return;
     }
     Step("Unlock",saved?"恢复包已保存":"需要配套恢复包",saved?"请核对配套恢复包和 Windows 策略。":"请原保管人发回本次委托的 .plrestore。",
       saved?"继续解锁":"导入恢复包","Unlock",saved?(Action)(()=>GameApply(p,true)):release);
   }else if(!String.IsNullOrEmpty(p.export)){
     Step("Unlock","离线解锁","将同名的 .release 和 .plrestore 放在一起，任选一份。","导入解锁文件","Unlock",release);
   }else OnlineRelease(p,true,release);
 }
 void GameRecordView(League g,int n,int lost,bool active,bool pending,bool copies){
   RenderProtection(g,new SignedProtection(g),n,lost,active,pending,copies);
 }
 void RenderProtection(League g,SignedProtection flow,int n,int lost,bool active,bool pending,bool copies){
   var p=g.record;
   bool intact=n==League.Parts.Length&&lost==0;
   bool committed=active||n>0||copies||(pending&&lost>0)||flow.Started||File.Exists(g.Permit);
   bool requested=File.Exists(flow.RequestFile);
   bool cached=requested&&File.Exists(flow.GuardFile);
   bool receipt=active||(pending&&p.ValidToken(g.Pending,false))||p.Received(false)!=null;
   bool permit=flow.HasPermit;
   bool online=p.export==""&&p.Received(false)!=null&&!flow.Started&&!permit;
   string alias=null;
   string signing=online?FriendUnlock.PolicyStatus(p,out alias):null;
   bool verified=flow.Locked,complete=active&&verified;
   bool failed=failedId==p.id;
   bool awaitingBoot=flow.HasReadback&&intact;
   string state=flow.Restoring?"正在恢复":permit?(flow.WaitingForRecovery?"等待恢复包":"待确认解锁"):complete?
     (!intact?"原件锁待核对":failed?"签名防护待核对":"已锁定"):
     flow.Managed?"待部署核验":flow.Started?(awaitingBoot?(failed?"签名防护待核对":"核对防护中"):"锁定尚未完成"):active?"旧版锁定":committed?"锁定尚未完成":
     cached?"待确认锁定":online?PolicyTitle(signing):requested?"等待策略签名":receipt?"已收到回执":"等待朋友回执";
   Header("英雄联盟",state,g.root,"Folder",complete&&intact&&!failed&&!permit);
   if(!committed){
     if(!online)Step(receipt?"Tick":"Key",receipt?"保管回执已验证":"锁定密钥已生成",
       receipt?"签名策略提交前，仍可更换密钥或保管人。":
       File.Exists(p.export)?"朋友保存 .pkey 后请移走本机私钥，误删可重新生成。":"请向朋友索取保管回执，丢失密钥可重新生成。",
       "重新生成密钥","Retry",()=>Regenerate(p,true,false),false);
     ShowCancel(p,true);
   }
   if(flow.Restoring){
     if(flow.AwaitingRetirement)Step("Info","恢复策略已核验","请管理员撤回本次恢复策略，然后重启并继续解锁。");
     else if(flow.Managed)Step("Info","等待核验恢复策略","请管理员更新并激活恢复策略，然后点击「继续解锁」。");
     else if(!flow.HasRestoreReadback)Step("Info","恢复策略待核对","保留原委托，点「继续解锁」核对 Windows 策略状态。");
     else Step("Info","恢复记录待核对","请保留原委托，核对解锁许可和配套恢复包。");
   }else if(permit&&flow.Started){
     Step("Tick","已验证朋友的解锁许可",flow.WaitingForRecovery?"原配对设备会加密回传本次委托的恢复包。":
       File.Exists(flow.RecoveryFile)?"确认后核验恢复策略，生效后立即恢复游戏权限。":"还需要签发时保存的配套恢复包。");
   }else if(complete||permit){
     string note=failed?"未通过复查，请核对 Windows 状态。":!intact?"原件缺少执行限制或已更新，请核对安装目录。":
       flow.BootVerified?"重启后复查通过，签名防护仍然有效。":
       scheduleError==p.id?"已生效。请在下次重启后打开 PactLock，自动复查。":"签名防护已生效。下次重启登录后自动复查。";
     if(!verified)note="本次委托已收到许可，可继续解锁。";
     Step(intact&&!failed?"Shield":"WarnIcon","原件已锁定 "+n+" / 6",note,
       failed&&intact?"重新检查":null,"Retry",failed&&intact?(Action)(()=>CheckCopies(g)):null,false);
   }else if(flow.Started){
     if(flow.Managed)Step("Shield","核对签名策略和 6 个原件","请管理员部署 .cip 后重启，可重新导出。",
       "核验或导出","Retry",()=>GameApply(p,false));
     else if(awaitingBoot)Step(failed?"WarnIcon":"Shield",failed?"未通过复查":"正在核对已有防护",
       failed?"请保留原委托，核对系统策略与 6 个游戏原件。":"正在检查上个版本的锁定记录，不会重复部署。",
       failed?"重新检查":null,"Retry",failed?(Action)CheckOnOpen:null);
     else Step("Shield","继续核对已提交的策略","策略可能已生效。继续后核对签名并补齐 6 个原件的限制。",
       "继续锁定","Retry",()=>GameApply(p,false));
   }else if(online&&!cached){
     OnlinePolicyStep(g,signing,alias);
   }else if(requested){
     Step("Shield",cached?(online&&signing=="saved"?"朋友的防护包已验证":"防护包已保存"):"导入朋友的防护包",cached?"请核对证书指纹，再确认锁定。":"朋友只发回 .plguard，并保留恢复包。",
       cached?(online?"确认锁定":"继续锁定"):"导入并锁定","Lock",()=>GameApply(p,false));
   }else{
     Step(committed?"WarnIcon":"2",committed?"补齐签名防护":"申请外部策略签名",
       committed?"保留原委托。请原保管人用原 .pkey 签发策略。":
       receipt?"把 .plwdac 发给朋友，由对方独立保管签名权限。":"先导入 .receipt，再把 .plwdac 交给保管人。",
       receipt?"导出签名请求":"导入回执","File",()=>ExportPolicyRequest(g));
   }
   if(committed)GameReleaseStep(g,flow);
   if(!committed&&(requested||online)){
     saveOffline=()=>ExportPolicyRequest(g);
     if(requested&&(online||cached))openOffline=()=>ImportPolicy(flow,false,true);
   }
   string hint=lost>0?"有 "+lost+" 个文件已更新或缺失，请核对原安装目录。":
     flow.Managed&&flow.Restoring?"恢复策略生效后即可核对原件并解锁。请通过原管理渠道撤回策略。":
     flow.Restoring?"重启用于安全撤回恢复策略。请保留本次委托和恢复包。":
     flow.WaitingForRecovery?"已保留解锁许可。若暂时离线，按 Ctrl+O 导入原保管人提供的恢复包。":
     flow.Started?"签名防护影响所有账户。请保留记录，解锁需要原保管人的许可和配套恢复包。":
     "委托 "+ShortId(p)+"  ·  由另一台 Windows 保管签名私钥，策略覆盖全机的 5 类游戏副本。";
   Hint(hint,lost>0||failed||(!complete&&committed));
 }
 void OtherView(){
   var p=records.SelectedItem as Pact;
   string note="系统阻止原件执行，后台拦截相同副本和可识别的重装。请勿选择系统或安全程序。";
   if(p==null||File.Exists(p.file+".done")){
     if(p!=null)Header(p.label,"已解锁",p.path,"Computer",true);
     else if(programPath!=null)Header(Path.GetFileName(programPath),"尚未锁定",programPath,"Computer");
     else Header("其他程序","尚未锁定","点击「选择新程序」添加本机 EXE 文件","Computer");
     if(p!=null)Step("Tick","程序限制已解除","本次委托已结束，无需重启。",compact:true);
     StartSteps(NewLock,false,again:p!=null);
   }else if(File.Exists(p.file+".hold")){
     bool held=holds.ContainsKey(p.id);
     Header(p.label,held?"运行期锁定中":"运行期锁定已停止",p.path,"Computer",held);
     if(held)Step("Lock","正在阻止程序启动","请让 PactLock 保持运行。");
     else Step("WarnIcon","上次拦截已停止","恢复时会重新验证原回执。","恢复运行期锁定","Retry",()=>Live(p,null));
     ReleaseStep(p,false,()=>ImportRelease(p));
     note="退出 PactLock、注销或重启都会停止运行期锁定。";
   }else if(File.Exists(p.file+".active")){
     bool ok=false;string text="找不到原文件，解锁时可重新定位。";
     if(File.Exists(p.path))try{
       using(var t=new Target(p.path,false)){
         if(!p.id.EndsWith(t.id,StringComparison.Ordinal))text="程序已更新或替换，当前版本未验证。";
         else if(t.Locked()&&!Target.CanExecute(p.path)){ok=true;text="退出 PactLock 后限制仍然生效。";}
         else text="此文件的执行限制已失效，请核对权限。";
       }
     }catch(Exception e){text=e.Message;}
     bool pending=approvals.Any(x=>x.pact.id==p.id);
     bool protectedCopies=CopyGuard.Watching(p);
     bool healthy=ok&&protectedCopies;
     Header(p.label,pending?"待确认解锁":healthy?"已锁定":protectedCopies?"副本防护中":ok?"仅原件已锁":"锁定待核对",p.path,"Computer",healthy&&!pending);
     Step(healthy?"Shield":"WarnIcon",ok?"系统已限制原件":"原件已变化",ok?
       protectedCopies?"后台副本防护运行中，关闭主窗口后仍生效。":"请启用后台防护以拦截副本和重装。":text,
       protectedCopies?null:"检查防护","Shield",protectedCopies?null:(Action)(()=>RepairCopies(p,null)),false);
     note=CopyHint(p,protectedCopies);
     ReleaseStep(p,false,()=>ImportRelease(p));
   }else{
     Header(p.label,p.Received(false)!=null?"已收到回执":"等待朋友回执",p.path,"Computer");
     PendingSteps(p,"系统锁定原件，副本和重装由后台防护拦截。");
   }
   Hint(unreadable?"存在无法读取的委托记录，请检查备份。":note,unreadable);
 }
 void FriendView(){
   if(friend==null){
     CustodianInbox();
     return;
   }
   Header(friend.label==League.Title?"英雄联盟 · 国服":friend.label,"密钥已打开","委托 "+ShortId(friend),"Key",true);
   Step("File","确认收到密钥","保管回执只允许朋友开始锁定。","生成保管回执","File",()=>FriendAction(false));
   if(friend.label==League.Title){
     Step("Shield","独立保管策略签名权","打开朋友发来的 .plwdac，只交付 .plguard。","签发 WDAC 策略","Shield",IssueSignedPolicy,false);
     var item=PairedKeyHolder();
     if(item!=null){
       bool pending=item.phase=="queued"||item.phase=="sent"&&item.retry>DevicePackets.Now;
       Step("Unlock",pending?"已同意朋友解锁":"同意朋友解锁",pending?"许可和恢复包已排队或送出，请保持两端联网。":
         "解锁许可和配套恢复包将一起加密发给「"+item.alias+"」。",
         pending?null:"给朋友解锁","Unlock",pending?null:(Action)(()=>FriendAction(true)));
       Menu("离线导出解锁文件",()=>DeliverLeagueFiles(true));
     }else{
       Step("Unlock","同意朋友解锁","一次导出 .release 解锁许可和 .plrestore 恢复包。","导出解锁文件","Unlock",()=>FriendAction(true));
       Menu("旧版未签策略 · 仅导出许可",()=>FriendAction(true,true));
     }
   }else Step("Unlock","同意朋友解锁","许可发出后，朋友可以永久结束本次委托。","生成解锁许可","Unlock",()=>FriendAction(true),false);
   Hint(friend.label==League.Title?"签发时可在本机创建专用证书。请保留 .pkey 和恢复包，私钥留在这台电脑。":"只发回 .receipt 或 .release 文件，请保留自己的 .pkey 私钥。");
   Menu("打开其他密钥",()=>OpenKey(null));
   Menu("查看密钥",Reveal);
   Menu("关闭密钥",()=>{friend=null;friendFile=null;});
 }
 void ManagedRows(FriendUnlock.View[] items){
   foreach(var item in items){
     string title=item.alias+" · "+RequestLabel(item.label);
     string detail="委托 "+item.id.Substring(0,8)+" · ";
     string label=null,glyph="Unlock";
     Action action=null;
     bool primary=false;
     if(item.label==League.Title&&item.hasKey&&item.hasRecovery&&item.phase!="released")
       RecoveryMenu(item);
     if(item.label==League.Title&&item.hasKey&&!item.hasRecovery&&item.phase=="waiting")
       Menu("关联已有恢复包 · "+item.id.Substring(0,8),()=>AssociateRecovery(item.link,item.id));
     if(!String.IsNullOrEmpty(item.signing)&&item.hasKey&&(item.phase=="waiting"||item.phase=="locked")){
       ManagedSigning(item,title,detail);
       if(item.signing=="review")MarkRequest(SignatureId(item));
       if(item.hasRecovery&&item.signing!="saved")
         Menu("给朋友解锁 · "+item.id.Substring(0,8),()=>SendSignedRelease(item));
       else if(item.phase=="locked"&&!item.hasRecovery)Menu("给朋友解锁 · "+item.id.Substring(0,8),()=>FriendUnlock.Give(item.link,item.id));
       Menu("备份密钥 · "+item.label+" · "+item.id.Substring(0,8),()=>BackupFriend(item.link,item.id));
       continue;
     }
     switch(item.phase){
       case "locked":
         primary=true;
         if(item.hasKey&&item.needsRecovery){
           label="关联恢复包";glyph="Shield";detail+="选择签发时留存的 .plrestore";
           action=()=>AssociateRecovery(item.link,item.id);
         }else if(item.hasKey&&item.hasRecovery){
           label="给朋友解锁";detail+="一起发送许可和恢复包";
           action=()=>SendSignedRelease(item);
         }else if(item.hasKey){
           label="给朋友解锁";detail+="已锁定";
           action=()=>FriendUnlock.Give(item.link,item.id);
         }else{
           glyph="Key";label="关联原密钥";detail+="旧委托只需在本机关联一次";
           action=()=>AssociateFriend(item);
         }
         break;
       case "queued":detail+=item.hasRecovery?"许可和恢复包等待发送，联网后自动重试":"许可等待发送，联网后自动重试";break;
       case "sent":
         detail+=item.hasRecovery?"许可和恢复包已发送，等待对方确认":"许可已发送，等待对方解锁";
         if(item.retry<=DevicePackets.Now){
           if(item.hasRecovery){label="重新发送";action=()=>SendSignedRelease(item);}
           else{label="重新发送许可";action=()=>FriendUnlock.Give(item.link,item.id);}
         }
         break;
       case "released":detail+="对方已解锁";glyph="Tick";break;
       case "revoked":detail+="已解绑，可备份密钥";glyph="Key";break;
       default:
         detail+="等待朋友锁定应用";glyph="Key";
         if(item.label==League.Title&&item.hasKey&&item.hasRecovery){
           detail="委托 "+item.id.Substring(0,8)+" · 已保存配套恢复包";
           label="给朋友解锁";glyph="Unlock";action=()=>SendSignedRelease(item);
         }else if(item.label==League.Title&&item.hasKey){
           detail="委托 "+item.id.Substring(0,8)+" · 等待朋友的签名请求";glyph="Shield";
           Menu("离线签发 WDAC 策略 · "+item.id.Substring(0,8),()=>IssueSignedPolicy(item));
         }
         break;
     }
     Step(glyph,title,detail,label,glyph,action,primary);
     if(item.hasKey&&item.phase!="released")
       Menu("备份密钥 · "+item.label+" · "+item.id.Substring(0,8),()=>BackupFriend(item.link,item.id));
   }
 }
 internal bool UiTest(){
   if(roles.Items.Count!=2||programs.Items.Count!=2)return false;
   programs.SelectedIndex=1;
   roles.SelectedIndex=1;
   bool friendOnly=Get<Grid>("Local").Visibility==Visibility.Collapsed&&Get<Border>("Card").Visibility==Visibility.Visible&&rows.Children.Count>0;
   roles.SelectedIndex=0;programs.SelectedIndex=0;
   return friendOnly&&rows.Children.Count==3&&Get<Grid>("Local").Visibility==Visibility.Visible;
 }
 [STAThread] static int Main(string[] args){
   if(args.Length==2&&args[0]=="/check-after-boot")return StartupCheck.Check(args[1]);
   if(args.Length==1&&args[0]=="/probe")return 42;
   if(args.Length==1&&args[0]=="/league-cleanup")return League.Cleanup();
   bool test=args.Length==1&&args[0]=="/ui-test";
   try{
     Forms.Application.EnableVisualStyles();Forms.Application.SetCompatibleTextRenderingDefault(false);
     if(args.Length==1&&args[0]=="/secure-boot-setup")return SecureBootSetup.ConfirmAndEnable();
     if(args.Length==1&&args[0]==CopyGuard.Argument)return CopyGuard.Run();
     if(args.Length==2&&args[0]=="/enable-notice")return BlockAlerts.Configure(args[1],true);
     if(args.Length==2&&args[0]=="/disable-notice")return BlockAlerts.Configure(args[1],false);
     if(args.Length==2&&args[0]=="/blocked-league"){
       if(BlockAlerts.OnBlocked(args[1]))Process.Start(new ProcessStartInfo(Forms.Application.ExecutablePath){UseShellExecute=false});
       return 0;
     }
     if(args.Length==2&&args[0]=="/launch-league"&&!Notice.OpenLeague(args[1]))return 0;
     if(args.Length==2&&(args[0]=="/originals-lock"||args[0]=="/originals-release"))return League.AdminStandard(args[1],args[0]=="/originals-release");
     if(args.Length==2&&args[0]=="/inspect-wdac")return League.InspectGuard(args[1]);
     if(args.Length==2&&args[0]=="/league-verify")return League.Admin(args[1],false,true);
     if(args.Length==2&&(args[0]=="/league-release"||args[0]=="/league-lock"))return League.Admin(args[1],args[0]=="/league-release");
     if(test){
       Pact.Store=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
       return new App(false).UiTest()?0:1;
     }
     return RunDesktop();
   }catch(Exception ex){
     if(!test)Forms.MessageBox.Show(ex.Message,"PactLock");
     return 1;
   }
 }
}
