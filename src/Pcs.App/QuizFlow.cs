using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using CoursePilot;

namespace Pcs {
 // 5.36.0：**做章节测验** 专属流程 —— 和「播放视频」完全分开（各是一个类，互不引用）。
 // 循环：点「章节测验」标签 → 测验页 → 整块截图 → AI → 自动勾选（不提交）→ 你点「答完了 → 找下一节」
 //       → 往下滚找「下一节」→ 点 → 确认框 → 下一节 → 再找章节测验。
 public sealed class QuizFlow {
  public IHost Host;
  public string CaptureMode = "";
  public string InputMode = "";
  public Action<string> Log = delegate { };
  public Func<Bitmap, string> AskAi;        // 截到题目图 → 返回 AI 答案文本（null = 还没配）
 public Func<Bitmap, string, string> AskVision; // 6.5.0：视觉复核 / 图像识别填写（截图 + 提示词 → AI 回复文本；null = 没有视觉通道）
  public QuizPhase Phase = QuizPhase.FindingQuiz;
  public string AnswerText = "";
  public string QuizShotPath = "";

  DateTime lastNextClick = DateTime.MinValue;
  DateTime lastQuizClick = DateTime.MinValue;
  DateTime quizPageAt = DateTime.MinValue;
  bool quizTabWaited;
  int quizAskedCount;
  int quizReadyTicks;
  bool ignoreQuizEvidence;
  int nextSearchTicks;
  Thread askThread;
  volatile bool askDone;
  volatile string askResult;
  volatile string askError;
  volatile bool askFatal;   // 6.6.0-r：askError 是 WebQuizStoppedException（网页 AI 已达上限）→ 直接 Stop，不再走 askRetries 重试
  bool startDescribed;
  DateTime lastCalShot = DateTime.MinValue;
  int nextRetry;
  bool asking;   // 6.1.3：AI 后台线程在跑时，Tick 不许碰页面（它会切到网页 AI 标签）
  bool domDumped;   // 6.3.0：这轮是否已经存过测验页 DOM
  int askRetries;   // 6.1.8：AI 答题失败后重试次数
  bool submitPending;   // 6.2.0：已点提交，等确认弹窗
  int submitTicks;
  bool submitConfirmSeen;   // 6.3.2：提交后有没有真的看到并点到确认弹窗
  int submitRetry;   // 6.2.1：没找到提交按钮时重试的次数
  int qeLowTicks;   // 6.2.1：连续看不到测验证据的次数（防抖）   // 6.0.0：点了下一节页面没变化时的重试次数
 int askKind;          // 6.5.0：0=答题，1=视觉复核，2=图像识别填写
 int visualRetries;    // 6.5.0：代码+图像双校验不一致后的重来次数
 bool visualFillTried; // 6.5.0：这一轮答题是否已经试过图像识别填写
 int visualShotW, visualShotH;   // 6.5.0：视觉填写的截图尺寸（百分比坐标换算像素用）
  string visualShotPath = "";     // 6.5.0：视觉复核 / 图像识别填写的截图
  QuizParseResult lastParse;      // 6.5.0：最近一次答题解析（双校验对期望答案用）
  QuizFillResult lastFill;        // 6.5.0：最近一次填写结果（含回读快照）

  // 6.5.2：图像识别填写按视口逐屏循环（每屏只问当前可见的 missing 题，滚到下一屏再截图/填写/回读）。
  List<int> fillTargets = new List<int>();
  List<int> fillScreenTargets = new List<int>();
  Dictionary<int, string> fillAnswers = new Dictionary<int, string>();
  QuizFillResult fillReadback;   // 6.5.2：逐屏最新的 input:checked 回读（不覆盖原始 lastFill）
  int fillScreens;
  int fillScrolls;
  const int MaxVisualFillScreens = 8;
  const int MaxVisualFillScrolls = 16;

  // 6.5.2：提交 / 下一节确认弹窗的重试上限（不让「确认弹窗点不到」无限重提 / 无限重点）。
  int submitTries;
  const int MaxSubmitTries = 3;
  int nextConfirmClicks;
  DateTime lastNextConfirmAt = DateTime.MinValue;
  const int MaxNextConfirmClicks = 3;
  const int NextConfirmCooldownSeconds = 2;
  int nextFindClicks;
  const int MaxNextFindClicks = 5;
  bool noSubmitLogged;   // 6.5.3：QuizEvidence≥2 但没有可见「提交」按钮（查看答案/成绩页）只记一次日志
  // 6.6.0：右下角托盘气泡通知（自测可注入捕获委托）；「重试到上限」的停点统一走 StopLimit。
  public Action<string, string> Notify = TrayNotify.Show;
  bool viaEntryFallbackTried;   // 6.6.0：借道次数用尽后的「章节测验」入口兜底只试一次（防重入）

  public string PhaseLabel {
   get {
    if (Phase == QuizPhase.FindingQuiz) return "找章节测验";
    if (Phase == QuizPhase.QuizPage) return "章节测验答题";
    if (Phase == QuizPhase.WaitingNext) return "找下一节";
    if (Phase == QuizPhase.ViaVideo) return "借道视频页";
    return "结束";
   }
  }

  public void Reset() {
   Phase = QuizPhase.FindingQuiz;
   lastQuizClick = DateTime.MinValue; lastNextClick = DateTime.MinValue; quizPageAt = DateTime.MinValue; quizTabWaited = false;
   quizAskedCount = 0; quizReadyTicks = 0; ignoreQuizEvidence = false; nextSearchTicks = 0; startDescribed = false;
   AnswerText = ""; QuizShotPath = ""; askDone = false; askFatal = false; lastCalShot = DateTime.MinValue; nextRetry = 0; askRetries = 0; asking = false; submitRetry = 0; qeLowTicks = 0; domDumped = false;
    submitPending = false; submitTicks = 0; submitConfirmSeen = false;
    askKind = 0; visualRetries = 0; visualFillTried = false; visualShotW = 0; visualShotH = 0; visualShotPath = ""; lastParse = null; lastFill = null;
    fillTargets.Clear(); fillScreenTargets.Clear(); fillAnswers.Clear(); fillReadback = null; fillScreens = 0; fillScrolls = 0;
    submitTries = 0; nextConfirmClicks = 0; lastNextConfirmAt = DateTime.MinValue; nextFindClicks = 0; noSubmitLogged = false;
    viaEntryFallbackTried = false;
  }

  public StudyTick Tick(DateTime now) {
   var r = new StudyTick();
   try {
    if (asking && !askDone) {
     r.State = "章节测验";
     r.Step = askKind == 1 ? "已填写，等图像识别复核结果…（会写进 quizcalib 标定记录）"
       : (askKind == 2 ? "等图像识别给出要点击的选项坐标…" : "等 AI 答案…（答案会写进运行记录）");
     return r;
    }
    if (lastNextClick != DateTime.MinValue && TryNextConfirm(now, r)) return r;
    if (Phase == QuizPhase.FindingQuiz) FindQuiz(now, r);
    else if (Phase == QuizPhase.QuizPage) HandleQuizPage(now, r);
    else if (Phase == QuizPhase.WaitingNext) FindNext(now, r);
    else if (Phase == QuizPhase.ViaVideo) ViaVideo(now, r);
    else { r.State = "章节测验"; r.Step = "流程已结束"; }
   } catch (Exception ex) {
    r.Step = "读取页面失败：" + ex.Message;
    Log("读取页面失败：" + ex.Message);
   }
   return r;
  }

  bool CalShotAllowed() {
   if ((DateTime.Now - lastCalShot).TotalSeconds < 10) return false;
   lastCalShot = DateTime.Now;
   return true;
  }

  // 6.6.0：重试到上限的统一出口 —— 写日志 + 设 StopReason + 右下角托盘气泡（纯提示，不抢焦点）。
  void StopLimit(StudyTick r, string where, string reason) {
   r.Stop = true; r.StopReason = reason; r.Step = reason;
   Log(reason);
   NotifyLimit(where, reason);
  }

  void NotifyLimit(string where, string reason) {
   try { var n = Notify; if (n != null) n("重试超限：" + where, reason); } catch (Exception) { }
  }

