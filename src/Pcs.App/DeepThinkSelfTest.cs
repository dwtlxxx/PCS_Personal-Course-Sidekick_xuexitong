using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace Pcs {
 // 6.5.6：DeepSeek 深度思考开关（网页 JS 原语）+ 弹窗按钮按文字自适应 + 运行记录底部可见 的回归自检。
 public static class DeepThinkSelfTest {
  public static int Run(StringBuilder report, out int checks) {
   int failures = 0; checks = 0;
   string js = WebQuizSession.DeepThinkScript(0);
   checks++;
   if (js.IndexOf("深度思考") < 0 || js.IndexOf("aria-pressed") < 0) { report.AppendLine("FAIL deepthink js must find 深度思考 by aria-pressed"); failures++; }
   checks++;
   if (js.IndexOf("ds-toggle-button") < 0 || js.IndexOf("[role=button]") < 0) { report.AppendLine("FAIL deepthink js must cover ds-toggle-button and role=button"); failures++; }
   checks++;
   if (js.IndexOf(".click()") < 0 || js.IndexOf("NOTFOUND") < 0 || js.IndexOf("CLICKED") < 0 || js.IndexOf("})(0)") < 0) { report.AppendLine("FAIL deepthink js must click only when off and report NOTFOUND/CLICKED"); failures++; }
   checks++;
   string stateJs = WebQuizSession.DeepThinkScript(1);
   if (stateJs.IndexOf("})(1)") < 0 || js.IndexOf("if(mode===1)return 'OFF'") < 0) { report.AppendLine("FAIL deepthink script must support state-only mode=1"); failures++; }
   // 6.5.6 盲审：aria-pressed=false 直接判 OFF（不许再被祖先 active/selected/on 类翻成已开）。
   checks++;
   if (js.IndexOf("if(ap==='false')return 'OFF'") < 0) { report.AppendLine("FAIL deepthink js must treat aria-pressed=false as OFF directly"); failures++; }
   // 6.5.6 盲审：只在 textarea 附近的输入区容器里找；fallback 不许再扫全页；排除侧栏/历史。
   checks++;
   if (js.IndexOf("function inputEl()") < 0 || js.IndexOf("hitIn(q)") < 0 || js.IndexOf("q!==document.body") < 0) { report.AppendLine("FAIL deepthink js must search only the input-area container around the textarea"); failures++; }
   checks++;
   if (js.IndexOf("document.querySelectorAll('div,span,a,p')") >= 0 || js.IndexOf("inSidebar") < 0) { report.AppendLine("FAIL deepthink js must not fall back to a page-wide scan or sidebar history"); failures++; }
   // 6.5.6 盲审：只有 chat.deepseek.com 才找开关（别家站点直接跳过，不空等）。
   string[] goodUrls = new string[] { "https://chat.deepseek.com/", "https://chat.deepseek.com/a/chat/s/abc123?x=1", "https://CHAT.DEEPSEEK.COM/" };
   string[] otherUrls = new string[] { "https://openrouter.ai/", "https://api.deepseek.com/v1", "https://chat.deepseek.com.evil.example/", "https://evilchat.deepseek.com/", "https://chat.example.com/", "", "not a url" };
   checks++;
   bool gateGood = true;
   foreach (string u in goodUrls) if (!WebQuizSession.IsDeepSeekWebUrl(u)) gateGood = false;
   if (!gateGood) { report.AppendLine("FAIL deepthink host gate should allow chat.deepseek.com URLs"); failures++; }
   checks++;
   bool gateBad = true;
   foreach (string u in otherUrls) if (WebQuizSession.IsDeepSeekWebUrl(u)) gateBad = false;
   if (!gateBad) { report.AppendLine("FAIL deepthink host gate should skip non chat.deepseek.com URLs"); failures++; }
   // 6.5.6 盲审：点后 350ms 仍 OFF 要再点一次（只重试一次），并再读确认。
   failures += EnsureDeepThinkChecks(report, ref checks);
   failures += DialogChecks(1f, report, ref checks);
   failures += DialogChecks(1.5f, report, ref checks);
   return failures;
  }

  // 6.5.6 盲审：EnsureDeepThinking 的点击→复读→仍 OFF 重试一次 的状态机（FakeHost 驱动，真跑这些分支）。
  static int EnsureDeepThinkChecks(StringBuilder report, ref int checks) {
   int failures = 0;
   failures += CheckEnsureDeepThink("already-on", new string[] { "ON" }, "0", "深度思考开关已开启", "", report, ref checks);
   failures += CheckEnsureDeepThink("click-then-on", new string[] { "CLICKED", "ON" }, "0,1", "已打开「深度思考」开关", "未读到选中态", report, ref checks);
   failures += CheckEnsureDeepThink("click-off-retry-on", new string[] { "CLICKED", "OFF", "CLICKED", "ON" }, "0,1,0,1", "重试后已打开「深度思考」开关", "未读到选中态", report, ref checks);
   failures += CheckEnsureDeepThink("click-off-retry-still-off", new string[] { "CLICKED", "OFF", "CLICKED", "OFF" }, "0,1,0,1", "未读到选中态", "", report, ref checks);
   failures += CheckEnsureDeepThink("click-fail", new string[] { "CLICKFAIL" }, "0", "点击「深度思考」开关失败（继续）", "", report, ref checks);
   return failures;
  }

  static int CheckEnsureDeepThink(string tag, string[] replies, string expectedModes, string mustLog, string mustNotLog, StringBuilder report, ref int checks) {
   int failures = 0;
   var modes = new List<string>();
   var fake = new FakeHost();
   int idx = 0;
   fake.EvalHook = delegate(string expr) {
    modes.Add(expr.EndsWith("})(1)", StringComparison.Ordinal) ? "1" : expr.EndsWith("})(0)", StringComparison.Ordinal) ? "0" : "?");
    return idx < replies.Length ? replies[idx++] : "";
   };
   string logText = "";
   new WebQuizSession(fake, delegate(string line) { logText += line + "\n"; }).EnsureDeepThinking();
   checks++;
   string got = string.Join(",", modes.ToArray());
   if (got != expectedModes) { report.AppendLine("FAIL deepthink " + tag + " mode sequence " + got + " != " + expectedModes); failures++; }
   checks++;
   if (mustLog.Length > 0 && logText.IndexOf(mustLog, StringComparison.Ordinal) < 0) { report.AppendLine("FAIL deepthink " + tag + " missing log: " + mustLog + " | " + logText.Replace("\r", "").Replace("\n", " / ")); failures++; }
   checks++;
   if (mustNotLog.Length > 0 && logText.IndexOf(mustNotLog, StringComparison.Ordinal) >= 0) { report.AppendLine("FAIL deepthink " + tag + " unexpected log: " + mustNotLog); failures++; }
   return failures;
  }

  static int DialogChecks(float scale, StringBuilder report, ref int checks) {
   int failures = 0;
   AppTheme.SetScaleOverride(scale);
   try {
    failures += CheckDialog("viewport-reminder", scale, delegate { return new ViewportReminderForm(1); }, report, ref checks);
    failures += CheckDialog("input", scale, delegate { return new InputDialog("重命名步骤", "新名字：", "第 1 步"); }, report, ref checks);
    failures += CheckDialog("disclaimer", scale, delegate { return new DisclaimerForm(); }, report, ref checks);
    failures += CheckDialog("stage-chooser", scale, delegate { return new StageChooserForm(null, Options.CaptureModes[0], Options.InputModes[0]); }, report, ref checks);
   } finally { AppTheme.SetScaleOverride(1f); }
   return failures;
  }

  static int CheckDialog(string tag, float scale, Func<Form> make, StringBuilder report, ref int checks) {
   int failures = 0;
   using (var d = make()) {
    d.StartPosition = FormStartPosition.Manual;
    d.Location = new Point(20, 20);
    d.Show();
    for (int i = 0; i < 6; i++) Application.DoEvents();
    if (tag == "stage-chooser") {
     // 自测里 Calibration 可能是空、清除按钮是隐藏的 —— 强制显示，才测得到有标定时的真实宽度。
     foreach (Control cc in All(d)) { var b0 = cc as Button; if (b0 != null && b0.Text == "清除") b0.Visible = true; }
     d.PerformLayout();
     for (int i = 0; i < 4; i++) Application.DoEvents();
    }
    checks++;
    string badFit = "";
    foreach (Control cc in All(d)) {
     var b = cc as Button; if (b == null || !b.Visible || string.IsNullOrEmpty(b.Text)) continue;
     Size pref = b.GetPreferredSize(Size.Empty);
     Size need = TextRenderer.MeasureText(b.Text, b.Font, Size.Empty, TextFormatFlags.NoPadding);
     int avail = b.ClientSize.Width - b.Padding.Horizontal;
     if (b.ClientSize.Width < pref.Width - AppTheme.Px(1) || b.ClientSize.Height < pref.Height - AppTheme.Px(1) || need.Width > avail + AppTheme.Px(2) || need.Height > b.ClientSize.Height - b.Padding.Vertical + AppTheme.Px(2))
      badFit += " [" + b.Text + "] size=" + b.Size + " pref=" + pref + " need=" + need + " avail=" + avail;
    }
    if (badFit.Length > 0) { report.AppendLine("FAIL dialog button clipped " + tag + " @" + scale + "x:" + badFit); failures++; }
    checks++;
    Rectangle formRect = d.RectangleToScreen(d.ClientRectangle);
    string badOut = "";
    foreach (Control cc in All(d)) {
     var b = cc as Button; if (b == null || !b.Visible || string.IsNullOrEmpty(b.Text)) continue;
     Rectangle br = b.RectangleToScreen(b.ClientRectangle);
     if (!formRect.Contains(br)) badOut += " [" + b.Text + "] rect=" + br;
    }
    if (badOut.Length > 0) { report.AppendLine("FAIL dialog button outside form " + tag + " @" + scale + "x:" + badOut + " form=" + formRect); failures++; }
    d.Close();
   }
   return failures;
  }

  // 6.5.6：运行记录底部必须完整落在 content 视口内（默认无竖滚动条；窄列右列 260 高时滚到底也能看全）。
  public static int CheckLongGrassLog(MainForm form, bool narrow, StringBuilder report, out int checks) {
   int failures = 0; checks = 0;
   form.SelectPage(0); Pump();
   CardPanel card = null;
   foreach (Control c in All(form)) { var cp = c as CardPanel; if (cp != null && cp.TitleLabel.Text == "运行记录") { card = cp; break; } }
   LogView log = null;
   if (card != null && card.Body.Controls.Count > 0) log = card.Body.Controls[0] as LogView;
   ScrollableControl host = null;
   for (Control a = card; a != null; a = a.Parent) { var sc = a as ScrollableControl; if (sc != null && sc.AutoScroll) { host = sc; break; } }
   checks++;
   if (card == null || log == null || host == null) { report.AppendLine("FAIL longgrass 运行记录 log/card/scroll-host not found"); failures++; return failures; }
   checks++;
   if (log.Bottom > card.ClientSize.Height || log.Right > card.ClientSize.Width) { report.AppendLine("FAIL 运行记录 log outside card: log=" + log.Bounds + " card=" + card.ClientSize); failures++; }
   if (narrow) {
    checks++;
    if (card.Height != AppTheme.Px(260)) { report.AppendLine("FAIL narrow 运行记录 card height should be 260: " + card.Height); failures++; }
    checks++;
    if (log.Height < AppTheme.Px(120)) { report.AppendLine("FAIL narrow 运行记录 log too short: " + log.Height); failures++; }
    host.ScrollControlIntoView(log); Pump();
    Rectangle lr = log.RectangleToScreen(log.ClientRectangle);
    Rectangle hr = host.RectangleToScreen(host.ClientRectangle);
    checks++;
    if (lr.Bottom > hr.Bottom || lr.Top < hr.Top || lr.Right > hr.Right) { report.AppendLine("FAIL narrow 运行记录 not fully visible after scroll: log=" + lr + " host=" + hr); failures++; }
    try { host.AutoScrollPosition = new Point(0, 0); } catch (Exception) { }
    Pump();
   } else {
    checks++;
    if (host.VerticalScroll.Visible) { report.AppendLine("FAIL default 运行记录 should fit without vertical scroll: host=" + host.ClientSize); failures++; }
    Rectangle lr = log.RectangleToScreen(log.ClientRectangle);
    Rectangle hr = host.RectangleToScreen(host.ClientRectangle);
    checks++;
    if (lr.Bottom > hr.Bottom - AppTheme.Px(2) || lr.Right > hr.Right - AppTheme.Px(2)) { report.AppendLine("FAIL 运行记录 bottom/right clipped: log=" + lr + " host=" + hr); failures++; }
   }
   return failures;
  }

  static void Pump() { for (int i = 0; i < 8; i++) Application.DoEvents(); }
  static IEnumerable<Control> All(Control root) { foreach (Control c in root.Controls) { yield return c; foreach (Control d in All(c)) yield return d; } }
 }
}
