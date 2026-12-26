using System;
using System.IO;
using System.ComponentModel;
using System.Diagnostics;
class GameTest {
 static int Main(string[] files){
  int bad=0;
  foreach(string f in files) {
    var path=Path.GetFullPath(f);var before=new FileInfo(path);
    long size=before.Length; DateTime stamp=before.LastWriteTimeUtc;
    bool denied=false;
    using(var hold=new Target(path,false,true)){
      try{using(var p=Process.Start(new ProcessStartInfo(path){UseShellExecute=false})){Console.WriteLine("Unexpected start");return 2;}}
      catch(Win32Exception e){denied=e.NativeErrorCode==32;Console.WriteLine(Path.GetFileName(path)+" blocked="+denied+" Win32="+e.NativeErrorCode);}
    }
    using(var check=File.OpenRead(path)){
      if(!denied||check.Length!=size||File.GetLastWriteTimeUtc(path)!=stamp)bad++;
    }
  }
  return bad;
 }
}
