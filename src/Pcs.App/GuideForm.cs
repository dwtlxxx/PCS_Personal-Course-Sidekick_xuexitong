using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Pcs {
 // 基础配置引导：首次启动后可走一遍，也能随时从「设置」重开。
 // 目标不是讲完所有功能，而是把「第一次用要做哪几件事」按顺序说清楚；任何时候可以跳过。
 public sealed class GuideForm : Form {
  sealed class Page { public string Title; public string Body; }

  readonly List<Page> pages = new List<Page>();
  readonly Label stepLabel = new Label();
  readonly Label titleLabel = new Label();
  readonly Label bodyLabel = new Label();
  readonly FlowLayoutPanel chips = new FlowLayoutPanel();
  readonly Button prev, next, skip;
  int index;

  public bool Finished { get; private set; }

  public GuideForm() {
   Text = "基础配置引导（5 步）";
   AppTheme.Apply(this);
   ClientSize = new Size(AppTheme.Px(760), AppTheme.Px(520));
   MinimumSize = new Size(AppTheme.Px(680), AppTheme.Px(460));
   StartPosition = FormStartPosition.CenterScreen;
   FormBorderStyle = FormBorderStyle.FixedDialog;
   MaximizeBox = false; MinimizeBox = false;

   BuildPages();

   var root = new TableLayoutPanel();
   root.Dock = DockStyle.Fill; root.ColumnCount = 1; root.RowCount = 4;
   root.Padding = new Padding(AppTheme.S24, AppTheme.S20, AppTheme.S24, AppTheme.S16);
   root.BackColor = AppTheme.Surface;
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

   stepLabel.AutoSize = true; stepLabel.Font = AppTheme.Small; stepLabel.ForeColor = AppTheme.TextTertiary;
   stepLabel.Margin = new Padding(0, 0, 0, AppTheme.S4);
   stepLabel.Text = "第 1 / 5 步";

   chips.Dock = DockStyle.Fill; chips.AutoSize = true; chips.WrapContents = false; chips.Margin = new Padding(0, 0, 0, AppTheme.S12);
   for (int i = 0; i < pages.Count; i++) {
    var dot = new Label();
    dot.AutoSize = true; dot.Font = AppTheme.Small;
    dot.Padding = new Padding(AppTheme.Px(10), AppTheme.Px(4), AppTheme.Px(10), AppTheme.Px(4));
    dot.Margin = new Padding(0, 0, AppTheme.S8, 0);
    dot.Text = (i + 1).ToString();
    chips.Controls.Add(dot);
   }

   titleLabel.AutoSize = true; titleLabel.Font = AppTheme.H1; titleLabel.ForeColor = AppTheme.TextPrimary;
   titleLabel.Margin = new Padding(0, 0, 0, AppTheme.S8);
   bodyLabel.AutoSize = false; bodyLabel.Dock = DockStyle.Fill; bodyLabel.Font = AppTheme.Body;
   bodyLabel.ForeColor = AppTheme.TextSecondary; bodyLabel.Text = "";
   bodyLabel.Margin = new Padding(0);

   var bar = new FlowLayoutPanel();
   bar.Dock = DockStyle.Fill; bar.AutoSize = true; bar.FlowDirection = FlowDirection.RightToLeft; bar.WrapContents = true;
   next = Skin.Primary("下一步");
   prev = Skin.Ghost("上一步");
   skip = Skin.Quiet("跳过（以后在设置里可重开）");
   next.Click += delegate { if (index >= pages.Count - 1) { Finish(); return; } ShowStep(index + 1); };
   prev.Click += delegate { ShowStep(index - 1); };
   skip.Click += delegate { Finish(); };
   bar.Controls.Add(next); bar.Controls.Add(prev); bar.Controls.Add(skip);

   var head = new TableLayoutPanel();
   head.Dock = DockStyle.Fill; head.ColumnCount = 1; head.AutoSize = true;
   head.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   head.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   head.Controls.Add(stepLabel, 0, 0);
   head.Controls.Add(chips, 0, 1);

   root.Controls.Add(head, 0, 0);
   root.Controls.Add(titleLabel, 0, 1);
   root.Controls.Add(bodyLabel, 0, 2);
   root.Controls.Add(bar, 0, 3);
   Controls.Add(root);

   AcceptButton = next;
   ShowStep(0);
  }

  void BuildPages() {
   Add("确认学习通入口",
    "1) 平台固定为超星学习通，默认网址 https://mooc1.chaoxing.com/，可以改成你学校的学习通入口。\n" +
    "2) 平台只提供入口，不包含课程的结构；后面需要你在自己账号的页面里示范一次按钮位置。");
   Add("打开课程并登录",
    "1) 点「打开课程」，程序会启动一个独立的 Edge 窗口（不影响你平时的浏览器）。\n" +
    "2) 在这个窗口里手动登录，进入有视频的课程页。\n" +
    "3) 视口不用管 1280×800；新流程用页面内容识别，不看坐标。");
   Add("示范一次（按流程拆成 4 步）",
    "1) 点「示范一次」，先选要示范哪一步：① 播放按钮 ② 任务点已完成 ③ 章节测验入口 ④ 下一节。\n" +
    "2) 选好后截图 → 在画面上拖框圈住那一个东西 → 自动识别 → 完成。一次只示范这一步。\n" +
    "3) 程序默认按页面文字自动识别；哪一步认不出来时，用你示范的模板兜底。4 步可以分几次示范。");
   Add("检查与开始",
    "1) 勾好「要做的事」（全部可选，不勾别的也行），「开始」才会亮。\n" +
    "2) 点「预检 8 项」能提前看每一项是否通过，不通过会写清原因。\n" +
    "3) 运行中按 F8 立刻停止；停止只在运行时可用。");
   Add("答题（可选）",
    "1) 「答题设置」里填服务商、接口地址、模型、密钥；密钥用 Windows 账户加密，只存本机。\n" +
    "2) 先点「测试接口」，通过了再正式用。\n" +
    "3) 不填也能用刷课功能，只是题目需要你自己答。");
  }

  void Add(string title, string body) { var p = new Page(); p.Title = title; p.Body = body; pages.Add(p); }

  void ShowStep(int i) {
   index = Math.Max(0, Math.Min(pages.Count - 1, i));
   stepLabel.Text = "第 " + (index + 1) + " / " + pages.Count + " 步";
   titleLabel.Text = pages[index].Title;
   bodyLabel.Text = pages[index].Body;
   next.Text = index >= pages.Count - 1 ? "完成" : "下一步";
   prev.Enabled = index > 0;
   for (int k = 0; k < chips.Controls.Count; k++) {
    var dot = chips.Controls[k] as Label;
    if (dot == null) continue;
    if (k == index) { dot.BackColor = AppTheme.Accent; dot.ForeColor = Color.White; dot.Font = AppTheme.Font(9.5f, FontStyle.Bold); }
    else if (k < index) { dot.BackColor = AppTheme.AccentSoft; dot.ForeColor = AppTheme.AccentText; dot.Font = AppTheme.Small; }
    else { dot.BackColor = AppTheme.SurfaceAlt; dot.ForeColor = AppTheme.TextSecondary; dot.Font = AppTheme.Small; }
   }
  }

  void Finish() {
   Finished = true;
   DialogResult = DialogResult.OK;
   Close();
  }
 }
}
