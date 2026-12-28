using System;
using System.Security.Cryptography;
using System.Text;

static class PlacementTests {
 static bool Gap(string line,out int left,out int right){return PlacementRules.ReadGap(line,0,1032,1920,48,out left,out right);}
 public static void Run(){
  Checks.Check("The desktop is not a full-screen app",PlacementRules.ShellSurface("Progman")&&PlacementRules.ShellSurface("WorkerW"));
  Checks.Check("Start and Task View are not full-screen apps",PlacementRules.ShellSurface("Windows.UI.Core.CoreWindow")&&PlacementRules.ShellSurface("XamlExplorerHostIslandWindow"));
  Checks.Check("Other full-screen windows still hide the bar",!PlacementRules.ShellSurface("Chrome_WidgetWin_1")&&!PlacementRules.ShellSurface("")&&!PlacementRules.ShellSurface(null));
  int left,right;
  Checks.Check("Free taskbar space is read",Gap("0,1032,1920,48,1005,1662",out left,out right)&&left==1005&&right==1662);
  Checks.Check("A full taskbar is a reading, not a failure",Gap("0,1032,1920,48,1700,1662",out left,out right)&&left>=right);
  Checks.Check("Failed probes are not readings",!Gap(null,out left,out right)&&!Gap("unavailable",out left,out right)&&!Gap("0,1032,1920,48,x,1662",out left,out right));
  Checks.Check("A reading from another layout is rejected",!Gap("0,1032,2560,48,1005,1662",out left,out right));
  left=1005;right=1662;PlacementRules.Clamp(ref left,ref right,0,1920,1100,1600);
  Checks.Check("New task buttons and tray icons shrink the space at once",left==1100&&right==1600);
  left=1005;right=1662;PlacementRules.Clamp(ref left,ref right,0,1920,0,0);
  Checks.Check("Missing shell proxies leave the space alone",left==1005&&right==1662);
  Checks.Check("The bar stays through brief probe failures only",PlacementRules.KeepLastGap(true,1)&&PlacementRules.KeepLastGap(true,2)&&!PlacementRules.KeepLastGap(true,3)&&!PlacementRules.KeepLastGap(false,1));
  var log=new PlacementLog();var at=new DateTime(2026,12,28,9,0,0);
  log.Add(at,"a");log.Add(at.AddSeconds(5),"a");
  Checks.Check("Repeated placement entries keep the latest time",log.ToString()=="09:00:05 a");
  for(int i=0;i<20;i++)log.Add(at,"r"+i);
  Checks.Check("Placement history is bounded",log.ToString().Split('\n').Length==8&&log.ToString().EndsWith("r19"));
  Manifests();
 }
 static void Manifests(){
  using(var key=CngKey.Create(CngAlgorithm.ECDsaP256,null,new CngKeyCreationParameters{ExportPolicy=CngExportPolicies.AllowPlaintextExport}))
  using(var signer=new ECDsaCng(key)){
   signer.HashAlgorithm=CngAlgorithm.Sha256;
   byte[] blob=key.Export(CngKeyBlobFormat.EccPublicBlob),xy=new byte[64];Array.Copy(blob,8,xy,0,64);
   Func<string,Updater.Manifest> accept=json=>{var data=Encoding.UTF8.GetBytes(json);return Updater.Accept(data,signer.SignData(data),xy,"0.7.2");};
   const string mac="\"mac\":{\"url\":\"x\",\"sha256\":\"x\",\"size\":1}",win="\"win\":{\"url\":\"x\",\"sha256\":\"x\",\"size\":1}";
   Checks.Check("A Mac-only manifest of this version is up to date",accept("{\"version\":\"0.7.2\","+mac+"}")==null);
   var macOnly=accept("{\"version\":\"0.7.3\","+mac+"}");
   Checks.Check("A newer Mac-only manifest offers nothing to install",macOnly!=null&&macOnly.win==null);
   var both=accept("{\"version\":\"0.7.3\","+mac+","+win+"}");
   Checks.Check("A newer Windows release is offered",both!=null&&both.win!=null);
   bool refused=false;try{accept("{\"notes\":\"x\"}");}catch(System.IO.InvalidDataException){refused=true;}
   Checks.Check("A manifest without a version is refused",refused);
   refused=false;try{Updater.Accept(Encoding.UTF8.GetBytes("{\"version\":\"9.0\"}"),new byte[64],xy,"0.7.2");}catch(System.IO.InvalidDataException){refused=true;}
   Checks.Check("An unsigned manifest is refused",refused);
  }
 }
}
