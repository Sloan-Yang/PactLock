using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

// Only the test binary has this comparison entry point. Both implementations
// independently sign the same scope, key and policy ID. No trust is installed.
internal static partial class SignedLeague {
 internal static void TestReference(string id,X509Certificate2 certificate){
   foreach(bool recovery in new[]{true,false}){
     string stem=recovery?"recovery":"lock";
     var image=SignImage(id,certificate,recovery);
     if(!image.Compiled.SequenceEqual(File.ReadAllBytes(stem+".cip"))||
       Utf8.GetString(image.Xml)!=File.ReadAllText(stem+".xml").Replace("\r\n","\n"))
       throw new Exception(stem+" does not match ConfigCI");
     Console.WriteLine("PASS "+stem+" XML and compiled policy match ConfigCI byte for byte");
     var reference=File.ReadAllBytes(stem+".cip.p7");
     if(!image.Envelope.SequenceEqual(reference))
       throw new Exception(stem+" signature envelope differs from SignTool at offset "+
         image.Envelope.Zip(reference,(a,b)=>a==b).TakeWhile(equal=>equal).Count()+
         " (app length "+image.Envelope.Length+", SDK length "+reference.Length+")");
     Console.WriteLine("PASS "+stem+" signed policy matches SignTool byte for byte");
   }
 }
}

// Exercise the actual modal WPF flow inside the disposable CI process only.
sealed partial class App {
 internal static bool TestCancel(Pact draft){
   var app=new App(false);
   try{
     app.programs.SelectedIndex=1;
     if(draft.pub==null)app.pairing=draft;
     else app.Reload(draft.id);
     app.Render();
     var button=app.Get<Button>("CancelLock");
     if(button.Visibility!=Visibility.Visible||button.Tag==null)return false;
     app.CancelDraft(draft,false);
     app.Render();
     return app.pairing==null&&app.records.SelectedIndex==-1&&button.Visibility==Visibility.Collapsed&&
       button.Tag==null&&app.Get<TextBlock>("State").Text=="尚未锁定";
   }finally{app.quitting=true;app.window.Close();}
 }
 // Render against the process-local policy and temporary game fixture.
 // Never show the window, start networking or register a login check.
 internal static bool TestReleased(){
   var app=new App(false);
   try{
     return app.Get<TextBlock>("State").Text=="已解锁"&&app.Get<TextBlock>("State").Foreground==System.Windows.Media.Brushes.PaleGreen&&
       app.rows.Children.Count==3&&((Button)((Grid)app.rows.Children[0]).FindName("Do")).Visibility==Visibility.Collapsed&&
       ((Button)((Grid)app.rows.Children[2]).FindName("Do")).IsEnabled;
   }finally{app.quitting=true;app.window.Close();}
 }
 internal static bool TestPendingRelease(League game,SignedProtection flow){
   var app=new App(false);
   try{
     app.rows.Children.Clear();
     int lost;
     int count=game.Count(out lost);
     app.RenderProtection(game,flow,count,lost,true,false,false);
     var confirm=(Button)((Grid)app.rows.Children[2]).FindName("Do");
     var later=(Button)((StackPanel)confirm.Parent).Children[0];
     if(confirm.Content.ToString()!="确认解锁"||later.Content.ToString()!="稍后"||
        app.Get<TextBlock>("State").Text!="待确认解锁")return false;
     later.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
     return !app.busy&&app.deferredReleases.Contains(game.record.id)&&app.approvals.Count==1;
   }finally{app.quitting=true;app.window.Close();}
 }
 internal static bool TestBanner(League g,SignedProtection flow,bool failure){
   var app=new App(false);
   try{
     app.rows.Children.Clear();
     if(failure)app.failedId=g.record.id;
     int missing;
     int n=g.Count(out missing);
     app.RenderProtection(g,flow,n,missing,File.Exists(g.Marker),File.Exists(g.Pending),CopyPolicy.Requested(g));
     var state=app.Get<TextBlock>("State");
     var button=(Button)((Grid)app.rows.Children[0]).FindName("Do");
     if(failure)return state.Text!="已锁定"&&button.Visibility==Visibility.Visible&&button.Content.ToString()=="重新检查";
     string output=Environment.GetEnvironmentVariable("PACT_TEST_PREVIEW");
     if(!String.IsNullOrEmpty(output)&&g.record.export==""&&!flow.BootVerified){
       // No customer path or identifier is included in a published preview.
       app.Get<TextBlock>("Context").Text=@"D:\Games\英雄联盟";
       var content=(FrameworkElement)app.window.Content;
       ((Panel)content).Background=app.window.Background;
       var size=new Size(824,623);
       content.Measure(size);content.Arrange(new Rect(size));content.UpdateLayout();
       var img=new System.Windows.Media.Imaging.RenderTargetBitmap(824,623,96,96,System.Windows.Media.PixelFormats.Pbgra32);
       img.Render(content);
       var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
       encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
       using(var stream=File.Create(Path.Combine(output,"locked.png")))encoder.Save(stream);
     }
     return state.Text=="已锁定"&&state.Foreground==System.Windows.Media.Brushes.PaleGreen&&
       button.Visibility==Visibility.Collapsed&&app.rows.Children.Count==3&&
       ((Button)((Grid)app.rows.Children[2]).FindName("Do")).IsEnabled;
   }finally{app.quitting=true;app.window.Close();}
 }
 internal static X509Certificate2 TestSigner(Pact p,string request,string action){
   if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true"||
     Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")!="github-hosted")
     throw new InvalidOperationException("UI enrollment test is CI only.");
   var app=new App(false);
   var parent=app.window;
   parent.Opacity=0;parent.ShowInTaskbar=false;parent.Show();
   var frame=new DispatcherFrame();
   var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(60)};
   var timeout=DateTime.UtcNow.AddSeconds(35);
   X509Certificate2 result=null;
   Exception problem=null;
   int clicks=0;
   timer.Tick+=(s,e)=>{
     var popup=parent.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.IsVisible);
     if(DateTime.UtcNow>timeout){
       problem=new TimeoutException("Signing dialog timed out");
       if(popup!=null)popup.Close();
       frame.Continue=false;
       return;
     }
     if(popup==null)return;
     var panel=(FrameworkElement)popup.Content;
     var button=action==null?null:panel.FindName(action) as Button;
     if(button==null||!button.IsEnabled||++clicks!=1){
       problem=new Exception("Unexpected signing prompt");
       popup.Close();return;
     }
     button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   };
   try{
     timer.Start();
     parent.Dispatcher.BeginInvoke(new Action(async ()=>{
       try{result=await app.ChooseSigner(p,request,"CI fixture");}
       catch(Exception e){problem=e;}
       finally{frame.Continue=false;}
     }));
     Dispatcher.PushFrame(frame);
     if(problem!=null)throw problem;
     if(clicks!=(action==null?0:1))throw new Exception("Wrong number of confirmation clicks");
     return result;
   }finally{
     timer.Stop();
     app.Working(null);app.quitting=true;parent.Close();
   }
 }
}

