using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using CoursePilot;

namespace Pcs {
 // 6.6.0：开屏警告四条内容 + 「我已阅读并同意」勾选逻辑 + 按版本首次的免责 flag + 右下角托盘气泡 TrayNotify。
 internal static class WarningSelfTest {
  public static int Run(StringBuilder report, out int checks) {
   int failures = 0; checks = 0;
   failures += ContentChecks(report, ref checks);
   failures += ConsentChecks(report, ref checks);
   failures += VersionFlagChecks(report, ref checks);
   failures += TrayChecks(report, ref checks);
   return failures;
  }

  // ---- 文案要点 + 勾选框/按钮存在性 ----
  static int ContentChecks(StringBuilder report, ref int checks) {
   int failures = 0;
   using (var d = new DisclaimerForm()) {
    RichTextBox body = null; CheckBox consent = null; Button accept = null;
    foreach (Control cc in All(d)) {
     var rt = cc as RichTextBox; if (rt != null) body = rt;
     var cb = cc as CheckBox; if (cb != null && cb.Text == "我已阅读并同意") consent = cb;
     var bt = cc as Button; if (bt != null && bt.Text == "我已阅读并接受") accept = bt;
    }
    checks++;
    if (body == null || consent == null || accept == null) {
     report.AppendLine("FAIL warning disclaimer missing control: body=" + (body != null) + " checkbox=" + (consent != null) + " accept=" + (accept != null));
     failures++; return failures;
    }
    string[] must = new string[] {
     "本工具仅用于个人学习辅助",
     "合法使用权",
     "平台规则",
     "自行承担",
     "跟随界面提示一步步操作",
     "跟随系统引导",
     "当前版本不稳定",
     "视野内",
     "剪贴板",
     "复制",
     "粘贴",
     "高风险提示",
     "数据处理"
    };
    foreach (string key in must) {
     checks++;
     if (body.Text.IndexOf(key, StringComparison.Ordinal) < 0) { report.AppendLine("FAIL warning text missing: " + key); failures++; }
    }
    checks++;
    if (consent.Text != "我已阅读并同意") { report.AppendLine("FAIL warning checkbox text should be 我已阅读并同意, got " + consent.Text); failures++; }
    checks++;
    if (consent.Checked) { report.AppendLine("FAIL warning checkbox should default to unchecked"); failures++; }
    checks++;
    if (accept.Enabled) { report.AppendLine("FAIL warning accept button should default to disabled"); failures++; }
    // 正文必须真的需要滚动（否则 ShortContent 会让勾选单独解锁，滚到底就形同虚设）
    checks++;
    if (body.TextLength < 600) { report.AppendLine("FAIL warning text should be long enough to require scrolling: len=" + body.TextLength); failures++; }
    // 副标题要同时说明「滚到底」和「勾选」两个条件
    bool hint = false;
    foreach (Control cc in All(d)) {
     var lb = cc as Label;
     if (lb != null && lb.Text.IndexOf("滚到底", StringComparison.Ordinal) >= 0 && lb.Text.IndexOf("我已阅读并同意", StringComparison.Ordinal) >= 0) hint = true;
    }
    checks++;
    if (!hint) { report.AppendLine("FAIL warning subtitle should mention scroll-to-bottom AND checkbox"); failures++; }
    checks++;
    if (d.Text.IndexOf("免责声明", StringComparison.Ordinal) < 0) { report.AppendLine("FAIL warning dialog title missing 免责声明"); failures++; }
   }
   return failures;
  }

