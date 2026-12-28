using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class Pulse {
 readonly int[] generation=new int[2];
 readonly bool[] loggingIn=new bool[2];
 readonly string[] accounts={"Checking…","Checking…"};
 int failures;
 long verifyAt,claudePoll;
 bool checkingClaude,renewClaudeNow,renewingClaude;
 ClaudeStatus claudeStatus;
 int claudeFailures;
 // Text for a failed Claude check, or null while the last check was fine.
 string ClaudeProblem(int j){return j==1&&!paused[1]&&claudeStatus!=null&&claudeStatus.outcome!="ok"?claudeStatus.Detail():null;}
 void RenewClaude(){
  if(renewingClaude||!opt.Connected(1)||paused[1])return;
  renewClaudeNow=renewingClaude=true;verifyAt=claudeNext=claudePoll=0;Tick();
  if(showing>=0)FillCards();
 }
 TextBlock[] healthRows=new TextBlock[2];
 TextBlock resources;
 TimeSpan lastCpu;
 long cpuAt;
 string cpuText="Sampling CPU";
 string monitorStatus;
 static string LocalTime(long time){
  return time>0 && time<253402300800L?DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime.ToString("ddd HH:mm:ss"):"—";
 }
 void ResetProfile(int j){
  System.Threading.Interlocked.Increment(ref generation[j]);
  last[j]=null;
  alertBaseline[j]=null;
  barResetUntil[j]=0;barResetText[j]=null;lastNotification[j]=null;
  lowFillStart[j]=System.DateTime.MinValue;
  accounts[j]="Checking…";
  data[j]=new Usage{status=paused[j]?"Disconnected":"Waiting for data"};
  if(j==0){next=0;failures=0;}else{verifyAt=claudeNext=claudePoll=0;claudeStatus=null;claudeFailures=0;renewClaudeNow=renewingClaude=false;}
 }
 // Account checks run outside the UI thread. Ignore completions from a prior selection.
 Task<string> authTask;
 int authEpoch;
 Task<string> ClaudeProbe(int id){
  int token=generation[1];
  if(authTask==null||authTask.IsCompleted||token!=authEpoch){
   authEpoch=token;
   authTask=Task.Run(()=>MonitorConfig.ClaudeIdentity(id,()=>System.Threading.Volatile.Read(ref generation[1])==token));
  }
  return authTask;
 }
 async void ProbeClaude(){
  if(checkingClaude)return;
  checkingClaude=true;
  int token=generation[1],id=ids[1];
  claudeNext=Usage.Now+10;
  bool verify=Usage.Now>=verifyAt;
  try{
   var identity=verify?await ClaudeProbe(id):accounts[1];
   if(token!=generation[1]||paused[1])return;
   accounts[1]=identity;
   if(verify)verifyAt=Usage.Now+(identity.StartsWith("Signed in")?300:60);
   if(identity.StartsWith("Signed in")&&Usage.Now>=claudePoll){
    bool manual=renewClaudeNow,allow=opt.renewClaude;renewClaudeNow=false;
    string model=opt.claude.model;
    claudePoll=Usage.Now+180;
    ClaudeStatus status;
    try{status=await Task.Run(()=>{
     Usage reading;
     return Usage.CheckClaude(id,allow,manual,model,()=>System.Threading.Volatile.Read(ref generation[1])==token,out reading);
    });}catch{status=new ClaudeStatus{outcome="unexpected"};}
    if(token!=generation[1]||paused[1])return;
    claudeStatus=status;renewingClaude=renewClaudeNow;
    claudeFailures=status.outcome=="ok"?0:claudeFailures+1;
    // A renewal asked for during this check runs on the next tick.
    claudePoll=renewClaudeNow?0:Usage.Now+status.Wait(claudeFailures);
    Draw();
   }
   if(!identity.StartsWith("Signed in")){claudeStatus=new ClaudeStatus{outcome="signedOut"};renewClaudeNow=false;}
   var u=identity.StartsWith("Signed in")?Usage.ReadClaude(id):new Usage{status="Check Claude sign-in"};
   var old=data[1];
   if(u.seen!=old.seen||u.weekSeen!=old.weekSeen||u.accountKey!=old.accountKey||u.status!=old.status||u.reset!=old.reset||u.left!=old.left||u.week!=old.week||u.weekly!=old.weekly)Update(1,u);
  }catch{
   if(token==generation[1]){
    accounts[1]="CLI check failed";verifyAt=Usage.Now+60;
    Update(1,new Usage{status="Check Claude Code installation"});
   }
  }finally{checkingClaude=false;if(token==generation[1]&&!renewClaudeNow)renewingClaude=false;}
 }
 void HealthPanel(StackPanel body){
  for(int j=0;j<2;j++){
   body.Children.Add(Text(names[j]+" · "+ProfileName(ids[j]),15,SettingsAccent));
   body.Children.Add(healthRows[j]=Note(""));
  }
  resources=Note("");body.Children.Add(resources);
  var actions=new WrapPanel();
  actions.Children.Add(ActionButton("Test connection",()=>CheckHealth(),true));
  actions.Children.Add(ActionButton("Refresh now",()=>{next=claudeNext=claudePoll=0;Tick();}));
  actions.Children.Add(ActionButton("Repair monitoring",Repair));
  actions.Children.Add(ActionButton("Preview alert",()=>SendUsageAlert(0,"Sample · five-hour allowance is low")));
  actions.Children.Add(ActionButton("Copy redacted summary",()=>{
   var summary="AgentPulse "+Updater.Version+"\r\nPlacement: "+PlacementStatus+"\r\nPlacement history:\r\n"+placementLog;
   for(int j=0;j<2;j++){
    var sample=data[j];
    summary+="\r\n"+names[j]+": "+(!opt.Connected(j)?"Removed":paused[j]?"Paused":
      sample.Fresh(Usage.Now)||sample.WeekFresh(Usage.Now)?"Reading available":"Reading unavailable")+
      (ClaudeProblem(j)==null?"":" · "+ClaudeProblem(j))+
      " · Last reading "+LocalTime(System.Math.Max(sample.seen,sample.weekSeen));
   }
   try{System.Windows.Clipboard.SetText(summary);notice.Text="Redacted summary copied.";}
   catch{notice.Text="Could not access the clipboard.";}
  }));
  body.Children.Add(actions);
  CheckHealth();
 }
 async void CheckHealth(){
  int token=++revision,id=ids[0],epoch=generation[0];
  verifyAt=claudeNext=next=0;Tick();
  if(!opt.Connected(0)||paused[0]||loggingIn[0])return;
  accounts[0]="Checking…";
  var result=await Task.Run(()=>Fetch(id,true));
  if(token==revision && epoch==generation[0])accounts[0]=result.status;
  HealthTick();
 }
 void Repair(){
  if(!opt.Connected(1)||paused[1]){notice.Text="Resume Claude before enabling monitoring.";return;}
  if(!File.Exists(helper)){notice.Text="Restore PulseStatus.exe beside AgentPulse.exe.";return;}
  string state=Connection();
  if(state=="Available"){ChangeMonitor(true);return;}
  if(state!="Enabled"){notice.Text="Existing configuration preserved. Use Claude → Start monitored session.";return;}
  CheckHealth();
  notice.Text="The command is installed. Start a fresh Claude Code session. A response must include usage limits.";
 }
 void HealthTick(){
  if(settings==null||page!=3||resources==null)return;
  long now=Usage.Now;
  for(int j=0;j<2;j++){
   var u=data[j];
   var auth=accounts[j];
   int cut=auth.LastIndexOf(" · ",StringComparison.Ordinal);
   if(auth.Contains("@"))auth=cut>0?auth.Substring(0,cut):"Signed in";
   var due=j==0?next:claudeNext;
   string status=u.Fresh(now)?u.Percent(now)+" left":u.WeekFresh(now)?"Weekly reading only":u.State(now);
   if(j==1&&u.status=="Awaiting Claude reading"&&auth.StartsWith("Signed in"))status="Awaiting a quota-bearing response";
   healthRows[j].Text=!opt.Connected(j)?"Removed":paused[j]?"Paused":loggingIn[j]?"Signing in…":
    auth+"\n"+status+(ClaudeProblem(j)==null?"":" · "+ClaudeProblem(j))+"\nLast reading "+LocalTime(Math.Max(u.seen,u.weekSeen))+
    "   ·   "+(j==0?"Poll":"Local check")+" in "+Math.Max(0,due-now)+"s";
  }
  using(var proc=Process.GetCurrentProcess()){
   if(now>cpuAt){
    var current=proc.TotalProcessorTime;
    if(cpuAt>0)cpuText=((current-lastCpu).TotalSeconds*100/(now-cpuAt)).ToString("F2")+"% CPU · one core";
    lastCpu=current;cpuAt=now;
    monitorStatus=Connection();
   }
   resources.Text="Claude status line · "+monitorStatus+"\nTaskbar · "+PlacementStatus+"\nRecent placement\n"+placementLog+
    "\nApp · "+cpuText+" · "+(proc.WorkingSet64/1048576.0).ToString("F1")+" MiB"+
    (String.IsNullOrEmpty(alertWarning)?"":"\n"+alertWarning);
  }
 }
}