  // 6.6.0-r：网页 AI 抛回「已到上限，必须停」的异常 → 直接 Stop 等用户；不再当普通失败走 askRetries / visualRetries 重试。
  // （气泡已由 WebQuizSession 发过，这里不再重复通知。）
  void StopOnWebQuizLimit(StudyTick r) {
   string why = string.IsNullOrEmpty(askError) ? "网页 AI 已达上限，先停下等用户处理" : askError;
   askFatal = false; askDone = false; asking = false; askKind = 0;
   r.Stop = true; r.StopReason = why; r.Step = why;
   Log("网页 AI 已到上限 → 直接停下等用户（不再重试）：" + why);
  }

  // 6.6.0：章节测验已经做过 —— 完成提示与视频完成提示同位置（6.6.1 起限定为与 .TiMu 同一文档的 ChaoXingPage.QuizCompleted）；
  //         直接走「答完了 → 找下一节」那一套（QuizFinished → WaitingNext → FindNext）。
  void QuizDoneToNext(StudyTick r, string saw) {
   Log("发现章节测验已完成（" + saw + "）→ 直接找下一节（走「答完了 → 找下一节」那套）");
   QuizFinished();
   nextRetry = 0;
   r.State = "学习页 · 找下一节（测验）";
   r.Step = "章节测验已完成 → 直接找下一节";
  }

  // 6.5.2：下一节确认弹窗守卫 —— 旧版每 Tick 都点、命中就把 lastNextClick 刷新成 now，
  //         弹窗点不掉时会每 tick 重点并永远等不到超时。现在：首次才重置等待计时，之后冷却 2 秒；
  //         同一轮最多点 3 次，3 次后仍存在（先用只读探测确认）→ 停下报错。
 bool TryNextConfirm(DateTime now, StudyTick r) {
   if (nextConfirmClicks > 0 && (now - lastNextConfirmAt).TotalSeconds < NextConfirmCooldownSeconds) {
    r.State = "学习页 · 下一节确认弹窗";
    r.Step = "「下一节」确认弹窗刚点过，等它消失…";
    return true;
   }
   if (nextConfirmClicks >= MaxNextConfirmClicks) {
    bool still = false;
    try { still = ChaoXingPage.NextConfirmVisible(Host); } catch (Exception) { }
    if (!still) return false;
    StopLimit(r, "「下一节」确认弹窗", "「下一节」确认弹窗连续点了 " + nextConfirmClicks + " 次还没消失，已停下（请核对页面后点「开始」重新运行）");
    return true;
   }
   string cf = "";
   try { cf = ChaoXingPage.ClickNextConfirm(Host); } catch (Exception) { cf = ""; }
   if (cf.Length == 0) return false;
   if (nextConfirmClicks == 0) { lastNextClick = now; nextSearchTicks = 0; }   // 只有本轮第一次点弹窗才重置页面等待计时
   nextConfirmClicks++;
   lastNextConfirmAt = now;
   r.State = "学习页 · 下一节确认弹窗";
   r.Step = "屏幕中央又弹出一个「下一节」→ 已点它（第 " + nextConfirmClicks + "/" + MaxNextConfirmClicks + " 次），等新页面加载…";
   Log("屏幕中央又弹出一个「下一节」→ 点了它（" + cf + "，第 " + nextConfirmClicks + "/" + MaxNextConfirmClicks + " 次）→ 等新页面加载…");
   return true;
  }

  void MarkNextClicked(DateTime now) {
   lastNextClick = now;
   nextConfirmClicks = 0;
   lastNextConfirmAt = DateTime.MinValue;
  }

  // 6.5.3：这是不是「可作答的新测验页」？
  // 只看 QuizEvidence≥2 会把「成绩 / 查看答案」页也当成测验（它也有 .TiMu、证据≥2）→ 去重答重交。
  // 返回 1 = 可作答的测验页（有可见的「提交」按钮）；2 = 有题目证据但没有可见「提交」按钮（大概率查看答案/成绩页，记一次日志）；0 = 不是。
  int QuizPageSignal() {
   int ev = 0;
   try { ev = ChaoXingPage.QuizEvidence(Host); } catch (Exception) { ev = 0; }
   if (ev < 2) { noSubmitLogged = false; return 0; }
   bool sub = false;
   try { sub = ChaoXingPage.SubmitButtonVisible(Host); } catch (Exception) { sub = false; }
   if (sub) { noSubmitLogged = false; return 1; }
   if (!noSubmitLogged) {
    noSubmitLogged = true;
    Log("页面有题目证据（QuizEvidence=" + ev + "）但没有可见的「提交」按钮——可能是成绩/查看答案页，不当成新测验；继续按原流程找下一节");
   }
   return 2;
  }

  // 6.6.0-r：「任务点已完成」只有在确认是章节测验页（有测验证据 qsig>0 + 题目已渲染 QuizReady）时才算。
  //          旧视频页残留的 .ans-job-finished 或只凭「章节测验」标签被选中（QuizEvidence 会给选中标签 +2）都不算。
  // 6.6.1：完成标记还必须与 .TiMu 在同一个文档（ChaoXingPage.QuizCompleted）—— 切到测验 tab 后隐藏的视频 iframe
  //          还在 DOM 里、TaskDone 仍真（docs/37），不能拿它当「测验已完成」。
  bool QuizDoneOnPage(int qsig) {
   if (qsig <= 0) return false;
   bool ready = false;
   try { ready = ChaoXingPage.QuizReady(Host); } catch (Exception) { ready = false; }
   if (!ready) return false;
   return ChaoXingPage.QuizCompleted(Host);
  }

