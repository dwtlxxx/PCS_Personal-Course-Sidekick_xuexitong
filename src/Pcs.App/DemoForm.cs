using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using CoursePilot;
using CoursePilot.Coaching;

namespace Pcs {
 // 五屏示范：顶部步骤条 + 左说明 + 右画面，底部操作条常显。
 // 按钮全部可点：顺序不对时给出「先做哪一步」，而不是静默禁用。
 public sealed class DemoForm : Form {
  public static bool TestMode;   // 6.0.0：自测里不弹 MessageBox（否则会卡住）
  readonly ICoachService coach = new CoreCoachService();   // 5.22.0：Coach 静态类 → ICoachService 门面
  readonly ITemplateMatcher matcher = new CoreTemplateMatcher();   // 5.26.0：Vision.Match → ITemplateMatcher
  static readonly string[] StepNames = new string[] { "打开页面", "圈出目标", "确认框位", "点完会怎样", "完成" };
  static readonly string[] StepTitles = new string[] {
   "打开页面并登录",
   "把要点的东西圈出来",
   "自动识别，确认框位",
   "点完会发生什么",
   "检查并完成"
  };
  static readonly string[] StepBody = new string[] {
   "如果右边还没有课程画面：先关掉本窗口，回主界面点「打开课程」并登录，再回来点「示范一次」。\n\n连上课程后，这个窗口打开就会自动截图，并进入第 2 步：在画面上拖框圈出要点的按钮。",
   "在右侧画面上按住鼠标左键拖一个框，把要自动点击的按钮/文字完整圈住。\n\n建议：框比目标略大一点，不要框进相邻按钮。圈好后点「自动识别」。",
   "程序会在整页里寻找与所圈图案最相似的区域，画出候选框与十字准星。\n\n确认准星落在目标中心；偏了点方向按钮微调（每次 1 像素，按住 Shift 为 10 像素）。",
   "请选择：点下去之后页面会发生什么？\n\n页面变了 = 进入下一节/下一题；出现这个图 = 弹窗或题干；不用管 = 只是继续播放。\n这个选择会记在这条标定里（运行时以画面/播放状态为准来验证）。",
   "确认上面四步都正确后点「完成」。\n\n完成后会写入一条步骤，并把当前画面存成锚点图；运行时按这个点去点击。"
  };

  readonly string presetRole;
  readonly IHost host;
  readonly string captureMode;
  readonly string inputMode;
  readonly PictureBox stage = new PictureBox();
  readonly Label title = new Label();
  readonly Label instructions = new Label();
  readonly Label stageHint = new Label();
  readonly Label status = new Label();
  readonly SelectBox expectation = new SelectBox();
  readonly SelectBox role = new SelectBox();
  readonly SelectBox locateMode = new SelectBox();
  readonly TextBox locateQuery = new TextBox();
  readonly Button btnLocate = new Button();
  string savedRole = "";
  readonly Button btnCapture, btnRecognize, btnTestClick, btnUp, btnDown, btnFinish;
  readonly List<Button> nudges = new List<Button>();
  readonly FlowLayoutPanel stepper = new FlowLayoutPanel();
  readonly List<Pill> chips = new List<Pill>();

  readonly bool persistCalibration;
  Bitmap shot;
  Rectangle selection = Rectangle.Empty;
  Rectangle anchorRegion = Rectangle.Empty;
  bool dragging; Point dragStart;
  List<Candidate> candidates;
  Point clickPoint = new Point(-1, -1);
  int step;
  string anchorPath = "";
  string note = "";
  string summary = "";

  public Point ClickPoint { get { return clickPoint; } }
  public string Expectation { get { return expectation.Text; } }
  public string Note { get { return note; } }
  public string ResultSummary { get { return summary; } }
  public string SavedRole { get { return savedRole; } }
  public string AnchorPath { get { return anchorPath; } }
  public int CurrentStep { get { return step; } }

  public DemoForm(IHost host) : this(host, Options.Read("capture", Options.CaptureModes[0]), Options.Read("input", Options.InputModes[0])) { }

  public DemoForm(IHost host, string captureMode, string inputMode) : this(host, captureMode, inputMode, true) { }

  public DemoForm(IHost host, string captureMode, string inputMode, bool persistCalibration) : this(host, captureMode, inputMode, persistCalibration, null) { }

