using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// v0.4 preferences that the original CSV selection row does not carry. Shared by AgentPulse.exe and PulseStatus.exe.
class Schedule {
 public bool on;
 public string action="message";
 public string registration="";
 public int? profile;
 public string time="09:00";
 public bool[] days={true,true,true,true,true,false,false}; // Monday first
 public string message="hi";
 public string model;
 public bool skip=true;
}
class Options {
 public string strip="auto";          // auto | compact | medium
 public double flyW=320,flyH=330;
 public string placement="taskbar";
 public bool floatingTopmost=true;
 public string fontFamily="Segoe UI";
 public int fontScale=100;
 public bool floatingCodex=true,floatingClaude=true,showBars=true,showPercent=true,showReset=true,showPace=true;
 public int floatingWidth=420,taskbarWidth=420,floatingOpacity=85;
 public int? floatingX,floatingY;
 public bool autoUpdate=true;
 public bool renewClaude=true;
 public string skipVersion="";
 public long lastCheck;
 public WidgetPreferences widget=new WidgetPreferences();
 public AlertPreferences alertRules=new AlertPreferences();
 public bool widgetHidden;
 public bool connectedCodex=true,connectedClaude=true;
 public bool Connected(int provider){return provider==0?connectedCodex:connectedClaude;}
 public void SetConnected(int provider,bool enabled){if(provider==0)connectedCodex=enabled;else connectedClaude=enabled;}
 public Schedule codex=new Schedule{model="gpt-6-luna"},claude=new Schedule{model="haiku"};
 static string FilePath{get{return Path.Combine(Usage.Root,"options.json");}}
 public static Options Load(){
  try{
   if(File.Exists(FilePath)){var o=new JavaScriptSerializer().Deserialize<Options>(File.ReadAllText(FilePath));if(o!=null)return o.Valid();}
  }catch(Exception){}
  return new Options();
 }
 public Options Valid(){
  if(strip!="compact"&&strip!="medium"&&strip!="custom")strip="auto";
  if(placement!="floating")placement="taskbar";
  if(String.IsNullOrWhiteSpace(fontFamily)||fontFamily.Length>100)fontFamily="Segoe UI";
  fontScale=Math.Max(85,Math.Min(120,fontScale));
  floatingWidth=Math.Max(220,Math.Min(720,floatingWidth));
  taskbarWidth=Math.Max(320,Math.Min(720,taskbarWidth));
  floatingOpacity=Math.Max(45,Math.Min(100,floatingOpacity));
  if(Double.IsNaN(flyW)||flyW<260||flyW>560)flyW=320;
  if(Double.IsNaN(flyH)||flyH<160||flyH>1400)flyH=330;
  if(skipVersion==null)skipVersion="";
  widget=(widget??new WidgetPreferences()).Valid();
  alertRules=(alertRules??new AlertPreferences()).Valid();
  codex=Fix(codex,"gpt-6-luna");claude=Fix(claude,"haiku");
  return this;
 }
 static Schedule Fix(Schedule s,string model){
  if(s==null)s=new Schedule();
  if(s.action!="reminder")s.action="message";
  Guid registration;
  if(!String.IsNullOrEmpty(s.registration)&&!Guid.TryParseExact(s.registration,"N",out registration)){s.registration="";s.on=false;}
  if(s.profile<0||s.profile>99)s.profile=null;
  if(s.time==null||!Regex.IsMatch(s.time,"^([01][0-9]|2[0-3]):[0-5][0-9]$"))s.time="09:00";
  if(s.days==null||s.days.Length!=7)s.days=new[]{true,true,true,true,true,false,false};
  // A leading dash would be parsed as a CLI flag.
  s.message=(s.message??"").TrimStart('-',' ');
  if(String.IsNullOrWhiteSpace(s.message))s.message="hi";
  if(s.message.Length>200)s.message=s.message.Substring(0,200);
  if(String.IsNullOrWhiteSpace(s.model)||!Regex.IsMatch(s.model,@"^[A-Za-z0-9][A-Za-z0-9._\-]{0,63}$"))s.model=model;
  return s;
 }
 public void Save(){
  Directory.CreateDirectory(Usage.Root);
  string tmp=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(Valid()),new UTF8Encoding(false));
   if(File.Exists(FilePath)){
    string backup=FilePath+".pre-0.6.1";
    if(!File.Exists(backup)&&File.ReadAllText(FilePath).IndexOf("\"layoutVersion\"",StringComparison.Ordinal)<0)
     File.Copy(FilePath,backup,false);
    File.Replace(tmp,FilePath,null);
   }else File.Move(tmp,FilePath);
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
}

