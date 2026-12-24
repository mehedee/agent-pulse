using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;

// Optional one-day local assessment. Only numeric resource metrics and health flags.
static class Assessment {
 static long start,next;
 const string Key="AGENTPULSE_SAMPLE_START";
 public static void Start(){
  start=Usage.Now;
  Environment.SetEnvironmentVariable(Key,start.ToString());
 }
 static void Record(string row){
  try{
   long epoch;
   if(!long.TryParse(Environment.GetEnvironmentVariable(Key),out epoch)||Usage.Now<epoch||Usage.Now>epoch+86520)return;
   using(var m=new Mutex(false,@"Local\AgentPulse.Sample")){
    try{if(!m.WaitOne(200))return;}catch(AbandonedMutexException){}
    try{File.AppendAllText(Path.Combine(Usage.Root,"sample-"+epoch+".csv"),Usage.Now+","+row+Environment.NewLine);}
    finally{m.ReleaseMutex();}
   }
  }catch{ /* Measurement failures must never block a reading. */ }
 }
 [StructLayout(LayoutKind.Sequential)]
 struct MemoryCounters {
  public uint Size,Faults;
  public UIntPtr Peak,Working,PeakPaged,Paged,PeakNonPaged,NonPaged,Pagefile,PeakPagefile;
 }
 [DllImport("psapi.dll")]
 static extern bool GetProcessMemoryInfo(IntPtr handle,ref MemoryCounters counters,uint size);
 public static void Child(Process p,string name){
  if(Environment.GetEnvironmentVariable(Key)==null)return;
  try{
   long peak=-1,cpu=-1;
   try{
    var mem=new MemoryCounters{Size=(uint)Marshal.SizeOf(typeof(MemoryCounters))};
    if(GetProcessMemoryInfo(p.Handle,ref mem,mem.Size)&&mem.Peak.ToUInt64()>0)peak=(long)mem.Peak.ToUInt64();
   }catch{}
   try{cpu=(long)p.TotalProcessorTime.TotalMilliseconds;}catch{}
   Record(name+","+cpu+","+peak);
  }catch{}
 }
 public static void Tick(Usage[] data,bool visible){
  if(start==0||Usage.Now<next)return;
  long now=Usage.Now;
  if(now>start+86400){start=0;return;}
  next=now+60;
  bool codex=data[0].Fresh(now),claude=data[1].Fresh(now);
  ThreadPool.QueueUserWorkItem(delegate{
   try{using(var p=Process.GetCurrentProcess()){
   Record("app,"+(long)p.TotalProcessorTime.TotalMilliseconds+","+p.WorkingSet64+","+p.PrivateMemorySize64+","+p.HandleCount+","+(visible?1:0)+","+(codex?1:0)+","+(claude?1:0));
   }}catch{}
  });
 }
}