  // 5.6.0：presetRole 非空 = 直接示范流程里的某一步（由 StageChooserForm 选好后传进来）
  public DemoForm(IHost host, string captureMode, string inputMode, bool persistCalibration, string presetRole) {
   this.persistCalibration = persistCalibration;
   this.presetRole = presetRole;
   this.host = host ?? new FakeHost();
   this.captureMode = string.IsNullOrEmpty(captureMode) ? Options.CaptureModes[0] : captureMode;
   this.inputMode = string.IsNullOrEmpty(inputMode) ? Options.InputModes[0] : inputMode;
   Text = string.IsNullOrEmpty(presetRole) ? "示范一次（跟着 5 步做即可）" : ("示范：" + presetRole + "（跟着 5 步做即可）");
   AppTheme.Apply(this);
   Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
   int w = Math.Min(AppTheme.Px(1240), wa.Width - AppTheme.Px(40));
   int h = Math.Min(AppTheme.Px(860), wa.Height - AppTheme.Px(60));
   ClientSize = new Size(Math.Max(AppTheme.Px(900), w), Math.Max(AppTheme.Px(620), h));
   MinimumSize = new Size(AppTheme.Px(900), AppTheme.Px(620));
   StartPosition = FormStartPosition.CenterParent;

   var root = new TableLayoutPanel();
   root.Dock = DockStyle.Fill; root.ColumnCount = 1; root.RowCount = 3;
   root.Padding = new Padding(AppTheme.S20, AppTheme.S16, AppTheme.S20, AppTheme.S16);
   root.BackColor = AppTheme.Canvas;
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

   // 顶部：标题 + 步骤条
   var top = new TableLayoutPanel();
   top.Dock = DockStyle.Fill; top.ColumnCount = 1; top.RowCount = 2; top.AutoSize = true;
   top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   title.Text = StepTitles[0];
   title.Font = AppTheme.H1; title.ForeColor = AppTheme.TextPrimary; title.AutoSize = true; title.Margin = new Padding(0, 0, 0, AppTheme.S8);
   stepper.Dock = DockStyle.Fill; stepper.AutoSize = true; stepper.WrapContents = false; stepper.Margin = new Padding(0, 0, 0, AppTheme.S12);
   for (int i = 0; i < StepNames.Length; i++) {
    var chip = new Pill();
    chip.Index = i + 1;
    chip.Text = StepNames[i];
    chip.Width = TextRenderer.MeasureText((i + 1) + "　" + StepNames[i], AppTheme.Small, Size.Empty, TextFormatFlags.NoPadding).Width + AppTheme.Px(24);
    chip.Margin = new Padding(0, 0, AppTheme.S8, 0);
    chips.Add(chip);
    stepper.Controls.Add(chip);
   }
   top.Controls.Add(title, 0, 0);
   top.Controls.Add(stepper, 0, 1);

   // 主体：左说明卡 + 右画面卡
   var body = new TableLayoutPanel();
   body.Dock = DockStyle.Fill; body.ColumnCount = 2; body.RowCount = 1;
   body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, AppTheme.Px(320)));
   body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
   body.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

   var leftCard = Skin.Card("这一步要做什么", null);
   instructions.AutoSize = false; instructions.Dock = DockStyle.Fill;
   instructions.Font = AppTheme.Body; instructions.ForeColor = AppTheme.TextSecondary;
   leftCard.Body.Controls.Add(instructions);
   leftCard.Margin = new Padding(0, 0, AppTheme.S16, 0);

   var stageCard = Skin.Card("课程画面", null);
   stage.Dock = DockStyle.Fill; stage.BackColor = AppTheme.SurfaceAlt; stage.BorderStyle = BorderStyle.None;
   stage.SizeMode = PictureBoxSizeMode.Normal; stage.Cursor = Cursors.Cross;
   stage.MouseDown += delegate(object s, MouseEventArgs e) {
    if (shot == null) { Hint("先点「重新截图」拿到课程画面，再在画面上拖框。"); return; }
    if (e.Button != MouseButtons.Left) return;
    // 识别出多个候选时：点某个候选框 = 选它（不用重新拖框）
    if (candidates != null && candidates.Count > 1) {
     Point img = StageToImage(e.Location);
     foreach (var c in candidates) {
      if (c.Bounds.Contains(img)) {
       selection = ImageToStage(c.Bounds); anchorRegion = c.Bounds;
       clickPoint = new Point(c.Bounds.X + c.Bounds.Width / 2, c.Bounds.Y + c.Bounds.Height / 2);
       Hint("已选定候选 (" + clickPoint.X + ", " + clickPoint.Y + ")：点「测试点击」确认，满意后点「完成」");
       UpdateStatus(); stage.Invalidate(); RefreshButtons();
       return;
      }
     }
    }
    if (!ImageRect().Contains(e.Location)) { Hint("请在课程画面（图片）范围内拖框。"); return; }
    dragging = true; dragStart = e.Location; selection = Rectangle.Empty; candidates = null; clickPoint = new Point(-1, -1); anchorRegion = Rectangle.Empty;
    UpdateStatus(); stage.Invalidate();
   };
   stage.MouseMove += delegate(object s, MouseEventArgs e) {
    if (!dragging) return;
    Rectangle ir = ImageRect();
    int ex = Math.Max(ir.Left, Math.Min(ir.Right, e.X));
    int ey = Math.Max(ir.Top, Math.Min(ir.Bottom, e.Y));
    selection = Rectangle.FromLTRB(Math.Min(dragStart.X, ex), Math.Min(dragStart.Y, ey), Math.Max(dragStart.X, ex), Math.Max(dragStart.Y, ey));
    stage.Invalidate();
   };
   stage.MouseUp += delegate(object s, MouseEventArgs e) {
    dragging = false; stage.Invalidate();
    if (selection.Width > 4 && selection.Height > 4) { SetStep(1); Hint("已圈选，点「自动识别」开始找位置。"); }
   };
   stage.Paint += delegate(object s, PaintEventArgs e) { PaintStage(e.Graphics); };
   // 窗口大小变了：旧的 stage 像素选区已经对不上图，清掉让人重圈（不悄悄裁错地方）
   stage.SizeChanged += delegate {
    if (selection.Width > 4) {
     selection = Rectangle.Empty; candidates = null; clickPoint = new Point(-1, -1); anchorRegion = Rectangle.Empty;
     UpdateStatus(); stage.Invalidate(); RefreshButtons();
    }
   };

