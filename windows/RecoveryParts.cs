using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Signed WDAC archives are larger than a v2 envelope. Share bounds and
// reassembly only. A guard and a release have separate message grammars.
// Neither the policy signing key nor a path is part of this message.
sealed class RecoveryParts {
 internal const string RequestKind="wdac-recovery-request";
 internal const int Size=4800;
 const int Maximum=524288,Limit=(Maximum+Size-1)/Size;
 public string hash,permit;
 public string[] parts;
 static void Require(bool ok){if(!ok)throw new InvalidDataException("配套恢复包不完整或与本次委托不匹配。");}
 internal static string ValidateRequest(Map data){
   Require(data.Count==4&&data.ContainsKey("type")&&data["type"] as string==RequestKind&&
     data.ContainsKey("policy")&&DevicePackets.HexDigest(data["policy"] as string)&&
     data.ContainsKey("serial")&&(data["serial"] is int||data["serial"] is long)&&
     Convert.ToInt64(data["serial"])>0&&Convert.ToInt64(data["serial"])<=9007199254740991L&&
     data.ContainsKey("raw")&&data["raw"] is string&&((string)data["raw"]).Length<=160);
   var parts=((string)data["raw"]).Split('|');
   Require(parts.Length==3&&parts[0]=="Pact1-release"&&DevicePackets.PactId(parts[1])&&parts[2].Length==88);
   return parts[1];
 }
 internal static string Binding(SignedLeague.Bundle bundle){
   return SignedLeague.Digest(DevicePackets.Utf.GetBytes(bundle.Pair));
 }
 internal static string Verify(Pact pact,string archive,string expected){
   Require(pact.label==League.Title&&archive!=null&&archive.Length<=Maximum);
   string[] lines=archive.Split('\n');
   Require(lines.Length==3&&lines[0]=="PactRestore2");
   string[] fields=lines[1].Split('|');
   Require(fields.Length==12);
   var b=SignedLeague.OpenRestore(pact,archive,fields[3]);
   string pin=Binding(b);
   Require(expected==null||pin==expected);
   return pin;
 }
 internal static IEnumerable<Map> Split(Pact p,string raw,string archive,string expected){
   p.VerifyText(raw,true);
   Require(expected!=null&&Verify(p,archive,expected)==expected);
   string digest=SignedLeague.Digest(DevicePackets.Utf.GetBytes(archive));
   int count=(archive.Length+Size-1)/Size;
   for(int i=0;i<count;i++){
     var part=new Map{{"type","recovery"},{"raw",raw},{"digest",digest},{"part",i},{"count",count},
       {"text",archive.Substring(i*Size,Math.Min(Size,archive.Length-i*Size))}};
     Validate(part);
     yield return part;
   }
 }
 internal static void Validate(Map data){
   Require(data.Count==6&&(string)data["type"]=="recovery");
   string raw=(string)data["raw"];
   Require(raw.StartsWith("Pact1-release|",StringComparison.Ordinal)&&raw.Length<=160);
   ValidateChunk(data,true);
 }
 internal static void ValidateChunk(Map data,bool release){
   Require(data["part"] is int&&data["count"] is int);
   int part=(int)data["part"],count=(int)data["count"];
   string text=(string)data["text"];
   Require(DevicePackets.HexDigest((string)data["digest"]));
   Require(count>=1&&count<=Limit&&part>=0&&part<count&&text.Length>0&&text.Length<=Size&&
     (part==count-1||text.Length==Size)&&part*Size+text.Length<=Maximum);
   Require(text.All(c=>(release&&c=='\n')||c=='|'||c=='-'||c=='+'||c=='/'||c=='='||
     (c>='A'&&c<='Z')||(c>='a'&&c<='z')||(c>='0'&&c<='9')));
 }
 internal string Add(Map data){
   Validate(data);
   return Join(data);
 }
 internal string AddGuard(Map data){
   Require((string)data["type"]=="wdac-guard");
   PolicyWire.Validate(data);
   return Join(data);
 }
 string Join(Map data){
   string digest=(string)data["digest"],raw=(string)data["raw"];
   int count=(int)data["count"],n=(int)data["part"];
   if(parts==null||permit!=raw){
     hash=digest;permit=raw;parts=new string[count];
   }
   Require(hash==digest&&parts.Length==count);
   string text=(string)data["text"];
   Require(parts[n]==null||parts[n]==text);
   parts[n]=text;
   if(parts.Any(x=>x==null))return null;
   string joined=String.Concat(parts);
   Require(SignedLeague.Digest(DevicePackets.Utf.GetBytes(joined))==hash);
   return joined;
 }
}
