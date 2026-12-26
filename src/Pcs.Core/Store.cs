using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CoursePilot {
 public static class Store {
  public static string Root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
  public static string Data { get { return Path.Combine(Root,"data"); } }
  public static string Assets { get { return Path.Combine(Root,"assets"); } }
  public static void Init() { Directory.CreateDirectory(Data); Directory.CreateDirectory(Assets); Directory.CreateDirectory(Path.Combine(Root,"运行记录")); }
  public static string Enc(string s) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s??"")); }
  public static string Dec(string s) { try { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); } catch { return ""; } }
  public static Dictionary<string,string> Read(string path) { var d=new Dictionary<string,string>(); if(!File.Exists(path))return d; foreach(var line in File.ReadAllLines(path,Encoding.UTF8)){int p=line.IndexOf('=');if(p>0)d[line.Substring(0,p)]=line.Substring(p+1);}return d; }
  public static string Get(Dictionary<string,string> d,string k,string fallback) { string v; return d.TryGetValue(k,out v)?v:fallback; }
  public static int Num(Dictionary<string,string> d,string k,int def) { int n; return int.TryParse(Get(d,k,""),out n)?n:def; }
  public static double Real(Dictionary<string,string> d,string k,double def) { double n; return double.TryParse(Get(d,k,""),NumberStyles.Float,CultureInfo.InvariantCulture,out n)?n:def; }
  public static bool Bool(Dictionary<string,string> d,string k,bool def) { bool b; return bool.TryParse(Get(d,k,""),out b)?b:def; }
  public static void Atomic(string path,string text) {
   Directory.CreateDirectory(Path.GetDirectoryName(path)); string tmp=path+".tmp"; File.WriteAllText(tmp,text,Encoding.UTF8);
   if(!File.Exists(path)){ File.Move(tmp,path); return; }
   try { File.Replace(tmp,path,null); }
   catch(Exception) {
    // 某些目录（只读介质 / 受限 ACL / 同步盘）不允许 Replace：退化为“覆盖拷贝”，保证流程不中断
    File.Copy(tmp,path,true); try{File.Delete(tmp);}catch(Exception){}
   }
  }
  static void Put(StringBuilder b,string k,object v) { b.Append(k).Append('=').Append(Convert.ToString(v,CultureInfo.InvariantCulture)).AppendLine(); }
  public static string ProfileText(TaskProfile p,Func<string,string> asset) {
   var b=new StringBuilder(); b.AppendLine("; CoursePilot task package v1; text values are UTF-8 base64"); Put(b,"format",1);Put(b,"name",Enc(p.Name));Put(b,"platform",Enc(p.Platform));Put(b,"notes",Enc(p.Notes));Put(b,"calibrated",p.Calibrated);Put(b,"loop",p.Loop);Put(b,"rounds",p.MaxRounds);Put(b,"idle",p.MaxIdleRounds);Put(b,"poll",p.PollIntervalMs);Put(b,"count",p.Steps.Count);
   for(int i=0;i<p.Steps.Count;i++){TaskStep s=p.Steps[i];string k="s"+i+".";Put(b,k+"name",Enc(s.Name));Put(b,k+"enabled",s.Enabled);Put(b,k+"action",s.Action);Put(b,k+"recognition",s.RecognitionMethod);Put(b,k+"search",Enc(s.SearchText));Put(b,k+"template",Enc(asset(s.TemplatePath)));Put(b,k+"guard",Enc(asset(s.GuardPath)));Put(b,k+"verify",Enc(asset(s.VerifyPath)));Put(b,k+"threshold",s.Threshold);Put(b,k+"region",Rect(s.Region));Put(b,k+"size",s.ReferenceWidth+","+s.ReferenceHeight);Put(b,k+"point",s.ClickPoint.X+","+s.ClickPoint.Y);Put(b,k+"fixed",s.UseFixedPoint);Put(b,k+"fallback",s.FallbackToPoint);Put(b,k+"timeout",s.TimeoutSeconds);Put(b,k+"delay",s.DelayMs);Put(b,k+"cooldown",s.CooldownSeconds);Put(b,k+"scroll",s.ScrollDelta);Put(b,k+"text",Enc(s.Text));Put(b,k+"stopfail",s.StopOnFailure);}
   return b.ToString();
  }
  static string Rect(Rectangle r) { return r.X+","+r.Y+","+r.Width+","+r.Height; }
  static int[] Numbers(string str,int count) { var a=str.Split(','); if(a.Length!=count)throw new InvalidDataException("任务中的坐标格式不完整，请重新导出任务包。");return a.Select(x=>int.Parse(x,CultureInfo.InvariantCulture)).ToArray(); }
  public static TaskProfile LoadProfile(string path,Func<string,string> asset) {
   var d=Read(path);if(Num(d,"format",0)!=1)throw new InvalidDataException("任务包版本无法识别，请使用本软件导出的 .coursepack 文件。");
   var p=new TaskProfile {Name=Dec(Get(d,"name","")),Platform=Dec(Get(d,"platform","")),Notes=Dec(Get(d,"notes","")),Calibrated=Bool(d,"calibrated",false),Loop=Bool(d,"loop",true),MaxRounds=Math.Max(1,Math.Min(10000,Num(d,"rounds",1000))),MaxIdleRounds=Math.Max(1,Math.Min(300,Num(d,"idle",30))),PollIntervalMs=Math.Max(500,Math.Min(60000,Num(d,"poll",2500)))};
   int count=Num(d,"count",0);if(count<0||count>200)throw new InvalidDataException("任务步骤过多；每个任务最多 200 步。");
   for(int i=0;i<count;i++){string k="s"+i+".";var s=new TaskStep();s.Name=Dec(Get(d,k+"name",""));s.Enabled=Bool(d,k+"enabled",true);s.Action=Get(d,k+"action","click");s.RecognitionMethod=Get(d,k+"recognition","gray");s.SearchText=Dec(Get(d,k+"search",""));if(!new[]{"click","wait","scroll","key","ai","stop"}.Contains(s.Action))throw new InvalidDataException("任务包含未知动作。");s.TemplatePath=asset(Dec(Get(d,k+"template","")));s.GuardPath=asset(Dec(Get(d,k+"guard","")));s.VerifyPath=asset(Dec(Get(d,k+"verify","")));s.Threshold=Math.Max(0.5,Math.Min(0.99,Real(d,k+"threshold",0.88)));int[] r=Numbers(Get(d,k+"region","0,0,0,0"),4);s.Region=new Rectangle(r[0],r[1],r[2],r[3]);int[] z=Numbers(Get(d,k+"size","1280,720"),2);s.ReferenceWidth=Math.Max(1,Math.Min(20000,z[0]));s.ReferenceHeight=Math.Max(1,Math.Min(20000,z[1]));int[] a=Numbers(Get(d,k+"point","-1,-1"),2);s.ClickPoint=new Point(a[0],a[1]);s.UseFixedPoint=Bool(d,k+"fixed",false);s.FallbackToPoint=Bool(d,k+"fallback",false);s.TimeoutSeconds=Math.Max(1,Math.Min(120,Num(d,k+"timeout",3)));s.DelayMs=Math.Max(100,Math.Min(60000,Num(d,k+"delay",1500)));s.CooldownSeconds=Math.Max(1,Math.Min(3600,Num(d,k+"cooldown",15)));s.ScrollDelta=Math.Max(-2400,Math.Min(2400,Num(d,k+"scroll",-450)));s.Text=Dec(Get(d,k+"text",""));s.StopOnFailure=Bool(d,k+"stopfail",false);p.Steps.Add(s);}
   return p;
  }
  public static void SaveProfiles(List<TaskProfile> profiles) { for(int i=0;i<profiles.Count;i++)Atomic(Path.Combine(Data,"task-"+i+".ini"),ProfileText(profiles[i],x=>x)); Atomic(Path.Combine(Data,"tasks.ini"),"count="+profiles.Count); }
  public static List<TaskProfile> LoadProfiles() { var p=new List<TaskProfile>();int c=Num(Read(Path.Combine(Data,"tasks.ini")),"count",0);for(int i=0;i<Math.Min(c,100);i++)p.Add(LoadProfile(Path.Combine(Data,"task-"+i+".ini"),x=>x));return p; }
  public static void Export(TaskProfile profile,string path) {
   var assets=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);Func<string,string> map=x=>{if(string.IsNullOrEmpty(x))return "";if(!File.Exists(x))throw new FileNotFoundException("模板图片不存在，请在工坊重新框选。",x);string value;if(!assets.TryGetValue(x,out value)){value="assets/"+assets.Count+".png";assets[x]=value;}return value;};string ini=ProfileText(profile,map);
   string tmp=path+".tmp-"+Guid.NewGuid().ToString("N"); try{ using(var f=new FileStream(tmp,FileMode.CreateNew))using(var zip=new ZipArchive(f,ZipArchiveMode.Create)){var e=zip.CreateEntry("task.ini");using(var w=new StreamWriter(e.Open(),Encoding.UTF8))w.Write(ini);foreach(var a in assets){var item=zip.CreateEntry(a.Value);using(var src=File.OpenRead(a.Key))using(var dst=item.Open())src.CopyTo(dst);}} if(File.Exists(path)){string bak=path+".bak";try{if(File.Exists(bak))File.Delete(bak);File.Replace(tmp,path,bak);}catch(Exception){File.Copy(tmp,path,true);File.Delete(tmp);}} else File.Move(tmp,path); }catch(Exception){try{if(File.Exists(tmp))File.Delete(tmp);}catch(Exception){}throw;}
  }
  public static TaskProfile Import(string path) {
   if(new FileInfo(path).Length>30*1024*1024)throw new InvalidDataException("任务包大于 30 MB，请缩小模板图片后重新导出。");
   string dest=Path.Combine(Assets,"import-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dest);long total=0;
   using(var zip=ZipFile.OpenRead(path)){if(zip.Entries.Count>605)throw new InvalidDataException("任务包文件数量超出限制。");foreach(var e in zip.Entries){string n=e.FullName.Replace('\\','/');if(n!="task.ini"&& !(n.StartsWith("assets/")&&n.EndsWith(".png",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("任务包包含不支持的文件，仅接受任务与 PNG 模板。");string full=Path.GetFullPath(Path.Combine(dest,n));if(!full.StartsWith(dest+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("任务包包含越界路径，已拒绝导入。");total+=e.Length;if(total>50*1024*1024||e.Length>15*1024*1024)throw new InvalidDataException("任务包解压后过大。");Directory.CreateDirectory(Path.GetDirectoryName(full));using(var src=e.Open())using(var dst=new FileStream(full,FileMode.CreateNew)){byte[] buf=new byte[8192];long written=0;int read;while((read=src.Read(buf,0,buf.Length))>0){written+=read;if(written>e.Length||written>15*1024*1024)throw new InvalidDataException("压缩数据大小异常。");dst.Write(buf,0,read);}}}}
   var p=LoadProfile(Path.Combine(dest,"task.ini"),x=>{if(string.IsNullOrEmpty(x))return "";string full=Path.GetFullPath(Path.Combine(dest,x));if(!full.StartsWith(dest+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!File.Exists(full))throw new InvalidDataException("模板路径不正确。");using(var bmp=new Bitmap(full)){if(bmp.Width>8000||bmp.Height>8000)throw new InvalidDataException("模板尺寸过大。");}return full;});p.Calibrated=false;return p;
  }
  public static string Protect(string s) { if(string.IsNullOrEmpty(s))return "";return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s),null,DataProtectionScope.CurrentUser)); }
  public static string Unprotect(string s) {try{return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s),null,DataProtectionScope.CurrentUser));}catch{return "";} }
 }
 public sealed class AppConfig {
  public AiSettings AI=new AiSettings();public InputMethod Input=InputMethod.BrowserCdp;public CaptureMethod Capture=CaptureMethod.BrowserCdp;public int BrowserWidth=1280;public int BrowserHeight=720;public string Platform="超星学习通";public string CustomUrl="";public bool KeepAwake=true;public bool KeepVisible=false;public bool WizardDone=false;public bool ShareIssue=true;public string Repository="";public string WindowTitle="";
  public void Save(){var b=new StringBuilder();Action<string,object> put=(k,v)=>b.Append(k).Append('=').Append(Convert.ToString(v,CultureInfo.InvariantCulture)).AppendLine();put("browser.width",BrowserWidth);put("browser.height",BrowserHeight);put("browser.platform",Store.Enc(Platform));put("browser.customUrl",Store.Enc(CustomUrl));put("input",Input);put("capture",Capture);put("awake",KeepAwake);put("visible",KeepVisible);put("wizard",WizardDone);put("share",ShareIssue);put("repo",Store.Enc(Repository));put("window",Store.Enc(WindowTitle));put("ai.mode",AI.Mode);put("ai.provider",Store.Enc(AI.Provider));put("ai.endpoint",Store.Enc(AI.Endpoint));put("ai.key",Store.Protect(AI.ApiKey));put("ai.model",Store.Enc(AI.Model));put("ai.timeout",AI.TimeoutSeconds);put("ai.confidence",AI.MinimumConfidence);put("ai.review",AI.ReviewBeforeFill);put("ai.url",Store.Enc(AI.WebUrl));put("ai.input",AI.WebInput.X+","+AI.WebInput.Y);put("ai.send",AI.WebSend.X+","+AI.WebSend.Y);put("ai.copy",AI.WebCopy.X+","+AI.WebCopy.Y);put("ai.width",AI.WebWidth);put("ai.height",AI.WebHeight);put("ai.wait",AI.WebWaitSeconds);Store.Atomic(Path.Combine(Store.Data,"settings.ini"),b.ToString());}
  static Point PointValue(Dictionary<string,string>d,string key){var a=Store.Get(d,key,"-1,-1").Split(',');int x,y;return a.Length==2&&int.TryParse(a[0],out x)&&int.TryParse(a[1],out y)?new Point(x,y):new Point(-1,-1);}
  public static AppConfig Load(){var c=new AppConfig();var d=Store.Read(Path.Combine(Store.Data,"settings.ini"));Enum.TryParse(Store.Get(d,"input","BrowserCdp"),out c.Input);Enum.TryParse(Store.Get(d,"capture","BrowserCdp"),out c.Capture);c.BrowserWidth=Math.Max(800,Math.Min(2560,Store.Num(d,"browser.width",1280)));c.BrowserHeight=Math.Max(600,Math.Min(1440,Store.Num(d,"browser.height",720)));c.Platform=Store.Dec(Store.Get(d,"browser.platform",Store.Enc("超星学习通")));c.CustomUrl=Store.Dec(Store.Get(d,"browser.customUrl",""));c.KeepAwake=Store.Bool(d,"awake",true);c.KeepVisible=Store.Bool(d,"visible",false);c.WizardDone=Store.Bool(d,"wizard",false);c.ShareIssue=Store.Bool(d,"share",true);c.Repository=Store.Dec(Store.Get(d,"repo",""));c.WindowTitle=Store.Dec(Store.Get(d,"window",""));var a=c.AI;a.Mode=Store.Get(d,"ai.mode","API");a.Provider=Store.Dec(Store.Get(d,"ai.provider",""));a.Endpoint=Store.Dec(Store.Get(d,"ai.endpoint",""));a.ApiKey=Store.Unprotect(Store.Get(d,"ai.key",""));a.Model=Store.Dec(Store.Get(d,"ai.model",""));a.TimeoutSeconds=Math.Max(10,Math.Min(300,Store.Num(d,"ai.timeout",90)));a.MinimumConfidence=Store.Real(d,"ai.confidence",0.8);a.ReviewBeforeFill=Store.Bool(d,"ai.review",true);a.WebUrl=Store.Dec(Store.Get(d,"ai.url",""));a.WebInput=PointValue(d,"ai.input");a.WebSend=PointValue(d,"ai.send");a.WebCopy=PointValue(d,"ai.copy");a.WebWidth=Store.Num(d,"ai.width",1280);a.WebHeight=Store.Num(d,"ai.height",720);a.WebWaitSeconds=Store.Num(d,"ai.wait",45);return c;}
 }
}
