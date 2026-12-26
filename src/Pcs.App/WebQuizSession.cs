using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using CoursePilot;

namespace Pcs {
 // 6.6.0-r：网页 AI 到达「上传重试上限 / 拒绝到上限」时必须停下等用户 —— 这是不可重试的停点，
 //          与普通失败（网络/输入失败还能再试）区分开：QuizFlow 捕获后直接 Stop，自检循环也不再重试。
 public sealed class WebQuizStoppedException : InvalidOperationException {
  public WebQuizStoppedException(string message) : base(message) { }
 }

 // 6.4.0：网页 AI 会话模块整体重写（替代 WebQuizChannel + WebAnswerDom 两个旧文件）。
 // 单线程状态机：OpenWindow → WaitInput → Fill → Paste → Send → WaitReply → Done / Failed → 切回课程。
 // 自检 SelfCheck 和答题 Ask 走同一条流程，只换提示词和"回复是否算数"的判据。
 public sealed class WebQuizSession {
  readonly IHost host;
  readonly Action<string> log;
  string auxTarget = "";
  string auxUrl = "";

  sealed class ReplySnap { public string Text = ""; public int Count; }
  // 6.5.2：新回复与旧回复文本完全相同、又读不到 DOM 新节点时，文本稳定这么多秒且页面不忙，才按新回复接受（不再死等 120s）。
  const int SameReplyStableSeconds = 10;
  // 6.6.0：等回复 120 秒超时；同一轮 3 次上传失败 → 清空输入框重开一轮；最多 3 轮；拒绝语累计超过 3 次也停。
  internal const int ReplyTimeoutSeconds = 120;
  internal const int FailuresPerRound = 3;
  internal const int MaxUploadRounds = 3;
  internal const string RefusalPhrase = "你好，这个问题我暂时无法回答，让我们换个话题再聊聊吧。";
  internal const int MaxRefusalHits = 3;

  public WebQuizSession(IHost host, Action<string> log) { this.host = host; this.log = log ?? delegate { }; }

  // ---------- 对外两个入口 ----------
  public string SelfCheck() { return SelfCheck(null); }
  // 6.6.0-r：cancelled 非空时，各等待循环会轮询它 —— Stop 作废旧自检线程后可在 1~2 秒内退出（不再空等 120 秒）。
  //          到上限的 WebQuizStoppedException 继续往外抛，让自检循环直接停下（不再当普通失败重试 3 次）。
  public string SelfCheck(Func<bool> cancelled) {
   try { Run(null, "请只回复这句话：网页自检已经通过啦。", "", true, cancelled); return ""; }
   catch (WebQuizStoppedException) { throw; }
   catch (Exception ex) { return ex.Message; }
  }

  public string Ask(Bitmap shot, string prompt) {
   string nonce = "N" + Guid.NewGuid().ToString("N").Substring(0, 6);
   string endLine = "编号 " + nonce;
   return Run(shot, prompt + "\n全部答完后另起一行只写：" + endLine, endLine, false, null);
  }

  // 6.5.1：不带「编号 Nxxx」指令的调用 —— 输出格式完全由提示词自己决定（如视觉复核的「只输出这些行」）。
  // 旧 Ask 会在 prompt 末尾硬加一行「编号 Nxxx」，和「只输出这些行」冲突；而且同会话已含初答，复核易复述。
  // 6.5.2：每次调用生成唯一随机结束编号，替换提示词自己约定的结束行（「复核完毕」→「复核完毕 ENDxxxxxxxxxx」，
  //         示例同步替换）；只有回复最后一行出现这个编号才算完成，思考/旧回复里读到通用词不再误判。
  public string AskDirect(Bitmap shot, string prompt) {
   if (string.IsNullOrEmpty(prompt)) throw new ArgumentException("提示词不能为空", "prompt");
   string token = NewEndToken();
   string baseMarker = EndMarker(prompt);
   string endLine = baseMarker.Length > 0 ? baseMarker + " " + token : "完成 " + token;
   return Run(shot, WithEndToken(prompt, token), endLine, false, null);
  }

  // 6.5.2：本轮唯一的结束编号（纯函数，自测可验）。
  public static string NewEndToken() {
   return "END" + Guid.NewGuid().ToString("N").Substring(0, 10).ToUpperInvariant();
  }

  // 6.5.2：把提示词里的「最后另起一行只写：X」改成「X <token>」（示例里的 X 一并改），
  //         没有约定结束标记时在末尾补一行「最后另起一行只写：完成 <token>」。
  public static string WithEndToken(string prompt, string token) {
   if (string.IsNullOrEmpty(prompt) || string.IsNullOrEmpty(token)) return prompt ?? "";
   string marker = EndMarker(prompt);
   if (marker.Length == 0) return prompt.TrimEnd() + "\n最后另起一行只写：完成 " + token;
   return prompt.Replace(marker, marker + " " + token);
  }

  // 6.5.2：结束标记只认「回复最后一行（跳过末尾空行）就是整行结束标记」——正文/思考/引用的提示词里提一嘴都不算。
  public static bool HasEndMarkerLine(string reply, string endLine) {
   if (string.IsNullOrEmpty(reply) || string.IsNullOrEmpty(endLine)) return false;
   string[] lines = reply.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
   for (int i = lines.Length - 1; i >= 0; i--) {
    string line = (lines[i] ?? "").Trim();
    if (line.Length == 0) continue;
    return EndLineKey(line) == EndLineKey(endLine);
   }
   return false;
  }

  // 结束行归一：去 markdown 包裹/末尾标点/空白/冒号，只用于整行相等判断（不做包含匹配，避免思考里引用提示词被当完成）。
  static string EndLineKey(string s) {
   if (s == null) return "";
   s = s.Trim();
   s = s.Trim('`', '*', '_', '#', '>', ' ', '\"', '“', '”');
   s = s.TrimEnd('。', '.', '!', '！');
   s = s.Replace(" ", "").Replace("\t", "").Replace("：", "").Replace(":", "");
   return s;
  }

