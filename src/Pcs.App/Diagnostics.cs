using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows.Forms;

using System.Reflection;

namespace Pcs {
 // 5.24.0：构造注入用的替身（只记调用）
 sealed class FakeStore : IStore {
  public string Root { get; set; }
  public string Data { get { return Root; } }
  public System.Collections.Generic.Dictionary<string,string> Read(string path) { return new System.Collections.Generic.Dictionary<string,string>(); }
  public string Get(System.Collections.Generic.Dictionary<string,string> d, string k, string fallback) { return fallback; }
  public int Num(System.Collections.Generic.Dictionary<string,string> d, string k, int def) { return def; }
  public void Atomic(string path, string text) { }
 }
 sealed class FakeAi : IAnswerEngine {
  public int Calls;
  public AiOutcome Ask(Bitmap shot, AiRequest settings, System.Threading.CancellationToken token) { Calls++; return new AiOutcome(); }
 }
 sealed class FakePreflight : IPreflight {
  public int Calls;
  public string Summary(System.Collections.Generic.List<CheckRow> items) { Calls++; return "fake-summary"; }
  public bool CanStart(System.Collections.Generic.List<CheckRow> items) { Calls++; return true; }
 }
 sealed class FakeCoach : ICoachService {
  public List<CoursePilot.Coaching.Candidate> Top(Bitmap scene, Bitmap template, Rectangle roi, double threshold, int max) { return new List<CoursePilot.Coaching.Candidate>(); }
  public Bitmap Crop(Bitmap scene, Rectangle region) { return new Bitmap(Math.Max(1, region.Width), Math.Max(1, region.Height)); }
  public double Separability(List<CoursePilot.Coaching.Candidate> candidates) { return 0; }
  public string Conclusion(List<CoursePilot.Coaching.Candidate> candidates, double minSeparability) { return "fake"; }
 }

 // 5.22.0：从 Program.cs 抽出来的界面审计 / 诊断 / 自测辅助（原来 1000+ 行挤在一起）
 static partial class Program {
  static Button FindButton(Control root, string text) {
   foreach (Control c in All(root)) {
    var b = c as Button;
    if (b != null && b.Text == text) return b;
   }
   return null;
  }

  // 几何审计：交互控件必须有可用尺寸、在窗口内、未被遮挡。
  // 禁用不再算失败（开始/停止按条件灰掉是设计），但会记录一行说明。
  static int GeometryAudit(Form form, string page, StringBuilder report) {
   int bad = 0;
   Point formOrigin = form.PointToScreen(Point.Empty);
   Rectangle client = new Rectangle(formOrigin, form.ClientSize);
   foreach (Control c in All(form)) {
    if (!c.Visible) continue;
    bool interactive = c is Button || c is TextBox || c is ComboBox || c is SelectBox || c is CheckBox || c is ListBox || c is CheckedListBox || c is NumericUpDown || c is NavRail || c is TopTabs || c is PictureBox;
    if (!interactive) continue;
    Rectangle r = new Rectangle(c.PointToScreen(Point.Empty), c.Size);
    Control scope = c;
    while (scope.Parent != null && !(scope is UserControl) && !(scope is Form)) scope = scope.Parent;
    Rectangle allowed = client;
    if (scope is UserControl) allowed = new Rectangle(scope.PointToScreen(Point.Empty), ((UserControl)scope).ClientSize);
    if (c.Width < AppTheme.Px(24) || c.Height < AppTheme.Px(18)) { report.AppendLine("GEOM-SMALL " + page + " " + c.GetType().Name + " text=" + c.Text + " size=" + c.Size); bad++; }
    else if (!allowed.Contains(r)) { report.AppendLine("GEOM-OUTSIDE " + page + " " + c.GetType().Name + " text=" + c.Text + " rect=" + r + " scope=" + allowed); bad++; }
    if (Occluded(c)) { report.AppendLine("GEOM-OCCLUDED " + page + " " + c.GetType().Name + " text=" + c.Text); bad++; }
   }
   // 表布局里被挤出可视区的行（参数组被压扁就是这个症状）
   foreach (Control c in All(form)) {
    var tlp = c as TableLayoutPanel;
    if (tlp == null || tlp.AutoSize) continue;
    foreach (Control child in tlp.Controls) {
     if (!child.Visible) continue;
     if (child.Bottom > tlp.ClientSize.Height + AppTheme.Px(3) || child.Right > tlp.ClientSize.Width + AppTheme.Px(3)) {
      report.AppendLine("GEOM-ROWS-CLIPPED " + page + " tlp=" + tlp.Name + " child=" + child.GetType().Name + " bottom=" + child.Bottom + " right=" + child.Right + " tlpClient=" + tlp.ClientSize);
      bad++;
     }
    }
   }
   return bad;
  }

