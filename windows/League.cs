using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Windows.Forms;

sealed class League {
 public const int Cancelled=2;
 public const string Title="英雄联盟 · 国服（6 个程序）";
 internal const string StandardTitle="英雄联盟 · 国服（普通锁定）";
 internal bool Standard {get{return record!=null&&record.label==StandardTitle;}}
 public static readonly string[] Parts={
   @"Game\League of Legends.exe",@"LeagueClient\LeagueClient.exe",
   @"LeagueClient\LeagueClientUx.exe",@"LeagueClient\LeagueClientUxRender.exe",
   @"Launcher\Client.exe",@"TCLS\client.exe"
 };
 public static string Folder {get{return Path.Combine(Pact.Store,"League");}}
 public Pact record;
 public string root;
 public string[] ids;
 public string Marker {get{return record.file+".active";}}
 public string Pending {get{return record.file+".pending";}}
 public string Permit {get{return record.file+".permit";}}
 public string PathAt(int i){return Path.Combine(root,Parts[i]);}
 static string Identity(string[] ids,bool standard=false){
   string prefix=standard?"League/Originals/v1|":"League/v1|";
   using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(prefix+String.Join("|",ids)))).Replace("-","").Substring(0,24);
 }
 static string Local(string path){
   if(String.IsNullOrEmpty(path)||path.Length>215||!System.Text.RegularExpressions.Regex.IsMatch(path,@"^[a-zA-Z]:\\")||path.Any(c=>Char.IsControl(c))||path.IndexOf(':',2)>=0)throw new Exception("请选择本地磁盘的游戏目录。");
   string full=Path.GetFullPath(path).TrimEnd('\\');
   if(full.Length<3)throw new Exception("请选择游戏安装文件夹，不能选择整个磁盘。");
   return full;
 }
 static string Preference {get{return Path.Combine(Pact.Store,"league-directory.txt");}}
 internal static bool HasParts(string dir){
   return dir!=null&&Parts.All(x=>File.Exists(Path.Combine(dir,x)));
 }
 internal static string Preferred(){
   if(!File.Exists(Preference))return null;
   try{
     if(new FileInfo(Preference).Length>1024)return null;
     string dir=Local(File.ReadAllText(Preference));
     return HasParts(dir)?dir:null;
   }catch(Exception){return null;}
 }
 internal static void Remember(string dir){
   Directory.CreateDirectory(Pact.Store);
   string tmp=Preference+"."+Guid.NewGuid().ToString("N")+".tmp";
   try{
     File.WriteAllText(tmp,Local(dir),new UTF8Encoding(false));
     if(File.Exists(Preference))File.Replace(tmp,Preference,null);
     else File.Move(tmp,Preference);
   }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 public static string Find(){
   string saved=Preferred();
   if(saved!=null)return saved;
   // If a chosen installation was moved, ask again rather than pointing
   // at a different installation just because it was discovered first.
   if(File.Exists(Preference))return null;
   foreach(var d in DriveInfo.GetDrives().Where(x=>x.DriveType==DriveType.Fixed)){
    foreach(string baseDir in new[]{@"Program Files (x86)",@"Program Files","Tencent Games","WeGameApps",@"WeGameApps\英雄联盟",""}){
     string parent=Path.Combine(d.Name,baseDir);
     try{
      if(!Directory.Exists(parent))continue;
      foreach(var name in Directory.GetDirectories(parent,"英雄联盟*")){
       if(HasParts(name))return name;
      }
     }catch(IOException){}catch(UnauthorizedAccessException){}
    }
   }
   return null;
 }
 // Selecting a known League executable as a generic program must not
 // present a second, weaker onboarding path. Never intercept old releases.
 internal static void RequireOtherProgram(string file){
   var v=FileVersionInfo.GetVersionInfo(file);
   var names=Parts.Take(4).Select(x=>Path.GetFileName(x)).Concat(new[]{"英雄联盟登录程序"});
   bool game=names.Contains(v.OriginalFilename,StringComparer.OrdinalIgnoreCase)||v.ProductName=="英雄联盟登录程序";
   if(!game&&v.ProductName=="腾讯游戏统一登录系统"){
     var dir=Directory.GetParent(file);
     game=dir!=null&&dir.Name.Equals("TCLS",StringComparison.OrdinalIgnoreCase)&&dir.Parent!=null&&
       Parts.Take(4).All(x=>File.Exists(Path.Combine(dir.Parent.FullName,x)));
   }
   if(game)throw new InvalidOperationException("请从「英雄联盟」页选择安装目录并锁定游戏。");
 }
 static bool MatchesProduct(string path,int i){
   var v=FileVersionInfo.GetVersionInfo(path);
   return i<4 ? (v.ProductName??"").StartsWith("League of Legends",StringComparison.OrdinalIgnoreCase)&&
           String.Equals(v.OriginalFilename,Path.GetFileName(path),StringComparison.OrdinalIgnoreCase)
           : i==4 ? v.ProductName=="英雄联盟登录程序" : v.ProductName=="腾讯游戏统一登录系统";
 }
 static void CheckProduct(string path,int i){
   if(!MatchesProduct(path,i))throw new Exception("程序属性与国服版本不符，已停止。\r\n"+path);
 }
 public static League Inspect(string dir){
   var g=new League{root=Local(dir),ids=new string[Parts.Length]};
   if(!Directory.Exists(g.root))throw new DirectoryNotFoundException("找不到游戏目录，请重新选择安装位置。");
   for(int i=0;i<Parts.Length;i++){
    string name=g.PathAt(i);
    if(!File.Exists(name))throw new FileNotFoundException("没有找到 "+Parts[i]+"。请选择同时包含 Game 和 LeagueClient 的国服游戏安装目录。");
    using(var t=new Target(name,false)){
      CheckProduct(name,i);
      if(t.Locked()||!Target.CanExecute(name))throw new Exception("文件已存在限制，请先核对权限。\r\n"+name);
      g.ids[i]=t.id;
    }
   }
   return g;
 }
 public void Issue(string keyPath){
   record=Pact.Issue(Identity(ids),Title,root+"\n"+String.Join(",",ids),keyPath,Folder);
 }
 internal Pact Draft(){
   return Pact.Draft(Identity(ids),Title,root+"\n"+String.Join(",",ids),Folder);
 }
 internal Pact StandardDraft(){
   return Pact.Draft(Identity(ids,true),StandardTitle,root+"\n"+String.Join(",",ids),Folder);
 }
 public static League Load(string path){
   var r=Pact.Load(path);var data=r.path.Split('\n');
   if(data.Length!=2||(r.label!=Title&&r.label!=StandardTitle)||Path.GetFileName(path)!=r.id+".pact")throw new Exception("英雄联盟记录不匹配。");
   var g=new League{root=Local(data[0]),ids=data[1].Split(','),record=r};
   if(g.ids.Length!=Parts.Length||g.ids.Any(x=>x.Length!=24||x.Any(c=>!Uri.IsHexDigit(c)))||
      !r.id.EndsWith(Identity(g.ids,g.Standard),StringComparison.Ordinal))throw new Exception("安装文件记录校验失败。");
   return g;
 }
 public static League Current(){
   if(!Directory.Exists(Folder))return null;
   var a=Directory.GetFiles(Folder,"*.pact").Where(x=>!File.Exists(x+".done")&&!File.Exists(x+".cancelled")).ToArray();
   if(a.Length>1)throw new Exception("检测到多条未结束的游戏委托，请先检查记录。");
   return a.Length==0?null:Load(a[0]);
 }
 public int Count(out int missing){
   int n=0;missing=0;
   for(int i=0;i<Parts.Length;i++){
    string name=PathAt(i);
    if(!File.Exists(name)){missing++;continue;}
    bool locked;
    using(var t=new Target(name,false)){
      if(t.id!=ids[i]){missing++;continue;}
      locked=t.Locked();
    }
    if(locked&&!Target.CanExecute(name))n++;
   }
   return n;
 }
 // Zero PactLock deny rules alone says nothing about a missing executable,
 // a replaced file or other execution permissions. Never start the game.
 internal bool OriginalsExecutable(){
   for(int i=0;i<Parts.Length;i++){
     string path=PathAt(i);
     using(var t=new Target(path,false)){
       if(!Matches(i,t)||t.Locked()||!Target.CanExecute(path))return false;
     }
   }
   return true;
 }
 // Only used for an approved direct recovery or its archived receipt.
 // Patching can replace a file without changing its path. A replacement
 // must pass the installation checks and already be executable. It never
 // inherits the old file's identity or permission to modify its ACL.
 internal sealed class ReleaseFiles {
   internal int Missing,Updated,Restricted;
   internal bool Invalid;
   internal bool Executable {get{return Missing==0&&!Invalid&&Restricted==0;}}
 }
 internal ReleaseFiles InspectRelease(){
   var files=new ReleaseFiles();
   for(int i=0;i<Parts.Length;i++){
     string path=PathAt(i);
     if(!File.Exists(path)){files.Missing++;continue;}
     using(var t=new Target(path,false)){
       bool original=Matches(i,t);
       if(original&&t.Locked()){files.Restricted++;continue;}
       if(!Target.CanExecute(path)||(!original&&(t.Locked()||!MatchesProduct(path,i)))){
         files.Invalid=true;
         continue;
       }
       if(!original)files.Updated++;
     }
   }
   return files;
 }
 public string Summary(){
   int lost;int n=Count(out lost);
   return n==Parts.Length?"已验证 6 / 6  ·  关闭 PactLock 后仍禁止执行":
    (n>0?"部分生效  ·  "+n+" / 6 已拒绝执行": "尚未锁定  ·  0 / 6 已拒绝执行")+
    (lost==0?"":"，"+lost+" 个文件已更新或缺失");
 }
 public bool Matches(int index,Target t){return t.id==ids[index];}
 // Open all targets before changing any of them. Do not clear unrelated ACEs.
 public void Update(bool release){
   Target[] opened=new Target[Parts.Length];
   var edits=new List<int>();var touched=new List<int>();
   try{
    try{
      for(int i=0;i<Parts.Length;i++){
        string f=PathAt(i);
        if(release){
          if(!File.Exists(f))continue;
          using(var current=new Target(f,false))if(!Matches(i,current))continue;
        }
        var t=opened[i]=new Target(f,true);
        if(!Matches(i,t)){
          if(release)continue;
          throw new Exception("游戏版本已变，未锁定。请重新创建委托。");
        }
        if(!release)CheckProduct(f,i);
        if(t.Locked()==release){
          if(!release&&!Target.CanExecute(f))throw new Exception("文件已被其他规则限制。");
          edits.Add(i);
        }
      }
      foreach(int i in edits){touched.Add(i);opened[i].Change(!release);}
    }finally{foreach(var t in opened)if(t!=null)t.Dispose();}
    // No share locks remain. Re-open each image with a new handle, including FILE_EXECUTE.
    for(int i=0;i<Parts.Length;i++){
      string f=PathAt(i);
      if(release&&!File.Exists(f))continue;
      using(var check=new Target(f,false)){
        if(!Matches(i,check)){
          if(release)continue;
          throw new Exception("检测到文件替换。");
        }
        if(check.Locked()==release)throw new Exception("关闭句柄后权限复查失败。");
      }
      if(!release&&Target.CanExecute(f))throw new Exception("Windows 仍允许启动，未完成锁定。");
    }
   }catch(Exception problem){
     bool failed=false;
     foreach(int i in touched.AsEnumerable().Reverse()){
       try{using(var t=new Target(PathAt(i),true)){
          if(!Matches(i,t)){failed=true;continue;}
          if(t.Locked()!=release)t.Change(release);
       }}catch{failed=true;}
     }
     throw new Exception(problem.Message+(failed?"\r\n部分权限未能恢复，请保留记录并检查。":"\r\n本次未完成，已核对回滚。"));
   }
 }
 internal void Preflight(){
   for(int i=0;i<Parts.Length;i++){
     var path=PathAt(i);
     using(var t=new Target(path,true)){
       if(!Matches(i,t))throw new Exception("游戏版本或路径已变，未提交策略。请核对原件。");
       CheckProduct(path,i);
       if(!t.Locked()&&!Target.CanExecute(path))throw new Exception("原件已被其他规则限制，未提交策略。");
     }
   }
 }
 internal void CheckOriginals(){
   int missing;
   if(Count(out missing)!=Parts.Length||missing!=0)throw new Exception("未通过 6 个原件的执行权限复查，请保留委托。");
 }
 public void Prepare(bool release,string token){
   using(Pact.Changes()){
     record.RequireCurrent();
     if(!release&&File.Exists(record.export))throw new Exception("请确认朋友已经保存私钥，然后拔下 U 盘或移走原位置的私钥。");
     record.Verify(token,release);
     if(release)record.Verify(File.Exists(Marker)?Marker:Pending,false);
     else if(File.Exists(Marker)){record.Verify(Marker,false);return;}
     string stage=release?Permit:Pending;
     if(!record.ValidToken(stage,release))record.CacheToken(stage,File.ReadAllText(token),release);
     record.Verify(stage,release);
   }
 }
 public void Finish(bool release){new SignedProtection(this).Finish(release);}
 // This mode has its own Pact1 label and installation identity. It is
 // decided before custody, never inferred from missing WDAC files.
 internal void RequireStandard(){
   if(!Standard||CopyPolicy.Requested(this)||
      Directory.GetFiles(Folder,Path.GetFileName(record.file)+".wdac-*").Length!=0)
     throw new InvalidDataException("委托防护类型不匹配。请保留原记录，按原方式处理。");
   var saved=Current();
   if(saved==null||!saved.Standard||saved.record.id!=record.id||saved.record.file!=record.file||
      saved.root!=root||!saved.ids.SequenceEqual(ids))throw new InvalidDataException("安装目录或委托已变化，请刷新。");
   record.RequireCurrent();
 }
 internal bool NeedsFileAdmin(bool release){
   try{
     for(int i=0;i<Parts.Length;i++){
       if(release&&!File.Exists(PathAt(i)))continue;
       using(var target=new Target(PathAt(i),true)){}
     }
     return false;
   }catch(Win32Exception ex){if(ex.NativeErrorCode==5)return true;throw;}
    catch(UnauthorizedAccessException){return true;}
 }
 internal void ApplyStandard(bool release){
   using(Pact.Changes()){
     RequireStandard();
     string receipt=File.Exists(Marker)?Marker:Pending;
     record.Verify(receipt,false);
     if(release)record.Verify(Permit,true);
     else{
       if(File.Exists(Marker)||File.Exists(Permit)||record.Received(true)!=null||File.Exists(record.export))
         throw new InvalidDataException("请核对本次委托状态和保管密钥。");
       Preflight();
     }
     Update(release);
     if(release){
       int missing;
       if(Count(out missing)!=0)throw new InvalidDataException("还有原件受限，请保留委托并重试。");
       File.Move(receipt,record.file+".done");
     }else{
       CheckOriginals();
       File.Move(Pending,Marker);
     }
   }
 }
 internal string StandardPrompt(bool release){
   return (release?"确认解除本次普通防护？":"确认使用普通防护锁定英雄联盟？")+
     "\r\n\r\n"+root+"\r\n\r\n"+(release?"已验证原保管人的解锁许可。恢复本次委托的原件并停止本次副本防护。":
     "请先退出游戏和更新程序。系统限制 6 个游戏原件，对本机所有账户生效。"+
     "\r\n本账户登录时启动副本防护。副本和重装的游戏启动后会被关闭。解锁仍需原保管人同意。");
 }
 public static int AdminStandard(string id,bool release){
   try{
     var g=AdminGame(id);
     g.RequireStandard();
     if(MessageBox.Show(g.StandardPrompt(release),"PactLock · 普通防护",MessageBoxButtons.YesNo,
        MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return Cancelled;
     g.ApplyStandard(release);
     return 0;
   }catch(Exception e){MessageBox.Show(e.Message,"PactLock · 操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);return 1;}
 }
 static League AdminGame(string id){
   if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
     throw new Exception("必须由同一账户的 Windows 管理员确认。");
   var g=Current();
   if(g==null||g.record.id!=id)throw new Exception("找不到匹配的委托。");
   return g;
 }
 public static int InspectGuard(string id){
   try{
     var g=AdminGame(id);
     var flow=new SignedProtection(g);
     flow.Inspect();
     MessageBox.Show("已核对安全启动、签名策略原件、当前拦截效果和 6 个原件的执行限制。\r\n\r\n策略编号  "+SignedLeague.Id(g.record),
       "PactLock · 复查通过");
     return 0;
   }catch(Exception e){MessageBox.Show(e.Message,"PactLock · 未通过复查",MessageBoxButtons.OK,MessageBoxIcon.Warning);return 1;}
 }
 // The list is captured before the user confirms the admin operation.
 // A cleanup is scoped to validated, closed records, never an arbitrary ID.
 static void CleanReleased(string[] files,bool manual){
   int completed=0;
   string warning=null;
   foreach(string path in files){
     try{
       if(new SignedProtection(Load(path)).RetireClosed())completed++;
     }catch(Exception e){
       if(warning==null)warning=e.Message;
     }
   }
   if(warning!=null)
     MessageBox.Show("有已解锁的恢复策略未能清理，已保留原记录。此操作不改变游戏权限。\r\n\r\n"+warning,"PactLock · 清理待核对",MessageBoxButtons.OK,MessageBoxIcon.Warning);
   else if(manual)
     MessageBox.Show(completed==files.Length?"已核对并清理恢复策略。":
       "本次清理 "+completed+" 项。其余恢复策略需等下次正常重启后再清理，不影响游戏使用。","PactLock · 清理恢复策略");
 }
 public static int Cleanup(){
   try{
     if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
       throw new Exception("需要 Windows 管理员确认。");
     string[] files=SignedProtection.Deferred().ToArray();
     if(files.Length==0)return 0;
     if(MessageBox.Show("检查 "+files.Length+" 份已结束的委托？\r\n\r\n只撤回经过完整重启、签名及策略文件核验的恢复策略。不会更改游戏权限或处理正在使用的锁。",
       "PactLock · 清理恢复策略",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)
       return Cancelled;
     CleanReleased(files,true);
     return 0;
   }catch(Exception e){MessageBox.Show(e.Message,"PactLock · 清理未完成");return 1;}
 }
 public static int Admin(string id,bool release,bool verifyOnly=false){
   try{
     var g=AdminGame(id);
     if(g.Standard)throw new InvalidOperationException("普通锁定不使用 WDAC。");
     var flow=new SignedProtection(g);
     flow.Authorize(release);
     var b=release&&!flow.Started?null:flow.ReadBundle(release?flow.RecoveryFile:flow.GuardFile,release);
     string details;
     string[] previous=!release&&!verifyOnly&&!flow.NeedsManagement?SignedProtection.Deferred().ToArray():new string[0];
     if(release)details=b==null?
       "将按原委托解除旧版原件锁及其已登记的副本防护。":flow.Managed?
       "已验证许可。管理员更新恢复策略后，核验通过即可恢复游戏权限。撤回仍由管理员处理。":
       CopyPolicy.Requested(g)?"这份委托仍有旧版副本防护，需按原流程重启核验并撤回策略。":
       "已验证朋友的许可和配套恢复包。确认恢复策略生效后，仅解除本次锁定的原件限制。对更新后的文件只检查执行权限。\r\n\r\n无需专门重启。下一次正常重启后，可在再次锁定时一并清理恢复策略。";
     else details=verifyOnly?
       "核对完整重启、Windows 策略、拦截测试和 6 个原件的执行权限。此操作不会重新部署策略或修改文件权限。":
       flow.Started?
       "继续原委托。核对已提交的签名策略，补齐 6 个原件的执行限制。":
       "请先退出游戏和更新程序，再锁定 6 个原件。\r\n"+CopyPolicy.Scope+
       "\r\n\r\n确认已在隔离设备演练完整的重启和恢复流程，并已由保管人独立备份恢复包。签名策略配置错误可能导致电脑无法启动。解锁需要许可和配套恢复包。";
     if(!release&&!verifyOnly&&!flow.NeedsManagement)
       details+="\r\n锁定后立即检查拦截效果，将在当前用户的启动项中临时加入 PactLock。下次完整重启登录后自动复查并移除，仅失败时提醒。";
     if(previous.Length>0)details+="\r\n同时清理已结束委托中经完整重启及签名核验的恢复策略，不改变对应的文件权限。";
     if(b!=null&&flow.NeedsManagement)details+="\r\n\r\n"+CopyPolicy.HandoffNotice+
       (release?" 撤回前后均须重启核验。":flow.Managed?
        " 请确认部署已完成或取消。若重启后确认未安装，程序将退回准备阶段。":
        " 保存 .cip 后需要管理员部署并重启，核验通过后才会限制原件。");
     if(b!=null)details+="\r\n\r\n策略编号  "+b.PolicyId+"\r\n保管证书 SHA-256（请与对方核对）\r\n"+b.Pin.Substring(0,32)+"\r\n"+b.Pin.Substring(32);
     if(MessageBox.Show((release?"确认解除本次英雄联盟限制？":verifyOnly?"确认核对重启后的防护状态？":"确认启用并核验高级防护？")+
       "\r\n\r\n"+g.root+"\r\n"+String.Join("\r\n",Parts)+"\r\n\r\n"+details,
       "PactLock · 核对本次委托",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return Cancelled;
     if(previous.Length>0)CleanReleased(previous,false);
     if(!release)return verifyOnly?flow.VerifyAfterRestart(b.Pair):flow.Lock(b.Pair);
     int result=flow.Release(b==null?null:b.Pair);
     if(result!=0&&result!=SignedProtection.UnlockedNow)return result;
     if(BlockAlerts.Enabled(g)){
       try{BlockAlerts.Remove(g);}
       catch(Exception e){MessageBox.Show("已解除游戏限制。提醒任务清理失败，请从任务计划程序中移除 PactLock - League notice。"+e.Message);}
     }
     return result;
   }catch(Exception e){MessageBox.Show(e.Message+"\r\n\r\n请保留原委托。核验未完成时，Windows 仍可能正在执行策略。",
     "PactLock · "+(release?"恢复尚未完成":verifyOnly?"核验尚未完成":"高级防护尚未完成"),MessageBoxButtons.OK,MessageBoxIcon.Warning);return 1;}
 }
}
