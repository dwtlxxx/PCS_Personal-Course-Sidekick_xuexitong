using System;
using System.Drawing;
using System.Windows.Forms;

namespace Pcs {
 // 5.23.0：记录每个页面上次自动适配时的宽度（避免滚动条出现→Resize→又重置高度的循环）
 public sealed class MainForm : Form {
  public const int DesignWidth = 1196;
  public const int DesignHeight = 853;

  readonly TopTabs nav = new TopTabs();   // 6.0.0：栏目从左侧改到上方
  readonly Panel content = new BufferedPanel();   // 5.30.0：双缓冲，切页/滚动不闪
  readonly StatusBar status = new StatusBar();
  public readonly LongGrassViewModel LongGrass = new LongGrassViewModel();
  public readonly WorkshopViewModel Workshop = new WorkshopViewModel();
  public readonly AnswerViewModel Answer = new AnswerViewModel();
  public readonly SettingsViewModel Settings = new SettingsViewModel();
  readonly UserControl[] pages = new UserControl[4];   // 6.0.0：按需创建，null 表示还没建
  readonly Toast toast = new Toast();
  int currentPage;

  readonly System.Collections.Generic.Dictionary<Control,int> fitWidth = new System.Collections.Generic.Dictionary<Control,int>();

  public MainForm() {
   Text = "PCS 6.6.2 · 课程自动化";
   AppTheme.Apply(this);
   AppIcon.Apply(this);   // 6.5.9：显式装图标（exe 的 /win32icon + 嵌入的 pcs.ico）
   FormBorderStyle = FormBorderStyle.Sizable;
   MaximizeBox = true;
   StartPosition = FormStartPosition.Manual;
   BackColor = AppTheme.Canvas;
   DoubleBuffered = true;
   KeyPreview = true;

   // 按 DPI 放大设计尺寸，并夹到屏幕工作区内（不超出、不压任务栏）
   int w = AppTheme.Px(DesignWidth), h = AppTheme.Px(DesignHeight);
   Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
   if (w > area.Width - AppTheme.Px(24)) w = area.Width - AppTheme.Px(24);
   if (h > area.Height - AppTheme.Px(24)) h = area.Height - AppTheme.Px(24);
   ClientSize = new Size(w, h);
   MinimumSize = new Size(AppTheme.Px(980), AppTheme.Px(640));
   Location = new Point(area.Left + Math.Max(0, (area.Width - Width) / 2), area.Top + Math.Max(0, (area.Height - Height) / 2));

   nav.Items = new string[] { "一键长草", "任务工坊", "答题设置", "设置" };
   nav.Changed += delegate(int i) { ShowPage(i); };

   content.Dock = DockStyle.Fill;
   content.BackColor = AppTheme.Canvas;
   content.Padding = new Padding(AppTheme.S16, AppTheme.S12, AppTheme.S16, AppTheme.S10);

   LongGrass.StateChanged += delegate { UpdateStatus(); };

   // 6.0.0：页面按需创建。构造时只建当前页，切到哪页才建哪页，启动更快
   content.AutoScroll = true;
   content.Resize += delegate { SyncPageSizes(); };

   status.LeftText.Text = "就绪";
   status.RightText.Text = "";   // 5.16.0：删掉过时的 AppData 文案（数据早已在 exe 同目录 个人配置\）

   Controls.Add(content);
   Controls.Add(status);
   Controls.Add(nav);
   ShowPage(0);
  }

  // 5.23.0：页面宽度 = max(可用, 974)；页面高度 = 可用高度，放不下就按内容缺口往下长（配合 content.AutoScroll）。
  void SyncPageSizes() {
   int w = Math.Max(200, content.ClientSize.Width - content.Padding.Horizontal);
   int h = Math.Max(200, content.ClientSize.Height - content.Padding.Vertical);
   int pw = Math.Max(w, AppTheme.Px(600));   // 5.25.0：窄到 620 就触发单列重排；5.27.0 改 600：880 窗口下出竖滚动条后 client 宽 647 → 页 615 刚好不出横滚动条
   // 6.5.6：原来的 803 是「5.21 左导航」时代算的（853−28 状态栏−22 边距）。6.0 改成顶部 56 高 TopTabs 后
   // 可用高只剩 853−56−28−22=747，再拿 803 当下限会凭空多 56px，整页底部（运行记录）被裁在状态栏上沿。
   // 下限按当前真实 chrome 推：设计高 − 顶栏 − 状态栏 − content 上下边距（1x=747；1.5x=1121）。
   int minPageHeight = AppTheme.Px(DesignHeight) - nav.Height - status.Height - content.Padding.Vertical;
   int ph = Math.Max(h, Math.Max(AppTheme.Px(200), minPageHeight));
   foreach (var p in pages) {
    if (p == null) continue;
    if (!p.Visible) {
     // 6.5.6：隐藏页也按当前可用宽高「预排」好（隐藏时量不出内容缺口，显示后的 Sync 再补）。
     // 否则首次 Show 时页面还是 150×150，第一遍量出的缺口是假的大数（160），会把页面撑高、逼出竖滚动条，
     // 滚动条又让可用宽度变窄 26px → 换行更多 → 最终锁在 1138×778，运行记录底部被裁。
     if (p.Width != pw || p.Height != ph) p.Size = new Size(pw, ph);
     fitWidth[p] = pw;
     continue;
    }
    bool sameWidth = fitWidth.ContainsKey(p) && fitWidth[p] == pw;
    int height = Math.Max(ph, sameWidth ? p.Height : 0);
    fitWidth[p] = pw;
    for (int iter = 0; iter < 6; iter++) {
     if (p.Width != pw || p.Height != height) p.Size = new Size(pw, height);
     p.PerformLayout();
     int deficit = ContentDeficit(p);
     if (deficit <= 0) break;
     height += deficit + AppTheme.Px(6);
    }
   }
  }

