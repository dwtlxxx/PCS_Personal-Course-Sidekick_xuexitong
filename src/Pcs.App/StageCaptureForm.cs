using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using CoursePilot;
using CoursePilot.Coaching;

namespace Pcs {
 // 5.7.0：「示范一次」统一样式的一步式表单 —— 不再套旧的 5 步向导（两套 UI 混着）。
 // 打开就截当前画面 → 在图上拖框 → 「保存这条示范」。只做这一步。
 public sealed class StageCaptureForm : Form {
  readonly ICoachService coach = new CoreCoachService();   // 5.22.0：Coach 静态类 → ICoachService 门面
  readonly IHost host;
  readonly string captureMode, inputMode, role;
  readonly PictureBox stage = new PictureBox();
  readonly Label hint = new Label();
  readonly Button btnShot, btnCancel, btnSave;

  Bitmap shot;
  Rectangle selection = Rectangle.Empty;
  bool dragging; Point dragStart;

  public StageCaptureForm(IHost host, string captureMode, string inputMode, string role) {
   this.host = host ?? new FakeHost();
   this.captureMode = captureMode; this.inputMode = inputMode; this.role = role;
   Text = "示范：" + role;
   AppTheme.Apply(this);
   AppTheme.ApplyPage(this);
   StartPosition = FormStartPosition.CenterParent;
   ClientSize = new Size(AppTheme.Px(1040), AppTheme.Px(760));
   MinimumSize = new Size(AppTheme.Px(820), AppTheme.Px(600));

   var root = new TableLayoutPanel();
   root.Dock = DockStyle.Fill; root.ColumnCount = 1; root.RowCount = 4; root.Padding = new Padding(AppTheme.S24);
   root.BackColor = AppTheme.Canvas;
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

   var title = new Label(); title.Text = "示范：" + role; title.AutoSize = true; title.Font = AppTheme.H1; title.ForeColor = AppTheme.TextPrimary; title.Margin = new Padding(0, 0, 0, AppTheme.S4);
   root.Controls.Add(title, 0, 0);

   hint.AutoSize = true; hint.MaximumSize = new Size(AppTheme.Px(940), 0); hint.Font = AppTheme.Small; hint.ForeColor = AppTheme.TextSecondary;
   hint.Text = HintFor(role) + "\n在下面的画面里按住左键拖一个框，框住它 → 点「保存这条示范」。";
   root.Controls.Add(hint, 0, 1);

   stage.Dock = DockStyle.Fill; stage.BackColor = AppTheme.SurfaceAlt; stage.BorderStyle = BorderStyle.FixedSingle; stage.Cursor = Cursors.Cross;
   stage.Margin = new Padding(0, AppTheme.S8, 0, AppTheme.S8);
   stage.MouseDown += delegate(object s, MouseEventArgs e) {
    if (shot == null || e.Button != MouseButtons.Left) return;
    dragging = true; dragStart = ClampImage(ToImage(e.Location));
    selection = Rectangle.Empty; stage.Invalidate(); RefreshButtons();
   };
   stage.MouseMove += delegate(object s, MouseEventArgs e) {
    if (!dragging) return;
    Point p = ClampImage(ToImage(e.Location));
    selection = Rectangle.FromLTRB(Math.Min(dragStart.X, p.X), Math.Min(dragStart.Y, p.Y), Math.Max(dragStart.X, p.X), Math.Max(dragStart.Y, p.Y));
    stage.Invalidate();
   };
   stage.MouseUp += delegate(object s, MouseEventArgs e) {
    dragging = false; stage.Invalidate(); RefreshButtons();
   };
   stage.Paint += delegate(object s, PaintEventArgs e) { PaintStage(e.Graphics); };
   stage.Resize += delegate { if (selection.Width > 4) { selection = Rectangle.Empty; stage.Invalidate(); RefreshButtons(); } };
   root.Controls.Add(stage, 0, 2);

   var bar = new FlowLayoutPanel(); bar.Dock = DockStyle.Fill; bar.AutoSize = true; bar.WrapContents = true; bar.Margin = new Padding(0);
   btnShot = Skin.Ghost("重新截图");
   btnCancel = Skin.Ghost("取消");
   btnSave = Skin.Primary("保存这条示范");
   btnShot.Click += delegate { CaptureNow(); };
   btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
   btnSave.Click += delegate { SaveNow(); };
   bar.Controls.Add(btnShot); bar.Controls.Add(btnCancel); bar.Controls.Add(btnSave);
   root.Controls.Add(bar, 0, 3);

   Controls.Add(root);
   Load += delegate { CaptureNow(); };
   FormClosed += delegate { if (shot != null) { shot.Dispose(); shot = null; } };
  }

