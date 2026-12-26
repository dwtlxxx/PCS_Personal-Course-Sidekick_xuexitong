using System;
using System.Drawing;
using System.Windows.Forms;

namespace Pcs {
 // 首次免责声明：红字高风险段；必须把正文滚到底并勾选「我已阅读并同意」，「我已阅读并接受」才可用（6.6.0）
 public sealed class DisclaimerForm : Form {
  readonly RichTextBox text = new RichTextBox();
  readonly Button agree = new Button();
  readonly CheckBox consent = Skin.Check("我已阅读并同意", false);
  readonly Timer watcher = new Timer();

  public DisclaimerForm() {
   Text = "免责声明（首次使用必须阅读）";
   AppTheme.Apply(this);
   ClientSize = new Size(AppTheme.Px(760), AppTheme.Px(600));
   StartPosition = FormStartPosition.CenterScreen;
   FormBorderStyle = FormBorderStyle.FixedDialog;
   MaximizeBox = false; MinimizeBox = false; ControlBox = false;

   var head = new Label();
   head.Text = "使用前请读完这份声明";
   head.Font = AppTheme.H1; head.ForeColor = AppTheme.TextPrimary; head.AutoSize = true;
   head.Location = new Point(AppTheme.S24, AppTheme.S20);

   var sub = new Label();
   sub.Text = "请先把正文滚到底并勾选「我已阅读并同意」，「我已阅读并接受」才可用。";
   sub.Font = AppTheme.Small; sub.ForeColor = AppTheme.TextTertiary; sub.AutoSize = true;
   sub.Location = new Point(AppTheme.S24, AppTheme.Px(70));

   text.Dock = DockStyle.Fill;
   text.ReadOnly = true;
   text.BorderStyle = BorderStyle.None;
   text.Font = AppTheme.Body;
   text.BackColor = AppTheme.SurfaceAlt;
   text.ForeColor = AppTheme.TextPrimary;
   text.ScrollBars = RichTextBoxScrollBars.Vertical;
   text.Margin = new Padding(0);
   FillText();

   var bar = new FlowLayoutPanel();
   bar.Dock = DockStyle.Bottom; bar.Height = AppTheme.Px(64);
   bar.FlowDirection = FlowDirection.RightToLeft; bar.BackColor = AppTheme.Surface;
   bar.Padding = new Padding(0, AppTheme.S12, AppTheme.S20, 0);

   agree.Text = "我已阅读并接受";
   agree.AutoSize = true;   // 6.5.6：按当前字号量宽高，写死 170×36 在 1.5 倍字号下会裁字
   agree.Font = AppTheme.ButtonFont;
   agree.FlatStyle = FlatStyle.Flat; agree.FlatAppearance.BorderSize = 0;
   agree.BackColor = AppTheme.Accent; agree.ForeColor = Color.White; agree.UseVisualStyleBackColor = false;
   agree.EnabledChanged += delegate {
    if (agree.Enabled) { agree.BackColor = AppTheme.Accent; agree.ForeColor = Color.White; }
    else { agree.BackColor = Color.FromArgb(0xF1, 0xF2, 0xF4); agree.ForeColor = AppTheme.TextDisabled; }
   };
   agree.Click += delegate { DialogResult = DialogResult.OK; Close(); };
   agree.Enabled = false;   // 6.6.0：先挂上 EnabledChanged 再禁用，初始态才是灰的（否则禁用却还是强调色）

   var quit = new Button();
   quit.Text = "退出"; quit.AutoSize = true;   // 6.5.6：同上，按文字自适应
   quit.Font = AppTheme.ButtonFont; quit.FlatStyle = FlatStyle.Flat;
   quit.FlatAppearance.BorderSize = 1; quit.FlatAppearance.BorderColor = AppTheme.BorderStrong;
   quit.BackColor = AppTheme.Surface; quit.ForeColor = AppTheme.TextPrimary; quit.UseVisualStyleBackColor = false;
   quit.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
   bar.Controls.Add(agree); bar.Controls.Add(quit);

   // 6.6.0：「我已阅读并同意」勾选框单独一行，和正文滚到底一起作为接受按钮的解锁条件。
   var consentBar = new Panel();
   consentBar.Dock = DockStyle.Bottom; consentBar.Height = AppTheme.Px(44);
   consentBar.BackColor = AppTheme.Surface;
   consent.Location = new Point(AppTheme.S24, AppTheme.Px(8));
   consent.CheckedChanged += delegate { UpdateAgree(); };
   consentBar.Controls.Add(consent);

   var body = new Panel();
   body.Dock = DockStyle.Fill;
   body.Padding = new Padding(AppTheme.S24, AppTheme.Px(104), AppTheme.S24, AppTheme.S8);
   body.BackColor = AppTheme.Surface;
   body.Controls.Add(text);

   Controls.Add(body);
   Controls.Add(consentBar);
   Controls.Add(bar);
   Controls.Add(head);
   Controls.Add(sub);
   head.BringToFront(); sub.BringToFront();   // 6.6.0：标题/说明要在 body 之上（Controls.Add 先加的反而在前，之前会被正文面板盖住）

   watcher.Interval = 200;
   watcher.Tick += delegate { UpdateAgree(); };
   Shown += delegate { watcher.Start(); UpdateAgree(); };
   FormClosed += delegate { watcher.Stop(); watcher.Dispose(); };
  }

