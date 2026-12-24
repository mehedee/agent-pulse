using System;

// Why the last Claude check succeeded or failed. Holds the outcome and HTTP status only, never the token or response.
class ClaudeStatus {
 public string outcome="ok"; // ok | expired | signedOut | rateLimited | offline | server | unexpected
 public int http;
 public bool noWindow;

 public static ClaudeStatus Classify(int? http,object usage){
  if(!http.HasValue)return new ClaudeStatus{outcome="offline"};
  int code=http.Value;
  if(code==200&&(Usage.Has(usage,"five_hour")||Usage.Has(usage,"seven_day")))
   return new ClaudeStatus{http=code,noWindow=Usage.Get(usage,"five_hour","resets_at")==null};
  return new ClaudeStatus{http=code,outcome=code==401?"expired":code==429?"rateLimited":code>=500&&code<=599?"server":"unexpected"};
 }
 // Short text for the bar; null when there is nothing to explain.
 public string Brief(){
  switch(outcome){
   case "ok":return noWindow?"No window":null;
   case "expired":case "signedOut":return "Sign in";
   case "offline":return "Offline";
   default:return "Unavailable";
  }
 }
 public string Detail(){
  switch(outcome){
   case "ok":return noWindow?"No active 5-hour window":"Connected";
   case "expired":return "Claude sign-in expired";
   case "signedOut":return "Claude Code is not signed in";
   case "rateLimited":return "Claude is limiting usage checks (HTTP 429)";
   case "offline":return "Offline";
   case "server":return "Claude had a server error (HTTP "+http+")";
   default:return "Unexpected response from Claude"+(http>0?" (HTTP "+http+")":"");
  }
 }
 // Seconds to the next check. Repeated limits and server errors back off to 15 minutes.
 public int Wait(int failures){
  return outcome=="rateLimited"||outcome=="server"?Math.Min(900,180<<Math.Min(3,Math.Max(0,failures-1))):180;
 }
 // A renewal message must not start a new 5-hour window by itself, so the last known window has to be running still.
 public static bool WindowRunning(Usage last,long now){
  if(last==null||!last.left.HasValue||last.reset<=now)return false;
  return !(last.week.HasValue&&last.weekly>now&&last.week.Value<=0);
 }
 // One-way fingerprint, so one attempt per expired sign-in survives a restart without storing the token.
 public static string Mark(string token){return Usage.Hash(token).Substring(0,16);}
}

// The usage check and the sign-in renewal. Every outside effect is passed in so the checks run without network, CLI or quota.
class ClaudeCheck {
 public struct Reply {public int? http;public object usage;}
 public Func<string> token,attempted;
 public Func<string,Reply> request;
 // Sends one small message through the CLI, which makes Claude Code renew its own sign-in. The argument is called right before sending.
 public Func<Action,bool> renew;
 public Action<string> remember;

 public ClaudeStatus Run(bool allowRenewal,bool manual,out object usage){
  usage=null;
  string current=token();
  if(String.IsNullOrEmpty(current))return new ClaudeStatus{outcome="signedOut"};
  var status=Check(current,out usage);
  if(status.outcome!="expired")return status;
  // Claude Code may have renewed the sign-in since the first read.
  string newer=token();
  if(!String.IsNullOrEmpty(newer)&&newer!=current){
   current=newer;status=Check(current,out usage);
   if(status.outcome!="expired")return status;
  }
  string id=ClaudeStatus.Mark(current);
  if(!manual&&(!allowRenewal||attempted()==id))return status;
  // Remembered before sending: an attempt with an unknown result must not be repeated.
  if(!renew(()=>remember(id)))return status;
  string renewed=token();
  return String.IsNullOrEmpty(renewed)?status:Check(renewed,out usage);
 }
 ClaudeStatus Check(string value,out object usage){
  var reply=request(value);
  var status=ClaudeStatus.Classify(reply.http,reply.usage);
  usage=status.outcome=="ok"?reply.usage:null;
  return status;
 }
}
