using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;

partial class Pulse {
 bool Floating{get{return opt.placement=="floating";}}
 bool VisibleAgent(int j){return opt.Connected(j)&&(j==0?opt.floatingCodex:opt.floatingClaude);}
 int VisibleAgentCount{get{return (VisibleAgent(0)?1:0)+(VisibleAgent(1)?1:0);}}
 bool movingWidget,resizingWidget;
 double usageColumnWidth=98;
 double taskbarOpacity=1;

 void SavePlacementOptions(){
  try{opt.Save();}catch(Exception){PlacementStatus="Could not save widget preferences";}
 }

 void ChangePlacement(string placement){
  if(opt.placement==placement)return;
  Dismiss();
  opt.placement=placement;
  Opacity=Floating?1:taskbarOpacity;
  Topmost=!Floating||opt.floatingTopmost;
  opt.Valid();
  RefreshWidgetSurface();
  SavePlacementOptions();
  Place();
 }

 void SetUsageLayout(bool expanded,double column,double shellHeight=112){
  if(medium==expanded&&usageColumnWidth==column&&widgetShellHeight==shellHeight)return;
  medium=expanded;usageColumnWidth=column;widgetShellHeight=shellHeight;
  Draw();UpdateLayout();
 }

 // Rebuild the shell when placement changes, while retaining the provider controls and data.
 void RefreshWidgetSurface(){
  var parent=VisualTreeHelper.GetParent(strip);
  var border=parent as Border;
  var panel=parent as DockPanel;
  if(border!=null)border.Child=null;
  if(panel!=null)panel.Children.Remove(strip);
  if(!Floating){Content=Surface(strip,false);return;}
  var dock=new DockPanel();
  var move=WidgetGrip("⋮⋮","Move widget",Cursors.SizeAll);
  DockPanel.SetDock(move,Dock.Left);
  System.Drawing.Point start=default(System.Drawing.Point);
  Box origin=default(Box);
  move.DragStarted+=(s,e)=>{
   Dismiss();movingWidget=true;
   start=Forms.Cursor.Position;
   GetWindowRect(new WindowInteropHelper(this).Handle,out origin);
  };
  move.DragDelta+=(s,e)=>{
   var cursor=Forms.Cursor.Position;
   var hwnd=new WindowInteropHelper(this).Handle;
   SetWindowPos(hwnd,IntPtr.Zero,origin.x+cursor.X-start.X,origin.y+cursor.Y-start.Y,0,0,0x15);
  };
  move.DragCompleted+=(s,e)=>{
   movingWidget=false;Box end;
   if(GetWindowRect(new WindowInteropHelper(this).Handle,out end)){
    opt.floatingX=end.x;opt.floatingY=end.y;
   }
   Place();SavePlacementOptions();
  };
  if(!opt.widget.locked)dock.Children.Add(move);
  var resize=WidgetGrip("⋮","Resize widget",Cursors.SizeWE);
  DockPanel.SetDock(resize,Dock.Right);
  System.Drawing.Point resizeStart=default(System.Drawing.Point);
  int initialWidth=0;
  resize.DragStarted+=(s,e)=>{
   Dismiss();resizingWidget=true;movingWidget=true;
   resizeStart=Forms.Cursor.Position;initialWidth=opt.floatingWidth;
   Box frame;
   if(GetWindowRect(new WindowInteropHelper(this).Handle,out frame)){
    opt.floatingX=frame.x;opt.floatingY=frame.y;
   }
  };
  resize.DragDelta+=(s,e)=>{
   opt.floatingWidth=initialWidth+(int)Math.Round((Forms.Cursor.Position.X-resizeStart.X)/VisualTreeHelper.GetDpi(this).DpiScaleX);
   opt.Valid();Place();
  };
  resize.DragCompleted+=(s,e)=>{movingWidget=resizingWidget=false;Place();SavePlacementOptions();};
  if(!opt.widget.locked)dock.Children.Add(resize);
  dock.Children.Add(strip);
  var surface=Surface(dock,false);
  var tint=C(light?"#F3F3F3":"#202020");
  tint.A=(byte)(255*opt.floatingOpacity/100);
  surface.Background=new SolidColorBrush(tint);
  Content=surface;
 }