  // 找「章节测验」：点「章节测验」标签；这一页真没有 → 往下滚着找「下一节」去下一页
  void FindQuiz(DateTime now, StudyTick r) {
   r.State = "学习页 · 找章节测验";
   if (!startDescribed) { startDescribed = true; try { Log("页面现状：" + ChaoXingPage.Describe(Host) + "　测验可见=" + (ChaoXingPage.QuizVisible(Host) ? "是" : "否")); } catch (Exception) { } }

   int qsig = QuizPageSignal();

   if (lastNextClick != DateTime.MinValue) {
    int st = FlowWait.Stage(lastNextClick, now);
    if (qsig == 1) {
     // 6.2.0：这是借道视频页点完「下一节」后到了下一节测验页 —— 是「到了」，不是「没变化」，直接进答题
     lastNextClick = DateTime.MinValue; nextSearchTicks = 0; nextFindClicks = 0; nextConfirmClicks = 0;
    } else if (st <= FlowWait.Seconds.Length) {
     // 6.5.3 终审：qsig==0（还在加载）/ qsig==2（旧页还是查看答案页，或新页也是查看答案页）都先等满 FlowWait；
     //          不能一看 qsig==2 就清 lastNextClick + 归零 nextSearchTicks 再立刻点一次（会绕过 60tick/5 次上限）。
     r.Step = "刚点了「下一节」，等新页面加载…（" + FlowWait.Text(lastNextClick, now) + "）";
     return;
    } else {
     lastNextClick = DateTime.MinValue;
     // 6.6.0-r：等加载结束（FlowWait 用完）后，只有确实是已渲染的测验页才认已完成 —— 旧视频完成标记不算。
     if (QuizDoneOnPage(qsig)) { QuizDoneToNext(r, "测验页出现「任务点已完成」"); return; }
     if (nextRetry < 5) { nextRetry++; nextSearchTicks = 0; Phase = QuizPhase.ViaVideo; Log("等不到下一节测验页，回借道页再点一次「下一节」"); r.Step = "没等到测验页，回借道页重试"; return; }
     // 6.6.0：借道 5 次仍未到达 → 改识别并点击「章节测验」入口；找不到 → 托盘气泡 + 停下。
     TryQuizEntryFallback(now, r, "连续 5 次点「下一节」都没等到新的测验页");
     return;
    }
   }

   // 6.6.0-r：不再在加载等待前判已完成（旧视频的 .ans-job-finished 会把还没加载出来的测验跳过去）。
   //          刚点「章节测验」标签还在等加载（waitingQuizLoad）时也不判；只认已渲染的测验页。
   bool waitingQuizLoad = lastQuizClick != DateTime.MinValue && FlowWait.Stage(lastQuizClick, now) <= FlowWait.Seconds.Length;
   if (!waitingQuizLoad && qsig > 0 && QuizDoneOnPage(qsig)) { QuizDoneToNext(r, "测验页出现「任务点已完成」"); return; }

   if (qsig == 1) { Phase = QuizPhase.QuizPage; quizReadyTicks = 0; quizPageAt = now; quizTabWaited = false; nextRetry = 0; quizAskedCount = 0; askDone = false; askFatal = false; askRetries = 0; asking = false; submitPending = false; submitTicks = 0; submitRetry = 0; submitConfirmSeen = false; submitTries = 0; qeLowTicks = 0; askKind = 0; visualRetries = 0; visualFillTried = false; visualShotW = 0; visualShotH = 0; visualShotPath = ""; lastParse = null; lastFill = null; nextSearchTicks = 0; nextFindClicks = 0; nextConfirmClicks = 0; noSubmitLogged = false; viaEntryFallbackTried = false; r.Step = "进入章节测验页面"; Log("进入测验页：" + ChaoXingPage.Describe(Host)); return; }   // 6.2.2：新测验页要重新答题，quizAskedCount 必须归零；6.5.1：submitConfirmSeen 也不能带进新题；6.5.3：qsig==2 的查看答案页不会走到这里

   if (lastQuizClick != DateTime.MinValue && FlowWait.Stage(lastQuizClick, now) <= FlowWait.Seconds.Length) {
    r.Step = "已点「章节测验」，等页面加载…（" + FlowWait.Text(lastQuizClick, now) + "）";
    return;
   }
   if (lastQuizClick != DateTime.MinValue) lastQuizClick = DateTime.MinValue;

   // 等「章节测验」标签加载的 FlowWait 用完后再判一次（这时页面已稳定）：仍是已渲染的测验页 + 任务点已完成才走下一节。
   if (qsig > 0 && QuizDoneOnPage(qsig)) { QuizDoneToNext(r, "测验页出现「任务点已完成」"); return; }

   string qtab = ChaoXingPage.ClickTab(Host, true);
   if (qtab == "clicked") {
    lastQuizClick = now; quizTabWaited = true;
    Log("点「章节测验」标签 → 等页面加载…");
    r.Step = "已点「章节测验」，等页面加载…（第 1/" + FlowWait.Seconds.Length + " 级）";
    return;
   }
   if (qtab == "active" && !quizTabWaited) {
    quizTabWaited = true; lastQuizClick = now;
    r.Step = "「章节测验」标签已选中，等题目加载…（第 1/" + FlowWait.Seconds.Length + " 级）";
    return;
   }
   if (qtab.Length == 0) {
    if (ChaoXingPage.ClickText(Host, "章节测验")) {
     lastQuizClick = now;
     Log("点「章节测验」→ 等测验页打开");
     r.Step = "已点「章节测验」，等页面打开…";
     return;
    }
    if (CalShotAllowed()) {
     string calHow;
     if (CalibrationUse.Click(Host, ChaoXingPage.BgCaptureMode(Host, CaptureMode), InputMode, Calibration.RoleQuiz, out calHow)) {
      lastQuizClick = now;
      Log("点「章节测验」（" + calHow + "）→ 等测验页打开");
      r.Step = "已点「章节测验」，等页面打开…";
      return;
     }
    }
   }
   if (nextFindClicks >= MaxNextFindClicks) {
    StopLimit(r, "找章节测验时点「下一节」", "「下一节」累计点了 " + nextFindClicks + " 次页面都没变化，已停下（请核对页面后点「开始」重新运行）");
    return;
   }
   if (lastNextClick == DateTime.MinValue || FlowWait.Stage(lastNextClick, now) > FlowWait.Seconds.Length) {
    try { ChaoXingPage.ScrollNextIntoView(Host); } catch (Exception) { }
    for (int i = 0; i < 8; i++) {
     string hit = ChaoXingPage.ClickNext(Host);
     if (hit.Length == 0 && CalShotAllowed()) { string nh; if (CalibrationUse.Click(Host, ChaoXingPage.BgCaptureMode(Host, CaptureMode), InputMode, Calibration.RoleNext, out nh)) hit = nh; }
     if (hit.Length > 0) {
      nextFindClicks++;
      MarkNextClicked(now);
      Log("这一页没有章节测验，点「下一节」→ " + hit);
      r.Step = "没有章节测验，已点「下一节」继续找…";
      return;
     }
     if (ChaoXingPage.ScrollBy(Host, 500) <= 0) break;
    }
   }
   nextSearchTicks++;
   if (nextSearchTicks > 60) {
    StopLimit(r, "找章节测验", "找了两分钟也没有「章节测验」，也没有「下一节」——可能学完了");
    return;
   }
   r.Step = "在页面上找「章节测验」…（会往下滚着找）";
  }

