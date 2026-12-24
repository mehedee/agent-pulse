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
   f.x<=m.x && f.y<=m.y && f.right>=m.right && f.bottom>=m.bottom;
 }
 static Rect ParseGap(string line,LayoutStamp stamp){
  if(String.IsNullOrEmpty(line))return Rect.Empty;
  var parts=line.Split(',');
  if(parts.Length!=6)return Rect.Empty;
  int[] values=new int[6];
  for(int i=0;i<6;i++)if(!Int32.TryParse(parts[i],NumberStyles.Integer,CultureInfo.InvariantCulture,out values[i]))return Rect.Empty;
  var b=stamp.bar;
  if(values[0]!=b.x || values[1]!=b.y || values[2]!=b.right-b.x || values[3]!=b.bottom-b.y)return Rect.Empty;
  var left=Math.Max(values[4],stamp.tasks.right>b.x && stamp.tasks.right<=b.right?stamp.tasks.right:b.x);
  var right=Math.Min(values[5],stamp.tray.x>b.x && stamp.tray.x<b.right?stamp.tray.x:b.right);
  if(left<=b.x || right>=b.right || left>=right)return Rect.Empty;
  return new Rect(left,b.y,right-left,b.bottom-b.y);
 }

 readonly Stopwatch layoutClock=Stopwatch.StartNew();
 LayoutStamp cachedStamp;
 Rect cachedGap=Rect.Empty;
 long probeDue;
 int shellCreated;
 bool attached,wasCovered,pendingLayout;
 string PlacementStatus="Checking taskbar";
 IntPtr LayoutMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled){
  // WM_DISPLAYCHANGE, WM_DPICHANGED, WM_SETTINGCHANGE, resume, Explorer restart.
  if(msg==0x7e || msg==0x2e0 || msg==0x1a || (msg==0x218 && w.ToInt64()==18) || (shellCreated!=0 && msg==shellCreated)){
   probeDue=0;
   cachedGap=Rect.Empty;
   if(!pendingLayout){
    pendingLayout=true;
    Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{pendingLayout=false;Place();}));
   }
  }
  return IntPtr.Zero;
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
   }
   if(Floating){PlaceFloating(hwnd);return;}
   LayoutStamp stamp;
   if(!CurrentLayout(out stamp)){
    cachedGap=Rect.Empty;probeDue=0;
    HideStrip("Tray fallback · taskbar hidden or unavailable");return;
   }
   if(Covered(stamp)){
    wasCovered=true;
    HideStrip("Hidden · full screen");return;
   }
   if(wasCovered || !stamp.Equals(cachedStamp)){
    cachedGap=Rect.Empty;probeDue=0;wasCovered=false;cachedStamp=stamp;
    HideStrip("Checking taskbar layout");
   }
   if(placing)return;
   if(layoutClock.ElapsedMilliseconds>=probeDue){
    placing=true;
    string line;
    try{line=await Task.Run(()=>ReadPlacementProbe());}
    finally{placing=false;}
    if(Dispatcher.HasShutdownStarted || Application.Current==null || Floating)return;
    LayoutStamp current;
    if(!CurrentLayout(out current) || !current.Equals(stamp) || Covered(current)){
     cachedGap=Rect.Empty;probeDue=0;HideStrip("Taskbar changed · retrying");return;
    }
    cachedGap=ParseGap(line,current);
    // Defensive refresh for shell layouts without native proxy windows.
    probeDue=layoutClock.ElapsedMilliseconds+(cachedGap.IsEmpty?2400:stamp.tasks.right==0?5000:45000);
   }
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
    probeDue=Math.Min(probeDue,layoutClock.ElapsedMilliseconds+2400);HideStrip("Tray fallback · no verified space");return;
   }
   int x=(int)gap.Right-width-6,y=(int)gap.Top+((int)gap.Height-height)/2;
   Box old;
   if(!IsVisible || !GetWindowRect(hwnd,out old) || old.x!=x || old.y!=y || old.right!=x+width || old.bottom!=y+height){
    if(!SetWindowPos(hwnd,new IntPtr(-1),x,y,width,height,0x10)){HideStrip("Tray fallback · placement failed");return;}
    if(!IsVisible)Show();
   }
   PlacementStatus="Taskbar · active";
  }catch(Exception){probeDue=0;HideStrip("Tray fallback · retrying");}
 }
}