 Thumb WidgetGrip(string glyph,string label,Cursor cursor){
  var visual=new FrameworkElementFactory(typeof(Border));
  visual.SetValue(Border.BackgroundProperty,Brushes.Transparent);
  var text=new FrameworkElementFactory(typeof(TextBlock));
  text.SetValue(TextBlock.TextProperty,glyph);
  text.SetValue(TextBlock.ForegroundProperty,ColorOf(Sub));
  text.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Center);
  text.SetValue(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center);
  visual.AppendChild(text);
  var thumb=new Thumb{Width=17,Cursor=cursor,ToolTip=label,Template=new ControlTemplate(typeof(Thumb)){VisualTree=visual}};
  AutomationProperties.SetName(thumb,label);
  return thumb;
 }

 // Floating coordinates are stored in screen pixels and clamped to a current monitor's work area.
 void PlaceFloating(IntPtr hwnd){
  if(movingWidget&&!resizingWidget)return;
  Topmost=opt.floatingTopmost;
  var screen=opt.floatingX.HasValue&&opt.floatingY.HasValue
   ?Forms.Screen.FromPoint(new System.Drawing.Point(opt.floatingX.Value,opt.floatingY.Value))
   :Forms.Screen.PrimaryScreen;
  var area=screen.WorkingArea;
  var dpi=VisualTreeHelper.GetDpi(this);
  double requested=Math.Min(opt.floatingWidth,(area.Width-16)/dpi.DpiScaleX);
  ((FrameworkElement)Content).Width=requested;
  // The two grips, border, separator and each provider tile consume fixed space.
  int count=VisibleAgentCount;
  double grips=opt.widget.locked?2:36;
  SetUsageLayout(true,Math.Max(44,(requested-grips-(count==2?5:0))/count-38));
  UpdateLayout();
  int width=(int)Math.Ceiling(ActualWidth*dpi.DpiScaleX);
  int height=(int)Math.Ceiling(ActualHeight*dpi.DpiScaleY);
  int x=Math.Max(area.Left,Math.Min(opt.floatingX??area.Right-width-16,area.Right-width));
  int y=Math.Max(area.Top,Math.Min(opt.floatingY??area.Bottom-height-16,area.Bottom-height));
  Box frame;
  if(!GetWindowRect(hwnd,out frame)||frame.x!=x||frame.y!=y)
   SetWindowPos(hwnd,IntPtr.Zero,x,y,0,0,0x15);
  if(!IsVisible)Show();
  PlacementStatus="Floating · active";
 }

 System.Drawing.Rectangle DetailArea(){
  return IsVisible?Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea:
   Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
 }

 // Let hover content set the height. Widen to two cards if the stacked layout exceeds the work area.
 void FitHoverCards(){
  var panel=(FrameworkElement)detail.Content;
  panel.Measure(new Size(detail.Width,Double.PositiveInfinity));
  if(panel.DesiredSize.Height<=detail.MaxHeight)return;
  detail.Width=Math.Min(Math.Max(detail.Width,520),(DetailArea().Width-16)/VisualTreeHelper.GetDpi(this).DpiScaleX);
  FillCards(true);
 }

 void PositionDetail(){
  var hwnd=new WindowInteropHelper(detail).Handle;
  if(hwnd==IntPtr.Zero||!detail.IsVisible)return;
  detail.UpdateLayout();
  Box frame,anchor;
  if(!GetWindowRect(hwnd,out frame))return;
  var area=DetailArea();
  if(!IsVisible||!GetWindowRect(new WindowInteropHelper(this).Handle,out anchor))
   anchor=new Box{x=area.Right,right=area.Right,y=area.Bottom,bottom=area.Bottom};
  int w=frame.right-frame.x,h=frame.bottom-frame.y;
  int above=anchor.y-area.Top,below=area.Bottom-anchor.bottom;
  int y=above>=h+6||above>=below?anchor.y-h-6:anchor.bottom+6;
  int x=Math.Max(area.Left+4,Math.Min(anchor.right-w,area.Right-w-4));
  y=Math.Max(area.Top+4,Math.Min(y,area.Bottom-h-4));
  if(frame.x!=x||frame.y!=y)SetWindowPos(hwnd,IntPtr.Zero,x,y,0,0,0x15);
 }
}
