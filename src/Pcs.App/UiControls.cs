using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Pcs {
 // 5.30.0：双缓冲面板 —— 切页/滚动时先画到内存位图再一次性贴出来，不闪
 public sealed class BufferedPanel : Panel {
  public BufferedPanel() {
   DoubleBuffered = true;
   SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
  }
 }

 // ============ 定制控件（只做外观，行为仍交给 WinForms） ============
 public static class Draw2 {
  public static GraphicsPath Round(Rectangle r, int radius) {
   var p = new GraphicsPath();
   int d = Math.Max(1, radius * 2);
   if (r.Width <= d || r.Height <= d) { p.AddRectangle(r); return p; }
   p.AddArc(r.X, r.Y, d, d, 180, 90);
   p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
   p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
   p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
   p.CloseFigure();
   return p;
  }
  public static void FillRound(Graphics g, Rectangle r, int radius, Color color) {
   g.SmoothingMode = SmoothingMode.AntiAlias;
   using (var path = Round(r, radius)) using (var b = new SolidBrush(color)) g.FillPath(b, path);
  }
  public static void StrokeRound(Graphics g, Rectangle r, int radius, Color color) {
   g.SmoothingMode = SmoothingMode.AntiAlias;
   using (var path = Round(r, radius)) using (var pen = new Pen(color, 1f)) g.DrawPath(pen, path);
  }
  public static void HLine(Graphics g, int x1, int x2, int y, Color color) {
   using (var pen = new Pen(color, 1f)) g.DrawLine(pen, x1, y, x2, y);
  }
 }

 // ---------- 按钮：三种语义（主/次/危险），圆角、悬停、禁用都有明确外观 ----------
 public sealed class FlatButton : Button {
  public enum Kind { Primary, Ghost, Danger, Quiet }
  Kind kind;
  bool hover, pressed;

  public FlatButton(string text, Kind kind) {
   this.kind = kind;
   Text = text;
   AutoSize = true;
   AutoSizeMode = AutoSizeMode.GrowAndShrink;
   FlatStyle = FlatStyle.Flat;
   FlatAppearance.BorderSize = 0;
   UseVisualStyleBackColor = false;
   Font = AppTheme.ButtonFont;
   Cursor = Cursors.Hand;
   MinimumSize = new Size(AppTheme.Px(88), AppTheme.ButtonHeight);
   Padding = new Padding(AppTheme.Px(14), AppTheme.Px(2), AppTheme.Px(14), AppTheme.Px(2));
   Margin = new Padding(0, 0, AppTheme.S8, AppTheme.S8);
   SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
   Repaint();
  }

  public void SetKind(Kind k) { kind = k; Repaint(); }

  void Repaint() {
   Color back, fore, border;
   if (!Enabled) { back = Color.FromArgb(0xF1, 0xF2, 0xF4); fore = AppTheme.TextDisabled; border = AppTheme.Border; }
   else if (kind == Kind.Primary) { back = pressed ? AppTheme.AccentHover : (hover ? AppTheme.AccentHover : AppTheme.Accent); fore = Color.White; border = back; }
   else if (kind == Kind.Danger) { back = hover ? Color.FromArgb(0xB8, 0x1B, 0x26) : AppTheme.Danger; fore = Color.White; border = back; }
   else if (kind == Kind.Quiet) { back = hover ? AppTheme.Divider : AppTheme.Surface; fore = AppTheme.TextSecondary; border = AppTheme.Surface; }
   else { back = hover ? AppTheme.SurfaceAlt : AppTheme.Surface; fore = AppTheme.TextPrimary; border = AppTheme.BorderStrong; }
   BackColor = back;
   ForeColor = fore;
   FlatAppearance.BorderSize = (kind == Kind.Ghost) ? 1 : 0;
   FlatAppearance.BorderColor = border;
   FlatAppearance.MouseOverBackColor = back;
   FlatAppearance.MouseDownBackColor = back;
   Invalidate();
  }

  protected override void OnResize(EventArgs e) {
   base.OnResize(e);
   if (Width > 0 && Height > 0) {
    using (var path = Draw2.Round(new Rectangle(0, 0, Width, Height), AppTheme.Px(AppTheme.RadiusControl))) Region = new Region(path);
   }
  }
  protected override void OnMouseEnter(EventArgs e) { hover = true; Repaint(); base.OnMouseEnter(e); }
  protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Repaint(); base.OnMouseLeave(e); }
  protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Repaint(); base.OnMouseDown(e); }
  protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Repaint(); base.OnMouseUp(e); }
  protected override void OnEnabledChanged(EventArgs e) { Repaint(); base.OnEnabledChanged(e); }
 }

 // ---------- 顶部导航（6.0.0）：4 个栏目均分整个宽度，栏目之间有淡竖线，下面一条底线 ----------
 public sealed class TopTabs : Control {
  public string[] Items = new string[0];
  public int Active;
  public event Action<int> Changed;
  int hover = -1;

  public TopTabs() {
   DoubleBuffered = true;
   Dock = DockStyle.Top;
   Height = AppTheme.Px(56);
   BackColor = AppTheme.Surface;
   Font = AppTheme.Body;
   SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
  }

  public void SlideTo(int index) { if (index >= 0 && index < Items.Length) { Active = index; Invalidate(); } }

  int TabWidth() { return Math.Max(1, Width / Math.Max(1, Items.Length)); }

  protected override void OnPaint(PaintEventArgs e) {
   var g = e.Graphics;
   g.Clear(AppTheme.Surface);
   int n = Items.Length;
   if (n == 0) return;
   int tw = TabWidth();
   for (int i = 0; i < n; i++) {
    int x = i * tw; int w = (i == n - 1) ? Width - x : tw;
    bool act = i == Active;
    var r = new Rectangle(x + AppTheme.S8, AppTheme.S8, w - AppTheme.S16, Height - AppTheme.S16 - AppTheme.Px(6));
    if (act) Draw2.FillRound(g, r, AppTheme.Px(AppTheme.RadiusCard), AppTheme.AccentSoft);
    else if (i == hover) Draw2.FillRound(g, r, AppTheme.Px(AppTheme.RadiusCard), AppTheme.SurfaceAlt);
    Color fg = act ? AppTheme.AccentText : AppTheme.TextSecondary;
    var tf = act ? AppTheme.Font(13f, FontStyle.Bold) : AppTheme.Font(13f);
    TextRenderer.DrawText(g, Items[i], tf, new Rectangle(x, 0, w, Height - AppTheme.Px(6)), fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    if (i > 0) using (var vp = new Pen(AppTheme.Divider, 1f)) g.DrawLine(vp, x, AppTheme.Px(16), x, Height - AppTheme.Px(14));
   }
   using (var pen = new Pen(AppTheme.Border, 1f)) g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
  }

  int HitTest(int x, int y) {
   int tw = TabWidth();
   int i = x / tw;
   return (i >= 0 && i < Items.Length) ? i : -1;
  }
  protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int idx = HitTest(e.X, e.Y); if (idx != hover) { hover = idx; Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); } }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
  protected override void OnMouseDown(MouseEventArgs e) {
   base.OnMouseDown(e);
   int idx = HitTest(e.X, e.Y);
   if (idx < 0 || idx == Active) return;
   Active = idx; Invalidate();
   var h = Changed; if (h != null) h(idx);
  }
 }

 // ---------- 左侧导航：品牌区 + 4 项 + 底部版本 ----------
 public sealed class NavRail : Control {
  public string[] Items = new string[0];
  public string Brand = "PCS";
  public string BrandSub = "课程自动化";
  public string Footer = "";
  public int Active;
  public event Action<int> Changed;
  int hover = -1;
  static readonly int[] Icons = new int[] { 0, 1, 2, 3 };
  int animFrom = -1, animTo = -1;
  double animT = 1;
  double hoverAlpha;

  // 外部改 Active 后调用：胶囊从旧位置滑到新位置
  public void SlideTo(int index) {
   if (index < 0 || index >= Items.Length) return;
   int from = animT >= 1 ? Active : animTo;
   if (from == index) return;
   animFrom = from; animTo = index; animT = 0;
   Motion.Run(Motion.Normal, delegate(double t) { animT = t; Invalidate(); },
    delegate { animFrom = -1; animTo = -1; animT = 1; Invalidate(); });
  }

  public NavRail() {
   DoubleBuffered = true;
   Dock = DockStyle.Left;
   Width = AppTheme.NavWidth;
   BackColor = AppTheme.Surface;
   Font = AppTheme.Body;
   SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
  }

  int ItemTop(int i) { return BrandHeight() + AppTheme.S12 + i * (AppTheme.NavItemHeight + AppTheme.Px(4)); }
  int BrandHeight() { return AppTheme.Px(76); }

  protected override void OnPaint(PaintEventArgs e) {
   var g = e.Graphics;
   g.Clear(AppTheme.Surface);
   using (var pen = new Pen(AppTheme.Border, 1f)) g.DrawLine(pen, Width - 1, 0, Width - 1, Height);

   // 品牌块：圆角方块 + 名称
   int mark = AppTheme.Px(34);
   var markRect = new Rectangle(AppTheme.S16, AppTheme.Px(22), mark, mark);
   Draw2.FillRound(g, markRect, AppTheme.Px(8), AppTheme.Accent);
   TextRenderer.DrawText(g, "C", AppTheme.Font(15f, FontStyle.Bold), new Point(markRect.X + AppTheme.Px(10), markRect.Y + AppTheme.Px(6)), Color.White, TextFormatFlags.NoPadding);
   TextRenderer.DrawText(g, Brand, AppTheme.Font(12.5f, FontStyle.Bold), new Point(markRect.Right + AppTheme.Px(10), markRect.Y + AppTheme.Px(2)), AppTheme.TextPrimary, TextFormatFlags.NoPadding);
   TextRenderer.DrawText(g, BrandSub, AppTheme.Small, new Point(markRect.Right + AppTheme.Px(10), markRect.Y + AppTheme.Px(20)), AppTheme.TextTertiary, TextFormatFlags.NoPadding);

   // 导航项：选中胶囊会滑动，悬停是淡入的浅灰
   int slideTop = animT < 1 && animFrom >= 0 ? Motion.Lerp(ItemTop(animFrom), ItemTop(animTo), animT) : ItemTop(Active);
   for (int i = 0; i < Items.Length; i++) {
    var r = new Rectangle(AppTheme.S8, ItemTop(i), Width - AppTheme.S16, AppTheme.NavItemHeight);
    bool act = i == Active;
    if (act) Draw2.FillRound(g, r, AppTheme.Px(AppTheme.RadiusCard), AppTheme.AccentSoft);
    else if (i == hover) {
     int ha = (int)(255 * Math.Max(0, Math.Min(1, hoverAlpha)));
     using (var hb = new SolidBrush(Color.FromArgb(ha, AppTheme.SurfaceAlt))) {
      using (var hp = Draw2.Round(r, AppTheme.Px(AppTheme.RadiusCard))) g.FillPath(hb, hp);
     }
    }
    if (act) {
     var bar = new Rectangle(r.X, r.Y + AppTheme.Px(10), AppTheme.Px(3), r.Height - AppTheme.Px(20));
     Draw2.FillRound(g, bar, AppTheme.Px(2), AppTheme.Accent);
    }
    Color fg = act ? AppTheme.AccentText : AppTheme.TextSecondary;
    var iconRect = new Rectangle(r.X + AppTheme.S12, r.Y + (r.Height - AppTheme.Px(16)) / 2, AppTheme.Px(16), AppTheme.Px(16));
    DrawIcon(g, Icons.Length > i ? Icons[i] : i, iconRect, act ? AppTheme.Accent : AppTheme.TextTertiary);
    var textFont = act ? AppTheme.Font(10.5f, FontStyle.Bold) : AppTheme.Font(10.5f);
    TextRenderer.DrawText(g, Items[i], textFont, new Point(iconRect.Right + AppTheme.S12, r.Y + (r.Height - AppTheme.Px(20)) / 2), fg, TextFormatFlags.NoPadding);
   }

   if (animT < 1 && animFrom >= 0) {
    var pill = new Rectangle(AppTheme.S8, slideTop, Width - AppTheme.S16, AppTheme.NavItemHeight);
    Draw2.FillRound(g, pill, AppTheme.Px(AppTheme.RadiusCard), AppTheme.AccentSoft);
   }
   if (!string.IsNullOrEmpty(Footer)) {
    TextRenderer.DrawText(g, Footer, AppTheme.Small, new Point(AppTheme.S16, Height - AppTheme.Px(28)), AppTheme.TextTertiary, TextFormatFlags.NoPadding);
   }
  }

  static void DrawIcon(Graphics g, int kind, Rectangle r, Color color) {
   g.SmoothingMode = SmoothingMode.AntiAlias;
   using (var pen = new Pen(color, AppTheme.Pxf(1.6f))) {
    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
    if (kind == 0) { // 播放
     var pts = new Point[] { new Point(r.X + AppTheme.Px(3), r.Y + AppTheme.Px(2)), new Point(r.Right - AppTheme.Px(2), r.Y + r.Height / 2), new Point(r.X + AppTheme.Px(3), r.Bottom - AppTheme.Px(2)) };
     g.DrawPolygon(pen, pts);
    } else if (kind == 1) { // 清单
     for (int i = 0; i < 3; i++) {
      int y = r.Y + AppTheme.Px(3) + i * AppTheme.Px(5);
      g.DrawRectangle(pen, r.X + AppTheme.Px(1), y, AppTheme.Px(3), AppTheme.Px(3));
      g.DrawLine(pen, r.X + AppTheme.Px(7), y + AppTheme.Px(1), r.Right - AppTheme.Px(1), y + AppTheme.Px(1));
     }
    } else if (kind == 2) { // 对话
     g.DrawArc(pen, r.X + AppTheme.Px(1), r.Y + AppTheme.Px(2), r.Width - AppTheme.Px(2), r.Height - AppTheme.Px(5), 200, 300);
     g.DrawLine(pen, r.X + AppTheme.Px(4), r.Bottom - AppTheme.Px(4), r.X + AppTheme.Px(3), r.Bottom - AppTheme.Px(1));
    } else { // 齿轮
     g.DrawEllipse(pen, r.X + AppTheme.Px(4), r.Y + AppTheme.Px(4), r.Width - AppTheme.Px(8), r.Height - AppTheme.Px(8));
     g.DrawLine(pen, r.X + r.Width / 2, r.Y, r.X + r.Width / 2, r.Y + AppTheme.Px(3));
     g.DrawLine(pen, r.X + r.Width / 2, r.Bottom - AppTheme.Px(3), r.X + r.Width / 2, r.Bottom);
     g.DrawLine(pen, r.X, r.Y + r.Height / 2, r.X + AppTheme.Px(3), r.Y + r.Height / 2);
     g.DrawLine(pen, r.Right - AppTheme.Px(3), r.Y + r.Height / 2, r.Right, r.Y + r.Height / 2);
    }
   }
  }

  protected override void OnMouseMove(MouseEventArgs e) {
   base.OnMouseMove(e);
   int idx = HitTest(e.Y);
   if (idx != hover) {
    hover = idx;
    Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
    Motion.Run(Motion.Fast, delegate(double t) { hoverAlpha = t; Invalidate(); }, null);
   }
  }
  protected override void OnMouseLeave(EventArgs e) {
   base.OnMouseLeave(e);
   if (hover != -1) {
    hover = -1;
    Motion.Run(Motion.Fast, delegate(double t) { hoverAlpha = 1 - t; Invalidate(); }, delegate { hoverAlpha = 0; Invalidate(); });
   }
  }

  int HitTest(int y) {
   for (int i = 0; i < Items.Length; i++) {
    int top = ItemTop(i);
    if (y >= top && y <= top + AppTheme.NavItemHeight) return i;
   }
   return -1;
  }

  protected override void OnMouseClick(MouseEventArgs e) {
   base.OnMouseClick(e);
   int idx = HitTest(e.Y);
   if (idx < 0 || idx == Active) return;
   int old = Active;
   Active = idx;
   animFrom = old; animTo = idx; animT = 0;
   Motion.Run(Motion.Normal, delegate(double t) { animT = t; Invalidate(); },
    delegate { animFrom = -1; animTo = -1; animT = 1; Invalidate(); });
   var h = Changed; if (h != null) h(idx);
  }
 }

 // ---------- 卡片：白面 + 1px 边框 + 6px 圆角 + 标题行 ----------
 public sealed class CardPanel : Panel {
  public readonly Label TitleLabel = new Label();
  public readonly Label CaptionLabel = new Label();
  public readonly Panel Body = new Panel();
  readonly Panel head = new Panel();

  public CardPanel(string title, string caption) {
   BackColor = AppTheme.Surface;
   Dock = DockStyle.Fill;
   Padding = new Padding(AppTheme.S20, AppTheme.S12, AppTheme.S20, AppTheme.S12);   // 5.23.0：上下 16→12，让 1200×900 默认窗口不用出滚动条
   SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

   TitleLabel.Text = title; TitleLabel.AutoSize = true; TitleLabel.Font = AppTheme.H2; TitleLabel.ForeColor = AppTheme.TextPrimary;
   TitleLabel.Location = Point.Empty;
   CaptionLabel.Text = ""; CaptionLabel.AutoSize = true; CaptionLabel.Font = AppTheme.Small; CaptionLabel.ForeColor = AppTheme.TextTertiary;   // 6.0.0：去掉卡片灰色小字说明
   CaptionLabel.Location = new Point(0, TitleLabel.PreferredHeight + AppTheme.Px(8));
   CaptionLabel.Visible = false;

   head.Dock = DockStyle.Top;
   // 6.5.6：6.0.0 起 CaptionLabel.Visible 恒为 false（不显示灰色小字），旧代码却仍按 caption 非空预留了它的高度
   // → 每张卡片白吃约 25px（1.5 倍字号下），长草页自然高 779 > 747 可用高，把运行记录底部挤出视口。
   int captionHeight = (CaptionLabel.Visible && !string.IsNullOrEmpty(caption)) ? CaptionLabel.PreferredHeight : 0;
   head.Height = TitleLabel.PreferredHeight + captionHeight + AppTheme.Px(12);
   head.BackColor = AppTheme.Surface;
   head.Controls.Add(TitleLabel);
   head.Controls.Add(CaptionLabel);

   Body.Dock = DockStyle.Fill;
   Body.BackColor = AppTheme.Surface;

   Controls.Add(Body);
   Controls.Add(head);
  }

  protected override void OnPaint(PaintEventArgs e) {
   base.OnPaint(e);
   var r = new Rectangle(0, 0, Width - 1, Height - 1);
   Draw2.StrokeRound(e.Graphics, r, AppTheme.Px(AppTheme.RadiusCard), AppTheme.Border);
  }

  // 放在 AutoSize 行里时必须调用：否则 Dock=Fill 会取默认 100px 高，内容会被压没
  public void UseAutoHeight() {
   Dock = DockStyle.Top;
   AutoSize = true;
   AutoSizeMode = AutoSizeMode.GrowAndShrink;
   Body.Dock = DockStyle.Top;
   Body.AutoSize = true;
   Body.AutoSizeMode = AutoSizeMode.GrowAndShrink;
  }
 }

 // ---------- 日志：等宽、斑马纹、按关键字着色、空态用占位行（ListBox 原生绘制不走 OnPaint） ----------
 public sealed class LogView : ListBox {
  public string EmptyText = "尚无记录";
  bool emptyShown;

  public LogView() {
   DrawMode = DrawMode.OwnerDrawVariable;   // 5.6.0：可变行高 → 长日志自动换行，不再横向溢出
   BorderStyle = BorderStyle.None;
   Font = AppTheme.MonoFont;
   BackColor = AppTheme.Surface;
   ForeColor = AppTheme.TextSecondary;
   IntegralHeight = false;
   HorizontalScrollbar = false;
   ItemHeight = AppTheme.Px(20);
   SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
   ShowEmpty();
  }

  int lastWrapWidth = -1;
  int WrapWidth { get { return Math.Max(AppTheme.Px(80), ClientSize.Width - AppTheme.Px(16)); } }
  int MeasureRow(string text) {
   if (string.IsNullOrEmpty(text)) return AppTheme.Px(20);
   Size sz = TextRenderer.MeasureText(text, Font, new Size(WrapWidth, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
   return Math.Max(AppTheme.Px(20), sz.Height + AppTheme.Px(4));
  }
  protected override void OnMeasureItem(MeasureItemEventArgs e) {
   if (e.Index < 0 || e.Index >= Items.Count) return;
   e.ItemHeight = MeasureRow(Convert.ToString(Items[e.Index]));
  }
  protected override void OnResize(EventArgs e) {
   base.OnResize(e);
   int w = WrapWidth;
   if (w == lastWrapWidth || Items.Count == 0) { lastWrapWidth = w; return; }
   lastWrapWidth = w;
   var arr = new object[Items.Count];
   for (int i = 0; i < arr.Length; i++) arr[i] = Items[i];
   BeginUpdate();
   Items.Clear(); Items.AddRange(arr);
   EndUpdate();
  }

  public void ShowEmpty() {
   Items.Clear();
   Items.Add(EmptyText);
   emptyShown = true;
   Invalidate();
  }

  int flashIndex = -1;
  double flashAlpha;

  public void Add(string line) {
   if (emptyShown) { Items.Clear(); emptyShown = false; }
   Items.Add(line);
   while (Items.Count > 300) Items.RemoveAt(0);
   if (Items.Count > 0) TopIndex = Items.Count - 1;
   flashIndex = Items.Count - 1;
   flashAlpha = 1;
   Motion.Run(600, delegate(double t) { flashAlpha = 1 - t; Invalidate(); }, delegate { flashIndex = -1; flashAlpha = 0; Invalidate(); });
  }

  protected override void OnDrawItem(DrawItemEventArgs e) {
   if (e.Index < 0 || e.Index >= Items.Count) return;
   var g = e.Graphics;
   var r = e.Bounds;
   if (emptyShown) {
    using (var b = new SolidBrush(AppTheme.Surface)) g.FillRectangle(b, new Rectangle(0, 0, Width, Height));
    Size line = TextRenderer.MeasureText(EmptyText, AppTheme.Small, new Size(Math.Max(AppTheme.Px(80), Width - AppTheme.Px(32)), 0), TextFormatFlags.WordBreak);
    var box = new Rectangle(AppTheme.S16, Math.Max(0, (Height - line.Height) / 2 - AppTheme.Px(8)), Math.Max(AppTheme.Px(80), Width - AppTheme.S32), line.Height + AppTheme.Px(4));
    TextRenderer.DrawText(g, EmptyText, AppTheme.Small, box, AppTheme.TextTertiary, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    return;
   }
   bool alt = (e.Index % 2) == 1;
   Color rowBack = alt ? AppTheme.SurfaceAlt : AppTheme.Surface;
   if (e.Index == flashIndex && flashAlpha > 0) rowBack = Motion.Lerp(AppTheme.AccentSoft, rowBack, 1 - flashAlpha);
   using (var b = new SolidBrush(rowBack)) g.FillRectangle(b, r);
   string text = Convert.ToString(Items[e.Index]);
   Color c = AppTheme.TextSecondary;
   if (text.IndexOf("失败") >= 0 || text.IndexOf("错误") >= 0 || text.IndexOf("异常") >= 0) c = AppTheme.Danger;
   else if (text.IndexOf("警告") >= 0 || text.IndexOf("需人工") >= 0 || text.IndexOf("请先") >= 0) c = AppTheme.Warn;
   else if (text.IndexOf("已") >= 0 || text.IndexOf("成功") >= 0 || text.IndexOf("完成") >= 0) c = AppTheme.Success;
   TextRenderer.DrawText(g, text, Font, new Point(r.X + AppTheme.Px(8), r.Y + AppTheme.Px(2)), c, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
  }
 }

 // ---------- 自绘列表：选中态用品牌淡蓝，不用系统蓝 ----------
 public class FlatList : ListBox {
  public FlatList() {
   DrawMode = DrawMode.OwnerDrawFixed;
   BorderStyle = BorderStyle.None;
   Font = AppTheme.Body;
   BackColor = AppTheme.Surface;
   ForeColor = AppTheme.TextPrimary;
   IntegralHeight = false;
   HorizontalScrollbar = true;
   ItemHeight = AppTheme.Px(30);
   SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
  }
  protected override void OnDrawItem(DrawItemEventArgs e) {
   if (e.Index < 0 || e.Index >= Items.Count) return;
   var g = e.Graphics;
   var r = e.Bounds;
   bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
   using (var b = new SolidBrush(sel ? AppTheme.AccentSoft : (e.Index % 2 == 1 ? AppTheme.SurfaceAlt : AppTheme.Surface))) g.FillRectangle(b, r);
   if (sel) using (var b = new SolidBrush(AppTheme.Accent)) g.FillRectangle(b, new Rectangle(r.X, r.Y + AppTheme.Px(6), AppTheme.Px(3), r.Height - AppTheme.Px(12)));
   string text = Convert.ToString(Items[e.Index]);
   Color fg = sel ? AppTheme.AccentText : AppTheme.TextPrimary;
   TextRenderer.DrawText(g, text, Font, new Point(r.X + AppTheme.Px(12), r.Y + (r.Height - AppTheme.Px(20)) / 2), fg, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
  }
 }

 // ---------- 自绘复选列表：复选框自己画，避免系统蓝与系统字形 ----------
 public sealed class FlatCheckList : CheckedListBox {
  public FlatCheckList() {
   DrawMode = DrawMode.OwnerDrawFixed;
   BorderStyle = BorderStyle.None;
   Font = AppTheme.Body;
   BackColor = AppTheme.Surface;
   ForeColor = AppTheme.TextPrimary;
   IntegralHeight = false;
   HorizontalScrollbar = true;
   CheckOnClick = true;
   ItemHeight = AppTheme.Px(32);
   SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
  }
  protected override void OnDrawItem(DrawItemEventArgs e) {
   if (e.Index < 0 || e.Index >= Items.Count) return;
   var g = e.Graphics;
   var r = e.Bounds;
   bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
   string text = Convert.ToString(Items[e.Index]);
   bool required = text.StartsWith("【必选】");
   using (var b = new SolidBrush(sel ? AppTheme.AccentSoft : AppTheme.Surface)) g.FillRectangle(b, r);
   if (sel) using (var b = new SolidBrush(AppTheme.Accent)) g.FillRectangle(b, new Rectangle(r.X, r.Y + AppTheme.Px(6), AppTheme.Px(3), r.Height - AppTheme.Px(12)));

   int box = AppTheme.Px(15);
   var boxRect = new Rectangle(r.X + AppTheme.Px(8), r.Y + (r.Height - box) / 2, box, box);
   if (GetItemChecked(e.Index)) {
    Draw2.FillRound(g, boxRect, AppTheme.Px(3), AppTheme.Accent);
    using (var pen = new Pen(Color.White, AppTheme.Pxf(1.8f))) {
     pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
     g.DrawLines(pen, new Point[] {
      new Point(boxRect.X + AppTheme.Px(3), boxRect.Y + boxRect.Height / 2),
      new Point(boxRect.X + boxRect.Width / 2 - AppTheme.Px(1), boxRect.Bottom - AppTheme.Px(4)),
      new Point(boxRect.Right - AppTheme.Px(3), boxRect.Y + AppTheme.Px(4))
     });
    }
   } else {
    Draw2.StrokeRound(g, boxRect, AppTheme.Px(3), AppTheme.BorderStrong);
   }
   Color fg = required ? AppTheme.AccentText : (sel ? AppTheme.AccentText : AppTheme.TextPrimary);
   TextRenderer.DrawText(g, text, Font, new Point(boxRect.Right + AppTheme.Px(10), r.Y + (r.Height - AppTheme.Px(20)) / 2), fg, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
  }
 }

 // ---------- 页面标题区：标题 + 一句说明 + 右侧动作 ----------
 public sealed class PageHeader : Panel {
  public readonly Label TitleLabel = new Label();
  public readonly Label SubLabel = new Label();
  public readonly FlowLayoutPanel Actions = new FlowLayoutPanel();
  void PlaceActions() {
   // 最后一个按钮自带 8 逻辑像素右 margin，把它抵掉，视觉右缘才和卡片右缘对齐
   Actions.Location = new Point(Math.Max(0, Width - Actions.Width + AppTheme.S8), AppTheme.Px(4));
  }

  public PageHeader(string title, string subtitle) {
   Dock = DockStyle.Top;
   BackColor = AppTheme.Canvas;
   // 5.23.0：先在设完文字/字体之后再量高度 —— 5.19 的 PreferredHeight 是在设 Text/Font 之前算的 → Height=44（实际要 62+）
   TitleLabel.Text = title; TitleLabel.AutoSize = true; TitleLabel.Font = AppTheme.H1; TitleLabel.ForeColor = AppTheme.TextPrimary;
   TitleLabel.Location = new Point(0, 0);
   SubLabel.Text = ""; SubLabel.AutoSize = true; SubLabel.Font = AppTheme.Small; SubLabel.ForeColor = AppTheme.TextTertiary;   // 6.0.0：去掉灰色小字副标题
   SubLabel.Location = new Point(AppTheme.Px(1), TitleLabel.PreferredHeight + AppTheme.Px(4));
   SubLabel.Visible = false;
   // FlowLayoutPanel 默认 AutoSizeMode=GrowOnly → 高度停在默认 100（把页头撑到 104）。必须 GrowAndShrink。
   Actions.AutoSize = true; Actions.AutoSizeMode = AutoSizeMode.GrowAndShrink; Actions.FlowDirection = FlowDirection.LeftToRight; Actions.WrapContents = false;
   Actions.BackColor = AppTheme.Canvas;
   Controls.Add(TitleLabel); Controls.Add(SubLabel); Controls.Add(Actions);
   LayoutHeader();
   Resize += delegate { LayoutHeader(); };
   Actions.SizeChanged += delegate { LayoutHeader(); };
  }

  // 5.25.0：窄宽度下按钮放不下 → 掉到标题下方一行，页头高度跟着长；宽了回到右上角
  protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); LayoutHeader(); }

  void LayoutHeader() {
   if (Actions == null || TitleLabel == null) return;
   bool hasSub = !string.IsNullOrEmpty(SubLabel.Text);   // 5.27.0：不能用 SubLabel.Visible —— 页面还没显示时它恒为 false，会量错
   int leftW = Math.Max(TitleLabel.PreferredWidth, hasSub ? SubLabel.Width : 0);   // 副标题比标题宽时也要算进去
   int need = leftW + Actions.PreferredSize.Width + AppTheme.Px(16);
   if (Width > 0 && Width < need) {
    int y = Math.Max(TitleLabel.Bottom, hasSub ? SubLabel.Bottom : 0) + AppTheme.Px(6);
    Actions.Location = new Point(0, y);
    Height = y + Actions.Height + AppTheme.Px(8);
   } else {
    Actions.Location = new Point(Math.Max(0, Width - Actions.Width), AppTheme.Px(4));
    Height = Math.Max(Math.Max(TitleLabel.Bottom, hasSub ? SubLabel.Bottom : 0), AppTheme.Px(4) + Actions.Height) + AppTheme.Px(8);
   }
  }

 }

 // ---------- 细长状态条（窗口底部） ----------
 public sealed class StatusBar : Panel {
  public readonly Label LeftText = new Label();
  public readonly Label RightText = new Label();
  public StatusBar() {
   Dock = DockStyle.Bottom;
   Height = AppTheme.Px(28);
   BackColor = AppTheme.SurfaceAlt;
   Padding = new Padding(AppTheme.S16, 0, AppTheme.S16, 0);
   LeftText.AutoSize = true; LeftText.Font = AppTheme.Small; LeftText.ForeColor = AppTheme.TextSecondary;
   RightText.AutoSize = true; RightText.Font = AppTheme.Small; RightText.ForeColor = AppTheme.TextTertiary;
   LeftText.Location = new Point(AppTheme.S16, AppTheme.Px(5));
   Controls.Add(LeftText); Controls.Add(RightText);
   Resize += delegate { RightText.Location = new Point(Math.Max(0, Width - RightText.Width - AppTheme.S16), AppTheme.Px(5)); };
    RightText.SizeChanged += delegate { RightText.Location = new Point(Math.Max(0, Width - RightText.Width - AppTheme.S16), AppTheme.Px(5)); };
  }
  protected override void OnPaint(PaintEventArgs e) {
   base.OnPaint(e);
   Draw2.HLine(e.Graphics, 0, Width, 0, AppTheme.Border);
  }
 }

 // ---------- 胶囊标签（示范窗步骤条用）：带 1px 描边，未到达态也看得出边界 ----------
 public sealed class Pill : Control {
  public int Index = 1;
  public bool Active, Done;
  public Pill() {
   AutoSize = false;
   Height = AppTheme.Px(26);
   Font = AppTheme.Small;
   SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint, true);
  }
  protected override void OnPaint(PaintEventArgs e) {
   var g = e.Graphics;
   Color fill = Active ? AppTheme.Accent : (Done ? AppTheme.AccentSoft : AppTheme.Surface);
   Color line = Active ? AppTheme.Accent : (Done ? AppTheme.AccentSoft : AppTheme.BorderStrong);
   Color fg = Active ? Color.White : (Done ? AppTheme.AccentText : AppTheme.TextSecondary);
   var r = new Rectangle(0, 0, Width - 1, Height - 1);
   Draw2.FillRound(g, r, AppTheme.Px(13), fill);
   Draw2.StrokeRound(g, r, AppTheme.Px(13), line);
   string text = Index + "　" + Text;
   var f = Active ? AppTheme.Font(9.5f, FontStyle.Bold) : AppTheme.Small;
   Size sz = TextRenderer.MeasureText(text, f, Size.Empty, TextFormatFlags.NoPadding);
   TextRenderer.DrawText(g, text, f, new Point((Width - sz.Width) / 2, (Height - sz.Height) / 2 - AppTheme.Px(1)), fg, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
  }
 }
}
