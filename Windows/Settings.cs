using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Threading.Tasks;
using Microsoft.Win32;

partial class Pulse {
 Window settings;
 TextBlock identity,reading,notice;
 int page=2,revision,threshold=10,minutes=5;
 bool glow=true;
 bool[] paused=new bool[2];
 const string runKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
 void LoadOptions(string[] a){
  if(a.Length<10)return;
  threshold=Math.Min(99,Math.Max(1,int.Parse(a[4])));
  minutes=Math.Min(15,Math.Max(1,int.Parse(a[5])));
  taskbarOpacity=Math.Min(1,Math.Max(.55,double.Parse(a[6],System.Globalization.CultureInfo.InvariantCulture)));
  Opacity=Floating?1:taskbarOpacity;
  paused[0]=bool.Parse(a[7]);paused[1]=bool.Parse(a[8]);glow=bool.Parse(a[9]);
 }
 static Button Bare(UIElement child,string label){
  var b=new Button{Content=child,BorderThickness=new Thickness(0),Background=Brushes.Transparent,
   Template=new ControlTemplate(typeof(Button)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))}};
  AutomationProperties.SetName(b,label);
  b.MouseEnter+=(s,e)=>b.BeginAnimation(OpacityProperty,new DoubleAnimation(1,TimeSpan.FromMilliseconds(110)));
  b.MouseLeave+=(s,e)=>b.BeginAnimation(OpacityProperty,new DoubleAnimation(.83,TimeSpan.FromMilliseconds(120)));
  return b;
 }
 static Button IconButton(bool gear){
  var grid=new Grid{Width=28,Height=28,Background=Brushes.Transparent};
  string path=gear?"M12,2 V5 M12,19 V22 M2,12 H5 M19,12 H22 M5,5 L7,7 M17,17 L19,19 M5,19 L7,17 M17,7 L19,5 M5,12 A7,7 0 1 1 19,12 A7,7 0 1 1 5,12 M9,12 A3,3 0 1 1 15,12 A3,3 0 1 1 9,12":"M5,5 L19,19 M19,5 L5,19";
  var icon=new System.Windows.Shapes.Path{Data=Geometry.Parse(path),Stroke=Brushes.White,StrokeThickness=1.55,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Width=24,Height=24};
  grid.Children.Add(icon);
  var b=Bare(grid,gear?"Settings":"Close");b.ToolTip=gear?"Settings":"Close";b.Opacity=.8;return b;
 }
 static Button ActionButton(string label,Action action,bool selected=false){
  var text=Text(label,12,selected?SettingsAccent:SettingsInk);
  var frame=new Border{Child=text,CornerRadius=new CornerRadius(5),Padding=new Thickness(9,5,9,5),Background=ColorOf(selected?SettingsSelected:SettingsPanel)};
  var b=new Button{Content=frame,Background=Brushes.Transparent,BorderBrush=ColorOf(SettingsEdge),BorderThickness=new Thickness(1),Padding=new Thickness(0),Margin=new Thickness(0,0,7,6)};
  AutomationProperties.SetName(b,label);
  b.Click+=(s,e)=>action();return b;
 }
 static TextBlock Note(string label){
  var t=Text(label,12,SettingsMuted);t.TextWrapping=TextWrapping.Wrap;t.Margin=new Thickness(0,0,0,12);return t;
 }
 void OpenSettings(int j){
  Dismiss();page=j;
  if(settings==null){
   var w=settings=new Window{Title="AgentPulse Settings",WindowStartupLocation=WindowStartupLocation.CenterScreen};
   Configure(w);w.ShowInTaskbar=true;w.ShowActivated=true;w.Topmost=false;
   w.Closed+=(s,e)=>{settings=null;settingsScroll=null;settingsNav=null;settingsPreview=null;revision++;};
   w.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape)w.Close();};
  }
  LayoutSettings();settings.Show();settings.Activate();Dismiss();
 }
 string Connection(){
  try{return MonitorConfig.State(MonitorConfig.Settings(ids[1]),MonitorConfig.Command(helper,ids[1]));}
  catch{return "Check installation path";}
 }
 void Accounts(StackPanel body,int j){
  var entry=SettingsGroup(body,"Provider connection");
  SettingRow(entry,"Provider artwork",ActionButton("Browse logo catalog",()=>{
   var file=Path.Combine(home,"provider-logos.html");
   try{
    if(!File.Exists(file)){notice.Text="Logo catalog is missing from this installation.";return;}
    Process.Start(new ProcessStartInfo(file){UseShellExecute=true});
   }catch{notice.Text="Could not open the logo catalog.";}
  }));
  if(!opt.Connected(j)){
   SettingRow(entry,this.names[j]+" is removed",ActionButton("Add "+this.names[j],()=>ChangeProvider(j,true),true),
    "Reconnect AgentPulse to this provider. CLI files and sign-in are kept.");
   return;
  }
  var providerActions=new WrapPanel();
  providerActions.Children.Add(PreferenceCheck("Show on bar",j==0?opt.floatingCodex:opt.floatingClaude,v=>{
   if(j==0)opt.floatingCodex=v;else opt.floatingClaude=v;RefreshAppearance();
  }));
  providerActions.Children.Add(ActionButton("Remove provider…",()=>ChangeProvider(j,false)));
  SettingRow(entry,this.names[j],providerActions);
  var profiles=SettingsGroup(body,"Profile");
  var names=System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0,count),ProfileName));
  SettingRow(profiles,"Active profile",SettingsChoice(names,ProfileName(ids[j]),v=>Select(j,Array.IndexOf(names,v))));
  if(count<100)SettingRow(profiles,"Additional account",ActionButton("Add profile",()=>{count++;Select(j,count-1);}));
  identity=Note(paused[j]?"Disconnected from AgentPulse":"Checking local sign-in…");identity.Margin=new Thickness(0,9,0,7);body.Children.Add(identity);
  reading=Note("");reading.Foreground=ColorOf(SettingsAccent);body.Children.Add(reading);
  var actions=new WrapPanel();
  if(!paused[j]){
   actions.Children.Add(ActionButton("Sign in via browser",()=>Launch(j,true)));
   actions.Children.Add(ActionButton("Test connection",()=>{next=claudeNext=claudePoll=0;Tick();CheckLogin(j);}));
   if(j==1&&claudeStatus!=null&&claudeStatus.outcome=="expired")actions.Children.Add(ActionButton("Renew sign-in",()=>{RenewClaude();notice.Text="Renewing the Claude sign-in with one small message…";},true));
  }
  actions.Children.Add(ActionButton(paused[j]?"Resume":"Pause monitoring",()=>Toggle(j)));
  body.Children.Add(actions);
  if(!paused[j]){
   body.Children.Add(Note("Choose Google in the provider’s browser. Disconnect stops monitoring here and keeps the CLI signed in."));
   if(j==1){
    var state=Connection();bool on=state=="Enabled";
    body.Children.Add(Text("Claude Code monitoring",15,SettingsInk));
    body.Children.Add(Note(on?"Enabled · Open a new Claude Code session and use it normally. Usage appears after a response supplies limits.":state=="Available"?"Enable monitoring to collect quota readings in regular Claude Code sessions. Only usage fields are saved.":state+" · Your settings are preserved. Use a monitored session instead."));
    var controls=new WrapPanel();
    if(on||state=="Available")controls.Children.Add(ActionButton(on?"Disable monitoring":"Enable monitoring",()=>ChangeMonitor(!on),!on));
    controls.Children.Add(ActionButton("Start monitored session",()=>Launch(1,false)));
    body.Children.Add(controls);
   }else body.Children.Add(Note("Shows Codex usage on your ChatGPT plan. Chat message limits are separate."));
   if(!loggingIn[j])CheckLogin(j);else identity.Text="Signing in…";
  }
  RefreshReading();
 }
 void ChangeProvider(int j,bool connected){
  if(loggingIn[j]){notice.Text="Finish sign-in before changing the provider.";return;}
  if(!connected&&MessageBox.Show("Remove "+names[j]+" from AgentPulse and stop its schedule? Your CLI sign-in and files are kept.",
   "AgentPulse",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
  var schedule=Sched(j);bool wasOn=schedule.on;
  opt.SetConnected(j,connected);
  if(!connected)schedule.on=false;
  try{opt.Save();}
  catch{opt.SetConnected(j,!connected);schedule.on=wasOn;notice.Text="Could not save the provider change.";return;}
  draftSchedules[j]=null;
  ResetProfile(j);
  string warning=null;
  if(!connected){
   try{Warmup.Register(j==1,ids[j],schedule,helper);}
   catch{warning="The selected provider is disabled. Windows could not remove its inactive task.";}
   if(j==1){
    for(int id=0;id<count;id++){
     try{
      var path=MonitorConfig.Settings(id);var cmd=MonitorConfig.Command(helper,id);
      if(MonitorConfig.State(path,cmd)=="Enabled")MonitorConfig.Set(path,cmd,false);
     }catch{warning="The provider is disabled. Review the existing Claude status-line configuration.";}
    }
   }
  }
  Draw();Place();Tick();LayoutSettings();
  if(warning!=null)notice.Text=warning;
 }
 void ChangeMonitor(bool on){
  try{
   if(on&&!File.Exists(helper))throw new FileNotFoundException();
   MonitorConfig.Set(MonitorConfig.Settings(ids[1]),MonitorConfig.Command(helper,ids[1]),on);
   LayoutSettings();claudeNext=0;Tick();
  }catch(InvalidOperationException ex){notice.Text=ex.Message;}
  catch{notice.Text="Could not safely update the Claude settings. Check the file and try again.";}
 }
 void Toggle(int j){
  if(loggingIn[j]){notice.Text="Finish the browser sign-in first.";return;}
  bool remove=!paused[j]&&j==1&&Connection()=="Enabled";
  paused[j]=!paused[j];
  if(!Save())return;
  if(remove){
   try{MonitorConfig.Set(MonitorConfig.Settings(ids[1]),MonitorConfig.Command(helper,ids[1]),false);}
   catch{
    paused[j]=false;
    Save();ResetProfile(j);Draw();LayoutSettings();Tick();
    notice.Text="Claude settings changed or are locked. Monitoring configuration was preserved.";
    return;
   }
  }
  ResetProfile(j);
  next=claudeNext=0;Draw();LayoutSettings();Tick();
 }
 void RefreshReading(){
  if(settings==null||page>1||paused[page]||reading==null)return;
  var v=data[page];
  string when=LocalTime(Math.Max(v.seen,v.weekSeen));
  reading.Text=(v.Fresh(Usage.Now)?v.Percent(Usage.Now)+" left":v.WeekFresh(Usage.Now)?"Weekly only":v.State(Usage.Now))+(ClaudeProblem(page)==null?"":"   ·   "+ClaudeProblem(page))+"   ·   Last reading "+when;
 }
 async void CheckLogin(int j){
  if(loggingIn[j])return;
  int id=ids[j],token=++revision,epoch=generation[j];
  identity.Text="Checking local sign-in…";
  string result;
  try{result=j==1?await ClaudeProbe(id):await Task.Run(()=>Fetch(id,true).status);}
  catch{result="Unable to check sign-in. Check the provider CLI.";}
  if(loggingIn[j]||epoch!=generation[j]||token!=revision||settings==null||page!=j||ids[j]!=id)return;
  accounts[j]=result;if(j==1){claudeNext=0;Tick();}
  identity.Text=result;RefreshReading();
 }
 async void WaitLogin(Process child,int j,int id){
  try{using(child){await Task.Run(()=>child.WaitForExit());}}catch{}
  finally{loggingIn[j]=false;}
  if(paused[j])return;
  next=claudeNext=0;Tick();
  if(settings!=null)LayoutSettings();
 }
 static CheckBox PreferenceCheck(string label,bool enabled,Action<bool> change){
  var check=new CheckBox{Content=label,IsChecked=enabled,Foreground=ColorOf(SettingsInk),Margin=new Thickness(0,3,8,3),FontSize=11*displayScale};
  check.Checked+=(s,e)=>change(true);check.Unchecked+=(s,e)=>change(false);
  return check;
 }
 void RefreshAppearance(){
  opt.Valid();SavePlacementOptions();tileKeys=new string[2];Draw();Place();
 }
}