   stageHint.AutoSize = false; stageHint.Dock = DockStyle.Top; stageHint.Height = AppTheme.Px(28);
   stageHint.Font = AppTheme.Small; stageHint.ForeColor = AppTheme.TextTertiary; stageHint.TextAlign = ContentAlignment.MiddleLeft;
   stageHint.Text = "第 2 步：在画面上按住鼠标左键拖一个框，圈住要点击的目标";

   var stageHost = new TableLayoutPanel();
   stageHost.Dock = DockStyle.Fill; stageHost.ColumnCount = 1; stageHost.RowCount = 2;
   stageHost.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   stageHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   stageHost.Controls.Add(stageHint, 0, 0);
   stageHost.Controls.Add(stage, 0, 1);
   stageCard.Body.Controls.Add(stageHost);

   body.Controls.Add(leftCard, 0, 0);
   body.Controls.Add(stageCard, 1, 0);

   // 底部：操作三行（常显）
   var bottom = new TableLayoutPanel();
   bottom.Dock = DockStyle.Fill; bottom.ColumnCount = 1; bottom.AutoSize = true;
   bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   bottom.RowCount = 6;
   bottom.Margin = new Padding(0, AppTheme.S12, 0, 0);

   var ops = new FlowLayoutPanel(); ops.AutoSize = true; ops.WrapContents = true; ops.Dock = DockStyle.Fill;
   btnCapture = Skin.Ghost("重新截图");
   btnRecognize = Skin.Primary("自动识别");
   btnTestClick = Skin.Ghost("测试点击");
   ops.Controls.Add(btnCapture); ops.Controls.Add(btnRecognize); ops.Controls.Add(btnTestClick);

   var locateRow = new FlowLayoutPanel(); locateRow.AutoSize = true; locateRow.WrapContents = true; locateRow.Dock = DockStyle.Fill;
   locateRow.Margin = new Padding(0, AppTheme.S4, 0, 0);
   var locateLabel = Skin.Text("定位方式", 10.5f, AppTheme.TextSecondary);
   locateLabel.Margin = new Padding(0, AppTheme.Px(10), AppTheme.S8, 0);
   locateMode.SetItems(new string[] { "图像圈选（拖框）", "网页文字", "CSS 选择器" });
   locateMode.Width = AppTheme.Px(200); locateMode.Height = AppTheme.ControlHeight;
   locateMode.Margin = new Padding(0, AppTheme.Px(2), AppTheme.S8, 0);
   locateMode.SelectedIndex = 0;
   locateQuery = Skin.Input("");
   locateQuery.Width = AppTheme.Px(260);
   locateQuery.Height = AppTheme.ControlHeight;
   locateQuery.Dock = DockStyle.None;
   locateQuery.Margin = new Padding(0, AppTheme.Px(4), AppTheme.S8, 0);
   locateQuery.BackColor = AppTheme.SurfaceAlt;
   locateQuery.BorderStyle = BorderStyle.FixedSingle;
   locateQuery.Font = AppTheme.Body;
   locateQuery.Text = "";
   locateQuery.Enabled = false;
   btnLocate = Skin.Ghost("按网页定位");
   btnLocate.Enabled = false;
   locateRow.Controls.Add(locateLabel); locateRow.Controls.Add(locateMode);
   locateRow.Controls.Add(locateQuery); locateRow.Controls.Add(btnLocate);
   locateMode.SelectedIndexChanged += delegate {
    bool web = locateMode.SelectedIndex > 0;
    locateQuery.Enabled = web;
    btnLocate.Enabled = web;
    locateQuery.Text = "";
    stageHint.Text = web ? "填要点的文字或 CSS 选择器，点「按网页定位」直接取到坐标（比拖框更准）" : "第 2 步：在画面上按住鼠标左键拖一个框，圈住要点击的目标";
   };
   btnLocate.Click += delegate { LocateByWeb(); };

