using System;
using System.IO;
class Fixture {
 static int Main(string[] args) {
  Pact.Store=Path.Combine(Environment.CurrentDirectory,"records");
  if(args[0]=="create"){
    using(var t=new Target(Path.GetFullPath("Demo.exe"),false))
      Pact.Create(t,Path.GetFullPath("temporary.pkey"));
  }else{
    var p=Pact.Load(Directory.GetFiles(Pact.Store,"*.pact")[0]);
    p.Verify("test.receipt",false);p.Verify("test.release",true);
    Console.WriteLine("Windows CNG verified both web signatures.");
    if(Path.GetFileName(Environment.CurrentDirectory).StartsWith("PactInterop-")
      &&p.path==Path.GetFullPath("Demo.exe")){
      bool rejected=false;
      try{p.Apply("test.receipt",false,p.path);}catch{rejected=true;}
      if(!rejected||File.Exists(p.file+".active"))throw new Exception("Exported key must first be moved away");
      File.Move("temporary.pkey","custodian.pkey");
      p.Apply("test.receipt",false,p.path);
      if(Target.CanExecute(p.path))throw new Exception("Missing single-file lock");
      File.Move(p.path,"Moved.exe");
      File.Copy("Fixture.exe",p.path);
      rejected=false;
      try{p.Apply("test.release",true,p.path);}catch{rejected=true;}
      if(!rejected||!Target.CanExecute(p.path))throw new Exception("Release must not affect a replacement file");
      p.Apply("test.release",true,Path.GetFullPath("Moved.exe"));
      if(!Target.CanExecute(Path.GetFullPath("Moved.exe")))throw new Exception("Missing release");
      Console.WriteLine("PASS single-file custody and relocation after replacement");
    }
  }
  return 0;
 }
}