  // 5.19.0：两两控件矩形相交 → 叠字/叠控件。之前的审计没查这个，5.15 的 hint 叠字就是这样漏掉的。
  static int OverlapAudit(Form form, string page, StringBuilder report) {
   int bad = 0;
   var list = new List<Control>();
   foreach (Control c in All(form)) {
    if (!c.Visible || c.Width < 2 || c.Height < 2) continue;
    if (c is Label || c is Button || c is TextBox || c is ComboBox || c is SelectBox || c is CheckBox || c is ListBox || c is CheckedListBox || c is NumericUpDown || c is LinkLabel || c is PictureBox) list.Add(c);
   }
   for (int i = 0; i < list.Count; i++) for (int j = i + 1; j < list.Count; j++) {
    Control a = list[i], b = list[j];
    if (IsAncestor(a, b) || IsAncestor(b, a)) continue;
    Rectangle ra = ClipToAncestors(a);
    Rectangle rb = ClipToAncestors(b);
    Rectangle inter = Rectangle.Intersect(ra, rb);
    if (inter.Width <= 2 || inter.Height <= 2) continue;
    if (ra.Contains(rb) || rb.Contains(ra)) continue;   // 占位层整块盖住（resultEmpty / stepsEmpty）是有意的
    report.AppendLine("GEOM-OVERLAP " + page + " " + a.GetType().Name + "[" + Clip(a.Text) + "] x " + b.GetType().Name + "[" + Clip(b.Text) + "] " + inter);
    bad++;
   }
   return bad;
  }
  // 5.25.0：被父容器裁掉的部分不算可见 —— 滚动区域里滚出去的内容不算重叠
  static Rectangle ClipToAncestors(Control c) {
   Rectangle r = new Rectangle(c.PointToScreen(Point.Empty), c.Size);
   for (Control p = c.Parent; p != null; p = p.Parent) {
    r = Rectangle.Intersect(r, new Rectangle(p.PointToScreen(Point.Empty), p.ClientSize));
    if (r.Width <= 0 || r.Height <= 0) return Rectangle.Empty;
   }
   return r;
  }
  static bool IsAncestor(Control a, Control b) { for (Control p = b.Parent; p != null; p = p.Parent) if (p == a) return true; return false; }

  static bool Occluded(Control c) {
   Point center = new Point(c.Width / 2, c.Height / 2);
   Rectangle screen = new Rectangle(c.PointToScreen(center), new Size(1, 1));
   Control parent = c.Parent;
   if (parent == null) return false;
   for (int i = 0; i < parent.Controls.Count; i++) {
    Control s = parent.Controls[i];
    if (s == c || !s.Visible) continue;
    if (s.GetType() == c.GetType() && s.Text == c.Text) continue;
    Rectangle sr = new Rectangle(s.PointToScreen(Point.Empty), s.Size);
    if (!sr.Contains(screen)) continue;
    int ci = parent.Controls.GetChildIndex(c);
    int si = parent.Controls.GetChildIndex(s);
    if (si < ci) return true;
   }
   return false;
  }

