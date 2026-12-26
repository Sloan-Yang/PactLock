using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The same authenticated v2 envelope as android/ui/device.js. Windows can therefore
// receive a signed grant in the tray without an open browser or a new service.
static class DevicePackets {
 internal static readonly UTF8Encoding Utf=new UTF8Encoding(false,true);
 internal static long Now {get{return DateTimeOffset.UtcNow.ToUnixTimeSeconds();}}
 internal static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=DeviceVault.Limit,RecursionLimit=20};}
 internal static void Require(bool ok){if(!ok)throw new InvalidDataException("设备或消息校验未通过。");}
 internal static bool HexId(string id){
   return id!=null&&Regex.IsMatch(id,@"\A[a-f0-9]{32}\z");
 }
 internal static bool PactId(string id){
   // Windows file identities include upper-case volume and file-index hex.
   return id!=null&&Regex.IsMatch(id,@"\A[a-fA-F0-9]{56}\z");
 }
 internal static string Hex(byte[] bytes){return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();}
 internal static string Hash(string value){
   using(var sha=SHA256.Create())return Hex(sha.ComputeHash(Utf.GetBytes(value)));
 }
 internal static string Identity(string signing,string agreement){return Hash("PactLock/v2/device\n"+signing+"\n"+agreement);}
 internal static string Url64(byte[] bytes){return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');}
 internal static byte[] Decode(string text,int size=0){
   Require(text!=null&&text.Length>0&&text.Length<=8192);
   byte[] bytes=Convert.FromBase64String(text.Replace('-','+').Replace('_','/').PadRight((text.Length+3)/4*4,'='));
   Require((size==0||bytes.Length==size)&&Url64(bytes)==text);
   return bytes;
 }
 internal static byte[] Random(int length){
   byte[] bytes=new byte[length];
   using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
   return bytes;
 }
 internal static CngKey Import(Map jwk,bool dh=false){
   Require((string)jwk["kty"]=="EC"&&(string)jwk["crv"]=="P-256");
   byte[] blob=new byte[104];
   Encoding.ASCII.GetBytes(dh?"ECK2":"ECS2").CopyTo(blob,0);blob[4]=32;
   try{
     int offset=8;
     foreach(string name in new[]{"x","y","d"}){
       byte[] bytes=Decode((string)jwk[name],32);
       bytes.CopyTo(blob,offset);Array.Clear(bytes,0,32);offset+=32;
     }
     return CngKey.Import(blob,CngKeyBlobFormat.EccPrivateBlob);
   }finally{Array.Clear(blob,0,blob.Length);}
 }
 internal static CngKey Public(string text,bool dh){
   byte[] xy=Decode(text,65),blob=new byte[72];
   Require(xy[0]==4);
   Encoding.ASCII.GetBytes(dh?"ECK1":"ECS1").CopyTo(blob,0);blob[4]=32;
   Buffer.BlockCopy(xy,1,blob,8,64);
   return CngKey.Import(blob,CngKeyBlobFormat.EccPublicBlob);
 }
 internal static string Export(CngKey key){
   byte[] blob=key.Export(CngKeyBlobFormat.EccPublicBlob),xy=new byte[65];
   Require(blob.Length==72);xy[0]=4;Buffer.BlockCopy(blob,8,xy,1,64);
   return Url64(xy);
 }
 static byte[] SessionKey(ECDiffieHellmanCng local,string peer,byte[] iv,string header){
   // RFC 5869, SHA-256. CNG performs extract directly on the P-256
   // agreement. We need exactly one expansion block for AES-256-GCM.
   local.KeyDerivationFunction=ECDiffieHellmanKeyDerivationFunction.Hmac;
   local.HashAlgorithm=CngAlgorithm.Sha256;
   local.HmacKey=iv;
   using(CngKey remote=Public(peer,true)){
     byte[] prk=local.DeriveKeyMaterial(remote);
     try{using(var mac=new HMACSHA256(prk))return mac.ComputeHash(Utf.GetBytes(header+"\x01"));}
     finally{Array.Clear(prk,0,prk.Length);}
   }
 }
 static string Header(Map p,string sender){
   return String.Join("\n","PactLock/v2/seal",p["link"],p["id"],sender,p["to"],p["ephemeral"],p["iv"],
      Convert.ToInt64(p["expires"],CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
 }
 internal static Map Seal(DeviceProfile me,PairedContact contact,ECDsaCng signer,string type,string raw,string policy=null){
   Require(type=="grant"||type=="locked"||type=="released");
   Require(raw.StartsWith(type=="grant"?"Pact1-release|":"Pact1-unlock|",StringComparison.Ordinal)&&raw.Length<=2048);
   var data=new Map{{"type",type},{"raw",raw}};
   if(policy!=null){
     Require(type=="locked"&&HexDigest(policy));
     data.Add("policy",policy);
   }
   return Protect(me,contact,signer,data);
 }
 internal static Map SealReady(DeviceProfile me,PairedContact contact,ECDsaCng signer,string raw,string reference){
   Require(HexId(reference)&&raw.StartsWith("Pact1-unlock|",StringComparison.Ordinal)&&raw.Length<=2048);
   return Protect(me,contact,signer,new Map{{"type","unlock-ready"},{"raw",raw},{"ref",reference}});
 }
 internal static bool HexDigest(string text){return text!=null&&Regex.IsMatch(text,@"\A[0-9A-F]{64}\z");}
 internal static Map SealRecovery(DeviceProfile me,PairedContact contact,ECDsaCng signer,Map part){
   RecoveryParts.Validate(part);
   return Protect(me,contact,signer,part);
 }
 internal static Map RequestRecovery(DeviceProfile me,PairedContact contact,ECDsaCng signer,string proof,string binding,long serial){
   var data=new Map{{"type",RecoveryParts.RequestKind},{"raw",proof},{"policy",binding},{"serial",serial}};
   RecoveryParts.ValidateRequest(data);
   return Protect(me,contact,signer,data);
 }
 internal static Map SealPolicy(DeviceProfile me,PairedContact contact,ECDsaCng signer,Map data){
   PolicyWire.Validate(data);
   return Protect(me,contact,signer,data);
 }
 internal static Map Protect(DeviceProfile me,PairedContact contact,ECDsaCng signer,Map body){
   byte[] iv=Random(12);
   using(var local=new ECDiffieHellmanCng(256)){
     var packet=new Map{{"link",contact.id},{"id",Hex(Random(16))},{"to",contact.peer},
       {"ephemeral",Export(local.Key)},{"iv",Url64(iv)},{"expires",Now+7*86400}};
     string header=Header(packet,me.id);
     byte[] data=Utf.GetBytes(Json().Serialize(body));
     Require(data.Length<=6128);
     byte[] key=SessionKey(local,contact.agreement,iv,header);
     try{
       packet["box"]=Url64(Gcm.Transform(true,key,iv,Utf.GetBytes(header),data));
       packet["signature"]=Url64(signer.SignData(Utf.GetBytes(header+"\n"+packet["box"])));
       return packet;
     }finally{Array.Clear(key,0,key.Length);}
   }
 }
 internal static Map Open(DeviceProfile me,PairedContact contact,Map row){
   var packet=(Map)row["packet"];
   string sender=(string)row["sender"],box=(string)packet["box"];
   long expires=Convert.ToInt64(packet["expires"],CultureInfo.InvariantCulture);
   Require(sender==contact.peer&&(string)packet["link"]==contact.id&&(string)packet["to"]==me.id&&
     HexId((string)packet["id"])&&expires>Now&&expires<=Now+30*86400+120&&box.Length<=8192);
   string header=Header(packet,sender);
   using(var pub=Public(contact.signing,false))
   using(var verify=new ECDsaCng(pub)){
     verify.HashAlgorithm=CngAlgorithm.Sha256;
     Require(verify.VerifyData(Utf.GetBytes(header+"\n"+box),Decode((string)packet["signature"],64)));
   }
   byte[] iv=Decode((string)packet["iv"],12);
   using(var priv=Import(me.dh,true))
   using(var local=new ECDiffieHellmanCng(priv)){
     byte[] key=SessionKey(local,(string)packet["ephemeral"],iv,header);
     try{
       byte[] plain=Gcm.Transform(false,key,iv,Utf.GetBytes(header),Decode(box));
       return Json().Deserialize<Map>(Utf.GetString(plain));
     }finally{Array.Clear(key,0,key.Length);}
   }
 }
 // .NET Framework 4.8 has no managed AesGcm. Use the OS authenticated
 // cipher directly, in one shot, with a 96-bit nonce and 128-bit tag.
 static class Gcm {
   [StructLayout(LayoutKind.Sequential)]
   struct Auth {
     public int size,version;
     public IntPtr nonce;public int nonceSize;
     public IntPtr aad;public int aadSize;
     public IntPtr tag;public int tagSize;
     public IntPtr mac;public int macSize,used;
     public ulong total;public int flags;
   }
   [DllImport("bcrypt.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
   static extern int BCryptOpenAlgorithmProvider(out IntPtr algorithm,string name,string provider,int flags);
   [DllImport("bcrypt.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
   static extern int BCryptSetProperty(IntPtr algorithm,string name,byte[] value,int size,int flags);
   [DllImport("bcrypt.dll")]
   static extern int BCryptGenerateSymmetricKey(IntPtr algorithm,out IntPtr key,IntPtr space,int length,byte[] data,int size,int flags);
   [DllImport("bcrypt.dll")]
   static extern int BCryptEncrypt(IntPtr key,byte[] input,int length,ref Auth auth,IntPtr iv,int ivSize,[Out]byte[] output,int size,out int written,int flags);
   [DllImport("bcrypt.dll")]
   static extern int BCryptDecrypt(IntPtr key,byte[] input,int length,ref Auth auth,IntPtr iv,int ivSize,[Out]byte[] output,int size,out int written,int flags);
   [DllImport("bcrypt.dll")]static extern int BCryptDestroyKey(IntPtr value);
   [DllImport("bcrypt.dll")]static extern int BCryptCloseAlgorithmProvider(IntPtr algorithm,int flags);
   static void Check(int status){if(status!=0)throw new CryptographicException(status);}
   internal static byte[] Transform(bool encrypt,byte[] secret,byte[] iv,byte[] aad,byte[] input){
     int size=input.Length-(encrypt?0:16),written;
     Require(size>0&&iv.Length==12&&secret.Length==32);
     byte[] output=new byte[size+(encrypt?16:0)],tag=new byte[16];
     if(!encrypt)Buffer.BlockCopy(input,size,tag,0,16);
     var nonce=GCHandle.Alloc(iv,GCHandleType.Pinned);
     var extra=GCHandle.Alloc(aad,GCHandleType.Pinned);
     var proof=GCHandle.Alloc(tag,GCHandleType.Pinned);
     IntPtr algorithm=IntPtr.Zero,key=IntPtr.Zero;
     try{
       Check(BCryptOpenAlgorithmProvider(out algorithm,"AES",null,0));
       byte[] mode=Encoding.Unicode.GetBytes("ChainingModeGCM\0");
       Check(BCryptSetProperty(algorithm,"ChainingMode",mode,mode.Length,0));
       Check(BCryptGenerateSymmetricKey(algorithm,out key,IntPtr.Zero,0,secret,secret.Length,0));
       var info=new Auth{size=Marshal.SizeOf(typeof(Auth)),version=1,
         nonce=nonce.AddrOfPinnedObject(),nonceSize=iv.Length,aad=extra.AddrOfPinnedObject(),aadSize=aad.Length,
         tag=proof.AddrOfPinnedObject(),tagSize=16};
       if(encrypt){
         Check(BCryptEncrypt(key,input,size,ref info,IntPtr.Zero,0,output,size,out written,0));
         Buffer.BlockCopy(tag,0,output,size,16);
       }else Check(BCryptDecrypt(key,input,size,ref info,IntPtr.Zero,0,output,size,out written,0));
       Require(written==size);
       return output;
     }finally{
       if(key!=IntPtr.Zero)BCryptDestroyKey(key);
       if(algorithm!=IntPtr.Zero)BCryptCloseAlgorithmProvider(algorithm,0);
       proof.Free();extra.Free();nonce.Free();
     }
   }
 }
}

sealed class PairedContact {
 internal string id,peer,alias,signing,agreement,owner,guest,invitation;
 internal bool Matches(Map row){
   return (bool)row["active"]&&(string)row["id"]==id&&(string)row["owner"]==owner&&
     (string)row["guest"]==guest&&(string)row["invitation"]==invitation&&
     (string)row["signing"]==signing&&(string)row["agreement"]==agreement;
 }
}

sealed class DeviceProfile {
 internal bool enabled;
 internal string server,id,signing,agreement;
#if PACT_LOCAL_FIXTURE
 internal const string Service="http://127.0.0.1:18761";
#else
 internal const string Service="https://api.sloan-yang.com";
#endif
 internal Map key,dh,custody,seen,incoming;
 internal Dictionary<string,PairedContact> contacts=new Dictionary<string,PairedContact>();
 internal static DeviceProfile Load(){
   if(!DeviceVault.Exists)return null;
   byte[] bytes=DeviceVault.Load();
   try{
     return Parse(DevicePackets.Json().Deserialize<Map>(DevicePackets.Utf.GetString(bytes)));
   }finally{Array.Clear(bytes,0,bytes.Length);}
 }
 internal static DeviceProfile Parse(Map root){
     var data=(Map)root["data"];
     string mode=(string)data["endpoint"];
     DevicePackets.Require(mode=="ssh"||mode=="public");
     var me=new DeviceProfile{
       enabled=true,server=Service,signing=(string)root["signing"],agreement=(string)root["agreement"],
       id=DevicePackets.Identity((string)root["signing"],(string)root["agreement"]),
       key=(Map)root["key"],dh=(Map)root["dh"],seen=(Map)data["seen"],
       custody=(Map)data["custody"],incoming=(Map)data["incoming"]
     };
     foreach(var pair in (Map)data["contacts"]){
       Map c=(Map)pair.Value;
       if(!(bool)c["active"])continue;
       var contact=new PairedContact{id=(string)c["id"],peer=(string)c["peer"],alias=(string)c["alias"],
         signing=(string)c["signing"],agreement=(string)c["agreement"],owner=(string)c["owner"],
         guest=(string)c["guest"],invitation=(string)c["invitation"]};
       DevicePackets.Require(pair.Key==contact.id&&DevicePackets.HexId(contact.id)&&
          contact.peer==DevicePackets.Identity(contact.signing,contact.agreement)&&
          ((contact.owner==me.id&&contact.guest==contact.peer)||(contact.owner==contact.peer&&contact.guest==me.id)));
       me.contacts.Add(pair.Key,contact);
     }
     return me;
 }
 internal bool IsKeeper(Pact pact,PairedContact contact){
   object item;
   if(!custody.TryGetValue(pact.id,out item))return false;
   var pin=(Map)item;
   return contact.peer==(string)pin["peer"]&&pact.pub==(string)pin["pub"];
 }
}
