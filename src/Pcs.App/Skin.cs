using System;
using System.Drawing;
using System.Windows.Forms;

namespace Pcs {
 // ============ 组件工厂 ============
 // 视图只从这里拿控件；颜色/字号/间距一律来自 AppTheme。
 public static class Skin {
  public static Color Bg { get { return AppTheme.Surface; } }
  public static Color Fg { get { return AppTheme.TextPrimary; } }
  public static Color Muted { get { return AppTheme.TextSecondary; } }
  public static Color Line { get { return AppTheme.Border; } }
  public static Color Accent { get { return AppTheme.Accent; } }
  public static Color Soft { get { return AppTheme.SurfaceAlt; } }

  public static int S(int v) { return AppTheme.Px(v); }
  public static Font F(float pt) { return AppTheme.Font(pt); }
  public static Font Body { get { return AppTheme.Body; } }
  public static Font Title { get { return AppTheme.H1; } }
  public static Font Small { get { return AppTheme.Small; } }
  public static Font LabelFont { get { return AppTheme.Label; } }

  // ---------- 文本 ----------
  public static Label Text(string text, float pt, Color color) {
   var l = new Label();
   l.Text = text; l.AutoSize = true; l.Font = F(pt); l.ForeColor = color;
   l.Margin = new Padding(0, AppTheme.S4, 0, AppTheme.S4);
   l.UseMnemonic = false;
   return l;
  }
  public static Label Hint(string text) {
   var l = new Label();
   l.Text = text ?? ""; l.AutoSize = true; l.Font = AppTheme.Small; l.ForeColor = AppTheme.TextTertiary;
   l.Margin = new Padding(0, AppTheme.S4, 0, 0);
   l.UseMnemonic = false;
   return l;
  }
  // 表单标签：放在与输入框同高的容器里垂直居中（不是靠 margin 硬推，否则整列会往下掉）
  public static Control FieldLabel(string text) {
   var cell = new Panel();
   cell.Dock = DockStyle.Fill;
   cell.MinimumSize = new Size(0, AppTheme.ControlHeight); cell.MaximumSize = new Size(0, AppTheme.ControlHeight);   // 5.13.0：Dock=Fill 的 Panel 默认 100 高 → 行被撑到 100
   cell.Margin = new Padding(0, 0, AppTheme.S8, 0);
   cell.BackColor = Color.Transparent;
   var l = new Label();
   l.Text = text; l.AutoSize = false; l.Dock = DockStyle.Top;
   l.Height = AppTheme.ControlHeight;
   l.TextAlign = ContentAlignment.MiddleLeft;
   l.Font = AppTheme.Label; l.ForeColor = AppTheme.TextSecondary;
   l.Margin = new Padding(0);
   l.UseMnemonic = false;
   cell.Controls.Add(l);
   return cell;
  }

  // ---------- 输入壳：白底、1px 边框、4px 圆角，内部控件垂直居中 ----------
  public sealed class ShellPanel : Panel {
   public ShellPanel(Control child) {
    BackColor = AppTheme.Surface;
    Padding = new Padding(AppTheme.S10, 0, AppTheme.S10, 0);
    Margin = new Padding(0);
    Controls.Add(child);
    SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
    child.GotFocus += delegate { Invalidate(); };
    child.LostFocus += delegate { Invalidate(); };
    Layout += delegate { Center(child); };
    Resize += delegate { Center(child); };
   }
   public Control Child { get { return Controls.Count > 0 ? Controls[0] : null; } }
   void Center(Control child) {
    if (child == null) return;
    int w = Math.Max(AppTheme.Px(60), ClientSize.Width - Padding.Left - Padding.Right);
    int h = child.Height;
    child.Bounds = new Rectangle(Padding.Left, Math.Max(0, (ClientSize.Height - h) / 2), w, h);
   }
   protected override void OnPaint(PaintEventArgs e) {
    base.OnPaint(e);
    bool focus = Child != null && Child.Focused;
    Draw2.StrokeRound(e.Graphics, new Rectangle(0, 0, Width - 1, Height - 1), AppTheme.Px(AppTheme.RadiusControl), focus ? AppTheme.Accent : AppTheme.BorderStrong);
   }
  }