  // 文字审计：标签被换行/截断、列表项超出宽度、按钮文字放不下，都算失败
  static int TextAudit(Form form, string page, StringBuilder report) {
   int bad = 0;
   foreach (Control c in All(form)) {
    if (!c.Visible) continue;
    if (c is Label) {
     var l = (Label)c;
     if (string.IsNullOrEmpty(l.Text)) continue;
     bool intentionalWrap = l.MaximumSize.Width > 0 || l.Text.IndexOf('\n') >= 0;
     Size one = TextRenderer.MeasureText(l.Text, l.Font, Size.Empty, TextFormatFlags.NoPadding);
     if (l.AutoSize) {
      if (!intentionalWrap && l.Width > 0 && one.Width > l.Width + AppTheme.Px(2)) {
       report.AppendLine("TEXT-WRAP " + page + " label=[" + Clip(l.Text) + "] need=" + one.Width + " actual=" + l.Width); bad++;
      }
     } else {
      // 多行标签（高度够放两行以上）是故意用换行展示的，不算截断
      Size line = TextRenderer.MeasureText("测", l.Font, Size.Empty, TextFormatFlags.NoPadding);
      bool multiline = l.ClientSize.Height >= line.Height * 2;
      if (!multiline && one.Width > l.ClientSize.Width + AppTheme.Px(2) && !l.AutoEllipsis) {
       report.AppendLine("TEXT-CLIP " + page + " label=[" + Clip(l.Text) + "] need=" + one.Width + " width=" + l.ClientSize.Width); bad++;
      }
     }
    }
    var lb = c as ListBox;
    if (lb != null) { bad += ItemAudit(lb, lb.HorizontalScrollbar, page, lb.Font, report); }
    var clb = c as CheckedListBox;
    if (clb != null) { bad += ItemAudit(clb, clb.HorizontalScrollbar, page, clb.Font, report); }
    var b = c as Button;
    if (b != null && !string.IsNullOrEmpty(b.Text) && b.Enabled) {
     Size need = TextRenderer.MeasureText(b.Text, b.Font, Size.Empty, TextFormatFlags.NoPadding);
     int avail = b.ClientSize.Width - (b.Padding.Left + b.Padding.Right);
     if (need.Width > avail + AppTheme.Px(2)) { report.AppendLine("TEXT-BTN " + page + " [" + b.Text + "] need=" + need.Width + " avail=" + avail); bad++; }
    }
   }
   return bad;
  }

  // 5.23.0：严格文字截断审计 —— 原来的 TextAudit 对 AutoEllipsis / 多行 / MaximumSize 的 Label 一律放过，
  // 结果 gateText（36 高、需要 63）和标定那行（固定 72、内容 155）全被漏掉。这里按「在现有宽度下换行要多少高」直接量。
  static int TextCutAudit(Form form, string page, StringBuilder report) {
   int bad = 0;
   foreach (Control c in All(form)) {
    if (!c.Visible) continue;
    var l = c as Label;
    if (l != null && !string.IsNullOrEmpty(l.Text)) {
     int w = Math.Max(1, l.ClientSize.Width - l.Padding.Horizontal);
     Size need = TextRenderer.MeasureText(l.Text, l.Font, new Size(w, 0), TextFormatFlags.WordBreak);
     if (need.Height > l.ClientSize.Height + AppTheme.Px(3)) {
      report.AppendLine("TEXT-CUT " + page + " label=[" + Clip(l.Text) + "] needH=" + need.Height + " actualH=" + l.ClientSize.Height + " width=" + w + " ellipsis=" + l.AutoEllipsis);
      bad++;
     }
    }
    // 控件跑出父容器客户区（被父容器裁掉）
    if (c.Parent != null && !(c is Form) && c.Parent.ClientSize.Width > 0) {
     bool scrollable = false;
     for (Control q = c.Parent; q != null; q = q.Parent) { var sp = q as ScrollableControl; if (sp != null && sp.AutoScroll) { scrollable = true; break; } }
     if (!scrollable && (c.Right > c.Parent.ClientSize.Width + AppTheme.Px(4) || c.Bottom > c.Parent.ClientSize.Height + AppTheme.Px(4))) {
      var pt = c.Parent;
      while (pt != null && !(pt is UserControl) && !(pt is Form) && pt.ClientSize.Height <= AppTheme.Px(60)) pt = pt.Parent;  // 跳过内容高度就是子控件高度的容器
      report.AppendLine("GEOM-CHILD-OUT " + page + " " + c.GetType().Name + "[" + Clip(c.Text) + "] right=" + c.Right + " bottom=" + c.Bottom + " parent=" + c.Parent.GetType().Name + " " + c.Parent.ClientSize);
      bad++;
     }
    }
   }
   return bad;
  }