// Scheduled first message: one short prompt at a set time so the 5-hour window starts then.
static class Warmup {
 class Result {public long at,reset;public bool ok;public string text;}
 static string ResultFile(bool claude,int id){return Path.Combine(Usage.Profile(id),"warmup-"+(claude?"claude":"codex")+".json");}
 public static string Last(bool claude,int id){
  try{
   var r=new JavaScriptSerializer().Deserialize<Result>(File.ReadAllText(ResultFile(claude,id)));
   return DateTimeOffset.FromUnixTimeSeconds(r.at).LocalDateTime.ToString("ddd HH:mm")+" · "+r.text;
  }catch(Exception){return "Never run";}
 }
 static string Record(bool claude,int id,bool ok,string text,long reset=0){
  try{
   Directory.CreateDirectory(Usage.Profile(id));
   File.WriteAllText(ResultFile(claude,id),new JavaScriptSerializer().Serialize(new Result{at=Usage.Now,ok=ok,text=text,reset=reset}));
  }catch(Exception){}
  return text;
 }
 static bool RanToday(bool claude,int id){
  try{
   var r=new JavaScriptSerializer().Deserialize<Result>(File.ReadAllText(ResultFile(claude,id)));
   return r.ok&&DateTimeOffset.FromUnixTimeSeconds(r.at).LocalDateTime.Date==DateTime.Today;
  }catch(Exception){return false;}
 }
 // CommandLineToArgvW quoting so a user message is passed as one argument.
 public static string Quote(string s){
  var b=new StringBuilder("\"");int slashes=0;
  foreach(char c in s){
   if(c=='\\'){slashes++;continue;}
   if(c=='"'){b.Append('\\',slashes*2+1);b.Append('"');}
   else {b.Append('\\',slashes);b.Append(c);}
   slashes=0;
  }
  b.Append('\\',slashes*2);b.Append('"');return b.ToString();
 }
 static Usage Read(bool claude,int id){return claude?(Usage.PollClaude(id)??new Usage()):Usage.ReadCodex(id);}
 public static bool MatchesRegistration(Schedule schedule,int id,string registration){
  return (!schedule.profile.HasValue||schedule.profile.Value==id)&&
   String.Equals(schedule.registration??"",registration??"",StringComparison.Ordinal);
 }
 public static DateTime? Next(Schedule schedule,DateTime now){
  if(!schedule.on)return null;
  var time=TimeSpan.Parse(schedule.time);
  for(int offset=0;offset<=7;offset++){
   var candidate=now.Date.AddDays(offset)+time;
   if(candidate>=now&&schedule.days[((int)candidate.DayOfWeek+6)%7]&&!TimeZoneInfo.Local.IsInvalidTime(candidate))return candidate;
  }
  return null;
 }
 // One short prompt through the provider CLI, without tools or a saved session. Null means it was answered.
 static string Send(bool claude,int id,string message,string model,int timeout){
  string name=claude?"Claude":"Codex";
  string tmp=Path.Combine(Path.GetTempPath(),"agentpulse-start-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(tmp);
  try{
   string args=claude
    ?"-p "+Quote(message)+" --model "+model+" --max-turns 1 --tools \"\" --safe-mode --strict-mcp-config --no-session-persistence --output-format json"
    :"exec -m "+model+" -c model_reasoning_effort=low -s read-only --skip-git-repo-check --ephemeral -C "+Quote(tmp)+" "+Quote(message);
   var p=Usage.Start(claude,id,args);
   p.WorkingDirectory=tmp;p.CreateNoWindow=true;p.RedirectStandardOutput=p.RedirectStandardError=true;p.RedirectStandardInput=true;
   p.EnvironmentVariables.Remove("CLAUDECODE");
   using(var proc=Process.Start(p)){
    proc.StandardInput.Close();
    var output=proc.StandardOutput.ReadToEndAsync();var error=proc.StandardError.ReadToEndAsync();
    if(!proc.WaitForExit(timeout)){try{proc.Kill();}catch(Exception){}return "Failed · "+name+" did not answer in "+timeout/60000+" min";}
    output.Wait(2000);
    bool ok=proc.ExitCode==0;
    if(claude&&ok){var r=Usage.Json(output.Result);ok=Object.Equals(Usage.Get(r,"is_error"),false);}
    return ok?null:"Failed · "+name+" returned an error (exit "+proc.ExitCode+")";
   }
  }finally{try{Directory.Delete(tmp,true);}catch(Exception){}}
 }
 // Shares the first-message lock, so a renewal and a scheduled start never send together.
 public static bool Renew(int id,string model,Func<bool> valid,Action reserve){
  using(var m=new System.Threading.Mutex(false,@"Local\AgentPulse.Warmup.claude."+id)){
   try{if(!m.WaitOne(0))return false;}catch(System.Threading.AbandonedMutexException){}
   try{
    if((valid!=null&&!valid())||!Options.Load().Connected(1))return false;
    Usage.Exe(true);
    reserve();
    return Send(true,id,"hi",model,60000)==null;
   }catch(Exception){return false;}
   finally{m.ReleaseMutex();}
  }
 }
 public static string Run(bool claude,int id,bool manual,string registration=null){
  var o=Options.Load();var s=claude?o.claude:o.codex;
  if(!o.Connected(claude?1:0)||s.action!="message"||(!manual&&!MatchesRegistration(s,id,registration)))
   return "Skipped · scheduled provider or action changed";
  using(var m=new System.Threading.Mutex(false,@"Local\AgentPulse.Warmup."+(claude?"claude":"codex")+"."+id)){
   try{if(!m.WaitOne(1000))return "Skipped · another run is in progress";}catch(System.Threading.AbandonedMutexException){}
   try{
    if(!manual){
     if(!s.on)return Record(claude,id,false,"Skipped · schedule is off");
     var late=DateTime.Now-(DateTime.Today+TimeSpan.Parse(s.time));
     // A late send would put the reset at the wrong time, so catch-up is limited to an hour.
     if(late<TimeSpan.FromMinutes(-2)||late>TimeSpan.FromMinutes(60))return Record(claude,id,false,"Skipped · more than 60 min late");
     if(!s.days[((int)DateTime.Now.DayOfWeek+6)%7])return Record(claude,id,false,"Skipped · not a scheduled day");
     if(RanToday(claude,id))return "Skipped · already ran today";
    }
    var before=Read(claude,id);long now=Usage.Now;
    if(before.WeekFresh(now)&&before.week<=0)return Record(claude,id,false,"Skipped · weekly limit reached");
    if(s.skip&&before.Fresh(now)&&before.left<100)return Record(claude,id,false,"Skipped · a window is already running until "+DateTimeOffset.FromUnixTimeSeconds(before.reset).LocalDateTime.ToString("HH:mm"),before.reset);
    if(claude){
     var who=Usage.ClaudeAccount(id);
     if(!Object.Equals(Usage.Get(who,"loggedIn"),true))return Record(claude,id,false,"Failed · Claude is signed out");
    }
    if(!manual){
     var latest=Options.Load();
     var saved=claude?latest.claude:latest.codex;
     if(!latest.Connected(claude?1:0)||!saved.on||saved.action!="message"||!MatchesRegistration(saved,id,registration))
      return "Skipped · scheduled provider or action changed";
    }
    string failure=Send(claude,id,s.message,s.model,180000);
    if(failure!=null)return Record(claude,id,false,failure);
    System.Threading.Thread.Sleep(15000);
    var after=Read(claude,id);
    if(after.Fresh(Usage.Now))return Record(claude,id,true,"Sent · window resets "+DateTimeOffset.FromUnixTimeSeconds(after.reset).LocalDateTime.ToString("HH:mm"),after.reset);
    return Record(claude,id,true,"Sent · new reset time not confirmed yet");
   }finally{try{m.ReleaseMutex();}catch(Exception){}}
  }
 }
 // Windows Task Scheduler entry per provider. StartWhenAvailable lets a missed run catch up after sleep.
 public static void Register(bool claude,int id,Schedule s,string helper){
  string name="AgentPulse\\Start "+(claude?"Claude":"Codex");
  if(s.action!="message"||!s.on||Array.IndexOf(s.days,true)<0){
   int deleted=Schtasks("/Delete /F /TN "+Quote(name));
   if(deleted!=0&&Schtasks("/Query /TN "+Quote(name))==0)throw new InvalidOperationException("Could not remove the old Windows task.");
   return;
  }
  string[] dayNames={"Monday","Tuesday","Wednesday","Thursday","Friday","Saturday","Sunday"};
  var days=new StringBuilder();for(int i=0;i<7;i++)if(s.days[i])days.Append("<"+dayNames[i]+"/>");
  string start=DateTime.Today.ToString("yyyy-MM-dd")+"T"+s.time+":00";
  string xml="<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"+
   "<RegistrationInfo><Description>AgentPulse scheduled first message</Description></RegistrationInfo>"+
   "<Triggers><CalendarTrigger><StartBoundary>"+start+"</StartBoundary><Enabled>true</Enabled><ScheduleByWeek><DaysOfWeek>"+days+"</DaysOfWeek><WeeksInterval>1</WeeksInterval></ScheduleByWeek></CalendarTrigger></Triggers>"+
   "<Principals><Principal id=\"Author\"><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>"+
   "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><StartWhenAvailable>true</StartWhenAvailable><ExecutionTimeLimit>PT10M</ExecutionTimeLimit><Enabled>true</Enabled></Settings>"+
   "<Actions Context=\"Author\"><Exec><Command>"+System.Security.SecurityElement.Escape(helper)+"</Command><Arguments>warmup "+(claude?"claude":"codex")+" "+id+
    (String.IsNullOrEmpty(s.registration)?"":" "+s.registration)+"</Arguments></Exec></Actions></Task>";
  string file=Path.Combine(Path.GetTempPath(),"agentpulse-task-"+Guid.NewGuid().ToString("N")+".xml");
  try{File.WriteAllText(file,xml,Encoding.Unicode);if(Schtasks("/Create /F /TN "+Quote(name)+" /XML "+Quote(file))!=0)throw new InvalidOperationException("Task Scheduler refused the schedule.");}
  finally{File.Delete(file);}
 }
 static int Schtasks(string args){
  using(var p=Process.Start(new ProcessStartInfo("schtasks.exe",args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true})){
   p.StandardOutput.ReadToEnd();p.StandardError.ReadToEnd();
   if(!p.WaitForExit(15000)){p.Kill();return -1;}
   return p.ExitCode;
  }
 }
}
