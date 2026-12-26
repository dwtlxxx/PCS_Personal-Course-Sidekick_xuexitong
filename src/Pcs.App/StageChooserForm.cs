using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Pcs {
 // 5.6.0：「示范一次」入口 —— 按学习流程拆成 4 个独立的示范：
 //   ① 播放按钮 → ② 任务点已完成 → ③ 章节测验入口 → ④ 下一节
 // 每一行单独示范 / 清除，互不影响。
 public sealed class StageChooserForm : Form {
  public string ChosenRole = "";
  readonly IHost host;
  readonly string captureMode, inputMode;
  readonly Dictionary<string, Label> statuses = new Dictionary<string, Label>();
  readonly Dictionary<string, Button> clears = new Dictionary<string, Button>();

  static readonly string[][] Info = new string[][] {
   new string[] { Calibration.RolePlay, "① 播放按钮", "视频暂停时，点画面中间那个灰色三角 / 播放键 → 视频开始播放。" },
   new string[] { Calibration.RoleDone, "② 任务点已完成", "视频播完后，视频左上角出现的那句「任务点已完成」。" },
   new string[] { Calibration.RoleQuiz, "③ 章节测验入口", "学习页上写着「章节测验」的那个入口。" },
   new string[] { Calibration.RoleNext, "④ 下一节", "页面最下面那个「下一节」按钮。" }
  };

  public StageChooserForm(IHost host, string captureMode, string inputMode) {
   this.host = host ?? new FakeHost();
   this.captureMode = captureMode; this.inputMode = inputMode;
   Text = "示范一次 · 按流程拆开";
   AppTheme.Apply(this);
   StartPosition = FormStartPosition.CenterParent;
   ClientSize = new Size(AppTheme.Px(1060), AppTheme.Px(620));
   MinimumSize = new Size(AppTheme.Px(980), AppTheme.Px(560));

   var root = new TableLayoutPanel();
   root.Dock = DockStyle.Fill; root.ColumnCount = 1; root.RowCount = 3;
   root.Padding = new Padding(AppTheme.S24);
   root.BackColor = AppTheme.Canvas;
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

   var head = new TableLayoutPanel();
   head.Dock = DockStyle.Top; head.AutoSize = true; head.ColumnCount = 1;
   var title = new Label(); title.Text = "示范一次 · 按流程拆开"; title.AutoSize = true; title.Font = AppTheme.H1; title.ForeColor = AppTheme.TextPrimary; title.Margin = new Padding(0, 0, 0, AppTheme.S4);
   var sub = new Label(); sub.Text = "程序默认按页面文字 / 结构自动识别；哪一步认不出来，就在这里单独示范那一步（运行时用它兜底）。\n点哪一步的「示范」就只示范那一步。"; sub.AutoSize = true; sub.MaximumSize = new Size(AppTheme.Px(1000), 0); sub.Font = AppTheme.Small; sub.ForeColor = AppTheme.TextTertiary;
   head.Controls.Add(title, 0, 0); head.Controls.Add(sub, 0, 1);
   root.Controls.Add(head, 0, 0);

   var table = new TableLayoutPanel();
   table.Dock = DockStyle.Top; table.AutoSize = true; table.ColumnCount = 4; table.Padding = new Padding(0, AppTheme.S12, 0, 0);
   table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
   table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
   table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
   table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
   for (int i = 0; i < Info.Length; i++) {
    string role = Info[i][0];
    var name = Skin.Text(Info[i][1], 11f, AppTheme.TextPrimary); name.Font = AppTheme.Font(11f, FontStyle.Bold); name.Margin = new Padding(0, AppTheme.Px(6), AppTheme.S12, AppTheme.S8);
    // 6.5.6：按钮改自适应后整张表会变宽；描述列 380→260、状态列 300→260，四列（含「清除」可见时）才收得进 1060 宽的弹窗
    var desc = new Label(); desc.Text = Info[i][2]; desc.AutoSize = true; desc.MaximumSize = new Size(AppTheme.Px(260), 0); desc.Font = AppTheme.Small; desc.ForeColor = AppTheme.TextSecondary; desc.Margin = new Padding(0, AppTheme.Px(6), AppTheme.S12, AppTheme.S8);
    var st = new Label(); st.AutoSize = false; st.Width = AppTheme.Px(260); st.Height = AppTheme.Px(24); st.TextAlign = ContentAlignment.MiddleLeft; st.Font = AppTheme.Small; st.ForeColor = AppTheme.TextTertiary; st.Margin = new Padding(0, AppTheme.Px(5), AppTheme.S8, 0);
    statuses[role] = st;
    // 6.5.6：按钮不再写死 150×ButtonHeight（1.5 倍字号下「示范这一步」需要 117~178，余量只剩几像素），按文字自适应
    var btn = Skin.Primary("示范这一步"); btn.Margin = new Padding(0, 0, AppTheme.S6, 0);
    btn.Click += delegate {
     using (var cf = new StageCaptureForm(host, captureMode, inputMode, role)) {
      if (cf.ShowDialog(this) == DialogResult.OK) RefreshStatus(role);
     }
    };
    var clr = Skin.Ghost("清除");   // 6.5.6：写死 72 宽时「清除」可用宽 44 < 文字 54（1.5 倍字号下 66 < 82），会裁字
    clr.AutoSize = true;
    clr.Click += delegate { Calibration.Remove(role); RefreshStatus(role); };
    clears[role] = clr;
    table.Controls.Add(name, 0, i); table.Controls.Add(desc, 1, i); table.Controls.Add(st, 2, i);
    var bf = new FlowLayoutPanel(); bf.AutoSize = true; bf.WrapContents = false; bf.Margin = new Padding(0);
    bf.Controls.Add(btn); bf.Controls.Add(clr);
    table.Controls.Add(bf, 3, i);
   }
   root.Controls.Add(table, 0, 1);

   var foot = new FlowLayoutPanel(); foot.Dock = DockStyle.Fill; foot.AutoSize = true; foot.FlowDirection = FlowDirection.RightToLeft;
   var close = Skin.Ghost("关闭");   // 6.5.6：按文字自适应
   close.AutoSize = true;
   close.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
   foot.Controls.Add(close);
   root.Controls.Add(foot, 0, 2);

   Controls.Add(root);
   foreach (string role in Calibration.Roles) RefreshStatus(role);
  }

  void RefreshStatus(string role) {
   Label st;
   if (!statuses.TryGetValue(role, out st)) return;
   var p = Calibration.Get(role);
   if (p == null) { st.Text = "未示范（自动识别仍可用）"; st.ForeColor = AppTheme.TextTertiary; }
   else if (p.Legacy) { st.Text = "旧版标定，请重新示范"; st.ForeColor = AppTheme.Warn; }
   else if (p.Stale) { st.Text = "已失效，请重新示范"; st.ForeColor = AppTheme.Danger; }
   else { st.Text = "已示范 " + p.AnchorW + "×" + p.AnchorH + (string.IsNullOrEmpty(p.VerifiedAt) ? "" : " ✓"); st.ForeColor = AppTheme.Success; }
   Button clr;
   if (clears.TryGetValue(role, out clr)) clr.Visible = p != null;
  }
 }
}
