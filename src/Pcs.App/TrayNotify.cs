using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace Pcs {
 // 6.6.0：右下角托盘气泡通知（纯提示，点它不打开窗口：不注册 BalloonTipClicked / Click，也不显示任何窗口）。
 // 独立 STA 消息循环线程 + 全进程唯一的 NotifyIcon：任意线程都可调用 Show（包括后台线程），不依赖 UI 线程；
 // Show 只把参数投递到那个线程执行，调用多少次都复用同一个托盘图标和同一个线程，不会越调越多。
 public static class TrayNotify {
  const int BalloonMs = 6000;
  const int TitleMax = 63;   // NotifyIcon.BalloonTipTitle 上限
  const int TextMax = 255;   // NotifyIcon.BalloonTipText 上限（超长 .NET 会抛 ArgumentException）

  sealed class Runner {
   public readonly ApplicationContext Context = new ApplicationContext();
   public Control Invoker;
   public NotifyIcon Icon;

   public void Balloon(string title, string text) {
    if (SuppressBalloonForTest) { Interlocked.Increment(ref delivered); return; }
    if (Icon == null) return;
    Icon.BalloonTipTitle = title;
    Icon.BalloonTipText = text;
    Icon.BalloonTipIcon = ToolTipIcon.Info;
    Icon.ShowBalloonTip(BalloonMs);
   }
  }

  static readonly object gate = new object();
  static readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);
  static Runner runner;
  static Thread pump;
  static int pumpsStarted;

  // 自测用：不真的弹气泡，只统计投递到消息循环线程的条数。
  internal static volatile bool SuppressBalloonForTest;
  static int delivered;
  internal static int DeliveredForTest { get { return Thread.VolatileRead(ref delivered); } }
  internal static void ResetDeliveredForTest() { Interlocked.Exchange(ref delivered, 0); }
  internal static bool IsRunningForTest { get { lock (gate) { return runner != null && pump != null && pump.IsAlive; } } }
  internal static int PumpsStartedForTest { get { return Thread.VolatileRead(ref pumpsStarted); } }

  // 任意线程可调；标题超过 63 / 正文超过 255 会自动截断，不会抛；异常一律吞掉（通知失败不影响主流程）。
  public static void Show(string title, string text) {
   try {
    string t = FitTitle(title);
    string b = FitText(text);
    Runner r = EnsureRunner();
    if (r == null || r.Invoker == null) return;
    r.Invoker.BeginInvoke(new Action(delegate {
     try { r.Balloon(t, b); } catch (Exception) { }
    }));
   } catch (Exception) { }
  }

  // 程序退出（或自测收尾）时调用：结束专用消息循环并释放托盘图标；之后再 Show 会重新懒启动。
  public static void Shutdown() {
   Runner r; Thread t;
   lock (gate) { r = runner; t = pump; runner = null; pump = null; }
   if (r != null) {
    try { r.Invoker.BeginInvoke(new Action(delegate { r.Context.ExitThread(); })); } catch (Exception) { }
   }
   if (t != null && t != Thread.CurrentThread) { try { t.Join(3000); } catch (Exception) { } }
  }

  internal static string FitTitle(string title) {
   string s = string.IsNullOrWhiteSpace(title) ? "PCS" : title.Trim();
   return s.Length <= TitleMax ? s : s.Substring(0, TitleMax - 1) + "…";
  }
  internal static string FitText(string text) {
   string s = text ?? "";
   return s.Length <= TextMax ? s : s.Substring(0, TextMax - 1) + "…";
  }

  static Runner EnsureRunner() {
   Thread start = null;
   lock (gate) {
    if (runner != null) return runner;
    if (pump == null) {
     ready.Reset();
     pump = new Thread(PumpMain);
     pump.IsBackground = true;
     pump.Name = "PCS-TrayNotify";
     pump.SetApartmentState(ApartmentState.STA);
     start = pump;
    }
   }
   if (start != null) {
    try { start.Start(); }
    catch (Exception) { lock (gate) { if (ReferenceEquals(pump, start)) pump = null; } return null; }
   }
   if (!ready.Wait(3000)) return null;
   lock (gate) { return runner; }
  }

  static void PumpMain() {
   Interlocked.Increment(ref pumpsStarted);
   Runner r = new Runner();
   try {
    r.Invoker = new Control();
    r.Invoker.CreateControl();
    try {
     var ni = new NotifyIcon();
     ni.Icon = SystemIcons.Information;
     ni.Text = "PCS 学习助手";
     ni.BalloonTipIcon = ToolTipIcon.Info;
     ni.Visible = true;
     r.Icon = ni;
    } catch (Exception) { r.Icon = null; }
    lock (gate) { runner = r; }
    ready.Set();
    Application.Run(r.Context);
   } catch (Exception) {
    ready.Set();
   } finally {
    lock (gate) {
     if (ReferenceEquals(runner, r)) runner = null;
     if (ReferenceEquals(pump, Thread.CurrentThread)) pump = null;
    }
    try { if (r.Icon != null) { r.Icon.Visible = false; r.Icon.Dispose(); } } catch (Exception) { }
    try { if (r.Invoker != null) r.Invoker.Dispose(); } catch (Exception) { }
   }
  }
 }
}
