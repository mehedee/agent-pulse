using System;
using System.IO;
class Bridge {
 static int Main(string[] args){
  try{
   if(args.Length==2 && (args[0]=="read"||args[0]=="identity")){
    Console.WriteLine(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(Usage.ReadCodex(int.Parse(args[1]),args[0]=="identity")));
    return 0;
   }
   if((args.Length==3||args.Length==4)&&args[0]=="warmup"&&(args[1]=="claude"||args[1]=="codex")){
    string token=args.Length==4?args[3]:null;
    Console.WriteLine(Warmup.Run(args[1]=="claude",int.Parse(args[2]),token=="now",token));
    return 0;
   }
   if(args.Length==1){
    if(Options.Load().Connected(1)) Usage.Capture(int.Parse(args[0]),Console.In.ReadToEnd());
    return 0;
   }
   if(args.Length==2 && args[0]=="check"){
    var x=Usage.ReadCodex(int.Parse(args[1]));
    Console.WriteLine(x.status+" fresh="+x.Fresh(Usage.Now)+" weekly="+x.week.HasValue);return x.Fresh(Usage.Now)?0:1;
   }
  }catch(Exception){return 1;}
  return 2;
 }
}


