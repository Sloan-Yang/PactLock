using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

// One authenticated transport for the main window and tray. Legacy
// interop fixtures can still supply the previous page-based inbox.
sealed partial class DeviceInbox : IDisposable {
 readonly bool interactive;
 readonly Task listener;
 internal Task Stopped {get{return listener;}}
 volatile string connection="连接中";
 internal string Connection {get{return connection;}}
 void Status(string next){
   if(!interactive||connection==next)return;
   connection=next;
   if(refresh!=null&&!lifetime.IsCancellationRequested)refresh();
 }
 readonly Action notify,refresh;
 readonly Action<string> policyNotice;
 readonly Action<FriendUnlock.Permit> permit;
 readonly CancellationTokenSource lifetime=new CancellationTokenSource();
 readonly JavaScriptSerializer json=DevicePackets.Json();
 readonly HashSet<string> seen=new HashSet<string>();
 readonly List<string> ack=new List<string>();
 static readonly Regex Token=new Regex(@"\A[A-Za-z0-9_-]{43}\z");
 int revision=-1;
 string mailbox;
 internal DeviceInbox(Action notify,Action refresh=null,Action<FriendUnlock.Permit> permit=null,Action<string> policyNotice=null,bool interactive=false){
   this.interactive=interactive;
   this.notify=notify;this.refresh=refresh;this.permit=permit;this.policyNotice=policyNotice;
   listener=Task.Run((Func<Task>)Watch);
 }
 DeviceProfile Read(){
   var profile=DeviceProfile.Load();
   if(profile==null||!profile.enabled||(!interactive&&profile.contacts.Count==0))return null;
   string next=profile.server+"/"+profile.id;
   if(mailbox!=next){seen.Clear();ack.Clear();mailbox=next;}
   foreach(string id in profile.seen.Keys)seen.Add(id);
   return profile;
 }
 async Task<Map> Call(HttpClient http,DeviceProfile info,ECDsaCng signer,string action,CancellationToken token,object data=null,bool retry=true){
   if(!new[]{"ticket","sync","send","register","claim","invite","confirm","cancel","unlink","usage"}.Contains(action))
     throw new InvalidOperationException();
   string path="/v2/"+action,body=data==null?"{}":DevicePackets.Json().Serialize(data);
   string time=DevicePackets.Now.ToString(System.Globalization.CultureInfo.InvariantCulture);
   string nonce=DevicePackets.Url64(DevicePackets.Random(16));
   string signed="PactLock/v2/http\nPOST\n"+path+"\n"+info.id+"\n"+time+"\n"+nonce+"\n"+DevicePackets.Hash(body);
   using(var message=new HttpRequestMessage(HttpMethod.Post,info.server+path)){
     message.Content=new StringContent(body,Encoding.UTF8,"application/json");
     message.Headers.Add("X-Pact-Device",info.id);
     message.Headers.Add("X-Pact-Time",time);
     message.Headers.Add("X-Pact-Nonce",nonce);
     message.Headers.Add("X-Pact-Signature",DevicePackets.Url64(signer.SignData(Encoding.UTF8.GetBytes(signed))));
     using(var reply=await http.SendAsync(message,token)){
       var result=DevicePackets.Json().Deserialize<Map>(await reply.Content.ReadAsStringAsync());
       if(!reply.IsSuccessStatusCode){
         var code=NativeMail.Text(result,"detail");
         if(retry&&interactive&&code=="not_registered"&&action!="register"){
           var registered=await Call(http,info,signer,"register",token,new{info.signing,info.agreement},false);
           DevicePackets.Require(NativeMail.Text(registered,"id")==info.id);
           return await Call(http,info,signer,action,token,data,false);
         }
         throw new MailException(code);
       }
       return result;
     }
   }
 }
 // The optional report uses its own HTTP client and signer. Never delay a
 // mailbox operation, resend a lock after a timeout or include a pact ID.
 internal static readonly string MetricsChoice=Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PactLock","Preferences","usage-opt-in");
 readonly object reportGate=new object();
 DateTime nextReport;
 internal void ReportUsage(bool locked,DeviceProfile current=null){
   if(!interactive||!File.Exists(MetricsChoice))return;
   lock(reportGate){
     if(!locked&&DateTime.UtcNow<nextReport)return;
     nextReport=DateTime.UtcNow.AddHours(24);
   }
   Task.Run(async ()=>{
     try{
       var info=current??DeviceProfile.Load();
       if(info==null||!info.enabled||!File.Exists(MetricsChoice))return;
       var fields=new Dictionary<string,string>{
         {"platform","windows"},{"version",typeof(DeviceInbox).Assembly.GetName().Version.ToString(3)}};
       if(locked)fields["lock"]=Guid.NewGuid().ToString("N");
       using(var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=info.server.StartsWith("https:")}))
       using(var key=DevicePackets.Import(info.key))
       using(var signer=new ECDsaCng(key)){
         client.Timeout=TimeSpan.FromSeconds(5);
         client.MaxResponseContentBufferSize=4096;
         signer.HashAlgorithm=CngAlgorithm.Sha256;
         await Call(client,info,signer,"usage",lifetime.Token,fields,false);
       }
     }catch(Exception){ /* Optional, best effort only. */ }
   });
 }
 async Task Check(HttpClient http,DeviceProfile info,ECDsaCng signer,CancellationToken token){
   int current=FriendUnlock.Revision;
   DateTime previous=DeviceVault.Changed;
   Map result;
   if(interactive){
     await operations.WaitAsync(token);
     try{
       var sent=NativeMail.View().Ack.Concat(ack).Distinct().Take(64).ToArray();
       result=await Call(http,info,signer,"sync",token,new{ack=sent});
       DevicePackets.Require(((System.Collections.ICollection)result["links"]).Count<=32&&
         ((System.Collections.ICollection)result["messages"]).Count<=32);
       var updated=NativeMail.Edit(s=>{
         DevicePackets.Require(s.me.id==info.id);
         s.ForgetAcks(sent);
         s.Bindings((System.Collections.IEnumerable)result["links"]);
         s.Prune();
       });
       info=updated.me;
       ack.RemoveAll(x=>sent.Contains(x));
       ReportUsage(false,info);
     }finally{operations.Release();}
   }else{
     result=await Call(http,info,signer,"sync",token,new{ack=ack.ToArray()});
     ack.Clear();
   }
   var active=new Dictionary<string,PairedContact>();
   foreach(Map link in (System.Collections.IEnumerable)result["links"]){
     PairedContact c;
     if(info.contacts.TryGetValue((string)link["id"],out c)&&c.Matches(link))active.Add(c.id,c);
   }
   bool requestArrived=false,unread=false,changed=current!=revision||interactive&&previous!=DeviceVault.Changed;
   var pending=new HashSet<string>();
   foreach(Map row in (System.Collections.IEnumerable)result["messages"]){
     var packet=(Map)row["packet"];
     string id=(string)packet["id"];
     PairedContact c;
     if(!DevicePackets.HexId(id)||!active.TryGetValue((string)packet["link"],out c))continue;
     pending.Add(id);
     if(seen.Contains(id)||info.seen.ContainsKey(id)){
       if(interactive&&!ack.Contains(id))ack.Add(id);
       continue;
     }
     Map data=null;
     try{
       data=DevicePackets.Open(info,c,row);
       bool update;
       if(FriendUnlock.Receive(info,c,data,out update)){
         // Only after the encrypted local store has committed.
         ack.Add(id);
         changed|=update;
         if(update&&policyNotice!=null&&PolicyWire.Handles((string)data["type"])){
           string kind=(string)data["type"];
           policyNotice(kind=="wdac-status"?(string)data["status"]:kind);
         }
         if(update&&policyNotice!=null&&(string)data["type"]=="recovery")
           policyNotice("recovery");
         continue;
       }
       if(interactive){
         NativeMail.Edit(s=>{
           if(!s.me.seen.ContainsKey(id)&&s.me.contacts.ContainsKey(c.id)){
             try{
               if(s.Receive(c,packet,data)){
                 if(refresh!=null&&NativeMail.Text(data,"type")=="request")requestArrived=true;
                 else unread=true;
               }
             }
             catch(Exception error){
               if(error is IOException||error is UnauthorizedAccessException)throw;
               System.Diagnostics.Trace.TraceWarning("Ignored invalid request: {0}",error.GetType().Name);
             }
           }
           s.Remember(packet);
         });
         changed=true;
       }else{seen.Add(id);unread=true;}
     }catch(Exception error){
       if(interactive&&data==null&&(error is InvalidDataException||error is CryptographicException||
          error is FormatException||error is KeyNotFoundException||error is ArgumentException))ack.Add(id);
       // Leave storage and transport failures unacknowledged for redelivery.
       // A rejected, authenticated guard must not fill the inbox on retries.
       if(data!=null&&data.ContainsKey("type")&&(data["type"] as string)==RecoveryParts.RequestKind&&
          error is InvalidDataException)ack.Add(id);
       if(data!=null&&data.ContainsKey("type")&&(data["type"] as string)=="wdac-guard"&&
         (error is InvalidDataException||error is CryptographicException)){
         if(FriendUnlock.RejectGuard(info,c,data)){
           changed=true;
           if(policyNotice!=null)policyNotice("invalid");
         }
         ack.Add(id);
       }
       System.Diagnostics.Trace.TraceWarning("PactLock mail: {0}",error.GetType().Name);
     }
   }
   seen.IntersectWith(pending);
   // Paint committed invitations and unlock requests before an outgoing
   // send can block, fail or reconnect. Legacy listeners use notify alone.
   if(requestArrived&&!token.IsCancellationRequested){refresh();changed=false;}
   if(unread&&!token.IsCancellationRequested)notify();
   if(permit!=null)foreach(var item in FriendUnlock.Pending(info,active)){
     token.ThrowIfCancellationRequested();
     permit(item);
   }
   if(interactive){
     var mail=NativeMail.View();
     if(mail.Ack.Length>0)FriendUnlock.Wake();
     foreach(var packet in mail.Outbox.Where(x=>active.ContainsKey((string)x["link"])).Take(8)){
       token.ThrowIfCancellationRequested();
       string id=(string)packet["id"];
       try{
         var receipt=await Call(http,info,signer,"send",token,packet);
         DevicePackets.Require((string)receipt["id"]==id);
         NativeMail.Edit(s=>s.SentPacket(id));
         changed=true;
       }catch(MailException ex){if(ex.Code!="mailbox_full")throw;}
     }
   }
   foreach(var packet in FriendUnlock.Outgoing(info,active,signer)){
     token.ThrowIfCancellationRequested();
     try{
       var sent=await Call(http,info,signer,"send",token,packet);
       if((string)sent["id"]==(string)packet["id"])changed|=FriendUnlock.Sent((string)sent["id"]);
     }catch(HttpRequestException){/* Keep the same sealed packet for retry. */}
   }
   if(changed&&refresh!=null&&!token.IsCancellationRequested)refresh();
   revision=current;
 }
 async Task Subscribe(HttpClient http,DeviceProfile info,ECDsaCng signer,CancellationToken token){
   var response=await Call(http,info,signer,"ticket",token);
   string ticket=(string)response["ticket"];
   if(!Token.IsMatch(ticket))throw new InvalidDataException();
   using(var socket=new ClientWebSocket()){
     socket.Options.KeepAliveInterval=TimeSpan.FromSeconds(20);
     using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)){
       timeout.CancelAfter(8000);
       await socket.ConnectAsync(new Uri("ws"+info.server.Substring(4)+"/v2/events"),timeout.Token);
       await socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(ticket)),WebSocketMessageType.Text,true,timeout.Token);
     }
     var buffer=new ArraySegment<byte>(new byte[256]);
     var incoming=socket.ReceiveAsync(buffer,token);
     DateTime stamp=DateTime.MinValue,probe=DateTime.UtcNow.AddSeconds(30);
     while(!token.IsCancellationRequested){
       await Task.WhenAny(incoming,Task.Delay(1000,token));
       token.ThrowIfCancellationRequested();
       if(DeviceVault.Changed!=stamp){
         stamp=DeviceVault.Changed;
         DeviceProfile next=Read();
         if(next==null||next.id!=info.id||next.server!=info.server){
           if(refresh!=null)refresh();
           return;
         }
         info=next;
         if(refresh!=null)refresh();
       }
       if(incoming.IsCompleted){
         var packet=await incoming;
         if(packet.MessageType!=WebSocketMessageType.Text||!packet.EndOfMessage)return;
         var value=json.Deserialize<Map>(Encoding.UTF8.GetString(buffer.Array,0,packet.Count));
         string kind=(string)value["event"];
         if(kind!="ready"&&kind!="sync")return;
         Status("实时在线");
         incoming=socket.ReceiveAsync(buffer,token);
       }else if(DateTime.UtcNow<probe&&revision==FriendUnlock.Revision&&ack.Count==0)continue;
       await Check(http,info,signer,token);
       probe=DateTime.UtcNow.AddSeconds(30);
     }
   }
 }
 async Task Watch(){
   CancellationToken token=lifetime.Token;
   int retry=3;
   bool initialized=false;
   while(!token.IsCancellationRequested){
     int pause=3;
     try{
       if(interactive&&!initialized){NativeMail.Start();initialized=true;}
       var info=Read();
       if(info!=null){
         using(var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=info.server.StartsWith("https:")}))
         using(var key=DevicePackets.Import(info.key))
         using(var signer=new ECDsaCng(key)){
           signer.HashAlgorithm=CngAlgorithm.Sha256;
           client.MaxResponseContentBufferSize=524288;
           client.Timeout=TimeSpan.FromSeconds(8);
           using(var health=await client.GetAsync(info.server+"/healthz",token)){
             health.EnsureSuccessStatusCode();
             var status=json.Deserialize<Map>(await health.Content.ReadAsStringAsync());
             if((string)status["service"]!="pactlock"||(int)status["protocol"]!=2)throw new InvalidDataException();
           }
           await Check(client,info,signer,token);
           retry=3;Status("自动同步");
           try{await Subscribe(client,info,signer,token);}
           catch(Exception e){
             if(token.IsCancellationRequested)return;
             // HTTPS already works. A network that blocks WebSocket upgrades
             // still gets periodic delivery while we retry the subscription.
             System.Diagnostics.Trace.TraceWarning("PactLock live channel: {0}",e.GetType().Name);
           }
           Status("自动同步");
         }
       }
     }catch(Exception error){
       if(token.IsCancellationRequested)return;
       Status(!initialized?"无法读取资料":error is MailException?error.Message:"自动重连中");
       System.Diagnostics.Trace.TraceWarning("PactLock synchronization: {0}",error.GetType().Name);
       pause=retry;retry=Math.Min(30,retry*2);
     }
     try{await Task.Delay(pause*1000,token);}catch(OperationCanceledException){return;}
   }
 }
 public void Dispose(){lifetime.Cancel();}
}