  // 6.5.1：从提示词里读出它自己约定的结束标记（没有 = ""）。纯函数，自测用。
  public static string EndMarker(string prompt) {
   if (string.IsNullOrEmpty(prompt)) return "";
   Match m = Regex.Match(prompt, "最后另起一行只写[：:]\\s*([^\\s，。,.）)」\\r\\n]+)");
   return m.Success ? m.Groups[1].Value : "";
  }

  public static string BuildQuizPrompt() {
   return "这是一页学习通「章节测验」的截图。只输出答案，一行一题。每行写成：题号|答案。题号从1开始连续编号，答案只能是 A-F 的字母组合，或 对，或 错，或 看不清。示例：\n" +
    "1|B\n2|AC\n3|对\n4|看不清\n" +
    "除题号外不要任何数字，不要标点，不要解释，不要 markdown。不要遗漏任何一题。";
  }

  public static string BuildScreenshotPrompt() {
   return "请根据我粘贴的题目截图作答。只返回：1) 答案（选项字母或文字） 2) 置信度（0-1） 3) 一句话理由。看不清就说看不清，不要猜。";
  }

  // ---------- 状态机 ----------
  // marker：回复完成标记（旧 Ask 传随机编号 nonce；AskDirect 传提示词自己的结束标记，可为空）。
  // 6.6.0：一次发送 = 一次上传尝试；同一轮最多 3 次失败 → JS 清空输入框（文字 + 已贴的图，不动会话历史）→
  //        重新填 prompt、重新贴图、重新发送（重开一轮、失败计数清零）；最多 3 轮；还不行 → TrayNotify + 抛异常停下。
  //        回复命中拒绝语 → 直接重发同一 prompt（不算上传失败）；累计超过 3 次 → TrayNotify + 抛异常停下等用户。
  string Run(Bitmap shot, string prompt, string marker, bool selfCheck, Func<bool> cancelled) {
   if (Cancelled(cancelled)) throw new OperationCanceledException("网页 AI 已停止，放弃本次请求");
   var bh = BrowserHost.Current;
   if (!bh.IsConnected) throw new InvalidOperationException("还没连上专用浏览器");
   string url = (Options.Read("ai.webUrl", "https://chat.deepseek.com/") ?? "").Trim();
   if (url.Length == 0) throw new InvalidOperationException("网页版地址是空的");
   string course = bh.TargetId;
   bool switched = false;
   try {
    int ww = 520, wh = 860;
    try { string[] pcs = (Options.Read("ai.webSize", "520x860") ?? "").Trim().ToLower().Split('x'); if (pcs.Length == 2) { ww = int.Parse(pcs[0]); wh = int.Parse(pcs[1]); } } catch (Exception) { ww = 520; wh = 860; }
    if (auxTarget.Length == 0 || auxUrl != url) { auxTarget = bh.OpenAuxWindow(url, ww, wh); auxUrl = url; log("已开网页版 AI 窗口（" + ww + "x" + wh + "）：" + url); }
    try { bh.SwitchTab(auxTarget); } catch (InvalidOperationException) { auxTarget = bh.OpenAuxWindow(url, ww, wh); bh.SwitchTab(auxTarget); }
    switched = true;
    log("切到网页版 AI 窗口，等输入框出现…");

    bool ready = false;
    for (int i = 0; i < 30; i++) {
     if (Cancelled(cancelled)) throw new OperationCanceledException("网页 AI 已停止，放弃本次请求");
     string st = "";
     try { st = host.Eval("(function(){return (document.readyState||'')+'|'+(document.querySelector('textarea,[contenteditable=true]')?'1':'0');})()"); } catch (Exception exWait) { log("等输入框时读页面失败：" + exWait.Message); }
     if (st != null && st.IndexOf("|1", StringComparison.Ordinal) >= 0) { ready = true; break; }
     Thread.Sleep(1000);
    }
    if (!ready) throw new InvalidOperationException("网页 AI 窗口 30 秒内没出现输入框");

    // 6.5.6：切到 aux、等输入框出现之后、填提示词之前，确保 DeepSeek 网页版「深度思考」开关是开的（SelfCheck 同路）。
    // 6.5.6 盲审：只有 chat.deepseek.com 才找这个开关；其它网页版站点没有它，直接跳过，别空等 1.2 秒或误点别家页面。
    if (IsDeepSeekWebUrl(url)) {
     try { EnsureDeepThinking(); } catch (Exception exDT) { log("开启深度思考失败（忽略，继续）：" + exDT.Message); }
    }

    int refusalHits = 0;
    string lastFail = "";
    for (int round = 1; round <= MaxUploadRounds; round++) {
     if (Cancelled(cancelled)) throw new OperationCanceledException("网页 AI 已停止，放弃本次请求");
     int failures = 0;
     bool textReady = false;
     bool imageReady = shot == null;
     while (failures < FailuresPerRound) {
      if (Cancelled(cancelled)) throw new OperationCanceledException("网页 AI 已停止，放弃本次请求");
      UploadAttempt a = TryUpload(shot, prompt, marker, selfCheck, ref textReady, ref imageReady, cancelled);
      if (a.Ok) return a.Reply;
      if (a.Refusal) {
       refusalHits++;
       log("网页 AI 拒绝回答（第 " + refusalHits + " 次）：" + Shorten(a.RefusalText, 40));
       if (ShouldStopAfterRefusal(refusalHits)) StopWithTray("网页 AI 已 " + refusalHits + " 次拒绝回答，先停下，请手动处理后再继续");
       log("拒绝回答 → 直接重发同一 prompt（第 " + (refusalHits + 1) + " 次发送，不清空会话历史）");
       continue;
      }
      failures++;
      lastFail = a.Fail;
      log("第 " + round + " 轮第 " + failures + " 次上传失败：" + a.Fail);
      if (failures < FailuresPerRound) Thread.Sleep(500);
     }
     if (ShouldStopAfterUploadRound(round, failures)) StopWithTray("网页 AI 上传失败：重试 " + MaxUploadRounds + " 轮 × " + FailuresPerRound + " 次仍失败（" + lastFail + "），已停下");
     log("第 " + round + " 轮第 " + FailuresPerRound + " 次上传失败，清空输入框重发");
     ClearInput();
     Thread.Sleep(500);
    }
    throw new WebQuizStoppedException("网页 AI 上传失败：重试次数已用尽");
   } finally {
    if (switched) { try { bh.SwitchTab(course); log("切回课程标签"); } catch (Exception ex) { log("切回课程标签失败：" + ex.Message); } }
   }
  }