  // 内容比容器高多少（表布局被挤出行 / 换行文字装不下）
  static int ContentDeficit(Control root) {
   int max = 0;
   foreach (Control c in WalkControls(root)) {
    if (!c.Visible) continue;
    var tlp = c as TableLayoutPanel;
    if (tlp != null) {
     foreach (Control ch in tlp.Controls) {
      if (!ch.Visible) continue;
      if (ch.Bottom > tlp.ClientSize.Height + AppTheme.Px(2)) max = Math.Max(max, ch.Bottom - tlp.ClientSize.Height);
     }
    }
    var l = c as Label;
    if (l != null && !string.IsNullOrEmpty(l.Text)) {
     int lw = Math.Max(1, l.ClientSize.Width - l.Padding.Horizontal);
     Size need = TextRenderer.MeasureText(l.Text, l.Font, new Size(lw, 0), TextFormatFlags.WordBreak);
     if (need.Height > l.ClientSize.Height + AppTheme.Px(2)) max = Math.Max(max, need.Height - l.ClientSize.Height);
    }
   }
   return max;
  }
  static System.Collections.Generic.IEnumerable<Control> WalkControls(Control root) {
   yield return root;
   foreach (Control c in root.Controls) foreach (Control g in WalkControls(c)) yield return g;
  }

  public int CurrentPage { get { return nav.Active; } }

  public void SelectPage(int index) {
   if (index < 0 || index > 3) return;
   if (index == nav.Active) { ShowPage(index); return; }
   nav.Active = index;
   nav.SlideTo(index);
   ShowPage(index);
  }

  // 右下角轻提示（保存成功、已复制这类不需要打断操作的反馈）
  public void Notify(string message) { try { toast.Show(message, this); } catch (Exception) { } }

  // 5.30.0：切页不再用「截图 + 覆盖层淡出」。
  // 原来每次切页：content.DrawToBitmap 拍旧页 → 新页 Visible → 往 AutoScroll 的 content 里塞一个 Dock=Fill 的 PageFade → 每 16ms 重绘（先 Clear 成画布灰再贴旧截图）
  // → 实际看到的是「新页 → 旧页截图 → 淡成灰 → 突然弹回新页」= 大量闪烁。
  // 现在：只切 Visible（content 改成双缓冲），滚动位置回到顶部。
  // 6.0.0：切到哪页才建哪页
  UserControl PageAt(int index) {
   if (pages[index] != null) return pages[index];
   UserControl p;
   if (index == 0) p = new LongGrassView(LongGrass);
   else if (index == 1) p = new WorkshopView(Workshop);
   else if (index == 2) p = new AnswerView(Answer);
   else p = new SettingsView(Settings);
   p.Visible = false;
   p.Dock = DockStyle.None;
   p.Location = new Point(content.Padding.Left, content.Padding.Top);
   content.Controls.Add(p);
   pages[index] = p;
   return p;
  }

  void ShowPage(int index) {
   if (index < 0 || index > 3) return;
   if (currentPage == index && pages[index] != null && pages[index].Visible) { if (index == 0) UpdateStatus(); return; }
   for (int i = 0; i < pages.Length; i++) if (pages[i] != null) pages[i].Visible = i == index;
   PageAt(index).Visible = true;
   currentPage = index;
   try { content.AutoScrollPosition = new Point(0, 0); } catch (Exception) { }   // 每页从顶部开始
   if (index == 0) UpdateStatus();
   try { SyncPageSizes(); } catch (Exception) { }
  }


  // 5.18.0：窗口最小 = 设计尺寸那次（1196×853 client）；再小就裁切 → 不让拉那么小；往上随便拉（百分比布局会跟着伸）
  protected override void OnLoad(EventArgs e) {
   base.OnLoad(e);
   try { MinimumSize = new Size(AppTheme.Px(720), AppTheme.Px(560)); } catch (Exception) { }   // 5.25.0：允许窄到单列重排的宽度   // 5.21.0：允许拉小 → AutoScroll 兜底（设计尺寸 974×803 之下出滚动条，不裁切）
  }

  protected override void OnShown(EventArgs e) {
   base.OnShown(e);
   try { SyncPageSizes(); } catch (Exception) { }   // 5.23.0：Show 之后布局才真生效，这时再量一次内容缺口（构造时量出来是 0）
   if (!Motion.Enabled) return;
   try {
    Opacity = 0;
    Motion.Run(Motion.Slow, delegate(double t) { try { Opacity = Math.Max(0.05, t); } catch (Exception) { } },
     delegate { try { Opacity = 1; } catch (Exception) { } });
   } catch (Exception) { }
  }

  void UpdateStatus() {
   // 6.0.0：每个 tick 都调它。文本没变就别再设一遍，避免无谓的重绘
   string s = "状态：" + LongGrass.StateText + "　·　步骤：" + LongGrass.StepText + "　·　" + LongGrass.KeepAliveText;
   if (status.LeftText.Text == s) return;
   status.LeftText.Text = s;
  }

  // F8 = 停止正在进行的刷课（全窗口生效，与手册里的约定一致）
  protected override void OnKeyDown(KeyEventArgs e) {
   if (e.KeyCode == Keys.F8) {
    if (LongGrass.Running) { LongGrass.Stop(""); UpdateStatus(); Notify("已按 F8 停止运行"); }
    e.Handled = true;
    return;
   }
   base.OnKeyDown(e);
  }

  protected override void OnFormClosing(FormClosingEventArgs e) {
   try { LongGrass.Dispose(); Answer.Dispose(); Settings.Dispose(); } catch (Exception) { }
   base.OnFormClosing(e);
  }
 }
}
