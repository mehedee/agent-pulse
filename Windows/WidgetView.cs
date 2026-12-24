using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

partial class Pulse {
 double widgetShellHeight=112;
 readonly DateTime[] lowFillStart=new DateTime[2];
 double WidgetLineHeight {get{return Math.Ceiling(14*displayScale);}}
 double NativeTileWidth {get{return Floating?usageColumnWidth+26:medium?usageColumnWidth+27:76;}}

 // One quota window, worked out once and drawn the same way everywhere.
 class Slot {
  public double? remaining;
  public string level="none",value="—",countdown="",clock="",note;
  public bool stale;
 }
 Slot SlotFor(int j,bool weekly,long now){
  var u=data[j];
  double? left=weekly?u.week:u.left;long reset=weekly?u.weekly:u.reset;
  if(!left.HasValue||reset<=now)return new Slot{note=weekly?null:paused[j]?"Paused":j==1&&claudeStatus!=null?claudeStatus.Brief()??"No reading":"No reading"};
  return new Slot{remaining=left,level=WidgetPreferences.Level(left,threshold),value=opt.widget.Percent(left),
   countdown=WidgetPreferences.Duration(reset-now),clock=ResetClock(reset,weekly),stale=!(weekly?u.WeekFresh(now):u.Fresh(now))};
 }
 string SlotInk(Slot s){return s.level=="low"||s.level=="critical"?WidgetPreferences.Ink(s.level,light):s.level=="none"?Sub:Fg;}
 int[] AgentOrder(){
  long now=Usage.Now;
  return WidgetPreferences.Order(opt.widget.order,data.Select(u=>u.left.HasValue&&u.reset>now?u.left:null).ToArray());
 }

 TextBlock WidgetText(string value,string color,double scale,double size=11,bool strong=false){
  var text=Text(value,size,SystemParameters.HighContrast&&color==Sub?Fg:color);
  text.FontSize*=scale;
  text.FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal;
  text.TextWrapping=TextWrapping.NoWrap;
  Typography.SetNumeralAlignment(text,FontNumeralAlignment.Tabular);
  return text;
 }

 double MeasuredWidth(FrameworkElement field){
  field.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
  return Math.Ceiling(field.DesiredSize.Width);
 }

 string WidgetWarning(int j,Usage u,long now){
  if(opt.alertRules.rules!=null){
   if(barResetUntil[j]>now&&(u.Fresh(now)||u.WeekFresh(now))&&!String.IsNullOrWhiteSpace(u.accountKey)&&
      alertBaseline[j]!=null&&u.accountKey==alertBaseline[j].accountKey)
    return barResetText[j];
   foreach(bool week in new[]{false,true}){
    var rule=BarRules(j,week).FirstOrDefault(r=>r.Active(u,week,now,false)||(r.kind=="reminder"&&r.Trigger(null,u,week,now)));
    if(rule!=null)return rule.Message(week,u);
   }
   return "";
  }
  if(!u.Fresh(now))return "";
  if(u.left.Value<=threshold)return u.left.Value==0?"Five-hour allowance exhausted":"Five-hour allowance low";
  return opt.showPace&&PaceStatus(u,now)=="At risk"?"High pace · projected exhaustion before reset":"";
 }