   var expectRow = new FlowLayoutPanel(); expectRow.AutoSize = true; expectRow.WrapContents = true; expectRow.Dock = DockStyle.Fill;
   expectation.SetItems(new string[] { "页面变了（进入下一节）", "出现这个图（弹窗/题干）", "不用管（只是继续播放）" });
   expectation.Width = AppTheme.Px(280); expectation.Height = AppTheme.ControlHeight;
   expectation.Margin = new Padding(0, AppTheme.Px(2), AppTheme.S12, 0);
   expectation.SelectedIndex = 0;
   var exLabel = Skin.Text("点完会发生", 10.5f, AppTheme.TextSecondary);
   exLabel.Margin = new Padding(0, AppTheme.Px(10), AppTheme.S8, 0);
   expectRow.Controls.Add(exLabel); expectRow.Controls.Add(expectation);
   foreach (string dir in new string[] { "左 −1", "上 −1", "右 +1", "下 +1" }) {
    var b = Skin.Ghost(dir); b.MinimumSize = new Size(AppTheme.Px(72), AppTheme.ButtonHeight);
    expectRow.Controls.Add(b); nudges.Add(b);
   }

   var roleRow = new FlowLayoutPanel(); roleRow.AutoSize = true; roleRow.WrapContents = true; roleRow.Dock = DockStyle.Fill;
   roleRow.Margin = new Padding(0, AppTheme.S4, 0, 0);
   var roleLabel = Skin.Text("这个点用来做什么", 10.5f, AppTheme.TextSecondary);
   roleLabel.Margin = new Padding(0, AppTheme.Px(10), AppTheme.S8, 0);
   role.SetItems(Calibration.Roles);
   role.Width = AppTheme.Px(300); role.Height = AppTheme.ControlHeight;
   role.Margin = new Padding(0, AppTheme.Px(2), 0, 0);
   role.SelectedIndex = 0;
   if (!string.IsNullOrEmpty(presetRole)) { int pi = Array.IndexOf(Calibration.Roles, presetRole); if (pi >= 0) role.SelectedIndex = pi; role.Enabled = false; }
   roleRow.Controls.Add(roleLabel); roleRow.Controls.Add(role);

   var navRow = new FlowLayoutPanel(); navRow.AutoSize = true; navRow.WrapContents = true; navRow.Dock = DockStyle.Fill;
   btnUp = Skin.Ghost("上一步");
   btnDown = Skin.Primary("下一步");
   btnFinish = Skin.Ghost("完成");
   navRow.Controls.Add(btnUp); navRow.Controls.Add(btnDown); navRow.Controls.Add(btnFinish);
   status.AutoSize = false; status.Dock = DockStyle.Fill; status.Height = AppTheme.Px(26);
   status.Font = AppTheme.Small; status.ForeColor = AppTheme.TextTertiary;
   status.TextAlign = ContentAlignment.MiddleLeft; status.AutoEllipsis = true;
   status.Margin = new Padding(0, AppTheme.S4, 0, 0);

   bottom.Controls.Add(ops, 0, 0);
   bottom.Controls.Add(locateRow, 0, 1);
   bottom.Controls.Add(expectRow, 0, 2);
   bottom.Controls.Add(roleRow, 0, 3);
   bottom.Controls.Add(navRow, 0, 4);
   bottom.Controls.Add(status, 0, 5);
   root.Controls.Add(top, 0, 0);
   root.Controls.Add(body, 0, 1);
   root.Controls.Add(bottom, 0, 2);
   Controls.Add(root);