  // 6.6.0：一次上传尝试的三选一结果：成功 / 命中拒绝语 / 失败（计 1 次上传失败）。
  sealed class UploadAttempt {
   public bool Ok;
   public bool Refusal;
   public string Reply = "";
   public string RefusalText = "";
   public string Fail = "";
  }

  enum ReplyOutcome { Ok, Refusal, Timeout }

  // 6.6.0：一次上传尝试 —— 没准备好就 聚焦→填 prompt→贴图；然后 读旧回复→发送→等回复（120 秒）。
  // textReady / imageReady 让同一轮内的重试只补没做成的步骤：发送失败只重发（不重复贴图）；超时/拒绝后编辑框已消费 → 重新填、重新贴。
  UploadAttempt TryUpload(Bitmap shot, string prompt, string marker, bool selfCheck, ref bool textReady, ref bool imageReady, Func<bool> cancelled) {
   var a = new UploadAttempt();
   string why;
   if (!textReady) {
    if (!FocusInput(out why)) { a.Fail = why; return a; }
    if (!InsertText(prompt, out why)) { a.Fail = why; return a; }
    textReady = true;
   }
   if (!imageReady) {
    if (!PasteImage(shot, out why)) { a.Fail = why; return a; }
    imageReady = true;
   }
   Thread.Sleep(shot != null ? 800 : 300);
   ReplySnap beforeSnap = new ReplySnap();
   string beforeErr;
   beforeSnap = ReadReplySnap(out beforeErr);
   if (beforeErr.Length > 0) log("发送前读旧回复失败（忽略）：" + beforeErr);
   string before = beforeSnap.Text;
   int beforeCount = beforeSnap.Count;
   log("发送前最后一条回复 " + before.Length + " 字（回复节点 " + beforeCount + " 个）：" + (before.Length > 30 ? before.Substring(0, 30) : before));
   string sent = "";
   try { host.KeyChord("ENTER"); sent = "回车(CDP)"; } catch (Exception) { }
   if (string.IsNullOrEmpty(sent)) { string c = ClickSend(); if (c.Length > 0) sent = c; }
   if (string.IsNullOrEmpty(sent)) { a.Fail = "没找到发送按钮，也没能回车发送"; return a; }
   log("已发送（" + sent + "），等网页 AI 回复…");

   string reply, fail;
   ReplyOutcome o = WaitForReply(before, beforeCount, marker, selfCheck, out reply, out fail, cancelled);
   if (o == ReplyOutcome.Ok) { a.Ok = true; a.Reply = reply; return a; }
   // 发出去之后编辑框已被消费：下一次要么是拒绝后重发，要么是失败后重试 → 都要重新填 prompt、重新贴图。
   textReady = false;
   imageReady = shot == null;
   if (o == ReplyOutcome.Refusal) { a.Refusal = true; a.RefusalText = reply; return a; }
   a.Fail = fail;
   return a;
  }

