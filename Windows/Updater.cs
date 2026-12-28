using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

// Updates come from this repo's own releases. manifest.json is signed (ECDSA P-256, SHA-256,
// raw r||s) with a key kept off GitHub; the download must then match the manifest's size and SHA-256.
static class Updater {
 public const string Version="0.7.2";
 public const string Repo="https://github.com/mehedee/agent-pulse/";
 const string Feed=Repo+"releases/latest/download/";
 static readonly byte[] PublicKey=Convert.FromBase64String("zKEOeKC0RzKxXAjSeq3uxd641vxJrViRP6kgjroD1rFkglVQdoCGbLjD8bw7JwpLoYWg5+lOKSiYPGCtc/0+iQ==");
 public class Asset {public string url,sha256;public long size;}
 public class Manifest {public string version,notes,published;public Asset win,mac;}
 static WebClient Client(){
  ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
  var c=new WebClient();c.Headers[HttpRequestHeader.UserAgent]="AgentPulse/"+Version;return c;
 }
 public static bool Verify(byte[] data,byte[] signature,byte[] publicKey){
  // BCRYPT_ECCKEY_BLOB: "ECS1" magic, key length 32, then X and Y.
  var blob=new byte[8+64];
  BitConverter.GetBytes(0x31534345).CopyTo(blob,0);BitConverter.GetBytes(32).CopyTo(blob,4);publicKey.CopyTo(blob,8);
  using(var key=CngKey.Import(blob,CngKeyBlobFormat.EccPublicBlob))
  using(var ecdsa=new ECDsaCng(key)){ecdsa.HashAlgorithm=CngAlgorithm.Sha256;return signature.Length==64&&ecdsa.VerifyData(data,signature);}
 }
 public static bool Newer(string candidate,string current){
  System.Version a,b;
  return System.Version.TryParse(candidate,out a)&&System.Version.TryParse(current,out b)&&a>b;
 }
 // Returns the manifest when a newer, correctly signed release exists; null when up to date.
 // win is null when that release is out for Mac only.
 public static Manifest Accept(byte[] data,byte[] sig,byte[] key,string current){
  if(data.Length>65536||!Verify(data,sig,key))throw new InvalidDataException("Update signature is not valid.");
  var m=new JavaScriptSerializer().Deserialize<Manifest>(new UTF8Encoding(false,true).GetString(data));
  if(m==null||String.IsNullOrEmpty(m.version))throw new InvalidDataException("Update manifest is incomplete.");
  return Newer(m.version,current)?m:null;
 }
 public static Manifest Check(){
  using(var c=Client()){
   byte[] data=c.DownloadData(Feed+"manifest.json");
   byte[] sig=Convert.FromBase64String(Encoding.ASCII.GetString(c.DownloadData(Feed+"manifest.json.sig")).Trim());
   return Accept(data,sig,PublicKey,Version);
  }
 }
 public static bool Allowed(string url){
  return url!=null&&url.StartsWith(Repo+"releases/download/",StringComparison.Ordinal)&&url.EndsWith(".msi",StringComparison.OrdinalIgnoreCase);
 }
 public static string Download(Asset a){
  if(!Allowed(a.url))throw new InvalidDataException("Unexpected download location.");
  string dir=Path.Combine(Path.GetTempPath(),"AgentPulse-update");Directory.CreateDirectory(dir);
  string file=Path.Combine(dir,"AgentPulse-"+Guid.NewGuid().ToString("N")+".msi");
  using(var c=Client())c.DownloadFile(a.url,file);
  using(var s=File.OpenRead(file))using(var sha=SHA256.Create()){
   string hash=BitConverter.ToString(sha.ComputeHash(s)).Replace("-","");
   if(s.Length!=a.size||!String.Equals(hash,a.sha256,StringComparison.OrdinalIgnoreCase)){s.Dispose();File.Delete(file);throw new InvalidDataException("Download does not match the signed manifest.");}
  }
  return file;
 }
 // msiexec replaces the per-user install (major upgrade), then the new build is started.
 public static void Install(string msi){
  string exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","AgentPulse","AgentPulse.exe");
  string cmd="/c timeout /t 2 /nobreak >nul & msiexec /i \""+msi+"\" /qb /norestart & start \"\" \""+exe+"\"";
  Process.Start(new ProcessStartInfo("cmd.exe",cmd){UseShellExecute=false,CreateNoWindow=true});
 }
}
