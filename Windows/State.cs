using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

static class PulseState {
 const string Defaults="1,0,0,True,10,5,1,False,False,True";
 const string Paused="1,0,0,False,10,5,1,True,True,True";
 static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
 static readonly Encoding Utf8=new UTF8Encoding(false,true);

 static bool Between(string text,int min,int max){
  int value;
  return int.TryParse(text,NumberStyles.None,Invariant,out value) && value>=min && value<=max;
 }

 // Accept the original four fields or a complete v0.2 selection. Never apply a partial row.
 static string[] Parse(string text){
  if(String.IsNullOrWhiteSpace(text)||text.Length>512)return null;
  string[] a=text.Trim().Split(',');
  if(a.Length==4)a=(text.Trim()+",10,5,1,False,False,True").Split(',');
  if(a.Length!=10 || !Between(a[0],1,100))return null;
  int last=int.Parse(a[0],Invariant)-1;
  if(!Between(a[1],0,last)||!Between(a[2],0,last)||!Between(a[4],1,99)||!Between(a[5],1,15))return null;
  double opacity;
  if(!double.TryParse(a[6],NumberStyles.AllowDecimalPoint,Invariant,out opacity)
     ||Double.IsNaN(opacity)||opacity<.55||opacity>1)return null;
  bool flag;
  foreach(int index in new[]{3,7,8,9})if(!bool.TryParse(a[index],out flag))return null;
  return a;
 }

 static string Read(string path,int limit){
  try{
   using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
    if(stream.Length>limit)throw new InvalidDataException();
    using(var input=new StreamReader(stream,Utf8))return input.ReadToEnd();
   }
  }catch(FileNotFoundException){return null;}
  catch(DirectoryNotFoundException){return null;}
 }

 public static string[] Load(string path,out string warning){
  warning=null;
  bool missing=false;
  try{
   var text=Read(path,2048);
   missing=text==null;
   var row=Parse(text);
   if(row!=null)return row;
  }catch(Exception){ }
  try{
   var text=Read(path+".bak",2048);
   if(missing && text==null)return Defaults.Split(',');
   var row=Parse(text);
   if(row!=null){
    warning="Recovered previous settings. Verify the selected profiles before continuing.";
    return row;
   }
  }catch(Exception){ }
  warning="Could not load settings. Monitoring paused to protect account selection.";
  return Paused.Split(',');
 }

 // Same-directory write, flush, then replace. The old file survives sharing violations.
 static void Commit(string path,string content,string backup){
  string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
    byte[] bytes=Utf8.GetBytes(content);
    output.Write(bytes,0,bytes.Length);
    output.Flush(true);
   }
   if(File.Exists(path))File.Replace(temp,path,backup);
   else File.Move(temp,path);
  }finally{if(File.Exists(temp))File.Delete(temp);}
 }

 static FileStream Guard(string path){
  Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
  return new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
 }

 public static bool Save(string path,string csv,out string warning){
  warning=null;
  var row=Parse(csv);
  if(row==null){warning="Invalid settings. Previous selection kept.";return false;}
  try{
   using(Guard(path)){
    bool valid=false;
    try{valid=Parse(Read(path,2048))!=null;}
    catch(InvalidDataException){ }
    catch(DecoderFallbackException){ }
    // Do not rotate corrupt input over a usable recovery copy.
    Commit(path,String.Join(",",row),valid?path+".bak":null);
   }
   return true;
  }catch(Exception){
   warning="Could not save settings. Check file permissions and retry.";
   return false;
  }
 }

 static string Bucket(int provider,string account,long reset){
  string key=provider.ToString(Invariant)+"|"+account+"|"+reset.ToString(Invariant);
  using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(Utf8.GetBytes(key)));
 }
 public static bool ClaimRule(int provider,string account,long reset,long now,string rule,bool weekly,int cooldown,bool quiet,out string warning){
  warning=null;
  if(String.IsNullOrWhiteSpace(account))return false;
  string file=Path.Combine(Usage.Root,"alert-rules.json");
  try{
   using(Guard(file)){
    var json=new JavaScriptSerializer();
    var raw=Read(file,262144);
    var saved=raw==null?new Dictionary<string,long>():json.Deserialize<Dictionary<string,long>>(raw);
    if(saved==null)throw new InvalidDataException();
    var active=new Dictionary<string,long>();
    foreach(var pair in saved)if(pair.Value>now)active.Add(pair.Key,pair.Value);
    string key=Bucket(provider,account,reset)+"/"+rule+(weekly?"/w":"/s");
    string quietKey=Bucket(provider,account,0);
    if(active.ContainsKey(key))return false;
    bool deliver=!quiet&&!active.ContainsKey(quietKey);
    active[key]=Math.Max(reset,now+600);
    if(deliver&&cooldown>0)active[quietKey]=now+cooldown*60;
    Commit(file,json.Serialize(active),null);
    return deliver;
   }
  }catch(Exception){warning="Could not verify alert history. Notification skipped.";return false;}
 }

 class Window {
  public long Until {get;set;}
  public int Sent {get;set;}
 }

 // Claim each event before notifying. If persistence fails, skip rather than risk a duplicate.
 public static string Alert(int provider,string accountKey,Usage prev,Usage next,long now,int threshold,out string warning){
  warning=null;
  if(next==null||prev==null||next.seen<prev.seen)return null;
  var message=Usage.Alert(prev,next,now,threshold);
  if(message==null)return null;
  if(String.IsNullOrWhiteSpace(accountKey)){
   warning="Alert skipped until the account is verified.";
   return null;
  }
  int bit=prev.reset!=next.reset?4:next.left==0?2:1;
  try{
   string file=Path.Combine(Usage.Root,"alerts.json");
   using(Guard(file)){
    var json=new JavaScriptSerializer();
    var raw=Read(file,262144);
    var saved=raw==null?new Dictionary<string,Window>():json.Deserialize<Dictionary<string,Window>>(raw);
    if(saved==null)throw new InvalidDataException();
    var active=new Dictionary<string,Window>();
    foreach(var pair in saved){
     if(pair.Value==null||pair.Value.Until<=0||pair.Value.Sent<1||pair.Value.Sent>7)throw new InvalidDataException();
     if(pair.Value.Until>now)active.Add(pair.Key,pair.Value);
    }
    string key=Bucket(provider,accountKey,next.reset);
    Window window;
    if(!active.TryGetValue(key,out window))active[key]=window=new Window{Until=next.reset};
    if((window.Sent&bit)!=0)return null;
    // A jump straight to zero consumes both the warning and exhaustion events.
    window.Sent|=bit==2?3:bit;
    Commit(file,json.Serialize(active),null);
    return message;
   }
  }catch(Exception){
   warning="Could not verify alert history. Notification skipped.";
   return null;
  }
 }
}