  // ---- 「勾上 + 滚到底」才解锁：真实窗体 + 200ms watcher ----
  static int ConsentChecks(StringBuilder report, ref int checks) {
   int failures = 0;
   AppTheme.SetScaleOverride(1f);
   using (var d = new DisclaimerForm()) {
    d.StartPosition = FormStartPosition.Manual;
    d.Location = new Point(20, 20);
    d.Show();
    for (int i = 0; i < 8; i++) Application.DoEvents();
    RichTextBox body = null; CheckBox consent = null; Button accept = null;
    foreach (Control cc in All(d)) {
     var rt = cc as RichTextBox; if (rt != null) body = rt;
     var cb = cc as CheckBox; if (cb != null) consent = cb;
     var bt = cc as Button; if (bt != null && bt.Text == "我已阅读并接受") accept = bt;
    }
    checks++;
    if (body == null || consent == null || accept == null || !d.Visible) { report.AppendLine("FAIL warning consent controls not found/visible"); failures++; return failures; }
    checks++;
    if (consent.Checked || accept.Enabled) { report.AppendLine("FAIL warning initial state must be unchecked + accept disabled"); failures++; }
    checks++;
    bool atBottomAtStart = body.GetPositionFromCharIndex(body.TextLength - 1).Y < body.ClientSize.Height - 4;
    if (atBottomAtStart) { report.AppendLine("FAIL warning body should start above the bottom so scrolling is required: " + DebugState(body, accept)); failures++; }

    // 1) 只勾选、不滚到底 → 仍不可点
    consent.Checked = true;
    checks++;
    if (WaitEnabled(accept, true, 450)) { report.AppendLine("FAIL warning accept unlocked by checkbox alone (scroll-to-bottom must be required too): " + DebugState(body, accept)); failures++; }
    // 2) 滚到底 → 解锁
    ScrollTo(body, body.TextLength);
    checks++;
    if (!WaitEnabled(accept, true, 1500)) { report.AppendLine("FAIL warning accept should unlock after scroll-to-bottom + checkbox: " + DebugState(body, accept)); failures++; }
    // 3) 取消勾选 → 上锁
    consent.Checked = false;
    checks++;
    if (WaitEnabled(accept, true, 450)) { report.AppendLine("FAIL warning accept must lock again when checkbox unchecked: " + DebugState(body, accept)); failures++; }
    // 4) 重新勾选（仍在底部）→ 解锁
    consent.Checked = true;
    checks++;
    if (!WaitEnabled(accept, true, 1500)) { report.AppendLine("FAIL warning accept should unlock again when re-checked at bottom: " + DebugState(body, accept)); failures++; }
    // 5) 滚回顶部 → 上锁（滚动位置必须实时参与判断）
    ScrollTo(body, 0);
    checks++;
    if (!WaitEnabled(accept, false, 1500)) { report.AppendLine("FAIL warning accept should lock again when scrolled back to top: " + DebugState(body, accept)); failures++; }
    // 6) 再滚到底 → 解锁
    ScrollTo(body, body.TextLength);
    checks++;
    if (!WaitEnabled(accept, true, 1500)) { report.AppendLine("FAIL warning accept should unlock after scrolling to bottom again: " + DebugState(body, accept)); failures++; }
    d.Close();
   }
   return failures;
  }

