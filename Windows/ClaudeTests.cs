using System;
using System.Collections.Generic;

// Failure reasons and renewal rules, with a scripted sign-in, server and CLI.
static class ClaudeTests {
 static object Good(){return Usage.Json("{\"five_hour\":{\"utilization\":10.0,\"resets_at\":\"2026-12-25T00:00:00Z\"},\"seven_day\":null}");}
 public static void Run(){
  Func<int?,object,string> outcome=(http,body)=>ClaudeStatus.Classify(http,body).outcome;
  Checks.Check("Claude failure reasons",outcome(null,null)=="offline"&&outcome(401,null)=="expired"&&outcome(429,null)=="rateLimited"&&
   outcome(503,null)=="server"&&outcome(403,null)=="unexpected"&&outcome(200,null)=="unexpected"&&outcome(200,Usage.Json("{}"))=="unexpected"&&outcome(200,Good())=="ok");
  Checks.Check("No running window is not a failure",ClaudeStatus.Classify(200,Usage.Json("{\"five_hour\":null}")).noWindow&&!ClaudeStatus.Classify(200,Good()).noWindow);
  var limited=new ClaudeStatus{outcome="rateLimited"};
  Checks.Check("Repeated limits back off to 15 minutes",limited.Wait(1)==180&&limited.Wait(2)==360&&limited.Wait(9)==900&&new ClaudeStatus{outcome="offline"}.Wait(9)==180);
  long now=Usage.Now;
  Checks.Check("Renewal needs a running window",ClaudeStatus.WindowRunning(new Usage{left=40,reset=now+60},now)&&!ClaudeStatus.WindowRunning(new Usage{left=40,reset=now},now)&&
   !ClaudeStatus.WindowRunning(new Usage(),now)&&!ClaudeStatus.WindowRunning(new Usage{left=40,reset=now+60,week=0,weekly=now+60},now));

  string token="old",memory=null;int sent=0,asked=0;bool works=true;
  var check=new ClaudeCheck{
   token=()=>token,attempted=()=>memory,remember=v=>memory=v,
   request=v=>{asked++;return v=="new"?new ClaudeCheck.Reply{http=200,usage=Good()}:new ClaudeCheck.Reply{http=401};},
   renew=reserve=>{reserve();sent++;if(works)token="new";return works;}
  };
  object usage;
  Checks.Check("No renewal without permission",check.Run(false,false,out usage).outcome=="expired"&&sent==0&&usage==null);
  Checks.Check("An expired sign-in is renewed once",check.Run(true,false,out usage).outcome=="ok"&&sent==1&&usage!=null);
  Checks.Check("The token is not stored",memory!=null&&memory!="old"&&memory.Length==16);
  token="stuck";works=false;
  Checks.Check("A failed renewal stays expired",check.Run(true,false,out usage).outcome=="expired"&&sent==2);
  Checks.Check("It is not repeated for the same sign-in",check.Run(true,false,out usage).outcome=="expired"&&sent==2);
  Checks.Check("The button can try again",check.Run(false,true,out usage).outcome=="expired"&&sent==3);
  var reads=new Queue<string>(new[]{"stale","new"});
  check.token=()=>reads.Count>0?reads.Dequeue():"new";
  Checks.Check("A sign-in renewed elsewhere is picked up",check.Run(true,false,out usage).outcome=="ok"&&sent==3);
  token=null;asked=0;check.token=()=>token;
  Checks.Check("Signed out makes no request",check.Run(true,true,out usage).outcome=="signedOut"&&asked==0&&sent==3);
 }
}