  // ---------- 表单：标签列 + 控件列（控件下面可带一句说明） ----------
  public static TableLayoutPanel Form() {
   var g = new TableLayoutPanel();
   g.Dock = DockStyle.Top; g.AutoSize = true; g.ColumnCount = 2;
   g.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, AppTheme.Px(108)));
   g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
   g.Padding = new Padding(0);
   g.Margin = new Padding(0);
   return g;
  }
  public static void AddRow(TableLayoutPanel grid, string label, Control field, string hint) {
   int r = grid.RowCount;
   grid.RowCount = r + 1;
   grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   var cell = new TableLayoutPanel();
   cell.ColumnCount = 1; cell.Dock = DockStyle.Fill; cell.AutoSize = true; cell.AutoSizeMode = AutoSizeMode.GrowAndShrink; cell.MinimumSize = new Size(0, AppTheme.ControlHeight); cell.Margin = new Padding(0, 0, 0, AppTheme.S4);
   cell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   if (field.Dock == DockStyle.None) field.Dock = DockStyle.Top;
   cell.Controls.Add(field, 0, 0);
   if (!string.IsNullOrEmpty(hint)) {
    Label h = Hint(hint);
    cell.RowCount = 2;
    cell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    cell.Controls.Add(h, 0, 1);
    EventHandler fix = delegate {
     int w = cell.ClientSize.Width - AppTheme.S8;
     if (w > AppTheme.Px(140) && h.MaximumSize.Width != w) h.MaximumSize = new Size(w, 0);
    };
    cell.SizeChanged += fix;
    cell.HandleCreated += fix;
   }
   grid.Controls.Add(FieldLabel(label), 0, r);
   grid.Controls.Add(cell, 1, r);
  }
  public static void Row(TableLayoutPanel grid, string label, Control field, string hint) { AddRow(grid, label, field, hint); }
  public static void Row(TableLayoutPanel grid, string label, Control field) { AddRow(grid, label, field, null); }
  public static TableLayoutPanel Params(int labelWidth) {
   var g = new TableLayoutPanel();
   g.Dock = DockStyle.Top; g.AutoSize = true; g.ColumnCount = 2;
   g.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, AppTheme.Px(labelWidth)));
   g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
   g.Padding = new Padding(0); g.Margin = new Padding(0);
   return g;
  }
  // 控件 + 说明（兼容旧调用）
  public static Control Field(Control field, string hint) {
   var cell = new TableLayoutPanel();
   cell.ColumnCount = 1; cell.Dock = DockStyle.Fill; cell.AutoSize = true; cell.Margin = new Padding(0);
   cell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   cell.Controls.Add(field, 0, 0);
   if (!string.IsNullOrEmpty(hint)) {
    Label h = Hint(hint);
    cell.RowCount = 2;
    cell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    cell.Controls.Add(h, 0, 1);
   }
   return cell;
  }

  // ---------- 卡片 ----------
  public static CardPanel Card(string title) { return new CardPanel(title, null); }
  public static CardPanel Card(string title, string caption) { return new CardPanel(title, caption); }
  public static Panel Content(CardPanel card) { return card.Body; }

  // ---------- 按钮 ----------
  public static Button Primary(string text) { return new FlatButton(text, FlatButton.Kind.Primary); }
  public static Button Ghost(string text) { return new FlatButton(text, FlatButton.Kind.Ghost); }
  public static Button Quiet(string text) { return new FlatButton(text, FlatButton.Kind.Quiet); }
  public static Button Danger(string text) { return new FlatButton(text, FlatButton.Kind.Danger); }
  public static Button Cta(string text) { var b = Primary(text); b.AutoSize = false; b.Size = new Size(AppTheme.Px(150), AppTheme.Px(44)); return b; }
  public static void SetPrimary(Button b, bool primary) {
   var fb = b as FlatButton;
   if (fb != null) { fb.SetKind(primary ? FlatButton.Kind.Primary : FlatButton.Kind.Ghost); return; }
   if (b == null) return;
   b.BackColor = primary ? AppTheme.Accent : AppTheme.Surface;
   b.ForeColor = primary ? Color.White : AppTheme.TextPrimary;
  }

  // ---------- 输入控件 ----------
  public static TextBox Input(string value) {
   var t = new TextBox();
   t.Text = value ?? "";
   t.BorderStyle = BorderStyle.None;
   t.Font = AppTheme.Body;
   t.BackColor = AppTheme.Surface;
   t.ForeColor = AppTheme.TextPrimary;
   t.Margin = new Padding(0);
   return t;
  }
  public static Control InputShell(Control child, int height) {
   var shell = new ShellPanel(child);
   shell.Height = height > 0 ? height : AppTheme.ControlHeight;
   shell.Dock = DockStyle.Top;
   return shell;
  }
  // 自绘下拉（SelectBox）：边框/箭头/弹出层都是设计系统里的样式，不用系统控件
  public static SelectBox Combo(string[] items) {
   var c = new SelectBox();
   c.SetItems(items);
   if (c.Items.Count > 0) c.SelectedIndex = 0;
   return c;
  }
  public static NumericUpDown Number(int value, int min, int max) {
   var n = new NumericUpDown();
   n.Minimum = min; n.Maximum = max;
   n.Value = Math.Max(min, Math.Min(max, value));
   n.Font = AppTheme.Body; n.BorderStyle = BorderStyle.None; n.BackColor = AppTheme.Surface; n.Margin = new Padding(0);
   n.TextAlign = HorizontalAlignment.Left;
   n.Width = AppTheme.Px(90);
   // 隐藏原生上下箭头控件（UpDownButtons），避免系统灰块+黑边
   try { if (n.Controls.Count > 0) n.Controls[0].Visible = false; } catch (Exception) { }
   return n;
  }
  public static CheckBox Check(string text, bool value) {
   var c = new CheckBox();
   c.Text = text; c.Checked = value; c.AutoSize = true;
   c.Font = AppTheme.Body; c.ForeColor = AppTheme.TextPrimary;
   c.FlatStyle = FlatStyle.Flat;
   c.BackColor = AppTheme.Surface;
   c.Margin = new Padding(0, AppTheme.S4, AppTheme.S16, AppTheme.S4);
   return c;
  }

  // ---------- 列表 / 日志 ----------
  public static ListBox PlainList() {
   var l = new FlatList();
   l.Dock = DockStyle.Fill;
   return l;
  }
  public static CheckedListBox CheckList() {
   var l = new FlatCheckList();
   l.Dock = DockStyle.Fill;
   return l;
  }
  // 带 1px 边框 + 圆角的内嵌面（多行只读框、结果区用）
  public static Control Outlined(Control inner, int pad) {
   var shell = new Panel();
   shell.BackColor = AppTheme.Surface;
   shell.Padding = new Padding(pad, pad, pad, pad);
   inner.Dock = DockStyle.Fill;
   inner.Margin = new Padding(0);
   shell.Controls.Add(inner);
   shell.Paint += delegate(object s2, PaintEventArgs e2) {
    Draw2.StrokeRound(e2.Graphics, new Rectangle(0, 0, shell.Width - 1, shell.Height - 1), AppTheme.Px(AppTheme.RadiusControl), AppTheme.Border);
   };
   return shell;
  }
  public static LogView LogBox(string emptyText) {
   var l = new LogView();
   l.EmptyText = string.IsNullOrEmpty(emptyText) ? "尚无记录" : emptyText;
   l.Dock = DockStyle.Fill;
   return l;
  }
  public static void AddLog(ListBox box, string line) {
   var lv = box as LogView;
   if (lv != null) { lv.Add(line); return; }
   box.Items.Add(line);
   while (box.Items.Count > 300) box.Items.RemoveAt(0);
   if (box.Items.Count > 0) box.TopIndex = box.Items.Count - 1;
  }

  // 页面底部收口条：顶部 1px 分隔线 + 左提示 + 右快捷键说明
  public static Panel Footer(string left, string right) {
   var bar = new Panel();
   bar.Dock = DockStyle.Bottom;
   bar.Height = AppTheme.Px(40);
   bar.BackColor = AppTheme.Canvas;
   bar.Margin = new Padding(0);
   var l = new Label();
   l.Text = left ?? ""; l.AutoSize = true; l.Font = AppTheme.Small; l.ForeColor = AppTheme.TextTertiary;
   l.Location = new Point(0, AppTheme.Px(12));
   var r = new Label();
   r.Text = right ?? ""; r.AutoSize = true; r.Font = AppTheme.Small; r.ForeColor = AppTheme.TextTertiary;
   bar.Controls.Add(l); bar.Controls.Add(r);
   // 5.25.0：窄宽度下左右两段会压在一起 → 右边那段掉到下一行，条高跟着长
   Action place = delegate {
    int need = l.Width + r.Width + AppTheme.Px(16);
    if (bar.Width > 0 && bar.Width < need) {
     int y2 = AppTheme.Px(12) + l.Height + AppTheme.Px(2);
     r.Location = new Point(0, y2);
     int h2 = y2 + r.Height + AppTheme.Px(6);
     if (bar.Height != h2) bar.Height = h2;
    } else {
     r.Location = new Point(Math.Max(0, bar.Width - r.Width), AppTheme.Px(12));
     if (bar.Height != AppTheme.Px(40)) bar.Height = AppTheme.Px(40);
    }
   };
   bar.Resize += delegate { place(); };
   r.SizeChanged += delegate { place(); };
   l.SizeChanged += delegate { place(); };
   bar.Paint += delegate(object s2, PaintEventArgs e2) {
    using (var pen = new Pen(AppTheme.Border, 1f)) e2.Graphics.DrawLine(pen, 0, 0, bar.Width, 0);
   };
   return bar;
  }

  public static GraphicsPathProxy Rounded(Rectangle r, int radius) { return new GraphicsPathProxy(r, radius); }
  // 兼容旧签名（返回可绘制路径）
  public sealed class GraphicsPathProxy : IDisposable {
   public readonly System.Drawing.Drawing2D.GraphicsPath Path;
   public GraphicsPathProxy(Rectangle r, int radius) { Path = Draw2.Round(r, radius); }
   public void Dispose() { Path.Dispose(); }
   public static implicit operator System.Drawing.Drawing2D.GraphicsPath(GraphicsPathProxy p) { return p.Path; }
  }
 }
}
