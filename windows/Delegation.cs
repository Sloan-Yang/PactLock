using System;
using System.IO;

// All owner entry points share the same pre-lock boundary. A draft only
// has a device-vault ID until a custodian replies, unlike a file export.
static class Delegation {
 static void RequireAvailable(Pact draft,bool game,Pact previous){
   if(game){
     var current=League.Current();
     if(current!=null&&(previous==null||current.record.id!=previous.id))
       throw new Exception("英雄联盟已有委托，请按 F5 刷新。");
   }else if(Directory.Exists(Pact.Store)){
     foreach(string f in Directory.GetFiles(Pact.Store,"*"+draft.id.Substring(32)+".pact")){
       if((previous==null||f!=previous.file)&&!File.Exists(f+".done"))
         throw new Exception("这个程序已有委托，请在程序列表中选择。");
     }
   }
 }
 static void RequireReplaceable(Pact p,bool game){
   if(p.IsTrial||File.Exists(p.file+".active")||File.Exists(p.file+".hold")||
      File.Exists(p.file+".done")||File.Exists(p.file+".permit"))
     throw new Exception("委托已经生效或结束，不能重新生成密钥。");
   if(p.pub==null){
     DeviceVault.RequirePending(p);
     if(File.Exists(p.file))throw new Exception("委托已有回复，请刷新后再试。");
     return;
   }
   p.RequireCurrent();
   if(game){
     var g=League.Load(p.file);
     int missing;
     if(new SignedProtection(g).Started||CopyPolicy.Requested(g)||g.Count(out missing)!=0||(File.Exists(g.Pending)&&missing!=0))
       throw new Exception("无法确认原件和副本均未锁定，已保留委托。");
   }else if(File.Exists(p.path)){
     using(var target=new Target(p.path,false))
       if(p.id.EndsWith(target.id,StringComparison.Ordinal)&&target.Locked())
         throw new Exception("程序已有执行限制，已保留委托。");
   }
 }
 internal static void Cancel(Pact p,bool game){
   using(Pact.Changes()){
     RequireReplaceable(p,game);
     if(p.pub==null)DeviceVault.ForgetPending(p);
     else File.Move(p.file,p.file+".cancelled");
   }
 }
 internal static Pact Begin(Pact draft,bool game,string keyfile,Pact previous=null){
   using(Pact.Changes()){
     if(previous!=null){
       if(previous.id==draft.id||previous.id.Substring(32)!=draft.id.Substring(32)||
          previous.path!=draft.path||previous.label!=draft.label)
         throw new Exception("程序或委托已变化，请重新选择程序。");
       RequireReplaceable(previous,game);
     }
     if(!game)League.RequireOtherProgram(draft.path);
     RequireAvailable(draft,game,previous);
     bool archive=previous!=null&&previous.pub!=null;
     if(keyfile==null){
       DeviceVault.Resume(draft,previous!=null);
       if(archive)File.Move(previous.file,previous.file+".cancelled");
       return draft;
     }
     Directory.CreateDirectory(Path.GetDirectoryName(draft.file));
     string staged=draft.file+".new";
     try{
       // Keep the previous record usable if the file picker was cancelled,
       // the key already exists, or exporting to removable storage fails.
       draft.ExportKey(keyfile);
       draft.SaveRecord(staged);
       DeviceVault.ForgetPending(draft);
       if(archive)File.Move(previous.file,previous.file+".cancelled");
       try{File.Move(staged,draft.file);}
       catch{
         if(archive)File.Move(previous.file+".cancelled",previous.file);
         throw;
       }
       return draft;
     }finally{if(File.Exists(staged))File.Delete(staged);}
   }
 }
 internal static void Accept(Pact p,bool game,bool release,string raw){
   if(p.IsTrial){p.Receive(raw,release);return;}
   using(Pact.Changes()){
     if(release)p.RequireCurrent();
     else{
       DeviceVault.RequirePending(p);
       RequireAvailable(p,game,null);
     }
     p.Receive(raw,release);
     if(!release)DeviceVault.Finish(p);
   }
 }
}