  // 6.6.0：等一次回复，最多 120 秒。沿用 6.5.2 的判据：结束编号命中最后一行 / 自检含「通过」/ 稳定 3 秒 / 同文稳定（AcceptSameText）。
  // 读到候选回复时先查拒绝语（IsRefusal）；120 秒读不到有效回复 = 1 次上传失败（不再拿 lastGood 凑合返回，交外层清空重发）。
  ReplyOutcome WaitForReply(string before, int beforeCount, string marker, bool selfCheck, out string reply, out string fail, Func<bool> cancelled) {
   reply = ""; fail = "";
   string last = ""; int stable = 0; string lastGood = ""; int sameWait = 0;
   string lastReadErr = "";
   for (int i = 0; i < ReplyTimeoutSeconds; i++) {
    Thread.Sleep(1000);
    if (Cancelled(cancelled)) throw new OperationCanceledException("网页 AI 已停止，放弃本次回复等待");
    string readErr;
    ReplySnap sn = ReadReplySnap(out readErr);
    if (!string.IsNullOrEmpty(readErr)) lastReadErr = readErr;
    string now = sn.Text;
    if (i % 10 == 9) log("等回复 " + (i + 1) + " 秒：读到 " + now.Length + " 字" + (now == before ? "，还是旧的那条" : "，有新文字"));
    if (string.IsNullOrEmpty(now)) { sameWait = 0; continue; }
    bool sameAsBefore = before.Length > 0 && now == before;
    bool grewNode = sn.Count > beforeCount;   // 6.5.2：DOM 里多了回复节点/序号
    if (sameAsBefore) {
     // 6.5.2 终审：节点数增长不等于新正文已经出来 —— 末个 markdown 仍是旧文时，若走常规 stable≥3，
     //           会在页面还忙（正在思考/生成中）时约 4 秒就把旧文当新回复返回。
     //           同文（无论 grewNode）一律不进常规 stable 接受：必须 PageBusy() 为假，且同文连续稳定够久，
     //           grewNode → 3 秒；节点数也没增 → SameReplyStableSeconds=10 秒。
     sameWait++;
     if (AcceptSameText(sameWait, grewNode, PageBusy())) {
      log("新旧回复文本完全相同，页面已不忙且连续 " + sameWait + " 秒无变化 → 按新回复接受");
      reply = CleanReply(now, marker);
      return IsRefusal(reply) ? ReplyOutcome.Refusal : ReplyOutcome.Ok;
     }
     continue;
    }
    sameWait = 0;
    if (now.Length < 40 && (now.IndexOf("深度思考") >= 0 || now.IndexOf("正在思考") >= 0 || now.IndexOf("思考中") >= 0)) continue;
    if (now == last) stable++; else { stable = 0; last = now; }
    if (now.Length >= 4) lastGood = now;
    if (!selfCheck && marker.Length > 0 && stable >= 1 && HasEndMarkerLine(now, marker)) {
     log("已读取网页回复（" + now.Length + " 字，结束编号命中最后一行）");
     reply = CleanReply(now, marker);
     return IsRefusal(reply) ? ReplyOutcome.Refusal : ReplyOutcome.Ok;
    }
    if (selfCheck && now.IndexOf("通过") >= 0) {
     reply = CleanReply(now, marker);
     if (IsRefusal(reply)) return ReplyOutcome.Refusal;
     log("网页 AI 自检通过，回复：" + now.Substring(0, Math.Min(now.Length, 20)));
     reply = "";
     return ReplyOutcome.Ok;
    }
    if (stable >= 3) {
     log("已读取网页回复（" + now.Length + " 字）");
     reply = CleanReply(now, marker);
     return IsRefusal(reply) ? ReplyOutcome.Refusal : ReplyOutcome.Ok;
    }
   }
   fail = lastGood.Length > 0
    ? "等回复 " + ReplyTimeoutSeconds + " 秒超时（只读到不稳定片段 " + lastGood.Length + " 字）"
    : (lastReadErr.Length > 0 ? "等回复 " + ReplyTimeoutSeconds + " 秒超时，读不到回复：" + lastReadErr : "等回复 " + ReplyTimeoutSeconds + " 秒超时，没读到回复");
   if (selfCheck) fail += "（没读到含「通过」的回复）";
   return ReplyOutcome.Timeout;
  }

  // 6.6.0：这一轮 3 次失败后怎么办 —— 还没到第 3 轮 → 清空输入框重开一轮；已是第 3 轮 → 停（托盘通知 + 抛异常）。纯函数，自测可验。
  internal static bool ShouldStopAfterUploadRound(int round, int failuresInRound) {
   return failuresInRound >= FailuresPerRound && round >= MaxUploadRounds;
  }

  // 6.6.0：拒绝回答累计超过 3 次（第 4 次仍拒绝）→ 停（托盘通知 + 抛异常）。纯函数，自测可验。
  internal static bool ShouldStopAfterRefusal(int refusalHits) {
   return refusalHits > MaxRefusalHits;
  }

  // 6.6.0：回复里含拒绝语（容忍空白：空白全去掉再比）。纯函数，自测可验。
  internal static bool IsRefusal(string reply) {
   if (string.IsNullOrEmpty(reply)) return false;
   string a = StripWhitespace(reply);
   string b = StripWhitespace(RefusalPhrase);
   if (a.Length == 0 || b.Length == 0) return false;
   return a.IndexOf(b, StringComparison.Ordinal) >= 0;
  }

  static string StripWhitespace(string s) {
   if (string.IsNullOrEmpty(s)) return "";
   var sb = new StringBuilder(s.Length);
   for (int i = 0; i < s.Length; i++) {
    char c = s[i];
    if (!char.IsWhiteSpace(c) && c != '\u200b' && c != '\uFEFF') sb.Append(c);
   }
   return sb.ToString();
  }

  static string Shorten(string s, int max) {
   if (string.IsNullOrEmpty(s)) return "";
   s = s.Replace("\r", " ").Replace("\n", " ").Trim();
   return s.Length <= max ? s : s.Substring(0, max) + "…";
  }

  // 6.6.0：右下角托盘气泡通知（Pcs.TrayNotify），随后抛异常停下（不再自动重试）。
  static void StopWithTray(string message) {
   try { TrayNotify.Show("网页 AI", message); } catch (Exception) { }
   throw new WebQuizStoppedException(message);
  }

  // 6.6.0-r：这条异常是不是「已到上限，必须停」——QuizFlow / 自检循环据此直接停，不能再当普通失败重试。
  public static bool IsStopException(Exception ex) {
   for (Exception e = ex; e != null; e = e.InnerException) if (e is WebQuizStoppedException) return true;
   return false;
  }

  // 6.6.0-r：外部取消探针（Stop 作废旧线程）——探针自己抛异常时不取消，别把页面错误当取消。
  static bool Cancelled(Func<bool> cancelled) {
   try { return cancelled != null && cancelled(); } catch (Exception) { return false; }
  }

  // 6.5.2 终审：同文（旧回复文本还没变）时按新回复接受的判据 —— 必须页面不忙，且同文稳定够久：
  //            grewNode（DOM 多了回复节点）→ 3 秒；节点数也没增 → SameReplyStableSeconds=10 秒。
  internal static bool AcceptSameText(int sameWait, bool grewNode, bool pageBusy) {
   return sameWait >= (grewNode ? 3 : SameReplyStableSeconds) && !pageBusy;
  }

 static string CleanReply(string s, string marker) {
   var lines = s.Split('\n'); var sb = new StringBuilder();
   foreach (var l in lines) {
    bool drop = (marker.Length > 0 && (l.IndexOf(marker) >= 0 || EndLineKey(l) == EndLineKey(marker)));
    if (!drop && l.Length <= 30 && l.IndexOf("编号") >= 0) drop = true;   // 6.4.1：编号行即使被改大小写/丢了 N 也清掉
    if (!drop) sb.AppendLine(l);
   }
   return sb.ToString().Trim();
  }


