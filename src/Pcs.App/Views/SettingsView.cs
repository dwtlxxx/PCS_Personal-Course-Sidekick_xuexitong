using System;
using System.Drawing;
using System.Windows.Forms;

namespace Pcs {
 public sealed class SettingsView : UserControl {
  readonly SettingsViewModel vm;
  readonly LogView log;
  readonly Label pair;
  readonly Label state;

  public SettingsView(SettingsViewModel vm) {
   this.vm = vm;
   AppTheme.ApplyPage(this);
   Font = AppTheme.Body;

   var header = new PageHeader("设置", "截图方式与输入方式必须配对；改完点「保存设置」，重启后全部生效");
   var save = Skin.Primary("保存设置");
   header.Actions.Controls.Add(save);

   // ---------- 左：截图与输入 ----------
   var capCard = Skin.Card("截图与输入", "浏览器截图配浏览器输入；Windows 截图配桌面输入");
   var g = Skin.Params(128);

   var capture = Skin.Combo(vm.CaptureModeList);
   capture.SelectedIndex = Math.Max(0, Array.IndexOf(vm.CaptureModeList, vm.CaptureMethod));
   capture.SelectedIndexChanged += delegate { vm.SetCapture(capture.Text); RefreshPair(); };
   Skin.AddRow(g, "截图方式", capture, "");

   var input = Skin.Combo(vm.InputModeList);
   input.SelectedIndex = Math.Max(0, Array.IndexOf(vm.InputModeList, vm.InputMethod));
   input.SelectedIndexChanged += delegate { vm.SetInput(input.Text); RefreshPair(); };
   Skin.AddRow(g, "输入方式", input, "");

   pair = new Label();
   pair.AutoSize = false; pair.Dock = DockStyle.Fill; pair.Height = AppTheme.Px(34);
   pair.Font = AppTheme.Small; pair.ForeColor = AppTheme.TextTertiary;
   pair.Margin = new Padding(0, 0, 0, AppTheme.S12);
   g.RowCount = g.RowCount + 1; g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   g.Controls.Add(pair, 1, g.RowCount - 1);

   var flags = new FlowLayoutPanel();
   flags.Dock = DockStyle.Fill; flags.AutoSize = true; flags.WrapContents = true;
   var sleep = Skin.Check("运行期间防休眠", vm.PreventSleep);
   sleep.CheckedChanged += delegate { vm.SetPreventSleep(sleep.Checked); RefreshPair(); };
   flags.Controls.Add(sleep);
   Skin.AddRow(g, "运行选项", flags, "");

   var motion = Skin.Check("界面动效（悬停/提示动画）", vm.MotionEnabled);
   motion.CheckedChanged += delegate { vm.SetMotion(motion.Checked); };
   Skin.AddRow(g, "界面动效", motion, "");

   var level = Skin.Combo(vm.LogLevelList);
   level.SelectedIndex = Math.Max(0, Array.IndexOf(vm.LogLevelList, vm.LogLevel));
   level.SelectedIndexChanged += delegate { vm.SetLogLevel(level.Text); };
   Skin.AddRow(g, "日志级别", level, "");

   var viewport = Skin.Input(vm.Viewport);
   viewport.ReadOnly = true;
   viewport.ForeColor = AppTheme.TextSecondary;
   Skin.AddRow(g, "课程视口", Skin.InputShell(viewport, AppTheme.ControlHeight), "");

   var uiScale = Skin.Combo(vm.UiScaleList);
   uiScale.SelectedIndex = Math.Max(0, Array.IndexOf(vm.UiScaleList, vm.UiScale));
   uiScale.SelectedIndexChanged += delegate { vm.SetUiScale(uiScale.Text); state.Text = "界面缩放改为 " + uiScale.Text + "，重启程序后生效"; };
   Skin.AddRow(g, "界面缩放", uiScale, "");

   capCard.Body.Controls.Add(g);
   capCard.UseAutoHeight();
   capCard.Margin = new Padding(0, 0, AppTheme.S16, 0);
   var leftCol = new TableLayoutPanel();
   leftCol.Dock = DockStyle.Fill; leftCol.ColumnCount = 1; leftCol.RowCount = 2;
   leftCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   leftCol.Margin = new Padding(0);
   leftCol.Controls.Add(capCard, 0, 0);

   // ---------- 右：数据与日志 ----------
   var dataCard = Skin.Card("数据与日志", "配置、日志、锚点图都在本机数据目录，不写注册表、不上传");
   var dataGrid = new TableLayoutPanel();
   dataGrid.Dock = DockStyle.Fill; dataGrid.ColumnCount = 1; dataGrid.RowCount = 4;
   dataGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   dataGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   dataGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   dataGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

   var bar = new FlowLayoutPanel();
   bar.Dock = DockStyle.Fill; bar.AutoSize = true; bar.WrapContents = true;
   var openLog = Skin.Ghost("打开日志目录");
   var openData = Skin.Ghost("打开数据目录");
   var copyData = Skin.Ghost("复制数据目录");
   var reRead = Skin.Ghost("重看免责声明");
   var guide = Skin.Ghost("基础配置引导");
   var reset = Skin.Ghost("备份并重置配置");
   bar.Controls.Add(openLog); bar.Controls.Add(openData); bar.Controls.Add(copyData); bar.Controls.Add(reRead); bar.Controls.Add(reset);

   var pathBox = Skin.Input(vm.DataDir);
   pathBox.ReadOnly = true;
   pathBox.ForeColor = AppTheme.TextSecondary;
   var pathShell = Skin.InputShell(pathBox, AppTheme.ControlHeight);
   pathShell.Margin = new Padding(0, AppTheme.S4, 0, AppTheme.S8);

   state = new Label();
   state.AutoSize = false; state.Dock = DockStyle.Fill; state.Height = AppTheme.Px(24);
   state.Font = AppTheme.Small; state.ForeColor = AppTheme.TextTertiary;
   state.TextAlign = ContentAlignment.MiddleLeft; state.AutoEllipsis = true; state.Margin = new Padding(0, 0, 0, AppTheme.S8);

   log = Skin.LogBox("尚无记录。保存设置、打开目录、备份重置等操作都会在这里留一行。");

   dataGrid.Controls.Add(bar, 0, 0);
   dataGrid.Controls.Add(pathShell, 0, 1);
   dataGrid.Controls.Add(state, 0, 2);
   dataGrid.Controls.Add(log, 0, 3);
   dataCard.Body.Controls.Add(dataGrid);
   dataCard.Margin = new Padding(0);
   var rightCol = new TableLayoutPanel();
   rightCol.Dock = DockStyle.Fill; rightCol.ColumnCount = 1; rightCol.RowCount = 2;
   rightCol.Margin = new Padding(0);
   var aboutCard = Skin.Card("关于", "这个程序是什么、数据在哪");
   aboutCard.UseAutoHeight();
   aboutCard.Margin = new Padding(0, AppTheme.S16, 0, 0);
   var about = new TableLayoutPanel(); about.Dock = DockStyle.Top; about.AutoSize = true; about.ColumnCount = 1;
   about.Controls.Add(Skin.Hint("版本 6.6.2 · 需要 .NET Framework 4.8 + Microsoft Edge"), 0, 0);
   about.Controls.Add(Skin.Hint("只在本机运行；AI 答题只发你主动提交的题目截图。"), 0, 1);
   about.Controls.Add(Skin.Hint("卸载 = 删除程序目录 + 数据目录；不写注册表。"), 0, 2);
   aboutCard.Body.Controls.Add(about);

   rightCol.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   rightCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   rightCol.Controls.Add(dataCard, 0, 0);
   rightCol.Controls.Add(aboutCard, 0, 1);

   var body = new TableLayoutPanel();
   body.Dock = DockStyle.Fill; body.ColumnCount = 2; body.RowCount = 1;
   body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
   body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
   body.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   body.Controls.Add(leftCol, 0, 0);
   body.Controls.Add(rightCol, 1, 0);
   // 5.25.0：窄 → 单列（数据与日志 420 高）
   Reflow.TwoColumns(body, leftCol, rightCol, 50f, 50f, AppTheme.Px(900), delegate(bool st) {
    if (st) {
     leftCol.Dock = DockStyle.Top; leftCol.AutoSize = true; leftCol.AutoSizeMode = AutoSizeMode.GrowAndShrink;
     if (leftCol.RowStyles.Count > 1) leftCol.RowStyles[1] = new RowStyle(SizeType.AutoSize);
     rightCol.Dock = DockStyle.Top; rightCol.AutoSize = true; rightCol.AutoSizeMode = AutoSizeMode.GrowAndShrink;
     if (rightCol.RowStyles.Count > 0) rightCol.RowStyles[0] = new RowStyle(SizeType.Absolute, AppTheme.Px(420));
    } else {
     rightCol.AutoSize = false; rightCol.Dock = DockStyle.Fill;
     if (rightCol.RowStyles.Count > 0) rightCol.RowStyles[0] = new RowStyle(SizeType.Percent, 100f);
     leftCol.AutoSize = false; leftCol.Dock = DockStyle.Fill;
     if (leftCol.RowStyles.Count > 1) leftCol.RowStyles[1] = new RowStyle(SizeType.Percent, 100f);
    }
   });

   var root = new TableLayoutPanel();
   root.Dock = DockStyle.Fill; root.ColumnCount = 1; root.RowCount = 3;
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.Controls.Add(header, 0, 0);
   root.Controls.Add(body, 0, 1);

   Controls.Add(root);

   // ---------- 交互 ----------
   save.Click += delegate { state.Text = vm.Save(); Notify(state.Text); };
   openLog.Click += delegate { vm.OpenLogFolder(); };
   openData.Click += delegate { vm.OpenDataFolder(); };
   copyData.Click += delegate {
    try { Clipboard.SetText(vm.DataDir); state.Text = "已复制数据目录路径"; Notify("已复制数据目录路径"); } catch (Exception ex) { state.Text = "复制失败：" + ex.Message; }
   };
   reRead.Click += delegate { using (var d = new DisclaimerForm()) d.ShowDialog(FindForm()); };
   reset.Click += delegate {
    if (MessageBox.Show(FindForm(), "会把现有配置改名备份（不会删除），重启后恢复默认。继续？", "备份并重置配置", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) {
     state.Text = vm.BackupAndReset();
    }
   };
   vm.LogAppended += delegate(string line) {
    if (InvokeRequired) { try { BeginInvoke((Action)delegate { Skin.AddLog(log, line); }); } catch (Exception) { } return; }
    Skin.AddLog(log, line);
   };
   vm.AddLog("就绪：改完点「保存设置」；配置改动会先备份再写入。");
   RefreshPair();
  }

  void Notify(string message) { var f = FindForm() as MainForm; if (f != null) f.Notify(message); }

  void RefreshPair() {
   bool ok = vm.PairingOk;
   pair.ForeColor = ok ? AppTheme.TextTertiary : AppTheme.Danger;
   pair.Text = vm.PairingText;
  }
 }
}
