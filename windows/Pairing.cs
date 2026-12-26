using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Map=System.Collections.Generic.Dictionary<string,object>;

sealed partial class App {
 DeviceInbox inbox;
 TextBox pairInput;
 Pact pairing,trial;
 bool requestingRelease,pairGame,devicesOpen,adding,settingUp;
 string selectedPeer,joinCode="",peerName="",renaming,deliveryProblem;
 string Network {get{return inbox==null?"连接中":inbox.Connection;}}
 void OpenCompanion(){
   friend=null;friendFile=null;devicesOpen=true;settingUp=false;adding=false;
   roles.SelectedIndex=1;
 }
 void StopPair(){
   pairing=null;deliveryProblem=null;requestingRelease=false;adding=false;joinCode="";peerName="";
 }
 void Pair(Pact pact,bool league,bool release){
   var state=NativeMail.Start();
   pairing=pact;pairGame=league;requestingRelease=release;
   adding=false;deliveryProblem=null;
   string target=selectedPeer;
   if(release){
     var eligible=state.Eligible(pact).ToArray();
     if(eligible.Length==1&&state.me.IsKeeper(pact,eligible[0]))target=eligible[0].id;
   }
   var item=state.Latest(pact.Request(release));
   if(NativeMail.Text(item,"state")=="accepted"){ReadReply(state);return;}
   if(target!=null&&!NativeMail.Waiting(item)&&state.Eligible(pact).Any(x=>x.id==target))DispatchRequest(target);
 }
 void DispatchRequest(string link){
   var draft=pairing;
   if(draft==null)return;
   if(!draft.IsTrial)DeviceVault.RememberOwner(draft,pairGame,requestingRelease);
   NativeMail.Edit(s=>s.Send(draft,requestingRelease,link));
   FriendUnlock.Wake();adding=false;
 }
 void ResumeRequest(){
   if(pairing!=null||trial!=null)return;
   try{
     bool game,release;
     var draft=DeviceVault.LastOwner(out game,out release);
     if(draft==null)return;
     var mail=NativeMail.View();
     if(mail==null)return;
     Map item=mail.Latest(draft.Request(release));
     if(!NativeMail.Waiting(item)&&NativeMail.Text(item,"state")!="accepted")return;
     pairing=draft;requestingRelease=release;pairGame=game;
     loading=true;
     try{programs.SelectedIndex=game?0:1;}finally{loading=false;}
     ReadReply(mail);
   }catch(Exception e){System.Diagnostics.Trace.TraceWarning("PactLock resume: {0}",e.GetType().Name);}
 }
 void ReadReply(NativeMail state){
   var request=pairing;
   if(request==null||busy||quitting||deliveryProblem!=null||state==null)return;
   bool game=pairGame,release=requestingRelease;
   var item=state.Latest(request.Request(release));
   if(NativeMail.Text(item,"state")!="accepted")return;
   try{
     if(!release||request.IsTrial||request.Received(true)==null)
       Delegation.Accept(request,game,release,NativeMail.Text(item,"reply"));
   }catch(Exception e){deliveryProblem=e.Message;return;}
   StopPair();
   if(request.IsTrial)trial=request;
   else if(release){
     if(!game)Reload(request.id);
     FriendUnlock.Wake();
   }
   else if(!game)Reload(request.id);
   else if(request.label==League.Title){
     var league=League.Current();
     if(league!=null&&league.record.id==request.id)SendPolicyRequest(league);
   }
 }
 async void MailWork(Func<Task> task){
   if(busy||quitting)return;
   Working("正在与朋友的设备同步…");
   try{
     await task();
     joinCode="";peerName="";
   }catch(Exception e){Warn(e.Message);}
   finally{Working(null);Render();}
 }
 static string Groups(string s){
   return String.Join(" ",Enumerable.Range(0,s.Length/4).Select(i=>s.Substring(i*4,4)));
 }
 void CancelBinding(NativeMail mail){
   string link=NativeMail.Text(mail.Pending,"id"),digest=NativeMail.Text(mail.Intent,"digest");
   if(inbox!=null)MailWork(()=>inbox.Cancel(link,digest));
 }
 Button Link(string label,Action action){
   var b=new Button{Content=label,Style=(Style)window.FindResource("TextAction"),FontSize=13};
   b.Click+=(s,e)=>Run(action);
   return b;
 }
 void Alternate(Button primary,string label,Action action){
   var row=(Grid)primary.Parent;
   var group=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
   var link=Link(label,action);
   link.Margin=new Thickness(0,0,16,0);
   row.Children.Remove(primary);Grid.SetColumn(group,2);group.Children.Add(link);group.Children.Add(primary);
   row.Children.Add(group);
 }
 void InputRow(string prompt,string label,string value,Action<string> save,Action action,bool numeric=false){
   var box=new DockPanel{Margin=new Thickness(26,0,26,22)};
   var submit=new Button{Style=(Style)window.FindResource("Action"),Content=label,Tag=Icon("Users"),Margin=new Thickness(12,0,0,0)};
   DockPanel.SetDock(submit,Dock.Right);box.Children.Add(submit);
   submit.Click+=(s,e)=>Run(action);
   var field=pairInput=new TextBox{Tag=prompt,Text=value,MaxLength=32,VerticalContentAlignment=VerticalAlignment.Center,
     FontSize=numeric?17:14,FontFamily=numeric?new FontFamily("Consolas"):window.FontFamily,
     CharacterCasing=numeric?CharacterCasing.Upper:CharacterCasing.Normal,BorderThickness=new Thickness(0),
     Padding=new Thickness(8,5,8,5),Background=Brushes.Transparent,Foreground=window.Foreground};
   System.Windows.Automation.AutomationProperties.SetName(field,prompt);
   var placeholder=new TextBlock{Text=prompt,Foreground=ColorOf("Muted"),IsHitTestVisible=false,
     Margin=new Thickness(12,0,8,0),VerticalAlignment=VerticalAlignment.Center,Visibility=Show(value.Length==0)};
   var layer=new Grid();layer.Children.Add(field);layer.Children.Add(placeholder);
   var frame=new Border{BorderBrush=ColorOf("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Child=layer};
   field.GotKeyboardFocus+=(s,e)=>frame.BorderBrush=ColorOf("Accent");
   field.LostKeyboardFocus+=(s,e)=>frame.BorderBrush=ColorOf("Line");
   field.TextChanged+=(s,e)=>{save(field.Text);placeholder.Visibility=Show(field.Text.Length==0);};
   field.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Run(action);}};
   box.Children.Add(frame);rows.Children.Add(box);
 }
 void PairCode(string code,string expires,Action cancel){
   string shown=Groups(code);
   var grid=new Grid{Margin=new Thickness(26,14,26,14)};
   grid.ColumnDefinitions.Add(new ColumnDefinition());
   grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
   var info=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
   info.Children.Add(new TextBlock{Text="让朋友输入配对码或扫码",FontWeight=FontWeights.Bold,FontSize=16});
   info.Children.Add(new TextBlock{Text=shown,FontSize=26,FontWeight=FontWeights.SemiBold,FontFamily=new FontFamily("Consolas"),
     Foreground=ColorOf("Accent"),Margin=new Thickness(0,10,0,4)});
   var tools=new StackPanel{Orientation=Orientation.Horizontal};
   tools.Children.Add(Link("复制配对码",()=>Clipboard.SetText(shown)));
   tools.Children.Add(new TextBlock{Text=expires,FontSize=13,Foreground=ColorOf("Muted"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(16,0,14,0)});
   tools.Children.Add(Link("取消",cancel));info.Children.Add(tools);
   var qr=new Image{Width=132,Height=132,Source=PairQr.Encode(code)};
   RenderOptions.SetBitmapScalingMode(qr,BitmapScalingMode.NearestNeighbor);
   Grid.SetColumn(qr,1);grid.Children.Add(info);grid.Children.Add(qr);rows.Children.Add(grid);
 }
 void BindingView(NativeMail mail){
   var pending=mail==null?null:mail.Pending;
   var intent=mail==null?null:mail.Intent;
   string code=NativeMail.Text(intent,"code");
   Action cancel=()=>CancelBinding(mail);
   if(pending!=null&&NativeMail.Number(pending,"deadline")>DevicePackets.Now){
     string id=NativeMail.Text(pending,"id"),mark=NativeMail.Text(pending,"fingerprint");
     bool confirmed=(bool)pending["confirmed"];
     Step("Shield",Groups(mark),confirmed?"你已确认，正在等待朋友确认。":"请与朋友核对，只有双方指纹完全一致时才确认。",
       "取消配对","Retry",cancel,false,titleSize:19);
     if(!confirmed)InputRow("朋友备注（可选）","指纹一致，确认",peerName,text=>peerName=text,
       ()=>MailWork(async()=>{await inbox.Confirm(id,mark,peerName);adding=false;}));
   }else if(intent!=null&&NativeMail.Number(intent,"expires")>DevicePackets.Now){
     if(code!=null)PairCode(code,DateTimeOffset.FromUnixTimeSeconds(NativeMail.Number(intent,"expires")).LocalDateTime.ToString("HH:mm:ss")+" 前有效",cancel);
     else Step("Users","正在获取双方指纹","等待连接，联网后会自动继续。","取消配对","Retry",cancel,false);
   }else{
     Step("Users","让朋友连接我","一方生成配对码，另一方输入。以后不用再配对。","生成配对码","Users",()=>MailWork(()=>inbox.CreateCode()));
     Step("Key","我有配对码","也可以从朋友发来的图片识别。","识别二维码","Folder",()=>{
       string path=Pick("选择朋友的二维码","png;*.jpg;*.jpeg;*.bmp");
       if(path!=null)joinCode=Groups(PairQr.Decode(path));
     },false,compact:true);
     InputRow("输入朋友的 12 位配对码","连接朋友",joinCode,text=>joinCode=text,()=>MailWork(()=>inbox.Join(joinCode)),true);
   }
   Hint("双方确认后建立长期绑定。密钥保存在保管人的设备上。");
 }
 void DeviceList(NativeMail mail,bool owner){
   var choices=owner?mail.Eligible(pairing).ToArray():mail.me.contacts.Values.ToArray();
   bool inProgress=NativeMail.Number(mail.Pending,"deadline")>DevicePackets.Now||
     NativeMail.Number(mail.Intent,"expires")>DevicePackets.Now;
   if(inProgress||adding||mail.me.contacts.Count==0){
     BindingView(mail);
     if(!inProgress&&mail.me.contacts.Count>0){
       if(owner)Get<Button>("PairBack").Visibility=Visibility.Visible;
       else Menu("返回已配对设备",()=>adding=false);
     }
     return;
   }
   if(choices.Length==0)Step("Info","请连接原保管设备","这项委托只能由原保管人解锁。");
   foreach(var c in choices){
     if(owner){
       Step("Users",c.alias,"设备 "+c.peer.Substring(0,12),requestingRelease?"申请解锁":"委托保管","Users",()=>DispatchRequest(c.id),compact:true);
     }else if(renaming==c.id){
       Step("Users","修改设备备注","备注仅保存在这台电脑上。","取消","Retry",()=>renaming=null,false,compact:true);
       InputRow("朋友备注","保存备注",peerName,v=>peerName=v,()=>{NativeMail.Edit(s=>s.Rename(c.id,peerName));renaming=null;peerName="";});
     }else{
       var edit=Step("Users",c.alias,"设备 "+c.peer.Substring(0,12),"修改备注","File",()=>{renaming=c.id;peerName=c.alias;},false,compact:true);
       Alternate(edit,"解绑",()=>{
         if(Ask("与「"+c.alias+"」解除绑定？未送达的申请将被清除。已有锁定不会解除，请保留原保管密钥和恢复包。"))
           MailWork(()=>inbox.Cancel(c.id,null));
       });
     }
   }
   var add=Step("Users","添加朋友","通过一次性配对码或二维码连接。","添加设备","Users",()=>adding=true,false,compact:true);
   if(!owner&&pairing==null)Alternate(add,"测试配对",()=>{
     Pair(Pact.Trial(),false,false);
     devicesOpen=false;
     roles.SelectedIndex=0;
   });
   Hint(owner?"请核对朋友和设备编号。每次委托都会自动使用独立密钥。":"设备已保存。以后无需再次交换配对码。");
 }
 void PairView(bool game){
   var p=pairing;
   var mail=NativeMail.View();
   string title=p.IsTrial?"异地配对测试":game?"英雄联盟":p.label;
   Header(title,Network,requestingRelease?"向原保管人申请解锁":"选择朋友保管 · 委托 "+ShortId(p),"Users",Network=="实时在线");
   bool draft=!requestingRelease&&!p.IsTrial;
   Get<Button>("PairReset").Visibility=Show(draft);
   var last=mail==null?null:mail.Latest(p.Request(requestingRelease));
   if(deliveryProblem!=null){
     Step("WarnIcon","回复尚未导入",deliveryProblem,"重试","Retry",()=>{deliveryProblem=null;ReadReply(mail);});
   }else if(NativeMail.Waiting(last)){
     bool queued=NativeMail.Text(last,"state")=="queued";
     Header(title,queued?"等待发送":"等待朋友确认","保管人 · "+NativeMail.Text(last,"alias"),"Users");
     Step("LaterClock",queued?"联网后自动发送":requestingRelease?"已申请解锁":"已邀请朋友保管",
       queued?"申请已在本机保存，无需重复操作。":"朋友在「代管朋友程序」中确认后，这里会自动更新。");
     Step("Shield",game&&!requestingRelease&&p.label==League.Title?"签发后即可确认锁定":"收到回复后自动核对",
       "可以切换标签或最小化窗口。",draft?null:"停止等待","Retry",()=>{
         if(!Ask("停止等待并忽略后续回复？已送达的申请无法撤回。"))return;
         NativeMail.Edit(s=>s.Withdraw(NativeMail.Text(last,"id")));StopPair();
       },false);
     Hint(p.IsTrial?"测试不会更改应用权限。":"一次配对可用于多次委托。");
   }else{
     if(NativeMail.Text(last,"state")=="denied")Step("Info","朋友已拒绝申请","已有锁定未改变。请先与朋友沟通。");
     if(mail!=null)DeviceList(mail,true);else BindingView(null);
   }
   if(draft)ShowCancel(p,game);
   else if(!NativeMail.Waiting(last)){
     Get<Button>("PairBack").Visibility=Visibility.Visible;
   }
   if(requestingRelease&&!p.IsTrial)openOffline=()=>{StopPair();if(game)ImportGameRelease(p);else ImportRelease(p);};
 }
 void TrialView(){
   bool done=trial.TrialComplete;
   Header("异地配对测试",done?"测试通过":"保管成功","测试编号 "+ShortId(trial),"Users",true);
   Step("Tick","保管回执已验证","对方已保存测试密钥，Windows 已验证回执签名。",done?null:"结束测试","Retry",()=>trial=null,false);
   if(done)
     Step("Shield","解锁许可已验证","对方成功使用同一把密钥签发了解锁许可。","完成测试","Tick",()=>trial=null);
   else
     Step("2","再试一次解锁","直接向原保管设备发起申请，让朋友用测试密钥签名。","申请测试解锁","Unlock",()=>Pair(trial,false,true));
   Hint("测试不会更改程序权限。配对已保留，正式委托时会自动创建新密钥。");
 }
}
