using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

// v0.4 surfaces: themed strip (compact or medium), resizable two-card flyout, schedule and update settings.
partial class Pulse {
 Options opt=Options.Load();
 bool light,medium;
 Updater.Manifest available;
 bool checking;
 string updateStatus;
 static bool SystemLight(){
  try{var v=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",0);return v is int&&(int)v==1;}
  catch{return false;}
 }
 bool PreferredLight(){return opt.widget.theme=="light"||(opt.widget.theme=="system"&&SystemLight());}
 string Fg{get{return light?"#1A1A1A":"#FFFFFF";}}
 string Sub{get{return light?"#5F5F5F":"#C5C5C5";}}
 string Track{get{return light?"#24000000":"#38FFFFFF";}}
 static Color C(string h){return (Color)ColorConverter.ConvertFromString(h);}
 Border Surface(UIElement child,bool flyout){
  return new Border{Child=child,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),
   Background=ColorOf(flyout?(light?"#FAF3F3F3":"#F5202020"):(light?"#10000000":"#16FFFFFF")),
   BorderBrush=ColorOf(light?"#1F000000":"#24FFFFFF")};
 }
 void Restyle(){
  light=PreferredLight();
  if(Content is Border)((Border)Content).Child=null;
  strip.Children.Clear();buttons=new Button[2];tileKeys=new string[2];
  RefreshWidgetSurface();
  if(showing>=0){var j=showing;Dismiss();ShowDetail(j,false);}
  Draw();
  if(settings!=null)LayoutSettings();
 }
 UIElement Tile(int j,double size){
  var fill=j==0?(Brush)new LinearGradientBrush(C(light?"#5239BF":"#B1A7FF"),C(light?"#315BC9":"#7A9DFF"),90):
   ColorOf(light?"#A3432A":"#F69276");
  return new System.Windows.Shapes.Path{Data=marks[j],Fill=fill,Stretch=Stretch.Uniform,Width=size,Height=size};
 }
 string Label(int j){
  var u=data[j];long now=Usage.Now;
  return names[j]+": "+(u.Fresh(now)?opt.widget.Mode+" "+opt.widget.Percent(u.left)+" five-hour; "+WidgetReset(u.reset,now):"5-hour quota "+(u.left.HasValue?"stale":"unavailable"))+
   "; "+(u.WeekFresh(now)?opt.widget.Mode+" "+opt.widget.Percent(u.week)+" weekly; "+WidgetReset(u.weekly,now):"weekly quota "+(u.week.HasValue?"stale":"unavailable"));
 }
 FrameworkElement Bar(double pct,string level,double h,double top){
  var g=new Grid{Height=h,Margin=new Thickness(0,top,0,0)};
  pct=Math.Max(0,Math.Min(100,pct));
  g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Math.Max(pct,.0001),GridUnitType.Star)});
  g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Math.Max(100-pct,.0001),GridUnitType.Star)});
  var track=new Border{CornerRadius=new CornerRadius(h/2),Background=ColorOf(Track)};Grid.SetColumnSpan(track,2);g.Children.Add(track);
  if(pct>0)g.Children.Add(new Border{CornerRadius=new CornerRadius(h/2),Background=ColorOf(WidgetPreferences.Ink(level,light))});
  return g;
 }

 string ResetClock(long unix,bool weekday){
  return opt.widget.Clock(DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime,weekday);
 }

 static string PaceStatus(Usage u,long now){
  if(!u.Fresh(now))return "No forecast";
  if(u.left<=0)return "At risk";
  long remaining=u.reset-now,elapsed=18000-remaining;
  if(elapsed<300)return "Learning";
  return u.left.Value*elapsed<(100-u.left.Value)*remaining?"At risk":"On pace";
 }

 string Pace(Usage u){
  long now=Usage.Now;if(!u.Fresh(now))return u.State(now);
  double left=u.left.Value,used=100-left,elapsed=(18000-(u.reset-now))/60.0,remain=(u.reset-now)/60.0;
  if(left<=0)return "Limit reached · back in "+WidgetPreferences.Duration(u.reset-now);
  if(elapsed<5||used<=0)return "Full allowance · resets in "+WidgetPreferences.Duration(u.reset-now);
  double burn=used/elapsed,empty=left/burn;
  if(empty<remain)return "At this pace you run out in "+WidgetPreferences.Duration((long)(empty*60))+", before the reset";
  return "On pace · about "+Math.Max(0,Math.Round(left-burn*remain))+"% left at reset";
 }
 FrameworkElement Card(int j){
  var u=data[j];long now=Usage.Now;
  var p=new StackPanel{Margin=new Thickness(12,10,12,12)};
  var head=new DockPanel{Margin=new Thickness(0,0,0,8)};
  var t=Tile(j,22);((FrameworkElement)t).Margin=new Thickness(0,0,8,0);DockPanel.SetDock(t,Dock.Left);head.Children.Add(t);
  long seen=Math.Max(u.seen,u.weekSeen);
  long age=Math.Max(0,(now-seen)/60);
  var ago=Text(seen>0?"Updated "+(age<1?"just now":WidgetPreferences.Duration(age*60)+" ago"):"No reading yet",11,Sub);ago.FontWeight=FontWeights.Normal;DockPanel.SetDock(ago,Dock.Right);head.Children.Add(ago);
  head.Children.Add(Text(names[j]+(ids[j]>0?" · "+ProfileName(ids[j]):""),13,Fg));p.Children.Add(head);
  Action<string,string,double> note=(text,color,gap)=>{
   var block=Text(text,11.5,color);block.FontWeight=FontWeights.Normal;block.TextWrapping=TextWrapping.Wrap;block.Margin=new Thickness(0,0,0,gap);p.Children.Add(block);
  };
  string amber=WidgetPreferences.Ink("low",light);
  string problem=ClaudeProblem(j);
  if(problem!=null){
   note(problem,amber,6);
   if(claudeStatus.outcome=="expired"){
    var renew=ActionButton(renewingClaude?"Renewing…":"Renew sign-in",RenewClaude);renew.IsEnabled=!renewingClaude;renew.HorizontalAlignment=HorizontalAlignment.Left;
    // The card follows the bar's theme, which can differ from the last settings theme.
    var face=(Border)renew.Content;face.Background=renew.BorderBrush=ColorOf(Track);((TextBlock)face.Child).Foreground=ColorOf(Fg);p.Children.Add(renew);
   }
  }
  string pace=u.Fresh(now)?PaceStatus(u,now)=="Learning"?"Waiting for enough usage history":Pace(u):null;
  bool risk=pace!=null&&PaceStatus(u,now)=="At risk";
  if(risk)note(pace,amber,8);
  foreach(bool weekly in new[]{false,true}){
   var s=SlotFor(j,weekly,now);
   var line=new DockPanel{Margin=new Thickness(0,weekly?9:0,0,0)};
   var timing=Text(s.remaining.HasValue?(weekly&&cardCols>1?"":s.countdown+" · ")+s.clock:s.note??"No reading",12,Sub);timing.FontWeight=FontWeights.Normal;
   DockPanel.SetDock(timing,Dock.Right);line.Children.Add(timing);
   var label=Text(weekly?"Weekly":"5-hour",12,Sub);label.FontWeight=FontWeights.Normal;label.Margin=new Thickness(0,0,6,0);DockPanel.SetDock(label,Dock.Left);line.Children.Add(label);
   var value=Text(s.value+(s.remaining.HasValue?opt.widget.showUsed?" used":" left":""),12,SlotInk(s));if(s.stale)value.Opacity=.55;line.Children.Add(value);
   p.Children.Add(line);
   var bar=SlotBar(s,5);bar.Margin=new Thickness(0,3,0,0);p.Children.Add(bar);
  }
  if(pace!=null&&!risk){p.Children.Add(new Border{Height=8});note(pace,Sub,0);}
  if(!String.IsNullOrWhiteSpace(lastNotification[j])){p.Children.Add(new Border{Height=5});note(lastNotification[j],Sub,0);}
  var card=new Border{Child=p,CornerRadius=new CornerRadius(8),Margin=new Thickness(0,0,8,8),Background=ColorOf(light?"#0C000000":"#10FFFFFF")};
  AutomationProperties.SetName(card,Label(j));
  return card;
 }
 ContentControl cardsHost;
 Button IconButtonThemed(bool gear){
  var b=IconButton(gear);
  var icon=(System.Windows.Shapes.Path)((Grid)b.Content).Children[0];icon.Stroke=ColorOf(Fg);
  return b;
 }
 UIElement Flyout(bool resize=true){
  var root=new Grid();
  var dock=new DockPanel{Margin=new Thickness(12,8,4,4)};
  var head=new DockPanel{Margin=new Thickness(0,0,8,6)};
  var x=IconButtonThemed(false);x.Click+=(s,e)=>Dismiss();DockPanel.SetDock(x,Dock.Right);head.Children.Add(x);
  var gear=IconButtonThemed(true);gear.Click+=(s,e)=>OpenSettings(2);DockPanel.SetDock(gear,Dock.Right);head.Children.Add(gear);
  var title=Text("AgentPulse",14,Fg);title.Margin=new Thickness(6,0,0,0);head.Children.Add(title);
  DockPanel.SetDock(head,Dock.Top);dock.Children.Add(head);
  cardsHost=new ContentControl();
  dock.Children.Add(resize?(UIElement)new ScrollViewer{Content=cardsHost,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled}:cardsHost);
  root.Children.Add(Surface(dock,true));
  if(!resize)return root;
  // Anchored bottom-right to the taskbar strip, so the grip resizes from the top-left corner.
  var grip=new Thumb{Width=16,Height=16,Margin=new Thickness(3),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Cursor=Cursors.SizeNWSE,ToolTip="Drag to resize"};
  var gf=new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
  gf.SetValue(System.Windows.Shapes.Path.DataProperty,Geometry.Parse("M3,11 L11,3 M3,7 L7,3"));
  gf.SetValue(System.Windows.Shapes.Path.StrokeProperty,ColorOf(Sub));gf.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty,1.4);
  gf.SetValue(FrameworkElement.WidthProperty,16.0);gf.SetValue(FrameworkElement.HeightProperty,16.0);
  var bg=new FrameworkElementFactory(typeof(Grid));bg.SetValue(Panel.BackgroundProperty,Brushes.Transparent);bg.AppendChild(gf);
  grip.Template=new ControlTemplate(typeof(Thumb)){VisualTree=bg};
  AutomationProperties.SetName(grip,"Resize");
  grip.DragDelta+=(s,e)=>{
   var area=SystemParameters.WorkArea;
   double w=Math.Max(260,Math.Min(560,detail.Width-e.HorizontalChange)),h=Math.Max(160,Math.Min(area.Height-16,detail.Height-e.VerticalChange));
   detail.Left+=detail.Width-w;detail.Top+=detail.Height-h;detail.Width=w;detail.Height=h;FillCards();
  };
  grip.DragCompleted+=(s,e)=>{opt.flyW=detail.Width;opt.flyH=detail.Height;try{opt.Save();}catch{}};
  root.Children.Add(grip);
  return root;
 }
 int cardCols;
 void FillCards(bool sideBySide=false){
  if(cardsHost==null)return;
  int cols=pinned&&VisibleAgentCount==2&&(sideBySide||detail.Width>=440)?2:1;cardCols=cols;
  var grid=new UniformGrid{Columns=cols};
  foreach(int j in AgentOrder())if(opt.Connected(j)&&(pinned||showing==j))grid.Children.Add(Card(j));
  cardsHost.Content=grid;
 }
 // Codex/Claude update check runs in the background once a day; installing always needs a click.
 async void CheckUpdates(bool manual){
  if(checking)return;checking=true;updateStatus="Checking for updates…";
  if(settings!=null&&page==5)LayoutSettings();
  try{
   var m=await Task.Run(()=>Updater.Check());
   opt.lastCheck=Usage.Now;try{opt.Save();}catch{}
   if(m==null){available=null;updateStatus="Up to date · checked "+LocalTime(opt.lastCheck);}
   else if(m.win==null){available=null;updateStatus="Version "+m.version+" is not out for Windows yet · checked "+LocalTime(opt.lastCheck);}
   else if(manual||m.version!=opt.skipVersion){
    available=m;updateStatus="Version "+m.version+" is available";
    if(!manual)try{tray.ShowBalloonTip(6000,"AgentPulse "+m.version+" is available","Open Settings › Updates to install it.",Forms.ToolTipIcon.Info);}catch{}
   }else updateStatus="Version "+m.version+" skipped";
  }catch(Exception ex){
   updateStatus="Couldn't check for updates · "+ex.Message;
   if(!manual){opt.lastCheck=Usage.Now-86400+3600;try{opt.Save();}catch{}}
  }finally{checking=false;if(settings!=null&&page==5)LayoutSettings();}
 }
 async void InstallUpdate(){
  if(available==null)return;
  var m=available;notice.Text="Downloading and verifying "+m.version+"…";
  try{
   string file=await Task.Run(()=>Updater.Download(m.win));
   Updater.Install(file);
   Application.Current.Shutdown();
  }catch(Exception ex){notice.Text="Update failed · "+ex.Message;}
 }
 void UpdatesPanel(StackPanel body){
  body.Children.Add(Text("AgentPulse "+Updater.Version,16,SettingsInk));
  body.Children.Add(Note(updateStatus??(opt.lastCheck>0?"Last checked "+LocalTime(opt.lastCheck):"Not checked yet")));
  var row=new WrapPanel();
  if(available!=null){
   if(!String.IsNullOrWhiteSpace(available.notes))body.Children.Add(Note(available.notes));
   row.Children.Add(ActionButton("Install & restart",InstallUpdate,true));
   row.Children.Add(ActionButton("Later",()=>{available=null;updateStatus=null;LayoutSettings();}));
   row.Children.Add(ActionButton("Skip this version",()=>{opt.skipVersion=available.version;available=null;updateStatus=null;try{opt.Save();}catch{}LayoutSettings();}));
  }else row.Children.Add(ActionButton(checking?"Checking…":"Check for updates",()=>CheckUpdates(true),true));
  row.Children.Add(ActionButton("Check automatically · "+(opt.autoUpdate?"On":"Off"),()=>{opt.autoUpdate=!opt.autoUpdate;try{opt.Save();}catch{}LayoutSettings();},opt.autoUpdate));
  body.Children.Add(row);
  var links=new WrapPanel();
  links.Children.Add(ActionButton("Release notes and downloads",()=>{
   try{Process.Start(new ProcessStartInfo(Updater.Repo+"releases"){UseShellExecute=true});}
   catch{notice.Text="Could not open the browser.";}
  }));
  body.Children.Add(links);
  body.Children.Add(Note("AgentPulse is an unofficial tool, not affiliated with OpenAI or Anthropic."));
  body.Children.Add(Note("Updates come from the public AgentPulse releases page. Each release is signed; AgentPulse checks the signature and the download's checksum before installing, and never restarts without asking."));
 }
 // --snapshot <dir>: renders the strip and flyout with sample readings to PNGs, for checking visuals without a desktop.
 public void Snapshot(string dir){
  long now=Usage.Now;
  data[0]=new Usage{left=12,reset=now+7800,seen=now-60,week=39,weekly=now+300000,weekSeen=now-60,status="Codex"};
  data[1]=new Usage{left=58,reset=now+13200,seen=now-120,week=100,weekly=now+500000,weekSeen=now-120,status="Claude Code"};
  opt.widget.clock12=true;
  opt.widget.maxHeight=64;
  var tall=WidgetTile(0,240,112,true);
  tall.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
  if(tall.DesiredSize.Height!=58)throw new InvalidOperationException("Requested height must not depend on row count");
  opt.widget.maxHeight=40;
  foreach(bool l in new[]{false,true}){
   light=l;string bar=l?"#F3F3F3":"#1C1C1C";
   foreach(string look in new[]{"window","headline","edge","signin"}){
    opt.widget.layout=look=="headline"?look:"window";opt.widget.lineBars=look=="edge"?look:"inline";
    var claude=data[1];
    if(look=="signin"){data[1]=new Usage();claudeStatus=new ClaudeStatus{outcome="expired",http=401};}
    foreach(int w in new[]{120,190,260}){
     var line=new StackPanel{Orientation=Orientation.Horizontal};
     for(int j=0;j<2;j++){
      var item=WidgetTile(j,w,48,true);item.Margin=new Thickness(8,0,8,0);
      if(item.Width>w)throw new InvalidOperationException("Widget exceeds its width");
      line.Children.Add(item);
     }
     var sample=Surface(line,false);sample.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
     SavePng(sample,sample.DesiredSize.Width+8,48,bar,System.IO.Path.Combine(dir,"bar-"+look+"-"+w+"-"+(l?"light":"dark")+".png"));
    }
    if(look=="signin"){
     pinned=true;detail.Width=340;var problem=(FrameworkElement)Flyout();FillCards();
     SavePng(problem,340,400,bar,System.IO.Path.Combine(dir,"signin-"+(l?"light":"dark")+".png"));pinned=false;
    }
    data[1]=claude;claudeStatus=null;
   }
   opt.widget.layout="window";opt.widget.lineBars="inline";
   foreach(bool m in new[]{false,true}){
    medium=m;var row=new StackPanel{Orientation=Orientation.Horizontal};
    for(int j=0;j<2;j++){
     if(j==1)row.Children.Add(new Border{Width=1,Height=20,Margin=new Thickness(2,0,2,0),Background=ColorOf(Track)});
     var r=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(6,2,6,2)};
     var tile=WidgetTile(j,m?148:76,m?40:24,true);
     tile.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
     if(tile.DesiredSize.Height>(m?34:18))throw new InvalidOperationException("Widget exceeds its sample slot height");
     r.Children.Add(tile);
     row.Children.Add(r);
    }
    var s=Surface(row,false);s.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
    SavePng(s,s.DesiredSize.Width,m?40:24,bar,System.IO.Path.Combine(dir,"strip-"+(m?"medium":"compact")+"-"+(l?"light":"dark")+".png"));
   }
   opt.placement="floating";opt.floatingWidth=460;RefreshWidgetSurface();
   ((FrameworkElement)Content).Width=460;SetUsageLayout(true,171.5);Draw();
   var widget=(FrameworkElement)Content;Content=null;
   SavePng(widget,480,Math.Max(54,widget.DesiredSize.Height),bar,System.IO.Path.Combine(dir,"floating-"+(l?"light":"dark")+".png"));
   showing=0;pinned=false;detail.Width=320;
   var hover=(FrameworkElement)Flyout(false);FillCards();
   hover.Measure(new Size(detail.Width,Double.PositiveInfinity));
   if(hover.DesiredSize.Height<85||hover.DesiredSize.Height>500||cardCols!=1)
    throw new InvalidOperationException("Unexpected hover content height");
   SavePng(hover,detail.Width,Math.Ceiling(hover.DesiredSize.Height),bar,System.IO.Path.Combine(dir,"hover-"+(l?"light":"dark")+".png"));
   pinned=true;detail.Width=opt.flyW;detail.Height=opt.flyH;var f=(FrameworkElement)Flyout();FillCards();
   SavePng(f,opt.flyW,opt.flyH,l?"#9CC3F5":"#123A7A",System.IO.Path.Combine(dir,"flyout-"+(l?"light":"dark")+".png"));
   detail.Width=480;f=(FrameworkElement)Flyout();FillCards();
   SavePng(f,480,260,l?"#9CC3F5":"#123A7A",System.IO.Path.Combine(dir,"flyout-wide-"+(l?"light":"dark")+".png"));
   showing=-1;pinned=false;
  }
  SnapshotSettings(dir);
 }
 // Settings pages that need no provider CLI, rendered from an isolated state folder.
 void SnapshotSettings(string dir){
  foreach(bool l in new[]{false,true}){
   light=l;opt.widget.theme=l?"light":"dark";opt.placement="taskbar";
   foreach(int n in new[]{2,6,7,5}){
    page=n;settings=new Window();settingsScroll=null;LayoutSettings();
    var content=(FrameworkElement)settings.Content;settings.Content=null;
    SavePng(content,730,n==2?1250:745,l?"#FFFFFF":"#000000",System.IO.Path.Combine(dir,"settings-"+NavLabels[Array.IndexOf(NavPages,n)].ToLowerInvariant()+"-"+(l?"light":"dark")+".png"));
    settings=null;settingsNav=null;settingsPreview=null;
   }
  }
 }
 static void SavePng(FrameworkElement e,double w,double h,string bg,string file){
  var host=new Grid{Background=ColorOf(bg),Width=w,Height=h};
  if(e is Border){e.HorizontalAlignment=HorizontalAlignment.Center;e.VerticalAlignment=VerticalAlignment.Center;}
  host.Children.Add(e);host.Measure(new Size(w,h));host.Arrange(new Rect(0,0,w,h));host.UpdateLayout();
  var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap((int)(w*2),(int)(h*2),192,192,PixelFormats.Pbgra32);bmp.Render(host);
  var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
  using(var fs=System.IO.File.Create(file))enc.Save(fs);
 }
 TextBox[] timeBox=new TextBox[2],msgBox=new TextBox[2],modelBox=new TextBox[2];
 static TextBox Field(string value,double width,int max){
  return new TextBox{Text=value,Width=width,MaxLength=max,Foreground=ColorOf(SettingsInk),Background=ColorOf(SettingsPanel),BorderBrush=ColorOf(SettingsEdge),BorderThickness=new Thickness(1),Padding=new Thickness(8,5,8,5),FontSize=13*displayScale,FontFamily=displayFont,CaretBrush=ColorOf(SettingsInk),Margin=new Thickness(0,0,7,7)};
 }
 Schedule Sched(int j){return j==1?opt.claude:opt.codex;}
 Schedule[] draftSchedules=new Schedule[2];
 readonly string[] localReminderResult={"Never run","Never run"};
 Schedule DraftSchedule(int j){
  var source=Sched(j);
  return draftSchedules[j]??(draftSchedules[j]=new Schedule{on=source.on,time=source.time,days=(bool[])source.days.Clone(),
    message=source.message,model=source.model,skip=source.skip,action=source.action,profile=source.profile,registration=source.registration});
 }
 bool Pull(int j){
  var s=DraftSchedule(j);
  var t=timeBox[j].Text.Trim();
  if(!System.Text.RegularExpressions.Regex.IsMatch(t,"^([01]?[0-9]|2[0-3]):[0-5][0-9]$")){
   notice.Text="Use a 24-hour time such as 09:00.";return false;
  }
  s.time=TimeSpan.Parse(t).ToString(@"hh\:mm");
  if(s.on&&Array.IndexOf(s.days,true)<0){notice.Text="Choose at least one weekday.";return false;}
  if(s.action=="message"){
   s.message=msgBox[j].Text.Trim();s.model=modelBox[j].Text.Trim();
   if(String.IsNullOrWhiteSpace(s.message)||s.message.StartsWith("-")||
      !System.Text.RegularExpressions.Regex.IsMatch(s.model,@"^[A-Za-z0-9][A-Za-z0-9._\-]{0,63}$")){
    notice.Text="Enter a first message and a valid model name.";return false;
   }
  }
  return true;
 }
 bool ApplySchedule(int j){
  if(!opt.Connected(j)||!Pull(j))return false;
  var old=Sched(j);var candidate=DraftSchedule(j);candidate.profile=ids[j];candidate.registration=Guid.NewGuid().ToString("N");
  if(j==0)opt.codex=candidate;else opt.claude=candidate;
  string message="Schedule saved.";
  bool saved=true;
  try{opt.Save();Warmup.Register(j==1,ids[j],candidate,helper);}
  catch(Exception){
   if(j==0)opt.codex=old;else opt.claude=old;
   saved=false;message="Could not update the Windows schedule.";
   try{opt.Save();Warmup.Register(j==1,old.profile??ids[j],old,helper);}
   catch{message+=" Previous task registration could not be verified.";}
  }
  if(saved)draftSchedules[j]=null;
  LayoutSettings();notice.Text=message;
  return saved;
 }
 void CheckLocalReminder(int j){
  var schedule=Sched(j);
  if(!opt.Connected(j)||paused[j]||!schedule.on||schedule.action!="reminder")return;
  var now=DateTime.Now;var next=Warmup.Next(schedule,now.AddSeconds(-65));
  if(!next.HasValue||next.Value>now)return;
  string problem;
  long utc=Usage.Now;
  if(PulseState.ClaimRule(j,"local-reminder-"+(schedule.profile??ids[j]),new DateTimeOffset(next.Value.Date.AddDays(1)).ToUnixTimeSeconds(),
   utc,"schedule",false,0,false,out problem)){
   SendUsageAlert(j,"Scheduled reminder · "+ProfileName(schedule.profile??ids[j]));
   localReminderResult[j]="Delivered "+now.ToString("ddd HH:mm");
  }
 }
 async void RunNow(int j){
  if(!opt.Connected(j))return;
  var s=Sched(j);
  if(s.action=="reminder"){
   SendUsageAlert(j,"Sample · scheduled reminder");notice.Text="Reminder preview delivered.";return;
  }
  if(MessageBox.Show("Send \""+s.message+"\" to "+names[j]+" now?\n\nThis starts a 5-hour window and uses a little of your allowance.","AgentPulse",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
  notice.Text="Sending to "+names[j]+"…";
  int id=s.profile??ids[j];bool claude=j==1;
  string result=await Task.Run(()=>{
   try{
    using(var p=Process.Start(new ProcessStartInfo(helper,"warmup "+(claude?"claude":"codex")+" "+id+" now"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})){
     var o=p.StandardOutput.ReadToEndAsync();
     if(!p.WaitForExit(240000)){p.Kill();return "Failed · timed out";}
     return o.Result.Trim().Length>0?o.Result.Trim():"Failed · no result";
    }
   }catch(Exception){return "Failed · could not start the helper";}
  });
  next=claudeNext=claudePoll=0;Tick();
  if(settings!=null){LayoutSettings();notice.Text=result;}
 }
 void SchedulePanel(StackPanel body){
  var warn=Note("Local reminders appear while AgentPulse is running. Scheduled first messages use provider allowance and require explicit enablement.");
  warn.Foreground=ColorOf(settingsLight?"#8D4800":"#F2BC83");body.Children.Add(warn);
  string[] dn={"M","T","W","T","F","S","S"};
  for(int i=0;i<2;i++){
   int j=i;if(!opt.Connected(j))continue;var s=DraftSchedule(j);
   body.Children.Add(Text(names[j]+" · "+ProfileName(ids[j]),16,SettingsInk));
   var group=SettingsGroup(body,"Schedule action");
   SettingRow(group,"Action",SettingsChoice(new[]{"Local reminder","First message"},s.action=="message"?"First message":"Local reminder",v=>{
    s.action=v=="First message"?"message":"reminder";LayoutSettings();
   }));
   var top=new WrapPanel{Margin=new Thickness(0,8,0,0)};
   top.Children.Add(PreferenceCheck("Enable schedule",s.on,v=>s.on=v));
   if(s.action=="message")top.Children.Add(PreferenceCheck("Skip an active quota window",s.skip,v=>s.skip=v));
   body.Children.Add(top);
   var days=new WrapPanel();
   timeBox[j]=Field(s.time,70,5);AutomationProperties.SetName(timeBox[j],"Start time");days.Children.Add(timeBox[j]);
   for(int d=0;d<7;d++){int k=d;var label=new[]{"Monday","Tuesday","Wednesday","Thursday","Friday","Saturday","Sunday"}[d];days.Children.Add(PreferenceCheck(label,s.days[k],v=>s.days[k]=v));}
   body.Children.Add(days);
   var fields=new WrapPanel();
   msgBox[j]=Field(s.message,250,200);AutomationProperties.SetName(msgBox[j],"Message");fields.Children.Add(msgBox[j]);
   modelBox[j]=Field(s.model,110,64);AutomationProperties.SetName(modelBox[j],"Model");modelBox[j].ToolTip="Cheapest model that starts the window";fields.Children.Add(modelBox[j]);
   if(s.action=="message")body.Children.Add(fields);
   var acts=new WrapPanel();
   acts.Children.Add(ActionButton("Save",()=>ApplySchedule(j),true));
   acts.Children.Add(ActionButton("Run saved action…",()=>RunNow(j)));
   acts.Children.Add(ActionButton("Dry run",()=>{
    if(!Pull(j))return;
    var due=Warmup.Next(s,DateTime.Now);
    notice.Text="Dry run · "+names[j]+" · "+ProfileName(ids[j])+" · "+(s.action=="message"?"First message":"Local reminder")+
     " · "+(due.HasValue?due.Value.ToString("ddd HH:mm"):"schedule off");
   }));
   body.Children.Add(acts);
   var active=Sched(j);var next=Warmup.Next(active,DateTime.Now);
   body.Children.Add(Note("Next run · "+(next.HasValue?next.Value.ToString("ddd HH:mm")+" · "+ProfileName(active.profile??ids[j]):"Off")));
   body.Children.Add(Note("Last run · "+(s.action=="reminder"?localReminderResult[j]:Warmup.Last(j==1,active.profile??ids[j]))));
  }
 }
}
