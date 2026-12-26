using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CoursePilot {
 // Independently implemented Win32 adapter. No MAA binary or source is bundled here.
 public static class Native {
  static readonly object InputSync = new object();
  static int printActive;
  delegate bool EnumWindowProc(IntPtr hwnd, IntPtr state);
  [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left,Top,Right,Bottom; public Rectangle Rectangle { get { return Rectangle.FromLTRB(Left,Top,Right,Bottom); } } }
  [StructLayout(LayoutKind.Sequential)] struct POINT { public int X,Y; public POINT(int x,int y){X=x;Y=y;} }
  [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public UIntPtr wParam; public IntPtr lParam; public uint time; public POINT point; public uint privateValue; }
  [StructLayout(LayoutKind.Sequential)] struct GUITHREADINFO { public uint cbSize,flags; public IntPtr hwndActive,hwndFocus,hwndCapture,hwndMenuOwner,hwndMoveSize,hwndCaret; public RECT rcCaret; }
  [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx,dy; public uint mouseData,dwFlags,time; public UIntPtr dwExtraInfo; }
  [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk,wScan; public uint dwFlags,time; public UIntPtr dwExtraInfo; }
  [StructLayout(LayoutKind.Explicit)] struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mouse; [FieldOffset(0)] public KEYBDINPUT keyboard; }
  [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public INPUTUNION data; }
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowProc proc,IntPtr state);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
  [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
  [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out RECT r);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out RECT r);
  [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref POINT p);
  [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h,ref POINT p);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
  [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flags);
  [DllImport("user32.dll")] static extern IntPtr ChildWindowFromPointEx(IntPtr h,POINT p,uint flags);
  [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent,IntPtr child);
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll",SetLastError=true)] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
  [DllImport("user32.dll",SetLastError=true)] static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll",SetLastError=true)] static extern bool AttachThreadInput(uint from,uint to,bool attach);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool PeekMessage(out MSG message,IntPtr window,uint min,uint max,uint remove);
  [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
  [DllImport("user32.dll",SetLastError=true)] static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
  [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool PostMessage(IntPtr h,uint msg,IntPtr wp,IntPtr lp);
  [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,INPUT[] inputs,int cbSize);
  [DllImport("user32.dll")] static extern uint MapVirtualKey(uint key,uint mapType);
  [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
  [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint id,ref GUITHREADINFO info);
  [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
  [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p,uint flags);
  [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h,uint flags);
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,uint attribute,out int value,int size);
  [DllImport("kernel32.dll",SetLastError=true)] static extern uint SetThreadExecutionState(uint flags);

  sealed class DpiScope:IDisposable {
   IntPtr old;
   public DpiScope(){try{old=SetThreadDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}catch(DllNotFoundException){}}
   public void Dispose(){if(old!=IntPtr.Zero)try{SetThreadDpiAwarenessContext(old);}catch(EntryPointNotFoundException){}}
  }
  static IntPtr Root(IntPtr h){IntPtr r=GetAncestor(h,2);return r==IntPtr.Zero?h:r;}
  static uint Dpi(IntPtr h){try{return GetDpiForWindow(h);}catch(EntryPointNotFoundException){return 96;}}
  static bool Cloaked(IntPtr h){try{int v;return DwmGetWindowAttribute(h,14,out v,4)==0&&v!=0;}catch(DllNotFoundException){return false;}}
  static void Require(IntPtr h){if(h==IntPtr.Zero||!IsWindow(h))throw new InvalidOperationException("目标窗口已关闭或选择失效。请刷新窗口列表并重新选择课程窗口。");}
  static void Ready(IntPtr h){Require(h);if(IsIconic(h))throw new InvalidOperationException("目标窗口已最小化，无法可靠读取或点击。请先还原窗口，再继续任务。");if(!IsWindowVisible(h)||Cloaked(h))throw new InvalidOperationException("目标窗口当前不可见或位于其他虚拟桌面。请显示该窗口并切回它所在的桌面。");}
  static Size ClientSize(IntPtr h){RECT r;if(!GetClientRect(h,out r)||r.Right<=0||r.Bottom<=0||r.Right>16384||r.Bottom>16384||(long)r.Right*r.Bottom>40000000)throw new InvalidOperationException("目标窗口大小无效或过大。请还原窗口并使用普通桌面分辨率，然后重新截图。");return new Size(r.Right,r.Bottom);}
  public static bool IsValid(IntPtr h){return h!=IntPtr.Zero&&IsWindow(h);}
  public static bool IsMinimized(IntPtr h){return IsValid(h)&&IsIconic(h);}
  public static Size GetClientSize(IntPtr h){using(new DpiScope()){Require(h);return ClientSize(h);}}
  public static List<WindowInfo> ListWindows(){
   var windows=new List<WindowInfo>();uint self=(uint)Process.GetCurrentProcess().Id;
   using(new DpiScope())EnumWindows(delegate(IntPtr h,IntPtr state){
    if(!IsWindowVisible(h)||Cloaked(h))return true;int n=GetWindowTextLength(h);if(n<1)return true;
    uint pid;GetWindowThreadProcessId(h,out pid);if(pid==self)return true;
    RECT r;if(!GetWindowRect(h,out r)||r.Right-r.Left<100||r.Bottom-r.Top<60)return true;
    var title=new StringBuilder(Math.Min(32768,n+1));GetWindowText(h,title,title.Capacity);
    windows.Add(new WindowInfo{Handle=h,Title=title.ToString(),ProcessId=(int)pid});return true;
   },IntPtr.Zero);
   return windows;
  }
  static POINT ScreenPoint(IntPtr h,Point p){POINT q=new POINT(p.X,p.Y);if(!ClientToScreen(h,ref q))throw new InvalidOperationException("无法换算窗口坐标。窗口可能正在关闭，请重新选择窗口。");return q;}
  static void ValidatePoint(IntPtr h,Point p){Size s=ClientSize(h);if(p.X<0||p.Y<0||p.X>=s.Width||p.Y>=s.Height)throw new InvalidOperationException("点击位置超出了课程窗口。请按当前窗口大小重新标记位置，或重新截图校准。");}
  static IntPtr ExactChild(IntPtr h,Point p,out Point childPoint){
   POINT screen=ScreenPoint(h,p);IntPtr current=h;
   for(int i=0;i<32;i++){POINT q=screen;if(!ScreenToClient(current,ref q))break;IntPtr next=ChildWindowFromPointEx(current,q,7);if(next==IntPtr.Zero||next==current||!IsChild(h,next))break;current=next;}
   POINT result=screen;if(!ScreenToClient(current,ref result))throw new InvalidOperationException("无法定位窗口内的浏览器控件。请切换为前台 SendInput，再测试点击。");
   childPoint=new Point(result.X,result.Y);return current;
  }
  static IntPtr PackPoint(Point p){return new IntPtr(unchecked((int)((uint)(ushort)p.X|((uint)(ushort)p.Y<<16))));}
  static void Post(IntPtr h,uint msg,IntPtr wp,IntPtr lp){if(!PostMessage(h,msg,wp,lp))throw new InvalidOperationException("Windows 拒绝了窗口消息（代码 "+Marshal.GetLastWin32Error()+"）。请让浏览器和本软件以相同权限运行，或切换为前台 SendInput。");}
  static void RequireUncovered(IntPtr h,Rectangle client){
   Rectangle desktop=new Rectangle(GetSystemMetrics(76),GetSystemMetrics(77),GetSystemMetrics(78),GetSystemMetrics(79));if(!desktop.Contains(client))throw new InvalidOperationException("课程窗口有一部分在屏幕外，前台截图会缺失。请把整个窗口移回屏幕内，或切换为 PrintWindow。");
   IntPtr root=Root(h);bool covered=false;bool reached=false;
   EnumWindows(delegate(IntPtr other,IntPtr state){
    if(other==root){reached=true;return false;}if(!IsWindowVisible(other)||IsIconic(other)||Cloaked(other))return true;
    RECT rect;if(GetWindowRect(other,out rect)&&rect.Rectangle.IntersectsWith(client)){covered=true;return false;}return true;
   },IntPtr.Zero);
   if(covered||!reached)throw new InvalidOperationException("课程窗口被其他窗口遮挡。请将它置于前台并移开遮挡窗口，或改用 PrintWindow 后台截图。");
  }
  static Bitmap CaptureScreen(IntPtr h){
   lock(InputSync)using(new DpiScope()){
    Ready(h);Size s=ClientSize(h);POINT top=ScreenPoint(h,Point.Empty);var area=new Rectangle(top.X,top.Y,s.Width,s.Height);RequireUncovered(h,area);
    var bmp=new Bitmap(s.Width,s.Height,PixelFormat.Format24bppRgb);
    try{using(Graphics g=Graphics.FromImage(bmp))g.CopyFromScreen(top.X,top.Y,0,0,s,CopyPixelOperation.SourceCopy);return bmp;}catch{bmp.Dispose();throw;}
   }
  }
  static Bitmap CapturePrint(IntPtr h){
   if(Interlocked.CompareExchange(ref printActive,1,0)!=0)throw new InvalidOperationException("上一张后台截图仍在等待浏览器响应。请稍后重试；若持续发生，请改用前台截图并保持窗口可见。");
   var gate=new object();var done=new ManualResetEvent(false);Bitmap result=null;Exception failure=null;bool abandoned=false;bool completed=false;
   var worker=new Thread(delegate(){
    Bitmap b=null;
    try{using(new DpiScope()){
      Ready(h);Size size=ClientSize(h);b=new Bitmap(size.Width,size.Height,PixelFormat.Format24bppRgb);
      using(Graphics g=Graphics.FromImage(b)){g.Clear(Color.Black);IntPtr dc=g.GetHdc();try{if(!PrintWindow(h,dc,3))throw new InvalidOperationException("浏览器没有提供后台画面。请将截图方式改为前台截图，保持课程窗口可见。");}finally{g.ReleaseHdc(dc);}}
      if(IsBlank(b))throw new InvalidOperationException("后台截图为空白或黑屏。浏览器可能停止绘制或不支持 PrintWindow；请还原窗口、等待页面加载，或切换为前台截图。");
    }
    
    }catch(Exception ex){failure=ex;}finally{Interlocked.Exchange(ref printActive,0);lock(gate){completed=true;if(abandoned){if(b!=null)b.Dispose();done.Dispose();}else{if(failure!=null){if(b!=null)b.Dispose();}else result=b;done.Set();}}}
   });worker.IsBackground=true;worker.Name="CoursePilot-Capture";
   try{worker.Start();}catch{Interlocked.Exchange(ref printActive,0);done.Dispose();throw;}
   bool signaled=done.WaitOne(3500);
   lock(gate){if(!signaled&&!completed){abandoned=true;throw new InvalidOperationException("浏览器超过 3.5 秒没有返回截图。请等待页面恢复，或切换为前台截图；本次任务不会继续点击。");}done.Dispose();if(failure!=null)throw failure;return result;}
  }
  public static Bitmap Capture(IntPtr h,CaptureMethod method){Require(h);return method==CaptureMethod.Screen?CaptureScreen(h):CapturePrint(h);}
  public static bool IsBlank(Bitmap image){
   double sum=0,squares=0;int count=0,min=255,max=0;
   for(int y=0;y<image.Height;y+=Math.Max(1,image.Height/47))for(int x=0;x<image.Width;x+=Math.Max(1,image.Width/61)){Color c=image.GetPixel(x,y);int v=(c.R*77+c.G*150+c.B*29)>>8;sum+=v;squares+=(double)v*v;min=Math.Min(min,v);max=Math.Max(max,v);count++;}
   return count==0||max-min<3||(squares/count-(sum/count)*(sum/count)<1.2);
  }
  public static void Activate(IntPtr h){
   lock(InputSync)using(new DpiScope()){
    Ready(h);IntPtr root=Root(h);if(Root(GetForegroundWindow())==root)return;
    SetForegroundWindow(root);Thread.Sleep(80);
    if(Root(GetForegroundWindow())!=root){
     // Worker threads do not own the target's input queue. Temporarily attach
     // the queues for activation only; always detach and verify the real foreground.
     MSG ignored;PeekMessage(out ignored,IntPtr.Zero,0,0,0);
     uint unused,current=GetCurrentThreadId();uint foreground=GetWindowThreadProcessId(GetForegroundWindow(),out unused),target=GetWindowThreadProcessId(root,out unused);
     bool foregroundAttached=false,targetAttached=false;
     try{
      if(foreground!=0&&foreground!=current)foregroundAttached=AttachThreadInput(current,foreground,true);
      if(target!=0&&target!=current&&target!=foreground)targetAttached=AttachThreadInput(current,target,true);
      SetForegroundWindow(root);
     }finally{
      if(targetAttached)AttachThreadInput(current,target,false);
      if(foregroundAttached)AttachThreadInput(current,foreground,false);
     }
    }
    for(int i=0;i<8&&Root(GetForegroundWindow())!=root;i++)Thread.Sleep(40);
    if(Root(GetForegroundWindow())!=root)throw new InvalidOperationException("Windows 暂未允许切换到课程窗口。请手动点击该窗口，再继续；前台输入必须在正确窗口获得焦点后执行。");
   }
  }
  static void WithPosition(IntPtr h,Point p,InputMethod method,Action action){
   if(method!=InputMethod.PostMessageWindowPos){action();return;}
   IntPtr top=Root(h);if(IsZoomed(top))throw new InvalidOperationException("WindowPos 输入不移动最大化窗口。请先还原窗口，或切换为普通 PostMessage / 前台 SendInput。");
   RECT original;if(!GetWindowRect(top,out original))throw new InvalidOperationException("无法读取窗口位置。请重新选择窗口。");
   POINT cursor;if(!GetCursorPos(out cursor))throw new InvalidOperationException("无法读取鼠标位置。请确认桌面未锁屏。");
   POINT at=ScreenPoint(h,p);IntPtr monitor=MonitorFromWindow(top,2);
   if(MonitorFromPoint(cursor,2)!=monitor)throw new InvalidOperationException("鼠标与课程窗口不在同一显示器。WindowPos 可能引起缩放变化；请把鼠标移到课程窗口所在屏幕，或使用普通 PostMessage。");
   int newX=original.Left+cursor.X-at.X,newY=original.Top+cursor.Y-at.Y;Size before=ClientSize(h);uint dpi=Dpi(h);bool moved=false;
   try{
    if(!SetWindowPos(top,IntPtr.Zero,newX,newY,0,0,0x0015))throw new InvalidOperationException("无法临时移动课程窗口。请使用普通 PostMessage，或前台 SendInput。");moved=true;Thread.Sleep(45);
    if(ClientSize(h)!=before||Dpi(h)!=dpi)throw new InvalidOperationException("移动窗口后显示缩放发生变化，已停止点击并恢复位置。请改用普通 PostMessage 或前台 SendInput。");
    action();Thread.Sleep(70);
   }finally{if(moved&&IsWindow(top)){if(!SetWindowPos(top,IntPtr.Zero,original.Left,original.Top,original.Right-original.Left,original.Bottom-original.Top,0x0014))throw new InvalidOperationException("操作结束后未能恢复窗口位置。请手动还原窗口，并改用普通 PostMessage。");}}
  }
  static void RequireForegroundPoint(IntPtr h,POINT point){if(Root(GetForegroundWindow())!=Root(h)||Root(WindowFromPoint(point))!=Root(h))throw new InvalidOperationException("点击位置被其他窗口遮挡或前台焦点已改变，已取消输入。请将课程窗口置于前台并移开遮挡窗口。");}
  static void Inject(INPUT[] data){if(SendInput((uint)data.Length,data,Marshal.SizeOf(typeof(INPUT)))!=data.Length)throw new InvalidOperationException("Windows 未接受前台输入。请确认窗口仍在前台、桌面未锁屏，且浏览器和本软件具有相同权限。");}
  static INPUT Mouse(uint flags,uint data,int x,int y){return new INPUT{type=0,data=new INPUTUNION{mouse=new MOUSEINPUT{dx=x,dy=y,mouseData=data,dwFlags=flags}}};}
  static INPUT Key(ushort vk,ushort scan,uint flags){return new INPUT{type=1,data=new INPUTUNION{keyboard=new KEYBDINPUT{wVk=vk,wScan=scan,dwFlags=flags}}};}
  static void MouseMove(POINT p){int left=GetSystemMetrics(76),top=GetSystemMetrics(77),width=GetSystemMetrics(78),height=GetSystemMetrics(79);if(width<2||height<2)throw new InvalidOperationException("无法读取桌面尺寸，请重新登录 Windows 后重试。");int x=(int)Math.Round((p.X-left)*65535.0/(width-1)),y=(int)Math.Round((p.Y-top)*65535.0/(height-1));Inject(new[]{Mouse(0xC001,0,x,y)});Thread.Sleep(50);}
  public static void Click(IntPtr h,Point p,InputMethod method){
   lock(InputSync)using(new DpiScope()){Ready(h);ValidatePoint(h,p);
    WithPosition(h,p,method,delegate(){
     if(method==InputMethod.SendInput){Activate(h);POINT screen=ScreenPoint(h,p);RequireForegroundPoint(h,screen);MouseMove(screen);RequireForegroundPoint(h,screen);Inject(new[]{Mouse(2,0,0,0)});try{Thread.Sleep(50);}finally{Inject(new[]{Mouse(4,0,0,0)});}return;}
     Point child;IntPtr target=ExactChild(h,p,out child);Post(target,0x200,IntPtr.Zero,PackPoint(child));Post(target,0x201,new IntPtr(1),PackPoint(child));try{Thread.Sleep(55);}finally{if(IsWindow(target))Post(target,0x202,IntPtr.Zero,PackPoint(child));}
    });
   }
  }
  public static void Scroll(IntPtr h,Point p,int delta,InputMethod method){
   lock(InputSync)using(new DpiScope()){Ready(h);ValidatePoint(h,p);if(delta==0)return;if(delta<-32768||delta>32767)throw new ArgumentOutOfRangeException("delta","单次滚动量须位于 -32768 到 32767 之间。");
    WithPosition(h,p,method,delegate(){POINT screen=ScreenPoint(h,p);
     if(method==InputMethod.SendInput){Activate(h);screen=ScreenPoint(h,p);RequireForegroundPoint(h,screen);MouseMove(screen);RequireForegroundPoint(h,screen);Inject(new[]{Mouse(0x0800,unchecked((uint)delta),0,0)});return;}
     Point child;IntPtr target=ExactChild(h,p,out child);Post(target,0x200,IntPtr.Zero,PackPoint(child));Post(target,0x20A,new IntPtr(unchecked((int)((uint)(ushort)delta<<16))),PackPoint(new Point(screen.X,screen.Y)));
    });
   }
  }
  static IntPtr KeyboardTarget(IntPtr h){uint pid;uint tid=GetWindowThreadProcessId(h,out pid);var info=new GUITHREADINFO{cbSize=(uint)Marshal.SizeOf(typeof(GUITHREADINFO))};if(GetGUIThreadInfo(tid,ref info)&&info.hwndFocus!=IntPtr.Zero&&(info.hwndFocus==h||IsChild(h,info.hwndFocus)))return info.hwndFocus;return h;}
  public static void TypeText(IntPtr h,string text,InputMethod method){TypeText(h,text,method,CancellationToken.None);}
  public static void TypeText(IntPtr h,string text,InputMethod method,CancellationToken token){
   if(text==null)text="";if(text.Length>100000)throw new InvalidOperationException("单次输入内容过长，请缩短到 10 万字以内。");
   lock(InputSync)using(new DpiScope()){Ready(h);
    if(method==InputMethod.SendInput){Activate(h);foreach(char c in text){token.ThrowIfCancellationRequested();if(Root(GetForegroundWindow())!=Root(h))throw new InvalidOperationException("输入时前台窗口发生变化，已停止。请回到目标输入框再重试。");Inject(new[]{Key(0,c,4),Key(0,c,6)});}return;}
    IntPtr target=KeyboardTarget(h);foreach(char c in text){token.ThrowIfCancellationRequested();Post(target,0x102,new IntPtr(c),new IntPtr(1));Thread.Sleep(2);}
   }
  }
  public static void KeyChord(IntPtr h,string chord,InputMethod method){
   string key=(chord??"").Trim().ToUpperInvariant();bool ctrl=key.StartsWith("CTRL+");if(ctrl)key=key.Substring(5);ushort vk;
   switch(key){case "V":vk=0x56;break;case "C":vk=0x43;break;case "A":vk=0x41;break;case "ENTER":vk=13;break;case "SPACE":vk=32;break;case "ESC":case "ESCAPE":vk=27;break;case "TAB":vk=9;break;default:throw new InvalidOperationException("暂不支持这个快捷键。可使用 CTRL+V、CTRL+C、CTRL+A、ENTER、SPACE、ESC 或 TAB。");}
   lock(InputSync)using(new DpiScope()){Ready(h);
    if(method==InputMethod.SendInput){Activate(h);if(ctrl)Inject(new[]{Key(17,0,0)});try{Inject(new[]{Key(vk,0,0)});try{Thread.Sleep(35);}finally{Inject(new[]{Key(vk,0,2)});}}finally{if(ctrl)Inject(new[]{Key(17,0,2)});}return;}
    if(ctrl)throw new InvalidOperationException("浏览器的 Ctrl 快捷键需要真实键盘状态。请在连接设置中选择前台 SendInput，再执行复制、粘贴或全选。");
    IntPtr target=KeyboardTarget(h);int lp=1|((int)MapVirtualKey(vk,0)<<16);Post(target,0x100,new IntPtr(vk),new IntPtr(lp));Thread.Sleep(35);Post(target,0x101,new IntPtr(vk),new IntPtr(unchecked(lp|((int)0xC0000000))));
   }
  }
  // This affects only this calling thread's temporary power request, never the system power plan.
  public static void KeepAwake(bool enabled){uint flags=enabled?0x80000003u:0x80000000u;if(SetThreadExecutionState(flags)==0)throw new InvalidOperationException("Windows 未能设置临时防休眠。请保持设备通电并在运行时观察电脑是否进入休眠。");}
 }
}

