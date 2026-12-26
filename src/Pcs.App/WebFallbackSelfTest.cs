using System;
using System.Text;

namespace Pcs {
 // 6.6.0：网页 AI 上传失败兜底 / 拒绝回答 / 同步合成粘贴 —— 纯函数与 JS 文本断言（纯离线，不碰真浏览器）。
 // Program.SelfTest 里按 DeepThinkSelfTest 的写法接：
 //   int wfChecks = 0; failures += WebFallbackSelfTest.Run(report, out wfChecks); checks += wfChecks;
 public static class WebFallbackSelfTest {
  public static int Run(StringBuilder report, out int checks) {
   int failures = 0; int n = 0;

   // ① 120 秒超时 / 每轮 3 次失败 / 最多 3 轮 / 拒绝语超过 3 次才停。
   int gotTimeout = WebQuizSession.ReplyTimeoutSeconds;
   int gotFailures = WebQuizSession.FailuresPerRound;
   int gotRounds = WebQuizSession.MaxUploadRounds;
   int gotRefusals = WebQuizSession.MaxRefusalHits;
   n++; if (gotTimeout != 120) { report.AppendLine("FAIL 6.6.0 reply timeout should be 120s, got " + gotTimeout); failures++; }
   n++; if (gotFailures != 3) { report.AppendLine("FAIL 6.6.0 failures per round should be 3, got " + gotFailures); failures++; }
   n++; if (gotRounds != 3) { report.AppendLine("FAIL 6.6.0 max upload rounds should be 3, got " + gotRounds); failures++; }
   n++; if (gotRefusals != 3) { report.AppendLine("FAIL 6.6.0 max refusal hits should be 3, got " + gotRefusals); failures++; }

   // ② 上传失败 3 次：前两轮 → 清空输入框重开；第 3 轮仍失败 → 停（TrayNotify + 抛异常）；没到 3 次 → 继续重试。
   n++; if (WebQuizSession.ShouldStopAfterUploadRound(1, 3) || WebQuizSession.ShouldStopAfterUploadRound(2, 3)) { report.AppendLine("FAIL 6.6.0 round 1/2 with 3 failures must clear input and restart, not stop"); failures++; }
   n++; if (!WebQuizSession.ShouldStopAfterUploadRound(3, 3)) { report.AppendLine("FAIL 6.6.0 round 3 with 3 failures must stop (TrayNotify + throw)"); failures++; }
   n++; if (WebQuizSession.ShouldStopAfterUploadRound(3, 2) || WebQuizSession.ShouldStopAfterUploadRound(1, 1)) { report.AppendLine("FAIL 6.6.0 must keep retrying before 3 failures in the round"); failures++; }

   // ③ 拒绝语：超过 3 次（第 4 次仍拒绝）才停；前 3 次 → 直接重发。
   n++; if (WebQuizSession.ShouldStopAfterRefusal(1) || WebQuizSession.ShouldStopAfterRefusal(3)) { report.AppendLine("FAIL 6.6.0 refusals 1..3 must resend, not stop"); failures++; }
   n++; if (!WebQuizSession.ShouldStopAfterRefusal(4)) { report.AppendLine("FAIL 6.6.0 refusal hit 4 (>3) must stop with TrayNotify + throw"); failures++; }

   // ④ 拒绝语匹配：容忍空白（空格/换行/制表/零宽），嵌在正文里也算；普通答案不算。
   string[] hits = new string[] {
    "你好，这个问题我暂时无法回答，让我们换个话题再聊聊吧。",
    "你好， 这个问题我暂时无法回答，\n让我们换个话题再聊聊吧。",
    "抱歉。\n\n你好，这个问题我暂时无法回答，让我们换个话题再聊聊吧。\n\n",
    "你好，这个问题我暂时无法回答，让我们换个话题再聊聊吧 。",
    "你好，\r\n这个问题我暂时无法回答，\t让我们换个话题再聊聊吧。",
    "你好，\u200b这个问题我暂时无法回答，让我们换个话题再聊聊吧。"
   };
   bool allHit = true;
   for (int i = 0; i < hits.Length; i++) if (!WebQuizSession.IsRefusal(hits[i])) allHit = false;
   n++; if (!allHit) { report.AppendLine("FAIL 6.6.0 IsRefusal must match the refusal phrase tolerating whitespace"); failures++; }
   n++; if (WebQuizSession.IsRefusal("1|B\n2|AC\n3|对")) { report.AppendLine("FAIL 6.6.0 IsRefusal must not match a normal answer"); failures++; }
   n++; if (WebQuizSession.IsRefusal("这个问题我暂时无法回答")) { report.AppendLine("FAIL 6.6.0 IsRefusal must require the full refusal phrase"); failures++; }
   n++; if (WebQuizSession.IsRefusal("") || WebQuizSession.IsRefusal(null)) { report.AppendLine("FAIL 6.6.0 IsRefusal must be false for empty/null"); failures++; }

   // ⑤ 清空输入框 JS：textarea/input 原生 value setter 置空 + contenteditable 清空 + input/change 事件；
   //    已贴的图（blob:/data:image 预览）也清；绝不动会话历史（不碰 localStorage/sessionStorage/history）。
   string clr = WebQuizSession.ClearInputScript();
   n++; if (clr.IndexOf("contenteditable", StringComparison.Ordinal) < 0 || clr.IndexOf("TEXTAREA", StringComparison.Ordinal) < 0 || clr.IndexOf("HTMLTextAreaElement.prototype", StringComparison.Ordinal) < 0 || clr.IndexOf("getOwnPropertyDescriptor(proto,'value')", StringComparison.Ordinal) < 0) { report.AppendLine("FAIL 6.6.0 ClearInputScript must clear textarea/input value via native setter and contenteditable"); failures++; }
   n++; if (clr.IndexOf("new Event('input'", StringComparison.Ordinal) < 0 || clr.IndexOf("new Event('change'", StringComparison.Ordinal) < 0 || clr.IndexOf("dispatchEvent", StringComparison.Ordinal) < 0) { report.AppendLine("FAIL 6.6.0 ClearInputScript must dispatch input + change events"); failures++; }
   n++; if (clr.IndexOf("blob:", StringComparison.Ordinal) < 0 || clr.IndexOf("data:image", StringComparison.Ordinal) < 0 || clr.IndexOf("removeChild", StringComparison.Ordinal) < 0 || clr.IndexOf("btn.click()", StringComparison.Ordinal) < 0) { report.AppendLine("FAIL 6.6.0 ClearInputScript must also clear pasted image previews near the input"); failures++; }
   n++; if (clr.IndexOf("compRoot", StringComparison.Ordinal) < 0 || clr.IndexOf("'发送'", StringComparison.Ordinal) < 0) { report.AppendLine("FAIL 6.6.0 ClearInputScript must scope preview cleanup to the composer (send-button container), not conversation history"); failures++; }
   n++; if (clr.IndexOf("localStorage", StringComparison.Ordinal) >= 0 || clr.IndexOf("sessionStorage", StringComparison.Ordinal) >= 0 || clr.IndexOf("pushState", StringComparison.Ordinal) >= 0 || clr.IndexOf("document.cookie", StringComparison.Ordinal) >= 0 || clr.IndexOf("markdown", StringComparison.Ordinal) >= 0) { report.AppendLine("FAIL 6.6.0 ClearInputScript must not touch conversation history"); failures++; }
   n++; if (clr.IndexOf("innerHTML=''", StringComparison.Ordinal) < 0 || clr.IndexOf("textContent=''", StringComparison.Ordinal) < 0 || clr.IndexOf("'CLEARED text='", StringComparison.Ordinal) < 0) { report.AppendLine("FAIL 6.6.0 ClearInputScript must clear contenteditable and report CLEARED"); failures++; }

   // ⑥ 同步合成粘贴 JS：atob → Uint8Array → File → DataTransfer → ClipboardEvent(paste)；全程同步（Eval 不等 Promise）。
   string syn = WebQuizSession.SyntheticPasteScript("QUJD");
   n++; if (syn.IndexOf("atob(", StringComparison.Ordinal) < 0 || syn.IndexOf("Uint8Array", StringComparison.Ordinal) < 0 || syn.IndexOf("new File(", StringComparison.Ordinal) < 0 || syn.IndexOf("new DataTransfer(", StringComparison.Ordinal) < 0) { report.AppendLine("FAIL 6.6.0 synthetic paste must build File/DataTransfer from atob base64"); failures++; }
   n++; if (syn.IndexOf("ClipboardEvent('paste'", StringComparison.Ordinal) < 0 || syn.IndexOf("clipboardData:dt", StringComparison.Ordinal) < 0 || syn.IndexOf("bubbles:true", StringComparison.Ordinal) < 0 || syn.IndexOf("cancelable:true", StringComparison.Ordinal) < 0 || syn.IndexOf("dispatchEvent", StringComparison.Ordinal) < 0) { report.AppendLine("FAIL 6.6.0 synthetic paste must dispatch ClipboardEvent(paste) with clipboardData and bubbles/cancelable"); failures++; }
   n++; if (syn.IndexOf("async ", StringComparison.Ordinal) >= 0 || syn.IndexOf("await ", StringComparison.Ordinal) >= 0 || syn.IndexOf("Promise", StringComparison.Ordinal) >= 0 || syn.IndexOf("fetch(", StringComparison.Ordinal) >= 0 || syn.IndexOf(".then(", StringComparison.Ordinal) >= 0) { report.AppendLine("FAIL 6.6.0 synthetic paste must be synchronous (no async/await/Promise/fetch)"); failures++; }
   n++; if (syn.IndexOf("\"QUJD\"", StringComparison.Ordinal) < 0 || syn.IndexOf("'PASTED'", StringComparison.Ordinal) < 0 || syn.IndexOf("'NOINPUT'", StringComparison.Ordinal) < 0 || syn.IndexOf("'ERR:'", StringComparison.Ordinal) < 0) { report.AppendLine("FAIL 6.6.0 synthetic paste must embed the base64 argument and report PASTED/NOINPUT/ERR"); failures++; }

   // ⑦ DOM 指纹：合成粘贴后用输入区图片/预览是否变化来确认；确认不了就退回系统剪贴板 + Ctrl+V。
   string probe = WebQuizSession.PasteProbeScript();
   n++; if (probe.IndexOf("blob:", StringComparison.Ordinal) < 0 || probe.IndexOf("data:image", StringComparison.Ordinal) < 0 || probe.IndexOf("querySelectorAll('img')", StringComparison.Ordinal) < 0 || probe.IndexOf("preview", StringComparison.Ordinal) < 0 || probe.IndexOf("return imgs+':'+chips", StringComparison.Ordinal) < 0) { report.AppendLine("FAIL 6.6.0 PasteProbeScript must fingerprint input-area img/preview nodes"); failures++; }
   n++; if (probe.IndexOf("async ", StringComparison.Ordinal) >= 0 || probe.IndexOf("await ", StringComparison.Ordinal) >= 0 || probe.IndexOf("Promise", StringComparison.Ordinal) >= 0) { report.AppendLine("FAIL 6.6.0 PasteProbeScript must be synchronous"); failures++; }

   // ⑧ 6.6.0-r 中5：自检 watchdog 必须覆盖最坏情况（旧 520s 远小于单次 ~18min）；Stop 后的旧线程靠 cancelled 探针取消。
   n++; if (LongGrassViewModel.SelfCheckWatchdogSeconds <= 520) { report.AppendLine("FAIL 6.6.0-r self-check watchdog must be longer than the old 520s, got " + LongGrassViewModel.SelfCheckWatchdogSeconds); failures++; }
   n++; if (LongGrassViewModel.SelfCheckWatchdogSeconds < 3 * (30 + WebQuizSession.MaxUploadRounds * WebQuizSession.FailuresPerRound * WebQuizSession.ReplyTimeoutSeconds)) { report.AppendLine("FAIL 6.6.0-r self-check watchdog must cover 3 worst-case attempts (30s wait + 3 rounds x 3 x 120s), got " + LongGrassViewModel.SelfCheckWatchdogSeconds); failures++; }
   n++; if (LongGrassViewModel.SelfCheckTimedOut(520) || LongGrassViewModel.SelfCheckTimedOut(LongGrassViewModel.SelfCheckWatchdogSeconds)) { report.AppendLine("FAIL 6.6.0-r self-check watchdog must not fire at 520s or exactly at the limit"); failures++; }
   n++; if (!LongGrassViewModel.SelfCheckTimedOut(LongGrassViewModel.SelfCheckWatchdogSeconds + 1)) { report.AppendLine("FAIL 6.6.0-r self-check watchdog must still fire after the limit"); failures++; }
   var stale = new WebQuizSession(new FakeHost(), delegate(string line) { });
   string cmsg = stale.SelfCheck(delegate { return true; });
   n++; if (string.IsNullOrEmpty(cmsg) || cmsg.IndexOf("已停止") < 0) { report.AppendLine("FAIL 6.6.0-r SelfCheck(cancelled) must abort before touching the browser: " + cmsg); failures++; }
   n++; if (!WebQuizSession.IsStopException(new WebQuizStoppedException("x")) || WebQuizSession.IsStopException(new InvalidOperationException("x"))) { report.AppendLine("FAIL 6.6.0-r IsStopException classification is wrong"); failures++; }
   checks = n;
   return failures;
  }
 }
}