  static string HintFor(string role) {
   if (role == Calibration.RolePlay) return "框住视频暂停时那个「播放按钮」（灰色三角 / 播放键）。";
   if (role == Calibration.RoleDone) return "框住视频播完后出现的那句「任务点已完成」。";
   if (role == Calibration.RoleQuiz) return "框住学习页上的「章节测验」入口。";
   if (role == Calibration.RoleNext) return "框住页面最下面的「下一节」按钮。";
   return "框住要示范的东西。";
  }

  void CaptureNow() {
   try {
    Bitmap fresh = CalibrationUse.Grab(host, captureMode);
    if (fresh == null) { hint.Text = "截图失败：没有课程画面。先回主界面点「打开课程」并登录。"; return; }
    if (shot != null) shot.Dispose();
    shot = fresh; selection = Rectangle.Empty; stage.Invalidate(); RefreshButtons();
   } catch (Exception ex) { hint.Text = "截图失败：" + ex.Message; }
  }

  Rectangle FitRect() {
   if (shot == null) return Rectangle.Empty;
   int cw = Math.Max(1, stage.ClientSize.Width), ch = Math.Max(1, stage.ClientSize.Height);
   double k = Math.Min((double)cw / shot.Width, (double)ch / shot.Height);
   int w = Math.Max(1, (int)Math.Round(shot.Width * k)), h = Math.Max(1, (int)Math.Round(shot.Height * k));
   return new Rectangle((cw - w) / 2, (ch - h) / 2, w, h);
  }

  Point ToImage(Point p) {
   Rectangle r = FitRect();
   if (r.Width <= 0) return new Point(-1, -1);
   double kx = (double)shot.Width / r.Width, ky = (double)shot.Height / r.Height;
   return new Point((int)Math.Round((p.X - r.X) * kx), (int)Math.Round((p.Y - r.Y) * ky));
  }

  Point ClampImage(Point p) {
   if (shot == null) return p;
   return new Point(Math.Max(0, Math.Min(shot.Width - 1, p.X)), Math.Max(0, Math.Min(shot.Height - 1, p.Y)));
  }

  Rectangle ToStage(Rectangle r) {
   Rectangle f = FitRect();
   if (shot == null || f.Width <= 0) return r;
   double kx = (double)f.Width / shot.Width, ky = (double)f.Height / shot.Height;
   return new Rectangle(f.X + (int)Math.Round(r.X * kx), f.Y + (int)Math.Round(r.Y * ky), Math.Max(1, (int)Math.Round(r.Width * kx)), Math.Max(1, (int)Math.Round(r.Height * ky)));
  }

  void PaintStage(Graphics g) {
   if (shot == null) return;
   Rectangle r = FitRect();
   g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
   g.DrawImage(shot, r);
   if (selection.Width > 0) {
    using (var pen = new Pen(AppTheme.Accent, Math.Max(2f, AppTheme.Pxf(2f)))) g.DrawRectangle(pen, ToStage(selection));
   }
  }

  void RefreshButtons() {
   btnSave.Enabled = shot != null && selection.Width >= 4 && selection.Height >= 4;
  }

  void SaveNow() {
   if (shot == null) { hint.Text = "还没有截图：点「重新截图」。"; return; }
   if (selection.Width < 4 || selection.Height < 4) { hint.Text = "先在画面上拖一个框，框住目标，再点「保存这条示范」。"; return; }
   try {
    Directory.CreateDirectory(Calibration.TemplateDir);
    string path = Path.Combine(Calibration.TemplateDir, Calibration.SlugOf(role) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
    using (var tpl = coach.Crop(shot, selection)) tpl.Save(path, ImageFormat.Png);
    var cp = new CalibrationPoint();
    cp.Role = role;
    cp.X = selection.X + selection.Width / 2; cp.Y = selection.Y + selection.Height / 2;
    cp.AnchorX = selection.X; cp.AnchorY = selection.Y; cp.AnchorW = selection.Width; cp.AnchorH = selection.Height;
    cp.AnchorPath = path;
    cp.CaptureMode = captureMode; cp.InputMode = inputMode;
    cp.ViewportW = shot.Width; cp.ViewportH = shot.Height;
    cp.CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    if (!Calibration.Save(cp)) { MessageBox.Show(this, "保存失败：数据目录写不进去。", "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
    DialogResult = DialogResult.OK; Close();
   } catch (Exception ex) {
    MessageBox.Show(this, "保存这条示范失败：" + ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
   }
  }

  // 自测钩子
  public Bitmap ShotForTest() { return shot; }
  public Rectangle ImageRectForTest() { return FitRect(); }
  public void SelectForTest(Rectangle r) { selection = r; stage.Invalidate(); RefreshButtons(); }
  public void SaveForTest() { SaveNow(); }
 }
}
