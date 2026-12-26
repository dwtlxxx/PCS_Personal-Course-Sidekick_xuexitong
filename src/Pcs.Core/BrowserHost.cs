using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CoursePilot {
 // Private Edge instance. Coordinates everywhere in this class are CSS viewport pixels.
 // No browser.close, process termination, ordinary-profile access, or system settings.
 public sealed class BrowserHost : IDisposable {
  public static readonly BrowserHost Current = new BrowserHost();
  readonly object gate=new object(); readonly object sendGate=new object();
  readonly HashSet<string> auxIds=new HashSet<string>(StringComparer.Ordinal); bool auxActive;   // 6.1.6：网页 AI 辅助窗，跳过固定视口校验
  readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=33554432};
  volatile ClientWebSocket socket; Thread reader; volatile bool socketFailed; readonly object pendingGate=new object(); readonly Dictionary<int,Pending> pending=new Dictionary<int,Pending>(); sealed class Pending{public bool Done;public object Result;public string Error;} int sequence,ownerPid,port; long ownerStart; string profile="",target="",url=""; IntPtr handle; Size viewport; readonly HashSet<string> baseline=new HashSet<string>(StringComparer.Ordinal);
  public IntPtr Handle {get{return handle;}}
  public string TargetId {get{return target;}}
  public string Url {get{return url;}}
  public int OwnerPid {get{return ownerPid;}}
  public Size ViewportSize {get{return viewport;}}
  public string Endpoint {get{return port==0?"":"http://127.0.0.1:"+port;}}
  public bool IsConnected {get{return socket!=null&&socket.State!=WebSocketState.Aborted&&socket.State!=WebSocketState.Closed&&port>0&&ownerPid>0&&!string.IsNullOrEmpty(target);}}
  static readonly object logGate=new object();
  delegate bool EnumWindowProc(IntPtr h,IntPtr state);
  [StructLayout(LayoutKind.Sequential)] struct UNICODE_STRING {public ushort Length,MaximumLength;public IntPtr Buffer;}
  [StructLayout(LayoutKind.Sequential)] struct TCPROW {public uint State,LocalAddr,LocalPort,RemoteAddr,RemotePort,Pid;}
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowProc callback,IntPtr state);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int max);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint process);
  [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access,bool inherit,int process);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr h);
  [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CommandLineToArgvW(string command,out int count);
  [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h,int cls,IntPtr buffer,int length,out int required);
  [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table,ref int length,bool sort,int family,int tableClass,uint reserved);
  static Dictionary<string,object> Obj(object value){return value as Dictionary<string,object>??new Dictionary<string,object>();}
  static string Str(Dictionary<string,object> d,string key){object x;return d.TryGetValue(key,out x)&&x!=null?Convert.ToString(x,CultureInfo.InvariantCulture):"";}
  static int Int(Dictionary<string,object> d,string key){object x;return d.TryGetValue(key,out x)?Convert.ToInt32(x,CultureInfo.InvariantCulture):0;}
  static object[] Arr(object x){return x as object[]??new object[0];}
  readonly Queue<string> memoryLog=new Queue<string>();
  void Log(string action,string state,string detail){
   string line=json.Serialize(new{time=DateTimeOffset.Now.ToString("o"),action=action,state=state,endpoint=Endpoint,target=target,detail=detail});
   lock(logGate){
    try{
     string dir=Path.Combine(Store.Root,"运行记录");Directory.CreateDirectory(dir);File.AppendAllText(Path.Combine(dir,"browser-"+DateTime.Now.ToString("yyyyMMdd")+".jsonl"),line+Environment.NewLine,Encoding.UTF8);
    }catch(Exception){
     // 记录失败（只读介质/ACL/杀软）不得中断浏览器操作：降级到内存环形缓冲
     memoryLog.Enqueue(line); while(memoryLog.Count>200)memoryLog.Dequeue();
    }
   }
  }
  public string[] FailedLogSample(){lock(logGate){return memoryLog.ToArray();}}
  object Http(string path){Log("enumerate "+path,"attempt","");var req=(HttpWebRequest)WebRequest.Create(Endpoint+path);req.Proxy=null;req.Timeout=2500;req.ReadWriteTimeout=2500;using(var response=req.GetResponse())using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){object result=json.DeserializeObject(reader.ReadToEnd());Log("enumerate "+path,"success","");return result;}}
  static string ProcessCommandLine(int pid){
   IntPtr h=OpenProcess(0x1000,false,pid);if(h==IntPtr.Zero)throw new InvalidOperationException("无法核对专用浏览器进程身份。请让 CSP 和 Edge 使用相同权限启动。");
   try{int needed;NtQueryInformationProcess(h,60,IntPtr.Zero,0,out needed);if(needed<8||needed>1048576)throw new InvalidOperationException("Windows 未提供专用浏览器身份信息。请重开 CSP 后重试。");IntPtr buf=Marshal.AllocHGlobal(needed);try{int result=NtQueryInformationProcess(h,60,buf,needed,out needed);if(result<0)throw new InvalidOperationException("无法读取专用浏览器启动信息，请使用相同用户和权限运行。");var s=(UNICODE_STRING)Marshal.PtrToStructure(buf,typeof(UNICODE_STRING));return Marshal.PtrToStringUni(s.Buffer,s.Length/2);}finally{Marshal.FreeHGlobal(buf);}}finally{CloseHandle(h);}
  }
  static string[] Args(string command){int count;IntPtr list=CommandLineToArgvW(command,out count);if(list==IntPtr.Zero)return new string[0];try{var args=new string[count];for(int i=0;i<count;i++)args[i]=Marshal.PtrToStringUni(Marshal.ReadIntPtr(list,i*IntPtr.Size));return args;}finally{LocalFree(list);}}
  static int Listener(int wanted){
   int length=0;GetExtendedTcpTable(IntPtr.Zero,ref length,false,2,3,0);IntPtr memory=Marshal.AllocHGlobal(length);
   try{if(GetExtendedTcpTable(memory,ref length,false,2,3,0)!=0)throw new InvalidOperationException("无法检查本机浏览器端口。请稍后重试。");int count=Marshal.ReadInt32(memory);int rowSize=Marshal.SizeOf(typeof(TCPROW));int result=0;for(int i=0;i<count;i++){var row=(TCPROW)Marshal.PtrToStructure(IntPtr.Add(memory,4+i*rowSize),typeof(TCPROW));int p=(int)(((row.LocalPort&255)<<8)|((row.LocalPort>>8)&255));if(p!=wanted)continue;if(row.LocalAddr!=0x0100007f)throw new InvalidOperationException("浏览器调试端口不是本机回环监听，已停止连接。请检查专用浏览器启动参数。");if(result!=0&&result!=(int)row.Pid)throw new InvalidOperationException("浏览器端口存在多个所有者，无法安全连接。");result=(int)row.Pid;}return result;}finally{Marshal.FreeHGlobal(memory);}
  }
  void VerifyOwner(){
   int actual=Listener(port);if(actual==0||actual!=ownerPid)throw new InvalidOperationException("专用浏览器已关闭，或连接端口已被其他程序接管。请点击“打开课程”重新连接。");
   using(Process process=Process.GetProcessById(actual)){if(process.StartTime.ToUniversalTime().Ticks!=ownerStart||!process.ProcessName.Equals("msedge",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("专用浏览器身份已变化，请重新打开课程。");}
   bool hasProfile=false,hasPort=false;foreach(string arg in Args(ProcessCommandLine(actual))){if(arg.StartsWith("--user-data-dir=",StringComparison.OrdinalIgnoreCase)){string value=arg.Substring(16).Trim('"');hasProfile=Path.GetFullPath(value).TrimEnd('\\').Equals(profile,StringComparison.OrdinalIgnoreCase);}if(arg=="--remote-debugging-port="+port)hasPort=true;}
   if(!hasProfile||!hasPort)throw new InvalidOperationException("此端口不属于 CSP 专用浏览器。已拒绝连接，普通浏览器不会受影响。");
  }
  Dictionary<string,object> CheckedTarget(){
   VerifyOwner();foreach(object entry in Arr(Http("/json/list"))){var t=Obj(entry);if(Str(t,"id")==target&&Str(t,"type")=="page"){url=Str(t,"url");return t;}}throw new InvalidOperationException("已绑定的课程标签已关闭。请点击“打开课程”创建新的课程窗口。");
  }
  ClientWebSocket MakeSocket(string webSocket){
   Uri uri;if(!Uri.TryCreate(webSocket,UriKind.Absolute,out uri)||uri.Scheme!="ws"||!IPAddress.IsLoopback(IPAddress.Parse(uri.Host))||uri.Port!=port)throw new InvalidOperationException("浏览器返回的连接地址不是本机专用端口，已拒绝连接。");
   var channel=new ClientWebSocket();channel.Options.Proxy=null;try{using(var cancel=new CancellationTokenSource(6000))channel.ConnectAsync(uri,cancel.Token).GetAwaiter().GetResult();return channel;}catch{channel.Dispose();throw;}
  }
  void Connect(string webSocket){Disconnect();socket=MakeSocket(webSocket);socketFailed=false;reader=new Thread(ReadLoop);reader.IsBackground=true;reader.Start();}

  void ReadLoop(){
   // 6.1.8：记住这次 reader 属于哪条 socket。切换标签会 Connect 换新 socket，旧 reader 退出时报的错
   // 不能把新连接标成 socketFailed，不然接下来所有 Eval 都秒抛「连接已断开」，界面看着像卡死。
   var sock=socket;
   try{
    var buffer=new byte[65536];
    while(sock!=null&&ReferenceEquals(sock,socket)){
     using(var output=new MemoryStream()){
      WebSocketReceiveResult piece;
      do{
       piece=sock.ReceiveAsync(new ArraySegment<byte>(buffer),CancellationToken.None).GetAwaiter().GetResult();
       if(piece.MessageType==WebSocketMessageType.Close){if(ReferenceEquals(sock,socket))FailAll("专用浏览器连接已断开，请重新打开课程。");return;}
       output.Write(buffer,0,piece.Count);
       if(output.Length>33554432){if(ReferenceEquals(sock,socket))FailAll("浏览器返回数据过大，已停止本次操作。");return;}
      }while(!piece.EndOfMessage);
      if(ReferenceEquals(sock,socket))HandleMessage(Encoding.UTF8.GetString(output.ToArray()));
     }
    }
   }catch(Exception ex){if(ReferenceEquals(sock,socket))FailAll("专用浏览器连接已断开（"+ex.GetType().Name+"），请重新打开课程。");}
  }

  void HandleMessage(string text){
   Dictionary<string,object> response;try{response=Obj(json.DeserializeObject(text));}catch(Exception){return;}
   int id=Int(response,"id");if(id<=0)return;
   Pending p=null;lock(pendingGate){if(pending.TryGetValue(id,out p))pending.Remove(id);}
   if(p==null)return;
   object error;
   if(response.TryGetValue("error",out error))p.Error="浏览器操作未完成："+Str(Obj(error),"message")+"。请检查页面是否已加载，或重新打开课程。";
   else{object result;p.Result=response.TryGetValue("result",out result)?Obj(result):new Dictionary<string,object>();}
   p.Done=true;
   lock(pendingGate){Monitor.PulseAll(pendingGate);}
  }

  void FailAll(string message){
   socketFailed=true;
   lock(pendingGate){foreach(var kv in pending){kv.Value.Error=message;kv.Value.Done=true;}Monitor.PulseAll(pendingGate);pending.Clear();}
  }

  // 超时只丢弃本次结果，不中止连接：浏览器指令超时后会话仍可继续
  Dictionary<string,object> SendWait(string method,object parameters,int timeoutMs){
   lock(sendGate) {   // 6.1.3：UI 线程与网页 AI 后台线程会并发调 Eval，必须排成一队，不然同一个 socket 会被同时 Send
   if(socket==null||socketFailed||socket.State!=WebSocketState.Open)throw new InvalidOperationException("专用浏览器连接已断开，请重新打开课程。");
   int id=++sequence;var p=new Pending();lock(pendingGate){pending[id]=p;}
   byte[] payload=Encoding.UTF8.GetBytes(json.Serialize(new{id=id,method=method,@params=parameters??new{}}));
   Log(method,"attempt","request="+id);
   try{using(var __cts=new CancellationTokenSource(timeoutMs)){socket.SendAsync(new ArraySegment<byte>(payload),WebSocketMessageType.Text,true,__cts.Token).GetAwaiter().GetResult();}}
   catch(Exception ex){lock(pendingGate){pending.Remove(id);}throw new InvalidOperationException("浏览器指令发送失败："+ex.Message+"。请重新打开课程。");}
   lock(pendingGate){
    DateTime until=DateTime.UtcNow.AddMilliseconds(timeoutMs);
    while(!p.Done){
     int left=(int)(until-DateTime.UtcNow).TotalMilliseconds;
     if(left<=0){pending.Remove(id);throw new TimeoutException("专用浏览器超过 "+timeoutMs+" 毫秒没有响应；会话已保留，可以重试或继续其它操作。");}
     Monitor.Wait(pendingGate,left);
    }
   }
   if(p.Error!=null){Log(method,"failure",p.Error);throw new InvalidOperationException(p.Error);}
   Log(method,"success","request="+id);
   return (Dictionary<string,object>)p.Result;
   }
  }
  Dictionary<string,object> Call(string method,object parameters){return SendWait(method,parameters,12000);}
  Dictionary<string,object> BrowserCall(string method,object parameters){var version=Obj(Http("/json/version"));using(var channel=MakeSocket(Str(version,"webSocketDebuggerUrl")))return CallOn(channel,method,parameters);}
  Dictionary<string,object> CallOn(ClientWebSocket channel,string method,object parameters){
   if(channel==null||channel.State!=WebSocketState.Open)throw new InvalidOperationException("专用浏览器尚未连接。请先点击“打开课程”。");int id=++sequence;Log(method,"attempt","request="+id);byte[] payload=Encoding.UTF8.GetBytes(json.Serialize(new{id=id,method=method,@params=parameters??new{}}));
   try{using(var timeout=new CancellationTokenSource(12000)){channel.SendAsync(new ArraySegment<byte>(payload),WebSocketMessageType.Text,true,timeout.Token).GetAwaiter().GetResult();for(;;){using(var output=new MemoryStream()){WebSocketReceiveResult piece;var buffer=new byte[65536];do{piece=channel.ReceiveAsync(new ArraySegment<byte>(buffer),timeout.Token).GetAwaiter().GetResult();if(piece.MessageType==WebSocketMessageType.Close)throw new InvalidOperationException("专用浏览器连接已断开，请重新打开课程。");output.Write(buffer,0,piece.Count);if(output.Length>33554432)throw new InvalidOperationException("浏览器返回的画面过大，请降低课程分辨率。");}while(!piece.EndOfMessage);var response=Obj(json.DeserializeObject(Encoding.UTF8.GetString(output.ToArray())));if(Int(response,"id")!=id)continue;object error;if(response.TryGetValue("error",out error))throw new InvalidOperationException("浏览器操作未完成（"+method+"）："+Str(Obj(error),"message")+"。请检查页面是否已加载，或重新打开课程。");Log(method,"success","request="+id);object result;return response.TryGetValue("result",out result)?Obj(result):new Dictionary<string,object>();}}}}
   catch(OperationCanceledException){channel.Abort();throw new TimeoutException("专用浏览器超过 12 秒没有响应。请关闭网页弹出的对话框，等待页面加载后重新打开课程。");}
   catch(Exception ex){Log(method,"failure",ex.GetType().Name);throw;}
  }
  public string EvalText(string expression){object value=Eval(expression);return value==null?"":Convert.ToString(value,System.Globalization.CultureInfo.InvariantCulture);}
  Dictionary<string,object> TryCommand(string method,object parameters,int timeoutMs){
   try{return SendWait(method,parameters,timeoutMs);}catch(Exception ex){Lg("soft command failed: "+method+" "+ex.GetType().Name);return null;}
  }

  object Eval(string expression){var r=Call("Runtime.evaluate",new{expression=expression,returnByValue=true,awaitPromise=false});object e;if(r.TryGetValue("exceptionDetails",out e))throw new InvalidOperationException("页面定位表达式未完成。请检查选择器格式，或改用图片识别。");var result=Obj(r["result"]);object value;return result.TryGetValue("value",out value)?value:null;}
  static int WaitMs(){return Environment.GetEnvironmentVariable("CSP_FAST_DIAG")=="1"?6000:15000;}
  static string EdgePath(){foreach(string candidate in new[]{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),@"Microsoft\Edge\Application\msedge.exe"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Microsoft\Edge\Application\msedge.exe"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Microsoft\Edge\Application\msedge.exe")})if(File.Exists(candidate))return candidate;throw new FileNotFoundException("未找到 Microsoft Edge。请先安装 Edge，或确认它位于默认安装目录，再打开课程。");}
  static int FreePort(){for(int p=9235;p<9285;p++){try{var server=new TcpListener(IPAddress.Loopback,p);server.Start();server.Stop();return p;}catch(SocketException){}}throw new InvalidOperationException("9235–9284 本机端口均被占用，请退出不需要的调试程序后重试。");}
  string StatePath {get{return Path.Combine(Store.Data,"browser-session.ini");}}
  void SaveState(){
   try{Store.Atomic(StatePath,"port="+port+"\r\npid="+ownerPid+"\r\nstart="+ownerStart+"\r\ntarget="+target+"\r\n");}
   catch(Exception exSave){Lg("save state failed: "+exSave.GetType().Name+" "+exSave.Message);}
  }
  bool headless;  bool noHwnd;  void Lg(string m){try{File.AppendAllText(Path.Combine(Store.Data,"edge-launch.log"),DateTime.Now.ToString("HH:mm:ss.fff")+" "+m+Environment.NewLine,Encoding.UTF8);}catch(Exception){}}  public void Open(string requestedUrl,int width,int height){
    try{OpenCore(requestedUrl,width,height);}catch(Exception exOpen){Lg("open failed: "+exOpen.GetType().Name+" "+exOpen.Message);throw;}
  }
  void OpenCore(string requestedUrl,int width,int height){
   lock(gate){headless=Environment.GetEnvironmentVariable("CSP_HEADLESS")=="1";noHwnd=Environment.GetEnvironmentVariable("CSP_NO_HWND")=="1";Uri uri;if(!Uri.TryCreate(requestedUrl,UriKind.Absolute,out uri)||(uri.Scheme!="http"&&uri.Scheme!="https"))throw new ArgumentException("平台地址必须以 https:// 或 http:// 开头。");if(width<800||height<600||width>2560||height>1440)throw new ArgumentException("课程分辨率范围为 800×600 到 2560×1440，请使用推荐的 1280×720。");
    string profileOverride=Environment.GetEnvironmentVariable("CSP_PROFILE_DIR");profile=Path.GetFullPath(string.IsNullOrWhiteSpace(profileOverride)?Path.Combine(Store.Data,"browser-profile"):profileOverride).TrimEnd('\\');MigrateProfile();Directory.CreateDirectory(profile);viewport=new Size(width,height);string marker="CSP-"+Guid.NewGuid().ToString("N");string blank="about:blank#"+marker;bool existing=false;
    if(File.Exists(StatePath)&&Environment.GetEnvironmentVariable("CSP_IGNORE_SESSION")!="1"){var state=Store.Read(StatePath);port=Store.Num(state,"port",0);ownerPid=Store.Num(state,"pid",0);long.TryParse(Store.Get(state,"start","0"),out ownerStart);target=Store.Get(state,"target","");if(port>=9235&&port<9285&&ownerPid>0){try{VerifyOwner();existing=true;}catch(ArgumentException){}catch(InvalidOperationException exStale){Lg("stale browser state ignored: "+exStale.Message);port=0;ownerPid=0;ownerStart=0;target="";}}}
    if(!existing){try{if(TryAdoptRunning())existing=true;}catch(Exception exAdopt){Lg("adopt running edge failed: "+exAdopt.Message);}}
    if(!existing){Disconnect();port=FreePort();target="";Log("launch-private-edge","attempt","viewport="+width+"x"+height);string launchMode=Environment.GetEnvironmentVariable("CSP_LEGACY_LAUNCH");
string edgeArgs;
if(launchMode=="2"){
 // 旧版 v1.1.0 精确参数：--app 窗口，不加任何我后来增加的开关
 edgeArgs=(headless?"--headless=new --disable-gpu ":"")+"--user-data-dir=\""+profile+"\" --remote-debugging-address=127.0.0.1 --remote-debugging-port="+port+" --no-first-run --no-default-browser-check --window-size="+(width+16)+","+(height+50)+" --app=\""+blank+"\"";
 Lg("launch legacy-exact: "+edgeArgs);
}else if(launchMode=="0"){
 // 普通窗口（带地址栏），用于对比
 edgeArgs=(headless?"--headless=new --disable-gpu ":"")+"--user-data-dir=\""+profile+"\" --remote-debugging-address=127.0.0.1 --remote-debugging-port="+port+" --remote-allow-origins=* --no-first-run --no-default-browser-check --window-size="+(width+40)+","+(height+120)+(headless?"":" \""+blank+"\"");
 Lg("launch normal-window: "+edgeArgs);
}else{
 // 默认：旧版精确参数 + 仅追加 allow-origins（只影响调试握手，不改变窗口外观）
 edgeArgs=(headless?"--headless=new --disable-gpu ":"")+"--user-data-dir=\""+profile+"\" --remote-debugging-address=127.0.0.1 --remote-debugging-port="+port+" --remote-allow-origins=* --no-first-run --no-default-browser-check --window-size="+(width+16)+","+(height+50)+" --app=\""+blank+"\"";
 Lg("launch legacy+origins: "+edgeArgs);
}
try{string __sd=Path.Combine(profile,"Default","Sessions");if(Directory.Exists(__sd))foreach(string __f in Directory.GetFiles(__sd)){try{File.Delete(__f);}catch(Exception){}}}catch(Exception){}edgeArgs+=" --disable-session-crashed-bubble";var info=new ProcessStartInfo(EdgePath(),edgeArgs){UseShellExecute=false,CreateNoWindow=false,RedirectStandardError=true};Lg("launch args="+edgeArgs);var edgeProcess=Process.Start(info);Lg("started pid="+(edgeProcess==null?-1:edgeProcess.Id));if(edgeProcess!=null){try{var errReader=edgeProcess.StandardError;var errPath=Path.Combine(Store.Data,"edge-stderr.log");var errThread=new Thread(delegate(){try{using(var w=new StreamWriter(errPath,true,Encoding.UTF8)){string el;while((el=errReader.ReadLine())!=null)w.WriteLine(el);}}catch(Exception){}});errThread.IsBackground=true;errThread.Start();}catch(Exception){}}var timer=Stopwatch.StartNew();int lastLog=0;while(timer.ElapsedMilliseconds<WaitMs()){ownerPid=Listener(port);if(ownerPid>0)break;if(timer.ElapsedMilliseconds-lastLog>=2000){lastLog=(int)timer.ElapsedMilliseconds;Lg("wait="+lastLog+" pidFound="+ownerPid+" edgeExited="+(edgeProcess!=null&&edgeProcess.HasExited));}Thread.Sleep(150);}if(ownerPid==0){try{string bak=profile+".bak-"+DateTime.Now.ToString("yyyyMMdd-HHmmss");if(Directory.Exists(profile))Directory.Move(profile,bak);Directory.CreateDirectory(profile);Lg("profile recycled -> "+bak);var retryProcess=Process.Start(new ProcessStartInfo(EdgePath(),edgeArgs){UseShellExecute=false,CreateNoWindow=false});Lg("retry started pid="+(retryProcess==null?-1:retryProcess.Id));timer.Restart();while(timer.ElapsedMilliseconds<WaitMs()){ownerPid=Listener(port);if(ownerPid>0)break;Thread.Sleep(150);}Lg("retry result pidFound="+ownerPid+" edgeExited="+(retryProcess!=null&&retryProcess.HasExited)+" code="+((retryProcess!=null&&retryProcess.HasExited)?retryProcess.ExitCode:-1));}catch(Exception exRecycle){Lg("recycle failed: "+exRecycle.Message);}}Lg("result pidFound="+ownerPid+" edgeExited="+(edgeProcess!=null&&edgeProcess.HasExited)+" code="+((edgeProcess!=null&&edgeProcess.HasExited)?edgeProcess.ExitCode:-1));if(ownerPid==0)throw new InvalidOperationException("专用 Edge 未能在 15 秒内启动（已尝试自动重建浏览器资料）。请关闭残留的专用浏览器窗口，或在设置里重置浏览器资料后重试。诊断见 data\\edge-launch.log。");using(Process p=Process.GetProcessById(ownerPid))ownerStart=p.StartTime.ToUniversalTime().Ticks;VerifyOwner();SaveState();Log("launch-private-edge","success","pid="+ownerPid);}
    Dictionary<string,object> selected=null;var wait=Stopwatch.StartNew();do{try{foreach(object entry in Arr(Http("/json/list"))){var t=Obj(entry);string u=Str(t,"url");if(Str(t,"type")=="page"&&!string.IsNullOrEmpty(Str(t,"id"))){selected=t;break;}}}catch(WebException){}if(selected!=null||existing)break;Thread.Sleep(80);}while(wait.ElapsedMilliseconds<15000);Lg("phase target ms="+wait.ElapsedMilliseconds+" found="+(selected!=null));
    if(selected==null){Dictionary<string,object> version=null;for(int i=0;i<20&&version==null;i++){try{version=Obj(Http("/json/version"));}catch(WebException){Thread.Sleep(200);}}if(version==null)throw new InvalidOperationException("专用浏览器调试端口 15 秒内没有响应。请关闭残留的专用浏览器窗口后重试。");Connect(Str(version,"webSocketDebuggerUrl"));
     // 5.12.0：不要 newWindow=true 再另起一个窗口！先再找一次已有 page 标签（就是刚 launch 那个窗口）；
     // 真没有，就用 Target.createTarget 不开 newWindow（在已有窗口里开标签）。
     foreach(object entry in Arr(Http("/json/list"))){var t=Obj(entry);if(Str(t,"type")=="page"&&!string.IsNullOrEmpty(Str(t,"id"))){selected=t;break;}}
     if(selected==null){var made=Call("Target.createTarget",new{url=blank});target=Str(made,"targetId");foreach(object entry in Arr(Http("/json/list"))){var t=Obj(entry);if(Str(t,"id")==target)selected=t;}}}
    if(selected==null)throw new InvalidOperationException("专用浏览器已打开，但 15 秒内仍未就绪（可能首次启动较慢）。请稍等几秒后再点「打开课程」，或关闭残留窗口后重试。");target=Str(selected,"id");SaveState();CheckedTarget();Lg("cdp connect");Connect(Str(selected,"webSocketDebuggerUrl"));Lg("cdp connected");
    if(noHwnd){Lg("bind skipped (CSP_NO_HWND=1), metrics skipped");handle=new IntPtr(1);baseline.Clear();}else{try{BindWindow();Lg("window bound");}catch(Exception exBind){Lg("bind window failed (soft): "+exBind.Message);handle=new IntPtr(1);if(Environment.GetEnvironmentVariable("CSP_REQUIRE_HWND")=="1")throw;}baseline.Clear();}try{foreach(object item in Arr(BrowserCall("Target.getTargets",new{})["targetInfos"])){string id=Str(Obj(item),"targetId");if(id!=target)baseline.Add(id);}}catch(Exception exB){Lg("baseline failed: "+exB.Message);}
    Lg("navigate -> "+uri.AbsoluteUri);var navigation=Call("Page.navigate",new{url=uri.AbsoluteUri});Lg("navigated errorText="+Str(navigation,"errorText"));if(Str(navigation,"errorText")=="net::ERR_ABORTED"){Lg("navigate aborted, retry once");Thread.Sleep(300);navigation=Call("Page.navigate",new{url=uri.AbsoluteUri});Lg("navigated retry errorText="+Str(navigation,"errorText"));}if(Str(navigation,"errorText")!=""&&Str(navigation,"errorText")!="net::ERR_ABORTED")throw new InvalidOperationException("平台页面打开失败："+Str(navigation,"errorText")+"。请检查平台地址与网络连接。");url=uri.AbsoluteUri;try{Call("Page.bringToFront",new{});}catch(Exception){}if(noHwnd){Lg("cdp-only: skip readyState/metrics/assertViewport");Thread.Sleep(1200);SaveState();}else{wait.Restart();while(wait.ElapsedMilliseconds<3000){try{if(Convert.ToString(Eval("document.readyState"))!="loading")break;}catch(InvalidOperationException){}Thread.Sleep(100);}SetMetrics();AssertViewport();SaveState();}
   }
  }
  void BindWindow(){if(headless){try{SetMetrics();}catch(Exception exM){Log("set-metrics","failure",exM.Message);}handle=new IntPtr(1);return;}
   try{var window=Call("Browser.getWindowForTarget",new{targetId=target});int windowId=Int(window,"windowId");Call("Browser.setWindowBounds",new{windowId=windowId,bounds=new{windowState="normal"}});Call("Browser.setWindowBounds",new{windowId=windowId,bounds=new{width=viewport.Width+16,height=viewport.Height+50}});}catch(Exception exWin){Lg("window bounds failed: "+exWin.Message);}try{SetMetrics();}catch(Exception exM){Lg("set-metrics failed: "+exM.Message);}
   // A random title is only used inside the authenticated target, then restored.
   string marker="CSP-"+Guid.NewGuid().ToString("N");Call("Page.bringToFront",new{});object original=Eval("document.title");Eval("document.title="+json.Serialize(marker));handle=IntPtr.Zero;var wait=Stopwatch.StartNew();
   try{while(wait.ElapsedMilliseconds<1500&&handle==IntPtr.Zero){EnumWindows(delegate(IntPtr h,IntPtr state){uint pid;GetWindowThreadProcessId(h,out pid);if(pid!=(uint)ownerPid||!IsWindowVisible(h))return true;var title=new StringBuilder(4096);GetWindowText(h,title,title.Capacity);if(title.ToString().Contains(marker)){handle=h;return false;}return true;},IntPtr.Zero);if(handle==IntPtr.Zero)Thread.Sleep(80);}}
   finally{Eval("document.title="+json.Serialize(original==null?"":original.ToString()));}
   if(handle==IntPtr.Zero)throw new InvalidOperationException("课程标签已连接，但未找到对应的专用浏览器窗口。请还原该窗口，再点击“打开课程”。");
  }
  void FollowCourseTab(bool allowFollow){
   VerifyOwner();object[] infos=Arr(BrowserCall("Target.getTargets",new{})["targetInfos"]);var related=new HashSet<string>(StringComparer.Ordinal);related.Add(target);bool added;
   do{added=false;foreach(object item in infos){var t=Obj(item);string id=Str(t,"targetId");if(Str(t,"type")=="page"&&!baseline.Contains(id)&&related.Contains(Str(t,"openerId"))&&related.Add(id))added=true;}}while(added);
   var children=new List<Dictionary<string,object>>();foreach(object item in infos){var t=Obj(item);string id=Str(t,"targetId");if(id!=target&&related.Contains(id))children.Add(t);}
   if(children.Count>1)throw new InvalidOperationException("课程同时打开了多个新页面，无法确定应学习哪一个。请只保留需要的课程新标签，再重新截图；或将所需课程地址填入自定义地址后点击“打开课程”。");
   if(children.Count==1){
    if(!allowFollow)throw new InvalidOperationException("课程已打开新标签，请先重新截图，再识别或填写。为避免把旧画面坐标用于新页面，本次操作已停止。");
    var child=children[0];Uri destination;if(!Uri.TryCreate(Str(child,"url"),UriKind.Absolute,out destination)||(destination.Scheme!="https"&&destination.Scheme!="http"))throw new InvalidOperationException("课程新标签尚未显示可识别的网页，或打开了浏览器内部页面。请等待加载完成后重新截图。");
    string next=Str(child,"targetId");Dictionary<string,object> selected=null;foreach(object item in Arr(Http("/json/list"))){var t=Obj(item);if(Str(t,"id")==next&&Str(t,"type")=="page")selected=t;}
    if(selected==null)throw new InvalidOperationException("课程新标签正在切换或已关闭，请等待页面稳定后重新截图。");
    Log("follow-course-tab","attempt","from="+target+" to="+next);baseline.Add(target);target=next;url=Str(selected,"url");Connect(Str(selected,"webSocketDebuggerUrl"));BindWindow();AssertViewport();SaveState();Log("follow-course-tab","success","");
   }
   CheckedTarget();
   if(Convert.ToString(Eval("document.visibilityState"))!="visible"){
    // 6.5.8：窗口最小化或课程标签被切到后台时 visibilityState 会变 hidden。CDP 自己就能把标签/窗口恢复，不需要 Windows 前台：
    //   先 Page.bringToFront 激活标签；仍 hidden 就把窗口从最小化恢复成 normal；再复读一次。
    try{ Call("Page.bringToFront",new{}); Thread.Sleep(200); }catch(Exception){}
    if(Convert.ToString(Eval("document.visibilityState"))!="visible"){
     try{ var window=Call("Browser.getWindowForTarget",new{targetId=target}); int windowId=Int(window,"windowId"); Call("Browser.setWindowBounds",new{windowId=windowId,bounds=new{windowState="normal"}}); Thread.Sleep(300); }catch(Exception){}
    }
    if(Convert.ToString(Eval("document.visibilityState"))!="visible")throw new InvalidOperationException("当前显示的标签无法证实由课程页面打开，因此没有自动接管。请切回已绑定的课程标签，或将当前课程网址填入自定义地址后点击“打开课程”。");
   }
  }
  void SetMetrics(){object r1=TryCommand("Emulation.setDeviceMetricsOverride",new{width=viewport.Width,height=viewport.Height,deviceScaleFactor=1,mobile=false,screenWidth=viewport.Width,screenHeight=viewport.Height,scale=1,dontSetVisibleSize=false},3000);if(r1==null)Lg("setDeviceMetricsOverride soft-failed");}
  // 注意：不再发送 Emulation.setPageScaleFactor —— 实测该命令会让 Edge 关闭 WebSocket（用户机器日志 14:22:10）
  void AssertViewport(){var size=Obj(Eval("({width:innerWidth,height:innerHeight,dpr:devicePixelRatio,scale:visualViewport?visualViewport.scale:1})"));object scale;if(Int(size,"width")!=viewport.Width||Int(size,"height")!=viewport.Height||Math.Abs(Convert.ToDouble(size["dpr"],CultureInfo.InvariantCulture)-1)>0.000001||(size.TryGetValue("scale",out scale)&&Math.Abs(Convert.ToDouble(scale,CultureInfo.InvariantCulture)-1)>0.001))throw new InvalidOperationException("课程画面缩放与设定分辨率不一致（实际 "+Int(size,"width")+"×"+Int(size,"height")+"，缩放 "+Str(size,"dpr")+" / "+Str(size,"scale")+"）。请点击“打开课程”恢复固定尺寸后重新截图。");}
  void Prepare(){Prepare(false);}
  void Prepare(bool follow){if(!IsConnected)throw new InvalidOperationException("请先点击“打开课程”，在弹出的专用浏览器中登录课程。");if(!auxActive){FollowCourseTab(follow);if(!noHwnd)AssertViewport();}}   // 6.2.0：辅助窗不走课程标签跟踪，也不校验固定视口
  public Bitmap Capture(){lock(gate){Prepare(true);var r=Call("Page.captureScreenshot",new{format="png",fromSurface=(!headless),captureBeyondViewport=false});byte[] data=Convert.FromBase64String(Str(r,"data"));using(var stream=new MemoryStream(data))using(var bitmap=new Bitmap(stream)){if(bitmap.Width!=viewport.Width||bitmap.Height!=viewport.Height)throw new InvalidOperationException("课程截图尺寸与固定视口不一致，已暂停识别。请重新打开课程恢复分辨率。");return new Bitmap(bitmap);}}}
  void PointValid(Point point){if(point.X<0||point.Y<0||point.X>=viewport.Width||point.Y>=viewport.Height)throw new ArgumentOutOfRangeException("point","点击位置超出课程画面，请在最新截图上重新标记。");}
  public void Click(Point point){lock(gate){Prepare();PointValid(point);Call("Input.dispatchMouseEvent",new{type="mouseMoved",x=point.X,y=point.Y});Call("Input.dispatchMouseEvent",new{type="mousePressed",x=point.X,y=point.Y,button="left",clickCount=1});Call("Input.dispatchMouseEvent",new{type="mouseReleased",x=point.X,y=point.Y,button="left",clickCount=1});}}
  public void Scroll(Point point,int delta){lock(gate){Prepare();PointValid(point);if(delta==0)return;Call("Input.dispatchMouseEvent",new{type="mouseWheel",x=point.X,y=point.Y,deltaX=0,deltaY=-delta});}}
  public void TypeText(string value){lock(gate){Prepare();if(value==null)throw new ArgumentNullException("value");if(value.Length>100000)throw new ArgumentException("输入内容过长，请缩短到 100000 字以内。");Call("Input.insertText",new{text=value});}}
  public void KeyChord(string chord){lock(gate){Prepare();string spec=(chord??"").Trim().ToUpperInvariant();int modifiers=0;string[] pieces=spec.Split('+');for(int i=0;i<pieces.Length-1;i++){if(pieces[i]=="CTRL")modifiers|=2;else if(pieces[i]=="ALT")modifiers|=1;else if(pieces[i]=="SHIFT")modifiers|=8;else throw new ArgumentException("快捷键修饰符支持 CTRL、ALT 和 SHIFT。");}string key=pieces[pieces.Length-1],code="";int vk=0;switch(key){case "ENTER":key="Enter";code="Enter";vk=13;break;case "SPACE":key=" ";code="Space";vk=32;break;case "TAB":key="Tab";code="Tab";vk=9;break;case "ESC":case "ESCAPE":key="Escape";code="Escape";vk=27;break;case "BACKSPACE":key="Backspace";code="Backspace";vk=8;break;case "DELETE":key="Delete";code="Delete";vk=46;break;case "UP":case "DOWN":case "LEFT":case "RIGHT":code="Arrow"+key.Substring(0,1)+key.Substring(1).ToLowerInvariant();vk=key=="UP"?38:key=="DOWN"?40:key=="LEFT"?37:39;key=code;break;case "HOME":case "END":code=key=="HOME"?"Home":"End";vk=key=="HOME"?36:35;key=code;break;case "PAGEUP":case "PAGEDOWN":code=key=="PAGEUP"?"PageUp":"PageDown";vk=key=="PAGEUP"?33:34;key=code;break;default:if(key.Length==1&&key[0]>='A'&&key[0]<='Z'){vk=key[0];code="Key"+key;if((modifiers&8)==0)key=key.ToLowerInvariant();}else if(key.Length==1&&char.IsDigit(key[0])){vk=key[0];code="Digit"+key;}else throw new ArgumentException("不支持此快捷键，请使用字母、数字、ENTER、SPACE、TAB、ESC、方向键、HOME、END、PAGEUP 或 PAGEDOWN。");break;}Call("Input.dispatchKeyEvent",new{type="keyDown",key=key,code=code,windowsVirtualKeyCode=vk,nativeVirtualKeyCode=vk,modifiers=modifiers});Call("Input.dispatchKeyEvent",new{type="keyUp",key=key,code=code,windowsVirtualKeyCode=vk,nativeVirtualKeyCode=vk,modifiers=modifiers});}}
  public Rectangle FindBySelector(string selector){return Find(selector,false);}
  public Rectangle FindByText(string text){return Find(text,true);}
  Rectangle Find(string query,bool byText){lock(gate){Prepare();if(string.IsNullOrWhiteSpace(query))throw new ArgumentException(byText?"请填写要查找的完整文字。":"请填写 CSS 选择器，例如 button.next。");if(query.Length>2048)throw new ArgumentException("定位条件过长，请缩短到 2048 字以内。");
   // Exact visible text, unique visible selector; same-origin frames and open shadow roots.
   string script=@"(()=>{const q=QUERY,byText=BYTEXT,found=[];const norm=s=>(s||'').replace(/\s+/g,' ').trim();function walk(root,ox,oy,frame){let nodes;try{nodes=Array.from(root.querySelectorAll(byText?'*':q));}catch(e){return {error:'invalid'};}for(const e of nodes){const w=e.ownerDocument.defaultView,s=w.getComputedStyle(e),r=e.getBoundingClientRect();if(!r.width||!r.height||s.visibility!=='visible'||s.display==='none'||s.pointerEvents==='none'||+s.opacity===0||e.disabled)continue;if(byText){if(norm(e.innerText||e.textContent)!==norm(q))continue;if(Array.from(e.children).some(c=>norm(c.innerText||c.textContent)===norm(q)))continue;}const x=r.x+ox,y=r.y+oy;if(x<0||y<0||x+r.width>innerWidth||y+r.height>innerHeight)continue;let hit=e.ownerDocument.elementFromPoint(r.x+r.width/2,r.y+r.height/2);if(!(hit===e||e.contains(hit)||(e.getRootNode().host&&hit===e.getRootNode().host)))continue;if(frame){const f=frame.getBoundingClientRect(),top=frame.ownerDocument.elementFromPoint(f.x+r.x+r.width/2,f.y+r.y+r.height/2);if(top!==frame)continue;}found.push({x:x,y:y,width:r.width,height:r.height});}for(const e of root.querySelectorAll('*')){if(e.shadowRoot){let err=walk(e.shadowRoot,ox,oy,frame);if(err)return err;}if(e.tagName==='IFRAME'||e.tagName==='FRAME'){try{const r=e.getBoundingClientRect();if(e.contentDocument&&r.width&&r.height){let err=walk(e.contentDocument,ox+r.x+e.clientLeft,oy+r.y+e.clientTop,e);if(err)return err;}}catch(ignore){}}}return null;}let err=walk(document,0,0,null);return err||{found:found};})()";
   script=script.Replace("BYTEXT",byText?"true":"false").Replace("QUERY",json.Serialize(query));var result=Obj(Eval(script));if(Str(result,"error")=="invalid")throw new ArgumentException("CSS 选择器格式不正确。请检查括号和引号，或使用图片识别。");object values;object[] matches=result.TryGetValue("found",out values)?Arr(values):new object[0];if(matches.Length==0)return Rectangle.Empty;if(matches.Length>1)throw new InvalidOperationException("页面中有多个相同的定位结果。请填写更具体的文字或选择器，避免点错位置。");var first=Obj(matches[0]);int x=(int)Math.Floor(Convert.ToDouble(first["x"])),y=(int)Math.Floor(Convert.ToDouble(first["y"])),w=(int)Math.Ceiling(Convert.ToDouble(first["width"])),h=(int)Math.Ceiling(Convert.ToDouble(first["height"]));return Rectangle.Intersect(new Rectangle(x,y,w,h),new Rectangle(Point.Empty,viewport));
  }}
  void Disconnect(){socketFailed=true;if(socket!=null){try{socket.Abort();socket.Dispose();}catch(Exception){}socket=null;}lock(pendingGate){foreach(var kv in pending){kv.Value.Error="会话已关闭";kv.Value.Done=true;}Monitor.PulseAll(pendingGate);pending.Clear();}}
  // ===== 5.1.0 网页版 AI：程序自己开一个辅助标签（不算课程新标签），临时切过去问完再切回课程 =====
  public string OpenAuxTab(string url){
   lock(gate){
    VerifyOwner();
    object made=Call("Target.createTarget",new{url=url,background=false});
    string id=Str(Obj(made),"targetId");
    if(string.IsNullOrEmpty(id))throw new InvalidOperationException("没能在专用浏览器里打开网页版 AI 标签。");
    baseline.Add(id);auxIds.Add(id);Log("aux-tab","created",id);return id;
   }
  }
  // 6.1.0：网页 AI 用「指定大小」的独立窗口打开（不和课程共用一个标签）
  public string OpenAuxWindow(string url,int width,int height){
   lock(gate){
    VerifyOwner();
    object made=Call("Target.createTarget",new{url=url,background=false,newWindow=true,width=width,height=height});
    string id=Str(Obj(made),"targetId");
    if(string.IsNullOrEmpty(id))throw new InvalidOperationException("没能在专用浏览器里打开网页版 AI 窗口。");
    baseline.Add(id);auxIds.Add(id);Log("aux-window","created",id);return id;
   }
  }
  public void SwitchTab(string id){
   lock(gate){
    VerifyOwner();Dictionary<string,object> selected=null;
    foreach(object item in Arr(Http("/json/list"))){var t=Obj(item);if(Str(t,"id")==id&&Str(t,"type")=="page"){selected=t;break;}}
    if(selected==null)throw new InvalidOperationException("要切换的标签页已经不在了（可能被关掉了）。");
    baseline.Add(target);baseline.Add(id);target=id;url=Str(selected,"url");auxActive=auxIds.Contains(id);
    Connect(Str(selected,"webSocketDebuggerUrl"));
    try{Call("Page.bringToFront",new{});}catch(Exception){}
    Log("switch-tab","success",id);
   }
  }
  public string EvalAwaitText(string expression){return EvalAwaitText(expression,12000);}
  public string EvalAwaitText(string expression,int timeoutMs){
   var r=SendWait("Runtime.evaluate",new{expression=expression,returnByValue=true,awaitPromise=true},timeoutMs);
   object e;if(r.TryGetValue("exceptionDetails",out e))throw new InvalidOperationException("页面脚本执行失败："+Str(Obj(e),"text"));
   var result=Obj(r["result"]);object value;return result.TryGetValue("value",out value)&&value!=null?Convert.ToString(value,CultureInfo.InvariantCulture):"";
  }
  // ===== 5.3.0：资料搬进软件目录后，上次开着的专用 Edge 若还在 → 找回它，不重复启动 =====
  bool TryAdoptRunning() {
   for (int p = 9235; p < 9285; p++) {
    try {
     int pid = Listener(p);
     if (pid == 0) continue;
     using (Process pr = Process.GetProcessById(pid)) {
      if (!pr.ProcessName.Equals("msedge", StringComparison.OrdinalIgnoreCase)) continue;
      bool hasProfile = false;
      foreach (string arg in Args(ProcessCommandLine(pid)))
       if (arg.StartsWith("--user-data-dir=", StringComparison.OrdinalIgnoreCase) && Path.GetFullPath(arg.Substring(16).Trim('"')).TrimEnd('\\').Equals(profile, StringComparison.OrdinalIgnoreCase)) hasProfile = true;
      if (!hasProfile) continue;
      int oldPort = port, oldOwner = ownerPid; long oldStart = ownerStart; string oldTarget = target;
      port = p; ownerPid = pid; ownerStart = pr.StartTime.ToUniversalTime().Ticks; target = "";
      try {
       foreach (object entry in Arr(Http("/json/list"))) {
        var t = Obj(entry);
        if (Str(t, "type") != "page") continue;
        string u = Str(t, "url");
        if (u.IndexOf("chaoxing", StringComparison.OrdinalIgnoreCase) >= 0 || u.IndexOf("#CSP-", StringComparison.OrdinalIgnoreCase) >= 0) {
         target = Str(t, "id"); url = u;
         Lg("adopted running edge pid=" + pid + " port=" + p + " target=" + target);
         return true;
        }
       }
      } catch (Exception exA) { Lg("adopt attempt failed: " + exA.Message); }
      port = oldPort; ownerPid = oldOwner; ownerStart = oldStart; target = oldTarget;
     }
    } catch (Exception) { }
   }
   return false;
  }

  // 5.3.0：Edge 的 profile 也搬进软件目录（data\browser-profile）。
  // 第一次只拷登录需要的小文件（cookies/local storage/local state 等），不拷几百 MB 的缓存。
  void MigrateProfile() {
   try {
    string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CSP", "browser-profile");
    if (string.Equals(Path.GetFullPath(old).TrimEnd('\\'), profile, StringComparison.OrdinalIgnoreCase)) return;
    if (!Directory.Exists(old)) return;
    string marker = Path.Combine(profile, ".migrated");
    if (File.Exists(marker)) return;
    Directory.CreateDirectory(profile);
    string[] files = new string[] { "Local State", "Default\\Preferences", "Default\\Cookies", "Default\\Network\\Cookies", "Default\\Network\\Cookies-journal", "Default\\Login Data", "Default\\Login Data-journal", "Default\\Web Data" };
    foreach (string rel in files) {
     string src = Path.Combine(old, rel);
     if (!File.Exists(src)) continue;
     string dst = Path.Combine(profile, rel);
     Directory.CreateDirectory(Path.GetDirectoryName(dst));
     try { File.Copy(src, dst, true); } catch (Exception) { }
    }
    string[] dirs = new string[] { "Default\\Local Storage", "Default\\Session Storage", "Default\\Sessions" };
    foreach (string rel in dirs) { string src = Path.Combine(old, rel); if (Directory.Exists(src)) CopyTree(src, Path.Combine(profile, rel)); }
    File.WriteAllText(marker, "1");
    Lg("profile login data migrated from old CSP profile: " + profile);
   } catch (Exception ex) { Lg("profile migrate failed: " + ex.Message); }
  }

  static void CopyTree(string src, string dst) {
   Directory.CreateDirectory(dst);
   foreach (string d in Directory.GetDirectories(src)) {
    try { CopyTree(d, Path.Combine(dst, Path.GetFileName(d))); } catch (Exception) { }
   }
   foreach (string f in Directory.GetFiles(src)) {
    try { File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true); } catch (Exception) { }
   }
  }

  // ===== 5.4.0：新流程用（用户导航后视口可能是 1274×759，不走 Prepare/AssertViewport）=====
  public Bitmap CaptureClip(double x,double y,double w,double h,double scale){
   lock(gate){
    VerifyOwner();
    var r=Call("Page.captureScreenshot",new{format="png",fromSurface=(!headless),captureBeyondViewport=true,clip=new{x=x,y=y,width=w,height=h,scale=scale}});
    byte[] data=Convert.FromBase64String(Str(r,"data"));
    using(var stream=new MemoryStream(data)) using(var bitmap=new Bitmap(stream)) return new Bitmap(bitmap);
   }
  }
  public void ClickAt(int x,int y){
   lock(gate){
    VerifyOwner();
    Call("Input.dispatchMouseEvent",new{type="mouseMoved",x=x,y=y});
    Call("Input.dispatchMouseEvent",new{type="mousePressed",x=x,y=y,button="left",clickCount=1});
    Call("Input.dispatchMouseEvent",new{type="mouseReleased",x=x,y=y,button="left",clickCount=1});
   }
  }
  // 5.5.0：打开失败重试 / 诊断前，把这次拉起的专用 Edge 结束掉（否则 3 种启动模式会各留一个浏览器）
  public void ShutdownDedicated(){
   lock(gate){
    try{if(ownerPid>0){using(var p=Process.GetProcessById(ownerPid)){if(p.ProcessName.Equals("msedge",StringComparison.OrdinalIgnoreCase)){try{p.Kill();}catch(Exception){}}}}}catch(Exception){}
    try{Disconnect();}catch(Exception){}
    ownerPid=0;ownerStart=0;port=0;target="";url="";handle=IntPtr.Zero;
    try{if(File.Exists(StatePath))File.Delete(StatePath);}catch(Exception){}
   }
  }
  public void Dispose(){lock(gate){Disconnect();handle=IntPtr.Zero;}}

  // 6.5.3：跨域 iframe —— Page.getFrameTree 枚举主 frame + 所有子 frame，逐帧 createIsolatedWorld 后 Runtime.evaluate。
  // 同源 __ds 遍历进不去 cross-origin frame；这里每个 frame 都能在隔离 world 里读自己的 document。
  // 返回每个 frame 的字符串结果（按 frame tree 顺序）；单个 frame 出错只跳过它，整条命令不可用返回空数组。
  // 6.5.3 终审 F3：整条探测加总预算（1.5 秒）——每条 CDP 命令用预算内剩余时间调 SendWait（不用 Call 的 12 秒），到点就停，
  //         不再让 Page.getFrameTree + 每帧 2 条命令长时间持 gate 卡住 UI。
  const int EvalAllFramesBudgetMs = 1500;
  public string[] EvalAllFrames(string expression) {
   lock (gate) {
    var values = new List<string>();
    var sw = Stopwatch.StartNew();
    try {
     int left = EvalAllFramesBudgetMs - (int)sw.ElapsedMilliseconds;
     if (left < 200) return new string[0];
     var tree = SendWait("Page.getFrameTree", new { }, left);
     object rootTree; if (!tree.TryGetValue("frameTree", out rootTree) || rootTree == null) return new string[0];
     var ids = new List<string>();
     var stack = new Stack<object>();
     stack.Push(rootTree);
     while (stack.Count > 0) {
      var ft = Obj(stack.Pop());
      var frame = Obj(ft["frame"]);
      string fid = Str(frame, "id");
      if (fid.Length > 0) ids.Add(fid);
      object children; if (ft.TryGetValue("childFrames", out children) && children is object[]) {
       foreach (object child in (object[])children) stack.Push(child);
      }
     }
     foreach (string frameId in ids) {
      left = EvalAllFramesBudgetMs - (int)sw.ElapsedMilliseconds;
      if (left < 200) break;
      try {
       var world = SendWait("Page.createIsolatedWorld", new { frameId = frameId, worldName = "pcs-frame", grantUniveralAccess = true }, left);
       int contextId = Int(world, "executionContextId");
       if (contextId <= 0) continue;
       left = EvalAllFramesBudgetMs - (int)sw.ElapsedMilliseconds;
       if (left < 200) break;
       var res = SendWait("Runtime.evaluate", new { expression = expression, contextId = contextId, returnByValue = true, awaitPromise = false }, left);
       object ex; if (res.TryGetValue("exceptionDetails", out ex)) continue;
       object result; if (!res.TryGetValue("result", out result)) continue;
       object value; if (Obj(result).TryGetValue("value", out value) && value != null) values.Add(Convert.ToString(value, CultureInfo.InvariantCulture));
      } catch (Exception) { }
     }
    } catch (Exception) { return new string[0]; }
    return values.ToArray();
   }
  }
 }
}
