using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

// Only the interactive custodian flow enters here, after validating a request.
// Neither the network inbox nor the owner can enroll or retrieve a signing key.
internal static class PolicyCertificate {
 const string SubjectPrefix="CN=PactLock WDAC ";
 static readonly CngProvider Provider=CngProvider.MicrosoftSoftwareKeyStorageProvider;
 static string Scope(Pact p){return Guid.Parse(SignedLeague.Id(p)).ToString("N");}
 static string Subject(Pact p){return SubjectPrefix+Scope(p);}
 internal static string Container(Pact p){return "PactLock-WDAC-"+Scope(p);}
 internal static bool Dedicated(X509Certificate2 c){
   Guid id;
   return c.Subject.StartsWith(SubjectPrefix,StringComparison.OrdinalIgnoreCase)&&
     Guid.TryParseExact(c.Subject.Substring(SubjectPrefix.Length),"N",out id);
 }
 internal static void CheckScope(Pact p,X509Certificate2 c){
   SignedLeague.Require(!Dedicated(c)||String.Equals(c.Subject,Subject(p),StringComparison.Ordinal),
     "这张 PactLock 证书属于另一份委托。请选择本次委托的证书。");
 }
 static void CheckLocal(Pact p,X509Certificate2 c){
   SignedLeague.Require(c.Subject==Subject(p)&&c.Subject==c.Issuer,"没有找到本次委托的专用证书。");
   SignedLeague.RequireSigningKey(c);
   using(var rsa=c.GetRSAPrivateKey() as RSACng){
     SignedLeague.Require(rsa!=null&&rsa.KeySize==3072&&!rsa.Key.IsMachineKey&&
       rsa.Key.Provider==Provider&&rsa.Key.KeyName==Container(p)&&rsa.Key.KeyUsage==CngKeyUsages.Signing,
       "无法确认这份委托的签名私钥属于当前用户。请使用原保管账户。");
   }
 }
 // Do not silently select someone else's general-purpose code signing identity.
 // Discover dedicated keys by their per-policy name, never by a friend's alias.
 internal static X509Certificate2 Find(Pact p){
   string subject=Subject(p);
   using(var store=new X509Store(StoreName.My,StoreLocation.CurrentUser)){
     store.Open(OpenFlags.ReadOnly);
     var matches=store.Certificates.Cast<X509Certificate2>().Where(c=>c.Subject==subject).ToArray();
     SignedLeague.Require(matches.Length<=1,"本次委托有多张同名证书。请由证书管理员核对，原申请已保留。");
     if(matches.Length==0)return null;
     CheckLocal(p,matches[0]);
     return matches[0];
   }
 }
 internal static X509Certificate2Collection OtherSigners(){
   var list=new X509Certificate2Collection();
   using(var store=new X509Store(StoreName.My,StoreLocation.CurrentUser)){
     store.Open(OpenFlags.ReadOnly);
     foreach(var c in store.Certificates){
       try{
         if(Dedicated(c))continue;
         SignedLeague.RequireSigningKey(c);
         list.Add(c);
       }catch(CryptographicException){}
        catch(InvalidDataException){}
        catch(UnauthorizedAccessException){}
        catch(NotSupportedException){}
     }
   }
   return list;
 }
 // The private key is created as a named, non-exportable Windows CNG key.
 // CreateSelfSigned attaches its provider reference, with no PFX or key file.
 static X509Certificate2 Enroll(Pact p,CngKey key){
   using(var rsa=new RSACng(key)){
     var request=new CertificateRequest(new X500DistinguishedName(Subject(p)),rsa,
       HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
     request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
     request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature,true));
     request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
       new OidCollection{new Oid("1.3.6.1.5.5.7.3.3")},false));
     request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey,false));
     var now=DateTimeOffset.UtcNow;
     return request.CreateSelfSigned(now.AddMinutes(-5),now.AddYears(3));
   }
 }
 internal static X509Certificate2 GetOrCreate(Pact p,string request){
   SignedLeague.AcceptRequest(p,request,SignedLeague.LocalTag(p));
   var existing=Find(p);
   if(existing!=null)return existing;
   string name=Container(p);
   SignedLeague.Require(!CngKey.Exists(name,Provider),"已存在此委托的私钥，但无法读取其证书。为保护原签名权，未覆盖私钥。请检查原保管账户或联系管理员。");
   var settings=new CngKeyCreationParameters{
     Provider=Provider,KeyUsage=CngKeyUsages.Signing,ExportPolicy=CngExportPolicies.None,
     KeyCreationOptions=CngKeyCreationOptions.None
   };
   settings.Parameters.Add(new CngProperty("Length",BitConverter.GetBytes(3072),CngPropertyOptions.None));
   // No OverwriteExistingKey. Two open windows cannot replace one another's keys.
   string pin;
   using(var store=new X509Store(StoreName.My,StoreLocation.CurrentUser)){
     store.Open(OpenFlags.ReadWrite);
     using(var key=CngKey.Create(CngAlgorithm.Rsa,name,settings)){
       bool saved=false;
       try{
         using(var cert=Enroll(p,key)){
           CheckLocal(p,cert);
           pin=SignedLeague.Digest(cert.RawData);
           store.Add(cert);
           saved=true;
         }
       }finally{
         // Only discard our own unfinished key, never a pre-existing one.
         if(!saved)key.Delete();
       }
     }
   }
   var stored=Find(p);
   SignedLeague.Require(stored!=null&&SignedLeague.Digest(stored.RawData)==pin,
     "Windows 未能回读刚保存的签名证书。请检查当前用户个人证书库后重试。");
   return stored;
 }
}
