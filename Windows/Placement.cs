using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;

partial class Pulse {
 [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
 [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
 [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorData data);
 [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint relation);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,System.Text.StringBuilder name,int size);
 delegate void WinEvent(IntPtr hook,uint what,IntPtr hwnd,int item,int child,uint thread,uint time);
 [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint from,uint to,IntPtr module,WinEvent callback,uint process,uint thread,uint flags);
 [StructLayout(LayoutKind.Sequential)] struct MonitorData { public int size; public Box bounds, work; public uint flags; }
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string message);

 // The Explorer accessibility provider can block inside COM. Only this disposable child
 // enters UI Automation. Never enumerate window titles or persist desktop data.
 static bool RunPlacementProbe(){
  var args=Environment.GetCommandLineArgs();
  if(args.Length!=2 || args[1]!="--placement-probe")return false;
  string answer="unavailable";
  try{
   var taskbar=FindWindow("Shell_TrayWnd",null);
   Box b;
   if(taskbar!=IntPtr.Zero && GetWindowRect(taskbar,out b)){
    int left=b.x, right=b.right;
    bool hasTasks=false;
    var request=new CacheRequest();
    request.AutomationElementMode=AutomationElementMode.None;
    request.Add(AutomationElement.BoundingRectangleProperty);
    request.Add(AutomationElement.ClassNameProperty);
    request.Add(AutomationElement.ControlTypeProperty);
    var root=AutomationElement.FromHandle(taskbar);
    using(request.Activate()){
     foreach(AutomationElement item in root.FindAll(TreeScope.Descendants,System.Windows.Automation.Condition.TrueCondition)){
      Rect r=item.Cached.BoundingRectangle;
      if(r.IsEmpty || r.Width<=0 || r.Height<=0 || r.Bottom<=b.y || r.Top>=b.bottom || r.Width>=b.right-b.x-2)continue;
      string cls=item.Cached.ClassName??"";
      if(cls=="TrayNotifyWnd" || cls.StartsWith("SystemTray.",StringComparison.Ordinal)){
       right=Math.Min(right,(int)Math.Floor(r.Left));
      }else if(cls.Contains("TaskListButton") || cls=="MSTaskSwWClass" || cls=="ToggleButton" || item.Cached.ControlType==ControlType.Button){
       hasTasks=true;
       left=Math.Max(left,(int)Math.Ceiling(r.Right));
      }
     }
    }
    if(hasTasks && right<b.right && left>b.x && left<=b.right && right>b.x)
     answer=String.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5}",b.x,b.y,b.right-b.x,b.bottom-b.y,left,right);
   }
  }catch(Exception){ /* Explorer is restarting or the UIA tree changed during enumeration. */ }
  Console.WriteLine(answer);
  return true;
 }

 static string ReadPlacementProbe(){
  try{
   var start=new ProcessStartInfo(typeof(Pulse).Assembly.Location,"--placement-probe"){
    UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true
   };
   using(var child=Process.Start(start)){
    // The response is a single, bounded line, well below pipe capacity.
    if(!child.WaitForExit(1800)){
     child.Kill();
     child.WaitForExit(250);
     return null;
    }
    Assessment.Child(child,"placement");return child.ExitCode==0?child.StandardOutput.ReadLine():null;
   }
  }catch(Exception){return null;}
 }

 // Compare only shell geometry, including the native task-list proxy. Its bounds
 // can be narrower than the XAML controls, so use it for invalidation only.
 struct LayoutStamp {public IntPtr taskbar; public Box bar,tray,tasks,monitor;}
 static bool CurrentLayout(out LayoutStamp stamp){
  stamp=new LayoutStamp();
  var h=FindWindow("Shell_TrayWnd",null);
  if(h==IntPtr.Zero || !IsWindowVisible(h) || !GetWindowRect(h,out stamp.bar))return false;
  stamp.taskbar=h;
  var mi=new MonitorData{size=Marshal.SizeOf(typeof(MonitorData))};
  if(!GetMonitorInfo(MonitorFromWindow(h,0),ref mi))return false;
  stamp.monitor=mi.bounds;
  var b=stamp.bar;var m=mi.bounds;
  if(b.bottom-b.y<32 || b.right-b.x<b.bottom-b.y || b.y<m.y || b.bottom>m.bottom ||
     b.x<m.x || b.right>m.right)return false;
  var trayHandle=FindWindowEx(h,IntPtr.Zero,"TrayNotifyWnd",null);
  var tasks=FindWindowEx(h,IntPtr.Zero,"ReBarWindow32",null);
  if(trayHandle!=IntPtr.Zero)GetWindowRect(trayHandle,out stamp.tray);
  if(tasks!=IntPtr.Zero)GetWindowRect(tasks,out stamp.tasks);
  return true;
 }
 static bool Covered(LayoutStamp stamp){
  IntPtr fg=GetForegroundWindow();Box f;
  var m=stamp.monitor;
  return fg!=IntPtr.Zero && fg!=stamp.taskbar && GetWindowRect(fg,out f) &&
   f.x<=m.x && f.y<=m.y && f.right>=m.right && f.bottom>=m.bottom && !PlacementRules.ShellSurface(ClassOf(fg));
 }
 static string ClassOf(IntPtr hwnd){
  var name=new System.Text.StringBuilder(256);
  return GetClassName(hwnd,name,name.Capacity)>0?name.ToString():"";
 }
 // The taskbar is topmost too, so Explorer can raise it over the bar. The bar then still counts as visible.
 static bool Behind(IntPtr hwnd,IntPtr taskbar){
  int steps=0;
  for(var h=GetWindow(hwnd,3);h!=IntPtr.Zero&&steps++<4096;h=GetWindow(h,3))if(h==taskbar)return true;
  return false;
 }
 void KeepInFront(IntPtr hwnd,IntPtr taskbar){
  if(!IsVisible||!Behind(hwnd,taskbar))return;
  // Windows can report success without moving the window, so look again before saying so.
  SetWindowPos(hwnd,new IntPtr(-1),0,0,0,0,0x13);
  placementLog.Add(DateTime.Now,Behind(hwnd,taskbar)?"Still behind the taskbar · retrying":"Moved back in front of the taskbar");
 }
 // Same taskbar, same place. The task list and the notification area may differ.
 static bool SameBar(LayoutStamp a,LayoutStamp b){return a.taskbar==b.taskbar&&a.bar.Equals(b.bar)&&a.monitor.Equals(b.monitor);}
 static Rect Free(LayoutStamp stamp,int left,int right){
  var b=stamp.bar;
  PlacementRules.Clamp(ref left,ref right,b.x,b.right,stamp.tasks.right,stamp.tray.x);
  return left<right?new Rect(left,b.y,right-left,b.bottom-b.y):Rect.Empty;
 }

 readonly Stopwatch layoutClock=Stopwatch.StartNew();
 LayoutStamp cachedStamp;
 Rect cachedGap=Rect.Empty;
 long probeDue;
 int shellCreated;
 int probeFailures;
 bool attached,wasCovered,pendingLayout;
 WinEvent foregroundChanged; // Kept in a field so the callback is not collected while Windows holds it.
 readonly PlacementLog placementLog=new PlacementLog();
 string placementStatus="Checking taskbar";
 string PlacementStatus {
  get{return placementStatus;}
  set{if(value!=placementStatus){placementStatus=value;placementLog.Add(DateTime.Now,value);}}
 }
 IntPtr LayoutMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled){
  // WM_DISPLAYCHANGE, WM_DPICHANGED, WM_SETTINGCHANGE, resume, Explorer restart.
  if(msg==0x7e || msg==0x2e0 || msg==0x1a || (msg==0x218 && w.ToInt64()==18) || (shellCreated!=0 && msg==shellCreated)){
   // The bar keeps its place while this is checked. Place() drops the position itself if the taskbar moved.
   probeDue=0;
   PlaceSoon();
  }
  return IntPtr.Zero;
 }
 void PlaceSoon(){
  if(pendingLayout)return;
  pendingLayout=true;
  Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{pendingLayout=false;Place();}));
 }
 // For the menu and for opening AgentPulse again: forget what is known and place the bar from scratch.
 void BringBack(){
  if(opt.widgetHidden){opt.widgetHidden=false;SavePlacementOptions();}
  cachedGap=Rect.Empty;probeDue=0;probeFailures=0;
  if(IsVisible){Dismiss();Hide();}
  placementLog.Add(DateTime.Now,"Bring back requested");
  Place();
 }
 void HideStrip(string reason){
  PlacementStatus=reason;
  if(IsVisible){Dismiss();Hide();}
 }
 async void Place(){
  if(Dispatcher.HasShutdownStarted || Application.Current==null)return;
  if(opt.widgetHidden||VisibleAgentCount==0){HideStrip("Tray fallback · bar hidden");return;}
  try{
   var hwnd=new WindowInteropHelper(this).Handle;
   var source=HwndSource.FromHwnd(hwnd);
   if(source==null || source.CompositionTarget==null)return;
   if(!attached){
    attached=true;
    shellCreated=RegisterWindowMessage("TaskbarCreated");
    source.AddHook(LayoutMessage);
    // EVENT_SYSTEM_FOREGROUND, outside this process: using the taskbar or leaving a full-screen app is handled at once.
    foregroundChanged=(hook,what,h,item,child,thread,time)=>{if(!Floating)PlaceSoon();};
    SetWinEventHook(3,3,IntPtr.Zero,foregroundChanged,0,0,2);
   }
   if(Floating){PlaceFloating(hwnd);return;}
   LayoutStamp stamp;
   if(!CurrentLayout(out stamp)){
    probeDue=0;
    HideStrip("Tray fallback · taskbar hidden or unavailable");return;
   }
   if(Covered(stamp)){
    wasCovered=true;
    HideStrip("Hidden · full screen");return;
   }
   if(!SameBar(stamp,cachedStamp)){
    cachedGap=Rect.Empty;probeFailures=0;
    HideStrip("Checking taskbar layout");
   }
   if(wasCovered || !stamp.Equals(cachedStamp)){
    // Only the task list or the notification area changed: keep the bar, clear of both, until the new reading arrives.
    probeDue=0;wasCovered=false;cachedStamp=stamp;
    if(!cachedGap.IsEmpty){
     cachedGap=Free(stamp,(int)cachedGap.Left,(int)cachedGap.Right);
     ApplyGap(hwnd,source);
    }
   }
   KeepInFront(hwnd,stamp.taskbar);
   if(placing)return;
   if(layoutClock.ElapsedMilliseconds>=probeDue){
    placing=true;
    string line;
    try{line=await Task.Run(()=>ReadPlacementProbe());}
    finally{placing=false;}
    if(Dispatcher.HasShutdownStarted || Application.Current==null || Floating)return;
    LayoutStamp current;
    if(opt.widgetHidden || !CurrentLayout(out current) || !current.Equals(stamp) || Covered(current)){
     // This reading is out of date. The next pass compares the new layout and decides whether to hide.
     probeDue=0;return;
    }
    int left,right;var b=current.bar;
    bool read=PlacementRules.ReadGap(line,b.x,b.y,b.right-b.x,b.bottom-b.y,out left,out right);
    probeFailures=read?0:probeFailures+1;
    if(read)cachedGap=Free(current,left,right);
    else if(!PlacementRules.KeepLastGap(!cachedGap.IsEmpty,probeFailures))cachedGap=Rect.Empty;
    // Defensive refresh for shell layouts without native proxy windows.
    probeDue=layoutClock.ElapsedMilliseconds+(!read||cachedGap.IsEmpty?2400:stamp.tasks.right==0?5000:45000);
   }
   ApplyGap(hwnd,source);
  }catch(Exception){probeDue=0;HideStrip("Tray fallback · retrying");}
 }

 // Sizes the bar for the known free space and moves it there, or hides it if it does not fit.
 void ApplyGap(IntPtr hwnd,HwndSource source){
  var gap=cachedGap;
  var target=source.CompositionTarget;
  if(target==null)return;
  var scale=target.TransformToDevice;
  // Auto picks the medium strip when the free taskbar gap fits it; otherwise compact.
  double available=gap.IsEmpty?0:(gap.Width-12)/scale.M11;
  bool want=opt.strip=="medium"||(opt.strip!="compact"&&available>=310);
  // Auto offers each provider up to 180 px of a free gap; the tile then takes only what its text needs.
  double column=opt.strip=="custom" ? Math.Max(98,(Math.Min(opt.taskbarWidth,available)-86)/2) :
   opt.strip=="auto" ? Math.Max(98,Math.Min(180,Math.Floor((available-86)/2))) : 98;
  double shellHeight=gap.IsEmpty?0:gap.Height/scale.M22;
  if(opt.widget.Rows(shellHeight,WidgetLineHeight)==0){HideStrip("Tray fallback · taskbar slot is too short");return;}
  SetUsageLayout(want,column,shellHeight);
  int width=(int)Math.Ceiling(ActualWidth*scale.M11),height=(int)Math.Ceiling(ActualHeight*scale.M22);
  if(width<1 || height<1 || gap.IsEmpty || gap.Width<width+12 || gap.Height<height){
   probeDue=Math.Min(probeDue,layoutClock.ElapsedMilliseconds+2400);HideStrip(probeFailures>0?"Tray fallback · taskbar could not be read":"Tray fallback · no free space");return;
  }
  int x=(int)gap.Right-width-6,y=(int)gap.Top+((int)gap.Height-height)/2;
  Box old;
  if(!IsVisible || !GetWindowRect(hwnd,out old) || old.x!=x || old.y!=y || old.right!=x+width || old.bottom!=y+height){
   if(!SetWindowPos(hwnd,new IntPtr(-1),x,y,width,height,0x10)){HideStrip("Tray fallback · placement failed");return;}
   if(!IsVisible)Show();
  }
  PlacementStatus="Taskbar · active";
 }
}


