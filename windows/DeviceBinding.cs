using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Map=System.Collections.Generic.Dictionary<string,object>;

sealed partial class DeviceInbox {
 // Serialize binding changes with sync so an older snapshot cannot undo
 // the user's confirmation. Keeps UI work out of the WebSocket reader.
 readonly SemaphoreSlim operations=new SemaphoreSlim(1);
 sealed class MailException:HttpRequestException {
   internal readonly string Code;
   internal MailException(string code):base(Reason(code)){Code=code;}
   static string Reason(string code){
     switch(code){
       case "clock_skew":return "请开启系统自动校时。";
       case "invite_unavailable":return "配对码已过期、已使用或属于本机。请核对新码。";
       case "already_linked":return "设备已配对或正在等待确认。";
       case "link_unavailable":return "绑定已取消或过期。";
       case "device_limit":return "设备已达上限，请先解除不再使用的绑定。";
       case "rate_limited":return "操作频繁，稍后重试。";
       case "invalid_signature":return "设备校验未通过，请检查本机设备资料。";
       default:return "暂时无法同步，正在重连。";
     }
   }
 }
 internal Task CreateCode(){return Change("invite",null,null,null);}
 internal Task Join(string source){return Change("claim",NativeMail.ParseCode(source),null,null);}
 internal Task Confirm(string id,string fingerprint,string label){return Change("confirm",id,fingerprint,label);}
 internal Task Cancel(string id,string digest){return Change(id==null?"cancel":"unlink",id,digest,null);}
 async Task Change(string action,string value,string expected,string alias){
   CancellationToken token=lifetime.Token;
   await operations.WaitAsync(token);
   try{
     var stored=NativeMail.Start();
     var info=stored.me;
     using(var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=info.server.StartsWith("https:")}))
     using(var priv=DevicePackets.Import(info.key))
     using(var signer=new ECDsaCng(priv)){
       http.Timeout=TimeSpan.FromSeconds(10);http.MaxResponseContentBufferSize=524288;
       signer.HashAlgorithm=CngAlgorithm.Sha256;
       if(action=="invite"||action=="claim"){
         if(stored.Pending!=null||NativeMail.Number(stored.Intent,"expires")>DevicePackets.Now)
           throw new InvalidDataException("请先完成或取消上一次配对。");
         string code=value??NativeMail.Code(),digest=NativeMail.Digest(code);
         if(action=="claim")NativeMail.Edit(s=>s.Begin(digest,null,DevicePackets.Now+300));
         try{
           var response=await Call(http,info,signer,action,token,new{digest});
           if(action=="invite")NativeMail.Edit(s=>s.Begin(digest,code,NativeMail.Number(response,"expires")));
         }catch(MailException ex){
           if(action=="claim"&&ex.Code!="try_later")NativeMail.Edit(s=>s.Remove(null));
           throw;
         }
       }else if(action=="confirm"){
         string proof=null;
         NativeMail.Edit(s=>proof=s.Approve(value,expected,alias));
         await Call(http,info,signer,action,token,new{link=value,proof});
       }else{
         if(value==null)DevicePackets.Require(expected!=null&&NativeMail.Text(stored.Intent,"digest")==expected);
         else DevicePackets.Require(stored.me.contacts.ContainsKey(value)||NativeMail.Text(stored.Pending,"id")==value);
         try{
           if(value==null)await Call(http,info,signer,"cancel",token,new{digest=expected});
           else await Call(http,info,signer,"unlink",token,new{link=value});
         }catch(MailException e){if(e.Code!="link_unavailable")throw;}
         NativeMail.Edit(s=>s.Remove(value));
       }
     }
   }catch(OperationCanceledException){throw new IOException("连接超时，正在重试。");}
   catch(MailException){throw;}
   catch(HttpRequestException){throw new IOException("暂时无法连接，正在自动重试。");}
   finally{operations.Release();FriendUnlock.Wake();if(refresh!=null&&!token.IsCancellationRequested)refresh();}
 }
}
