using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Linq;

// Preferences shared with the saved model. All dimensions are logical pixels.
// Fields that 0.7 no longer uses stay so an older version can still read its settings.
class WidgetPreferences {
 public int maxRows=2,maxHeight=40,fillThreshold=20;
 public bool clock12,bold,crisp=true,grayscale,tabular=true,names,hideLogo,hideRings,hideWeeklyRing;
 public bool weekly=true,countdown=true,indicator=true,locked,hover=true;
 public string fill="off",fillColor="#FFC078",priority="allowance",tint="off",theme="system";
 public bool fillUsesAlert;
 public int layoutVersion=1,topPadding=1,bottomPadding=1,shortThickness=2,weeklyThickness=2;
 public bool showUsed,shortTrack=true,weeklyTrack=true;
 public string layout="window",lineBars="inline",order="codex"; // window | headline, inline | edge, codex | claude | lowest
 public string customText="",separator="|";
 public string[][] layoutRows;
 public static readonly string[] Fields={"quota","short","weekly","reset","weekly-reset","name","icon","pace","warning","separator","custom"};

 public WidgetPreferences Valid(){
  maxRows=Math.Max(1,Math.Min(4,maxRows));maxHeight=Math.Max(24,Math.Min(112,maxHeight));
  fillThreshold=Math.Max(1,Math.Min(99,fillThreshold));
  if(fill!="pulse"&&fill!="steady")fill="off";
  if(!Regex.IsMatch(fillColor??"","^#[0-9a-fA-F]{6}$"))fillColor="#FFC078";
  if(priority!="reset"&&priority!="warnings")priority="allowance";
  if(tint!="allowance"&&tint!="all")tint="off";
  if(theme!="light"&&theme!="dark")theme="system";
  if(layout!="headline")layout="window";
  if(lineBars!="edge")lineBars="inline";
  if(order!="claude"&&order!="lowest")order="codex";
  topPadding=Clamp(topPadding,0,16);bottomPadding=Clamp(bottomPadding,0,16);
  shortThickness=Clamp(shortThickness,1,8);weeklyThickness=Clamp(weeklyThickness,1,8);
  customText=Clean(customText,40);separator=Clean(separator,4);
  if(layoutVersion!=1){layoutVersion=1;layoutRows=null;}
  if(layoutRows!=null)layoutRows=layoutRows.Take(4).Select(row=>(row??new string[0]).Where(Fields.Contains).Distinct().Take(11).ToArray()).ToArray();
  return this;
 }

 static int Clamp(int value,int min,int max){return Math.Min(max,Math.Max(min,value));}
 static string Clean(string text,int limit){return new string((text??"").Where(c=>!Char.IsControl(c)).Take(limit).ToArray());}
 public double SurfaceHeight(double shell){return Math.Min(maxHeight,shell);}
 // One row per quota window, so never more than two. Lines on the edges need 3 px each.
 public int Rows(double availableHeight,double lineHeight,bool edge=false){
  return Math.Max(0,Math.Min(2,(int)Math.Floor((SurfaceHeight(availableHeight)-6-(edge?6:0))/lineHeight)));
 }
 public string Clock(DateTime local,bool weekday=false){
  return local.ToString((weekday?"ddd ":"")+(clock12?"h:mm tt":"HH:mm"),CultureInfo.InvariantCulture);
 }
 public string Mode {get{return showUsed?"Used":"Remaining";}}
 public static double Amount(double remaining,bool used){
  double value=Math.Min(100,Math.Max(0,remaining));return used?100-value:value;
 }
 public string Percent(double? remaining){
  if(!remaining.HasValue)return "—";
  double value=Amount(remaining.Value,showUsed);
  return value>0&&value<1?"<1%":Math.Floor(value).ToString(CultureInfo.InvariantCulture)+"%";
 }
 public static string Duration(long seconds){
  long minutes=Math.Max(0,seconds)/60,hours=minutes/60,days=hours/24;
  if(days>0)return days+"d"+(hours%24>0?" "+hours%24+"h":"");
  if(hours>0)return hours+"h"+(minutes%60>0?" "+minutes%60+"m":"");
  return minutes>0?minutes+"m":"<1m";
 }
 // How urgent a remaining allowance is. Color, warning mark and background all follow this one level.
 public static string Level(double? remaining,int limit){
  return !remaining.HasValue?"none":remaining.Value<=limit?"critical":remaining.Value<=30?"low":"ok";
 }
 // At least 4.5:1 on the bar in both themes.
 public static string Ink(string level,bool light){
  switch(level){
   case "critical":return light?"#B3203A":"#FF8E9C";
   case "low":return light?"#8A4B00":"#FFCA70";
   case "ok":return light?"#17704F":"#6EDCAB";
   default:return light?"#5F5F5F":"#C5C5C5";
  }
 }
 // Provider indexes in display order. Unknown readings go last when sorting by the lowest.
 public static int[] Order(string order,double?[] left){
  bool claudeFirst=order=="claude"||(order=="lowest"&&(left[1]??101)<(left[0]??101));
  return claudeFirst?new[]{1,0}:new[]{0,1};
 }
}