  // ---------- DeepSeek 网页版「深度思考」开关 ----------
  // 6.5.6：网页版默认不勾选深度思考，发问前先确保它开着。新版 chat.deepseek.com 的开关是带 aria-pressed 的
  // div.ds-toggle-button（没有 role=button），旧版是 button/[role=button]；统一按文字「深度思考」找。
  // 6.5.6 盲审：
  //  * 只看开关自己的 aria-pressed：为 false 直接判 OFF，不再向上找 active/selected 类（否则会误判已开、不点击）。
  //  * 只在 textarea 附近的输入区容器里找；主选择器找不到时 fallback 也只扫这个容器，绝不扫全页（侧栏历史同名）。
  //  * 脚本只做 DOM 原语：mode=0 未开就 click；mode=1 只读状态。返回 ON/OFF/CLICKED/CLICKFAIL/NOTFOUND。
  internal static string DeepThinkScript(int mode) {
   string js = @"(function(mode){
    function vis(e){if(!e)return false;var r=e.getBoundingClientRect();return r.width>0&&r.height>0;}
    function txt(e){return String((e.innerText||e.textContent||'')+' '+(e.getAttribute('aria-label')||'')+' '+(e.getAttribute('title')||'')).replace(/\s+/g,'');}
    function state(e){
     if(!e||!e.getAttribute)return '';
     var ap=String(e.getAttribute('aria-pressed')||'').toLowerCase();
     if(ap==='true')return 'ON';
     if(ap==='false')return 'OFF';
     var ac=String(e.getAttribute('aria-checked')||'').toLowerCase();
     if(ac==='true')return 'ON';
     if(ac==='false')return 'OFF';
     var ds=String(e.getAttribute('data-state')||e.getAttribute('data-active')||'').toLowerCase();
     if(ds==='on'||ds==='true'||ds==='checked'||ds==='active')return 'ON';
     if(ds==='off'||ds==='false'||ds==='unchecked'||ds==='inactive')return 'OFF';
     var cs=String(e.className||'').split(/\s+/);
     for(var i=0;i<cs.length;i++){if(/(^|[-_])(active|selected|checked|on)$/i.test(cs[i]))return 'ON';}
     return '';
    }
    function inputEl(){
     var sels=['textarea','[contenteditable=true]','input[type=text]'];
     for(var i=0;i<sels.length;i++){var es=document.querySelectorAll(sels[i]);for(var j=es.length-1;j>=0;j--){if(vis(es[j]))return es[j];}}
     return null;
    }
    function inSidebar(e){try{var z=e.closest&&e.closest('aside,nav,[role=navigation],[class*=sidebar],[class*=history]');return !!(z&&!(ta&&z.contains(ta)));}catch(x){return false;}}
    function hitIn(root){
     var all=root.querySelectorAll('button,[role=button],[role=switch],label,[aria-pressed],.ds-toggle-button');
     var hit=null;
     for(var i=0;i<all.length;i++){var e=all[i];if(!vis(e)||inSidebar(e))continue;var t=txt(e);if(t.indexOf('深度思考')<0)continue;if(!hit||t.length<txt(hit).length)hit=e;}
     if(hit)return hit;
     var cands=root.querySelectorAll('div,span,a,p');
     for(var i=0;i<cands.length;i++){
      var e=cands[i];if(!vis(e)||inSidebar(e))continue;var t=txt(e);if(t.indexOf('深度思考')<0||t.length>24)continue;
      if(e.closest&&e.closest('[class*=markdown],[class*=message]'))continue;
      var deeper=false;for(var j=0;j<e.children.length;j++){if(txt(e.children[j]).indexOf('深度思考')>=0){deeper=true;break;}}
      if(deeper)continue;
      return e;
     }
     return null;
    }
    var ta=inputEl();
    if(!ta)return 'NOTFOUND';
    var hit=null;
    var q=ta.parentElement;
    for(var d=0;d<6&&q&&q!==document.body&&q!==document.documentElement;d++){hit=hitIn(q);if(hit)break;q=q.parentElement;}
    if(!hit)return 'NOTFOUND';
    var tgt=hit;
    try{var up=hit.closest&&hit.closest('button,[role=button],[role=switch],label,[aria-pressed],.ds-toggle-button');if(up)tgt=up;}catch(e){}
    var s=state(tgt);
    if(s===''){
     var a=tgt.parentElement;
     for(var k=0;k<4&&a;k++){var ps=state(a);if(ps==='ON'){s='ON';break;}if(ps==='OFF'){s='OFF';break;}a=a.parentElement;}
    }
    if(s==='ON')return 'ON';
    if(mode===1)return 'OFF';
    try{tgt.click();}catch(e){return 'CLICKFAIL';}
    return 'CLICKED';
   })(MODE)";
   return js.Replace("MODE", mode == 1 ? "1" : "0");
  }

  // 6.5.6 盲审：只有 chat.deepseek.com 网页版才需要「深度思考」开关；其它站直接跳过（别空等 1.2 秒、别误点）。
  internal static bool IsDeepSeekWebUrl(string url) {
   Uri uri;
   if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
   if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
   return string.Equals(uri.Host.TrimEnd('.'), "chat.deepseek.com", StringComparison.OrdinalIgnoreCase);
  }

  // 6.5.6 盲审：点后 350ms 再读一次；仍 OFF 就再点一次（只重试一次），再读确认。只读/点击都用 DeepThinkScript。
  internal void EnsureDeepThinking() {
   string state = "";
   for (int i = 0; i < 5; i++) {
    state = (host.Eval(DeepThinkScript(0)) ?? "").Trim();
    if (state == "ON" || state == "CLICKED" || state == "CLICKFAIL") break;
    if (state != "NOTFOUND") break;
    if (i < 4) Thread.Sleep(300);
   }
   if (state == "ON") { log("深度思考开关已开启"); return; }
   if (state == "CLICKFAIL") { log("点击「深度思考」开关失败（继续）"); return; }
   if (state != "CLICKED") { log("没找到「深度思考」开关（可能网页改版），按原样继续"); return; }
   for (int tries = 1; tries <= 2; tries++) {
    Thread.Sleep(350);
    string after = "";
    try { after = (host.Eval(DeepThinkScript(1)) ?? "").Trim(); } catch (Exception ex) { log("读深度思考开关状态失败：" + ex.Message); }
    if (after == "ON") { log(tries == 1 ? "已打开「深度思考」开关" : "重试后已打开「深度思考」开关"); return; }
    if (after != "OFF" || tries == 2) break;
    log("点击后「深度思考」开关仍关闭，再点一次");
    string again = "";
    try { again = (host.Eval(DeepThinkScript(0)) ?? "").Trim(); } catch (Exception ex) { log("重试点击「深度思考」开关失败：" + ex.Message); }
    if (again == "ON") { log("已打开「深度思考」开关"); return; }
    if (again != "CLICKED") { log("重试「深度思考」开关失败（继续）"); return; }
   }
   log("已点击「深度思考」开关（未读到选中态，继续）");
  }

  // ---------- DOM 原语（无状态） ----------
  bool FocusInput(out string reason) {
   reason = "";
   try {
    string r = host.Eval("(function(){var el=document.querySelector('textarea,[contenteditable=true],input[type=text]');if(!el)return 'NOINPUT';el.focus();return 'OK';})()");
    if (r == "OK") return true;
    reason = "网页里没有找到可输入的对话框"; return false;
   } catch (Exception ex) { reason = "定位输入框失败：" + ex.Message; return false; }
  }

  bool InsertText(string text, out string reason) {
   reason = "";
   try {
    string js = "(function(t){var el=document.querySelector('textarea,[contenteditable=true],input[type=text]');if(!el)return 'NOINPUT';el.focus();if(el.tagName==='TEXTAREA'||el.tagName==='INPUT'){try{var proto=el.tagName==='TEXTAREA'?window.HTMLTextAreaElement.prototype:window.HTMLInputElement.prototype;var setter=Object.getOwnPropertyDescriptor(proto,'value').set;setter.call(el,t);}catch(e){el.value=t;}el.dispatchEvent(new Event('input',{bubbles:true}));el.dispatchEvent(new Event('change',{bubbles:true}));return 'VALUE';}try{document.execCommand('selectAll',false,null);document.execCommand('insertText',false,t);}catch(e){}return 'EDIT';})(" + JsString(text) + ")";
    string r = host.Eval(js);
    if (r == "VALUE" || r == "EDIT") return true;
    reason = "填写提示词失败"; return false;
   } catch (Exception ex) { reason = "填写提示词失败：" + ex.Message; return false; }
  }

  string ClickSend() {
   try {
    string js = "(function(){var els=document.querySelectorAll('button,[role=button]');var best=null;for(var i=0;i<els.length;i++){var e=els[i];var r=e.getBoundingClientRect();if(r.width<=0||r.height<=0)continue;if(e.disabled||e.getAttribute('aria-disabled')==='true')continue;var t=((e.innerText||'')+' '+(e.getAttribute('aria-label')||'')+' '+(e.title||'')).trim().toLowerCase();var c=String(e.className||'');if(t.indexOf('发送')>=0||t.indexOf('send')>=0||e.type==='submit'||c.toLowerCase().indexOf('send')>=0){e.click();return t||'icon';}if(e.querySelector('svg')&&best==null)best=e;}if(best){best.click();return 'svg-icon';}return '';})()";
    string hit = host.Eval(js);
    return hit == null ? "" : hit.Trim();
   } catch (Exception ex) { log("点发送失败：" + ex.Message); return ""; }
  }

  bool PasteImage(Bitmap shot, out string reason) {
   reason = "";
   string b64 = "";
   try { using (var ms = new MemoryStream()) { shot.Save(ms, ImageFormat.Png); b64 = Convert.ToBase64String(ms.ToArray()); } }
   catch (Exception ex) { log("截图转 PNG base64 失败，直接走系统剪贴板：" + ex.Message); }
   if (b64.Length > 0) {
    try {
     string probeBefore = "";
     try { probeBefore = (host.Eval(PasteProbeScript()) ?? "").Trim(); } catch (Exception) { }
     string r = (host.Eval(SyntheticPasteScript(b64)) ?? "").Trim();
     if (r.StartsWith("PASTED", StringComparison.Ordinal)) {
      bool confirmed = false;
      if (probeBefore.Length > 0 && probeBefore != "NOINPUT") {
       for (int i = 0; i < 6 && !confirmed; i++) {
        Thread.Sleep(250);
        string probeNow = "";
        try { probeNow = (host.Eval(PasteProbeScript()) ?? "").Trim(); } catch (Exception) { }
        if (probeNow.Length > 0 && probeNow != "NOINPUT" && probeNow != probeBefore) confirmed = true;
       }
      }
      if (confirmed) { log("贴图走「同步合成粘贴」（ClipboardEvent）：输入区 DOM 已出现图片/预览"); return true; }
      log("合成粘贴已派发，但输入区 DOM 没看到图片/预览（指纹未变）→ 退回系统剪贴板 + Ctrl+V");
     } else {
      log("合成粘贴没成功（" + r + "）→ 退回系统剪贴板 + Ctrl+V");
     }
    } catch (Exception ex) {
     log("合成粘贴异常（" + ex.Message + "）→ 退回系统剪贴板 + Ctrl+V");
    }
   }
   // 兜底：系统剪贴板 + CDP 真 Ctrl+V（6.4.1 老路）。
   try {
    Exception clipErr = null;
    var ct = new Thread(delegate() { try { Clipboard.SetImage(shot); } catch (Exception ex) { clipErr = ex; } });
    ct.SetApartmentState(ApartmentState.STA); ct.Start(); ct.Join(3000);
    if (clipErr != null) { reason = "系统剪贴板贴图失败：" + clipErr.Message; log(reason); return false; }
    host.KeyChord("CTRL+V"); Thread.Sleep(800);
    log("贴图走「系统剪贴板 + Ctrl+V」兜底（6.4.1 老路）");
    return true;
   } catch (Exception ex) { reason = "系统剪贴板贴图失败：" + ex.Message; log(reason); return false; }
  }

  // 6.6.0：同步合成粘贴脚本（Eval 不等 Promise，整段必须同步，不能有 async/await/fetch）。
  // atob → Uint8Array → File → DataTransfer → ClipboardEvent(paste, {clipboardData:dt, bubbles:true, cancelable:true}) 派给输入框。
  // 返回 PASTED（已派发）/ NOINPUT / ERR:原因；页面是否吃下图片另由 PasteProbeScript 的 DOM 指纹确认。
  internal static string SyntheticPasteScript(string base64) {
   return @"(function(b64){
    function inputEl(){
     var sels=['textarea','[contenteditable=true]','input[type=text]'];
     for(var i=0;i<sels.length;i++){var es=document.querySelectorAll(sels[i]);for(var j=es.length-1;j>=0;j--){var e=es[j],r=e.getBoundingClientRect();if(r.width>0&&r.height>0)return e;}}
     return document.querySelector('textarea,[contenteditable=true],input[type=text]');
    }
    try{
     var el=inputEl(); if(!el)return 'NOINPUT';
     var bin=atob(b64), n=bin.length, u8=new Uint8Array(n);
     for(var i=0;i<n;i++)u8[i]=bin.charCodeAt(i);
     var file=new File([u8],'question.png',{type:'image/png'});
     var dt=new DataTransfer(); dt.items.add(file);
     var ev=null;
     try{ev=new ClipboardEvent('paste',{clipboardData:dt,bubbles:true,cancelable:true});}catch(e0){ev=null;}
     if(!ev){try{ev=document.createEvent('ClipboardEvent');ev.initEvent('paste',true,true);}catch(e1){return 'ERR:'+String(e1&&e1.message||e1);}}
     try{if(!ev.clipboardData||!ev.clipboardData.files||ev.clipboardData.files.length===0)Object.defineProperty(ev,'clipboardData',{value:dt});}catch(e2){}
     try{el.focus();}catch(e3){}
     el.dispatchEvent(ev);
     return 'PASTED';
    }catch(e){return 'ERR:'+String(e&&e.message||e);}
   })(" + JsString(base64) + ")";
  }

  // 6.6.0：输入区「图片/预览」DOM 指纹（合成粘贴后轮询比对；变了 = 输入区出现了图片/预览）。
  // 只看输入框所在容器里可见的 blob:/data:image 图片和附件/预览类节点，不读会话消息文本。
  internal static string PasteProbeScript() {
   return @"(function(){
    function vis(e){if(!e)return false;try{var r=e.getBoundingClientRect();if(r.width<=0||r.height<=0)return false;var cs=getComputedStyle(e);return cs.visibility!=='hidden'&&cs.display!=='none';}catch(x){return false;}}
    var sels=['textarea','[contenteditable=true]','input[type=text]'];
    var ta=null;
    for(var i=0;i<sels.length&&!ta;i++){var es=document.querySelectorAll(sels[i]);for(var j=es.length-1;j>=0;j--){if(vis(es[j])){ta=es[j];break;}}}
    if(!ta)return 'NOINPUT';
    var root=ta;
    for(var d=0;d<7&&root.parentElement&&root.parentElement!==document.body&&root.parentElement!==document.documentElement;d++){root=root.parentElement;}
    var imgs=0,chips=0;
    var all=root.querySelectorAll('img');
    for(var i=0;i<all.length;i++){if(!vis(all[i]))continue;var s=String(all[i].getAttribute('src')||'');if(s.indexOf('blob:')===0||s.indexOf('data:image')===0)imgs++;}
    var cs=root.querySelectorAll('[class*=attach],[class*=upload],[class*=preview],[class*=thumb],[class*=file]');
    for(var i=0;i<cs.length;i++){if(vis(cs[i]))chips++;}
    return imgs+':'+chips;
   })()";
  }

  // 6.6.0：清空网页输入框（文字 + 已贴的图），不清会话历史。
  // 文字：textarea/input 走原生 value setter 置空，contenteditable 清 innerHTML/文本，再派发 input + change（React 受控输入）。
  // 图片：只找输入框附近（输入区容器内、输入框上方 420px 内）的 blob:/data:image 预览，优先点它附近的「删除/移除/×」按钮，
  //       找不到按钮就把预览节点摘掉（尽力而为）；不扫侧栏、历史、正文消息。
  internal static string ClearInputScript() {
   return @"(function(){
    function vis(e){if(!e)return false;try{var r=e.getBoundingClientRect();if(r.width<=0||r.height<=0)return false;var cs=getComputedStyle(e);return cs.visibility!=='hidden'&&cs.display!=='none';}catch(x){return false;}}
    var els=document.querySelectorAll('textarea,[contenteditable=true],input[type=text]');
    var n=0;
    for(var i=0;i<els.length;i++){
     var el=els[i]; if(!vis(el))continue;
     if(el.tagName==='TEXTAREA'||el.tagName==='INPUT'){
      try{var proto=el.tagName==='TEXTAREA'?window.HTMLTextAreaElement.prototype:window.HTMLInputElement.prototype;var setter=Object.getOwnPropertyDescriptor(proto,'value').set;setter.call(el,'');}catch(e){try{el.value='';}catch(e2){}}
     }else{
      try{el.innerHTML='';el.textContent='';}catch(e){}
     }
     try{el.dispatchEvent(new Event('input',{bubbles:true}));}catch(e){}
     try{el.dispatchEvent(new Event('change',{bubbles:true}));}catch(e){}
     n++;
    }
    function compRoot(ta){
     var p=ta.parentElement;
     for(var d=0;d<7&&p&&p!==document.body&&p!==document.documentElement;d++){
      var bs=p.querySelectorAll('button,[role=button]');
      for(var i=0;i<bs.length;i++){
       var b=bs[i];
       var t=((b.innerText||'')+' '+(b.getAttribute('aria-label')||'')+' '+(b.title||'')+' '+String(b.className||'')).toLowerCase();
       if(t.indexOf('发送')>=0||t.indexOf('send')>=0)return p;
      }
      p=p.parentElement;
     }
     return ta.parentElement||ta;
    }
    var removed=0;
    for(var i=0;i<els.length;i++){
     var ta=els[i]; if(!vis(ta))continue;
     var root=compRoot(ta);
     var tr=ta.getBoundingClientRect();
     var imgs=root.querySelectorAll('img');
     for(var k=imgs.length-1;k>=0;k--){
      var im=imgs[k]; if(!vis(im))continue;
      var s=String(im.getAttribute('src')||'');
      if(s.indexOf('blob:')!==0&&s.indexOf('data:image')!==0)continue;
      var ir=im.getBoundingClientRect();
      if(ir.bottom<tr.top-420||ir.top>tr.bottom+20)continue;
      var btn=null, p=im;
      for(var dd=0;dd<4&&p&&p!==root;dd++){
       var cand=p.querySelectorAll('button,[role=button]');
       for(var c=0;c<cand.length;c++){
        var e=cand[c]; if(!vis(e))continue;
        var t=((e.innerText||'')+' '+(e.getAttribute('aria-label')||'')+' '+(e.title||'')).replace(/\s+/g,'');
        if(t.length>12)continue;
        if(t.indexOf('删除')>=0||t.indexOf('移除')>=0||/^[×xX✕✖]$/.test(t)||/^(remove|delete|close)$/i.test(t)){btn=e;break;}
       }
       if(btn)break;
       p=p.parentElement;
      }
      if(btn){try{btn.click();removed++;continue;}catch(e){}}
      try{var g=im;for(var kk=0;kk<2&&g.parentElement&&g.parentElement!==root;kk++)g=g.parentElement;if(g&&g.parentNode&&g!==root)g.parentNode.removeChild(g);removed++;}catch(e){}
     }
    }
    return 'CLEARED text='+n+' img='+removed;
   })()";
  }

  // 6.6.0：清空输入框（文字 + 已贴的图）；只动输入区，不清会话历史。
  void ClearInput() {
   try {
    string r = (host.Eval(ClearInputScript()) ?? "").Trim();
    log("已清空输入框（文字 + 已贴的图，不动会话历史）：" + r);
   } catch (Exception ex) { log("清空输入框失败（继续重发）：" + ex.Message); }
  }

  // 6.5.2：读回复文本 + 当前「回复节点数」（用于判断是不是新的一轮，不再只靠文本全等）。
  ReplySnap ReadReplySnap(out string error) {
   ReplySnap s = new ReplySnap();
   error = "";
   try {
    string js = @"(function(){var ns=document.querySelectorAll('[class*=markdown]');var c=0;var txt='';for(var i=0;i<ns.length;i++){var t=(ns[i].innerText||'').trim();if(t.length>=4&&t.length<=8000)c++;}for(var i=ns.length-1;i>=0;i--){var t=(ns[i].innerText||'').trim();if(t.length>=4&&t.length<=8000){txt=t;break;}}if(!txt){var nodes=document.querySelectorAll('article,p,li,[class*=message],[class*=answer],[class*=content]');for(var i=nodes.length-1;i>=0;i--){var e=nodes[i];if(e.children&&e.children.length>8)continue;var t=(e.innerText||'').trim();if(t.length>=4&&t.length<=8000){txt=t;break;}}}return c+'\t'+txt;})()";
    string r = host.Eval(js);
    if (r == null) return s;
    int tab = r.IndexOf('\t');
    if (tab >= 0) { int c; if (int.TryParse(r.Substring(0, tab).Trim(), out c)) s.Count = c; s.Text = r.Substring(tab + 1).Trim(); }
    else s.Text = r.Trim();
   } catch (Exception ex) { error = ex.Message; }
   return s;
  }

  // 6.5.2：网页 AI 是否还在「思考中/生成中」——「新旧回复文本完全相同」的稳定兜底用，别把还在思考的旧回复当新回复。
  bool PageBusy() {
   try {
    string js = @"(function(){var b=(document.body&&document.body.innerText)||'';if(b.indexOf('正在思考')>=0||b.indexOf('思考中')>=0||b.indexOf('生成中')>=0)return '1';var es=document.querySelectorAll('button,[role=button]');for(var i=0;i<es.length;i++){var t=((es[i].innerText||'')+' '+(es[i].getAttribute('aria-label')||'')+' '+(es[i].title||'')).toLowerCase();if(t.indexOf('停止')>=0||t.indexOf('stop')>=0)return '1';}return '0';})()";
    return (host.Eval(js) ?? "").Trim() == "1";
   } catch (Exception) { return false; }
  }

  static string JsString(string s) {
   if (s == null) return "\"\"";
   return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n") + "\"";
  }
 }
}