  // 6.6.0：勾选 + 滚到底，两个条件都满足才解锁；勾选与滚动状态由 CheckedChanged / watcher 双路刷新。
  void UpdateAgree() { agree.Enabled = consent.Checked && (AtBottom() || ShortContent()); }

  bool ShortContent() { return text.TextLength < 600; }

  bool AtBottom() {
   try {
    Point last = text.GetPositionFromCharIndex(text.TextLength - 1);
    return last.Y < text.ClientSize.Height - 4;
   } catch (Exception) { return true; }
  }

  void FillText() {
   text.SelectionFont = AppTheme.H2;
   text.AppendText("免责声明\n\n");
   text.SelectionFont = AppTheme.Body;
   text.AppendText("本软件为个人学习辅助工具，按“现状”提供，不承诺任何效果，也不对你的账号状态负责。请在遵守学校与平台规定的前提下使用。\n\n");
   text.SelectionColor = AppTheme.Danger;
   text.SelectionFont = AppTheme.Font(11f, FontStyle.Bold);
   text.AppendText("【免责声明】\n");
   text.SelectionColor = AppTheme.TextPrimary;
   text.SelectionFont = AppTheme.Body;
   text.AppendText("本工具仅用于个人学习辅助。使用前请确认你已获得课程账号的合法使用权，并遵守平台规则；因使用本工具产生的后果由使用者自行承担。请跟随界面提示一步步操作。当前版本不稳定，使用时请让窗口保持在视野内。软件运行时会调用剪贴板，请勿在运行时复制或粘贴其他内容。\n\n");
   text.SelectionColor = AppTheme.Danger;
   text.SelectionFont = AppTheme.Font(11f, FontStyle.Bold);
   text.AppendText("【使用要求】\n");
   text.SelectionColor = AppTheme.TextPrimary;
   text.SelectionFont = AppTheme.Body;
   text.AppendText("1. 请跟随系统引导使用：按界面提示一步步操作，不要跳过任何步骤。\n");
   text.AppendText("2. 当前版本不稳定，建议使用时让窗口时刻保持在视野内。\n");
   text.AppendText("3. 软件运行时会调用剪贴板，请勿在运行时进行复制或粘贴其他内容。\n\n");
   text.SelectionColor = AppTheme.Danger;
   text.SelectionFont = AppTheme.Font(11f, FontStyle.Bold);
   text.AppendText("【高风险提示】\n");
   text.SelectionFont = AppTheme.Body;
   text.AppendText("1. 自动播放、自动点击、自动答题可能违反课程平台的使用条款，可能导致账号被警告、限制或封禁。\n");
   text.AppendText("2. 平台可能检测到自动化行为（包含浏览器调试端口、模拟输入等），由此产生的后果由使用者自行承担。\n");
   text.AppendText("3. 请勿用于代刷、代考、替考等违规用途；由此造成的一切责任与开发者无关。\n\n");
   text.SelectionColor = AppTheme.TextPrimary;
   text.AppendText("【数据处理】\n");
   text.AppendText("本软件不收集、不上传你的账号、密码与课程内容。AI 答题只在你主动填写接口与密钥后，才会向你指定的服务发送题目截图；密钥用 Windows 当前用户加密保存，不写入日志。\n\n");
   text.AppendText("【使用前提】\n");
   text.AppendText("你确认已获得课程账号的合法使用权，并理解上述风险。若不接受，请点「退出」。\n");
   text.AppendText("\n（提示：需要把文字滚动到最底部，并勾选「我已阅读并同意」，「我已阅读并接受」按钮才可用。）\n");
   text.SelectionStart = 0; text.ScrollToCaret();
  }
 }

