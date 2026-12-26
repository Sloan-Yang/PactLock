using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;

// This optional entry point never replaces an existing shortcut or the game.
static class Notice {
 static League Read(string id){
  if(id==null||id.Length!=56||id.Any(c=>!Uri.IsHexDigit(c)))
   throw new InvalidDataException("快捷方式中的委托编号不正确。");
  return League.Load(Path.Combine(League.Folder,id+".pact"));
 }

 static int VerifiedCount(League g){
  if(g==null||File.Exists(g.record.file+".done")||File.Exists(g.record.file+".cancelled"))return 0;
  string receipt=File.Exists(g.Marker)?g.Marker:g.Pending;
  if(!File.Exists(receipt))return 0;
  g.record.Verify(receipt,false);
  int missing;
  // Count requires original file identity, the explicit deny ACE and access denied.
  return g.Count(out missing);
 }
 public static bool IsLocked(League g){
  try{return VerifiedCount(g)>0;}
  catch(Exception){return false;}
 }

 public static void AddLeague(League g){
  if(g==null)throw new InvalidOperationException("请先锁定英雄联盟。");
  g=Read(g.record.id);
  if(!IsLocked(g))throw new InvalidOperationException("未核实到生效的游戏限制，请先检查锁定状态。");
  var desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
  if(!Directory.Exists(desktop))throw new DirectoryNotFoundException("没有找到当前用户的桌面。");
  string name="英雄联盟（PactLock）";
  string dest=Path.Combine(desktop,name+".lnk");
  if(File.Exists(dest)){
   name="英雄联盟（PactLock "+g.record.id.Substring(0,8)+"）";
   dest=Path.Combine(desktop,name+".lnk");
   if(File.Exists(dest))throw new IOException("同名快捷方式已存在，原文件未改动。");
  }
  string prompt="在当前用户的桌面创建「"+name+"」？\r\n\r\n从这个入口打开游戏时，会先检查锁定原因。原快捷方式和直接打开 EXE 时的 Windows 提示保持不变。\r\n\r\n请将 PactLock 保留在当前位置。删除新快捷方式即可移除此入口。";
  if(MessageBox.Show(prompt,"PactLock · 创建启动入口",MessageBoxButtons.YesNo,
     MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
  string stage=Path.Combine(desktop,"PactLock-"+Guid.NewGuid().ToString("N")+".lnk");
  object shell=null,link=null;
  bool saved=false;
  try{
   var type=Type.GetTypeFromProgID("WScript.Shell",true);
   shell=Activator.CreateInstance(type);
   link=type.InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{stage});
   Action<string,string> set=(property,value)=>link.GetType().InvokeMember(property,BindingFlags.SetProperty,null,link,new object[]{value});
   set("TargetPath",Application.ExecutablePath);
   set("Arguments","/launch-league "+g.record.id);
   set("WorkingDirectory",Application.StartupPath);
   set("Description","先由 PactLock 核实英雄联盟的锁定状态");
   link.GetType().InvokeMember("Save",BindingFlags.InvokeMethod,null,link,null);
   saved=true;
   File.Move(stage,dest); // Move refuses to replace a shortcut created concurrently.
   saved=false;
  }finally{
   if(link!=null&&Marshal.IsComObject(link))Marshal.ReleaseComObject(link);
   if(shell!=null&&Marshal.IsComObject(shell))Marshal.ReleaseComObject(shell);
   if(saved)File.Delete(stage);
  }
  MessageBox.Show("已创建「"+name+"」。以后请从此入口打开游戏。","PactLock",MessageBoxButtons.OK,MessageBoxIcon.Information);
 }

 internal static Form BuildDialog(bool preview){
   var f=new Form();
   var ink=Color.FromArgb(22,57,55);
   var teal=Color.FromArgb(20,96,82);
   f.Text=preview?"PactLock · 提示预览":"PactLock · 启动受限";
   f.Font=new Font("Microsoft YaHei UI",10);
   f.AutoScaleMode=AutoScaleMode.Dpi;
   f.FormBorderStyle=FormBorderStyle.FixedDialog;
   f.MaximizeBox=f.MinimizeBox=false;
   f.StartPosition=FormStartPosition.CenterScreen;
   f.BackColor=Color.White;
   f.ClientSize=new Size(510,286);
   f.Controls.Add(new Label{Text=preview?"PactLock     /     提示预览":"PactLock     /     英雄联盟",Left=0,Top=0,Width=510,Height=50,
    Padding=new Padding(23,0,0,0),TextAlign=ContentAlignment.MiddleLeft,BackColor=ink,ForeColor=Color.White});
   f.Controls.Add(new Label{Text="PactLock 已锁定你的应用",Left=23,Top=69,Width=470,Height=41,
    ForeColor=ink,Font=new Font(f.Font.FontFamily,16,FontStyle.Bold)});
   f.Controls.Add(new Label{Text="英雄联盟暂时无法启动。\r\n请联系保管人申请解锁，签名防护还需要配套恢复包。",Left=25,Top=119,Width=460,Height=54,ForeColor=ink});
   f.Controls.Add(new Label{Text="打开 PactLock 的「英雄联盟」页，按提示继续解锁。",Left=25,Top=173,Width=464,Height=35,ForeColor=teal});
   var manage=new Button{Text="打开 PactLock",Left=186,Top=219,Width=155,Height=43,DialogResult=DialogResult.OK,
    ForeColor=ink,BackColor=Color.FromArgb(232,241,241),FlatStyle=FlatStyle.Flat};
   var close=new Button{Text="知道了",Left=352,Top=219,Width=133,Height=43,DialogResult=DialogResult.Cancel,
    ForeColor=Color.White,BackColor=teal,FlatStyle=FlatStyle.Flat};
   close.FlatAppearance.BorderSize=manage.FlatAppearance.BorderSize=0;
   f.Controls.Add(close);f.Controls.Add(manage);
   f.AcceptButton=f.CancelButton=close;
   f.Shown+=(s,e)=>{f.Activate();close.Focus();};
   return f;
 }
 internal static bool Explain(bool preview){
   using(var f=BuildDialog(preview))return f.ShowDialog()==DialogResult.OK;
 }
 internal static bool ShowBlocked(Action shown){
   // A background task may open behind Explorer's own error dialog.
   // Raise this notice briefly without dismissing or modifying other windows.
   using(var f=BuildDialog(false))
   using(var timer=new System.Windows.Forms.Timer{Interval=3000}){
     f.TopMost=true;
     timer.Tick+=(s,e)=>{timer.Stop();f.TopMost=false;};
     f.Shown+=(s,e)=>{timer.Start();shown();};
     return f.ShowDialog()==DialogResult.OK;
   }
 }
 public static bool OpenLeague(string id){
  try{
   var g=Read(id);
   int count=VerifiedCount(g);
   if(count>0)return Explain(false);
   string done=g.record.file+".done";
   if(!File.Exists(done)||!File.Exists(g.Permit)||File.Exists(g.Marker)||League.Current()!=null)
    throw new InvalidOperationException("无法确认这次委托已经解除，或已有新的委托。请打开 PactLock 查看状态。");
   g.record.Verify(done,false);
   g.record.Verify(g.Permit,true);
   if(new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
    throw new InvalidOperationException("请以普通用户权限打开这个快捷方式。");
   string exe=Path.Combine(g.root,@"WeGameLauncher\launcher.exe");
   using(var target=new Target(exe,false)){
    if(!Target.CanExecute(exe)||FileVersionInfo.GetVersionInfo(exe).ProductName!="Launcher")
     throw new InvalidOperationException("未能确认 WeGame 启动程序，请检查安装目录。");
    if(MessageBox.Show("本次委托已解除。要启动英雄联盟吗？\r\n\r\n"+exe,"PactLock · 启动游戏",
       MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
     using(var launched=Process.Start(new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)})){}
    }
   }
   return false;
  }catch(Exception e){
   return MessageBox.Show(e.Message+"\r\n\r\n要打开 PactLock 吗？","PactLock · 未启动游戏",
    MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
  }
 }
}