  // 测验页 → 截图 → AI → 自动勾选
  void HandleQuizPage(DateTime now, StudyTick r) {
   r.State = "章节测验";
   // 6.6.0：进了测验页、还没开始答题就看见「任务点已完成」→ 这一节已经做过，直接走「答完了 → 找下一节」。
   if (quizAskedCount == 0 && !submitPending && QuizDoneOnPage(QuizPageSignal())) { QuizDoneToNext(r, "测验页出现「任务点已完成」"); return; }
   if (ChaoXingPage.QuizEvidence(Host) < 2) {
    qeLowTicks++;
    if (qeLowTicks < 2) { r.Step = "页面好像离开了测验，再看一眼确认…（" + qeLowTicks + "/2）"; return; }   // 6.2.1：连续 2 次才离开
    qeLowTicks = 0; submitPending = false; submitTicks = 0; submitRetry = 0; submitConfirmSeen = false; submitTries = 0; asking = false; askDone = false; askFatal = false; askKind = 0; Phase = QuizPhase.WaitingNext; r.Step = "已离开测验页 → 找下一节"; return;
   }
   qeLowTicks = 0;
   if (submitRetry > 0) {
    // 6.5.1：初始那次 + 这里最多再点 2 次 = 三次都没找到提交按钮 → 停下（以前清零计数器后不停，会每 tick 空转「等答案…」）。
    // 6.5.2：三次上限跨「确认弹窗没出现 → 重提」累计（submitTries），重提成功后也不再清零 → 不再无限重提。
    if (submitRetry >= 3 || submitTries >= MaxSubmitTries) {
     submitRetry = 0; submitPending = false; submitConfirmSeen = false; submitTries = 0;
     StopLimit(r, "找提交按钮", "三次都没找到提交按钮，未提交，已停下（请核对页面后点「开始」重新运行）");
     return;
    }
    submitRetry++;
    submitTries++;
    submitConfirmSeen = false;
    string again = "";
    try { again = ChaoXingPage.ClickSubmit(Host); } catch (Exception) { }
    if (again.Length > 0) { Log("重试找回提交按钮：" + again + "（第 " + submitTries + "/" + MaxSubmitTries + " 次提交）"); submitPending = true; submitTicks = 0; submitRetry = 0; submitConfirmSeen = false; r.Step = "已点提交，等确认弹窗…"; return; }
    r.Step = "没找到提交按钮，重试第 " + submitRetry + " 次…";
    return;
   }
   if (submitPending) {
    submitTicks++;
    bool verify = false;
    try { verify = ChaoXingPage.VerifyCodeVisible(Host); } catch (Exception) { }
    if (verify) {
     submitPending = false;
     Log("弹出验证码窗口，需要人工输入验证码");
     r.Stop = true; r.StopReason = "需要人工输入验证码"; r.Step = r.StopReason;
     return;
    }
    string cf = "";
    try { cf = ChaoXingPage.ClickSubmitConfirm(Host); } catch (Exception) { }
    if (cf.Length > 0) { submitConfirmSeen = true; Log("点了提交确认：" + cf); }
    if (submitTicks >= 3) {
     submitPending = false;
     if (submitConfirmSeen || ChaoXingPage.QuizEvidence(Host) < 2) { Log("提交确认完成 → 找下一节"); QuizFinished(); r.Step = "已提交，继续找下一节"; return; }
      if (submitTries >= MaxSubmitTries) {
       submitRetry = 0; submitTries = 0; submitConfirmSeen = false;
       StopLimit(r, "提交确认弹窗", "提交后三次都没等到确认弹窗，未确认提交，已停下（请核对页面后点「开始」重新运行）");
       return;
      }
     Log("没看到提交确认，可能没交上，再点一次提交（第 " + (submitTries + 1) + "/" + MaxSubmitTries + " 次）");
     submitRetry = submitTries; submitConfirmSeen = false; r.Step = "没看到提交确认，再试一次提交";
     return;
    }
    r.Step = "已点提交，等确认弹窗…";
    return;
   }
   if (askDone && askKind != 0) {
    askDone = false;
    asking = false;
    int k = askKind;
    askKind = 0;
    if (askFatal) { StopOnWebQuizLimit(r); return; }   // 6.6.0-r：网页 AI 已达上限 → 直接停，不再走视觉复核/图像识别重试
    if (k == 1) { FinishVisualReview(r); return; }
    if (k == 2) { FinishVisualFill(r); return; }
   }
   if (quizAskedCount == 0) {
    if (!ChaoXingPage.QuizReady(Host)) { r.Step = "测验页加载中，等题目出来…（" + FlowWait.Text(quizPageAt, now) + "）"; return; }
    if (quizReadyTicks < 2) { quizReadyTicks++; r.Step = "测验页加载好了，等页面稳定（" + quizReadyTicks + "/2）…"; return; }
    // 6.5.3：填空/简答等不支持的题型 → 明说并停下（不再「勾不上 → 重试 3 次 → 停」白费力气）。
    string typeIssue = "";
    try { typeIssue = ChaoXingPage.UnsupportedQuestionType(Host); } catch (Exception) { }
    if (!string.IsNullOrEmpty(typeIssue)) {
     r.Stop = true;
     r.StopReason = "测验里有不支持的题型：" + typeIssue + "。只支持单选/多选/判断题，已停下（没有作答、没有提交）";
     r.Step = r.StopReason; Log(r.StopReason);
     return;
    }
    if (!domDumped) {
     domDumped = true;
     try {
      string html = ChaoXingPage.DumpQuizDom(Host);
      if (html.Length > 0) {
       string ddir = Path.Combine(Store.Data, "quizdom"); Directory.CreateDirectory(ddir);
       string dp = Path.Combine(ddir, "quizdom-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".html");
       File.WriteAllText(dp, html, new UTF8Encoding(false));
       Log("测验页 DOM 已存：" + dp + "（" + html.Length + " 字）");
      }
     } catch (Exception exDom) { Log("存 DOM 失败：" + exDom.Message); }
    }
    quizAskedCount++;
    r.Step = "正在截图并把题目发给 AI…";
    try {
     Bitmap shot = null;
     try {
      Rectangle qr = ChaoXingPage.QuizRect(Host);
      if (qr.Width >= 100 && qr.Height >= 100) {
       shot = Host.CaptureRegion(qr.X, qr.Y, qr.Width, qr.Height, 1.5);
       Log("测验整块截图：" + shot.Width + "×" + shot.Height + "（区域 " + qr.X + "," + qr.Y + " " + qr.Width + "×" + qr.Height + "，超出可视区的题也截进来）");
      }
     } catch (Exception exShot) { Log("整块截图失败，退回普通截图：" + exShot.Message); }
     if (shot == null) shot = Host.Capture(CaptureMode);
     using (shot) {
      string dir = Path.Combine(Store.Data, "quiz");
      Directory.CreateDirectory(dir);
      QuizShotPath = Path.Combine(dir, "quiz-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
      using (var copy = new Bitmap(shot)) copy.Save(QuizShotPath, System.Drawing.Imaging.ImageFormat.Png);
      if (AskAi == null) { Log("还没有配置 AI（去「答题设置」填 API 或网页通道）"); r.Step = "测验页：还没配置 AI"; }
      else {
       var shotCopy = new Bitmap(shot);
       askDone = false; askResult = null; askError = null; askFatal = false; askKind = 0;
       askThread = new Thread(delegate() {
        try { askResult = AskAi(shotCopy); }
        catch (Exception ex) { askError = ex.Message; askFatal = WebQuizSession.IsStopException(ex); }
        askDone = true;
       });
       askThread.IsBackground = true;
       askThread.Start();
       asking = true;
       r.Step = "已截图，AI 正在做题…（答案出来会写进运行记录）";
      }
     }
    } catch (Exception ex) { Log("测验页截图失败：" + ex.Message); r.Step = "测验页截图失败：" + ex.Message; }
    return;
   }
   if (askDone) {
    askDone = false;
    asking = false;
    if (askFatal) { StopOnWebQuizLimit(r); return; }   // 6.6.0-r：到上限的异常 → 直接 Stop，不再 askRetries 重试
    if (!string.IsNullOrEmpty(askError)) {
     Log("AI 答题失败：" + askError);
     if (askRetries < 3) { askRetries++; quizAskedCount = 0; quizReadyTicks = 0; submitConfirmSeen = false; Log("AI 答题失败，重试一次（第 " + askRetries + " 次）"); r.Step = "AI 答题失败，重试一次（第 " + askRetries + " 次）"; }
     else { StopLimit(r, "AI 答题失败", "AI 答题失败，重试 2 次也没成功，已停下：" + askError); }
    } else {
     // 6.5.0：askRetries 不再在每次答题成功时清零（否则「没勾满 / 视觉填写没填对」的重试预算永远用不完）；
     // 只有提交成功 / 进入新测验页 / Reset 才清零。
     AnswerText = askResult ?? "";
     r.Answer = AnswerText; r.AnswerReady = true;
     int qcount = ChaoXingPage.QuizQuestionCount(Host);
     QuizParseResult parse = QuizAnswerParser.Parse(AnswerText, qcount);
     Log(parse.Strict ? "答案格式严格校验通过：" + parse.Questions.Count + "/" + qcount + " 题" : "答案不是严格格式或没覆盖全部 " + qcount + " 题，走宽松兜底解析");
     Log("AI 答题结果：" + AnswerText);
     try { File.WriteAllText(QuizShotPath.Replace(".png", ".txt"), AnswerText, new UTF8Encoding(false)); } catch (Exception) { }
     lastParse = parse;
     string fillNote = "";
     int nf = 0, nt = 0;
     QuizFillResult fill = null;
     try {
      fill = QuizAutoFill.Fill(Host, parse);   // 6.4.2：用已经校验过的 parse 结果，不再重新解析
      nf = fill.Filled; nt = fill.Total;
      fillNote = fill.Message;
      Log("自动答题：" + fillNote);
     } catch (Exception ex) { fillNote = "自动填写出错：" + ex.Message; Log(fillNote); }
     lastFill = fill;
     bool aligned = fill != null && fill.Aligned;
     bool complete = aligned && nt > 0 && nf == nt && fill.Missing.Count == 0 && fill.Slots.Count == nt;
     if (!complete) {
      // 6.5.0：题号异常（AI 答案的题号没覆盖 1..nt）→ 对不齐一律不提交；只勾了一部分 → 先图像识别填写，再走原来的重试。
      // 6.2.3：没勾满也不提交（一题没勾上是 0 分，只勾一部分也丢分）
      if (!aligned) Log("答案题号对不上页面顺序（页面 " + nt + " 题，答案题号 " + AnswerNumbers(parse) + "）→ 不提交");
      Log("只勾上 " + nf + "/" + nt + " 题" + (aligned ? "" : "（题号没对齐）") + "，不提交" + (aligned ? "，先看图像识别能不能补上" : "，重新截图再问"));
      if (aligned && nt > 0 && !visualFillTried) {
       string fillWhy = "";
       if (TryBeginVisualFill(parse, nt, r, out fillWhy)) return;
       RetryQuiz(string.IsNullOrEmpty(fillWhy) ? "没勾上题" : fillWhy, r);
       return;
      }
      RetryQuiz("没勾上题", r);
      return;
    }
     BeginVisualReview(r);
     return;
    }
    return;
   }
   r.Step = "已把题目截图发给 AI，等答案…（答案会写进运行记录）";
  }

  // ================= 6.5.0：图像识别双校验 / 图像识别填写（接线都在 HandleQuizPage 里） =================
  static string Clip(string s, int max) {
   if (s == null) return "";
   s = s.Replace("\r", " ").Replace("\n", " / ");
   return s.Length <= max ? s : s.Substring(0, max) + "…";
  }

  static string AnswerNumbers(QuizParseResult parse) {
   if (parse == null || parse.Questions == null) return "[]";
   string s = "";
   for (int i = 0; i < parse.Questions.Count && i < 20; i++) s += (i > 0 ? "," : "") + parse.Questions[i].Number;
   if (parse.Questions.Count > 20) s += "…";
   return "[" + s + "]";
  }

  // 没勾满 / 双校验没过 / 视觉 AI 出错时共用：不提交，重新截图再问；重试 3 次仍不行就停。
  void RetryQuiz(string why, StudyTick r) {
   if (askRetries < 3) {
    askRetries++;
    quizAskedCount = 0; quizReadyTicks = 0;
    askDone = false; asking = false; askFatal = false; askKind = 0; visualFillTried = false;
    submitPending = false; submitTicks = 0; submitRetry = 0; submitConfirmSeen = false; submitTries = 0;   // 6.5.1：重试前清掉提交确认状态；6.5.2：提交计数也清零
    r.Step = why + "，不提交，重新截图再问（第 " + askRetries + " 次）";
    Log(r.Step);
   } else {
    StopLimit(r, "重新截图作答", why + "，重试 3 次也没成功，已停下（没有提交）");
   }
  }

  // 6.5.0：只有「代码答案 = input:checked 回读 = 图像识别观察」全部一致才会走到这里。
  void SubmitQuiz(StudyTick r) {
   submitTries = 1;   // 6.5.2：本轮提交第 1 次（之后「确认弹窗没出现 → 重提」最多累计到 3 次）
   string sub = "";
   try { sub = ChaoXingPage.ClickSubmit(Host); } catch (Exception) { }
   if (sub.Length > 0) {
    Log("已自动提交：" + sub + "，等确认弹窗…");
    askRetries = 0;
    submitPending = true; submitTicks = 0; submitRetry = 0; submitConfirmSeen = false;
    r.Step = "已点提交，等确认弹窗…";
   } else {
    submitRetry = 1; submitConfirmSeen = false; r.Step = "已填好，但没找到提交按钮，马上重试…";
   }
  }

  // 6.5.0：代码没勾满时，请 AI 只对「missing 的题里还缺的选项」给百分比坐标（0-1000）。
  // 6.5.1：只用 CDP 视口截图（ClickAt 的坐标是 CSS 视口像素）；屏外题先 ScrollTo 再截。
  // 6.5.2：按视口逐屏循环：滚到当前可见的一段 missing 题 → 截图 → AI 给坐标 → 点击 → 回读；
  //         还缺就滚到下一屏继续，直到覆盖全部 targets（最多 MaxVisualFillScreens 屏 / MaxVisualFillScrolls 次滚动）。
  //         VisibleQuestions 返回空串 = 未知：不视觉填写、不猜坐标（返回 false，让上层按没填上重试）。
  bool TryBeginVisualFill(QuizParseResult parse, int nt, StudyTick r, out string why) {
   why = "";
   visualFillTried = true;
   if (AskVision == null) { why = "没有视觉通道，无法图像识别填写"; Log("没有视觉通道（AskVision），跳过图像识别填写"); return false; }
   // 只补 missing 的题（没有 missing 就不再发全卷答案：旧版空 targets 会被当成「全部题」，已勾的 A 被再点反选）。
   List<int> targets = new List<int>();
   if (lastFill != null && lastFill.Missing != null) foreach (int m in lastFill.Missing) if (m >= 1 && m <= nt && !targets.Contains(m)) targets.Add(m);
   if (targets.Count == 0) { why = "图像识别填写没有可补的题"; Log("图像识别填写：这次没有 missing 的题号 → 跳过（不重发全卷答案）"); return false; }
   fillTargets = targets;
   fillScreenTargets = new List<int>();
   fillAnswers = new Dictionary<int, string>();
   fillReadback = null;
   fillScreens = 0; fillScrolls = 0;
   return BeginVisualFillScreen(parse, nt, r, out why);
  }

  // 6.5.2：发起一屏图像识别填写 —— 只问「仍缺 + 当前视口可见」的题；没有可见的 missing 就先按屏外题滚动（最多 N 次）。
  bool BeginVisualFillScreen(QuizParseResult parse, int nt, StudyTick r, out string why) {
   why = "";
   if (fillTargets == null || fillTargets.Count == 0) { why = "图像识别填写没有可补的题"; return false; }
   if (fillScreens >= MaxVisualFillScreens) { why = "图像识别填写已试 " + fillScreens + " 屏还没填完"; Log("图像识别填写：" + why + " → 不提交，重新截图作答"); return false; }
   QuizFillResult rb = null;
   try { rb = QuizAutoFill.ReadBack(Host); } catch (Exception exRb) { Log("图像识别填写前回读 input:checked 失败：" + exRb.Message); }
   if (rb == null || rb.Slots == null || rb.Slots.Count == 0) { why = "回读不到页面题目，无法视觉填写"; return false; }
   fillReadback = rb;   // 逐屏用最新回读（不覆盖代码填写结果的 lastFill）
   List<int> need = QuizVisual.UnfilledQuestions(parse, rb, nt);
   if (need.Count == 0) { why = "回读后已经没有还缺的题"; return false; }
   string vis = "";
   try { vis = ChaoXingPage.VisibleQuestions(Host); } catch (Exception) { vis = ""; }
   if (string.IsNullOrEmpty(vis)) {
    why = "无法判断题目是否在视口内（VisibleQuestions 返回空串），不视觉填写";
    Log("图像识别填写：" + why + " → 不提交，重新截图作答");
    return false;
   }
   List<int> visibleNeed = VisibleTargets(need, vis);
   List<int> tried = new List<int>();
   while (visibleNeed.Count == 0 && fillScrolls < MaxVisualFillScrolls) {
    List<int> off = OffscreenTargets(need, vis);
    int pick = -1;
    for (int i = 0; i < off.Count; i++) if (!tried.Contains(off[i])) { pick = off[i]; break; }
    if (pick < 0) break;   // 屏外题都滚过了还是看不到
    tried.Add(pick);
    fillScrolls++;
    bool ok = false;
    try { ok = ChaoXingPage.ScrollToQuestion(Host, pick); } catch (Exception) { ok = false; }
    Log("图像识别填写：第 " + pick + " 题不在视口内 → 滚到它（第 " + fillScrolls + "/" + MaxVisualFillScrolls + " 次滚动，" + (ok ? "已滚" : "滚动失败") + "）");
    Thread.Sleep(350);
    try { vis = ChaoXingPage.VisibleQuestions(Host); } catch (Exception) { vis = ""; }
    if (string.IsNullOrEmpty(vis)) {
     why = "滚动后仍无法判断题目是否在视口内（VisibleQuestions 返回空串），不视觉填写";
     Log("图像识别填写：" + why + " → 不提交，重新截图作答");
     return false;
    }
    visibleNeed = VisibleTargets(need, vis);
   }
   if (visibleNeed.Count == 0) {
    List<int> off2 = OffscreenTargets(need, vis);
    if (off2.Count == 0) off2 = need;
    why = "屏外题（第 " + JoinInts(off2) + " 题）无法视觉填写";
    Log("图像识别填写：滚动 " + fillScrolls + " 次后第 " + JoinInts(off2) + " 题仍在视口外（CDP 视口截图看不到）→ 无法视觉填写，不提交，重新截图作答");
    return false;
   }
   string prompt = QuizVisual.BuildFillPrompt(parse, rb, nt, visibleNeed);
   if (prompt.Length == 0) { why = "没有可用的期望答案或 missing 选项，无法图像识别填写"; Log("图像识别填写：没有可用的期望答案 / missing 选项，跳过"); return false; }
   Bitmap shot = null;
   try { shot = Host.Capture(Options.CaptureModes[0]); }
   catch (Exception ex1) { why = "取不到 CDP 视口截图，无法图像识别填写"; Log("图像识别填写：CDP 视口截图失败 → 不用窗口/屏幕截图（坐标会错位），无法视觉填写：" + ex1.Message); return false; }
   if (shot == null) { why = "取不到 CDP 视口截图，无法图像识别填写"; Log("图像识别填写：CDP 视口截图是空的 → 无法视觉填写"); return false; }
   Size vp = Host.Viewport;
   if (vp.Width > 0 && vp.Height > 0 && (shot.Width != vp.Width || shot.Height != vp.Height)) {
    string msg = "截图 " + shot.Width + "×" + shot.Height + " 与视口 " + vp.Width + "×" + vp.Height + " 不一致，按视口坐标点击会错位";
    try { shot.Dispose(); } catch (Exception) { }
    why = "截图与视口不一致，无法图像识别填写";
    Log("图像识别填写：" + msg + " → 无法视觉填写");
    return false;
   }
   visualShotW = shot.Width; visualShotH = shot.Height;
   visualShotPath = "";
   try {
    string dir = Path.Combine(Store.Data, "quizcalib");
    Directory.CreateDirectory(dir);
    visualShotPath = Path.Combine(dir, "visual-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-fill.png");
    using (var copy = new Bitmap(shot)) copy.Save(visualShotPath, System.Drawing.Imaging.ImageFormat.Png);
   } catch (Exception exSave) { Log("保存图像识别填写截图失败：" + exSave.Message); }
   fillScreenTargets = visibleNeed;
   fillScreens++;
   askDone = false; askResult = null; askError = null; askFatal = false; askKind = 2;
   askThread = new Thread(delegate() {
    try { askResult = AskVision(shot, prompt); }
    catch (Exception ex) { askError = ex.Message; askFatal = WebQuizSession.IsStopException(ex); }
    finally { try { shot.Dispose(); } catch (Exception) { } }
    askDone = true;
   });
   askThread.IsBackground = true;
   askThread.Start();
   asking = true;
   r.Step = "代码只勾上 " + (lastFill != null ? lastFill.Filled : 0) + "/" + nt + " 题 → 第 " + fillScreens + " 屏：让图像识别给出当前可见第 " + JoinInts(visibleNeed) + " 题还缺选项的点击坐标…";
   Log("代码没勾满 → 走图像识别填写（第 " + fillScreens + " 屏/共 " + fillTargets.Count + " 道 missing）：只列当前可见第 " + JoinInts(visibleNeed) + " 题和还缺的选项；CDP 视口截图 " + shot.Width + "×" + shot.Height + "（" + (visualShotPath.Length > 0 ? visualShotPath : "未存盘") + "）");
   return true;
  }

  static string JoinInts(List<int> xs) {
   string s = "";
   for (int i = 0; i < xs.Count; i++) s += (i > 0 ? "," : "") + xs[i];
   return s;
  }

  // 视口里看得到的 missing 题号（vis = ChaoXingPage.VisibleQuestions；"0" = 一题都看不到；"" = 未知 → 视为都不可见）。
  internal static List<int> VisibleTargets(List<int> targets, string vis) {
   List<int> list = new List<int>();
   if (targets == null || string.IsNullOrEmpty(vis)) return list;
   string[] parts = vis.Split(',');
   for (int i = 0; i < targets.Count; i++) {
    for (int k = 0; k < parts.Length; k++) { int v; if (int.TryParse(parts[k].Trim(), out v) && v == targets[i]) { list.Add(targets[i]); break; } }
   }
   return list;
  }

  // 视口里看不到的 missing 题号（vis = ChaoXingPage.VisibleQuestions："0" 表示一题都看不到；"" 表示未知 → 按全部看不到处理，绝不放行盲猜）。
  internal static List<int> OffscreenTargets(List<int> targets, string vis) {
   List<int> off = new List<int>();
   if (targets == null) return off;
   if (string.IsNullOrEmpty(vis)) { off.AddRange(targets); return off; }
   for (int i = 0; i < targets.Count; i++) {
    bool seen = false;
    string[] parts = vis.Split(',');
    for (int k = 0; k < parts.Length; k++) { int v; if (int.TryParse(parts[k].Trim(), out v) && v == targets[i]) { seen = true; break; } }
    if (!seen) off.Add(targets[i]);
   }
   return off;
  }

  static string JoinPoints(List<Point> pts) {
   string s = "";
   for (int i = 0; i < pts.Count; i++) s += (i > 0 ? ";" : "") + pts[i].X + "," + pts[i].Y;
   return s;
  }

  // 图像识别填写：AI 给了坐标 → 点击前用 ReadBack 确认还没勾 → Host.ClickAt（百分比按实际截图宽高换算）→ 回读确认 → 写记录。
  void FinishVisualFill(StudyTick r) {
   string raw = askResult ?? "";
   int nt = lastFill != null ? lastFill.Total : 0;
   if (!string.IsNullOrEmpty(askError)) {
    Log("图像识别填写失败：" + askError);
    QuizVisualResult er = new QuizVisualResult();
    er.Kind = "fill"; er.Time = QuizVisual.Clock(); er.Screenshot = visualShotPath; er.Raw = raw; er.Error = askError; er.Total = nt; er.Message = "图像识别填写失败：" + askError;
    string ep = QuizVisual.Save(er);
    if (ep.Length > 0) Log("图像识别填写记录：" + ep);
    RetryQuiz("图像识别填写失败", r);
    return;
   }
   Log("图像识别填写的原始回复：" + Clip(raw, 1200));
   List<QuizVisualFillPoint> pts = QuizVisual.ParseFillPoints(raw);
   int beforeMissing = QuizVisual.UnfilledQuestions(lastParse, fillReadback != null ? fillReadback : lastFill, nt).Count;
   Dictionary<int, string> expectedRaw = new Dictionary<int, string>();
   if (lastParse != null && lastParse.Questions != null) foreach (QuizQuestion q in lastParse.Questions) if (!expectedRaw.ContainsKey(q.Number)) expectedRaw[q.Number] = q.Answer ?? "";
   StringBuilder clicks = new StringBuilder();
   int clicked = 0, skipped = 0;
   QuizFillResult cur = fillReadback != null ? fillReadback : lastFill;
   for (int i = 0; i < pts.Count; i++) {
    QuizVisualFillPoint fp = pts[i];
    if (fp.Number < 1 || fp.Number > nt) continue;
    if (fillScreenTargets.Count > 0 && !fillScreenTargets.Contains(fp.Number)) {
     skipped++;
     Log("图像识别填写：第 " + fp.Number + " 题不在本屏提示词里（本屏只问第 " + JoinInts(fillScreenTargets) + " 题）→ 忽略它的坐标");
     continue;
    }
    if (!fillAnswers.ContainsKey(fp.Number)) fillAnswers[fp.Number] = fp.Answer ?? "";
    else fillAnswers[fp.Number] = fillAnswers[fp.Number] + (fp.Answer ?? "");   // 同题多行（每行一个选项）合起来
    for (int j = 0; j < fp.Points.Count; j++) {
     if (visualShotW <= 0 || visualShotH <= 0) continue;
     // 6.5.1：点击前再回读一次 input:checked —— 已勾的选项（如 A）绝不再点，否则会反选。
     try { QuizFillResult now = QuizAutoFill.ReadBack(Host); if (now != null && now.Slots != null && now.Slots.Count > 0) cur = now; }
     catch (Exception exRb2) { Log("图像识别点击前回读 input:checked 失败（沿用上一次回读）：" + exRb2.Message); }
     QuizQuestion slot = (cur != null && cur.Slots != null && fp.Number - 1 < cur.Slots.Count) ? cur.Slots[fp.Number - 1] : null;
     string jmap = slot == null ? "" : (slot.JudgeMap ?? "");
     string exp = QuizVisual.Canon(expectedRaw.ContainsKey(fp.Number) ? expectedRaw[fp.Number] : "", jmap);
     string chk = QuizVisual.Canon(slot == null ? "" : (slot.Readback ?? ""), jmap);
     if (!QuizVisual.ShouldClickPoint(exp, chk, fp.Answer, jmap, j, fp.Points.Count)) {
      skipped++;
      Log("图像识别填写：第 " + fp.Number + " 题的坐标 " + fp.Points[j].X + "," + fp.Points[j].Y + " 跳过（回读=" + (chk.Length > 0 ? chk : "无") + "，应选=" + (exp.Length > 0 ? exp : "无") + "；已勾或不需要点）");
      continue;
     }
     int px = QuizVisual.MapPercent(fp.Points[j].X, visualShotW);
     int py = QuizVisual.MapPercent(fp.Points[j].Y, visualShotH);
     try { Host.ClickAt(px, py); clicked++; } catch (Exception exClick) { Log("图像识别点击失败：第 " + fp.Number + " 题 (" + px + "," + py + ")：" + exClick.Message); }
     clicks.Append(clicks.Length > 0 ? ";" : "").Append(fp.Number).Append("@").Append(fp.Points[j].X).Append(",").Append(fp.Points[j].Y);
     Thread.Sleep(120);
    }
   }
   Log("图像识别填写：按坐标点了 " + clicked + " 下，跳过 " + skipped + " 下（" + clicks + "）");
   if (clicked > 0) Thread.Sleep(300);
   QuizFillResult rb = null;
   try { rb = QuizAutoFill.ReadBack(Host); } catch (Exception exRb) { Log("图像识别填写后回读 input:checked 失败：" + exRb.Message); }
   QuizVisualResult vr = QuizVisual.CompareFill(lastParse, rb, fillAnswers, nt);
   vr.Screenshot = visualShotPath; vr.Raw = raw;
   for (int i = 0; i < pts.Count; i++) {
    for (int j = 0; j < vr.Rows.Count; j++) if (vr.Rows[j].Number == pts[i].Number) vr.Rows[j].Clicked = JoinPoints(pts[i].Points);
   }
   string path = QuizVisual.Save(vr);
   if (path.Length > 0) Log("图像识别填写记录：" + path + "（" + vr.Message + "）");
   else Log("图像识别填写记录写盘失败：" + vr.Error);
   if (vr.Passed) {
    Log("图像识别填写后 input:checked 回读确认：" + vr.Message + " → 继续做图像识别复核");
    BeginVisualReview(r);
    return;
   }
   if (rb == null || rb.Slots == null || rb.Slots.Count == 0) {
    Log("图像识别填写后回读 input:checked 失败（无法确认下一屏）→ 不提交，重新截图作答");
    RetryQuiz("图像识别填写后回读失败", r);
    return;
   }
   fillReadback = rb;
   List<int> left = QuizVisual.UnfilledQuestions(lastParse, rb, nt);
   Log("图像识别填写：本屏后还缺 " + (left.Count > 0 ? "第 " + JoinInts(left) + " 题" : "0 题") + "（本屏前缺 " + beforeMissing + " 题；已发 " + fillScreens + "/" + MaxVisualFillScreens + " 屏，滚动 " + fillScrolls + "/" + MaxVisualFillScrolls + " 次）");
   if (left.Count > 0 && left.Count < beforeMissing && fillScreens < MaxVisualFillScreens) {
    string nextWhy = "";
    if (BeginVisualFillScreen(lastParse, nt, r, out nextWhy)) {
     Log("图像识别填写：本屏有进展，还有 missing → 继续下一屏（第 " + (fillScreens + 1) + " 屏）");
     return;
    }
    Log("图像识别填写：无法继续下一屏：" + nextWhy);
    RetryQuiz(string.IsNullOrEmpty(nextWhy) ? "图像识别填写没填对" : ("图像识别填写没填对：" + nextWhy), r);
    return;
   }
   Log("图像识别填写后回读对不上：" + QuizVisual.DescribeDiff(vr));
   RetryQuiz("图像识别填写没填对", r);
  }

  // 6.5.0：代码填满后、提交前：把刚填完的测验截图发给 AI，逐题看「当前勾选了哪个选项」→ 与代码答案和回读比。
  void BeginVisualReview(StudyTick r) {
   if (AskVision == null) {
    Log("没有视觉复核通道（AskVision）→ 按「代码+图像识别双校验后才提交」的要求，不提交");
    r.Stop = true; r.StopReason = "没有视觉复核通道，未提交"; r.Step = r.StopReason;
    return;
   }
   Bitmap shot = null;
   try {
    try {
     Rectangle qr = ChaoXingPage.QuizRect(Host);
     if (qr.Width >= 100 && qr.Height >= 100) {
      shot = Host.CaptureRegion(qr.X, qr.Y, qr.Width, qr.Height, 1.5);
      Log("视觉复核整块截图：" + shot.Width + "×" + shot.Height + "（区域 " + qr.X + "," + qr.Y + " " + qr.Width + "×" + qr.Height + "）");
     }
    } catch (Exception exShot) { Log("视觉复核整块截图失败，退回普通截图：" + exShot.Message); }
    if (shot == null) shot = Host.Capture(CaptureMode);
   } catch (Exception ex) { Log("视觉复核截图失败：" + ex.Message); HandleVisualFailure("视觉复核截图失败：" + ex.Message, r); return; }
   visualShotW = shot.Width; visualShotH = shot.Height;
   visualShotPath = "";
   try {
    string dir = Path.Combine(Store.Data, "quizcalib"); Directory.CreateDirectory(dir);
    visualShotPath = Path.Combine(dir, "visual-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-review.png");
    using (var copy = new Bitmap(shot)) copy.Save(visualShotPath, System.Drawing.Imaging.ImageFormat.Png);
   } catch (Exception exSave) { Log("保存视觉复核截图失败：" + exSave.Message); }
   askDone = false; askResult = null; askError = null; askFatal = false; askKind = 1;
   askThread = new Thread(delegate() {
    try { askResult = AskVision(shot, QuizVisual.ReviewPrompt); }
    catch (Exception ex) { askError = ex.Message; askFatal = WebQuizSession.IsStopException(ex); }
    finally { try { shot.Dispose(); } catch (Exception) { } }
    askDone = true;
   });
   askThread.IsBackground = true; askThread.Start();
   asking = true;
   r.Step = "代码已填满 → 正把刚填完的截图发给 AI 做视觉复核（看每题当前勾选了哪个选项）…";
   Log("代码已填满 " + (lastFill != null ? lastFill.Filled + "/" + lastFill.Total : "") + " → 开始图像识别复核（截图 " + (visualShotPath.Length > 0 ? visualShotPath : "未存盘") + "）");
  }

  void HandleVisualFailure(string why, StudyTick r) {
   Log("视觉双校验没通过：" + why);
   if (visualRetries < 2) {
    visualRetries++;
    askDone = false; asking = false; askFatal = false; askKind = 0; quizAskedCount = 0; quizReadyTicks = 0; visualFillTried = false;
    submitPending = false; submitTicks = 0; submitRetry = 0; submitConfirmSeen = false; submitTries = 0;   // 6.5.1：重来前清掉提交确认状态；6.5.2：提交计数清零
    r.Step = "视觉双校验没通过 → 不提交，重新截图作答（第 " + visualRetries + " 次重来）";
    Log(r.Step);
   } else {
    StopLimit(r, "代码+图像双校验", "代码+图像双校验连续 " + (visualRetries + 1) + " 次没通过，未提交，已停下");
   }
  }

  // 视觉复核完成：解析 AI 观察 → 重新回读 input:checked → 三方比对 → 一致才允许提交；不一致写差异并重来或停。
  void FinishVisualReview(StudyTick r) {
   string raw = askResult ?? "";
   int nt = lastFill != null ? lastFill.Total : 0;
   if (!string.IsNullOrEmpty(askError)) {
    Log("视觉复核 AI 失败：" + askError);
    QuizVisualResult er = new QuizVisualResult();
    er.Kind = "review"; er.Time = QuizVisual.Clock(); er.Screenshot = visualShotPath; er.Raw = raw; er.Error = askError; er.Total = nt; er.Message = "视觉复核 AI 失败：" + askError;
    string ep = QuizVisual.Save(er);
    if (ep.Length > 0) Log("视觉复核记录：" + ep);
    HandleVisualFailure("视觉复核 AI 失败：" + askError, r);
    return;
   }
   Log("视觉复核原始回复：" + Clip(raw, 1500));
   Dictionary<int, string> observed = QuizVisual.ParseObserved(raw);
   QuizFillResult rb = null;
   try { rb = QuizAutoFill.ReadBack(Host); } catch (Exception exRb) { Log("视觉复核回读 input:checked 失败：" + exRb.Message); }
   QuizVisualResult vr = QuizVisual.Compare(lastParse, rb, observed, nt);
   vr.Screenshot = visualShotPath; vr.Raw = raw;
   string path = QuizVisual.Save(vr);
   if (path.Length > 0) Log("视觉复核记录：" + path + "（" + vr.Message + "）");
   else Log("视觉复核记录写盘失败：" + vr.Error);
   if (vr.Passed) {
    Log("双校验通过（代码答案 = input:checked 回读 = 图像识别观察，共 " + nt + " 题）→ 允许提交");
    SubmitQuiz(r);
   } else {
    string diff = QuizVisual.DescribeDiff(vr);
    Log("双校验不一致，不提交：" + diff);
    HandleVisualFailure(diff, r);
   }
  }

  // 用户点「答完了 → 找下一节」→ 开始找下一节
  public void QuizFinished() { Phase = QuizPhase.WaitingNext; nextSearchTicks = 0; ignoreQuizEvidence = true; asking = false; askDone = false; askFatal = false; askKind = 0; visualFillTried = false; submitPending = false; submitTicks = 0; submitRetry = 0; submitConfirmSeen = false; submitTries = 0; nextFindClicks = 0; nextConfirmClicks = 0; lastNextConfirmAt = DateTime.MinValue; fillTargets.Clear(); fillScreenTargets.Clear(); fillAnswers.Clear(); fillReadback = null; fillScreens = 0; fillScrolls = 0; noSubmitLogged = false; viaEntryFallbackTried = false; }


  // 6.6.0：借道次数用尽仍未到达 → 改识别「章节测验」入口并点击过去，点完按现有 FindingQuiz 流程走。
  //         找不到入口 → 托盘气泡 + 停下等用户；viaEntryFallbackTried 保证只兜底一次（防重入）。
  bool TryQuizEntryFallback(DateTime now, StudyTick r, string where) {
   if (viaEntryFallbackTried) {
    StopLimit(r, "借道次数用尽", where + "，已经试过「章节测验」入口兜底还是没到，已停下（请核对页面后点「开始」重新运行）");
    return false;
   }
   viaEntryFallbackTried = true;
   Log("借道次数用尽（" + where + "）→ 改识别「章节测验」入口并点击…");
   string qtab = "";
   try { qtab = ChaoXingPage.ClickTab(Host, true); } catch (Exception) { qtab = ""; }
   if (qtab == "clicked") { EnterQuizFallback(now, r, qtab); return true; }
   // 6.6.0-r：active 只表示标签本来就是选中态（没点到入口）—— 不能当成功，要继续试文字入口 / 标定入口。
   if (qtab == "active") Log("「章节测验」标签已是选中态（没点到入口）→ 继续试文字入口 / 标定入口…");
   if (ChaoXingPage.ClickText(Host, "章节测验")) { EnterQuizFallback(now, r, "文字入口"); return true; }
   if (CalShotAllowed()) {
    string how = "";
    if (CalibrationUse.Click(Host, ChaoXingPage.BgCaptureMode(Host, CaptureMode), InputMode, Calibration.RoleQuiz, out how)) { EnterQuizFallback(now, r, how); return true; }
   }
   StopLimit(r, "借道次数用尽 · 找不到「章节测验」入口", where + "，改找「章节测验」入口也找不到，已停下，等用户处理（请核对页面后点「开始」重新运行）");
   return false;
  }

  void EnterQuizFallback(DateTime now, StudyTick r, string how) {
   lastNextClick = DateTime.MinValue;
   lastQuizClick = now;
   quizTabWaited = true;
   nextSearchTicks = 0;
   // 6.6.0-r：兜底成功进入后必须清掉「下一节」计数（nextFindClicks 等）——否则等完加载一回到 FindQuiz 就撞 269 又 Stop，走不到后续流程。
   nextFindClicks = 0;
   nextRetry = 0;
   quizReadyTicks = 0;
   nextConfirmClicks = 0; lastNextConfirmAt = DateTime.MinValue;
   noSubmitLogged = false;
   ignoreQuizEvidence = false;
   Phase = QuizPhase.FindingQuiz;
   r.State = "学习页 · 找章节测验";
   r.Step = "借道次数用尽 → 已识别并点击「章节测验」入口，等测验页打开…";
   Log("借道兜底：已点「章节测验」入口（" + how + "）→ 按现有流程等测验页");
  }

  // 6.1.0：答题模式第 4、5 步。点完两个「下一节」到了下一节的视频页（借道，不看视频，不保活），
  // 在视频页上再点一次「下一节」（带确认），就到下一节的章节小测，回到第 1 步。
  void ViaVideo(DateTime now, StudyTick r) {
   r.State = "学习页 · 借道视频页";
   if (lastNextClick != DateTime.MinValue) {
    int st = FlowWait.Stage(lastNextClick, now);
    int vsig = QuizPageSignal();   // 6.5.3：查看答案/成绩页（有题、无可见提交按钮）不当作「到了测验页」
    if (st <= FlowWait.Seconds.Length && vsig != 0) {
     // 6.5.3 终审：vsig==2 也可能是刚点完「下一节」时的旧页（查看答案页还没换掉）→ 和 vsig==1 一样等满 FlowWait 再重试，
     //          不能一进来就清 lastNextClick 并在同一 tick 又点一次「下一节」（那样 5 次上限会失效）。
     if (st >= 3) {
      if (nextRetry < 5) {
       nextRetry++; lastNextClick = DateTime.MinValue; nextSearchTicks = 0; Phase = QuizPhase.WaitingNext;
       Log("点了「下一节」页面没变化，重试一次");
       r.Step = "页面没变化，重试点「下一节」";
       return;
      }
      TryQuizEntryFallback(now, r, "连续 5 次点「下一节」页面都没变化");
      return;
     }
     r.Step = "刚点了「下一节」，等新页面加载…（" + FlowWait.Text(lastNextClick, now) + "）";
     return;
    }
    lastNextClick = DateTime.MinValue;
   }
   nextSearchTicks++;
   if (nextSearchTicks > 60) {
    Log("页面现状：" + ChaoXingPage.Describe(Host));
    TryQuizEntryFallback(now, r, "借道的视频页上找了两分钟也没找到「下一节」");
    return;
   }
   try { ChaoXingPage.ScrollNextIntoView(Host); } catch (Exception) { }
   if (nextFindClicks >= MaxNextFindClicks) {
    TryQuizEntryFallback(now, r, "「下一节」累计点了 " + nextFindClicks + " 次页面都没变化");
    return;
   }
   for (int i = 0; i < 8; i++) {
    string hit = ChaoXingPage.ClickNext(Host);
    if (hit.Length == 0 && CalShotAllowed()) { string nh; if (CalibrationUse.Click(Host, ChaoXingPage.BgCaptureMode(Host, CaptureMode), InputMode, Calibration.RoleNext, out nh)) hit = nh; }
    if (hit.Length > 0) {
     nextFindClicks++;
     MarkNextClicked(now); ignoreQuizEvidence = false; quizReadyTicks = 0;
     Log("借道视频页，再点一次「下一节」→ " + hit);
     Phase = QuizPhase.FindingQuiz;
     r.Step = "视频页借道：再点一次「下一节」，去下一节的章节小测";
     return;
    }
    if (ChaoXingPage.ScrollBy(Host, 500) <= 0) break;
   }
   r.Step = "在视频页找「下一节」，准备去下一节的章节小测…";
  }

  void FindNext(DateTime now, StudyTick r) {
   r.State = "学习页 · 找下一节（测验）";
   if (!ignoreQuizEvidence && QuizPageSignal() == 1) {
   // 6.6.0-r：刚点「下一节」还在等加载时，旧页的 TaskDone 不算；等加载完 + 题目已渲染 + 任务点完成才认。
    // 6.6.1：完成标记只认「与 .TiMu 同一个文档」的（QuizCompleted）—— 隐藏视频 iframe 的 TaskDone 不算。
   bool waitingNextLoad = lastNextClick != DateTime.MinValue && FlowWait.Stage(lastNextClick, now) <= FlowWait.Seconds.Length;
   if (!waitingNextLoad && ChaoXingPage.QuizReady(Host) && ChaoXingPage.QuizCompleted(Host)) { QuizDoneToNext(r, "测验页出现「任务点已完成」"); return; }   // 已做过的测验（题目已渲染）→ 直接找下一节
    nextSearchTicks = 0; r.Step = "还在测验页：做完后点「答完了 → 找下一节」"; return;
   }
   if (lastNextClick != DateTime.MinValue && FlowWait.Stage(lastNextClick, now) <= FlowWait.Seconds.Length) {
    r.Step = "刚点了「下一节」，等新页面加载…（" + FlowWait.Text(lastNextClick, now) + "）";
    return;
   }
   nextSearchTicks++;
   if (nextSearchTicks > 60) {
    Log("页面现状：" + ChaoXingPage.Describe(Host));
    StopLimit(r, "找下一节", "找了两分钟也没找到「下一节」——这一轮测验可能做完了。想刷视频就把上面切到「播放视频」再点开始");
    return;
   }
   try { ChaoXingPage.ScrollNextIntoView(Host); } catch (Exception) { }
   if (nextFindClicks >= MaxNextFindClicks) {
    StopLimit(r, "找下一节时点「下一节」", "「下一节」累计点了 " + nextFindClicks + " 次页面都没变化，已停下（请核对页面后点「开始」重新运行）");
    return;
   }
   for (int i = 0; i < 8; i++) {
    string hit = ChaoXingPage.ClickNext(Host);
    if (hit.Length == 0 && CalShotAllowed()) { string nh; if (CalibrationUse.Click(Host, ChaoXingPage.BgCaptureMode(Host, CaptureMode), InputMode, Calibration.RoleNext, out nh)) hit = nh; }
    if (hit.Length > 0) {
     nextFindClicks++;
     MarkNextClicked(now); quizTabWaited = false;
     Log("点「下一节」→ " + hit);
     Phase = QuizPhase.ViaVideo; ignoreQuizEvidence = true; quizReadyTicks = 0;
     r.Step = "已点「下一节」，先去下一节视频页借道";
     return;
    }
    if (ChaoXingPage.ScrollBy(Host, 500) <= 0) break;
   }
   r.Step = "在页面最下面找「下一节」…";
  }
 }
}
