using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

partial class Pulse {
 TextBox WidgetNumber(string label,int value,int min,int max,Action<int> apply){
  var field=Field(value.ToString(),74,4);
  AutomationProperties.SetName(field,label);
  Action commit=()=>{
   int entered;
   if(!Int32.TryParse(field.Text,out entered)||entered<min||entered>max){
    field.Text=value.ToString();
    if(notice!=null)notice.Text="Enter a whole number from "+min+" to "+max+".";
    return;
   }
   if(entered!=value){value=entered;apply(entered);}
  };
  field.LostKeyboardFocus+=(s,e)=>commit();
  field.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){commit();e.Handled=true;}};
  return field;
 }

 void WidgetLayoutSettings(StackPanel body){
  var prefs=opt.widget;
  // Each choice pairs the saved value with its label.
  Action<StackPanel,string,string[],string[],string,Action<string>> choose=(group,title,keys,labels,current,apply)=>
   SettingRow(group,title,SettingsChoice(labels,labels[Math.Max(0,Array.IndexOf(keys,current))],v=>{apply(keys[Array.IndexOf(labels,v)]);RefreshAppearance();},165));
  Action<StackPanel,string,bool,Action<bool>> toggle=(group,title,on,apply)=>SettingRow(group,title,Switch(on,v=>{apply(v);RefreshAppearance();}));
  var layout=SettingsGroup(body,"Layout");
  choose(layout,"Style",new[]{"window","headline"},new[]{"One row per window","Headline"},prefs.layout,v=>prefs.layout=v);
  choose(layout,"Line bars",new[]{"inline","edge","off"},new[]{"Beside the numbers","Top and bottom edges","Off"},opt.showBars?prefs.lineBars:"off",v=>{opt.showBars=v!="off";if(opt.showBars)prefs.lineBars=v;});
  choose(layout,"Provider label",new[]{"logo","name","both"},new[]{"Logo","Name","Logo and name"},!prefs.names?"logo":prefs.hideLogo?"name":"both",v=>{prefs.names=v!="logo";prefs.hideLogo=v=="name";});
  var show=SettingsGroup(body,"Show");
  toggle(show,"Codex",opt.floatingCodex,v=>opt.floatingCodex=v);
  toggle(show,"Claude",opt.floatingClaude,v=>opt.floatingClaude=v);
  toggle(show,"Weekly allowance",prefs.weekly,v=>prefs.weekly=v);
  toggle(show,"Time until reset",prefs.countdown,v=>prefs.countdown=v);
  toggle(show,"Reset clock time",opt.showReset,v=>opt.showReset=v);
  toggle(show,"Warning icon",prefs.indicator,v=>prefs.indicator=v);
  toggle(show,"Warn when pace is too high",opt.showPace,v=>opt.showPace=v);
  var numbers=SettingsGroup(body,"Numbers and order");
  choose(numbers,"Percentages show",new[]{"left","used"},new[]{"Allowance left","Allowance used"},prefs.showUsed?"used":"left",v=>prefs.showUsed=v=="used");
  choose(numbers,"Clock",new[]{"24","12"},new[]{"24-hour","12-hour"},prefs.clock12?"12":"24",v=>prefs.clock12=v=="12");
  choose(numbers,"Provider order",new[]{"codex","claude","lowest"},new[]{"Codex first","Claude first","Lowest allowance first"},prefs.order,v=>prefs.order=v);
  var fonts=SettingsGroup(body,"Text and theme");
  var themes=new[]{"System","Light","Dark"};
  SettingRow(fonts,"Theme",SettingsChoice(themes,themes[prefs.theme=="light"?1:prefs.theme=="dark"?2:0],v=>{
   prefs.theme=v.ToLowerInvariant();SavePlacementOptions();Restyle();Place();
  }));
  var families=System.Windows.Media.Fonts.SystemFontFamilies.Select(f=>f.Source).Distinct().OrderBy(name=>name).ToArray();
  SettingRow(fonts,"Font",SettingsChoice(families,displayFont.Source,v=>{opt.fontFamily=v;SavePlacementOptions();UpdateDisplayFont();LayoutSettings();},165));
  SettingsSlider(fonts,"Text size",85,120,opt.fontScale,"%",v=>{opt.fontScale=v;UpdateDisplayFont();});
  toggle(fonts,"Grayscale text smoothing",prefs.grayscale,v=>prefs.grayscale=v);
 }

 void WidgetFillSettings(StackPanel body){
  var fill=SettingsGroup(body,"Low-allowance background");
  var prefs=opt.widget;
  var modes=new[]{"Off","Steady fill","Pulse then steady fill"};
  SettingRow(fill,"Provider background",SettingsChoice(modes,modes[prefs.fill=="off"?0:prefs.fill=="steady"?1:2],v=>{
   prefs.fill=v==modes[0]?"off":v==modes[1]?"steady":"pulse";
   Array.Clear(lowFillStart,0,lowFillStart.Length);RefreshAppearance();
  },165),"The pulse settles after three cycles. Reduced motion uses a steady fill.");
 }
}