  // ---- 按版本首次：只认 disclaimerAcceptedVersion == ProductInfo.Version ----
  static int VersionFlagChecks(StringBuilder report, ref int checks) {
   int failures = 0;
   string dir = Path.Combine(Store.Data, "warning-selftest");
   try { Directory.CreateDirectory(dir); } catch (Exception) { }
   string st = Path.Combine(dir, "ui-state-" + Guid.NewGuid().ToString("N") + ".ini");

   checks++;
   if (FirstRun.DisclaimerAcceptedAt(st) || !FirstRun.ShouldShowDisclaimer(st)) { report.AppendLine("FAIL per-version: fresh state should show disclaimer"); failures++; }

   // 旧版只写 disclaimerAccepted=true（没有版本号）→ 不算本版已接受，本版仍弹一次
   File.WriteAllText(st, "disclaimerAccepted=true\n", new UTF8Encoding(false));
   checks++;
   if (FirstRun.DisclaimerAcceptedAt(st) || !FirstRun.ShouldShowDisclaimer(st)) { report.AppendLine("FAIL per-version: legacy flag without version must still show for " + ProductInfo.Version); failures++; }

   // 接受 → 记当前版本；其它键不能丢
   FirstRun.MarkViewportHint(st);
   FirstRun.AcceptDisclaimer(st);
   checks++;
   if (!FirstRun.DisclaimerAcceptedAt(st) || FirstRun.ShouldShowDisclaimer(st)) { report.AppendLine("FAIL per-version: accept should mark current version " + ProductInfo.Version); failures++; }
   checks++;
   if (FirstRun.DisclaimerAcceptedVersionAt(st) != ProductInfo.Version) { report.AppendLine("FAIL per-version: recorded version=" + FirstRun.DisclaimerAcceptedVersionAt(st) + " expected=" + ProductInfo.Version); failures++; }
   checks++;
   if (FirstRun.ViewportHintCountOf(st) != 1) { report.AppendLine("FAIL per-version: AcceptDisclaimer must not drop other keys (viewportHints=" + FirstRun.ViewportHintCountOf(st) + ")"); failures++; }
   checks++;
   if (File.ReadAllText(st, Encoding.UTF8).IndexOf("disclaimerAccepted=true", StringComparison.Ordinal) < 0) { report.AppendLine("FAIL per-version: legacy disclaimerAccepted=true should be kept for old readers"); failures++; }

   // 别的版本接受过 → 当前版本仍要弹
   File.WriteAllText(st, "disclaimerAccepted=true\ndisclaimerAcceptedVersion=" + ProductInfo.Version + "-other\n", new UTF8Encoding(false));
   checks++;
   if (FirstRun.DisclaimerAcceptedAt(st) || !FirstRun.ShouldShowDisclaimer(st)) { report.AppendLine("FAIL per-version: another version's acceptance must not count for " + ProductInfo.Version); failures++; }

   // 模拟下一次版本 bump（当前版本 + .next）→ 仍要重新弹
   File.WriteAllText(st, "disclaimerAccepted=true\ndisclaimerAcceptedVersion=" + ProductInfo.Version + ".next\n", new UTF8Encoding(false));
   checks++;
   if (FirstRun.DisclaimerAcceptedAt(st)) { report.AppendLine("FAIL per-version: next version must show the disclaimer again"); failures++; }

   // 再接受一次 → 恢复为当前版本
   FirstRun.AcceptDisclaimer(st);
   checks++;
   if (!FirstRun.DisclaimerAcceptedAt(st)) { report.AppendLine("FAIL per-version: re-accept should restore current version"); failures++; }

   // Program.cs:101 用的属性 FirstRun.DisclaimerAccepted（StatePath）同样按当前版本
   string state = FirstRun.StatePath;
   string saved = File.Exists(state) ? File.ReadAllText(state, Encoding.UTF8) : null;
   try {
    try { if (File.Exists(state)) File.Delete(state); } catch (Exception) { }
    checks++;
    if (FirstRun.DisclaimerAccepted) { report.AppendLine("FAIL per-version: FirstRun.DisclaimerAccepted should be false before accept (StatePath)"); failures++; }
    FirstRun.AcceptDisclaimer(state);
    checks++;
    if (!FirstRun.DisclaimerAccepted) { report.AppendLine("FAIL per-version: FirstRun.DisclaimerAccepted should be true after accept for " + ProductInfo.Version); failures++; }
    checks++;
    if (FirstRun.DisclaimerAcceptedVersion != ProductInfo.Version) { report.AppendLine("FAIL per-version: FirstRun.DisclaimerAcceptedVersion mismatch: " + FirstRun.DisclaimerAcceptedVersion); failures++; }
   } finally {
    try {
     if (saved == null) { if (File.Exists(state)) File.Delete(state); }
     else File.WriteAllText(state, saved, new UTF8Encoding(false));
    } catch (Exception) { }
   }
   return failures;
  }

