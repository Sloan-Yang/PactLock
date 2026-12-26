using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Windows.Forms;
using System.Linq;
using System.ComponentModel;

class Target : IDisposable {
 [StructLayout(LayoutKind.Sequential)] struct Info {
   public uint attr,cl,ch,al,ah,wl,wh,vol,sizeh,sizel,links,hi,lo;
 }
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr sa,uint mode,uint flags,IntPtr template);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetFileInformationByHandle(SafeFileHandle h,out Info i);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern uint GetFinalPathNameByHandle(SafeFileHandle h,StringBuilder s,uint cap,uint flags);
 static SecurityIdentifier everyone=new SecurityIdentifier(WellKnownSidType.WorldSid,null);
 static FileSystemAccessRule rule=new FileSystemAccessRule(everyone,FileSystemRights.ExecuteFile,AccessControlType.Deny);
 FileStream stream;
 public string id,path;
 public Target(string name,bool edit,bool exclusive=false){
   path=Path.GetFullPath(name);
   if(!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||path.StartsWith(@"\\")||path.IndexOf(':',2)>=0)throw new Exception("请选择本地磁盘上的 EXE 文件。");
   var drive=new DriveInfo(Path.GetPathRoot(path));
   if(drive.DriveType!=DriveType.Fixed||drive.DriveFormat!="NTFS")throw new Exception("仅支持本机 NTFS 固定磁盘。");
   var h=CreateFile(path,0x80000000u|(edit?0x40000u:0u),exclusive?0u:1u,IntPtr.Zero,3,0,IntPtr.Zero);
   if(h.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error(),"无法访问文件。先退出目标软件，必要时由管理员打开本工具。");
   try{
    Info i;var s=new StringBuilder(32768);
    if(!GetFileInformationByHandle(h,out i)||GetFinalPathNameByHandle(h,s,32768,0)==0||!String.Equals(s.ToString(),@"\\?\"+path,StringComparison.OrdinalIgnoreCase)||i.links!=1)throw new Exception("不支持链接、重定向路径或多硬链接文件。");
    string win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    string n=Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
    if(path.StartsWith(win+"\\",StringComparison.OrdinalIgnoreCase)||path.Equals(Application.ExecutablePath,StringComparison.OrdinalIgnoreCase)||new[]{"pactlock","explorer","cmd","powershell","powershell_ise","pwsh","taskmgr","regedit","mmc","consent","msmpeng","securityhealthservice","securityhealthsystray","winlogon","lsass","services","svchost","rundll32","msiexec","userinit","wininit","wscript","cscript"}.Contains(n)
      ||new[]{@"\windowsapps\",@"\windows defender\",@"\windows defender advanced threat protection\",@"\microsoft\windows defender\",@"\windows security\"}.Any(x=>path.ToLowerInvariant().Contains(x)))
      throw new Exception("不能选择系统目录、安全组件或本工具。");
    id=i.vol.ToString("X8")+i.hi.ToString("X8")+i.lo.ToString("X8");
    stream=new FileStream(h,FileAccess.Read);
    if(stream.ReadByte()!=77||stream.ReadByte()!=90)throw new Exception("该文件没有 EXE 文件头。");
   }catch{h.Dispose();throw;}
 }
 int State(FileSecurity acl){
   if(!acl.AreAccessRulesCanonical)throw new Exception("原权限顺序异常，已停止。");
   int found=0;
   foreach(FileSystemAccessRule a in acl.GetAccessRules(true,true,typeof(SecurityIdentifier))){
    if(a.AccessControlType!=AccessControlType.Deny||!a.IdentityReference.Equals(everyone))continue;
    if(a.IsInherited||a.FileSystemRights!=FileSystemRights.ExecuteFile||++found>1)throw new Exception("文件已有其他 Everyone 拒绝权限，不修改。");
   }
   return found;
 }
 // Only query execution access. Never launch a game as an access probe.
 public static bool CanExecute(string name){
   using(var h=CreateFile(name,0x20u,7u,IntPtr.Zero,3,0,IntPtr.Zero)){
     if(!h.IsInvalid)return true;
     int code=Marshal.GetLastWin32Error();
     if(code==5)return false;
     throw new Win32Exception(code,"无法确认执行权限，错误 "+code+"。请先退出游戏、启动器和更新程序。");
   }
 }
 internal long Size { get{return stream.Length;} }
 internal string Fingerprint(){
   long old=stream.Position;
   try{
     stream.Position=0;
     using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
   }finally{stream.Position=old;}
 }
 public bool Locked(){return State(stream.GetAccessControl())==1;}
 public void Change(bool deny){
   var acl=stream.GetAccessControl();
   if(State(acl)!=(deny?0:1))throw new Exception("权限已变化，请刷新后再试。");
   if(deny)acl.AddAccessRule(rule);else acl.RemoveAccessRuleSpecific(rule);
   stream.SetAccessControl(acl);
   if(Locked()!=deny)throw new Exception("回读权限未通过，请核对文件权限。");
 }
 public void Dispose(){stream.Dispose();}
}
class Pact {
 public string file,id,label,pub,path;
 public static string Store=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PactLock","Records");
 // The history picker can trim a long filename without hiding the
 // identifier that distinguishes separate delegations for the same EXE.
 public string DisplayLabel {get{return label;}}
 public string DisplayCode {get{return id.Substring(0,8);}}
 public override string ToString(){return DisplayLabel+"  ·  "+DisplayCode;}
 static string B(byte[] x){return Convert.ToBase64String(x);}
 static byte[] D(string x){return Convert.FromBase64String(x);}
 static string Encode(string s){return B(Encoding.UTF8.GetBytes(s));}
 static string Decode(string s){return Encoding.UTF8.GetString(D(s));}
 public static void Save(string f,string text){
   using(var fs=new FileStream(f,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
     byte[] b=Encoding.UTF8.GetBytes(text);fs.Write(b,0,b.Length);fs.Flush(true);
   }
 }
 static string[] Read(string f,string kind,int count){
   if(new FileInfo(f).Length>16384)throw new Exception("文件过大。");
   return Parse(File.ReadAllText(f),kind,count);
 }
 static string[] Parse(string raw,string kind,int count){
   if(String.IsNullOrEmpty(raw)||raw.Length>8192)throw new Exception("内容长度无效。");
   var a=raw.Split('|');
   if(a.Length!=count||a[0]!="Pact1-"+kind)throw new Exception("文件类型或格式不正确。");
   return a;
 }
 string Header(){return id+"|"+Encode(label)+"|"+pub;}
 public static Pact Create(Target t,string keyfile){
   if(t.Locked())throw new Exception("文件已受限，不重复创建。");Directory.CreateDirectory(Store);
   return Issue(t.id,Path.GetFileName(t.path),t.path,keyfile,Store);
 }
 internal static Pact Issue(string identity,string label,string path,string keyfile,string folder){
   Directory.CreateDirectory(folder);
   var p=Draft(identity,label,path,folder);
   p.ExportKey(keyfile);
   p.SaveRecord(p.file);
   return p;
 }
 internal void ExportKey(string keyfile){
   if(pub!=null||IsTrial)throw new Exception("请使用新的委托生成密钥。");
   export=keyfile;
   Save(keyfile,CreateKeeperKey());
 }
 internal string CreateKeeperKey(){
   if(pub!=null)throw new InvalidOperationException("此委托已有保管密钥。");
   using(var k=new ECDsaCng(256)){
    pub=B(k.Key.Export(CngKeyBlobFormat.EccPublicBlob));
    byte[] priv=k.Key.Export(CngKeyBlobFormat.EccPrivateBlob);
    try{return "Pact1-key|"+Header()+"|"+B(priv);}finally{Array.Clear(priv,0,priv.Length);}
   }
 }
 // A paired request may resume by its identifier. Only the custodian generates a
 // private key. No record or lock is created until a signed receipt arrives.
 internal static Pact Draft(string identity,string label,string path,string folder){
   var p=new Pact{id=Guid.NewGuid().ToString("N")+identity,label=label,path=path,export=""};
   p.file=Path.Combine(folder,p.id+".pact");
   return p;
 }
 // A trial has no target, record path, or file permissions. The same
 // signature checks run in memory for both halves of the rehearsal.
 internal bool IsTrial {get;private set;}
 internal bool TrialComplete {get;private set;}
 internal static Pact Trial(){
   return new Pact{IsTrial=true,label="PactLock 配对测试",
     id=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N").Substring(0,24)};
 }
 internal void SaveRecord(string destination){
   Save(destination,"Pact1-record|"+Header()+"|"+Encode(path)+"|"+Encode(export));
 }
 // Short critical sections only. A second window (including the elevated
 // game process) must not activate a record while it is being replaced.
 internal static IDisposable Changes(){
   string gate=Path.GetFullPath(Store)+".changes";
   Directory.CreateDirectory(Path.GetDirectoryName(gate));
   try{return new FileStream(gate,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
   catch(IOException){throw new IOException("无法更新委托。请检查记录文件夹，或等待另一窗口完成操作后刷新。");}
 }
 internal void RequireCurrent(){
   var current=File.Exists(file)?Load(file):null;
   if(current==null||current.id!=id||current.pub!=pub||current.path!=path||current.label!=label||
      current.export!=export||File.Exists(file+".cancelled")||File.Exists(file+".done"))
     throw new Exception("委托已变化，请按 F5 刷新后再试。");
 }
 internal string Request(bool release){
   if(release)return "Pact1-unlock|"+Header();
   if(pub!=null)throw new Exception("委托已有密钥，不能重新配对。");
   return "Pact1-request|"+id+"|"+Encode(label);
 }
 internal string Inbox(bool release){return file+(release?".received-release":".received");}
 // A damaged cached reply must not take away the file import path.
 // Verify again on use. The UI never promotes an unchecked cache entry.
 internal bool ValidToken(string token,bool release){
   if(!File.Exists(token))return false;
   try{Verify(token,release);return true;}
   catch(Exception){return false;}
 }
 internal string Received(bool release){
   string f=Inbox(release);
   return ValidToken(f,release)?f:null;
 }
 internal void CacheToken(string f,string raw,bool release){
   VerifyText(raw,release);
   Directory.CreateDirectory(Path.GetDirectoryName(f));
   if(File.Exists(f)&&!ValidToken(f,release))
     File.Move(f,f+".invalid-"+Guid.NewGuid().ToString("N"));
   Save(f,raw);
 }
 internal void Receive(string raw,bool release){
   if(release){
     if(IsTrial){
       if(pub==null||TrialComplete)throw new Exception("当前没有等待验证的测试许可。");
       VerifyText(raw,true);TrialComplete=true;return;
     }
     if(File.Exists(file+".done")||!File.Exists(file))throw new Exception("委托已结束。");
     CacheToken(Inbox(true),raw,true);return;
   }
   if(pub!=null||(!IsTrial&&(File.Exists(file)||File.Exists(file+".cancelled")||File.Exists(file+".done"))))
     throw new Exception("委托已存在或已结束，不能更换保管人。");
   var fields=VerifyPaired(raw);
   string receipt="Pact1-receipt|"+id+"|"+fields[3];
   var candidate=new Pact{id=id,label=label,pub=fields[2],path=path,file=file,export=""};
   if(IsTrial){pub=candidate.pub;return;}
   candidate.CacheToken(Inbox(false),receipt,false);
   try{candidate.SaveRecord(file);}catch{File.Delete(Inbox(false));throw;}
   pub=candidate.pub;
 }
 internal string[] VerifyPaired(string raw){
   var fields=Parse(raw,"paired",4);
   byte[] blob=D(fields[2]);
   if(fields[1]!=id||blob.Length!=72||B(blob)!=fields[2]||
      !blob.Take(8).SequenceEqual(new byte[]{69,67,83,49,32,0,0,0}))
     throw new Exception("公钥或委托编号无效。");
   string receipt="Pact1-receipt|"+id+"|"+fields[3];
   var candidate=new Pact{id=id,label=label,pub=fields[2],path=path,file=file,export=""};
   candidate.VerifyText(receipt,false);
   return fields;
 }
 public string export;
 public static Pact Load(string f){
   var a=Read(f,"record",6);
   if(a[1].Length!=56||a[1].Any(c=>!Uri.IsHexDigit(c))||D(a[3]).Length!=72)throw new Exception("记录异常。");
   return new Pact{file=f,id=a[1],label=Decode(a[2]),pub=a[3],path=Decode(a[4]),export=Decode(a[5])};
 }
 public static Pact Friend(string f,out string secret){
   if(new FileInfo(f).Length>16384)throw new Exception("文件过大。");
   return FriendText(File.ReadAllText(f),out secret);
 }
 internal static Pact FriendText(string raw,out string secret){
   var a=Parse(raw,"key",5);secret=a[4];
   if(a[1].Length!=56||a[1].Any(c=>!Uri.IsHexDigit(c))||D(secret).Length!=104||D(a[3]).Length!=72)throw new Exception("密钥无效。");
   using(var k=CngKey.Import(D(secret),CngKeyBlobFormat.EccPrivateBlob)){
     if(B(k.Export(CngKeyBlobFormat.EccPublicBlob))!=a[3])throw new Exception("密钥与公钥不一致。");
   }
   string name=Decode(a[2]);
   if(name.Length<1||name.Length>255||Encode(name)!=a[2]||name!=Path.GetFileName(name)||name.Any(c=>char.IsControl(c)||Char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))throw new Exception("名称无效。");
   return new Pact{id=a[1],label=name,pub=a[3]};
 }
 byte[] Message(bool release){return Encoding.UTF8.GetBytes("PactLock/v1/"+(release?"release":"receipt")+"/"+Header());}
 public string Sign(string secret,bool release){
   using(var k=CngKey.Import(D(secret),CngKeyBlobFormat.EccPrivateBlob))
   using(var e=new ECDsaCng(k)){
    e.HashAlgorithm=CngAlgorithm.Sha256;
    return "Pact1-"+(release?"release":"receipt")+"|"+id+"|"+B(e.SignData(Message(release)));
   }
 }
 public void Verify(string f,bool release){
   var a=Read(f,release?"release":"receipt",3);
   VerifyFields(a,release);
 }
 internal void VerifyText(string raw,bool release){
   VerifyFields(Parse(raw,release?"release":"receipt",3),release);
 }
 void VerifyFields(string[] a,bool release){
   byte[] signature=D(a[2]);
   if(a[1]!=id||signature.Length!=64||B(signature)!=a[2])throw new Exception("签名无效或不属于这次委托。");
   using(var k=CngKey.Import(D(pub),CngKeyBlobFormat.EccPublicBlob))
   using(var e=new ECDsaCng(k)){
    e.HashAlgorithm=CngAlgorithm.Sha256;
    if(!e.VerifyData(Message(release),signature))throw new Exception("签名无效或不属于这次委托。");
   }
 }
 public Target Hold(string token,bool resume){
   using(Changes()){
     RequireCurrent();
     string mark=file+".hold";
     if(File.Exists(file+".active"))throw new Exception("该委托已使用。");
     Verify(resume?mark:token,false);
     if(!resume&&File.Exists(export))throw new Exception("请先转交私钥并移除本地副本，或拔下 U 盘。");
     var t=new Target(path,false,true);
     try{
      if(!id.EndsWith(t.id,StringComparison.Ordinal)||t.Locked())throw new Exception("文件已替换或已有权限限制。");
      if(!resume){
       Save(mark,File.ReadAllText(token));
       try{Verify(mark,false);}catch{File.Delete(mark);throw;}
      }
      return t;
     }catch{t.Dispose();throw;}
   }
 }
 // The desktop calls this only after the owner confirms this exact
 // delegation. A received signature alone must never close a live handle.
 internal void ConfirmRelease(string token,string current,System.Collections.Generic.Dictionary<string,Target> holds){
   if(File.Exists(file+".hold")){
     using(Changes()){
       RequireCurrent();
       Target held;holds.TryGetValue(id,out held);
       ReleaseHold(token,held);holds.Remove(id);
     }
   }else Apply(token,true,current);
 }
 public void ReleaseHold(string token,Target t){
   Verify(token,true);Verify(file+".hold",false);
   File.Move(file+".hold",file+".done");
   if(t!=null)t.Dispose();
 }
 // Explicitly retiring a removed original must not touch the replacement.
 internal void CompleteUninstalled(string token){
   using(Changes()){
     RequireCurrent();
     Verify(token,true);
     Verify(file+".active",false);
     if(File.Exists(path))using(var current=new Target(path,false)){
       if(id.EndsWith(current.id,StringComparison.Ordinal))throw new IOException("原程序仍在原处，请刷新后恢复原件。");
     }
     File.Move(file+".active",file+".done");
   }
 }
 public void Apply(string token,bool release,string current){
   using(Changes()){
     RequireCurrent();
     Verify(token,release);
     string marker=file+".active";
     if(File.Exists(file+".hold"))throw new Exception("请使用运行期解锁。");
     if(release){
       if(!File.Exists(marker))throw new Exception("无对应的激活记录。");
       Verify(marker,false);
     }else if(File.Exists(marker))throw new Exception("已有激活记录，不能重复使用。");
     if(!release&&File.Exists(export))throw new Exception("导出的私钥仍在原位置。请交由朋友保管并移除本机副本，或拔下保存密钥的 U 盘。");
     using(var t=new Target(current,true)){
      if(!id.EndsWith(t.id,StringComparison.Ordinal))throw new Exception("文件身份已变，可能已更新或重装，未更改权限。");
      if(release){
        t.Change(false);File.Move(marker,file+".done");
      }else{
        if(t.Locked())throw new Exception("已存在执行限制。");
        Save(marker,File.ReadAllText(token));
        try{Verify(marker,false);t.Change(true);}
        catch{if(!t.Locked())File.Delete(marker);throw;}
      }
     }
   }
 }
}