static class CustodyTest {
 static void Expect(bool ok,string description){
   if(!ok)throw new Exception(description);
   Console.WriteLine("PASS "+description);
 }
 static void Reject(Action f,string note){
   try{f();}catch(InvalidDataException){Expect(true,note);return;}
   catch(CryptographicException){Expect(true,note);return;}
   throw new Exception("Accepted "+note);
 }
 static string ChangeField(string raw,int field){
   var a=raw.Split('|');a[field]=(a[field][0]=='A'?"B":"A")+a[field].Substring(1);return String.Join("|",a);
 }
 // Run only on a disposable Windows runner and with freshly generated pacts.
 // Do not use the fixture certificate as a substitute for actual app enrollment.
 static void ExerciseEnrollment(Pact p,Pact other,string secret,string tag){
   string name=PolicyCertificate.Container(p),request=SignedLeague.Request(p,tag);
   var provider=CngProvider.MicrosoftSoftwareKeyStorageProvider;
   Expect(!CngKey.Exists(name,provider)&&PolicyCertificate.Find(p)==null,"fresh delegation has no local certificate");
   Reject(()=>PolicyCertificate.GetOrCreate(p,SignedLeague.Request(p,SignedLeague.LocalTag(p))),"same-device enrollment blocked");
   Reject(()=>PolicyCertificate.GetOrCreate(p,request+"!"),"malformed request cannot enroll");
   Expect(!CngKey.Exists(name,provider)&&PolicyCertificate.Find(p)==null,"rejected requests leave key store untouched");
   string thumb=null;
   try{
     Expect(App.TestSigner(p,request,"Later")==null&&!CngKey.Exists(name,provider)&&PolicyCertificate.Find(p)==null,
       "cancel in the real WPF prompt creates no certificate or private key");
     using(var created=App.TestSigner(p,request,"Proceed")){
       thumb=created.Thumbprint;
       SignedLeague.RequireSigningKey(created);
       using(var rsa=created.GetRSAPrivateKey() as RSACng)
         Expect(rsa!=null&&rsa.KeySize==3072&&rsa.Key.ExportPolicy==CngExportPolicies.None&&
           rsa.Key.KeyUsage==CngKeyUsages.Signing&&rsa.Key.KeyName==name&&!rsa.Key.IsMachineKey&&
           created.SignatureAlgorithm.Value=="1.2.840.113549.1.1.11","enrolled SHA256RSA with non-exportable current-user signing key");
       Expect(PolicyCertificate.Find(other)==null&&!PolicyCertificate.OtherSigners().Contains(created),
         "app certificate stays with one delegation");
       Reject(()=>SignedLeague.Issue(other,secret,tag,created),"no reuse for a different delegation");
       foreach(var where in new[]{StoreLocation.CurrentUser,StoreLocation.LocalMachine})
         foreach(var storeName in new[]{StoreName.Root,StoreName.TrustedPublisher})
           using(var trusted=new X509Store(storeName,where)){
             trusted.Open(OpenFlags.ReadOnly);
             Expect(trusted.Certificates.Find(X509FindType.FindByThumbprint,thumb,false).Count==0,
               "no new trust in "+where+" "+storeName);
           }
     }
     using(var again=App.TestSigner(p,request,null)){
       Expect(again.Thumbprint==thumb,"retry from a new UI session reuses certificate without another prompt");
       using(var repeated=PolicyCertificate.GetOrCreate(p,request))
         Expect(repeated.Thumbprint==thumb,"repeated enrollment cannot replace the private key");
       var issued=SignedLeague.Issue(p,secret,tag,again);
       var opened=SignedLeague.OpenRestore(p,SignedLeague.Archive(issued),tag);
       SignedLeague.Match(issued[0],opened);
       Expect(opened.Pin==SignedLeague.Digest(again.RawData),"native enrollment signs and validates real guard and recovery");
       Reject(()=>SignedLeague.RequireExternal(issued[0]),"owner cannot approve its own generated key");
     }
   }finally{
     if(thumb!=null)using(var store=new X509Store(StoreName.My,StoreLocation.CurrentUser)){
       store.Open(OpenFlags.ReadWrite|OpenFlags.OpenExistingOnly);
       foreach(var c in store.Certificates.Find(X509FindType.FindByThumbprint,thumb,false))
         if(PolicyCertificate.Dedicated(c))store.Remove(c);
     }
     if(CngKey.Exists(name,provider))using(var key=CngKey.Open(name,provider))key.Delete();
   }
   Expect(!CngKey.Exists(name,provider)&&PolicyCertificate.Find(p)==null,"isolated enrollment cleaned up");
 }
 internal static Dictionary<string,object> Entry(Pact p,bool recovery=false){
   return new Dictionary<string,object>{{"PolicyID",SignedLeague.Id(p)},{"BasePolicyID",SignedLeague.Id(p)},
     {"IsSystemPolicy",false},{"IsSignedPolicy",true},{"IsEnforced",true},{"IsOnDisk",true},{"IsAuthorized",true},
     {"VersionString",recovery?"2.0.0.0":"1.0.0.0"},
     {"PolicyOptions",recovery?new[]{"Enabled:UMCI","Enabled:Unsigned System Integrity Policy"}:new[]{"Enabled:UMCI"}},
     {"FriendlyName",recovery?SignedLeague.RecoveryName:SignedLeague.LockName}};
 }
 [STAThread] public static int Main(string[] args){
   // All identities, certificate handles and files in this test are disposable.
   string token=Guid.NewGuid().ToString("N");
   string dir=Path.Combine(Path.GetTempPath(),"PactWdTest-"+token);
   Directory.CreateDirectory(dir);
   string file=Path.Combine(dir,"sample.pkey");
   Pact.Store=dir;
   try{
     var p=Pact.Draft(token.Substring(0,24),League.Title,"dummy",dir);
     p.ExportKey(file);
     string secret;var friend=Pact.Friend(file,out secret);
     string a=new string('A',64),b=new string('B',64);
     string req=SignedLeague.Request(p,a);
     Expect(SignedLeague.AcceptRequest(friend,req,b)==a,"pair and request round-trip with no server");
     Expect(!req.Contains(secret)&&!req.Contains(p.pub)&&!req.Contains("dummy"),"no key or path in request");
     Reject(()=>SignedLeague.AcceptRequest(friend,req,a),"same device");
     Reject(()=>SignedLeague.AcceptRequest(friend,req+"extra",b),"changed request");
     Reject(()=>SignedLeague.Id(Pact.Trial()),"trial delegation");
     var other=Pact.Draft(token.Substring(0,24),League.Title,"dummy",dir);other.pub=p.pub;
     Reject(()=>SignedLeague.AcceptRequest(other,req,b),"unrelated delegation");
     var entry=Entry(p);
     object[] policies={entry};
     SignedLeague.RequireRetired(p,new object[]{Entry(other)});
     Expect(true,"unrelated system policy unaffected");
     Reject(()=>SignedLeague.RequireRetired(p,policies),"no ordinary release while a signed policy remains");
     Reject(()=>SignedLeague.RequireRetired(p,new object[]{new object()}),"unreadable policy list");
     Reject(()=>SignedLeague.Lookup(p,new object[]{entry,entry}),"duplicate policy");
     var payload=new byte[776];
     Expect(SignedLeague.ExactPayload(new byte[]{4,130,3,8}.Concat(payload).ToArray(),payload),"Framework CMS encoding");
     Expect(!SignedLeague.ExactPayload(new byte[]{4,130,3,9}.Concat(payload).ToArray(),payload),"wrong DER length rejected");
     Expect(!SignedLeague.ExactPayload(payload.Concat(new byte[]{0}).ToArray(),payload),"trailing bytes rejected");
     if(args.Length==0){SignedFlow.RunTransport(dir,null);return 0;}
     bool referenceOnly=args.Length==3&&args[2]=="reference-only";
     if((args.Length!=2&&!referenceOnly)||Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true"||
       Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")!="github-hosted")throw new Exception("Signing fixture is CI only.");
     using(var store=new X509Store(StoreName.My,StoreLocation.CurrentUser)){
       store.Open(OpenFlags.ReadOnly);
       var cert=store.Certificates.Find(X509FindType.FindByThumbprint,args[0],false).Cast<X509Certificate2>().Single();
       if(!cert.Subject.StartsWith("CN=PactLock-CI-",StringComparison.Ordinal))throw new Exception("Expected CI certificate");
       SignedLeague.TestReference(args[1],cert);
       if(referenceOnly)return 0;
       ExerciseEnrollment(friend,other,secret,a);
       Expect(PolicyCertificate.OtherSigners().Contains(cert),"existing organization signer is still selectable");
       var pair=SignedLeague.Issue(friend,secret,a,cert);
       var guard=SignedLeague.Parse(p,pair[0].Text,a,false);
       var rescue=SignedLeague.Parse(p,pair[1].Text,a,true);
       SignedLeague.Match(guard,rescue);
       string archive=SignedLeague.Archive(pair);
       Expect(SignedLeague.OpenRestore(p,archive,a).Original.Text==guard.Text&&!archive.Contains(secret),"restore archive round-trip without keys");
       Reject(()=>SignedLeague.OpenRestore(p,archive+"!",a),"tampered archive");
       Reject(()=>SignedLeague.OpenRestore(p,archive,b),"wrong restore device");
       Reject(()=>SignedLeague.Parse(p,archive,a,false),"archive cannot install a guard");
       Expect(!guard.Text.Contains(secret)&&!guard.Text.Contains(Convert.ToBase64String(rescue.Policy)),"lock handoff excludes recovery and private key");
       Reject(()=>SignedLeague.Parse(p,guard.Text,b,false),"wrong owner");
       Reject(()=>SignedLeague.Parse(other,guard.Text,a,false),"wrong pact");
       Reject(()=>SignedLeague.Parse(p,rescue.Text,a,false),"recovery used as lock");
       Reject(()=>SignedLeague.Parse(p,ChangeField(guard.Text,8),a,false),"tampered review XML");
       Reject(()=>SignedLeague.Parse(p,ChangeField(guard.Text,9),a,false),"tampered CMS envelope");
       Reject(()=>SignedLeague.Parse(p,ChangeField(guard.Text,10),a,false),"tampered external device tag");
       Reject(()=>SignedLeague.Parse(p,ChangeField(guard.Text,11),a,false),"tampered Pact signature");
       Reject(()=>SignedLeague.RequireExternal(guard),"owner may not have the policy private key");
       Reject(()=>SignedLeague.Issue(friend,secret,SignedLeague.LocalTag(friend),cert),"owner cannot sign on this machine");
       var encoded=SignedLeague.VerifyCms(guard.Policy,guard.Pin,true);
       var h=encoded.Skip(encoded.Length-1388+428).Take(32).ToArray();
       SignedLeague.ValidateTemplate(encoded,guard.Xml,guard.PolicyId,h,false);
       Reject(()=>SignedLeague.ValidateTemplate(encoded,guard.Xml,SignedLeague.Id(other),h,false),"foreign policy GUID in compiled rules");
       var forged=(byte[])encoded.Clone();forged[encoded.Length-1]^=1;
       Reject(()=>SignedLeague.ValidateTemplate(forged,guard.Xml,guard.PolicyId,h,false),"changed compiled rules with original XML");
       h[0]^=1;
       Reject(()=>SignedLeague.ValidateTemplate(encoded,guard.Xml,guard.PolicyId,h,false),"different update signer in signed policy");
       Reject(()=>SignedLeague.VerifyCms(guard.Policy,b,true),"wrong certificate");
       var wrong=(byte[])guard.Policy.Clone();wrong[wrong.Length-1]^=1;
       Reject(()=>SignedLeague.VerifyCms(wrong,guard.Pin,true),"modified Windows signature");
       var bad=SignedLeague.Parse(p,rescue.Text,a,true);bad.Pair="unrelated";
       Reject(()=>SignedLeague.Match(guard,bad),"wrong recovery bundle");
       SignedLeague.CheckInventory(p,policies,guard);
       SignedLeague.CheckInventory(p,new object[]{Entry(p,true)},rescue);
       Expect(true,"mock signed and enforced status");
       foreach(var option in new[]{"Enabled:Audit Mode","Enabled:Unsigned System Integrity Policy"}){
         var row=Entry(p);row["PolicyOptions"]=new[]{"Enabled:UMCI",option};
         Reject(()=>SignedLeague.CheckInventory(p,new object[]{row},guard),"reject unexpected "+option);
       }
       foreach(var field in new[]{"IsSignedPolicy","IsAuthorized","IsEnforced","IsOnDisk","IsSystemPolicy"}){
         var row=Entry(p);row[field]=!(bool)row[field];
         Reject(()=>SignedLeague.CheckInventory(p,new object[]{row},guard),"unexpected "+field);
       }
       foreach(var field in new[]{"VersionString","BasePolicyID","PolicyOptions","FriendlyName"}){
         var row=Entry(p);row.Remove(field);
         Reject(()=>SignedLeague.CheckInventory(p,new object[]{row},guard),"missing "+field);
       }
       var wrongVersion=Entry(p);wrongVersion["VersionString"]="2.0.0.0";
       Reject(()=>SignedLeague.CheckInventory(p,new object[]{wrongVersion},guard),"unapproved higher version");
       entry["FriendlyName"]=SignedLeague.RecoveryName;
       Reject(()=>SignedLeague.RequireRetired(p,policies),"recovery still pending retirement");
       Reject(()=>SignedLeague.CheckInventory(p,new object[0],guard),"package alone never marks policy active");
       SignedFlow.RunTransport(dir,cert);
       SignedFlow.RunTransport(dir,cert,true);
       SignedFlow.Run(dir,cert,false);
       SignedFlow.Run(dir,cert,false,false,6);
       SignedFlow.Run(dir,cert,false,false,2);
       SignedFlow.Run(dir,cert,true);
       SignedFlow.Run(dir,cert,false,true);
       Expect(true,"packaged desktop signing, delivery, authorization and recovery checks");
     }
     return 0;
   }finally{
     if(File.Exists(file))File.Delete(file);
     Directory.Delete(dir,true);
   }
 }
}
