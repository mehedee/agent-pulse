using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Web.Script.Serialization;

static class MonitorConfig {
 public static string Settings(int id){
  string dir=id==0?Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"):Path.Combine(Usage.Profile(id),"claude");
  if(String.IsNullOrEmpty(dir))dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".claude");
  return Path.Combine(dir,"settings.json");
 }
 // The same command works in Git Bash and on PowerShell-only installations.
 public static string Command(string helper,int id){
  Usage.Profile(id);
  string path=Path.GetFullPath(helper).Replace('\\','/');
  if(path.IndexOfAny(new[]{'$','\u0060','"','\r','\n','\''})>=0)throw new InvalidOperationException();
  if(System.Text.RegularExpressions.Regex.IsMatch(path,@"^[a-zA-Z]:/[\w./-]+$"))return path+" "+id;
  return "powershell.exe -NoProfile -NonInteractive -Command \"& '"+path+"' "+id+"\"";
 }
 public static string State(string file,string command){
  try{
   if(!File.Exists(file))return "Available";
   var root=Usage.Json(File.ReadAllText(file)) as Dictionary<string,object>;
   if(root==null)return "Invalid settings";
   if(!root.ContainsKey("statusLine"))return "Available";
   return Object.Equals(Usage.Get(root,"statusLine","command"),command)&&Object.Equals(Usage.Get(root,"statusLine","type"),"command")?"Enabled":"Custom status line";
  }catch{return "Invalid settings";}
 }
 // Splice one owned property into the original UTF-8 text. Reject competing edits.
 public static void Set(string file,string command,bool enable){
  string state=State(file,command);
  if(state==(enable?"Enabled":"Available"))return;
  if(state!=(enable?"Available":"Enabled"))throw new InvalidOperationException("Existing status line or invalid settings. Use the session launcher.");
  Directory.CreateDirectory(Path.GetDirectoryName(file));
  bool exists=File.Exists(file);
  if(exists && (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException();
  byte[] original=exists?File.ReadAllBytes(file):Encoding.UTF8.GetBytes("{}");
  var utf=new UTF8Encoding(false,true);
  string raw=utf.GetString(original),text=raw.TrimStart('\ufeff');
  var map=Usage.Json(text) as Dictionary<string,object>;
  if(map==null || map.ContainsKey("statusLine")==enable)throw new IOException();
  int pos=raw.IndexOf('{')+1;
  string property="\"statusLine\":"+new JavaScriptSerializer().Serialize(new {type="command",command=command});
  string result;
  if(enable)result=raw.Insert(pos,property+(map.Count>0?",":""));
  else {
   string owned=property+(map.Count>1?",":"");
   if(!raw.Substring(pos).StartsWith(owned,StringComparison.Ordinal))throw new InvalidOperationException("Settings changed. Remove only AgentPulse's statusLine entry manually.");
   result=raw.Remove(pos,owned.Length);
  }
  var verify=Usage.Json(result.TrimStart('\ufeff')) as Dictionary<string,object>;
  if(verify==null||verify.Count!=map.Count+(enable?1:-1))throw new IOException();
  string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   File.WriteAllText(tmp,result,utf);
   if(exists){
    if(!original.SequenceEqual(File.ReadAllBytes(file)))throw new IOException();
    File.Replace(tmp,file,null);
   }else File.Move(tmp,file);
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 public static string ClaudeIdentity(int id,Func<bool> valid=null){
  var result=Usage.Verify(id,delegate{return Usage.ClaudeAccount(id);},true,valid);
  if(result==null)return "Account changed · retry";
  if(!Object.Equals(Usage.Get(result,"loggedIn"),true))return "Signed out";
  return "Signed in · "+Usage.Get(result,"subscriptionType")+" · "+Usage.Get(result,"email");
 }
}

