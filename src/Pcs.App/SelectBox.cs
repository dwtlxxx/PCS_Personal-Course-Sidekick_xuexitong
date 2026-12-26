using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Pcs {
 // ============ 自绘下拉框 ============
 // 为什么不用 ComboBox：原生箭头在自定义输入壳里会露出一块系统灰 + 黑边，且系统蓝选中态与设计冲突。
 // 这里自己画边框/文字/箭头，弹出层也自绘（圆角 + 悬停高亮），全站一种语言。
 public sealed class SelectBox : Control {
  readonly List<string> items = new List<string>();
  int index = -1;
  bool hover, focused;
  DropPopup popup;
  DateTime lastClosed = DateTime.MinValue;

  public event EventHandler SelectedIndexChanged;

  public SelectBox() {
   SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
    | ControlStyles.UserPaint | ControlStyles.Selectable, true);
   Height = AppTheme.ControlHeight;
   Font = AppTheme.Body;
   ForeColor = AppTheme.TextPrimary;
   BackColor = AppTheme.Surface;
   TabStop = true;
   Cursor = Cursors.Hand;
   Margin = new Padding(0);
   MinimumSize = new Size(AppTheme.Px(120), AppTheme.ControlHeight);
  }

  public IList<string> Items { get { return items; } }

  public int SelectedIndex {
   get { return index; }
   set {
    int v = (items.Count == 0) ? -1 : Math.Max(-1, Math.Min(items.Count - 1, value));
    if (v == index) return;
    index = v; Invalidate();
    var h = SelectedIndexChanged; if (h != null) h(this, EventArgs.Empty);
   }
  }

  public string SelectedItem { get { return (index >= 0 && index < items.Count) ? items[index] : null; } }

  public override string Text {
   get { return SelectedItem ?? ""; }
   set {
    int i = items.IndexOf(value);
    if (i >= 0) SelectedIndex = i;
   }
  }

  public void SetItems(string[] values) {
   items.Clear();
   if (values != null) items.AddRange(values);
   if (index >= items.Count) index = items.Count - 1;
   Invalidate();
  }

  protected override void OnPaint(PaintEventArgs e) {
   var g = e.Graphics;
   g.SmoothingMode = SmoothingMode.AntiAlias;
   g.Clear(Enabled ? AppTheme.Surface : Color.FromArgb(0xF7, 0xF8, 0xFA));
   var r = new Rectangle(0, 0, Width - 1, Height - 1);
   Draw2.StrokeRound(g, r, AppTheme.Px(AppTheme.RadiusControl), (focused || hover) && Enabled ? AppTheme.Accent : AppTheme.BorderStrong);

   string text = SelectedItem ?? "";
   Color fg = Enabled ? AppTheme.TextPrimary : AppTheme.TextDisabled;
   var pad = AppTheme.S10;
   var textRect = new Rectangle(pad, 0, Math.Max(AppTheme.Px(20), Width - pad * 2 - AppTheme.Px(24)), Height);
   TextRenderer.DrawText(g, text, Font, textRect, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.Left);

   // 人字形箭头（两段线，比原生三角轻）
   int cx = Width - AppTheme.Px(16), cy = Height / 2;
   int w = AppTheme.Px(4), h = AppTheme.Px(2);
   using (var pen = new Pen(Enabled ? AppTheme.TextSecondary : AppTheme.TextDisabled, AppTheme.Pxf(1.6f))) {
    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
    g.DrawLines(pen, new Point[] { new Point(cx - w, cy - h), new Point(cx, cy + h), new Point(cx + w, cy - h) });
   }
  }

  protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
  protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
  protected override void OnGotFocus(EventArgs e) { focused = true; Invalidate(); base.OnGotFocus(e); }
  protected override void OnLostFocus(EventArgs e) { focused = false; Invalidate(); base.OnLostFocus(e); }

  protected override void OnMouseDown(MouseEventArgs e) {
   base.OnMouseDown(e);
   Focus();
   if (items.Count == 0) return;
   OpenPopup();
  }

  protected override bool IsInputKey(Keys keyData) {
   Keys k = keyData & Keys.KeyCode;
   return k == Keys.Down || k == Keys.Up || k == Keys.Space || k == Keys.Enter || base.IsInputKey(keyData);
  }

  protected override void OnKeyDown(KeyEventArgs e) {
   base.OnKeyDown(e);
   if (!Enabled) return;
   if (e.KeyCode == Keys.Down) { SelectedIndex = Math.Min(items.Count - 1, index + 1); e.Handled = true; }
   else if (e.KeyCode == Keys.Up) { SelectedIndex = Math.Max(0, index - 1); e.Handled = true; }
   else if (e.KeyCode == Keys.Space || (e.KeyCode == Keys.Enter && popup == null)) { OpenPopup(); e.Handled = true; }
   else if (e.KeyCode == Keys.Escape && popup != null) { ClosePopup(); e.Handled = true; }
  }

  void OpenPopup() {
   if (popup != null) { ClosePopup(); return; }
   popup = new DropPopup(this, items, index);
   popup.Closed += delegate { popup = null; Invalidate(); };
   popup.Picked += delegate(int i) { SelectedIndex = i; ClosePopup(); };
   Rectangle screen = RectangleToScreen(new Rectangle(0, 0, Width, Height));
   popup.ShowBelow(this, screen);
  }

  void ClosePopup() {
   if (popup == null) return;
   var p = popup; popup = null;
   lastClosed = DateTime.Now;
   try { p.Close(); } catch (Exception) { }
  }

  protected override void Dispose(bool disposing) {
   if (disposing) ClosePopup();
   base.Dispose(disposing);
  }

  // ---------- 弹出层：自绘列表，圆角边框、悬停高亮、点空白关闭 ----------
  sealed class DropPopup : Form {
   public event Action<int> Picked;
   readonly ListBox list = new ListBox();
   readonly List<string> items;
   readonly int hoverIndex;
   int hovered = -1;

   public DropPopup(SelectBox owner, IList<string> values, int current) {
    FormBorderStyle = FormBorderStyle.None;
    ShowInTaskbar = false;
    StartPosition = FormStartPosition.Manual;
    BackColor = AppTheme.Surface;
    DoubleBuffered = true;
    items = new List<string>(values);
    hoverIndex = current;

    list.DrawMode = DrawMode.OwnerDrawFixed;
    list.BorderStyle = BorderStyle.None;
    list.Font = AppTheme.Body;
    list.BackColor = AppTheme.Surface;
    list.ForeColor = AppTheme.TextPrimary;
    list.ItemHeight = AppTheme.Px(32);
    list.IntegralHeight = false;
    list.Dock = DockStyle.Fill;
    list.Margin = new Padding(0);
    list.DrawItem += delegate(object s, DrawItemEventArgs e) {
     if (e.Index < 0 || e.Index >= list.Items.Count) return;
     var g = e.Graphics;
     var r = e.Bounds;
     bool sel = e.Index == hovered;
     using (var b = new SolidBrush(sel ? AppTheme.AccentSoft : AppTheme.Surface)) g.FillRectangle(b, r);
     string text = Convert.ToString(list.Items[e.Index]);
     Color fg = sel ? AppTheme.AccentText : AppTheme.TextPrimary;
     TextRenderer.DrawText(g, text, list.Font, new Point(r.X + AppTheme.S12, r.Y + (r.Height - AppTheme.Px(20)) / 2), fg, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    };
    list.MouseMove += delegate(object s, MouseEventArgs e) {
     int i = list.IndexFromPoint(e.Location);
     if (i >= 0 && i != hovered) { hovered = i; list.Invalidate(); }
    };
    list.MouseLeave += delegate { hovered = -1; list.Invalidate(); };
    list.Click += delegate {
     int i = list.SelectedIndex;
     if (i < 0) i = list.IndexFromPoint(list.PointToClient(Cursor.Position));
     if (i >= 0) { var h = Picked; if (h != null) h(i); }
    };
    foreach (var v in items) list.Items.Add(v);
    if (current >= 0 && current < list.Items.Count) list.SelectedIndex = current;
    hovered = current;

    var host = new Panel();
    host.Dock = DockStyle.Fill;
    host.Padding = new Padding(AppTheme.S4);
    host.BackColor = AppTheme.Surface;
    host.Controls.Add(list);
    host.Paint += delegate(object s, PaintEventArgs e) {
     Draw2.StrokeRound(e.Graphics, new Rectangle(0, 0, host.Width - 1, host.Height - 1), AppTheme.Px(AppTheme.RadiusCard), AppTheme.Border);
    };
    Controls.Add(host);
    bool shown = false;
    Shown += delegate { shown = true; };
    Deactivate += delegate { if (shown) Close(); };
   }

   public void ShowBelow(Control owner, Rectangle screenRect) {
    int itemH = AppTheme.Px(32);
    int want = items.Count * itemH + AppTheme.S8;
    Rectangle wa = Screen.FromControl(owner).WorkingArea;
    int spaceBelow = wa.Bottom - screenRect.Bottom - AppTheme.S8;
    int spaceAbove = screenRect.Top - wa.Top - AppTheme.S8;
    int h = Math.Min(want, Math.Max(itemH * 3, Math.Max(spaceBelow, spaceAbove)));
    int y = (spaceBelow >= h || spaceBelow >= spaceAbove) ? screenRect.Bottom + AppTheme.S4 : screenRect.Top - h - AppTheme.S4;
    SetBounds(screenRect.Left, y, screenRect.Width, h);
    Opacity = Motion.Enabled ? 0 : 1;
    Show(owner.FindForm());
    list.Focus();
    Motion.Run(Motion.Fast, delegate(double t) { try { Opacity = t; } catch (Exception) { } }, delegate { try { Opacity = 1; } catch (Exception) { } });
   }
  }
 }
}
