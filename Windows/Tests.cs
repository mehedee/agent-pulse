using System;
using System.IO;
class Checks {
 static int total;
 public static void Check(string label,bool ok){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);total++;}
 static void Main(){
  long n=Usage.Now;
  string a="{\"rate_limits\":{\"five_hour\":{\"used_percentage\":92,\"resets_at\":"+(n+600)+"},\"seven_day\":{\"used_percentage\":30,\"resets_at\":"+(n+3600)+"}},\"secret\":\"ignored-test-data\"}";
  string c="{\"rateLimitsByLimitId\":{\"codex\":{\"secondary\":{\"windowDurationMins\":300,\"usedPercent\":12,\"resetsAt\":"+(n+600)+"},\"primary\":{\"windowDurationMins\":10080,\"usedPercent\":44,\"resetsAt\":"+(n+3600)+"}}}}";
  var x=Usage.Parse(Usage.Json(a),true);var y=Usage.Parse(Usage.Json(c),false);
  Check("Claude used to remaining",x.Percent(n)=="8%"&&x.week==70);
  Check("Codex windows by duration",y.Percent(n)=="88%"&&y.week==56);
  Check("Threshold",Usage.Alert(y,x,n)!=null);
  Check("No repeat",Usage.Alert(x,x,n)==null);
  Check("Expired",!x.Fresh(n+600)&&x.Percent(n+600)=="—");
  Check("No early reset",Usage.Alert(x,y,n)==null);
  y.reset=n+1200;
  Check("Confirmed reset",Usage.Alert(x,y,n+601)!=null);
  Check("Stale",y.Fresh(y.seen+900)&&!y.Fresh(y.seen+901));
  Check("Missing",!Usage.Parse(Usage.Json("{}"),false).Fresh(n));
  Check("Invalid",!Usage.Parse(Usage.Json(a.Replace("92,","110,")),true).Fresh(n));
  Check("Zero distinct",Usage.Parse(Usage.Json(a.Replace("92,","100,")),true).Percent(n)=="0%");
  Check("Full",Usage.Parse(Usage.Json(a.Replace("92,","0,")),true).Percent(n)=="100%");
  Check("Different bucket",!Usage.Parse(Usage.Json(c.Replace("codex","other")),false).Fresh(n));
  Usage.Root=Path.Combine(Path.GetTempPath(),"AgentPulse-test-"+Guid.NewGuid().ToString("N"));
  try{
   string dir=Usage.Profile(3);
   Directory.CreateDirectory(dir);
   string cfg=Path.Combine(dir,"settings.json"),cmd=MonitorConfig.Command(Path.Combine(dir,"PulseStatus.exe"),3);
   string original="{\r\n  \"theme\": \"dark\", \"nested\": {\"keep\": true}\r\n}";
   File.WriteAllText(cfg,original);
   MonitorConfig.Set(cfg,cmd,true);MonitorConfig.Set(cfg,cmd,true);
   Check("Monitor enabled once",MonitorConfig.State(cfg,cmd)=="Enabled");
   Check("Other settings preserved",Object.Equals(Usage.Get(Usage.Json(File.ReadAllText(cfg)),"nested","keep"),true));
   MonitorConfig.Set(cfg,cmd,false);
   Check("Exact round trip",File.ReadAllText(cfg)==original);
   string custom="{\"statusLine\":{\"type\":\"command\",\"command\":\"custom\"}}";
   File.WriteAllText(cfg,custom);try{MonitorConfig.Set(cfg,cmd,true);}catch(InvalidOperationException){}
   Check("Custom command protected",File.ReadAllText(cfg)==custom);
   File.WriteAllText(cfg,"{bad");try{MonitorConfig.Set(cfg,cmd,true);}catch(InvalidOperationException){}
   Check("Invalid file preserved",File.ReadAllText(cfg)=="{bad");
   File.Delete(cfg);MonitorConfig.Set(cfg,cmd,true);MonitorConfig.Set(cfg,cmd,false);
   Check("New config lifecycle",File.ReadAllText(cfg)=="{}");
   y.reset=x.reset;Check("Threshold selection",Usage.Alert(y,x,n,5)==null && Usage.Alert(y,x,n,15)!=null);
   ProviderTests.Capture(1,a);ProviderTests.Capture(1,a);
   Check("Profile isolation",!Usage.ReadClaude(0).Fresh(n)&&Usage.ReadClaude(1).week==70);
   Check("No raw envelope",!File.ReadAllText(Path.Combine(Usage.Profile(1),"usage.json")).Contains("ignored-test-data"));
   Check("Separate homes",Usage.StartWithExecutable(false,1,"login","codex.exe").EnvironmentVariables["CODEX_HOME"]!=Usage.StartWithExecutable(false,2,"login","codex.exe").EnvironmentVariables["CODEX_HOME"]);
   Check("Separate Claude configs",Usage.StartWithExecutable(true,1,"auth login","claude.exe").EnvironmentVariables["CLAUDE_CONFIG_DIR"]!=Usage.StartWithExecutable(true,2,"auth login","claude.exe").EnvironmentVariables["CLAUDE_CONFIG_DIR"]);
   var widget=new Options().widget;
   Check("Two-row default",widget.maxRows==2&&widget.maxHeight==40);
   Check("Explicit height honors the shell",widget.SurfaceHeight(64)==40&&widget.SurfaceHeight(28)==28);
   Check("Used is complementary and clamped",WidgetPreferences.Amount(34,true)==66&&WidgetPreferences.Amount(-1,true)==100);
   Check("Reset wording",WidgetPreferences.Duration(169200)=="1d 23h"&&WidgetPreferences.Duration(7500)=="2h 5m"&&WidgetPreferences.Duration(1860)=="31m"&&WidgetPreferences.Duration(59)=="<1m");
   Check("Shell and font cap widget rows",widget.Rows(38,15)==2&&widget.Rows(31,15)==1&&widget.Rows(9,15)==0);
   Check("Clock supports midnight and noon",widget.Clock(new DateTime(2026,12,23,0,0,0))=="00:00");
   widget.clock12=true;
   Check("Twelve-hour clock boundaries",widget.Clock(new DateTime(2026,12,23,0,0,0))=="12:00 AM"&&widget.Clock(new DateTime(2026,12,23,12,0,0))=="12:00 PM"&&widget.Clock(new DateTime(2026,12,23,12,0,0),true)=="Wed 12:00 PM");
   Check("One level decides the color",WidgetPreferences.Level(10,10)=="critical"&&WidgetPreferences.Level(11,10)=="low"&&WidgetPreferences.Level(30,10)=="low"&&WidgetPreferences.Level(31,10)=="ok"&&WidgetPreferences.Level(null,10)=="none");
   Check("Never more than two rows",new WidgetPreferences{maxRows=4,maxHeight=112}.Valid().Rows(112,14)==2&&new WidgetPreferences().Rows(40,16,true)==1);
   Check("Provider order",WidgetPreferences.Order("codex",new double?[]{50,5})[0]==0&&WidgetPreferences.Order("claude",new double?[]{5,50})[0]==1&&WidgetPreferences.Order("lowest",new double?[]{50,5})[0]==1&&WidgetPreferences.Order("lowest",new double?[]{50,null})[0]==0);
   Check("Unknown layout choices fall back",new WidgetPreferences{layout="x",lineBars="x",order="x"}.Valid().layout=="window");
   var old=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Options>("{\"showBars\":false}").Valid();
   Check("Widget migration preserves existing choices",!old.showBars&&old.widget.maxRows==2&&old.widget.fill=="off"&&old.widget.lineBars=="inline"&&old.renewClaude);
   var lowRule=new AlertRule{window="weekly",value=25};
   var highWeek=new Usage{week=30,weekly=n+600,weekSeen=n-60,accountKey="sample"};
   var lowWeek=new Usage{week=22,weekly=n+600,weekSeen=n,accountKey="sample"};
   Check("Weekly alert crosses custom limit",lowRule.For(1,true)&&!lowRule.For(1,false)&&lowRule.Trigger(highWeek,lowWeek,true,n));
   Check("A stale weekly sample cannot alert",!lowRule.Trigger(highWeek,lowWeek,true,n+901));
   var resetRule=new AlertRule{kind="reset",window="weekly"};
   var resetWeek=new Usage{week=96,weekly=n+9000,weekSeen=n+601,accountKey="sample"};
   Check("Weekly reset requires fresh increase and boundary",!resetRule.Trigger(lowWeek,resetWeek,true,n)&&resetRule.Trigger(lowWeek,resetWeek,true,n+601));
   resetWeek.accountKey="another";
   Check("Weekly reset rejects a different account",!resetRule.Trigger(lowWeek,resetWeek,true,n+601));
   var quiet=new AlertPreferences{quiet=true};
   Check("Quiet hours span midnight",quiet.QuietAt(new DateTime(2026,12,23,23,0,0))&&quiet.QuietAt(new DateTime(2026,12,24,7,0,0))&&!quiet.QuietAt(new DateTime(2026,12,24,8,0,0)));
   string reason;
   Check("Quiet delivery is claimed without notifying",!PulseState.ClaimRule(1,"sample",n+600,n,lowRule.id,true,0,true,out reason)&&reason==null);
   Check("Quiet delivery stays deduplicated",!PulseState.ClaimRule(1,"sample",n+600,n+10,lowRule.id,true,0,false,out reason)&&reason==null);
   var reminder=new Schedule{action="reminder",on=true,time="09:00",days=new[]{true,true,true,true,true,false,false}};
   var friday=new DateTime(2026,12,25,9,1,0);
   Check("Schedule dry run advances past unscheduled days",Warmup.Next(reminder,friday)==new DateTime(2026,12,28,9,0,0));
   var registration=new Schedule{profile=3,registration=Guid.NewGuid().ToString("N")};
   Check("Stale tasks cannot run changed schedules",!Warmup.MatchesRegistration(registration,3,null)&&
    !Warmup.MatchesRegistration(registration,2,registration.registration)&&Warmup.MatchesRegistration(registration,3,registration.registration));
   Check("Legacy scheduled jobs remain compatible",Warmup.MatchesRegistration(new Schedule(),0,null));
   ProviderTests.Run();StateTests.Run();V4Tests.Run();ClaudeTests.Run();PlacementTests.Run();
  }finally{Directory.Delete(Usage.Root,true);}
  Console.WriteLine(total+" checks passed");
 }
}
