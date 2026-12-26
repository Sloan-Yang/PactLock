using System;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using System.Xml;

// Windows 10 has no inbox CiTool. Use the Windows Code Integrity provider's
// successful policy loads for *this full boot*, never a self-reported flag or
// a friendly name alone. Only an exact, previously validated CMS is accepted.
internal static class PolicyActivation {
 const string Channel="Microsoft-Windows-CodeIntegrity/Operational";
 const string Query="*[System[Provider[@Name='Microsoft-Windows-CodeIntegrity'] and EventID=3099]]";
 const string Unavailable="无法读取 Windows 代码完整性操作日志。请让管理员核对日志设置，保留本次委托。";
 internal static void RequireLog(){
   try{
     using(var settings=new EventLogConfiguration(Channel))
       SignedLeague.Require(settings.IsEnabled,Unavailable);
     using(var reader=Open())using(var e=reader.ReadEvent()){}
   }catch(EventLogException ex){throw new InvalidDataException(Unavailable,ex);}
   catch(UnauthorizedAccessException ex){throw new InvalidDataException(Unavailable,ex);}
 }
 static EventLogReader Open(){
   return new EventLogReader(new EventLogQuery(Channel,PathType.LogName,Query){ReverseDirection=true});
 }
 static uint Number(string text){
   bool hex=text.StartsWith("0x",StringComparison.OrdinalIgnoreCase);
   uint value;
   SignedLeague.Require(UInt32.TryParse(hex?text.Substring(2):text,hex?NumberStyles.HexNumber:NumberStyles.None,
     CultureInfo.InvariantCulture,out value),"代码完整性事件中的策略状态或选项不可读。");
   return value;
 }
 // The oldest event layouts have no PolicyGUID. The hash still identifies
 // the complete signed binary, including the unique delegation GUID.
 internal static bool Matches(string xml,SignedLeague.Bundle bundle,bool expected){
   var doc=new XmlDocument{XmlResolver=null};
   doc.LoadXml(xml);
   var fields=new Dictionary<string,string>(StringComparer.Ordinal);
   foreach(XmlElement item in doc.GetElementsByTagName("Data")){
     string key=item.GetAttribute("Name");
     SignedLeague.Require(!fields.ContainsKey(key),"代码完整性事件字段重复。");
     fields.Add(key,item.InnerText);
   }
   Func<string,string> get=k=>fields.ContainsKey(k)?fields[k]:"";
   string name=get("PolicyNameBuffer"),hash=get("PolicyHash");
   string id=get("PolicyGUID");
   if(id.Length!=0){
     Guid parsed;
     SignedLeague.Require(Guid.TryParse(id,out parsed),"无法辨认已加载的策略编号。");
     if(parsed!=new Guid(bundle.PolicyId))return false;
   }else if(name!=SignedLeague.LockName&&name!=SignedLeague.RecoveryName)return false;
   SignedLeague.Require(expected,"本次启动仍加载了该委托的策略。请让管理员检查部署状态，重启后再核验。");
   // Some 3099 records have PolicyNameLength=0 even for named policies.
   // Require the exact GUID and full signed-image hash in that layout.
   bool unnamed=id.Length!=0&&fields.ContainsKey("PolicyNameBuffer")&&name.Length==0&&get("PolicyNameLength")=="0";
   SignedLeague.Require((unnamed||name==(bundle.Recovery?SignedLeague.RecoveryName:SignedLeague.LockName))&&
     Number(get("Status"))==0&&Number(get("PolicyHashSize"))==32&&
     String.Equals(hash,SignedLeague.Digest(bundle.Policy),StringComparison.OrdinalIgnoreCase),
     "本次启动加载的策略与签发原件不符，请核对版本和签名文件。");
   // Microsoft 3099 option bits 2 (UMCI), 16 (audit) and 19 (unsigned updates).
   uint options=Number(get("Options"));
   SignedLeague.Require((options&4)!=0&&(options&0x10000)==0&&((options&0x80000)!=0)==bundle.Recovery,
     "Windows 未按本次签名要求执行策略，不能确认完成。");
   return true;
 }
 internal static void Check(SignedLeague.Bundle bundle,long boot,bool expected){
   SignedLeague.Require(boot>0,"未确认完整启动时间。");
   RequireLog();
   using(var reader=Open()){
     for(int i=0;;i++){
       SignedLeague.Require(i<4096,"本次启动策略事件过多，请让管理员核对。");
       using(var e=reader.ReadEvent()){
         if(e==null)break;
         SignedLeague.Require(e.TimeCreated.HasValue,Unavailable);
         if(e.TimeCreated.Value.ToUniversalTime().Ticks<boot)break;
         if(Matches(e.ToXml(),bundle,expected))return;
       }
     }
   }
   SignedLeague.Require(!expected,bundle.Recovery?
     "本次启动还没有匹配的恢复策略加载记录。请稍后重试。若仍未生效，请管理员核对部署情况。":
     "本次启动没有匹配的策略加载记录。请让管理员确认已部署签名 .cip，再选择 Windows「重启」并核验。");
 }
}
