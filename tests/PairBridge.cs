using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Short-lived, random loopback capability for the embedded page, its
// fixed DPAPI profile, display status and at most one verified reply.
// No URL, file name, command or executable is taken from a browser request.
sealed class PairBridge : IDisposable {
 readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);
 readonly string route="/"+Guid.NewGuid().ToString("N")+"/";
 readonly string host;
 readonly byte[] page;
 readonly Action<string> accept;
 readonly Action<string> display;
 readonly Action<string,string> backup,restore;
 volatile bool stopped;
 int clients,completing;
 internal string Url {get{return "http://"+host+route;}}
 internal PairBridge(string request,Action<string> onReply,Action<string> onDisplay,Action<string,string> onBackup=null,Action<string,string> onRestore=null){
   this.accept=onReply;
   this.display=onDisplay;
   this.backup=onBackup;
   this.restore=onRestore;
   using(var src=typeof(PairBridge).Assembly.GetManifestResourceStream("PactConnect"))
   using(var reader=new StreamReader(src,Encoding.UTF8)){
     const string slot="<meta name=\"pact-request\" content=\"\">";
     const string local="<meta name=\"pact-desktop\" content=\"\">";
     string html=reader.ReadToEnd().Replace(local,local.Replace("\"\"","\"windows\""));
     if(!html.Contains(slot))throw new InvalidDataException("连接页面版本不匹配。");
     // Only base64 text is interpolated into the markup.
     page=Encoding.UTF8.GetBytes(html.Replace(slot,slot.Replace("\"\"","\""+Convert.ToBase64String(Encoding.UTF8.GetBytes(request))+"\"")));
   }
   listener.Start(4);
   host="127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port;
   Task.Run((Action)Listen);
 }
 void Listen(){
   try{
     while(!stopped){
       var client=listener.AcceptTcpClient();
       if(Interlocked.Increment(ref clients)>4){
         Interlocked.Decrement(ref clients);client.Close();continue;
       }
       Task.Run(()=>{
         using(client)try{Serve(client);}
         catch(IOException){}catch(SocketException){}catch(ObjectDisposedException){}
         finally{Interlocked.Decrement(ref clients);}
       });
     }
   }catch(SocketException){}catch(ObjectDisposedException){}
 }
 void Serve(TcpClient client){
   client.ReceiveTimeout=client.SendTimeout=4000;
   var deadline=DateTime.UtcNow.AddSeconds(6);
   // Read buffering may prefetch the body even for a rejected request.
   // Write on the underlying socket, which is not seekable.
   var output=client.GetStream();
   using(var stream=new BufferedStream(output)){
     var header=new StringBuilder();
     int tail=0;
     while(tail!=0x0D0A0D0A){
       if(stopped||header.Length>=16384||DateTime.UtcNow>deadline)return;
       int c=stream.ReadByte();
       if(c<0||c>127||c==0)return;
       header.Append((char)c);tail=(tail<<8)|c;
     }
     var lines=header.ToString().Split(new[]{"\r\n"},StringSplitOptions.RemoveEmptyEntries);
     var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
     for(int i=1;i<lines.Length;i++){
       int at=lines[i].IndexOf(':');
       if(at<=0)return;
       string key=lines[i].Substring(0,at);
       if(headers.ContainsKey(key))return;
       headers.Add(key,lines[i].Substring(at+1).Trim());
     }
     string value;
     if(lines.Length==0||!headers.TryGetValue("Host",out value)||value!=host||headers.ContainsKey("Transfer-Encoding")){
       Respond(output,"403 Forbidden");return;
     }
     if(lines[0]=="GET "+route+" HTTP/1.1"){
       Respond(output,"200 OK",page);return;
     }
     if(lines[0]=="HEAD "+route+" HTTP/1.1"&&headers.TryGetValue("X-PactLock",out value)&&value=="status"){
       Respond(output,"204 No Content");return;
     }
     int size;string action;
     if(lines[0]!="POST "+route+" HTTP/1.1"||
        !headers.TryGetValue("Origin",out value)||value!="http://"+host||
        !headers.TryGetValue("X-PactLock",out action)||
        (action!="signed-reply"&&action!="pair-view"&&action!="profile-read"&&action!="profile-write"&&action!="drafts"&&
         action!="keeper-save"&&action!="keeper-list"&&action!="keeper-grant"&&action!="keeper-reply"&&action!="keeper-backup"&&action!="keeper-restore")||
        !headers.TryGetValue("Content-Length",out value)||!Int32.TryParse(value,out size)||size<1||
        size>(action=="profile-write"?DeviceVault.Limit:action=="keeper-save"?8192:1024)){
       Respond(output,"403 Forbidden");return;
     }
     byte[] data=new byte[size];
     for(int offset=0;offset<size;){
       int n=stream.Read(data,offset,size-offset);
       if(n<=0||stopped||DateTime.UtcNow>deadline)return;
       offset+=n;
     }
     if(action=="drafts"){
       try{Respond(output,"200 OK",Encoding.UTF8.GetBytes(DeviceVault.Drafts()));}
       catch(Exception){Respond(output,"400 Bad Request");}
       return;
     }
     if(action.StartsWith("keeper-",StringComparison.Ordinal)){
       try{
         if(stopped)throw new InvalidDataException();
         if(action=="keeper-list"){
           Respond(output,"200 OK",Encoding.UTF8.GetBytes(DevicePackets.Json().Serialize(FriendUnlock.List())),true);
           return;
         }
         string[] fields=DevicePackets.Utf.GetString(data).Split('\n');
         if(fields.Length!=2||!DevicePackets.HexId(fields[0]))throw new InvalidDataException();
         if(action=="keeper-save")FriendUnlock.Save(fields[0],fields[1]);
         else if(action=="keeper-reply"&&DevicePackets.HexId(fields[1])){
           Respond(output,"200 OK",Encoding.UTF8.GetBytes(FriendUnlock.Reply(fields[0],fields[1])));
           return;
         }
         else if(!DevicePackets.PactId(fields[1])||accept!=null)throw new InvalidDataException();
         else if(action=="keeper-grant")FriendUnlock.Give(fields[0],fields[1]);
         else if(action=="keeper-backup"&&backup!=null)backup(fields[0],fields[1]);
         else if(action=="keeper-restore"&&restore!=null)restore(fields[0],fields[1]);
         else throw new InvalidDataException();
         display("managed");
         Respond(output,"204 No Content");
       }catch(Exception){Respond(output,"400 Bad Request");}
       finally{Array.Clear(data,0,data.Length);}
       return;
     }
     if(action=="profile-read"||action=="profile-write"){
       if(stopped){Respond(output,"409 Conflict");return;}
       try{
         if(action=="profile-read"){
           byte[] bytes=DeviceVault.Load();
           try{Respond(output,"200 OK",bytes,true);}finally{Array.Clear(bytes,0,bytes.Length);}
         }else Respond(output,DeviceVault.Save(data)?"204 No Content":"409 Conflict");
       }catch(Exception){Respond(output,"400 Bad Request");}
       finally{Array.Clear(data,0,data.Length);}
       return;
     }
     // Display-only notifications never enter the signature handler.
     if(action=="pair-view"){
       string state=Encoding.ASCII.GetString(data);
       if(stopped||!(state=="connecting"||state=="bound"||state=="denied"||state=="notice"||state=="compare"||state=="paired"||state=="closed"||state=="error"||
           System.Text.RegularExpressions.Regex.IsMatch(state,@"\A[A-HJ-NP-Z2-9]{12}\z"))){
         Respond(output,"400 Bad Request");return;
       }
       try{display(state);}catch(Exception){Respond(output,"409 Conflict");return;}
       Respond(output,"204 No Content");return;
     }
     if(accept==null||stopped||Interlocked.CompareExchange(ref completing,1,0)!=0){
       Respond(output,"409 Conflict");return;
     }
     try{accept(new UTF8Encoding(false,true).GetString(data));}
     catch(Exception){Interlocked.Exchange(ref completing,0);Respond(output,"400 Bad Request");return;}
     Respond(output,"204 No Content");
   }
 }
 static void Respond(Stream output,string status,byte[] body=null,bool json=false){
   string headers="HTTP/1.1 "+status+"\r\nConnection: close\r\nCache-Control: no-store\r\n"+
     "Referrer-Policy: no-referrer\r\nX-Frame-Options: DENY\r\nX-Content-Type-Options: nosniff\r\n"+
     "Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; "+
     "connect-src 'self' wss://api.sloan-yang.com https://api.sloan-yang.com ws://127.0.0.1:18761 http://127.0.0.1:18761; img-src data: blob:; media-src blob:; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\n"+
     "Content-Type: "+(json?"application/json":"text/html")+"; charset=utf-8\r\nContent-Length: "+(body==null?0:body.Length)+"\r\n\r\n";
   byte[] bytes=Encoding.ASCII.GetBytes(headers);
   output.Write(bytes,0,bytes.Length);
   if(body!=null)output.Write(body,0,body.Length);
   output.Flush();
 }
 public void Dispose(){stopped=true;listener.Stop();}
}
