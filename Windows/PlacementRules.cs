using System;
using System.Collections.Generic;
using System.Globalization;

// Decisions about when the taskbar bar stays, moves or hides. No window calls here, so the checks can run them.
static class PlacementRules {
 // A few failed readings in a row are normal while Explorer is busy. After that the last position is no longer trusted.
 public const int MaxFailures=3;

 // The desktop, Start, Task View and Alt+Tab fill the monitor but leave the taskbar in view. They are not full-screen apps.
 public static bool ShellSurface(string windowClass){
  return windowClass=="Progman"||windowClass=="WorkerW"||windowClass=="Windows.UI.Core.CoreWindow"||
   windowClass=="XamlExplorerHostIslandWindow"||windowClass=="MultitaskingViewFrame";
 }

 // Reads "x,y,width,height,left,right" from the placement probe. False means the reading failed or belongs to another
 // taskbar layout; true with left>=right means the taskbar was read and has no free space.
 public static bool ReadGap(string line,int x,int y,int width,int height,out int left,out int right){
  left=right=0;
  var parts=(line??"").Split(',');
  if(parts.Length!=6)return false;
  var values=new int[6];
  for(int i=0;i<6;i++)if(!Int32.TryParse(parts[i],NumberStyles.Integer,CultureInfo.InvariantCulture,out values[i]))return false;
  if(values[0]!=x||values[1]!=y||values[2]!=width||values[3]!=height)return false;
  left=values[4];right=values[5];
  return left>x&&right<x+width;
 }

 // Keeps a known gap clear of the task list and the notification area as they grow, without waiting for the next probe.
 public static void Clamp(ref int left,ref int right,int barLeft,int barRight,int tasksRight,int trayLeft){
  if(tasksRight>barLeft&&tasksRight<=barRight)left=Math.Max(left,tasksRight);
  if(trayLeft>barLeft&&trayLeft<barRight)right=Math.Min(right,trayLeft);
 }

 public static bool KeepLastGap(bool known,int failures){return known&&failures<MaxFailures;}
}

// The last few placement changes, for Diagnostics. Holds times and fixed phrases only, never window titles.
class PlacementLog {
 const int Limit=8;
 readonly List<string> rows=new List<string>();
 string last;
 public void Add(DateTime at,string what){
  string row=at.ToString("HH:mm:ss",CultureInfo.InvariantCulture)+" "+what;
  if(what==last)rows[rows.Count-1]=row;else rows.Add(row);
  last=what;
  if(rows.Count>Limit)rows.RemoveAt(0);
 }
 public override string ToString(){return String.Join("\r\n",rows);}
}