  static int ItemAudit(ListBox lb, bool hScroll, string page, Font font, StringBuilder report) {
   if (hScroll) return 0;
   if (lb is LogView) return 0;   // 5.6.0：LogView 已改为自动换行（OwnerDrawVariable），不再要求不换行 */

   int max = 0; string who = "";
   foreach (object item in lb.Items) {
    string t = item == null ? "" : item.ToString();
    int w = TextRenderer.MeasureText(t, font, Size.Empty, TextFormatFlags.NoPadding).Width;
    if (w > max) { max = w; who = t; }
   }
   if (max > lb.ClientSize.Width - AppTheme.Px(6)) {
    report.AppendLine("TEXT-ITEM " + page + " [" + Clip(who) + "] need=" + max + " width=" + lb.ClientSize.Width);
    return 1;
   }
   return 0;
  }

  // 5.26.0：架构守卫 —— 这个类型（含泛型参数/数组元素）是不是 Core 的类型
  static bool TypeTouchesCore(Type t) {
   if (t == null) return false;
   if (t.Namespace != null && t.Namespace.StartsWith("CoursePilot")) return true;
   if (t.IsArray) return TypeTouchesCore(t.GetElementType());
   if (t.IsGenericType) { foreach (Type a in t.GetGenericArguments()) if (TypeTouchesCore(a)) return true; }
   return false;
  }
  static string Clip(string s) {
   if (s == null) return "";
   s = s.Replace("\r", " ").Replace("\n", "\\n");
   return s.Length > 40 ? s.Substring(0, 40) + "…" : s;
  }

  static int InspectControls(Control root, StringBuilder report) {
   int checks = 0;
   foreach (Control c in All(root)) {
    checks++;
    if (c is TextBox || c is ComboBox || c is SelectBox || c is Button || c is CheckBox || c is ListBox || c is CheckedListBox || c is NumericUpDown) {
     checks++;
     if (!c.TabStop && !(c is ListBox) && !(c is CheckedListBox) && !(c is TextBox)) { report.AppendLine("TABSTOP missing: " + c.GetType().Name + " " + c.Text); }
    }
   }
   return checks;
  }

  static System.Collections.Generic.IEnumerable<Control> All(Control root) {
   foreach (Control c in root.Controls) { yield return c; foreach (Control d in All(c)) yield return d; }
  }

  static void Pump() { for (int i = 0; i < 8; i++) Application.DoEvents(); }

  // ---------------- 界面度量诊断 ----------------
  static void DiagLine(string path, string line) {
   try { File.AppendAllText(path + ".trace", line + Environment.NewLine, new UTF8Encoding(false)); } catch (Exception) { }
  }

