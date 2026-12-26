using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The Windows UI and tray share the v2 DPAPI profile. A contact is pinned
// locally before its proof leaves the computer. Profile writes are CAS, and
// application keys and recovery archives remain in the separate keeper vault.
sealed class NativeMail {
 static readonly object gate=new object();
 internal readonly DeviceProfile me;
 readonly Map root,data;
 internal Map Sent {get{return (Map)data["sent"];}}
 internal Map Incoming {get{return me.incoming;}}
 Map Contacts {get{return (Map)data["contacts"];}}
 internal Map Pending {get{return data["pending"] as Map;}}
 internal Map Intent {get{return data["intent"] as Map;}}
 internal Map[] Outbox {get{return ((IEnumerable)data["outbox"]).Cast<Map>().ToArray();}}
 internal static string Text(Map obj,string name){
   object value;
   return obj!=null&&obj.TryGetValue(name,out value)?value as string:null;
 }
 internal static long Number(Map obj,string name){
   object value;
   return obj!=null&&obj.TryGetValue(name,out value)&&(value is int||value is long)?Convert.ToInt64(value):0;
 }
 static bool Flag(Map obj,string name){object value;return obj!=null&&obj.TryGetValue(name,out value)&&true.Equals(value);}
 static void Require(bool condition){DevicePackets.Require(condition);}
 static Map Private(CngKey key,bool dh){
   var blob=key.Export(CngKeyBlobFormat.EccPrivateBlob);
   try{
     Require(blob.Length==104);
     var value=new Map{{"kty","EC"},{"crv","P-256"},{"ext",true},{"key_ops",new[]{dh?"deriveBits":"sign"}}};
     int offset=8;
     foreach(var part in new[]{"x","y","d"}){
       var chunk=new byte[32];Buffer.BlockCopy(blob,offset,chunk,0,32);
       try{value[part]=DevicePackets.Url64(chunk);}finally{Array.Clear(chunk,0,chunk.Length);}
       offset+=32;
     }
     return value;
   }finally{Array.Clear(blob,0,blob.Length);}
 }
 static Map Create(){
   using(var key=new ECDsaCng(256))
   using(var dh=new ECDiffieHellmanCng(256)){
     return new Map{{"version",0},{"signing",DevicePackets.Export(key.Key)},{"agreement",DevicePackets.Export(dh.Key)},
       {"key",Private(key.Key,false)},{"dh",Private(dh.Key,true)},
       {"data",new Map{{"endpoint","public"},{"enabled",true},{"contacts",new Map()},{"incoming",new Map()},
        {"seen",new Map()},{"custody",new Map()}}}};
   }
 }
 static void Normalize(Map data){
   foreach(string k in new[]{"sent","managed","announced","grants"})if(!data.ContainsKey(k))data[k]=new Map();
   foreach(string k in new[]{"pending","intent"})if(!data.ContainsKey(k))data[k]=null;
   foreach(string k in new[]{"ack","outbox"})if(!data.ContainsKey(k))data[k]=new object[0];
 }
 NativeMail(Map record){
   root=record;data=(Map)record["data"];
   Normalize(data);
   me=DeviceProfile.Parse(record);
 }
 static Map Read(){
   byte[] bytes=DeviceVault.Load();
   try{return DevicePackets.Json().Deserialize<Map>(DevicePackets.Utf.GetString(bytes));}
   finally{Array.Clear(bytes,0,bytes.Length);}
 }
 internal static NativeMail View(){
   lock(gate){
     if(!DeviceVault.Exists)return null;
     return new NativeMail(Read());
   }
 }
 internal static NativeMail Edit(Action<NativeMail> change){
   lock(gate){
     var root=Read()??Create();
     int version=(int)root["version"];
     string before=version==0?null:DevicePackets.Json().Serialize(root);
     var data=(Map)root["data"];
     if(!data.ContainsKey("endpoint")||(string)data["endpoint"]!="public"){
       data["endpoint"]="public";data["pending"]=null;data["intent"]=null;
     }
     data["enabled"]=true;
     var state=new NativeMail(root);
     change(state);
     if(before!=DevicePackets.Json().Serialize(root)){
       root["version"]=checked(version+1);
       byte[] bytes=DevicePackets.Utf.GetBytes(version+"\n"+DevicePackets.Json().Serialize(root));
       try{
         if(!DeviceVault.Save(bytes))throw new IOException("本机资料已更新，请重新打开当前委托。");
       }finally{Array.Clear(bytes,0,bytes.Length);}
     }
     return new NativeMail(root);
   }
 }
 internal static NativeMail Start(){
   return Edit(s=>{
     using(var k=DevicePackets.Import(s.me.key))
     using(var dh=DevicePackets.Import(s.me.dh,true))
       Require(DevicePackets.Export(k)==s.me.signing&&DevicePackets.Export(dh)==s.me.agreement);
     var current=new HashSet<string>(DeviceVault.Drafts().Split('\n'));
     foreach(Map entry in s.Sent.Values){
       string raw=Text(entry,"raw");
       if(!Waiting(entry)||raw==null||!raw.StartsWith("Pact1-request|",StringComparison.Ordinal))continue;
       Pact p=Parse(raw);
       if(!current.Contains(p.id)&&p.label!="PactLock 配对测试")s.Withdraw(Text(entry,"id"));
     }
   });
 }
 internal static string ParseCode(string code){
   string value=Regex.Replace((code??"").TrimStart('\uFEFF').ToUpperInvariant(),@"[\s-]","");
   if(value.StartsWith("PACTLOCK:2:",StringComparison.Ordinal))value=value.Substring(11);
   if(!Regex.IsMatch(value,@"\A[A-HJ-NP-Z2-9]{12}\z"))throw new InvalidDataException("请输入 12 位配对码或选择 PactLock 二维码。");
   return value;
 }
 internal static string Code(){
   const string alphabet="ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
   return new string(DevicePackets.Random(12).Select(x=>alphabet[x&31]).ToArray());
 }
 internal static string Digest(string code){return DevicePackets.Hash("PactLock/v2/code\n"+ParseCode(code));}
 internal static string Label(string value,string peer){
   string name=Regex.Replace(value??"",@"[\p{Cc}\p{Cf}]","").Trim();
   if(name.Length>32)name=name.Substring(0,32).TrimEnd();
   return name.Length==0?"设备 "+peer.Substring(0,8):name;
 }
 internal void Begin(string digest,string code,long expires){
   Require(Pending==null&&expires>DevicePackets.Now&&(code==null||Digest(code)==digest));
   var intent=new Map{{"owner",code!=null},{"digest",digest},{"expires",expires}};
   if(code!=null)intent["code"]=code;
   data["intent"]=intent;
 }
 static byte[] Binding(Map link,string id){
   return DevicePackets.Utf.GetBytes(String.Join("\n","PactLock/v2/bind",link["id"],link["owner"],link["guest"],link["invitation"],id));
 }
 static void Verify(string point,Map link,string who,string proof){
   using(var key=DevicePackets.Public(point,false))
   using(var verifier=new ECDsaCng(key)){
     verifier.HashAlgorithm=CngAlgorithm.Sha256;
     if(proof!=null)Require(verifier.VerifyData(Binding(link,who),DevicePackets.Decode(proof,64)));
   }
 }
 internal string Approve(string link,string fingerprint,string alias){
   Map row=Pending;
   Require(row!=null&&Text(row,"id")==link&&Text(row,"fingerprint")==fingerprint&&
     !Flag(row,"confirmed")&&Number(row,"deadline")>DevicePackets.Now&&Text(row,"invitation")==Text(Intent,"digest"));
   var pin=new Map(row);pin["alias"]=Label(alias,Text(row,"peer"));
   Contacts[link]=pin;
   using(var k=DevicePackets.Import(me.key))
   using(var signer=new ECDsaCng(k)){
     signer.HashAlgorithm=CngAlgorithm.Sha256;
     return DevicePackets.Url64(signer.SignData(Binding(row,me.id)));
   }
 }
 internal void Rename(string link,string alias){((Map)Contacts[link])["alias"]=Label(alias,me.contacts[link].peer);}
 internal void Remove(string link){
   if(link==null||Text(Pending,"id")==link){data["pending"]=null;data["intent"]=null;}
   if(link==null)return;
   Contacts.Remove(link);
   data["outbox"]=Outbox.Where(x=>Text(x,"link")!=link).ToArray();
   foreach(string id in Incoming.Keys.ToArray())if(Text((Map)Incoming[id],"link")==link)Incoming.Remove(id);
   foreach(Map row in Sent.Values)if(Text(row,"link")==link&&Waiting(row))row["state"]="revoked";
 }
 internal void Bindings(IEnumerable links){
   var known=new HashSet<string>();Map next=null;
   var intent=Intent;
   foreach(Map wire in links){
     string id=Text(wire,"id"),owner=Text(wire,"owner"),guest=Text(wire,"guest"),inv=Text(wire,"invitation");
     string sign=Text(wire,"signing"),dh=Text(wire,"agreement");
     bool own=owner==me.id;
     bool match=intent!=null&&Text(intent,"digest")==inv&&Flag(intent,"owner")==own;
     if(!Contacts.ContainsKey(id)&&!match)continue;
     Require(known.Add(id)&&known.Count<=32&&DevicePackets.HexId(id)&&Regex.IsMatch(inv,@"\A[a-f0-9]{64}\z")&&
       owner!=guest&&(own||guest==me.id)&&sign!=dh);
     string peer=own?guest:owner;
     Require(peer==DevicePackets.Identity(sign,dh));
     using(var key=DevicePackets.Public(dh,true)){}
     string a=Text(wire,own?"owner_proof":"guest_proof"),b=Text(wire,own?"guest_proof":"owner_proof");
     Verify(me.signing,wire,me.id,a);
     Verify(sign,wire,peer,b);
     bool active=a!=null&&b!=null;
     Require(wire["active"] is bool&&Flag(wire,"active")==active);
     var pin=Contacts.ContainsKey(id)?(Map)Contacts[id]:null;
     if(pin!=null)Require(Text(pin,"peer")==peer&&Text(pin,"invitation")==inv&&Text(pin,"owner")==owner&&
       Text(pin,"guest")==guest&&Text(pin,"signing")==sign&&Text(pin,"agreement")==dh);
     string mark=DevicePackets.Hash(String.Join("\n","PactLock/v2/pair",id,owner,guest,inv)).Substring(0,16).ToUpperInvariant();
     var row=new Map{{"id",id},{"owner",owner},{"guest",guest},{"invitation",inv},{"peer",peer},
       {"signing",sign},{"agreement",dh},{"active",active},{"confirmed",a!=null},{"otherConfirmed",b!=null},
       {"deadline",Number(wire,"deadline")},{"fingerprint",mark}};
     if(active){
       if(pin==null)continue;
       row["alias"]=Text(pin,"alias");
       Contacts[id]=row;
       if(match)data["intent"]=null;
     }else if(match&&Number(row,"deadline")>DevicePackets.Now&&(a==null||pin!=null)){
       Require(next==null);
       next=row;
       data["intent"]=new Map{{"digest",inv},{"owner",own},{"expires",row["deadline"]}};
     }
   }
   foreach(string id in Contacts.Keys.ToArray())if(!known.Contains(id))Remove(id);
   if(next==null&&Pending!=null&&Text(Intent,"digest")==Text(Pending,"invitation")||Number(Intent,"expires")<=DevicePackets.Now)
     data["intent"]=null;
   data["pending"]=next;
 }
 internal static Pact Parse(string raw){
   Require(!String.IsNullOrEmpty(raw)&&raw.Length<=2048);
   if(raw.StartsWith("Pact1-unlock|",StringComparison.Ordinal))return FriendUnlock.Description(raw,true);
   var f=raw.Split('|');
   Require(f.Length==3&&f[0]=="Pact1-request"&&DevicePackets.PactId(f[1]));
   string label=DevicePackets.Utf.GetString(Convert.FromBase64String(f[2]));
   Require(label.Length>0&&label.Length<=255&&label==Path.GetFileName(label)&&
     !Regex.IsMatch(label,@"[\p{Cc}\p{Cf}]"));
   var p=new Pact{id=f[1],label=label};
   Require(p.Request(false)==raw);
   return p;
 }
 internal static bool Waiting(Map item){return Text(item,"state")=="queued"||Text(item,"state")=="waiting";}
 internal Map Latest(string raw){
   return Sent.Values.Cast<Map>().Where(i=>Text(i,"raw")==raw)
     .OrderBy(i=>Waiting(i)||Text(i,"state")=="accepted").ThenBy(i=>Number(i,"expires")).LastOrDefault();
 }
 internal IEnumerable<PairedContact> Eligible(Pact p){
   object pin;
   if(!me.custody.TryGetValue(p.id,out pin))return me.contacts.Values;
   return me.contacts.Values.Where(c=>me.IsKeeper(p,c));
 }
 Map Enqueue(PairedContact c,Map message){
   using(var key=DevicePackets.Import(me.key))
   using(var signer=new ECDsaCng(key)){
     signer.HashAlgorithm=CngAlgorithm.Sha256;
     var packet=DevicePackets.Protect(me,c,signer,message);
     data["outbox"]=Outbox.Concat(new[]{packet}).ToArray();
     return packet;
   }
 }
 internal void Send(Pact pact,bool release,string link){
   string raw=pact.Request(release);
   var last=Latest(raw);
   Require(!Waiting(last)&&Text(last,"state")!="accepted");
   if(!pact.IsTrial){
     if(release)pact.RequireCurrent();
     else DeviceVault.RequirePending(pact);
   }
   var contact=Eligible(pact).Single(c=>c.id==link);
   var packet=Enqueue(contact,new Map{{"type","request"},{"raw",raw}});
   string id=(string)packet["id"];
   Sent[id]=new Map{{"id",id},{"link",link},{"raw",raw},{"expires",packet["expires"]},
     {"state","queued"},{"alias",contact.alias}};
 }
 internal void WithdrawDraft(Pact p){
   // A receipt can arrive while the cancellation prompt is on screen.
   // Reconstruct only the original public request, even after acceptance.
   string raw=new Pact{id=p.id,label=p.label}.Request(false);
   foreach(Map item in Sent.Values)
     if(Waiting(item)&&Text(item,"raw")==raw)Withdraw(Text(item,"id"));
 }
 internal void Withdraw(string id){
   var item=(Map)Sent[id];
   Require(Waiting(item));
   item["state"]="withdrawn";
   data["outbox"]=Outbox.Where(x=>Text(x,"id")!=id).ToArray();
 }
 internal void SentPacket(string id){
   data["outbox"]=Outbox.Where(x=>Text(x,"id")!=id).ToArray();
   if(Sent.ContainsKey(id)&&Text((Map)Sent[id],"state")=="queued")((Map)Sent[id])["state"]="waiting";
 }
 internal IEnumerable<Map> Requests(FriendUnlock.View[] held){
   return Incoming.Values.Cast<Map>().Where(x=>!x.ContainsKey("done")&&Number(x,"expires")>DevicePackets.Now&&
     me.contacts.ContainsKey(Text(x,"link"))&&!held.Any(k=>k.link==Text(x,"link")&&k.raw==Text(x,"raw")&&
     (k.phase=="queued"||k.phase=="sent"||k.phase=="released")));
 }
 internal void Respond(string request,bool accept,string keyFile=null){
   var row=(Map)Incoming[request];
   string link=Text(row,"link");
   var c=me.contacts[link];
   Require(!row.ContainsKey("done")&&Number(row,"expires")>DevicePackets.Now&&Text(row,"id")==request);
   var p=Parse(Text(row,"raw"));
   var body=new Map{{"type",accept?"response":"deny"},{"ref",request}};
   if(accept){
     string reply;
     if(p.pub==null){
       reply=FriendUnlock.AcceptInvitation(p,c,request,keyFile);
       p.VerifyPaired(reply);
     }else{
       var current=FriendUnlock.List().SingleOrDefault(x=>x.link==link&&x.raw==p.Request(true));
       if(current!=null&&current.label==League.Title&&current.phase=="waiting"&&!current.hasRecovery)
         throw new InvalidDataException("请先关联本次委托的恢复包，再同意解锁。");
       if(current!=null&&(current.phase=="locked"||current.hasRecovery&&current.phase=="waiting")){
         // Forward the complete, signed archive whenever the lock needs one.
         if(current.needsRecovery)throw new InvalidDataException("请先关联本次委托的恢复包。");
         if(current.hasRecovery)FriendUnlock.GiveSigned(current,null);
         else FriendUnlock.Give(link,p.id);
         row["done"]="accepted";
         return;
       }
       if(keyFile==null)reply=FriendUnlock.Reply(link,request);
       else{
         string secret;
         var file=Pact.FriendText(keyFile,out secret);
         Require(file.Request(true)==p.Request(true));
         reply=p.Sign(secret,true);
       }
       p.VerifyText(reply,true);
     }
     body.Add("raw",reply);
   }
   row["reply"]=Enqueue(c,body)["id"];
   row["done"]=accept?"accepted":"denied";
   if(accept&&p.label=="PactLock 配对测试")row["testAt"]=DevicePackets.Now;
 }
 internal bool Receive(PairedContact c,Map packet,Map body){
   string type=Text(body,"type"),id=Text(packet,"id"),raw=Text(body,"raw");
   Require(DevicePackets.HexId(id)&&Text(packet,"link")==c.id);
   if(type=="request"){
     Require(body.Count==2&&raw!=null);
     Parse(raw);
     Incoming[id]=new Map{{"id",id},{"link",c.id},{"raw",raw},{"expires",packet["expires"]}};
     return true;
   }
   string target=Text(body,"ref");
   Require(DevicePackets.HexId(target)&&(type=="deny"&&body.Count==2||
     type=="response"&&body.Count==3&&raw!=null&&raw.Length<=1024));
   if(!Sent.ContainsKey(target))return false;
   var item=(Map)Sent[target];
   if(Text(item,"link")!=c.id||!Waiting(item)||Number(item,"expires")<=DevicePackets.Now)return false;
   var pact=Parse(Text(item,"raw"));
   if(!Eligible(pact).Any(peer=>peer.id==c.id))return false;
   if(type=="deny"){item["state"]="denied";return true;}
   if(pact.pub==null){
     if(pact.label!="PactLock 配对测试"&&!DeviceVault.Drafts().Split('\n').Contains(pact.id)){
       item["state"]="withdrawn";return false;
     }
     var fields=pact.VerifyPaired(raw);
     Require(!me.custody.ContainsKey(pact.id));
     me.custody[pact.id]=new Map{{"peer",c.peer},{"pub",fields[2]}};
   }else pact.VerifyText(raw,true);
   item["state"]="accepted";item["reply"]=raw;
   return true;
 }
 internal string[] Ack {get{return ((IEnumerable)data["ack"]).Cast<string>().Take(64).ToArray();}}
 internal void ForgetAcks(string[] delivered){
   data["ack"]=((IEnumerable)data["ack"]).Cast<string>().Except(delivered).ToArray();
 }
 internal void Remember(Map packet){
   string id=Text(packet,"id");
   Require(DevicePackets.HexId(id));
   if(!me.seen.ContainsKey(id)){
     long expires=Number(packet,"expires"),now=DevicePackets.Now;
     me.seen[id]=expires>now&&expires<=now+30*86400+120?expires+120:now+31*86400;
   }
   data["ack"]=((IEnumerable)data["ack"]).Cast<string>().Union(new[]{id}).ToArray();
 }
 internal void Prune(){
   long now=DevicePackets.Now;
   foreach(string id in me.seen.Keys.ToArray())if(Convert.ToInt64(me.seen[id])<=now)me.seen.Remove(id);
   foreach(var table in new[]{Incoming,Sent})foreach(string id in table.Keys.ToArray()){
     Map row=(Map)table[id];
     long expiry=Number(row,"expires");
     if(expiry>now)continue;
     if(Waiting(row))row["state"]="expired";
     if(table==Incoming||expiry<now-7*86400)table.Remove(id);
   }
   data["outbox"]=Outbox.Where(x=>Number(x,"expires")>now).ToArray();
 }
}
