using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace CoursePilot {
 public static class ExtraInput {
  static readonly object Sync=new object();
  public static string[] SupportedMethods { get { return new[]{"sendmessage","post_cursor","send_cursor","mouse_event","uia"}; } }
  public static bool IsSupported(string method){return Array.IndexOf(SupportedMethods,(method??"").ToLowerInvariant())>=0;}
  [StructLayout(LayoutKind.Sequential)] struct POINT {public int X,Y;public POINT(int x,int y){X=x;Y=y;}}
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flags);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern bool IsChild(IntPtr h,IntPtr child);
  [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref POINT p);
  [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h,ref POINT p);
  [DllImport("user32.dll")] static extern IntPtr ChildWindowFromPointEx(IntPtr h,POINT p,uint flags);
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll",SetLastError=true)] static extern bool SetCursorPos(int x,int y);
  [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool PostMessage(IntPtr h,uint msg,IntPtr wp,IntPtr lp);
  [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h,uint msg,IntPtr wp,IntPtr lp,uint flags,uint timeout,out UIntPtr result);
  [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint dx,uint dy,uint data,UIntPtr extra);
  [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
  sealed class DpiScope:IDisposable {IntPtr old;public DpiScope(){try{old=SetThreadDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}}public void Dispose(){if(old!=IntPtr.Zero)try{SetThreadDpiAwarenessContext(old);}catch(EntryPointNotFoundException){}}}
  static IntPtr Root(IntPtr h){IntPtr root=GetAncestor(h,2);return root==IntPtr.Zero?h:root;}
  static void Ready(IntPtr h,Point p){
   if(!Native.IsValid(h))throw new InvalidOperationException("课程窗口已关闭，请重新打开对应平台。");
   if(Native.IsMinimized(h)||!IsWindowVisible(h))throw new InvalidOperationException("课程窗口已最小化或隐藏，请还原后重试。");
   if(!IsWindowEnabled(h))throw new InvalidOperationException("课程窗口正在显示弹窗，请先处理弹窗后重试。");
   Size size=Native.GetClientSize(h);if(p.X<0||p.Y<0||p.X>=size.Width||p.Y>=size.Height)throw new InvalidOperationException("点击位置超出了课程画面，请重新标定点击位置。");
  }
  static POINT ScreenPoint(IntPtr h,Point point){var p=new POINT(point.X,point.Y);if(!ClientToScreen(h,ref p))throw new InvalidOperationException("窗口坐标换算失败，请重新打开对应平台。");return p;}
  static IntPtr Target(IntPtr h,POINT screen,out Point relative){
   IntPtr target=h;for(int i=0;i<32;i++){POINT p=screen;if(!ScreenToClient(target,ref p))throw new InvalidOperationException("无法定位浏览器输入区域，请重新打开平台。");IntPtr next=ChildWindowFromPointEx(target,p,7);if(next==IntPtr.Zero||next==target||!IsChild(h,next))break;target=next;}
   POINT q=screen;if(!ScreenToClient(target,ref q))throw new InvalidOperationException("无法读取控件坐标，请重试。");relative=new Point(q.X,q.Y);return target;
  }
  static IntPtr Pack(Point p){return new IntPtr(unchecked((int)((uint)(ushort)p.X|((uint)(ushort)p.Y<<16))));}
  static void Message(IntPtr target,uint message,IntPtr wp,IntPtr lp,bool synchronous){
   if(synchronous){UIntPtr result;if(SendMessageTimeout(target,message,wp,lp,0x22,1200,out result)==IntPtr.Zero)throw new InvalidOperationException("浏览器没有及时接受 SendMessage 输入，或权限不同（代码 "+Marshal.GetLastWin32Error()+"）。本次未重试，请选择 PostMessage 或前台输入。");}
   else if(!PostMessage(target,message,wp,lp))throw new InvalidOperationException("Windows 拒绝了 PostMessage 输入（代码 "+Marshal.GetLastWin32Error()+"）。请让软件与浏览器使用相同权限，或改用前台输入。");
  }
  static void RequireForegroundPoint(IntPtr h,POINT screen){if(Root(GetForegroundWindow())!=Root(h)||Root(WindowFromPoint(screen))!=Root(h))throw new InvalidOperationException("点击位置被其他窗口遮挡或焦点已改变，已取消输入。请将课程窗口置于前台后重试。");}
  static void Invoke(IntPtr h,POINT screen){
   RequireForegroundPoint(h,screen);
   AutomationElement element=AutomationElement.FromPoint(new System.Windows.Point(screen.X,screen.Y));if(element==null)throw new InvalidOperationException("该位置没有可访问性控件，请改用消息或前台点击。");
   uint pid;GetWindowThreadProcessId(h,out pid);if(element.Current.ProcessId!=(int)pid)throw new InvalidOperationException("该位置的控件不属于课程窗口，已取消点击。请移开遮挡窗口。");
   AutomationElement root=AutomationElement.FromHandle(Root(h)),current=element;bool belongs=false;for(int i=0;current!=null&&i<64;i++){if(Automation.Compare(root,current)){belongs=true;break;}current=TreeWalker.RawViewWalker.GetParent(current);}
   if(!belongs)throw new InvalidOperationException("无法确认可访问性控件属于课程窗口，请改用消息点击。");
   object pattern;if(!element.Current.IsEnabled||!element.TryGetCurrentPattern(InvokePattern.Pattern,out pattern))throw new InvalidOperationException("这个页面控件不支持 UI Automation Invoke。请选择 SendInput、PostMessage 或浏览器点击；未执行替代点击。");
   ((InvokePattern)pattern).Invoke();
  }
  public static void Click(IntPtr hwnd,Point point,string method){
   method=(method??"").ToLowerInvariant();if(!IsSupported(method))throw new ArgumentException("未知点击方式："+method+"。请重新选择点击方案。");
   lock(Sync)using(new DpiScope()){
    Ready(hwnd,point);bool move=method=="post_cursor"||method=="send_cursor"||method=="mouse_event";bool foreground=move||method=="uia";if(foreground)Native.Activate(hwnd);
    POINT screen=ScreenPoint(hwnd,point),original=new POINT();bool moved=false;
    try{
     if(foreground)RequireForegroundPoint(hwnd,screen);
     if(move){if(!GetCursorPos(out original)||!SetCursorPos(screen.X,screen.Y))throw new InvalidOperationException("鼠标无法移动，请确认桌面未锁屏，并把课程窗口放在当前屏幕内。");moved=true;Thread.Sleep(60);RequireForegroundPoint(hwnd,screen);}
     if(method=="uia"){Invoke(hwnd,screen);return;}
     if(method=="mouse_event"){mouse_event(2,0,0,0,UIntPtr.Zero);try{Thread.Sleep(50);}finally{mouse_event(4,0,0,0,UIntPtr.Zero);}return;}
     Point local;IntPtr target=Target(hwnd,screen,out local);bool synchronous=method=="sendmessage"||method=="send_cursor";
     Message(target,0x200,IntPtr.Zero,Pack(local),synchronous);
     try{Message(target,0x201,new IntPtr(1),Pack(local),synchronous);Thread.Sleep(50);Message(target,0x202,IntPtr.Zero,Pack(local),synchronous);}
     catch{if(Native.IsValid(target))PostMessage(target,0x202,IntPtr.Zero,Pack(local));throw;}
    }catch(ElementNotAvailableException){throw new InvalidOperationException("页面控件在点击前发生变化，请重新识别当前页面。");}
    finally{if(moved){POINT now;if(GetCursorPos(out now)&&Math.Abs(now.X-screen.X)<=2&&Math.Abs(now.Y-screen.Y)<=2)SetCursorPos(original.X,original.Y);}}
   }
  }
 }
}
