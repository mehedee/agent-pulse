using System;
using System.Diagnostics;
using System.IO;

using System.Collections.Generic;
using System.Web.Script.Serialization;


class Usage {
 public double? left,week;
 public long reset,weekly,seen,weekSeen;
 public string accountKey,generation;
 public bool WeekFresh(long now){return week.HasValue&&weekly>now&&weekSeen>0&&weekSeen<=now+30&&now-weekSeen<=900;}
 public string status="Waiting for data";
 public static long Now {get{return DateTimeOffset.UtcNow.ToUnixTimeSeconds();}}
 public static string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AgentPulse");
 public static string Profile(int id) {
  if(id<0 || id>99)throw new ArgumentException();
  return Path.Combine(Root,"profile"+id);
 }
 public bool Fresh(long now){return left.HasValue && reset>now && seen<=now+30 && now-seen<=900;}
 public string Percent(long now){
  if(!Fresh(now))return "—";
  return left>0 && left<1?"<1%":Math.Floor(left.Value)+"%";
 }
 public string State(long now){
  if(left.HasValue && reset<=now)return "Checking reset";
  if(left.HasValue && !Fresh(now))return "Stale · refresh needed";
  return status;
 }
 public static object Get(object v,params string[] keys){
  foreach(string key in keys){var d=v as Dictionary<string,object>;if(d==null || !d.TryGetValue(key,out v))return null;}
  return v;
 }
 public static bool Has(object v,string key){var d=v as Dictionary<string,object>;return d!=null&&d.ContainsKey(key);}
 public static object Json(string s){return new JavaScriptSerializer().DeserializeObject(s);}
 static bool Number(object v){return v is int || v is decimal || v is long || v is double;}
 static void Window(Usage u,object w,bool claude,bool weekly){
  object n=Get(w,claude?"used_percentage":"usedPercent"),t=Get(w,claude?"resets_at":"resetsAt");
  if(!Number(n)||!(t is long||t is int))return;
  double used=Convert.ToDouble(n);long at=Convert.ToInt64(t);
  if(used<0||used>100||Double.IsNaN(used)||at<=0||at>Now+(weekly?604800:18000)+300)return;
  if(weekly){u.week=100-used;u.weekly=at;u.weekSeen=u.seen;}else{u.left=100-used;u.reset=at;}
 }
 public static Usage Parse(object data,bool claude){
  var u=new Usage{seen=Now,status="No five-hour reading"};
  if(claude){
   Window(u,Get(data,"rate_limits","five_hour"),true,false);
   Window(u,Get(data,"rate_limits","seven_day"),true,true);
  }else{
   object x=Get(data,"rateLimitsByLimitId","codex")??Get(data,"rateLimits");
   if((Get(x,"limitId")??"codex").ToString()!="codex")return u;
   foreach(string k in new[]{"primary","secondary"}){
    object w=Get(x,k);object d=Get(w,"windowDurationMins");
    if(d is int && ((int)d==300||(int)d==10080))Window(u,w,false,(int)d==10080);
   }
  }
  if(!u.left.HasValue && u.week.HasValue){u.seen=0;u.status="Weekly reading only";}if(u.left.HasValue)u.status=claude?"Claude Code":"Codex · ChatGPT plan";
  return u;
 }
 public static string Exe(bool claude){
  string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
  string f=claude?Path.Combine(home,".local","bin","claude.exe"):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","OpenAI","Codex","bin","codex.exe");
  if(!File.Exists(f))throw new FileNotFoundException();
  return f;
 }
 public static ProcessStartInfo Start(bool claude,int id,string args){
  return StartWithExecutable(claude,id,args,Exe(claude));
 }
 // Build the launch configuration independently of installed-provider discovery.
 internal static ProcessStartInfo StartWithExecutable(bool claude,int id,string args,string executable){
  string dir=Profile(id);Directory.CreateDirectory(dir);
  var s=new ProcessStartInfo(executable,args){UseShellExecute=false,WorkingDirectory=dir};
  if(id!=0){
   string config=Path.Combine(dir,claude?"claude":"codex");Directory.CreateDirectory(config);
   s.EnvironmentVariables[claude?"CLAUDE_CONFIG_DIR":"CODEX_HOME"]=config;
  }
  foreach(string key in new[]{"ANTHROPIC_API_KEY","ANTHROPIC_AUTH_TOKEN","CLAUDE_CODE_OAUTH_TOKEN","OPENAI_API_KEY","CODEX_API_KEY"})s.EnvironmentVariables.Remove(key);
  return s;
 }
 // Use only the read-only app-server handshake. No threads, prompts or raw protocol logs.
 static void Send(Process p,string line){var bytes=System.Text.Encoding.UTF8.GetBytes(line+"\n");p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);p.StandardInput.BaseStream.Flush();}
 public static Usage ReadCodex(int id,bool identity=false){
  try{
   Console.InputEncoding=new System.Text.UTF8Encoding(false);var s=Start(false,id,"app-server");
   s.CreateNoWindow=s.RedirectStandardInput=s.RedirectStandardOutput=s.RedirectStandardError=true;
   using(var p=Process.Start(s)){
    try{
     p.BeginErrorReadLine();
     Send(p,@"{""id"":1,""method"":""initialize"",""params"":{""clientInfo"":{""name"":""agentpulse"",""title"":""AgentPulse"",""version"":""0.4.1""}}}");
     string key=null;var sw=Stopwatch.StartNew();
     while(sw.ElapsedMilliseconds<25000){
      var line=p.StandardOutput.ReadLineAsync();
      if(!line.Wait(Math.Max(1,25000-(int)sw.ElapsedMilliseconds))||line.Result==null)break;
      object msg=Json(line.Result);
      if(Object.Equals(Get(msg,"id"),1)){
       Send(p,@"{""method"":""initialized""}");
       Send(p,@"{""id"":2,""method"":""account/read"",""params"":{""refreshToken"":false}}");
       continue;
      }
      if(Object.Equals(Get(msg,"id"),2)){
       if(Get(msg,"error")!=null)break;
       var account=Get(msg,"result","account");
       key=Key(account,false);
       if(identity)return new Usage{accountKey=key,status=account==null?"Signed out":"Signed in · "+Get(account,"planType")+" · "+Get(account,"email")};
       if(key==null)return new Usage{status="Check Codex account"};
       Send(p,@"{""id"":3,""method"":""account/rateLimits/read"",""params"":null}");
       continue;
      }
      if(!Object.Equals(Get(msg,"id"),3))continue;
      if(Get(msg,"error")!=null||key==null)break;
      var usage=Parse(Get(msg,"result"),false);
      usage.accountKey=key;
      return usage;
     }
    }finally{Assessment.Child(p,"codex");p.StandardInput.Close();if(!p.WaitForExit(1200))p.Kill();}
   }
  }catch(Exception){}
  return new Usage{status="Check Codex sign-in or network"};
 }
 // The status-line protocol names a session, not an authenticated user. Keep the
 // two separate and never store login payloads, emails or plaintext session IDs.
 public static string Hash(string text){
  using(var sha=System.Security.Cryptography.SHA256.Create()){
   return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text))).Replace("-","");
  }
 }
 internal static string Key(object account,bool claude){
  string email=Get(account,"email") as string;
  if(String.IsNullOrWhiteSpace(email))return null;
  if(claude&&!Object.Equals(Get(account,"loggedIn"),true))return null;
  return Hash((claude?"claude:":"codex:")+email.Trim().ToLowerInvariant()+"\n"+Get(account,claude?"orgId":"workspaceId"));
 }
 internal static object ClaudeAccount(int id){
  var s=Start(true,id,"auth status --json");
  s.EnvironmentVariables.Remove("CLAUDECODE");
  s.CreateNoWindow=s.RedirectStandardOutput=s.RedirectStandardError=true;
  using(var p=Process.Start(s)){
   p.BeginErrorReadLine();
   var output=p.StandardOutput.ReadToEndAsync();
   if(!p.WaitForExit(8000)){p.Kill();throw new TimeoutException();}
   Assessment.Child(p,"claude");if(!output.Wait(1000))throw new TimeoutException();
   var result=Json(output.Result);
   if(!(Get(result,"loggedIn") is bool))throw new InvalidDataException();
   return result;
  }
 }
 internal class Binding {
  public string key,epoch=Guid.NewGuid().ToString("N");
  public long checkedAt;
  public bool login;
 }
 static string FileAt(int id,string name){return Path.Combine(Profile(id),name);}
 static T Locked<T>(int id,Func<T> work){
  using(var m=new System.Threading.Mutex(false,@"Local\PulseClaude-"+Hash(Profile(id)))){
   try{if(!m.WaitOne(2000))throw new TimeoutException();}catch(System.Threading.AbandonedMutexException){}
   try{return work();}finally{m.ReleaseMutex();}
  }
 }
 static void Write(int id,string name,object item){
  Directory.CreateDirectory(Profile(id));
  string dst=FileAt(id,name),tmp=dst+Guid.NewGuid().ToString("N");
  try{
   File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(item));
   if(File.Exists(dst))File.Replace(tmp,dst,null);else File.Move(tmp,dst);
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 static Binding Current(int id){
  string path=FileAt(id,"account.json");
  if(!File.Exists(path))return new Binding{epoch="initial"};
  return new JavaScriptSerializer().Deserialize<Binding>(File.ReadAllText(path));
 }
 public static void InvalidateClaude(int id){
  Locked(id,delegate{
   Write(id,"account.json",new Binding{login=true});
   return true;
  });
 }
 // Reject a probe if a login or another account change completed during the CLI call.
 internal static object Verify(int id,Func<object> probe,bool manual,Func<bool> valid=null){
  var before=Current(id);
  if((before.login&&!manual)||(valid!=null&&!valid()))return null;
  object identity=probe();
  string key=Key(identity,true);
  return Locked(id,delegate{
   var b=Current(id);
   if(b.epoch!=before.epoch||(valid!=null&&!valid()))return null;
   if(key!=b.key||b.login)b=new Binding{key=key};
   b.checkedAt=Now;
   Write(id,"account.json",b);
   return identity;
  });
 }
 static bool Verified(Binding b){
  return !b.login&&!String.IsNullOrEmpty(b.key)&&b.checkedAt<=Now+30&&Now-b.checkedAt<=600;
 }
 public static void Capture(int id,string input){
  var parsed=Json(input);
  var u=CaptureFor(id,parsed,delegate{return ClaudeAccount(id);});
  if(u!=null)Console.Write("Claude · "+u.Percent(Now)+" left");
 }
 // Pin the session even on an initial callback with no quotas. A later login
 // rotates its generation. Its old callbacks cannot overwrite the new account.
 internal static Usage CaptureFor(int id,object parsed,Func<object> probe){
  string sid=Get(parsed,"session_id") as string;
  if(String.IsNullOrWhiteSpace(sid))return null;
  string marker=FileAt(id,"session-"+Hash(sid));
  var b=Current(id);
  if(b.login)return null;
  if(File.Exists(marker)&&File.ReadAllText(marker)!=b.epoch)return null;
  if(!File.Exists(marker)||!Verified(b)||Now-b.checkedAt>90){
   if(Verify(id,probe,false)==null)return null;
   b=Current(id);
  }
  if(!Verified(b))return null;
  var u=Parse(parsed,true);
  return Locked(id,delegate{
   var current=Current(id);
   if(!Verified(current)||b.epoch!=current.epoch)return null;
   if(File.Exists(marker)){
    if(File.ReadAllText(marker)!=b.epoch)return null;
   }else File.WriteAllText(marker,b.epoch);
   if(!u.left.HasValue&&!u.week.HasValue)return null;
   var old=ReadClaude(id);
   u.accountKey=b.key;u.generation=b.epoch;
   if(old.accountKey==u.accountKey){
    if(old.Fresh(Now)&&(!u.left.HasValue||old.reset>u.reset||old.seen>u.seen)){
     u.left=old.left;u.reset=old.reset;u.seen=old.seen;
    }
    if(old.WeekFresh(Now)&&(!u.week.HasValue||old.weekly>u.weekly||old.weekSeen>u.weekSeen)){
     u.week=old.week;u.weekly=old.weekly;u.weekSeen=old.weekSeen;
    }
   }
   Write(id,"usage.json",u);return u;
  });
 }
 static string ClaudeConfig(int id){
  if(id>0)return Path.Combine(Profile(id),"claude");
  string dir=Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
  return String.IsNullOrEmpty(dir)?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".claude"):dir;
 }
 // The sign-in token is sent only to api.anthropic.com and never stored.
 // shortcut: undocumented endpoint, replace it if Claude Code gets a supported usage command.
 static string ClaudeToken(int id){
  string file=Path.Combine(ClaudeConfig(id),".credentials.json");
  if(!File.Exists(file))return null;
  return Get(Json(File.ReadAllText(file)),"claudeAiOauth","accessToken") as string;
 }
 static ClaudeCheck.Reply ClaudeRequest(string token){
  System.Net.ServicePointManager.SecurityProtocol|=System.Net.SecurityProtocolType.Tls12;
  var req=(System.Net.HttpWebRequest)System.Net.WebRequest.Create("https://api.anthropic.com/api/oauth/usage");
  req.Headers["Authorization"]="Bearer "+token;
  req.Headers["anthropic-beta"]="oauth-2025-04-20";
  req.UserAgent="AgentPulse";
  req.Timeout=req.ReadWriteTimeout=15000;
  try{
   using(var r=(System.Net.HttpWebResponse)req.GetResponse())using(var s=new StreamReader(r.GetResponseStream())){
    object usage=null;
    try{usage=Json(s.ReadToEnd());}catch(ArgumentException){}catch(InvalidOperationException){}
    return new ClaudeCheck.Reply{http=(int)r.StatusCode,usage=usage};
   }
  }catch(System.Net.WebException ex){
   using(var r=ex.Response as System.Net.HttpWebResponse)
    return new ClaudeCheck.Reply{http=r==null?(int?)null:(int)r.StatusCode};
  }catch(IOException){return new ClaudeCheck.Reply();}
 }
 // valid stops a renewal when the provider was paused, removed or switched while the check was running.
 public static ClaudeStatus CheckClaude(int id,bool allowRenewal,bool manual,string model,Func<bool> valid,out Usage reading){
  string attempts=FileAt(id,"claude-renewal.txt");
  var check=new ClaudeCheck{
   token=()=>ClaudeToken(id),request=ClaudeRequest,
   attempted=()=>File.Exists(attempts)?File.ReadAllText(attempts):null,
   remember=mark=>{Directory.CreateDirectory(Profile(id));File.WriteAllText(attempts,mark);},
   renew=reserve=>Warmup.Renew(id,model,valid,reserve)
  };
  object usage;
  var status=check.Run(allowRenewal&&ClaudeStatus.WindowRunning(ReadClaude(id),Now),manual,out usage);
  reading=usage==null||(valid!=null&&!valid())?null:CaptureFor(id,StatusShape(usage,Current(id).epoch),delegate{return ClaudeAccount(id);});
  return status;
 }
 // For scheduled first messages: never renews, and a failed check stops the run as before.
 public static Usage PollClaude(int id){
  Usage reading;
  var status=CheckClaude(id,false,false,null,null,out reading);
  if(status.outcome!="ok"&&status.outcome!="signedOut")throw new InvalidOperationException(status.Detail());
  return reading;
 }
 // Reshape the usage response into the status-line payload CaptureFor already validates and binds to the account.
 // The session id carries the binding epoch so a later login gets a fresh marker instead of a rejected stale one.
 internal static object StatusShape(object usage,string epoch){
  var limits=new Dictionary<string,object>();
  foreach(string k in new[]{"five_hour","seven_day"}){
   object n=Get(usage,k,"utilization");DateTimeOffset at;
   if(Number(n)&&DateTimeOffset.TryParse(Get(usage,k,"resets_at") as string,System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out at))
    limits[k]=new Dictionary<string,object>{{"used_percentage",Convert.ToDouble(n)},{"resets_at",at.ToUnixTimeSeconds()}};
  }
  return new Dictionary<string,object>{{"session_id","oauth-usage-"+epoch},{"rate_limits",limits}};
 }
 public static Usage ReadClaude(int id){
  try{
   var b=Current(id);
   if(b.login)return new Usage{status="Verify sign-in in Settings"};
   if(!Verified(b))return new Usage{status="Check Claude sign-in"};
   string path=FileAt(id,"usage.json");
   if(!File.Exists(path))return new Usage{status="Awaiting Claude reading",accountKey=b.key};
   var v=new JavaScriptSerializer().Deserialize<Usage>(File.ReadAllText(path));
   if(v!=null&&v.accountKey==b.key&&v.generation==b.epoch){
    if(!(v.left>=0&&v.left<=100&&v.reset>0&&v.reset<=Now+18300&&v.seen>0&&v.seen<=Now+30))v.left=null;
    if(!(v.week>=0&&v.week<=100&&v.weekly>0&&v.weekly<=Now+605100&&v.weekSeen>0&&v.weekSeen<=Now+30))v.week=null;
    v.status=v.left.HasValue?"Claude Code":v.week.HasValue?"Weekly reading only":"Invalid Claude reading";
    return v;
   }
   return new Usage{status="Awaiting new session",accountKey=b.key};
  }catch(Exception){return new Usage{status="Cannot read Claude snapshot"};}
 }

 public static string Alert(Usage prev,Usage next,long now,int threshold=10){
  if(!next.Fresh(now)||prev==null||prev.accountKey!=next.accountKey||!prev.left.HasValue)return null;
  if(prev.reset<=now && next.reset>prev.reset && next.left>prev.left)return "Allowance restored · "+next.Percent(now)+" left";
  if(prev.reset==next.reset && ((prev.left>threshold && next.left<=threshold)||(prev.left>0 && next.left==0)))return next.Percent(now)+" remaining";
  return null;
 }
}