 FrameworkElement WarningMark(string warning){
  string ink=WidgetPreferences.Ink("low",light);
  var mark=new Border{Width=16,Height=16,CornerRadius=new CornerRadius(4),Background=ColorOf(light?"#18FF9D00":"#38FFB965"),
   Margin=new Thickness(4,0,0,0),VerticalAlignment=VerticalAlignment.Center};
  var glyph=new Path{Data=Geometry.Parse("M7,1 L13,12 H1 Z M7,4.5 V8 M7,9.7 V10.4"),Width=11,Height=11,
   Stretch=Stretch.Uniform,Stroke=ColorOf(ink),StrokeThickness=1.2,StrokeLineJoin=PenLineJoin.Round,
   HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
  mark.Child=glyph;return mark;
 }

 // The provider icon at full height, then one row per quota window to its right.
 // detail: 0 everything, 1 no clock time, 2 no line bar, 3 no countdown, 4 percentages only.
 FrameworkElement WidgetBody(int j,double height,int count,double line,double scale,int detail,string warning,long now){
  var prefs=opt.widget;
  var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
  TextOptions.SetTextFormattingMode(row,TextFormattingMode.Display); // Measured before it joins the frame.
  Action<Panel,FrameworkElement,double> add=(panel,item,gap)=>{item.Margin=new Thickness(panel.Children.Count>0?gap*scale:0,0,0,0);panel.Children.Add(item);};
  if(!prefs.hideLogo||!prefs.names)add(row,(FrameworkElement)Tile(j,Math.Max(12,height-2)),0);
  if(prefs.names&&detail<4)add(row,WidgetText(names[j],Sub,scale),7);
  Slot five=SlotFor(j,false,now),week=SlotFor(j,true,now);
  Func<Slot,double,FrameworkElement> percent=(s,size)=>{var text=WidgetText(s.value,SlotInk(s),scale,size,true);text.Opacity=s.stale?.55:1;return text;};
  Func<Slot,bool,string> times=(s,clock)=>s.remaining.HasValue?String.Join(" · ",new[]{prefs.countdown&&detail<3?s.countdown:"",clock&&opt.showReset&&detail<1?s.clock:""}.Where(x=>x.Length>0)):s.note??"";
  var rows=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
  Func<StackPanel> newLine=()=>{var item=new StackPanel{Orientation=Orientation.Horizontal,Height=line};rows.Children.Add(item);return item;};
  if(prefs.layout=="headline"){
   var top=newLine();
   add(top,percent(five,13),0);
   if(detail<4)add(top,WidgetText(prefs.showUsed?"used":"left",Sub,scale),4);
   if(prefs.weekly&&detail<4){add(top,WidgetText("·",Sub,scale),4);add(top,percent(week,11),4);add(top,WidgetText("week",Sub,scale),4);}
   string when=times(five,true);
   if(count>1&&when.Length>0)add(newLine(),WidgetText((five.remaining.HasValue&&detail<2?"Resets in ":"")+when,Sub,scale),0);
  }else for(int i=0;i<(prefs.weekly?count:1);i++){
   var s=i==0?five:week;var item=newLine();
   if(detail<4){var label=WidgetText(i==0?"5h":"Wk",Sub,scale);label.Width=19*displayScale*scale;add(item,label,0);}
   var value=percent(s,12);value.MinWidth=33*displayScale*scale;((TextBlock)value).TextAlignment=TextAlignment.Right;add(item,value,2);
   if(opt.showBars&&prefs.lineBars!="edge"&&detail<2){
    var bar=SlotBar(s,Math.Max(3,4*scale));bar.Width=34*scale;bar.VerticalAlignment=VerticalAlignment.Center;add(item,bar,6);
   }
   string when=times(s,i==0);
   if(when.Length>0&&(detail<4||s.note!=null))add(item,WidgetText(when,Sub,scale),6);
  }
  add(row,rows,8);
  if(prefs.indicator&&warning.Length>0){var mark=WarningMark(warning);row.Children.Add(mark);}
  return row;
 }
 FrameworkElement SlotBar(Slot s,double height){
  var bar=Bar(s.remaining.HasValue?WidgetPreferences.Amount(s.remaining.Value,opt.widget.showUsed):0,s.level,height,0);
  bar.IsHitTestVisible=false;if(s.stale)bar.Opacity=.5;
  return bar;
 }

 FrameworkElement WidgetTile(int j,double width,double shellHeight,bool preview=false){
  var u=data[j];var prefs=opt.widget;long now=Usage.Now;
  double cap=Math.Max(0,prefs.SurfaceHeight(shellHeight)-6);
  int count=prefs.Rows(shellHeight,WidgetLineHeight);
  // Lines on the edges give way when they would cost a row.
  bool edge=opt.showBars&&prefs.lineBars=="edge"&&prefs.Rows(shellHeight,WidgetLineHeight,true)==count;
  var frame=new Grid{Width=width,Height=cap,ClipToBounds=true};
  TextOptions.SetTextFormattingMode(frame,TextFormattingMode.Display);
  if(prefs.grayscale)TextOptions.SetTextRenderingMode(frame,TextRenderingMode.Grayscale);
  if(count==0)return frame;

  var low=WantsLowFill(j,u,now);
  if(!preview&&(!low&&(u.Fresh(now)||u.WeekFresh(now))||prefs.fill=="off"))lowFillStart[j]=DateTime.MinValue;
  if(low){
   var fill=new Border{Background=ColorOf(WidgetPreferences.Ink("critical",light)),CornerRadius=new CornerRadius(4),Opacity=.12,IsHitTestVisible=false};
   frame.Children.Add(fill);
   if(!preview&&prefs.fill=="pulse"&&SystemParameters.ClientAreaAnimation){
    var tick=DateTime.UtcNow;
    if(lowFillStart[j]==DateTime.MinValue)lowFillStart[j]=tick;
    var elapsed=tick-lowFillStart[j];
    if(elapsed.TotalMilliseconds<3600){
     var animation=new DoubleAnimation(.12,.23,TimeSpan.FromMilliseconds(600)){AutoReverse=true,RepeatBehavior=new RepeatBehavior(3),BeginTime=-elapsed,FillBehavior=FillBehavior.Stop};
     fill.BeginAnimation(OpacityProperty,animation);
    }
   }
  }
  double height=cap-(edge?6:0),scale=Math.Max(1,Math.Min(2,height/34)),line=Math.Min(Math.Ceiling(WidgetLineHeight*scale),height/count);
  string warning=WidgetWarning(j,u,now);
  // Leave out the least important detail until the row fits, instead of cutting text.
  FrameworkElement body=null;double needed=0;
  for(int detail=0;detail<=4;detail++){
   body=WidgetBody(j,height,count,line,scale,detail,warning,now);needed=MeasuredWidth(body);
   if(needed<=width)break;
  }
  if(!Floating&&(opt.strip=="auto"||opt.strip=="medium"))frame.Width=Math.Min(width,needed);
  body.HorizontalAlignment=HorizontalAlignment.Left;frame.Children.Add(body);
  if(edge){
   var top=SlotBar(SlotFor(j,false,now),2);top.VerticalAlignment=VerticalAlignment.Top;frame.Children.Add(top);
   if(prefs.weekly){var bottom=SlotBar(SlotFor(j,true,now),2);bottom.VerticalAlignment=VerticalAlignment.Bottom;frame.Children.Add(bottom);}
  }
  return frame;
 }
 string WidgetReset(long reset,long now){
  return "resets in "+WidgetPreferences.Duration(reset-now)+" at "+ResetClock(reset,reset-now>86400);
 }
}
