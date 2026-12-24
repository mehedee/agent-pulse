using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using Forms=System.Windows.Forms;

partial class Pulse {
 readonly Usage[] alertBaseline=new Usage[2];
 readonly long[] barResetUntil=new long[2];
 readonly string[] barResetText=new string[2];
 readonly string[] lastNotification=new string[2];
 long lastReminderMinute=-1;
 AlertRule editingAlert;
 static readonly string[] RuleKinds={"low","reset","reminder","pace","empty"};
 static readonly string[] RuleLabels={"Low allowance","Confirmed reset","Expected reset reminder","High pace","Allowance exhausted"};
 static readonly string[] RuleWindows={"short","weekly","both"};
 static readonly string[] RuleWindowLabels={"Five hours","Weekly","Both windows"};
 static readonly string[] RuleProviders={"all","codex","claude"};
 static readonly string[] RuleProviderLabels={"All providers","Codex","Claude"};
 static readonly string[] RuleDeliveries={"both","bar","desktop"};
 static readonly string[] RuleDeliveryLabels={"Bar and desktop","Bar only","Desktop only"};

 IEnumerable<AlertRule> BarRules(int j,bool weekly){
  return (opt.alertRules.rules??new List<AlertRule>()).Where(r=>r.delivery!="desktop"&&r.For(j,weekly));
 }
 bool WantsLowFill(int j,Usage usage,long now){
  return opt.widget.fill!="off"&&usage.Fresh(now)&&usage.left.Value<=threshold;
 }
 void SendUsageAlert(int j,string message){
  try{tray.ShowBalloonTip(4500,names[j]+" · "+ProfileName(ids[j]),message,Forms.ToolTipIcon.Info);}
  catch{alertWarning="Windows could not display the alert.";}
 }
 void DeliverRules(int j,Usage previous,Usage reading,long now,bool reminders){
  var config=opt.alertRules;
  if(!reminders&&config.rules!=null&&!String.IsNullOrWhiteSpace(reading.accountKey)){
   foreach(bool week in new[]{false,true}){
    var rule=BarRules(j,week).FirstOrDefault(r=>r.kind=="reset"&&r.Trigger(previous,reading,week,now));
    if(rule==null)continue;
    barResetUntil[j]=now+300;barResetText[j]=rule.Message(week,reading);
   }
  }
  if(!alerts||config.rules==null||paused[j]||String.IsNullOrWhiteSpace(reading.accountKey))return;
  var messages=new List<string>();
  foreach(var rule in config.rules.Where(r=>r.delivery!="bar"&&(r.kind=="reminder")==reminders)){
   foreach(bool week in new[]{false,true}){
    if(!rule.For(j,week)||!rule.Trigger(previous,reading,week,now))continue;
    string problem;
    if(PulseState.ClaimRule(j,reading.accountKey,week?reading.weekly:reading.reset,now,rule.id,week,
       config.cooldown,config.QuietAt(DateTime.Now),out problem))messages.Add(rule.Message(week,reading));
    if(problem!=null)alertWarning=problem;
   }
  }
  if(messages.Count>0){
   var distinct=messages.Distinct().ToArray();
   lastNotification[j]=String.Join(" · ",distinct);
   SendUsageAlert(j,String.Join(" · ",distinct.Take(2))+(distinct.Length>2?" · "+(distinct.Length-2)+" more in Usage details":""));
  }
 }
 void StoreAlertReading(int j,Usage current,long now){
  var previous=alertBaseline[j];
  if(previous==null||(current.accountKey!=null&&previous.accountKey!=current.accountKey))
   previous=alertBaseline[j]=new Usage{accountKey=current.accountKey};
  if(current.accountKey!=previous.accountKey)return;
  if(current.Fresh(now)&&current.seen>=previous.seen){
   previous.left=current.left;previous.reset=current.reset;previous.seen=current.seen;
  }
  if(current.WeekFresh(now)&&current.weekSeen>=previous.weekSeen){
   previous.week=current.week;previous.weekly=current.weekly;previous.weekSeen=current.weekSeen;
  }
 }
 void AlertRulesSettings(StackPanel body){
  var config=opt.alertRules;
  var group=SettingsGroup(body,"Alert rules");
  if(config.rules==null){
   SettingRow(group,"Five-hour alerts",ActionButton("Customize rules",()=>{
    config.rules=new List<AlertRule>{new AlertRule{value=threshold},
     new AlertRule{kind="reset",name="Confirmed reset",delivery="desktop"},new AlertRule{kind="empty",name="Allowance exhausted"}};
    RefreshAppearance();LayoutSettings();
   }),"Starts with the existing low allowance, exhausted, and confirmed reset alerts.");
  }else{
   foreach(var rule in config.rules.ToArray()){
    var actions=new WrapPanel();
    actions.Children.Add(PreferenceCheck("Enabled",rule.enabled,v=>{rule.enabled=v;RefreshAppearance();}));
    actions.Children.Add(ActionButton("Edit",()=>{editingAlert=new AlertRule{id=rule.id,name=rule.name,kind=rule.kind,
      window=rule.window,provider=rule.provider,delivery=rule.delivery,value=rule.value,enabled=rule.enabled};LayoutSettings();}));
    actions.Children.Add(ActionButton("Delete",()=>{config.rules.Remove(rule);editingAlert=null;RefreshAppearance();LayoutSettings();}));
    SettingRow(group,rule.name,actions,RuleWindowLabels[Array.IndexOf(RuleWindows,rule.window)]+" · "+RuleDeliveryLabels[Array.IndexOf(RuleDeliveries,rule.delivery)]);
   }
   if(config.rules.Count<24)SettingRow(group,"Custom warning",ActionButton("Add rule",()=>{editingAlert=new AlertRule();LayoutSettings();},true));
  }
  SettingRow(group,"Test alert",ActionButton("Preview notification",()=>SendUsageAlert(0,"Sample · five-hour allowance is low")));
  if(editingAlert!=null)EditAlertSettings(body);
  var delivery=SettingsGroup(body,"Quiet hours and cooldown");
  SettingRow(delivery,"Quiet hours",Switch(config.quiet,v=>{config.quiet=v;SavePlacementOptions();LayoutSettings();}));
  if(config.quiet){
   SettingRow(delivery,"From",QuietTime("Quiet hours start",config.quietStart,v=>{config.quietStart=v;SavePlacementOptions();}));
   SettingRow(delivery,"Until",QuietTime("Quiet hours end",config.quietEnd,v=>{config.quietEnd=v;SavePlacementOptions();}));
  }
  SettingRow(delivery,"Repeat cooldown",WidgetNumber("Repeat cooldown minutes",config.cooldown,0,120,v=>{config.cooldown=v;SavePlacementOptions();}),"Minutes between desktop alerts for the same provider and account.");
  var snooze=new WrapPanel();
  foreach(int value in new[]{0,15,60}){
   int minutes=value;
   snooze.Children.Add(ActionButton(value==0?"Resume alerts":value+" min",()=>{
    config.snoozeUntil=minutes==0?0:Usage.Now+minutes*60;SavePlacementOptions();LayoutSettings();
   }));
  }
  SettingRow(delivery,"Snooze desktop alerts",snooze,config.snoozeUntil>Usage.Now?"Until "+LocalTime(config.snoozeUntil):"Off");
 }
 TextBox QuietTime(string label,int current,Action<int> set){
  var field=Field(TimeSpan.FromMinutes(current).ToString(@"hh\:mm"),84,5);
  System.Windows.Automation.AutomationProperties.SetName(field,label);
  field.LostKeyboardFocus+=(s,e)=>{
   TimeSpan time;
   if(TimeSpan.TryParseExact(field.Text,@"hh\:mm",System.Globalization.CultureInfo.InvariantCulture,out time)&&time.TotalMinutes<1440)set((int)time.TotalMinutes);
   else {field.Text=TimeSpan.FromMinutes(current).ToString(@"hh\:mm");notice.Text="Enter a 24-hour time such as 22:00.";}
  };
  return field;
 }
 void EditAlertSettings(StackPanel body){
  var rule=editingAlert;
  var group=SettingsGroup(body,"Edit warning rule");
  var name=Field(rule.name,175,45);name.TextChanged+=(s,e)=>rule.name=name.Text;
  SettingRow(group,"Rule name",name);
  Action<string,string[],string[],string,Action<string>> choice=(label,keys,labels,current,apply)=>
   SettingRow(group,label,SettingsChoice(labels,labels[Array.IndexOf(keys,current)],v=>apply(keys[Array.IndexOf(labels,v)])));
  choice("Trigger",RuleKinds,RuleLabels,rule.kind,v=>{rule.kind=v;if(v=="pace")rule.window="short";
   rule.value=Math.Min(rule.value,v=="low"?99:v=="pace"?299:1440);LayoutSettings();});
  choice("Provider",RuleProviders,RuleProviderLabels,rule.provider,v=>rule.provider=v);
  if(rule.kind!="pace")choice("Quota window",RuleWindows,RuleWindowLabels,rule.window,v=>rule.window=v);
  choice("Delivery",RuleDeliveries,RuleDeliveryLabels,rule.delivery,v=>rule.delivery=v);
  if(rule.kind=="low"||rule.kind=="pace"||rule.kind=="reminder"){
   var presets=rule.kind=="low"?new[]{5,10,15,25}:new[]{5,15,30,60};
   var values=presets.Concat(new[]{rule.value}).Distinct().OrderBy(x=>x).Select(x=>x.ToString()).ToArray();
   SettingRow(group,"Preset",SettingsChoice(values,rule.value.ToString(),v=>{rule.value=Int32.Parse(v);LayoutSettings();}));
   SettingRow(group,rule.kind=="low"?"Percent remaining":"Minutes before reset",
    WidgetNumber("Manual warning value",rule.value,1,rule.kind=="low"?99:rule.kind=="pace"?299:1440,v=>rule.value=v));
  }
  var buttons=new WrapPanel();
  buttons.Children.Add(ActionButton("Save rule",()=>{
   rule.name=rule.name.Trim();if(!rule.Valid()){notice.Text="Enter a valid name and threshold.";return;}
   var rules=opt.alertRules.rules;
   int index=rules.FindIndex(x=>x.id==rule.id);
   if(index<0)rules.Add(rule);else rules[index]=rule;
   editingAlert=null;RefreshAppearance();LayoutSettings();
  },true));
  buttons.Children.Add(ActionButton("Cancel",()=>{editingAlert=null;LayoutSettings();}));
  group.Children.Add(buttons);
 }
}
