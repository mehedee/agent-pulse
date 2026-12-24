using System;
using System.IO;
using System.Collections.Generic;
static class ProviderTests {
 static object Identity(string email){
  return new Dictionary<string,object>{{"loggedIn",true},{"email",email},{"orgId","fictional"}};
 }
 public static Usage Capture(int id,string json,string session="a",string email="person-a@example.invalid"){
  var map=(Dictionary<string,object>)Usage.Json(json);
  map["session_id"]=session;
  return Usage.CaptureFor(id,map,delegate{return Identity(email);});
 }
 public static void Run(){
  long now=Usage.Now;
  const int id=7;
  string week="{\"rate_limits\":{\"seven_day\":{\"used_percentage\":25,\"resets_at\":"+(now+5000)+"}}}";
  string shortOnly="{\"rate_limits\":{\"five_hour\":{\"used_percentage\":69,\"resets_at\":"+(now+2500)+"}}}";
  Capture(id,week);
  var w=Usage.ReadClaude(id);
  Checks.Check("Weekly only",w.WeekFresh(Usage.Now)&&!w.Fresh(Usage.Now)&&w.week==75);
  Capture(id,shortOnly);
  var both=Usage.ReadClaude(id);
  Checks.Check("Preserve independent weekly timestamp",both.Fresh(Usage.Now)&&both.weekSeen==w.weekSeen&&both.week==75);
  Capture(id,week);
  Checks.Check("Weekly callback preserves valid short window",Usage.ReadClaude(id).left==31);
  Checks.Check("No quotas ignored",Capture(id,"{}")==null&&Usage.ReadClaude(id).left==31);
  Checks.Check("No persisted email",!File.ReadAllText(Path.Combine(Usage.Profile(id),"usage.json")).Contains("example.invalid"));
  Usage.InvalidateClaude(id);
  Checks.Check("Login invalidates readings",!Usage.ReadClaude(id).Fresh(Usage.Now)&&Capture(id,shortOnly)==null);
  Usage.Verify(id,delegate{return Identity("person-b@example.invalid");},true);
  Checks.Check("Late previous session ignored",Capture(id,shortOnly)==null&&!Usage.ReadClaude(id).Fresh(Usage.Now));
  var fresh=Capture(id,shortOnly,"b","person-b@example.invalid");
  Checks.Check("New session isolated",fresh.accountKey!=both.accountKey&&fresh.week==null);
  Checks.Check("Unknown session ignored",Usage.CaptureFor(id,Usage.Json(week),delegate{throw new Exception();})==null);
  Usage.Verify(id,delegate{return Usage.Json("{\"loggedIn\":false}");},true);
  Checks.Check("Signed out invalidates readings",!Usage.ReadClaude(id).Fresh(Usage.Now));
  Usage.InvalidateClaude(id);
  Checks.Check("Queued identity probe cancelled before execution",Usage.Verify(id,delegate{throw new Exception();},true,()=>false)==null);
  var outdated=Usage.Verify(id,delegate{Usage.InvalidateClaude(id);return Identity("person-b@example.invalid");},true);
  Checks.Check("Delayed identity probe discarded",outdated==null);
  string reset5=DateTimeOffset.FromUnixTimeSeconds(now+3000).ToString("yyyy-MM-ddTHH:mm:sszzz"),reset7=DateTimeOffset.FromUnixTimeSeconds(now+90000).ToString("yyyy-MM-ddTHH:mm:sszzz");
  var api=Usage.Json("{\"five_hour\":{\"utilization\":29.0,\"resets_at\":\""+reset5+"\"},\"seven_day\":{\"utilization\":22.0,\"resets_at\":\""+reset7+"\"},\"seven_day_opus\":null}");
  Usage.Verify(id,delegate{return Identity("person-c@example.invalid");},true);
  var polled=Usage.CaptureFor(id,Usage.StatusShape(api,"e1"),delegate{return Identity("person-c@example.invalid");});
  Checks.Check("Sign-in usage reading",polled!=null&&polled.left==71&&polled.week==78&&polled.reset==now+3000&&Usage.ReadClaude(id).Fresh(Usage.Now));
  Checks.Check("Sign-in usage without windows ignored",Usage.CaptureFor(id,Usage.StatusShape(Usage.Json("{\"five_hour\":null}"),"e1"),delegate{return Identity("person-c@example.invalid");})==null);
 }
}

