using System;
using System.Drawing;
using CoursePilot;

namespace Pcs {
 // UI 只依赖这个接口；真实实现包 Core 的 BrowserHost / Interaction，测试用 FakeHost。
 // 截图/点击都带“方式”参数：与设置页里的下拉一致，走 Core 已有的 CDP / PrintWindow / Screen / SendInput / PostMessage / UIA。
 public interface IHost {
  bool IsConnected { get; }
  Size Viewport { get; }
  IntPtr Handle { get; }
  Bitmap Capture();
  Bitmap Capture(string captureMode);
  // 5.4.0：新流程专用（CDP clip 截图 / 不 Prepare 的 CDP 点击，不受 1280×800 视口限制）
  Bitmap CaptureRegion(double x, double y, double width, double height, double scale);
  void ClickAt(int x, int y);
  Size SizeOf(string captureMode);
  void Open(string url);
  string Eval(string expression);
  void Click(int x, int y);
  void Click(int x, int y, string inputMode);
  // 网页内定位：文字（精确包含）或 CSS 选择器，返回视口坐标；找不到返回空矩形
  Rectangle FindText(string text);
  Rectangle FindCss(string selector);
  void Activate();
  void Close();
  // 5.19.0：网页通道的 Ctrl+V / 回车 走 IHost（原来 AnswerViewModel 直接摸 BrowserHost.Current）
  void KeyChord(string chord);
 }

 public sealed class BrowserHostAdapter : IHost {
  public bool IsConnected { get { return BrowserHost.Current.IsConnected && BrowserHost.Current.Handle != IntPtr.Zero; } }
  public Size Viewport { get { return BrowserHost.Current.ViewportSize; } }
  public IntPtr Handle { get { return BrowserHost.Current.Handle; } }

  public Bitmap Capture() { return BrowserHost.Current.Capture(); }
  public Bitmap Capture(string captureMode) {
   CaptureMethod method = Options.Capture(captureMode);
   if (method == CaptureMethod.BrowserCdp) return BrowserHost.Current.Capture();
   if (!IsConnected) throw new InvalidOperationException("课程窗口没有连接，请先点「打开课程」。");
   return Interaction.Capture(Handle, method);
  }
  public Bitmap CaptureRegion(double x, double y, double width, double height, double scale) { return BrowserHost.Current.CaptureClip(x, y, width, height, scale); }
  public void ClickAt(int x, int y) { BrowserHost.Current.ClickAt(x, y); }
  public Size SizeOf(string captureMode) {
   CaptureMethod method = Options.Capture(captureMode);
   if (method == CaptureMethod.BrowserCdp) return BrowserHost.Current.ViewportSize;
   if (!IsConnected) return Size.Empty;
   return Interaction.Size(Handle, method);
  }
  public void Open(string url) { BrowserHost.Current.Open(url, 1280, 800); }
  public string Eval(string expression) { return BrowserHost.Current.EvalText(expression); }
  public void Click(int x, int y) { BrowserHost.Current.Click(new System.Drawing.Point(x, y)); }
  public Rectangle FindText(string text) {
   if (!IsConnected) throw new InvalidOperationException("课程窗口没有连接，请先点「打开课程」。");
   return BrowserHost.Current.FindByText(text);
  }
  public Rectangle FindCss(string selector) {
   if (!IsConnected) throw new InvalidOperationException("课程窗口没有连接，请先点「打开课程」。");
   return BrowserHost.Current.FindBySelector(selector);
  }
  public void Click(int x, int y, string inputMode) {
   InputMethod method = Options.Input(inputMode);
   if (method == InputMethod.BrowserCdp) { BrowserHost.Current.Click(new Point(x, y)); return; }
   if (!IsConnected) throw new InvalidOperationException("课程窗口没有连接，请先点「打开课程」。");
   Interaction.Click(Handle, new Point(x, y), method);
  }
  public void Activate() {
   try { if (Handle != IntPtr.Zero) Native.Activate(Handle); } catch (Exception) { }
  }
  public void Close() { BrowserHost.Current.ShutdownDedicated(); }
  public void KeyChord(string chord) { BrowserHost.Current.KeyChord(chord); }
 }

 public sealed class FakeHost : IHost, IDisposable {
  public bool Connected;
  public bool Fast = true;
  public Size Size = new Size(1280, 800);
  public string OpenedUrl = "";
  public string FailWith = null;
  public int ActivateCount;
  public int LastClickX, LastClickY;
  public int ClickCount;
  public bool BlankCapture;
  public string LastClickMode = "";
  public string LastCaptureMode = "";
  public bool IsConnected { get { return Connected; } }
  public Size Viewport { get { return Size; } }
  public IntPtr Handle { get { return Connected ? new IntPtr(1) : IntPtr.Zero; } }
  public void Open(string url) { if (FailWith != null) throw new InvalidOperationException(FailWith); OpenedUrl = url; Connected = true; }
  public string EvalResult = "fake-eval";
  public Func<string, string> EvalHook;
  public string Eval(string expression) { return EvalHook != null ? EvalHook(expression) : EvalResult; }
  public void Click(int x, int y) { Click(x, y, "浏览器（CDP）"); }
  public void Click(int x, int y, string inputMode) { LastClickX = x; LastClickY = y; LastClickMode = inputMode ?? ""; ClickCount++; }
  public Rectangle FindResult = Rectangle.Empty;
  public string LastFindQuery = "";
  public Rectangle FindText(string text) { LastFindQuery = "text:" + text; return FindResult; }
  public Rectangle FindCss(string selector) { LastFindQuery = "css:" + selector; return FindResult; }
  public void Activate() { ActivateCount++; }
  public void Close() { Connected = false; }
  public void KeyChord(string chord) { }
  public void Dispose() { Connected = false; }
  public Bitmap CaptureRegion(double x, double y, double width, double height, double scale) { return Capture(null); }
  public void ClickAt(int x, int y) { Click(x, y, "CDP-any"); }
  public Bitmap Capture() { return Capture(null); }
  public Size SizeOf(string captureMode) { return Size; }
  public Bitmap Capture(string captureMode) {
   LastCaptureMode = captureMode ?? "";
   var bmp = new Bitmap(Size.Width, Size.Height);
   using (var g = Graphics.FromImage(bmp)) {
    g.Clear(Color.White);
    if (!BlankCapture) using (var brush = new SolidBrush(Color.FromArgb(0, 120, 212))) g.FillRectangle(brush, 540, 330, 200, 56);
    using (var brush = new SolidBrush(Color.FromArgb(33, 33, 33))) {
     g.DrawString("课程画面（测试）", AppTheme.Body, brush, 40, 40);
     if (!string.IsNullOrEmpty(captureMode)) g.DrawString("截图方式：" + captureMode, AppTheme.Small, brush, 40, 80);
    }
   }
   return bmp;
  }
 }
}
