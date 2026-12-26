using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

// The app only ever signs its two fixed rule sets. No process, PowerShell,
// downloaded executable, arbitrary XML, or unsigned policy on disk is involved.
// The reference tests reproduce both files with ConfigCI and SignTool.
internal static partial class SignedLeague {
 sealed class PolicyImage {
   internal byte[] Xml,Compiled,Envelope;
 }
 // Each compiled template consists of four constant sections emitted by
 // ConfigCI. A new policy contains the current GUID in three places and the
 // signing certificate TBS digest once. No signed bytes are edited or reused.
 static PolicyImage BuildImage(string id,byte[] tbs,bool recovery){
   string resource=recovery?"LeagueRecoveryTemplate":"LeagueLockTemplate";
   string text;
   using(var stream=typeof(SignedLeague).Assembly.GetManifestResourceStream(resource)){
     Require(stream!=null&&stream.Length>0&&stream.Length<=16384,"内置策略资源不完整，请重新下载 PactLock。");
     using(var reader=new StreamReader(stream,Utf8,false))text=reader.ReadToEnd().Replace("\r\n","\n");
   }
   var sections=text.Split(new[]{'\n'},6);
   Require(sections.Length==6&&sections[0]=="PactLock.ConfigCI.1 "+(recovery?"recovery":"lock")&&
     tbs!=null&&tbs.Length==32,"无法读取内置策略规则。");
   Guid policy=new Guid(id);
   Require(policy!=Guid.Empty&&policy!=new Guid(CopyPolicy.Id),"无效的委托策略编号。");
   byte[] guid=policy.ToByteArray();
   var result=new PolicyImage();
   using(var data=new MemoryStream()){
     using(var w=new BinaryWriter(data)){
       w.Write(Decode(sections[1],4));w.Write(guid);
       w.Write(Decode(sections[2],512));w.Write(tbs);
       w.Write(Decode(sections[3],1024));w.Write(guid);w.Write(guid);
       w.Write(Decode(sections[4],128));
       result.Compiled=data.ToArray();
     }
   }
   // Preserve the original compiler's whitespace in the review XML.
   var hex=BitConverter.ToString(tbs).Replace("-","");
   result.Xml=Utf8.GetBytes(sections[5].TrimEnd('\n').Replace("{EMPTY}","")
     .Replace("{GUID}",policy.ToString("B").ToUpperInvariant()).Replace("Value=\"TBS\"","Value=\""+hex+"\""));
   ValidateTemplate(result.Compiled,result.Xml,id,tbs,recovery);
   return result;
 }
 static PolicyImage SignImage(string id,X509Certificate2 cert,bool recovery){
   var tbs=UpdateSigner(cert);
   var image=BuildImage(id,tbs,recovery);
   var data=new ContentInfo(new Oid(PolicyOid),Encapsulate(image.Compiled));
   var cms=new SignedCms(data,false);
   var signer=new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber,cert){
     DigestAlgorithm=new Oid("2.16.840.1.101.3.4.2.1"),
     IncludeOption=X509IncludeOption.EndCertOnly
   };
   cms.ComputeSignature(signer,false);
   image.Envelope=cms.Encode();
   var content=VerifyCms(image.Envelope,Digest(cert.RawData),true);
   Require(ExactPayload(content,image.Compiled),"签名内容与内置规则不符，未发送策略。");
   ValidateTemplate(content,image.Xml,id,tbs,recovery);
   return image;
 }
 internal static Bundle[] Issue(Pact p,string secret,string tag,X509Certificate2 cert){
   string signerTag=LocalTag(p);
   AcceptRequest(p,Request(p,tag),signerTag);
   RequireSigningKey(cert);
   PolicyCertificate.CheckScope(p,cert);
   string id=Id(p),pin=Digest(cert.RawData);
   // Verify the higher-version recovery before issuing any enforcing policy.
   var restore=SignImage(id,cert,true);
   var guard=SignImage(id,cert,false);
   string lh=Digest(guard.Envelope),rh=Digest(restore.Envelope);
   var result=new Bundle[2];
   foreach(bool recovery in new[]{true,false}){
     var image=recovery?restore:guard;
     string text=Pack(p,secret,tag,signerTag,pin,lh,rh,recovery,image.Xml,image.Envelope);
     result[recovery?1:0]=Parse(p,text,tag,recovery);
   }
   Match(result[0],result[1]);
   return result;
 }
}
