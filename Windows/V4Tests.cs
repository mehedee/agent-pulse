using System;
using System.Security.Cryptography;
using System.Text;
static class V4Tests {
 public static void Run(){
  // Signature check round-trip with a throwaway key in the same raw X||Y and r||s formats the release script uses.
  using(var key=CngKey.Create(CngAlgorithm.ECDsaP256,null,new CngKeyCreationParameters{ExportPolicy=CngExportPolicies.AllowPlaintextExport}))
  using(var signer=new ECDsaCng(key)){
   signer.HashAlgorithm=CngAlgorithm.Sha256;
   byte[] blob=key.Export(CngKeyBlobFormat.EccPublicBlob),xy=new byte[64];Array.Copy(blob,8,xy,0,64);
   byte[] data=Encoding.UTF8.GetBytes("{\"version\":\"0.4.1\"}"),sig=signer.SignData(data);
   Checks.Check("Update signature accepted",Updater.Verify(data,sig,xy));
   data[3]^=1;
   Checks.Check("Tampered manifest rejected",!Updater.Verify(data,sig,xy));
   Checks.Check("Truncated signature rejected",!Updater.Verify(data,new byte[10],xy));
  }
  Checks.Check("Release downloads allowed from the current and previous address",Updater.Allowed(Updater.Repo+"releases/download/v1/A.msi")&&Updater.Allowed(Updater.OldRepo+"releases/download/v1/A.msi"));
  Checks.Check("Other download addresses rejected",!Updater.Allowed(null)&&!Updater.Allowed(Updater.Repo+"releases/download/v1/A.zip")&&!Updater.Allowed("https://github.com/mehedee/agent-pulse-releases.evil.com/releases/download/v1/A.msi")&&!Updater.Allowed("https://evil.com/"+Updater.Repo+"releases/download/v1/A.msi"));
  Checks.Check("Newer version detected",Updater.Newer("0.4.1","0.4.0")&&Updater.Newer("0.10.0","0.4.0"));
  Checks.Check("Downgrade and garbage ignored",!Updater.Newer("0.3.9","0.4.0")&&!Updater.Newer("0.4.0","0.4.0")&&!Updater.Newer("x","0.4.0"));
  Checks.Check("Message quoted as one argument",Warmup.Quote("say \"hi\" \\")=="\"say \\\"hi\\\" \\\\\"");
  var o=new Options{strip="weird",flyW=9999,claude=new Schedule{time="25:00",message=new string('a',300),model="bad model;rm",days=new bool[3]}}.Valid();
  Checks.Check("Options sanitised",o.strip=="auto"&&o.flyW==320&&o.claude.time=="09:00"&&o.claude.message.Length==200&&o.claude.model=="haiku"&&o.claude.days.Length==7);
  var d=new Options{codex=new Schedule{message="--yolo",model="-x"}}.Valid();
  Checks.Check("No flag injection",d.codex.message=="yolo"&&d.codex.model=="gpt-6-luna");
  var prior=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Options>("{\"strip\":\"medium\"}").Valid();
  Checks.Check("Existing options keep taskbar and floating topmost defaults",prior.placement=="taskbar"&&prior.strip=="medium"&&prior.floatingTopmost);
  var invalid=new Options{floatingWidth=1,taskbarWidth=900,floatingOpacity=0,placement="bad"}.Valid();
  Checks.Check("Widget options validated",invalid.floatingWidth==220&&invalid.taskbarWidth==720&&invalid.floatingOpacity==45&&invalid.placement=="taskbar");
  Checks.Check("Existing floating settings show both agents and all components",prior.floatingCodex&&prior.floatingClaude&&prior.showBars&&prior.showPercent&&prior.showReset&&prior.showPace);
  var appearance=new Options{floatingCodex=false,floatingClaude=false,showBars=false,showPercent=false}.Valid();
  Checks.Check("Hidden agents and components stay off",!appearance.floatingCodex&&!appearance.floatingClaude&&!appearance.showBars&&!appearance.showPercent);
  Checks.Check("Legacy font defaults",prior.fontFamily=="Segoe UI"&&prior.fontScale==100);
  var font=new Options{fontFamily="",fontScale=500}.Valid();
  Checks.Check("Font preference bounds",font.fontFamily=="Segoe UI"&&font.fontScale==120);
  Checks.Check("Schedule off by default",!new Options().codex.on&&!new Options().claude.on&&new Options().claude.skip);
 }
}