  static int UiDiag(string path) {
   var sb = new StringBuilder();
   try { File.WriteAllText(path, "", new UTF8Encoding(false)); } catch (Exception) { }
   DiagLine(path, "PCS UI-DIAG " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
   DiagLine(path, "dataRoot=" + CoursePilot.Store.Root);
   try { RealUiDiag(path, sb); } catch (Exception ex) { DiagLine(path, "EXCEPTION " + ex.GetType().Name + ": " + ex.Message + Environment.NewLine + ex.StackTrace); return 2; }
   return 0;
  }

  static void RealUiDiag(string path, StringBuilder sb) {
   DiagLine(path, "begin");
   sb.AppendLine("dpi=" + Dpi() + " dpiScale=" + AppTheme.DpiScale.ToString("0.00") + " screen=" + Screen.PrimaryScreen.Bounds.Width + "x" + Screen.PrimaryScreen.Bounds.Height + " workarea=" + Screen.PrimaryScreen.WorkingArea.Width + "x" + Screen.PrimaryScreen.WorkingArea.Height);
   using (var form = new MainForm()) {
    DiagLine(path, "ctor client=" + form.ClientSize + " autoscale=" + form.AutoScaleMode + " dims=" + form.AutoScaleDimensions + " current=" + form.CurrentAutoScaleDimensions);
    form.Show();
    Pump();
    sb.AppendLine("form client=" + form.ClientSize + " autoscale=" + form.AutoScaleMode + " dims=" + form.AutoScaleDimensions + " current=" + form.CurrentAutoScaleDimensions);
    DiagLine(path, "shown client=" + form.ClientSize);
    for (int page = 0; page < 4; page++) {
     form.SelectPage(page);
     Pump();
     sb.AppendLine("=== PAGE " + page + " ===");
     DumpControl(form, sb, 0);
     DiagLine(path, "page " + page + " dumped chars=" + sb.Length);
     { var rb = new StringBuilder(); int ov = OverlapAudit(form, "diag", rb); sb.AppendLine("DIAGOVERLAP page=" + page + " count=" + ov); sb.AppendLine(rb.ToString()); }
    }
    // 5.27.0：窄窗口（880×800）也 dump 一份，看单列重排后的几何
    form.ClientSize = new Size(AppTheme.Px(880), AppTheme.Px(800)); Pump();
    for (int page = 0; page < 4; page++) {
     form.SelectPage(page); Pump();
     sb.AppendLine("=== NARROW PAGE " + page + " ===");
     DumpControl(form, sb, 0);
    }
    using (var fake = new FakeHost()) {
     fake.Connected = true;
     using (var demo = new DemoForm(fake, Options.CaptureModes[0], Options.InputModes[0])) {
      demo.Show();
      Pump();
      sb.AppendLine("=== DEMO client=" + demo.ClientSize + " ===");
      DumpControl(demo, sb, 0);
      demo.Hide();
     }
    }
    form.Hide();
   }
   File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
   Console.WriteLine("ui-diag=" + path);
  }

  static int Dpi() {
   try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return (int)Math.Round(g.DpiX); } catch (Exception) { return 0; }
  }

  static void DumpControl(Control c, StringBuilder sb, int depth) {
   string pad = new string(' ', depth * 2);
   string text = (c.Text ?? "").Replace("\r", " ").Replace("\n", "\\n");
   if (text.Length > 60) text = text.Substring(0, 60) + "…";
   sb.AppendLine(pad + c.GetType().Name + " text=[" + text + "] bounds=" + c.Bounds + " client=" + c.ClientSize + " pref=" + c.PreferredSize + " font=" + c.Font.SizeInPoints.ToString("0.0") + "pt autosize=" + c.AutoSize + " max=" + c.MaximumSize + " dock=" + c.Dock + " enabled=" + c.Enabled);
   if (c is Label && !string.IsNullOrEmpty(text)) {
    var lab = (Label)c;
    Size wr = TextRenderer.MeasureText(lab.Text, lab.Font, new Size(Math.Max(1, lab.ClientSize.Width - lab.Padding.Horizontal), 0), TextFormatFlags.WordBreak);
    sb.AppendLine(pad + "  LABELWRAP wrappedNeedH=" + wr.Height + " actualH=" + lab.ClientSize.Height + " wrappedNeedW=" + wr.Width + " ellipsis=" + lab.AutoEllipsis);
   }
   var tlp = c as TableLayoutPanel;
   if (tlp != null) {
    string cols = "";
    for (int i = 0; i < tlp.ColumnCount; i++) { SizeType t = SizeType.Absolute; float w = 0; if (i < tlp.ColumnStyles.Count) { t = tlp.ColumnStyles[i].SizeType; w = tlp.ColumnStyles[i].Width; } cols += " col" + i + "=" + t + ":" + w.ToString("0"); }
    sb.AppendLine(pad + "  TLP cols=" + tlp.ColumnCount + cols + " rows=" + tlp.RowCount);
    try { var rh = tlp.GetRowHeights(); var cw = tlp.GetColumnWidths(); for (int i = 0; i < rh.Length; i++) sb.AppendLine(pad + "  rowH" + i + "=" + rh[i] + (i < cw.Length ? " colW" + i + "=" + cw[i] : "")); } catch (Exception) { }
   }
   foreach (Control child in c.Controls) DumpControl(child, sb, depth + 1);
  }
 
 }
}
