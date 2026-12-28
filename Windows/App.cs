using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Forms=System.Windows.Forms;
using Path=System.IO.Path;
[assembly:System.Reflection.AssemblyVersion("0.7.2.0")]
[assembly:System.Reflection.AssemblyFileVersion("0.7.2.0")]
partial class Pulse : Window {
 [DllImport("user32.dll")] static extern IntPtr FindWindow(string cls,string name);
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Box r);
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
 [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
 [StructLayout(LayoutKind.Sequential)] struct Box {public int x,y,right,bottom;}
 static string home=AppDomain.CurrentDomain.BaseDirectory,helper=Path.Combine(home,"PulseStatus.exe");
 static string prefs=Path.Combine(Usage.Root,"selection.txt");
 int[] ids={0,0};int count=1;
 Usage[] data={new Usage(),new Usage()},last=new Usage[2];
 string[] names={"Codex","Claude"};
 Geometry[] marks=new Geometry[2];
 Forms.NotifyIcon tray=new Forms.NotifyIcon();
 StackPanel strip=new StackPanel{Orientation=Orientation.Horizontal};
 Window detail;
 int showing=-1;
 bool pinned,busy,placing,alerts=true;
 long next=0,claudeNext=0,paint=0;
 DispatcherTimer leave=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(320)};
 static Brush ColorOf(string h){return new SolidColorBrush((Color)ColorConverter.ConvertFromString(h));}
 static void Configure(Window w){
  w.WindowStyle=WindowStyle.None;w.ResizeMode=ResizeMode.NoResize;w.AllowsTransparency=true;w.Background=Brushes.Transparent;w.Topmost=true;w.ShowInTaskbar=false;w.ShowActivated=false;w.SizeToContent=SizeToContent.WidthAndHeight;
 }
 static TextBlock Text(string s,double size,string color){
  return new TextBlock{Text=s,Foreground=ColorOf(color),FontFamily=displayFont,FontSize=size*displayScale,Tag=size,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
 }
 Button[] buttons=new Button[2];
 StackPanel[] rows=new StackPanel[2];
 string[] tileKeys=new string[2];
 Border separator;
 void Draw(){
  if(buttons[0]==null){
   for(int i=0;i<2;i++){
    int j=i;
    if(i==1){
     separator=new Border{Width=1,Height=20,Margin=new Thickness(2,0,2,0),Background=ColorOf(Track)};
     strip.Children.Add(separator);
    }
    var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(6,2,6,2)};rows[j]=row;
    var b=new Button{Content=row,Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),Template=new ControlTemplate(typeof(Button)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))}};
    b.MouseEnter+=(s,e)=>{leave.Stop();if(opt.widget.hover&&!pinned)ShowDetail(j,false);};
    b.MouseLeave+=(s,e)=>leave.Start();
    b.GotKeyboardFocus+=(s,e)=>{if(!pinned)ShowDetail(j,false);};
    b.Click+=(s,e)=>{if(showing>=0&&pinned)Dismiss();else ShowDetail(j,true);};
    strip.Children.Add(b);buttons[j]=b;
   }
  }
  int first=AgentOrder()[0];
  if(strip.Children[0]!=buttons[first]){
   strip.Children.Clear();strip.Children.Add(buttons[first]);strip.Children.Add(separator);strip.Children.Add(buttons[1-first]);
  }
  separator.Visibility=VisibleAgentCount==2?Visibility.Visible:Visibility.Collapsed;
  long now=Usage.Now;
  for(int j=0;j<2;j++){
   var u=data[j];
   buttons[j].Visibility=VisibleAgent(j)?Visibility.Visible:Visibility.Collapsed;
   string key=NativeTileWidth+"|"+widgetShellHeight+"|"+light+"|"+u.Percent(now)+"|"+u.reset+"|"+u.weekly+
    "|"+(u.WeekFresh(now)?u.week.ToString():"-")+"|"+(now/60)+"|"+(j==1&&claudeStatus!=null?claudeStatus.outcome+claudeStatus.noWindow:"");
   if(key!=tileKeys[j]){
    tileKeys[j]=key;rows[j].Children.Clear();
    rows[j].Children.Add(WidgetTile(j,NativeTileWidth,widgetShellHeight));
    string warning=WidgetWarning(j,u,now);
    string accessible=Label(j)+(warning.Length==0?"":" · "+warning);
    AutomationProperties.SetName(buttons[j],accessible);
   }
  }
  if(showing>=0){FillCards();if(!pinned){FitHoverCards();PositionDetail();}}
  RefreshSettingsPreview();
  tray.Text=("AgentPulse · Codex "+data[0].Percent(Usage.Now)+" · Claude "+data[1].Percent(Usage.Now));
 }
 string ProfileName(int id){return id==0?"Default":"Profile "+(id+1);}
 void UpdateDetails(int j){if(showing>=0)FillCards();}
 bool hiding;
 void Dismiss(){
  if(hiding)return;
  hiding=true;
  try{showing=-1;pinned=false;detail.Hide();}
  finally{hiding=false;}
 }
 void ShowDetail(int j,bool hold){
  if(hiding || (!hold && settings!=null))return;
  if(movingWidget)return;
  if(showing<0||pinned!=hold)detail.Content=Flyout(hold);
  showing=j;pinned=hold;
  detail.Topmost=!Floating||opt.floatingTopmost;
  detail.SizeToContent=hold?SizeToContent.Manual:SizeToContent.Height;
  var area=DetailArea();
  var scale=VisualTreeHelper.GetDpi(this);
  detail.Width=Math.Min(opt.flyW,(area.Width-16)/scale.DpiScaleX);
  detail.MaxHeight=(area.Height-12)/scale.DpiScaleY;
  detail.Height=hold?Math.Min(opt.flyH,detail.MaxHeight):Double.NaN;
  FillCards();
  if(!hold)FitHoverCards();
  detail.Show();
  PositionDetail();
  if(hold)detail.Activate();
 }
 void Update(int j,Usage u){
  string alert=null;
  if(opt.alertRules.rules!=null)DeliverRules(j,alertBaseline[j],u,Usage.Now,false);
  else if(alerts&&!opt.alertRules.QuietAt(DateTime.Now)&&last[j]!=null&&last[j].accountKey==u.accountKey)
   alert=PulseState.Alert(j,u.accountKey,last[j],u,Usage.Now,threshold,out alertWarning);
  if(alert!=null&&alerts)SendUsageAlert(j,alert);
  StoreAlertReading(j,u,Usage.Now);
  if(u.Fresh(Usage.Now))last[j]=u;
  else if(last[j]!=null&&u.accountKey!=null&&last[j].accountKey!=u.accountKey)last[j]=null;
  data[j]=u;Draw();RefreshReading();
 }
 static Usage Fetch(int id,bool identity=false){
  try{
   using(var p=Process.Start(new ProcessStartInfo(helper,(identity?"identity ":"read ")+id){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})){
    if(!p.WaitForExit(32000)){p.Kill();throw new TimeoutException();}
    Assessment.Child(p,"bridge");return new JavaScriptSerializer().Deserialize<Usage>(p.StandardOutput.ReadToEnd())??new Usage();
   }
  }catch(Exception){return new Usage{status="Codex helper unavailable"};}
 }
 async void Tick(){
  long now=Usage.Now;
  if(now/60!=lastReminderMinute){
   lastReminderMinute=now/60;
   for(int j=0;j<2;j++){DeliverRules(j,null,data[j],now,true);CheckLocalReminder(j);}
  }
  if(opt.Connected(1)&&!paused[1] && now>=claudeNext&&!loggingIn[1])ProbeClaude();
  if(PreferredLight()!=light)Restyle();
  if(now>=paint){Draw();RefreshReading();paint=now+30;}
  if(opt.autoUpdate&&!checking&&now-opt.lastCheck>86400)CheckUpdates(false);
  Assessment.Tick(data,IsVisible);HealthTick();
  if(!opt.Connected(0)||paused[0]||busy||now<next||loggingIn[0])return;
  busy=true;int id=ids[0],epoch=generation[0];next=now+minutes*60;
  try{
   var u=await Task.Run(()=>Fetch(id));
   if(!opt.Connected(0)||id!=ids[0]||paused[0]||generation[0]!=epoch)return;
   if(u.Fresh(Usage.Now)){
    failures=0;next=Math.Min(next,u.reset+2);
   }else{
    next=now+Math.Min(900,30L<<Math.Min(5,failures++));
    // A failed or timed-out read keeps the last good reading; Fresh() still expires it after 15 minutes.
    if(data[0].Fresh(Usage.Now)&&(u.accountKey==null||u.accountKey==data[0].accountKey))return;
   }
   Update(0,u);
  }finally{busy=false;}
 }
 string[] saved;
 string stateWarning="",alertWarning="";
 void ApplyOptions(string[] a){
  count=int.Parse(a[0]);ids[0]=int.Parse(a[1]);ids[1]=int.Parse(a[2]);alerts=bool.Parse(a[3]);LoadOptions(a);
 }
 bool Save(){
  var csv=String.Join(",",count,ids[0],ids[1],alerts,threshold,minutes,taskbarOpacity.ToString(System.Globalization.CultureInfo.InvariantCulture),paused[0],paused[1],glow);
  if(PulseState.Save(prefs,csv,out stateWarning)){saved=csv.Split(',');return true;}
  ApplyOptions(saved);
  if(settings==null)MessageBox.Show("Could not save preferences. Previous values restored.","AgentPulse");
  else LayoutSettings();
  return false;
 }
 void Select(int j,int n){ids[j]=n;paused[j]=false;if(!Save())return;ResetProfile(j);Dismiss();next=claudeNext=0;Draw();Tick();if(settings!=null)LayoutSettings();}
 void Launch(int j,bool login){
  try{
   int id=ids[j];
   string args=j==0?"login":"auth login --claudeai";
   if(!login){
    string file=Path.Combine(Usage.Profile(id),"statusline.json");Directory.CreateDirectory(Usage.Profile(id));
    File.WriteAllText(file,new JavaScriptSerializer().Serialize(new {statusLine=new {type="command",command=MonitorConfig.Command(helper,id)}}));
    args="--settings \""+file+"\"";
   }
   var spec=Usage.Start(j==1,id,args);
   if(!login){
    using(var folder=new Forms.FolderBrowserDialog{Description="Choose the working folder for this Claude Code session"}){
     if(folder.ShowDialog()!=Forms.DialogResult.OK)return;
     spec.WorkingDirectory=folder.SelectedPath;
    }
   }
   if(login){
    if(loggingIn[j])return;
    revision++;ResetProfile(j);loggingIn[j]=true;Draw();if(settings!=null)LayoutSettings();
    if(j==1)Usage.InvalidateClaude(id);
   }
   spec.EnvironmentVariables.Remove("AGENTPULSE_SAMPLE_START");
   var child=Process.Start(spec); if(login)WaitLogin(child,j,id);
  }catch(Exception){if(login){loggingIn[j]=false;Tick();if(settings!=null)LayoutSettings();}MessageBox.Show("Could not open the provider CLI. Check its installation.");}
 }
 void Menu(){
  Dismiss();var m=new Forms.ContextMenuStrip();m.Items.Add("Settings…",null,(s,e)=>OpenSettings(2));
  for(int i=0;i<2;i++){
   int j=i;var group=new Forms.ToolStripMenuItem(names[j]+" · "+ProfileName(ids[j]));
   group.DropDownItems.Add("Show usage",null,(s,e)=>ShowDetail(j,true));
   for(int n=0;n<count;n++){int id=n;group.DropDownItems.Add(new Forms.ToolStripMenuItem(ProfileName(n),null,(s,e)=>Select(j,id)){Checked=id==ids[j]});}
   if(count<100)group.DropDownItems.Add("Add profile",null,(s,e)=>{count++;Select(j,count-1);});
   if(opt.Connected(j))group.DropDownItems.Add("Sign in via browser…",null,(s,e)=>Launch(j,true));
   if(j==1&&opt.Connected(j))group.DropDownItems.Add("Start monitored Claude Code",null,(s,e)=>Launch(1,false));
   m.Items.Add(group);
  }
  m.Items.Add(Floating?"Place on taskbar":"Float on desktop",null,(s,e)=>ChangePlacement(Floating?"taskbar":"floating"));
  m.Items.Add(opt.widgetHidden?"Show bar":"Hide bar",null,(s,e)=>{opt.widgetHidden=!opt.widgetHidden;SavePlacementOptions();Place();});
  if(!opt.widgetHidden)m.Items.Add("Bring bar back",null,(s,e)=>BringBack());
  if(Floating)m.Items.Add("Reset floating position",null,(s,e)=>{opt.floatingX=opt.floatingY=null;SavePlacementOptions();Place();});
  m.Items.Add("Refresh now",null,(s,e)=>{next=claudeNext=claudePoll=0;Tick();});
  m.Items.Add("Check for updates",null,(s,e)=>{OpenSettings(5);CheckUpdates(true);});
  m.Items.Add(new Forms.ToolStripMenuItem("Usage alerts",null,(s,e)=>{alerts=!alerts;Save();}){Checked=alerts});
  m.Items.Add("Exit AgentPulse",null,(s,e)=>Application.Current.Shutdown());
  m.Closed+=(s,e)=>Dispatcher.BeginInvoke(new Action(()=>m.Dispose()));
  m.Show(Forms.Cursor.Position);
 }
 public Pulse(){
  Directory.CreateDirectory(Usage.Root);
  saved=PulseState.Load(prefs,out stateWarning);ApplyOptions(saved);
  for(int i=0;i<2;i++){using(var r=new StreamReader(typeof(Pulse).Assembly.GetManifestResourceStream(i==0?"codex":"claude")))marks[i]=Geometry.Parse(r.ReadToEnd());marks[i].Freeze();}
  light=PreferredLight();
  ApplyDisplayFont();
  Configure(this);Title="AgentPulse";Left=-2000;Top=-2000;RefreshWidgetSurface();
  detail=new Window{Title="AgentPulse details"};Configure(detail);detail.SizeToContent=SizeToContent.Manual;
  detail.Deactivated+=(s,e)=>{if(pinned&&!IsMouseOver)Dismiss();};
  detail.MouseEnter+=(s,e)=>leave.Stop();detail.MouseLeave+=(s,e)=>leave.Start();
  detail.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape)Dismiss();};
  leave.Tick+=(s,e)=>{leave.Stop();if(!pinned&&!detail.IsMouseOver)Dismiss();};
  MouseRightButtonUp+=(s,e)=>Menu(); PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape)Dismiss();};
  tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(typeof(Pulse).Assembly.Location);tray.Visible=true;
  tray.MouseClick+=(s,e)=>Dispatcher.BeginInvoke(new Action(()=>Menu()));
  Application.Current.Exit+=(s,e)=>{tray.Visible=false;tray.Dispose();};
  for(int j=0;j<2;j++)if(paused[j])data[j]=new Usage{status="Disconnected"};Draw();var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
  timer.Tick+=(s,e)=>{Place();Tick();};Loaded+=(s,e)=>{Place();Tick();timer.Start();};
 }
 [STAThread] public static void Main(){
  if(RunPlacementProbe())return;
  var cli=Environment.GetCommandLineArgs();
  if(cli.Length==3&&cli[1]=="--snapshot"){
   Usage.Root=Path.Combine(cli[2],"isolated-state");
   prefs=Path.Combine(Usage.Root,"selection.txt");
   var snap=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};var p=new Pulse();p.tray.Visible=false;p.Snapshot(cli[2]);p.tray.Dispose();return;
  }
  bool first;using(var mutex=new System.Threading.Mutex(true,"Local\\AgentPulse.Desktop",out first))
  using(var again=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,"Local\\AgentPulse.Again")){
   // Opening AgentPulse while it runs brings the bar back and opens Settings in the running copy.
   if(!first){AllowSetForegroundWindow(-1);again.Set();return;}
   if(Environment.GetCommandLineArgs().Contains("--assess"))Assessment.Start();
   RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
   var main=new Pulse();
   System.Threading.ThreadPool.RegisterWaitForSingleObject(again,(state,late)=>main.Dispatcher.BeginInvoke(new Action(()=>{main.BringBack();main.OpenSettings(2);})),null,-1,false);
   if(Environment.GetCommandLineArgs().Contains("--settings"))main.Dispatcher.BeginInvoke(new Action(()=>main.OpenSettings(2)));app.Run(main);
  }
 }
}