   btnCapture.Click += delegate { CaptureShot(); };
   btnRecognize.Click += delegate { RecognizeNow(); };
   btnTestClick.Click += delegate { TestClick(); };
   btnUp.Click += delegate { SetStep(step - 1); };
   btnDown.Click += delegate { SetStep(step + 1); };
   btnFinish.Click += delegate { Finish(); };
   nudges[0].Click += delegate { Nudge(-1, 0); };
   nudges[1].Click += delegate { Nudge(0, -1); };
   nudges[2].Click += delegate { Nudge(1, 0); };
   nudges[3].Click += delegate { Nudge(0, 1); };
   Load += delegate { SetStep(0); CaptureShot(); };
  }

  void SetStep(int to) {
   step = Math.Max(0, Math.Min(4, to));
   title.Text = StepTitles[step];
   instructions.Text = StepBody[step];
   // 切步骤时说明文字淡入（160ms），让人一眼看出内容变了
   instructions.ForeColor = AppTheme.Canvas;
   Motion.Run(Motion.Normal, delegate(double t) {
    instructions.ForeColor = Motion.Lerp(AppTheme.Canvas, AppTheme.TextSecondary, t);
   }, delegate { instructions.ForeColor = AppTheme.TextSecondary; });
   for (int i = 0; i < chips.Count; i++) {
    chips[i].Active = i == step;
    chips[i].Done = i < step;
    chips[i].Invalidate();
   }
   btnUp.Enabled = step > 0;
   btnDown.Enabled = step < 4;
   btnCapture.Enabled = true;
   btnRecognize.Enabled = true;
   btnTestClick.Enabled = true;
   expectation.Enabled = true;
   foreach (var b in nudges) b.Enabled = true;
   RefreshButtons();
   stage.Invalidate();
   UpdateStatus();
  }

  void Hint(string text) { status.Text = text; }

  // 「完成」只有在识别出点击点后才可点；未识别时是灰的，状态行写明缺什么。
  void RefreshButtons() {
   bool ready = clickPoint.X >= 0;
   bool canFinish = ready && step == 4;
   btnFinish.Enabled = canFinish;
   // 一屏只有一个主按钮：当前步骤的「下一步动作」
   bool needShot = shot == null;
   bool needArea = !needShot && selection.Width < 4 && !ready;
   Skin.SetPrimary(btnCapture, needShot);
   Skin.SetPrimary(btnRecognize, needArea);
   Skin.SetPrimary(btnDown, step < 4 && (ready || step < 2));
   Skin.SetPrimary(btnFinish, canFinish);
   Skin.SetPrimary(btnTestClick, false);
   if (stageHint != null) {
    if (ready) stageHint.Text = "已确定点击点 (" + clickPoint.X + ", " + clickPoint.Y + ")；点「测试点击」看是否点中，满意后点「完成」。";
    else if (needShot) stageHint.Text = "先点「重新截图」拿到课程画面。";
    else if (selection.Width < 4) stageHint.Text = "在画面上按住鼠标左键拖一个框，圈住要点击的目标。";
    else stageHint.Text = "已圈选，点「自动识别」找位置。";
   }
  }

  void UpdateStatus() {
   string shotText = shot == null ? "尚未截图" : ("截图 " + shot.Width + "×" + shot.Height);
   string pt = clickPoint.X < 0 ? "未确定点击点" : ("点击点 (" + clickPoint.X + ", " + clickPoint.Y + ")");
   string sel = selection.Width < 4 ? "未圈选" : ("圈选 " + selection.Width + "×" + selection.Height);
   status.Text = shotText + "　·　" + sel + "　·　" + pt + "　·　截图：" + captureMode + "　输入：" + inputMode;
  }

  void CaptureShot() {
   if (!host.IsConnected) {
    Hint("还没有打开课程：先回主界面点「打开课程」并登录，再点「重新截图」。");
    MessageBox.Show(this, "还没有课程窗口。\n\n请先关掉本窗口，回主界面点「打开课程」并登录，再回来点「示范一次」。", "还没有课程窗口", MessageBoxButtons.OK, MessageBoxIcon.Information);
    return;
   }
   try {
    Bitmap fresh = CalibrationUse.Grab(host, captureMode);   // 5.6.0：导航后视口 1274×759 时 Host.Capture 会抛 → 自动改用不检查视口的截屏
    if (shot != null) shot.Dispose();
    shot = fresh;
    selection = Rectangle.Empty; candidates = null; clickPoint = new Point(-1, -1); anchorRegion = Rectangle.Empty;
    if (step == 0) SetStep(1); else SetStep(step);
    Hint("已截图 " + shot.Width + "×" + shot.Height + "。在画面上拖框圈出要点的目标。");
   } catch (Exception ex) {
     string capMsg = Errors.Format(Errors.Capture, "截图失败：" + ex.Message);
     Hint(capMsg);
     MessageBox.Show(this, capMsg, "截图失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
   }
  }

  Rectangle ImageRect() {
   if (shot == null) return Rectangle.Empty;
   int cw = stage.ClientSize.Width, ch = stage.ClientSize.Height;
   if (cw <= 0 || ch <= 0) return Rectangle.Empty;
   double k = Math.Min((double)cw / shot.Width, (double)ch / shot.Height);
   int w = (int)(shot.Width * k), h = (int)(shot.Height * k);
   return new Rectangle((cw - w) / 2, (ch - h) / 2, w, h);
  }

  Point StageToImage(Point p) {
   Rectangle r = ImageRect();
   if (r.Width <= 0) return new Point(-1, -1);
   double kx = (double)shot.Width / r.Width, ky = (double)shot.Height / r.Height;
   return new Point((int)Math.Round((p.X - r.X) * kx), (int)Math.Round((p.Y - r.Y) * ky));
  }

  Rectangle ImageToStage(Rectangle r) {
   Rectangle ir = ImageRect();
   if (ir.Width <= 0) return r;
   double kx = (double)ir.Width / shot.Width, ky = (double)ir.Height / shot.Height;
   return new Rectangle(ir.X + (int)Math.Round(r.X * kx), ir.Y + (int)Math.Round(r.Y * ky), Math.Max(1, (int)Math.Round(r.Width * kx)), Math.Max(1, (int)Math.Round(r.Height * ky)));
  }

  void PaintStage(Graphics g) {
   g.Clear(AppTheme.SurfaceAlt);
   if (shot == null) {
    TextRenderer.DrawText(g, "还没有课程画面：先点「重新截图」", AppTheme.Body, new Point(AppTheme.Px(16), AppTheme.Px(16)), AppTheme.TextTertiary);
    return;
   }
   g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
   g.DrawImage(shot, ImageRect());
   using (var pen = new Pen(AppTheme.Accent, AppTheme.Pxf(2f))) {
    if (selection.Width > 4) g.DrawRectangle(pen, selection);
    if (candidates != null) foreach (var c in candidates) g.DrawRectangle(pen, ImageToStage(c.Bounds));
    if (clickPoint.X >= 0) {
     Point sp = ImageToStage(new Rectangle(clickPoint.X, clickPoint.Y, 1, 1)).Location;
     g.DrawLine(pen, sp.X - AppTheme.Px(10), sp.Y, sp.X + AppTheme.Px(10), sp.Y);
     g.DrawLine(pen, sp.X, sp.Y - AppTheme.Px(10), sp.X, sp.Y + AppTheme.Px(10));
    }
   }
  }

  void RecognizeNow() {
   if (shot == null) {
    Hint("请先点「重新截图」");
    MessageBox.Show(this, "还没有课程画面。先点「重新截图」。", "先截图", MessageBoxButtons.OK, MessageBoxIcon.Information);
    return;
   }
   if (selection.Width < 4 || selection.Height < 4) {
    SetStep(1);
    Hint("请先在右侧画面上按住鼠标左键拖一个框，把目标圈住");
    MessageBox.Show(this, "请先在右侧画面上按住鼠标左键拖一个框，把要点击的目标圈住，然后再点「自动识别」。", "先圈出目标", MessageBoxButtons.OK, MessageBoxIcon.Information);
    return;
   }
   try {
    Cursor = Cursors.WaitCursor;
    Point a = StageToImage(selection.Location);
    Point b = StageToImage(new Point(selection.Right, selection.Bottom));
    var region = Rectangle.Intersect(new Rectangle(0, 0, shot.Width, shot.Height), Rectangle.FromLTRB(a.X, a.Y, b.X, b.Y));
    anchorRegion = region;
    using (var template = coach.Crop(shot, region)) candidates = coach.Top(shot, template, Rectangle.Empty, 0.85, 5);
    clickPoint = new Point(-1, -1);
    if (candidates != null && candidates.Count > 0) {
     clickPoint = new Point(candidates[0].Bounds.X + candidates[0].Bounds.Width / 2, candidates[0].Bounds.Y + candidates[0].Bounds.Height / 2);
    }
    SetStep(2);
    Hint(coach.Conclusion(candidates, 0.06));
   } catch (Exception ex) {
    Hint("识别失败：" + ex.Message);
    MessageBox.Show(this, "识别失败：" + ex.Message, "识别失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
   } finally { Cursor = Cursors.Default; }
  }

  // 网页文字 / CSS 定位：直接问浏览器要坐标，比在截图上拖框更准（也能命中看不见字形的图标按钮）
  void LocateByWeb() {
   if (!host.IsConnected) {
    Hint("还没有打开课程：先回主界面点「打开课程」并登录");
    MessageBox.Show(this, "还没有课程窗口。请先关掉本窗口，回主界面点「打开课程」并登录。", "还没有课程窗口", MessageBoxButtons.OK, MessageBoxIcon.Information);
    return;
   }
   // 网页定位返回的是 CSS 视口坐标，只有「浏览器内容（CDP）」截图与它同一坐标系；
   // 窗口截图/屏幕截图是另一套坐标（含窗口 chrome），混用会整体偏移 —— 直接拒绝。
   if (Options.Capture(captureMode) != CaptureMethod.BrowserCdp) {
    Hint("网页文字 / CSS 定位只支持「浏览器内容（CDP）」截图；请到设置切换，或改用图像圈选");
    MessageBox.Show(this, "网页定位只在「浏览器内容（CDP）」截图方式下可用。\n\n当前截图方式：" + captureMode + "\n请到「设置」切回浏览器内容截图，或直接用图像圈选（拖框）。", "需要浏览器内容截图", MessageBoxButtons.OK, MessageBoxIcon.Information);
    return;
   }
   string query = (locateQuery.Text ?? "").Trim();
   if (string.IsNullOrEmpty(query)) { Hint("先填要定位的文字，或一段 CSS 选择器"); locateQuery.Focus(); return; }
   if (shot == null) { Hint("先点「重新截图」拿到课程画面，定位结果才能画在图上"); return; }
   clickPoint = new Point(-1, -1); candidates = null; anchorRegion = Rectangle.Empty;
   try {
    Cursor = Cursors.WaitCursor;
    Rectangle rect = locateMode.SelectedIndex == 1 ? host.FindText(query) : host.FindCss(query);
    if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0) {
     Hint("没有定位到「" + query + "」：确认文字在这页可见，或改用 CSS 选择器（例如 .next-btn）");
     MessageBox.Show(this, "没有在当前页面定位到「" + query + "」。\n\n可能原因：文字不完全一致、控件在别的 iframe、或需要先滚动到可见位置。", "没有定位到", MessageBoxButtons.OK, MessageBoxIcon.Warning);
     return;
    }
    Rectangle clipped = Rectangle.Intersect(new Rectangle(0, 0, shot.Width, shot.Height), rect);
    if (clipped.Width <= 0 || clipped.Height <= 0) {
     Hint("定位到的位置超出当前截图范围（" + rect + "），先滚动到可见处再重新截图");
     return;
    }
    selection = ImageToStage(clipped);
    anchorRegion = clipped;
    clickPoint = new Point(clipped.X + clipped.Width / 2, clipped.Y + clipped.Height / 2);
    SetStep(2);
    Hint("已按网页定位：" + (locateMode.SelectedIndex == 1 ? "文字" : "CSS") + "「" + query + "」→ (" + clickPoint.X + ", " + clickPoint.Y + ")");
    stage.Invalidate(); UpdateStatus(); RefreshButtons();
   } catch (Exception ex) {
    string msg2 = Errors.Format(Errors.Locate, "网页定位失败：" + ex.Message);
    Hint(msg2);
    MessageBox.Show(this, msg2, "定位失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
   } finally { Cursor = Cursors.Default; }
  }

  void TestClick() {
   if (clickPoint.X < 0) {
    SetStep(2);
    Hint("还没有点击点：先圈选并点「自动识别」");
    MessageBox.Show(this, "还没有确定点击点。先按第 2 步圈出目标并点「自动识别」，确认准星后再点「测试点击」。", "先识别", MessageBoxButtons.OK, MessageBoxIcon.Information);
    return;
   }
   if (!Options.PairingOk(captureMode, inputMode)) {
    Hint("截图与输入不配对，点击可能偏移");
    MessageBox.Show(this, Options.PairingText(captureMode, inputMode), "截图/输入不配对", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    return;
   }
   try {
    host.Click(clickPoint.X, clickPoint.Y, inputMode);
    Hint("已发送点击 (" + clickPoint.X + ", " + clickPoint.Y + "，方式：" + inputMode + ")：请看浏览器里是否点在目标上");
   } catch (Exception ex) {
    Hint("测试点击失败：" + ex.Message);
    MessageBox.Show(this, "测试点击失败：" + ex.Message, "点击失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
   }
  }

  void Nudge(int dx, int dy) {
   if (clickPoint.X < 0) { Hint("还没有点击点：先圈选并点「自动识别」"); return; }
   int px = (ModifierKeys & Keys.Shift) == Keys.Shift ? 10 : 1;
   int nx = clickPoint.X + dx * px, ny = clickPoint.Y + dy * px;
   if (shot != null) {
    nx = Math.Max(0, Math.Min(shot.Width - 1, nx));
    ny = Math.Max(0, Math.Min(shot.Height - 1, ny));
   }
   clickPoint = new Point(nx, ny);
   stage.Invalidate(); RefreshButtons(); UpdateStatus();
  }

  void Finish() {
   if (clickPoint.X < 0 || shot == null) {
    SetStep(3);
    Hint("还没有点击点：先截图、圈选、自动识别");
    if (!TestMode) MessageBox.Show(this, "还没有确认点击点。请回到第 2 步圈出目标，第 3 步识别并确认准星，最后再点「完成」。", "还不能完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
    return;
   }
   if (!new Rectangle(0, 0, shot.Width, shot.Height).Contains(clickPoint)) {
    Hint("点击点超出画面范围，请重新识别");
    return;
   }
   if (anchorRegion.Width < 4 || anchorRegion.Height < 4) {
    // 兜底：直接从选区换算（识别与网页定位都应当已经设了 anchorRegion）
    Point a = StageToImage(selection.Location);
    Point b = StageToImage(new Point(selection.Right, selection.Bottom));
    anchorRegion = Rectangle.Intersect(new Rectangle(0, 0, shot.Width, shot.Height), Rectangle.FromLTRB(a.X, a.Y, b.X, b.Y));
   }
   if (anchorRegion.Width < 4 || anchorRegion.Height < 4) { Hint("还没有圈出目标：先在画面上拖一个框并点「自动识别」"); return; }
   try {
    string dir = Calibration.TemplateDir;
    Directory.CreateDirectory(dir);
    string chosen = !string.IsNullOrEmpty(presetRole) ? presetRole : (role.SelectedItem ?? Calibration.Roles[0]);
    string slug = Calibration.SlugOf(chosen);
    anchorPath = Path.Combine(dir, slug + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
    using (var tpl = coach.Crop(shot, anchorRegion)) tpl.Save(anchorPath, System.Drawing.Imaging.ImageFormat.Png);
    note = "截图：" + captureMode + "；输入：" + inputMode;
    summary = "点击 " + clickPoint.X + "," + clickPoint.Y + "（点完：" + expectation.Text + "）";

    if (persistCalibration) {
     var cp = new CalibrationPoint();
     cp.Role = chosen;
     cp.X = clickPoint.X; cp.Y = clickPoint.Y;
     cp.AnchorX = anchorRegion.X; cp.AnchorY = anchorRegion.Y;
     cp.AnchorW = anchorRegion.Width; cp.AnchorH = anchorRegion.Height;
     cp.AnchorPath = anchorPath;
     cp.TextHint = locateMode.SelectedIndex == 1 ? (locateQuery.Text ?? "").Trim() : "";
     cp.CssHint = locateMode.SelectedIndex == 2 ? (locateQuery.Text ?? "").Trim() : "";
     cp.Expectation = expectation.Text;
     cp.CaptureMode = captureMode; cp.InputMode = inputMode;
     cp.ViewportW = shot.Width; cp.ViewportH = shot.Height;
     cp.Score = (candidates != null && candidates.Count > 0) ? candidates[0].Score : 0;
     cp.Separability = coach.Separability(candidates);
     cp.Candidates = candidates == null ? 0 : candidates.Count;
     cp.CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
     bool saved = Calibration.Save(cp);
     if (!saved) {
      if (!TestMode) MessageBox.Show(this, "保存标定失败：数据目录写不进去（检查是否只读 / 被杀软拦截）。\n\n" + Calibration.Path, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
      return;
     }
     savedRole = chosen;
     summary = summary + "；已记为「" + chosen + "」，运行时会重新匹配这块模板";

     // 立刻复核一次：再截一张，看模板还能不能找到（能，才说明这块模板是可复现的）
     try {
      using (var fresh = CalibrationUse.Grab(host, captureMode))
      using (var tpl = coach.Crop(shot, anchorRegion)) {
       var m = matcher.Match(fresh, tpl, 0.80);
       if (m.Found) {
        cp.VerifiedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        cp.Score = m.Score;
        Calibration.Save(cp);
       }
      }
     } catch (Exception) { }
    } else {
     savedRole = "";
    }
    DialogResult = DialogResult.OK;
    Close();
   } catch (Exception ex) {
    MessageBox.Show(this, "保存示范结果失败：" + ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
   }
  }

  // 自测钩子
  public void ShowStepForTest(int index) { SetStep(index); }
  public Bitmap ShotForTest() { return shot; }
  public void SelectForTest(Rectangle r) { selection = r; stage.Invalidate(); UpdateStatus(); }
  public Rectangle ImageRectForTest() { return ImageRect(); }
  public void RecognizeForTest() { RecognizeNow(); }
  public void FinishForTest() { Finish(); }
  public string StatusForTest() { return status.Text; }
  // 自测钩子：按指定方式定位，返回算出来的点击点
  public Point LocateForTest(int modeIndex, string query) {
   locateMode.SelectedIndex = modeIndex;
   locateQuery.Text = query;
   LocateByWeb();
   return clickPoint;
  }
 }
}