  // ---- TrayNotify：API 存在 / 长度上限 / 多线程同时调用只用一个泵线程 ----
  static int TrayChecks(StringBuilder report, ref int checks) {
   int failures = 0;
   checks++;
   MethodInfo show = typeof(TrayNotify).GetMethod("Show", BindingFlags.Public | BindingFlags.Static, null, new Type[] { typeof(string), typeof(string) }, null);
   if (show == null || show.ReturnType != typeof(void)) { report.AppendLine("FAIL TrayNotify.Show(string title, string text) public static void missing"); failures++; }

   checks++;
   if (TrayNotify.FitTitle(" ") != "PCS" || TrayNotify.FitText(null) != "") { report.AppendLine("FAIL TrayNotify null/blank fallbacks"); failures++; }

   checks++;
   string over = TrayNotify.FitText(new string('长', 600));
   string overTitle = TrayNotify.FitTitle(new string('标', 200));
   if (over.Length > 255 || overTitle.Length > 63) { report.AppendLine("FAIL TrayNotify should truncate to NotifyIcon limits: text=" + over.Length + " title=" + overTitle.Length); failures++; }

   bool pumpWasRunning = TrayNotify.IsRunningForTest;
   int pumpsBefore = TrayNotify.PumpsStartedForTest;
   TrayNotify.SuppressBalloonForTest = true;
   TrayNotify.ResetDeliveredForTest();
   try {
    var ts = new Thread[4];
    int errors = 0; int calls = 0;
    for (int i = 0; i < ts.Length; i++) {
     ts[i] = new Thread(delegate() {
      for (int k = 0; k < 5; k++) {
       try { TrayNotify.Show("PCS 自测", "托盘气泡线程安全 #" + k); Interlocked.Increment(ref calls); }
       catch (Exception) { Interlocked.Increment(ref errors); }
      }
     });
     ts[i].IsBackground = true;
     ts[i].Start();
    }
    foreach (Thread t in ts) t.Join(5000);
    checks++;
    if (calls != 20 || errors != 0) { report.AppendLine("FAIL TrayNotify concurrent Show should never throw: calls=" + calls + " errors=" + errors); failures++; }
    checks++;
    if (!WaitDelivered(20, 4000)) { report.AppendLine("FAIL TrayNotify should deliver all 20 background-thread notifications to the pump thread: got " + TrayNotify.DeliveredForTest); failures++; }
    checks++;
    int pumpsAfterCalls = TrayNotify.PumpsStartedForTest - pumpsBefore;
    if (!TrayNotify.IsRunningForTest || pumpsAfterCalls != (pumpWasRunning ? 0 : 1)) { report.AppendLine("FAIL TrayNotify should reuse one pump thread: running=" + TrayNotify.IsRunningForTest + " newPumps=" + pumpsAfterCalls + " pumpWasRunning=" + pumpWasRunning); failures++; }

    TrayNotify.Shutdown();
    checks++;
    if (TrayNotify.IsRunningForTest) { report.AppendLine("FAIL TrayNotify.Shutdown should stop the pump thread"); failures++; }

    // 关闭后再 Show：应能重新懒启动（仍是一个 pump）
    TrayNotify.ResetDeliveredForTest();
    TrayNotify.Show("PCS 自测", "关闭后重启");
    checks++;
    if (!WaitDelivered(1, 3000)) { report.AppendLine("FAIL TrayNotify should restart after Shutdown: got " + TrayNotify.DeliveredForTest); failures++; }
    checks++;
    int pumpsAfterRestart = TrayNotify.PumpsStartedForTest - pumpsBefore;
    if (pumpsAfterRestart != (pumpWasRunning ? 1 : 2)) { report.AppendLine("FAIL TrayNotify should start exactly one fresh pump after Shutdown: newPumps=" + pumpsAfterRestart + " pumpWasRunning=" + pumpWasRunning); failures++; }
   } finally {
    TrayNotify.SuppressBalloonForTest = false;
    try { TrayNotify.Shutdown(); } catch (Exception) { }
   }
   return failures;
  }

  static bool WaitEnabled(Button b, bool expected, int timeoutMs) {
   var sw = System.Diagnostics.Stopwatch.StartNew();
   while (sw.ElapsedMilliseconds <= timeoutMs) {
    Application.DoEvents();
    if (b.Enabled == expected) return true;
    Thread.Sleep(20);
   }
   Application.DoEvents();
   return b.Enabled == expected;
  }

  static bool WaitDelivered(int want, int timeoutMs) {
   var sw = System.Diagnostics.Stopwatch.StartNew();
   while (sw.ElapsedMilliseconds <= timeoutMs) {
    if (TrayNotify.DeliveredForTest >= want) return true;
    Thread.Sleep(15);
   }
   return TrayNotify.DeliveredForTest >= want;
  }

  static void ScrollTo(RichTextBox rtb, int pos) {
   rtb.SelectionStart = Math.Max(0, Math.Min(rtb.TextLength, pos));
   rtb.SelectionLength = 0;
   rtb.ScrollToCaret();
   rtb.Refresh();
  }

  static string DebugState(RichTextBox body, Button accept) {
   int y = -1;
   try { y = body.GetPositionFromCharIndex(body.TextLength - 1).Y; } catch (Exception) { }
   return "len=" + body.TextLength + " lastY=" + y + " clientH=" + body.ClientSize.Height + " accept=" + accept.Enabled;
  }

  static IEnumerable<Control> All(Control root) { foreach (Control c in root.Controls) { yield return c; foreach (Control d in All(c)) yield return d; } }
 }
}
