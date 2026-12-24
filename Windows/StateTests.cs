using System;
using System.IO;

static class StateTests {
 static Usage Sample(double left,long reset,long seen){
  return new Usage{left=left,reset=reset,seen=seen};
 }
 public static void Run(){
  string original=Usage.Root;
  try{
   Usage.Root=Path.Combine(original,"state-tests");
   Directory.CreateDirectory(Usage.Root);
   string file=Path.Combine(Usage.Root,"selection.txt"),warning;
   const string first="2,1,0,True,25,5,0.85,False,False,True";
   const string second="2,0,1,False,5,15,0.7,True,True,False";
   Checks.Check("First launch uses defaults",PulseState.Load(file,out warning).Length==10&&warning==null);
   File.WriteAllText(file,"2,1,0,True");
   Checks.Check("Legacy selection migration",PulseState.Load(file,out warning)[1]=="1"&&warning==null);
   Checks.Check("Atomic save",PulseState.Save(file,first,out warning)&&PulseState.Save(file,second,out warning));
   Checks.Check("Exact options round trip",String.Join(",",PulseState.Load(file,out warning))==second&&warning==null);
   Checks.Check("Reject invalid opacity",!PulseState.Save(file,first.Replace("0.85","NaN"),out warning)&&warning!=null);
   Checks.Check("Reject profile out of range",!PulseState.Save(file,"1,0,2,True",out warning));
   using(File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None)){
    Checks.Check("Locked selection write fails safely",!PulseState.Save(file,first,out warning)&&warning!=null);
   }
   Checks.Check("Locked write preserved preferences",File.ReadAllText(file)==second);
   File.WriteAllText(file,"2,1,0,True,25");
   Checks.Check("Truncation recovers complete backup",String.Join(",",PulseState.Load(file,out warning))==first&&warning!=null);
   Checks.Check("Repair preserves valid backup",PulseState.Save(file,second,out warning)&&File.ReadAllText(file+".bak")==first);
   File.WriteAllText(file+".bak","broken");
   File.WriteAllText(file,"1,0,0,True,25,5,0.85,True,False,BAD");
   var fallback=PulseState.Load(file,out warning);
   Checks.Check("Corrupt selection pauses both accounts",warning!=null&&fallback[7]=="True"&&fallback[8]=="True"&&fallback[3]=="False");
   long t=Usage.Now,reset=t+600;
   var high=Sample(11,reset,t);var low=Sample(9,reset,t);
   const string account="mock-account-private";
   string ledger=Path.Combine(Usage.Root,"alerts.json");
   Checks.Check("First threshold crossing",PulseState.Alert(0,account,high,low,t,10,out warning)!=null);
   Checks.Check("Ledger excludes account value",!File.ReadAllText(ledger).Contains(account));
   Checks.Check("Oscillation deduped from disk",PulseState.Alert(0,account,high,low,t,10,out warning)==null&&warning==null);
   Checks.Check("Exhaustion distinct from low alert",PulseState.Alert(0,account,low,Sample(0,reset,t),t,10,out warning)!=null);
   Checks.Check("Different account independent",PulseState.Alert(0,"other",high,low,t,10,out warning)!=null);
   Checks.Check("Different provider independent",PulseState.Alert(1,account,high,low,t,10,out warning)!=null);
   Checks.Check("Unverified account cannot alert",PulseState.Alert(1,null,high,low,t,10,out warning)==null&&warning!=null);
   Checks.Check("Reject delayed older sample",PulseState.Alert(1,"late",high,Sample(2,reset,t-1),t,10,out warning)==null);
   var restored=Sample(90,reset+600,reset+1);
   Checks.Check("Confirmed reset once",PulseState.Alert(0,account,low,restored,reset+1,10,out warning)!=null&&PulseState.Alert(0,account,low,restored,reset+1,10,out warning)==null);
   var nextLow=Sample(4,reset+600,reset+2);
   using(File.Open(ledger,FileMode.Open,FileAccess.Read,FileShare.None)){
    Checks.Check("Ledger unavailable defers delivery",PulseState.Alert(0,account,restored,nextLow,reset+2,10,out warning)==null&&warning!=null);
   }
   Checks.Check("New window permits warning",PulseState.Alert(0,account,restored,nextLow,reset+2,10,out warning)!=null);
   File.WriteAllText(ledger,"{");
   Checks.Check("Broken alert history guarded",PulseState.Alert(0,account,restored,nextLow,reset+2,10,out warning)==null&&warning!=null);
  }finally{Usage.Root=original;}
 }
}