 // 前 5 次打开课程的固定视口提醒
 public sealed class ViewportReminderForm : Form {
  public ViewportReminderForm(int usedTimes) {
   Text = "固定视口提醒（第 " + usedTimes + " / " + FirstRun.ViewportHintLimit + " 次）";
   AppTheme.Apply(this);
   ClientSize = new Size(AppTheme.Px(660), AppTheme.Px(420));
   StartPosition = FormStartPosition.CenterParent;
   FormBorderStyle = FormBorderStyle.FixedDialog;
   MaximizeBox = false; MinimizeBox = false;

   var title = new Label();
   title.Text = "课程画面固定 1280 × 800";
   title.Font = AppTheme.H1; title.ForeColor = AppTheme.TextPrimary; title.AutoSize = true;
   title.Location = new Point(AppTheme.S24, AppTheme.S20);

   var body = new RichTextBox();
   body.Dock = DockStyle.Fill; body.ReadOnly = true; body.BorderStyle = BorderStyle.None;
   body.Font = AppTheme.Body; body.BackColor = AppTheme.Canvas; body.ForeColor = AppTheme.TextSecondary;
   body.Text = "程序按这个视口识别与点击，所以请保持它不变：\n\n" +
    "· 不要在浏览器里缩放网页（Ctrl + 滚轮）；\n" +
    "· 不要把课程窗口拖得很小再截图；\n" +
    "· 示范用的截图与运行时的截图必须来自同一视口；\n" +
    "· 若平台强制改变尺寸，请重新示范并核对方框位置。\n\n" +
    "点「继续打开课程」后开始打开；本次成功打开才消耗提示次数（取消或打开失败不消耗）。";

   var bar = new FlowLayoutPanel();
   bar.Dock = DockStyle.Bottom; bar.Height = AppTheme.Px(64);
   bar.FlowDirection = FlowDirection.RightToLeft; bar.BackColor = AppTheme.Canvas;
   bar.Padding = new Padding(0, AppTheme.S12, AppTheme.S20, 0);
   // 6.5.6：FlatButton 默认 AutoSize 会按文字+内边距算宽高（1.5 倍字号下「继续打开课程」需要 138px，写死 150 宽只剩 122 可用；
   // 「取消」36 高也紧到贴边），这里不再覆盖 AutoSize/Size，交给按钮自己量，FlowLayoutPanel 自动排。
   var ok = Skin.Primary("继续打开课程");
   ok.Click += delegate { DialogResult = DialogResult.OK; Close(); };
   var cancel = Skin.Ghost("取消");
   cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
   bar.Controls.Add(ok); bar.Controls.Add(cancel);

   var pad = new Panel();
   pad.Dock = DockStyle.Fill; pad.BackColor = AppTheme.Canvas;
   pad.Padding = new Padding(AppTheme.S24, AppTheme.Px(58), AppTheme.S24, AppTheme.S8);
   pad.Controls.Add(body);

   Controls.Add(pad); Controls.Add(bar); Controls.Add(title);
   AcceptButton = ok; CancelButton = cancel;
  }
 }

 // 通用输入框（重命名步骤等）
 public sealed class InputDialog : Form {
  readonly TextBox box = new TextBox();
  public string Value { get { return box.Text; } }
  public InputDialog(string title, string label, string value) {
   Text = title;
   AppTheme.Apply(this);
   ClientSize = new Size(AppTheme.Px(460), AppTheme.Px(180));
   StartPosition = FormStartPosition.CenterParent;
   FormBorderStyle = FormBorderStyle.FixedDialog;
   MaximizeBox = false; MinimizeBox = false;

   var root = new TableLayoutPanel();
   root.Dock = DockStyle.Fill; root.ColumnCount = 1; root.RowCount = 3;
   root.Padding = new Padding(AppTheme.S20);
   root.BackColor = AppTheme.Surface;
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

   var lab = new Label();
   lab.Text = label; lab.AutoSize = true; lab.Font = AppTheme.Label; lab.ForeColor = AppTheme.TextSecondary;
   lab.Margin = new Padding(0, 0, 0, AppTheme.S6);
   box.Text = value ?? "";
   var shell = Skin.InputShell(box, AppTheme.ControlHeight);
   shell.Dock = DockStyle.Top;

   var bar = new FlowLayoutPanel();
   bar.Dock = DockStyle.Fill; bar.AutoSize = true; bar.FlowDirection = FlowDirection.RightToLeft; bar.Margin = new Padding(0, AppTheme.S12, 0, 0);
   // 6.5.6：同 ViewportReminderForm，按钮宽度/高度按文字自适应，不再写死 90×36
   var ok = Skin.Primary("确定"); ok.DialogResult = DialogResult.OK;
   var cancel = Skin.Ghost("取消"); cancel.DialogResult = DialogResult.Cancel;
   bar.Controls.Add(ok); bar.Controls.Add(cancel);

   root.Controls.Add(lab, 0, 0);
   root.Controls.Add(shell, 0, 1);
   root.Controls.Add(bar, 0, 2);
   Controls.Add(root);
   AcceptButton = ok; CancelButton = cancel;
  }
 }
}
