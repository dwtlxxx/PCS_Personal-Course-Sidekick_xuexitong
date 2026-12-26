using System;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Pcs {
 public sealed class LongGrassView : UserControl {
  readonly LongGrassViewModel vm;
  readonly TextBox urlBox;
  readonly SelectBox modeBox;
  readonly Label modeNote;
  readonly Button openButton, preflightButton, demoButton, startButton, stopButton;
  readonly Button quizDoneButton;
  readonly Label gateText;
  readonly LogView log;
  readonly BusyBar busy;
  readonly Label calibrationText;
  readonly Button clearCalibration;
  readonly TableLayoutPanel calibrationRow;
  readonly Button inspectButton;

  public LongGrassView(LongGrassViewModel vm) {
   this.vm = vm;
   AppTheme.ApplyPage(this);
   Font = AppTheme.Body;

   busy = new BusyBar();
   var header = new PageHeader("一键长草", "打开课程并登录 → 选要做的事 → 开始（一次只做一件）");
   openButton = Skin.Primary("打开课程");
   preflightButton = Skin.Ghost("预检 8 项");
   demoButton = Skin.Ghost("示范一次");
   header.Actions.Controls.Add(openButton);
   header.Actions.Controls.Add(preflightButton);
   header.Actions.Controls.Add(demoButton);

   // ---------- 左：三张卡（入口 / 要做的事 / 开始） ----------
   var entryCard = Skin.Card("课程入口", "平台固定为超星学习通；学校专用入口可改网址");
   entryCard.UseAutoHeight();
   entryCard.Margin = new Padding(0, 0, 0, AppTheme.S12);

   var fields = Skin.Form();
   fields.ColumnStyles[0] = new ColumnStyle(SizeType.Absolute, AppTheme.Px(112));
   var platformLabel = Skin.Text("超星学习通", 11f, AppTheme.TextPrimary);
   Skin.AddRow(fields, "平台", platformLabel, null);
   urlBox = Skin.Input(vm.Url);
   urlBox.ReadOnly = false;
   urlBox.ForeColor = AppTheme.TextPrimary;
   Skin.AddRow(fields, "网址", Skin.InputShell(urlBox, AppTheme.ControlHeight), "");

   var listCard = Skin.Card("要做的事（二选一）", "一次只做一件；做完可切换到另一个从头开始");
   listCard.UseAutoHeight();
   listCard.Margin = new Padding(0, 0, 0, AppTheme.S12);
   var modeGrid = Skin.Params(112);
   modeBox = Skin.Combo(LongGrassViewModel.StudyModes);
   modeBox.SelectedIndex = vm.IsQuizMode ? 1 : 0;
   modeBox.SelectedIndexChanged += delegate { vm.SetStudyMode(modeBox.Text); RefreshUi(); };
   Skin.AddRow(modeGrid, "现在要做", modeBox, "");

   modeNote = new Label();
   modeNote.AutoSize = false;
   modeNote.Dock = DockStyle.Fill;
   modeNote.Height = AppTheme.Px(56);   // 5.23.0：文字只需 42（换行后），64 是白占 22px
   modeNote.Font = AppTheme.Small;
   modeNote.ForeColor = AppTheme.TextTertiary;
   modeNote.Margin = new Padding(0, AppTheme.S6, 0, AppTheme.S12);
   modeNote.Text = "";

   var actions = new FlowLayoutPanel();
   actions.Dock = DockStyle.Fill; actions.AutoSize = false; actions.Height = AppTheme.Px(46); actions.WrapContents = true; actions.Margin = new Padding(0);   // 5.15.0：AutoSize 会把 652 宽撑出 369 的列（和右列挤在一起）
   startButton = Skin.Primary("开始");
   startButton.AutoSize = false; startButton.Size = new Size(AppTheme.Px(132), AppTheme.Px(44)); startButton.Font = AppTheme.Font(12f, FontStyle.Bold);
   stopButton = Skin.Ghost("停止");
   stopButton.AutoSize = false; stopButton.Size = new Size(AppTheme.Px(96), AppTheme.Px(44)); stopButton.Font = AppTheme.Font(11f);
   quizDoneButton = Skin.Ghost("答完了 → 找下一节");
   quizDoneButton.Visible = false;
   actions.Controls.Add(startButton);
   actions.Controls.Add(stopButton);
   actions.Controls.Add(quizDoneButton);

   // 5.23.0：原来写死 36 高 + AutoEllipsis → 三行的话被「…」截。改成按宽度自动换行、高度自增。
   gateText = new Label();
   gateText.AutoSize = true; gateText.AutoEllipsis = false;
   gateText.Font = AppTheme.Small; gateText.ForeColor = AppTheme.TextTertiary;
   gateText.Margin = new Padding(0, AppTheme.S8, 0, 0);

   entryCard.Body.Controls.Add(fields);

   var listGrid = new TableLayoutPanel();
   listGrid.Dock = DockStyle.Top; listGrid.AutoSize = true; listGrid.ColumnCount = 1; listGrid.RowCount = 2;
   listGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   listGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 5.17.0：AutoHeight 卡里不能用 Percent 行（会 0 高）
   listGrid.Controls.Add(modeGrid, 0, 0);
   listGrid.Controls.Add(modeNote, 0, 1);
   listCard.Body.Controls.Add(listGrid);

   var runCard = Skin.Card("开始运行", "条件不满足时按钮是灰的，下方写明缺什么");
   runCard.UseAutoHeight();
   runCard.Margin = new Padding(0);
   var runGrid = new TableLayoutPanel();
    runGrid.Dock = DockStyle.Top; runGrid.ColumnCount = 1; runGrid.RowCount = 3; runGrid.AutoSize = true;
    runGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    runGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    runGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    runGrid.Controls.Add(actions, 0, 0);
    runGrid.Controls.Add(gateText, 0, 1);
    // 5.23.0：原来 FlowLayoutPanel 死高 72，里面有 163 的按钮 + 330 的说明 + 116 的按钮 → 折成 3 行 155 高，被裁掉。
    // 改成两行：说明一行（按宽换行、高度自增），按钮一行。
    calibrationRow = new TableLayoutPanel();
    calibrationRow.Dock = DockStyle.Top; calibrationRow.AutoSize = true; calibrationRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
    calibrationRow.ColumnCount = 1; calibrationRow.RowCount = 2;
    calibrationRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    calibrationRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    calibrationRow.Margin = new Padding(0, AppTheme.Px(2), 0, 0);
    calibrationText = Skin.Hint("");
    calibrationText.AutoSize = true;
    calibrationText.MaximumSize = new Size(AppTheme.Px(320), 0);
    calibrationText.Margin = new Padding(0, AppTheme.Px(4), 0, 0);
    var calibBtns = new FlowLayoutPanel();
    calibBtns.Dock = DockStyle.Top; calibBtns.AutoSize = true; calibBtns.AutoSizeMode = AutoSizeMode.GrowAndShrink; calibBtns.WrapContents = true;
    calibBtns.Margin = new Padding(0, AppTheme.Px(2), 0, 0);
    clearCalibration = Skin.Quiet("清除标定");
    inspectButton = Skin.Quiet("只读巡检 10 秒");
    clearCalibration.Click += delegate {
     if (Calibration.All().Count == 0) return;
     if (MessageBox.Show(FindForm(), "会清掉全部示范的按钮位置（不会删除历史锚点图片）。要继续？", "清除标定", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
     Calibration.Clear();
     RefreshCalibration();
     vm.AddLog("已清除全部示范标定点");
    };
    inspectButton.Click += delegate {
     if (!vm.Host.IsConnected) { vm.AddLog("[E1] 只读巡检需要先打开课程并登录"); Notify("先点「打开课程」并登录，再巡检"); return; }
     inspectButton.Enabled = false;
     busy.Start();
     gateText.Text = "只读巡检中（10 秒，不点击任何东西）…";
     var worker = new Thread(delegate() {
      string path = "";
      try { path = vm.RunInspect(10); } catch (Exception ex) { vm.AddLog("[E4] 巡检异常：" + ex.Message); }
      try {
       BeginInvoke((Action)delegate {
        busy.Stop();
        inspectButton.Enabled = true;
        RefreshUi();
        Notify(path.IndexOf("巡检失败") >= 0 || path == "未连接课程窗口" ? path : "巡检完成，报告已保存");
       });
      } catch (Exception) { }
     });
     worker.IsBackground = true;
     worker.Start();
    };
    calibBtns.Controls.Add(inspectButton);
    calibBtns.Controls.Add(clearCalibration);
    calibrationRow.Controls.Add(calibrationText, 0, 0);
    calibrationRow.Controls.Add(calibBtns, 0, 1);
    runGrid.Controls.Add(calibrationRow, 0, 2);
    runCard.Body.Controls.Add(runGrid);
    // 5.23.0：宽度跟着列走（窗口拉宽/拉窄时重算换行宽度，否则 MaximumSize 写死会错位）
    runGrid.Resize += delegate {
     int w = Math.Max(AppTheme.Px(200), runGrid.ClientSize.Width);
     if (gateText.MaximumSize.Width != w) gateText.MaximumSize = new Size(w, 0);
     if (calibrationText.MaximumSize.Width != w) calibrationText.MaximumSize = new Size(w, 0);
    };

   var leftCol = new TableLayoutPanel();
   leftCol.Dock = DockStyle.Fill; leftCol.ColumnCount = 1; leftCol.RowCount = 4;   // 5.20.0：RowStyles 有 4 条，RowCount 原来是 3（第 4 条失效）
   leftCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 5.17.0：卡片按内容高度，不再硬拉伸（硬拉会在卡里留大片空白）
   leftCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   leftCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   leftCol.Margin = new Padding(0, 0, AppTheme.S16, 0);
   leftCol.Controls.Add(entryCard, 0, 0);
   leftCol.Controls.Add(listCard, 0, 1);
   leftCol.Controls.Add(runCard, 0, 2);

   // ---------- 右：参数 + 运行记录 ----------
   var rightGrid = new TableLayoutPanel();
   rightGrid.Dock = DockStyle.Fill; rightGrid.ColumnCount = 1; rightGrid.RowCount = 2;
   rightGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 参数按内容，记录吃掉剩下的高度
   rightGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

   var paramCard = Skin.Card("运行参数", "第一次用默认值即可；改完自动保存，下次启动沿用");
   paramCard.UseAutoHeight();
   paramCard.Margin = new Padding(0, 0, 0, AppTheme.S16);
   // 5.19.0：运行参数改单列（原来 50/50 两列把下拉框挤到 164 宽 → 「浏览器内容（CDP，最稳）」被省略）
   var paramRow = Skin.Params(112);
   var keepAlive = Skin.Combo(vm.KeepAliveModeList);
   keepAlive.SelectedIndex = Math.Max(0, Array.IndexOf(vm.KeepAliveModeList, vm.KeepAliveMode));
   keepAlive.SelectedIndexChanged += delegate { vm.SetKeepAlive(keepAlive.Text); RefreshUi(); };
   Skin.AddRow(paramRow, "保活", keepAlive, "");
   // 6.0.0：保活选项旁加「打开保活代码」——源码在软件目录的 保活代码\ 里，可自己改
   var openKeepAlive = Skin.Quiet("打开保活代码");
   openKeepAlive.Click += delegate {
    try { KeepAliveSource.Open(); }
    catch (Exception ex) { Notify("打开保活代码失败：" + ex.Message); }
   };
   Skin.AddRow(paramRow, "保活代码", openKeepAlive, "");
   var inputMode = Skin.Combo(vm.InputModeList);
   inputMode.SelectedIndex = Math.Max(0, Array.IndexOf(vm.InputModeList, vm.InputMode));
   inputMode.SelectedIndexChanged += delegate { vm.SetInput(inputMode.Text); RefreshUi(); };
   Skin.AddRow(paramRow, "输入", inputMode, "");
   var interval = Skin.Number(vm.IntervalSeconds, 1, 60);
   interval.ValueChanged += delegate { vm.SetInterval((int)interval.Value); };
   Skin.AddRow(paramRow, "检查间隔", Skin.InputShell(interval, AppTheme.ControlHeight), "");
   var captureMode = Skin.Combo(vm.CaptureModeList);
   captureMode.SelectedIndex = Math.Max(0, Array.IndexOf(vm.CaptureModeList, vm.CaptureMode));
   captureMode.SelectedIndexChanged += delegate { vm.SetCapture(captureMode.Text); RefreshUi(); };
   Skin.AddRow(paramRow, "截图", captureMode, "");
   var finish = Skin.Combo(vm.FinishActionList);
   finish.SelectedIndex = Math.Max(0, Array.IndexOf(vm.FinishActionList, vm.OnFinish));
   finish.SelectedIndexChanged += delegate { vm.SetFinish(finish.Text); };
   Skin.AddRow(paramRow, "完成后", finish, "");

   paramCard.Body.Controls.Add(paramRow);

   var logCard = Skin.Card("运行记录", "开始后逐条记录：打开、保活、推进、失败原因");
   logCard.Margin = new Padding(0);
   log = Skin.LogBox("还没有运行记录。点「打开课程」→「开始」后，这里会逐条显示发生了什么。");
   logCard.Body.Controls.Add(log);

   rightGrid.Controls.Add(paramCard, 0, 0);
   logCard.Margin = new Padding(0);
   rightGrid.Controls.Add(logCard, 0, 1);

   var body = new TableLayoutPanel();
   body.Dock = DockStyle.Fill; body.ColumnCount = 2; body.RowCount = 1;
   body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44f));
   body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56f));
   body.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   rightGrid.Margin = new Padding(0);
   body.Controls.Add(leftCol, 0, 0);
   body.Controls.Add(rightGrid, 1, 0);

   // 5.25.0：窄于 900 → 两列变单列（左列在上、右列在下）；右列的「运行记录」吃剩余高度改成固定 260 高
   Reflow.TwoColumns(body, leftCol, rightGrid, 44f, 56f, AppTheme.Px(900), delegate(bool st) {
    if (st) {
     leftCol.Dock = DockStyle.Top; leftCol.AutoSize = true; leftCol.AutoSizeMode = AutoSizeMode.GrowAndShrink;
     if (leftCol.RowStyles.Count > 3) leftCol.RowStyles[3] = new RowStyle(SizeType.AutoSize);
     rightGrid.Dock = DockStyle.Top; rightGrid.AutoSize = true; rightGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
     if (rightGrid.RowStyles.Count > 1) rightGrid.RowStyles[1] = new RowStyle(SizeType.Absolute, AppTheme.Px(260));
    } else {
     rightGrid.AutoSize = false; rightGrid.Dock = DockStyle.Fill;
     if (rightGrid.RowStyles.Count > 1) rightGrid.RowStyles[1] = new RowStyle(SizeType.Percent, 100f);
     leftCol.AutoSize = false; leftCol.Dock = DockStyle.Fill;
     if (leftCol.RowStyles.Count > 3) leftCol.RowStyles[3] = new RowStyle(SizeType.Percent, 100f);
    }
   });

   var root = new TableLayoutPanel();
   root.Dock = DockStyle.Fill; root.ColumnCount = 1; root.RowCount = 4;
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.Controls.Add(header, 0, 0);
   root.Controls.Add(busy, 0, 1);
   root.Controls.Add(body, 0, 2);

   Controls.Add(root);

   // ---------- 交互 ----------
   // 网址可直接改：失焦时保存（空或非 http(s) 给提示并还原）
   urlBox.Leave += delegate {
    string v = (urlBox.Text ?? "").Trim();
    if (v == vm.Url) return;
    if (!LongGrassViewModel.IsWebUrl(v)) {
     urlBox.Text = vm.Url;
     Notify("网址要以 http:// 或 https:// 开头");
     return;
    }
    vm.SetUrl(v);
    vm.AddLog("网址已改为：" + v);
   };

   openButton.Click += delegate {
    if (FirstRun.ShouldShowViewportHint(FirstRun.StatePath)) {
     using (var d = new ViewportReminderForm(FirstRun.ViewportHintCount + 1)) {
      if (d.ShowDialog(FindForm()) != DialogResult.OK) { return; }
     }
    }
    openButton.Enabled = false;
    busy.Start();
    gateText.Text = "正在打开浏览器…（10–40 秒，请稍候）";
    var worker = new Thread(delegate() {
     try { vm.OpenCourse(); if (vm.Host.IsConnected) FirstRun.MarkViewportHint(FirstRun.StatePath); } catch (Exception ex) { vm.AddLog("打开课程异常：" + ex.Message); }
     try { BeginInvoke((Action)delegate { busy.Stop(); RefreshUi(); }); } catch (Exception) { }
    });
    worker.IsBackground = true;
    worker.Start();
   };
   preflightButton.Click += delegate {
    preflightButton.Enabled = false;
    busy.Start();
    gateText.Text = "正在预检…";
    var worker = new Thread(delegate() {
     try { vm.RunPreflight(); } catch (Exception) { }
     try { BeginInvoke((Action)delegate { busy.Stop(); RefreshUi(); }); } catch (Exception) { }
    });
    worker.IsBackground = true;
    worker.Start();
   };
   demoButton.Click += delegate {
    // 5.7.0：统一样式的「按流程分步示范」窗口 —— 4 行列表 + 一步式截图表单（StageCaptureForm），不再接旧的 5 步向导
    using (var pick = new StageChooserForm(vm.Host, vm.CaptureMode, vm.InputMode)) pick.ShowDialog(FindForm());
    RefreshCalibration();
    RefreshUi();
   };
   startButton.Click += delegate { vm.Start(); RefreshUi(); };
   stopButton.Click += delegate { vm.Stop(""); RefreshUi(); };
   quizDoneButton.Click += delegate { vm.NotifyQuizDone(); RefreshUi(); };

   vm.LogAppended += delegate(string line) {
    if (InvokeRequired) { try { BeginInvoke((Action)delegate { Skin.AddLog(log, line); }); } catch (Exception) { } return; }
    Skin.AddLog(log, line);
   };
   vm.Finished += delegate(string reason) {
    if (InvokeRequired) { try { BeginInvoke((Action)delegate { ShowFinished(reason); }); } catch (Exception) { } return; }
    ShowFinished(reason);
   };
   vm.StateChanged += delegate {
    if (InvokeRequired) { try { BeginInvoke((Action)delegate { RefreshUi(); }); } catch (Exception) { } return; }
    RefreshUi();
   };
   RefreshCalibration();
   RefreshUi();
  }

  void ShowFinished(string reason) {
   try { MessageBox.Show(FindForm(), reason + "。", "刷课完成", MessageBoxButtons.OK, MessageBoxIcon.Information); } catch (Exception) { }
  }

  void Notify(string message) { var f = FindForm() as MainForm; if (f != null) f.Notify(message); }

  void RefreshCalibration() {
   var all = Calibration.All();
   if (all.Count == 0) {
    calibrationText.Text = "还没示范过流程节点（可选）";
    clearCalibration.Visible = false;
    return;
   }
   int usable = 0, stale = 0, legacy = 0;
   var names = new StringBuilder();
   foreach (var c in all) {
    if (c.Legacy) legacy++;
    else if (c.Stale) stale++;
    else usable++;
    if (c.Usable) { if (names.Length > 0) names.Append("、"); names.Append(c.Role); }
   }
   var sb = new StringBuilder();
   if (usable > 0) sb.Append("已示范 " + usable + " 个可用按钮位置：" + names);
   if (stale > 0) sb.Append((sb.Length > 0 ? "；" : "") + stale + " 条已失效，请重新示范");
   if (legacy > 0) sb.Append((sb.Length > 0 ? "；" : "") + legacy + " 条旧版标定需重新示范");
   calibrationText.Text = sb.ToString();
   clearCalibration.Visible = true;
  }

  void RefreshUi() {
   startButton.Text = vm.Running ? "运行中…" : "开始";
   startButton.Enabled = vm.CanStart;
   stopButton.Enabled = vm.CanStop;
   openButton.Enabled = !vm.Running && !vm.IsOpening;
   preflightButton.Enabled = !vm.Running && !vm.IsPreflighting;
   demoButton.Enabled = !vm.Running;

   modeBox.Enabled = !vm.Running;
   modeNote.Text = vm.IsQuizMode
    ? "做章节测验：点「章节测验」，截图给 AI，答完点「答完了」"
    : "播放视频：滚到视频，保活播放，完成后进测验页点下一节";
   bool inQuiz = vm.Running && vm.IsQuizPage;   // 5.36.0：不再直接看 Flow.Phase
   quizDoneButton.Visible = inQuiz;
   quizDoneButton.Enabled = inQuiz;

   string why = vm.StartBlockReason;
   if (string.IsNullOrEmpty(why)) {
    gateText.ForeColor = AppTheme.Success;
    gateText.Text = "准备就绪：已连接课程、截图与输入配对。点「开始」后每 " + vm.IntervalSeconds + " 秒看一次页面。";
   } else {
    gateText.ForeColor = AppTheme.TextTertiary;
    gateText.Text = "「开始」当前不可点：" + why;
   }
  }
 }
}
