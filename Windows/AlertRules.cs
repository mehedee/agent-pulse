using System;
using System.Collections.Generic;
using System.Linq;

class AlertRule {
 public string id=Guid.NewGuid().ToString("N"),name="Low allowance",kind="low",window="short",provider="all",delivery="both";
 public bool enabled=true;
 public int value=10;

 public bool Valid(){
  Guid key;
  if(!Guid.TryParseExact(id,"N",out key)||String.IsNullOrWhiteSpace(name)||name.Length>45)return false;
  if(!new[]{"low","reset","reminder","pace","empty"}.Contains(kind))return false;
  if(!new[]{"short","weekly","both"}.Contains(window)||!new[]{"all","codex","claude"}.Contains(provider))return false;
  if(!new[]{"bar","desktop","both"}.Contains(delivery))return false;
  return value>=1&&value<=(kind=="low"?99:kind=="pace"?299:1440);
 }

 public bool For(int j,bool weekly){
  return enabled&&(provider=="all"||(j==0?provider=="codex":provider=="claude"))&&
   (window=="both"||window==(weekly?"weekly":"short"))&&(!weekly||kind!="pace");
 }

 static double? Remaining(Usage u,bool weekly){return u==null?null:weekly?u.week:u.left;}
 static long Reset(Usage u,bool weekly){return u==null?0:weekly?u.weekly:u.reset;}
 static long Seen(Usage u,bool weekly){return u==null?0:weekly?u.weekSeen:u.seen;}
 static bool Fresh(Usage u,bool weekly,long now){return u!=null&&(weekly?u.WeekFresh(now):u.Fresh(now));}

 static double PaceMargin(Usage u,long now){
  if(u==null||!u.left.HasValue||u.left.Value<=0||u.left.Value>=100)return -1;
  long rest=u.reset-now, elapsed=18000-rest;
  return elapsed>=300?rest-u.left.Value*elapsed/(100-u.left.Value):-1;
 }

 public bool Active(Usage u,bool weekly,long now,bool strict){
  if(!Fresh(u,weekly,now))return false;
  double amount=Remaining(u,weekly).Value;
  if(kind=="low")return strict?amount<value:amount<=value;
  if(kind=="empty")return amount==0;
  return kind=="pace"&&!weekly&&PaceMargin(u,now)>=value*60;
 }

 // Evaluate sample transitions, or an expected reset reminder based on the last fresh provider clock.
 public bool Trigger(Usage previous,Usage current,bool weekly,long now){
  if(!Fresh(current,weekly,now))return false;
  long reset=Reset(current,weekly);
  if(kind=="reminder")return reset-now<=value*60;
  var prior=Remaining(previous,weekly);
  if(!prior.HasValue||previous.accountKey!=current.accountKey||Seen(previous,weekly)>Seen(current,weekly))return false;
  if(kind=="reset")return Reset(previous,weekly)<=now&&reset>Reset(previous,weekly)&&Remaining(current,weekly)>prior;
  if(Reset(previous,weekly)!=reset)return false;
  if(kind=="low")return prior.Value>value&&Active(current,weekly,now,false);
  if(kind=="empty")return prior.Value>0&&Active(current,weekly,now,false);
  return kind=="pace"&&Active(current,weekly,now,false)&&PaceMargin(previous,Seen(previous,false))<value*60;
 }

 public string Message(bool weekly,Usage current){
  string period=weekly?"Weekly":"Five-hour";
  if(kind=="reminder")return period+" reset expected soon";
  if(kind=="reset")return period+" allowance restored";
  if(kind=="pace")return "High pace · projected exhaustion before reset";
  return period+" allowance · "+Math.Floor(Remaining(current,weekly).Value)+"% left";
 }
}

class AlertPreferences {
 public List<AlertRule> rules;
 public bool quiet;
 public int quietStart=1320,quietEnd=480,cooldown;
 public long snoozeUntil;

 public AlertPreferences Valid(){
  if(rules!=null)rules=rules.Where(x=>x!=null&&x.Valid()).GroupBy(x=>x.id).Select(x=>x.First()).Take(24).ToList();
  if(quietStart<0||quietStart>=1440)quietStart=1320;
  if(quietEnd<0||quietEnd>=1440)quietEnd=480;
  if(cooldown<0||cooldown>120)cooldown=0;
  return this;
 }
 public bool QuietAt(DateTime time){
  if(snoozeUntil>new DateTimeOffset(time).ToUnixTimeSeconds())return true;
  if(!quiet||quietStart==quietEnd)return false;
  int minute=time.Hour*60+time.Minute;
  return quietStart<quietEnd?minute>=quietStart&&minute<quietEnd:minute>=quietStart||minute<quietEnd;
 }
}
