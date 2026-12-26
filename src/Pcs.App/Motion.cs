using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace Pcs {
 // ============ 动效 ============
 // 原则：短（120–260ms）、只做「位置/透明度/颜色」三件事、不打断操作、可一键关闭。
 // 关闭时所有动画退化为「立即到终态」，行为与没有动效时完全一致（自测就是这么跑的）。
 public static class Motion {
  public static bool Enabled = true;

  public const int Fast = 120;
  public const int Normal = 180;
  public const int Slow = 260;

  sealed class Tween {
   public DateTime Start;
   public int Duration;
   public Action<double> Step;
   public Action Done;
  }

  static readonly List<Tween> running = new List<Tween>();
  static Timer timer;

  public static double EaseOut(double t) {
   if (t <= 0) return 0;
   if (t >= 1) return 1;
   double inv = 1 - t;
   return 1 - inv * inv * inv;
  }

  public static void Run(int duration, Action<double> step, Action done) {
   if (step == null) return;
   if (!Enabled || duration <= 0) {
    try { step(1); } catch (Exception) { }
    if (done != null) { try { done(); } catch (Exception) { } }
    return;
   }
   var t = new Tween();
   t.Start = DateTime.UtcNow; t.Duration = duration; t.Step = step; t.Done = done;
   running.Add(t);
   if (timer == null) {
    timer = new Timer();
    timer.Interval = 16;
    timer.Tick += delegate { Tick(); };
   }
   if (!timer.Enabled) timer.Start();
  }

  public static void StopAll() {
   running.Clear();
   if (timer != null) timer.Stop();
  }

  static void Tick() {
   if (running.Count == 0) { if (timer != null) timer.Stop(); return; }
   double now = (DateTime.UtcNow - DateTime.MinValue).TotalMilliseconds;
   var finished = new List<Tween>();
   var snapshot = running.ToArray();
   foreach (var t in snapshot) {
    double elapsed = (DateTime.UtcNow - t.Start).TotalMilliseconds;
    double raw = Math.Max(0, Math.Min(1, elapsed / Math.Max(1, t.Duration)));
    bool last = raw >= 1;
    try { t.Step(EaseOut(raw)); } catch (Exception) { }
    if (last) finished.Add(t);
   }
   foreach (var t in finished) {
    running.Remove(t);
    if (t.Done != null) { try { t.Done(); } catch (Exception) { } }
   }
   if (running.Count == 0 && timer != null) timer.Stop();
  }

  // ---------- 颜色插值 ----------
  public static Color Lerp(Color a, Color b, double t) {
   t = Math.Max(0, Math.Min(1, t));
   return Color.FromArgb(
    (int)(a.A + (b.A - a.A) * t),
    (int)(a.R + (b.R - a.R) * t),
    (int)(a.G + (b.G - a.G) * t),
    (int)(a.B + (b.B - a.B) * t));
  }

  public static int Lerp(int a, int b, double t) {
   t = Math.Max(0, Math.Min(1, t));
   return (int)Math.Round(a + (b - a) * t);
  }
 }

 // ---------- 忙碌条：页面标题下方的 3px 不确定进度条（打开浏览器/预检/答题时出现） ----------
 public sealed class BusyBar : Control {
  int offset;
  bool running;
  public BusyBar() {
   Dock = DockStyle.Top;
   Height = AppTheme.Px(3);
   Visible = false;
   SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
  }
  public void Start() {
   if (running) return;
   running = true; Visible = true; offset = 0;
   var t = new Timer(); t.Interval = 16;
   t.Tick += delegate {
    if (!running) { t.Stop(); t.Dispose(); return; }
    offset += AppTheme.Px(6);
    if (offset > Width + AppTheme.Px(120)) offset = -AppTheme.Px(120);
    Invalidate();
   };
   t.Start();
   Tag = t;
  }
  public void Stop() {
   running = false;
   Visible = false;
   var t = Tag as Timer;
   if (t != null) { try { t.Stop(); t.Dispose(); } catch (Exception) { } Tag = null; }
  }
  protected override void OnPaint(PaintEventArgs e) {
   var g = e.Graphics;
   g.Clear(AppTheme.Divider);
   int w = Math.Max(AppTheme.Px(80), Width / 4);
   int x = offset;
   using (var brush = new LinearGradientBrush(new Rectangle(x, 0, w, Height), Color.FromArgb(0, AppTheme.Accent), AppTheme.Accent, LinearGradientMode.Horizontal)) {
    g.FillRectangle(brush, new Rectangle(x, 0, w, Height));
   }
  }
 }

 // ---------- 轻提示：右下角滑入，2.6 秒后淡出 ----------
 public sealed class Toast : Control {
  string text = "";
  double pos;      // 0 = 完全滑出，1 = 就位
  double alpha;
  public Toast() {
   Size = new Size(AppTheme.Px(320), AppTheme.Px(46));
   BackColor = AppTheme.Canvas;
   Visible = false;
   SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
  }
  public void Show(string message, Control host) {
   if (host == null) return;
   text = message ?? "";
   if (Parent != host) { if (Parent != null) Parent.Controls.Remove(this); host.Controls.Add(this); }
   BringToFront();
   Size = new Size(Math.Min(Math.Max(AppTheme.Px(240), TextRenderer.MeasureText(text, AppTheme.Body).Width + AppTheme.Px(48)), host.Width - AppTheme.Px(48)), AppTheme.Px(46));
   Visible = true;
   pos = 0; alpha = 0;
   Motion.Run(Motion.Fast, delegate(double t) { pos = t; alpha = t; Place(host); Invalidate(); }, null);
   Motion.Run(Motion.Slow + 2600, delegate(double t) {
    if (t < 0.86) { return; }
    double k = (t - 0.86) / 0.14;
    alpha = 1 - k; pos = 1 - k * 0.5; Place(host); Invalidate();
   }, delegate { Visible = false; });
   Place(host);
  }
  void Place(Control host) {
   if (host == null) return;
   int x = host.Width - Width - AppTheme.S24;
   int yBase = host.Height - AppTheme.S24 - Height;
   int slide = (int)((1 - pos) * AppTheme.Px(24));
   Location = new Point(x, yBase + slide);
  }
  protected override void OnPaint(PaintEventArgs e) {
   var g = e.Graphics;
   g.SmoothingMode = SmoothingMode.AntiAlias;
   var r = new Rectangle(0, 0, Width - 1, Height - 1);
   Draw2.FillRound(g, r, AppTheme.Px(6), Motion.Lerp(Color.FromArgb(0, 0x1F, 0x23, 0x28), Color.FromArgb(255, 0x1F, 0x23, 0x28), alpha));
   TextRenderer.DrawText(g, text, AppTheme.Body, new Rectangle(AppTheme.S16, 0, Width - AppTheme.S32, Height),
    Color.FromArgb((int)(255 * Math.Max(0, Math.Min(1, alpha))), Color.White), TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
  }
 }
}
