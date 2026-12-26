using System;
using System.Drawing;
using System.Threading;
namespace CoursePilot {
 public static class Interaction {
  public static void Validate(InputMethod input,CaptureMethod capture){if((input==InputMethod.BrowserCdp)!=(capture==CaptureMethod.BrowserCdp))throw new InvalidOperationException("浏览器截图需要配合浏览器点击；Windows 截图需要配合 Windows 输入方式。请在设置中选择对应组合，避免坐标错位。");}
  static BrowserHost Browser(IntPtr hwnd){var b=BrowserHost.Current;if(b==null||!b.IsConnected)throw new InvalidOperationException("专用浏览器连接已失效，请点击「打开课程」重新连接。");return b;}
  public static Bitmap Capture(IntPtr hwnd,CaptureMethod method){if(method==CaptureMethod.BrowserCdp)return Browser(hwnd).Capture();return Native.Capture(hwnd,method);}
  public static Size Size(IntPtr hwnd,CaptureMethod method){return method==CaptureMethod.BrowserCdp?Browser(hwnd).ViewportSize:Native.GetClientSize(hwnd);}
  public static void Click(IntPtr hwnd,Point point,InputMethod method){switch(method){case InputMethod.BrowserCdp:Browser(hwnd).Click(point);break;case InputMethod.SendMessage:ExtraInput.Click(hwnd,point,"sendmessage");break;case InputMethod.PostMessageCursor:ExtraInput.Click(hwnd,point,"post_cursor");break;case InputMethod.SendMessageCursor:ExtraInput.Click(hwnd,point,"send_cursor");break;case InputMethod.MouseEvent:ExtraInput.Click(hwnd,point,"mouse_event");break;case InputMethod.UIAutomation:ExtraInput.Click(hwnd,point,"uia");break;default:Native.Click(hwnd,point,method);break;}}
  public static void Scroll(IntPtr hwnd,Point point,int delta,InputMethod method){if(method==InputMethod.BrowserCdp){Browser(hwnd).Scroll(point,delta);return;}Native.Scroll(hwnd,point,delta,method==InputMethod.SendInput||method==InputMethod.MouseEvent?InputMethod.SendInput:InputMethod.PostMessage);}
  public static void KeyChord(IntPtr hwnd,string key,InputMethod method){if(method==InputMethod.BrowserCdp){Browser(hwnd).KeyChord(key);return;}Native.KeyChord(hwnd,key,method==InputMethod.SendInput||method==InputMethod.MouseEvent?InputMethod.SendInput:InputMethod.PostMessage);}
  public static void TypeText(IntPtr hwnd,string text,InputMethod method,CancellationToken ct){ct.ThrowIfCancellationRequested();if(method==InputMethod.BrowserCdp){Browser(hwnd).TypeText(text);return;}Native.TypeText(hwnd,text,InputMethod.SendInput,ct);}
  public static MatchResult FindDocument(IntPtr hwnd,string method,string query,CaptureMethod capture){if(capture!=CaptureMethod.BrowserCdp)throw new InvalidOperationException("网页文字和 CSS 识别只适用于专用浏览器截图，请在设置中切换。");if(string.IsNullOrWhiteSpace(query))throw new InvalidOperationException("请填写要寻找的网页文字或 CSS 选择器。");Rectangle r=method=="text"?Browser(hwnd).FindByText(query):Browser(hwnd).FindBySelector(query);return new MatchResult{Found=!r.IsEmpty,Bounds=r,Score=r.IsEmpty?0:1};}
 }
 public sealed class PlatformEntry {
  public string Name;public string Url;public override string ToString(){return Name;}
  public static PlatformEntry[] All(){return new[]{new PlatformEntry{Name="超星学习通",Url="https://passport2.chaoxing.com/login"}};}
 }
}
