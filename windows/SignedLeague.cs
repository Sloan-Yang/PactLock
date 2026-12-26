using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// An external Windows signer issues two independent, fixed-scope handoffs.
// This reader never imports private material or runs programs from a handoff.
internal static partial class SignedLeague {
 internal const string LockName="PactLock League Signed 1", RecoveryName="PactLock League Recovery 2";
 internal const string PolicyOid="1.3.6.1.4.1.311.79.1";
 const int Max=524288;
 static readonly Encoding Utf8=new UTF8Encoding(false,true);
 internal static void Require(bool ok,string message){
   if(!ok)throw new InvalidDataException(message);
 }
 internal static string Digest(byte[] bytes){
   using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","");
 }
 static string Hash(string text){return Digest(Utf8.GetBytes(text));}
 static bool Hex(string x){return x!=null&&x.Length==64&&x.All(Uri.IsHexDigit)&&x.ToUpperInvariant()==x;}
 static byte[] Decode(string text,int limit){
   Require(!String.IsNullOrEmpty(text)&&text.Length<=4*((limit+2)/3),"签名包字段为空或过长。");
   byte[] raw;
   try{raw=Convert.FromBase64String(text);}
   catch(FormatException e){throw new InvalidDataException("签名包编码无效，请重新选择原文件。",e);}
   Require(raw.Length>0&&raw.Length<=limit&&Convert.ToBase64String(raw)==text,"数据无效或过大。");
   return raw;
 }
 internal static byte[] Read(string file,int limit=Max){
   using(var f=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
     Require(f.Length>0&&f.Length<=limit,"文件为空或超过大小限制。");
     using(var r=new BinaryReader(f)){
       byte[] b=r.ReadBytes((int)f.Length);
       Require(b.Length==f.Length,"文件读取不完整。");return b;
     }
   }
 }
 internal static void Write(string file,byte[] bytes){
   using(var s=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){s.Write(bytes,0,bytes.Length);s.Flush(true);}
 }
 internal static string ReadText(string file){return Utf8.GetString(Read(file));}
 static void CheckPact(Pact p){
   Require(p!=null&&!p.IsTrial&&p.label==League.Title&&p.id!=null&&p.id.Length==56&&p.id.All(Uri.IsHexDigit)
     &&!String.IsNullOrEmpty(p.pub)&&Decode(p.pub,72).Length==72,"仅支持有正式保管密钥的国服英雄联盟委托。");
 }
 // Independent policy ID for each delegation. Never replace the unsigned policy.
 internal static string Id(Pact p){
   CheckPact(p);
   string id=new Guid(Hash("PactLock/wdac/league/1|"+p.id+"|"+p.pub).Substring(0,32)).ToString("D");
   Require(id!=CopyPolicy.Id&&id!=Guid.Empty.ToString(),"策略编号冲突。");return id;
 }
 internal static string LocalTag(Pact p){
   string machine=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography","MachineGuid",null) as string;
   Guid g;
   Require(Guid.TryParse(machine,out g)&&g!=Guid.Empty,"无法确认设备标识。");
   // A same-device warning, not hardware attestation. Never export MachineGuid.
   return Hash("PactLock/wdac/device/1|"+Id(p)+"|"+g.ToString("D"));
 }
 internal static string Request(Pact p,string tag){
   Require(Hex(tag),"设备标识无效。");
   return "PactWD2|"+p.id+"|"+Id(p)+"|"+tag;
 }
 internal static string AcceptRequest(Pact p,string raw,string signerTag){
   var fields=raw.Split('|');
   Require(fields.Length==4&&Request(p,fields[3])==raw,"请求与这份保管密钥不匹配。");
   Require(Hex(signerTag)&&signerTag!=fields[3],"请在另一台 Windows 保管设备上签发。");
   return fields[3];
 }
 internal static void Certificate(X509Certificate2 cert,bool current){
   Require(cert!=null&&cert.PublicKey.Oid.Value=="1.2.840.113549.1.1.1","需要 RSA 代码签名证书。");
   Require(cert.SignatureAlgorithm.Value=="1.2.840.113549.1.1.11","此版本只支持 SHA256RSA 签发的策略证书。");
   using(var rsa=cert.GetRSAPublicKey()){
     Require(rsa!=null&&new[]{2048,3072,4096}.Contains(rsa.KeySize),"RSA 密钥长度须为 2048、3072 或 4096 位。");
   }
   Require(cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().Any(e=>e.EnhancedKeyUsages.Cast<Oid>()
     .Any(o=>o.Value=="1.3.6.1.5.5.7.3.3")),"缺少代码签名用途。");
   Require(!cert.Extensions.OfType<X509BasicConstraintsExtension>().Any(e=>e.CertificateAuthority),"请使用专用终端证书。");
   Require(!cert.Extensions.OfType<X509KeyUsageExtension>().Any(e=>(e.KeyUsages&X509KeyUsageFlags.DigitalSignature)==0),"证书不能用于签名。");
   if(current)Require(DateTime.Now>=cert.NotBefore&&DateTime.Now<=cert.NotAfter,"签名证书已过期或尚未生效。");
 }
 internal static void RequireSigningKey(X509Certificate2 cert){
   Certificate(cert,true);
   Require(cert.HasPrivateKey,"保管设备缺少策略签名私钥。");
   using(var key=cert.GetRSAPrivateKey()){
     var native=key as RSACng;
     var legacy=key as RSACryptoServiceProvider;
     Require((native!=null&&native.Key.ExportPolicy==CngExportPolicies.None)||
       (legacy!=null&&!legacy.CspKeyContainerInfo.Exportable),"请使用保管设备上的不可导出 RSA 私钥。");
   }
 }
 // This only rules out a local personal-store key. It cannot attest to
 // physical separation or discover undisclosed copies on other machines.
 internal static void RequireExternal(Bundle b,bool current=true){
   var signer=SignedCmsFor(b.Policy,b.Pin,current).SignerInfos[0].Certificate;
   foreach(var where in new[]{StoreLocation.CurrentUser,StoreLocation.LocalMachine}){
     using(var store=new X509Store(StoreName.My,where)){
       store.Open(OpenFlags.ReadOnly|OpenFlags.OpenExistingOnly);
       foreach(var cert in store.Certificates){
         if(cert.HasPrivateKey&&cert.GetPublicKey().SequenceEqual(signer.GetPublicKey()))
           throw new InvalidDataException("本机证书库持有相同的策略私钥。请在独立保管设备上重新签发。");
       }
     }
   }
 }
 // Certificate trust comes from the already paired Pact public key + separate
 // human fingerprint check, not from a random cert bundled with the CMS.
 static SignedCms SignedCmsFor(byte[] bytes,string pin,bool current){
   var cms=new SignedCms();
   cms.Decode(bytes);
   Require(!cms.Detached&&cms.ContentInfo.ContentType.Value==PolicyOid&&cms.SignerInfos.Count==1&&
     cms.ContentInfo.Content.Length>0&&cms.ContentInfo.Content.Length<=131072,"不是有效的单签名 WDAC 策略。");
   var signer=cms.SignerInfos[0];
   Require(signer.DigestAlgorithm.Value=="2.16.840.1.101.3.4.2.1"&&signer.Certificate!=null&&
     Digest(signer.Certificate.RawData)==pin,"签名摘要或保管证书不符。");
   Certificate(signer.Certificate,current);
   cms.CheckSignature(true);
   return cms;
 }
 internal static byte[] VerifyCms(byte[] bytes,string pin,bool current){
   return SignedCmsFor(bytes,pin,current).ContentInfo.Content;
 }
 internal sealed class Bundle {
   internal string Pin,PolicyId,Pair,Text,SignerTag;
   internal byte[] Policy,Xml;
   internal bool Recovery;
   internal Bundle Original;
 }
 [DllImport("crypt32.dll",SetLastError=true)]
 static extern bool CryptHashToBeSigned(IntPtr provider,uint encoding,byte[] der,uint size,[Out] byte[] hash,ref uint length);
 static byte[] UpdateSigner(X509Certificate2 cert){
   var der=cert.RawData;
   byte[] tbs=new byte[32];uint length=(uint)tbs.Length;
   Require(CryptHashToBeSigned(IntPtr.Zero,1,der,(uint)der.Length,tbs,ref length)&&length==32,
     "无法确认策略更新权限属于原保管证书。");
   return tbs;
 }
 // These fingerprints are reproduced by tests/SignLeague.ps1 from ConfigCI.
 // Compare the *actual signed binary*, not just the human-readable XML. Never
 // patch, re-sign, or install the normalized copy. Unknown compiler outputs fail.
 internal static void ValidateTemplate(byte[] payload,byte[] xml,string id,byte[] tbs,bool recovery){
   int size=recovery?776:1388, signer=recovery?132:428;
   string binary=recovery?"DEA62B3CC86ABDA753C8354A8DC00376ADE470A43594170D3D91EA4CD072E984":
     "F33495C98F4A2AEAE29EE3368447ED4A947D8046E07F7822963190BB73CE5646";
   string review=recovery?"91154C0937DC3EC4E55113D187425EF63E7147CF8AA2278E660BE65372C68D86":
     "016EE550B266A127C4AE067616F1B0CA542AA38DD9AE5ACC6DF02C4EC6923422";
   Require(tbs.Length==32,"策略更新证书摘要无效。");
   var guid=new Guid(id);
   var reference=new byte[size];
   Require(payload.Length==size||payload.Length==size+4,"无法识别此版本的 ConfigCI 策略。");
   Buffer.BlockCopy(payload,payload.Length-size,reference,0,size);
   Require(ExactPayload(payload,reference),"签名策略封装无效。");
   Action<int,byte[]> match=(slot,expected)=>{
     Require(reference.Skip(slot).Take(expected.Length).SequenceEqual(expected),"策略编号或更新证书不匹配。");
     Array.Clear(reference,slot,expected.Length);
   };
   foreach(int slot in recovery?new[]{4,700,716}:new[]{4,1272,1288})match(slot,guid.ToByteArray());
   match(signer,tbs);
   Require(Digest(reference)==binary,"签名内容和内置国服规则不一致。请核对两端的 PactLock 版本。");
   string source=Utf8.GetString(xml).Replace("\r\n","\n");
   string policy=guid.ToString("B").ToUpperInvariant(), cert=BitConverter.ToString(tbs).Replace("-","");
   Require(source.Contains(policy)&&source.Contains(cert)&&!source.Contains("{GUID}")&&
     Hash(source.Replace(policy,"{GUID}").Replace(cert,"TBS"))==review,"审阅用 XML 与内置模板不符。");
 }
 static string Pack(Pact p,string secret,string tag,string signerTag,string pin,string lockHash,string recoveryHash,bool recovery,byte[] xml,byte[] policy){
   string text=Request(p,tag)+"|"+pin+"|"+lockHash+"|"+recoveryHash+"|"+(recovery?"recovery":"lock")+
     "|"+Convert.ToBase64String(xml)+"|"+Convert.ToBase64String(policy)+"|"+signerTag;
   byte[] raw=Decode(secret,104);
   try{
     using(var k=CngKey.Import(raw,CngKeyBlobFormat.EccPrivateBlob))
     using(var e=new ECDsaCng(k)){e.HashAlgorithm=CngAlgorithm.Sha256;
       return text+"|"+Convert.ToBase64String(e.SignData(Utf8.GetBytes(text)));
     }
   }finally{Array.Clear(raw,0,raw.Length);}
 }
 internal static Bundle Parse(Pact p,string raw,string tag,bool recovery){
   Require(raw.Length<=Max&&raw.StartsWith(Request(p,tag)+"|",StringComparison.Ordinal),"策略包不属于本机或本次委托。");
   var a=raw.Split('|');
   Require(a.Length==12&&Hex(a[10])&&a[10]!=tag&&Hex(a[4])&&Hex(a[5])&&Hex(a[6])&&a[5]!=a[6]&&a[7]==(recovery?"recovery":"lock"),"策略包格式或用途不匹配。");
   byte[] sig=Decode(a[11],64);
   using(var key=CngKey.Import(Decode(p.pub,72),CngKeyBlobFormat.EccPublicBlob))
   using(var e=new ECDsaCng(key)){
     e.HashAlgorithm=CngAlgorithm.Sha256;
     Require(sig.Length==64&&e.VerifyData(Utf8.GetBytes(raw.Substring(0,raw.LastIndexOf('|'))),sig),"委托签名无效。");
   }
   var b=new Bundle{PolicyId=a[2],Pin=a[4],Pair=String.Join("|",a.Take(7))+"|"+a[10],SignerTag=a[10],Text=raw,Recovery=recovery,
     Policy=Decode(a[9],196608),Xml=Decode(a[8],98304)};
   Require(Digest(b.Policy)==a[recovery?6:5],"策略摘要不匹配。");
   var cms=SignedCmsFor(b.Policy,b.Pin,false);
   ValidateTemplate(cms.ContentInfo.Content,b.Xml,b.PolicyId,UpdateSigner(cms.SignerInfos[0].Certificate),recovery);
   return b;
 }
 // .NET Framework uses a DER OCTET STRING for an embedded non-data CMS type.
 // Both issuer and reader require the same minimal length encoding.
 static byte[] Encapsulate(byte[] compiled){
   int n=compiled.Length;
   byte[] header=n<128?new byte[]{4,(byte)n}:n<256?new byte[]{4,129,(byte)n}:
     n<65536?new byte[]{4,130,(byte)(n>>8),(byte)n}:new byte[]{4,131,(byte)(n>>16),(byte)(n>>8),(byte)n};
   return header.Concat(compiled).ToArray();
 }
 internal static bool ExactPayload(byte[] actual,byte[] compiled){
   return actual.SequenceEqual(compiled)||actual.SequenceEqual(Encapsulate(compiled));
 }
 internal static void Match(Bundle guard,Bundle recovery){
   Require(!guard.Recovery&&recovery.Recovery&&guard.Pair==recovery.Pair,"恢复包与原签名策略不配套。");
 }
 // Preserve a public copy of the signed v1 policy with its v2 recovery
 // package. If the owner's cache is lost, recovery still has the exact
 // comparison bytes. Never include the recovery bytes in the other direction.
 internal static string Archive(Bundle[] pair){
   Match(pair[0],pair[1]);
   string text="PactRestore2\n"+pair[1].Text+"\n"+pair[0].Text;
   Require(text.Length<=Max,"恢复包超过大小限制。");
   return text;
 }
 internal static Bundle OpenRestore(Pact p,string raw,string tag){
   string[] parts=raw.Split('\n');
   Require(raw.Length<=Max&&parts.Length==3&&parts[0]=="PactRestore2","请使用保管人保存的完整 .plrestore 文件。");
   var restore=Parse(p,parts[1],tag,true);
   restore.Original=Parse(p,parts[2],tag,false);
   Match(restore.Original,restore);
   restore.Text=raw;
   return restore;
 }
 internal static string Receipt(Pact p){return p.file+".wdac-guard";}
 internal static Dictionary<string,object> Lookup(Pact p,IList inventory){
   Require(inventory!=null,"无法获取 Windows 策略列表。");
   var id=new Guid(Id(p));
   Dictionary<string,object> found=null;
   foreach(object row in inventory){
     var data=row as Dictionary<string,object>;object raw;Guid candidate=Guid.Empty;
     Require(data!=null&&data.TryGetValue("PolicyID",out raw)&&Guid.TryParse(raw as string,out candidate),"Windows 策略编号不可读。");
     if(candidate!=id)continue;
     Require(found==null,"检测到重复策略，必须先由管理员核实。");
     found=data;
   }
   return found;
 }
 internal static void RequireRetired(Pact p,IList inventory){
   Require(Lookup(p,inventory)==null,"Windows 仍列出本次委托的策略编号。请保留原记录并核对签名防护。请核对本次委托的防护包与恢复包。");
 }
 static bool Flag(Dictionary<string,object> item,string key,bool expected){
   object val;return item.TryGetValue(key,out val)&&expected.Equals(val);
 }
 internal static void CheckInventory(Pact p,IList inventory,Bundle expected){
   var item=Lookup(p,inventory);
   Require(item!=null,"Windows 未列出本次委托的策略。请保留原记录，核对系统状态。");
   object name,baseId,version,rules=null;Guid guid=Guid.Empty;
   Require(expected!=null&&expected.PolicyId==Id(p)&&Flag(item,"IsSystemPolicy",false)&&
     item.TryGetValue("BasePolicyID",out baseId)&&Guid.TryParse(baseId as string,out guid)&&guid==new Guid(Id(p)),
     "不能确定这是本次委托的独立 PactLock 策略。");
   Require(item.TryGetValue("FriendlyName",out name)&&(expected.Recovery?RecoveryName:LockName).Equals(name)&&
     item.TryGetValue("VersionString",out version)&&(expected.Recovery?"2.0.0.0":"1.0.0.0").Equals(version)&&
     Flag(item,"IsSignedPolicy",true)&&Flag(item,"IsEnforced",true)&&
     Flag(item,"IsOnDisk",true)&&Flag(item,"IsAuthorized",true),"策略名称、版本、签名、执行或授权状态不匹配。");
   Require(item.TryGetValue("PolicyOptions",out rules)&&rules is IList,"Windows 未提供策略规则选项。");
   var options=(IList)rules;
   Require(options.Contains("Enabled:UMCI")&&!options.Contains("Enabled:Audit Mode")&&
     options.Contains("Enabled:Unsigned System Integrity Policy")==expected.Recovery,
     "Windows 策略执行模式或更新签名要求不匹配。");
 }
}
