using System;
using System.Drawing;
using CoursePilot.Course;

namespace Pcs {
 // 5.36.0：**播放视频（刷课）** 专属流程 —— 和「做章节测验」完全分开（各是一个类，互不引用）。
 // 循环：下滑找视频 → 保活 → 「任务点已完成」→ 点「章节测验」标签进测验页（只是过路，不做题！）
 //       → 在测验页最下面找「下一节」→ 点 → 屏幕中央的「下一节」确认框 → 点 → 下一个视频 → 回到找视频。
 public sealed class VideoFlow {
  public IHost Host;
  public string CaptureMode = "";
  public string InputMode = "";
  public string KeepAliveMode = "自动阶梯";
  public Action<string> Log = delegate { };
  public VideoPhase Phase = VideoPhase.SearchingVideo;

  readonly KeepAlivePolicy keepAlive = new KeepAlivePolicy();
  DateTime lastNextClick = DateTime.MinValue;
  DateTime lastTabClick = DateTime.MinValue;
  DateTime lastQuizClick = DateTime.MinValue;
  int quizEnterTries;
  bool quizTabWaited;
  int tabTries;
  bool videoScrolled;
  bool startDescribed;
  int scrollAttempts;
  int bottomHits;
  int nextSearchTicks;
  bool fbDone;
  DateTime lastCalShot = DateTime.MinValue;
 int nextRetry;   // 6.0.0：点了下一节页面没变化时的重试次数
 // 6.5.2 终审：下一节确认弹窗守卫（与 QuizFlow 同款）—— 冷却 2 秒、每轮最多 3 次；
 //          旧版每 Tick 都点并把 lastNextClick 刷成 now → 弹窗点不掉时永远不会 Stop。
 int nextConfirmClicks;
 DateTime lastNextConfirmAt = DateTime.MinValue;
 const int MaxNextConfirmClicks = 3;
 const int NextConfirmCooldownSeconds = 2;
  // 6.6.0：右下角托盘气泡通知（自测可注入捕获委托）；「重试到上限」的停点/续走点统一走 StopLimit / NotifyLimit。
  public Action<string, string> Notify = TrayNotify.Show;
  bool nextRetryNotified;   // 6.6.0：WaitingNext 的 nextRetry 到头只通知一次
  bool quizEnterNotified;   // 6.6.0：EnterQuizPage 的 quizEnterTries>8 只通知一次

 public string PhaseLabel {
   get {
    if (Phase == VideoPhase.SearchingVideo) return "找视频";
    if (Phase == VideoPhase.Watching) return "看视频（保活）";
    if (Phase == VideoPhase.EnteringQuizPage) return "进章节测验页（下一节入口）";
    if (Phase == VideoPhase.FindingNextOnQuizPage) return "测验页 · 找下一节";
    if (Phase == VideoPhase.WaitingNext) return "等下一节加载";
    return "结束";
   }
  }

  public void Reset() {
   Phase = VideoPhase.SearchingVideo;
   keepAlive.Reset();
  lastNextClick = DateTime.MinValue; lastTabClick = DateTime.MinValue; lastQuizClick = DateTime.MinValue;
   nextConfirmClicks = 0; lastNextConfirmAt = DateTime.MinValue;
  quizEnterTries = 0; quizTabWaited = false; tabTries = 0; videoScrolled = false; startDescribed = false;
   scrollAttempts = 0; bottomHits = 0; nextSearchTicks = 0; fbDone = false; lastCalShot = DateTime.MinValue; nextRetry = 0;
   nextRetryNotified = false; quizEnterNotified = false;
  }

  public StudyTick Tick(DateTime now) {
   var r = new StudyTick();
   try {
    if (lastNextClick != DateTime.MinValue && TryNextConfirm(now, r)) return r;
    if (Phase == VideoPhase.SearchingVideo) SearchVideo(now, r);
    else if (Phase == VideoPhase.Watching) Watch(now, r);
    else if (Phase == VideoPhase.EnteringQuizPage) EnterQuizPage(now, r);
    else if (Phase == VideoPhase.FindingNextOnQuizPage) FindNextOnQuizPage(now, r);
    else if (Phase == VideoPhase.WaitingNext) WaitingNext(now, r);
    else { r.State = "播放视频"; r.Step = "流程已结束"; }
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

  bool TaskDoneNow() { return ChaoXingPage.TaskDone(Host); }

  bool TaskDoneTemplate() {
   if (fbDone) return false;
   if (!CalShotAllowed()) return false;
   Point pt; double sc;
   if (CalibrationUse.Find(Host, ChaoXingPage.BgCaptureMode(Host, CaptureMode), InputMode, Calibration.RoleDone, out pt, out sc)) {
    fbDone = true;
    Log("任务点已完成：页面文字没认出来，用示范模板认出（" + sc.ToString("0.00") + "）");
    return true;
   }
   return false;
  }

 bool TryNextConfirm(DateTime now, StudyTick r) {
  // 6.5.2：与 QuizFlow 同款守卫 —— 冷却 2 秒内不重复点；同一轮最多 3 次，3 次后仍存在（只读探测）→ Stop；
  //         只有本轮第一次点弹窗才 lastNextClick=now，之后不再重置页面等待计时。
  if (nextConfirmClicks > 0 && (now - lastNextConfirmAt).TotalSeconds < NextConfirmCooldownSeconds) {
   // 冷却只拦「弹窗还在」的重复点击；弹窗已消失就立刻放行（别白等 2 秒，旧自测也是点完就下一 Tick 走）。
   bool waiting = false;
   try { waiting = ChaoXingPage.NextConfirmVisible(Host); } catch (Exception) { }
   if (waiting) {
    r.State = "学习页 · 下一节确认弹窗";
    r.Step = "「下一节」确认弹窗刚点过，等它消失…";
    return true;
   }
   return false;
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

  void EnterQuizPhase(StudyTick r, string why) {
   Phase = VideoPhase.EnteringQuizPage; quizEnterTries = 0; quizEnterNotified = false;
   r.Step = why + " → 进「章节测验」页（下一节的入口）";
   Log(why + " → 进「章节测验」页（下一节的入口，不做题）");
  }

  void SearchVideo(DateTime now, StudyTick r) {
   r.State = "学习页 · 找视频";
   if (!startDescribed) { startDescribed = true; try { Log("页面现状：" + ChaoXingPage.Describe(Host) + "　测验可见=" + (ChaoXingPage.QuizVisible(Host) ? "是" : "否")); } catch (Exception) { } }

   if (lastTabClick != DateTime.MinValue) {
    if (FlowWait.Stage(lastTabClick, now) <= FlowWait.Seconds.Length) {
     var vw = ChaoXingPage.ReadVideo(Host);
     if (!vw.HasVideo) { r.Step = "等页面加载视频…（" + FlowWait.Text(lastTabClick, now) + "）"; return; }
    }
    lastTabClick = DateTime.MinValue;
   }

   if (tabTries < 5) {
    string tab = ChaoXingPage.ClickTab(Host, false);
    if (tab == "clicked") {
     tabTries++; lastTabClick = now; scrollAttempts = 0; bottomHits = 0; videoScrolled = false;
     if (tabTries >= 5) NotifyLimit("点「视频」标签", "「视频」标签已点了 5 次（上限），视频还没出来 → 继续按现有流程往下找");
     Log("点「视频」标签（刷视频要先在视频标签上）→ 等视频加载…");
     r.Step = "已点「视频」标签，等页面加载…（第 1/" + FlowWait.Seconds.Length + " 级）";
     return;
    }
   }

   if (!videoScrolled) {
    if (ChaoXingPage.ReadVideo(Host).HasVideo && ChaoXingPage.ScrollToVideo(Host)) {
     videoScrolled = true;
     Log("已滚到视频位置（往下滚到视频）");
    }
   }

   if (TaskDoneNow()) { EnterQuizPhase(r, "检测到「任务点已完成」"); return; }

   for (int i = 0; i < 10; i++) {
    var v = ChaoXingPage.ReadVideo(Host);
    if (v.HasVideo) {
     Phase = VideoPhase.Watching; keepAlive.Reset(); scrollAttempts = 0; bottomHits = 0; tabTries = 0; lastTabClick = DateTime.MinValue;
     Log("找到视频（" + v.Time.ToString("0.0") + " / " + v.Duration.ToString("0.0") + " 秒）");
     r.Step = "找到视频，开始保活播放";
     return;
    }
    int moved = ChaoXingPage.ScrollBy(Host, 600);
    if (moved <= 0) { bottomHits++; break; }
   }
   if (bottomHits >= 5) {
    if (TaskDoneTemplate()) { EnterQuizPhase(r, "滚到底了：用示范模板认出「任务点已完成」"); return; }
    Log("页面现状：" + ChaoXingPage.Describe(Host));
    StopLimit(r, "找视频", "往页面下边滚到底了，也没找到视频（可能不是学习页）");
    return;
   }
   scrollAttempts++;
   r.Step = "在页面上往下找视频…（第 " + scrollAttempts + " 次滚动）";
  }

  // 看视频 + 保活（只在这个流程里跑）
  void Watch(DateTime now, StudyTick r) {
   r.State = "学习页 · 视频播放中";
   if (TaskDoneNow()) { EnterQuizPhase(r, "检测到「任务点已完成」"); return; }
   var v = ChaoXingPage.ReadVideo(Host);
   if (!v.HasVideo) {
    r.Step = "当前页看不到视频（可能页面变了），重新往下找…";
    Phase = VideoPhase.SearchingVideo; scrollAttempts = 0; bottomHits = 0;
    return;
   }
   if (v.Ended) {
    if (TaskDoneTemplate()) { EnterQuizPhase(r, "视频已结束，用示范模板认出「任务点已完成」"); return; }
    r.Step = "视频已结束，等「任务点已完成」出现…"; return;
   }

   if (KeepAliveMode == "关闭") { r.Step += "；保活已关闭"; return; }
   int stalled;
   var step = keepAlive.Observe(v.Time, v.Paused, now, out stalled);
   r.Step = "视频播放中 " + v.Time.ToString("0") + " / " + v.Duration.ToString("0") + " 秒" + (v.Paused ? "（暂停）" : "");
   if (step == KeepAliveStep.None) return;
   if (KeepAliveMode == "点播放按钮") {
    if (!CalShotAllowed()) { r.Step += "；稍后再找播放按钮"; return; }
    string res = ChaoXingPage.TryClickPlay(Host, CaptureMode, InputMode);
    Log("保活（点播放按钮）：" + (string.IsNullOrEmpty(res) ? "没找到" : res));
    keepAlive.Reset();   // 6.0.0：这个模式要一直重试，别让阶梯数用完就锁死
    return;
   }
   if (KeepAliveMode == "只调用 play()") {
    string res = ChaoXingPage.PlayVideo(Host, false);
    Log("保活（只调用 play()）→ " + res);
    keepAlive.Reset();
    return;
   }
   if (step == KeepAliveStep.CallPlay || step == KeepAliveStep.MutedPlay) {
    string res = ChaoXingPage.PlayVideo(Host, step != KeepAliveStep.CallPlay);
    Log("保活：" + (step == KeepAliveStep.CallPlay ? "play()" : "静音 play()") + " → " + res);
   } else if (step == KeepAliveStep.ClickPlayButton) {
    if (!CalShotAllowed()) { r.Step += "；稍后再找播放按钮"; return; }
    string res = ChaoXingPage.TryClickPlay(Host, CaptureMode, InputMode);
    Log("保活：" + res);
   } else if (step == KeepAliveStep.Alert) {
    if (TaskDoneTemplate()) { EnterQuizPhase(r, "保活阶梯用完，用示范模板认出「任务点已完成」"); return; }
    StopLimit(r, "保活阶梯", "视频长时间没有进度，保活阶梯已用完，已停下");   // 6.0.0：不再空转
   }
  }

  // 「任务点已完成」之后：要进下一节，得先点「章节测验」标签 → 进测验页（只过路，不做题）
  void EnterQuizPage(DateTime now, StudyTick r) {
   r.State = "学习页 · 进「章节测验」页";
   if (ChaoXingPage.QuizEvidence(Host) >= 2) {
    Phase = VideoPhase.FindingNextOnQuizPage; quizTabWaited = false; nextSearchTicks = 0;
    Log("已进入「章节测验」页（过路，不做题）→ 去页面最下面找「下一节」");
    r.Step = "已进入「章节测验」页 → 找下一节";
    return;
   }
   if (lastQuizClick != DateTime.MinValue && FlowWait.Stage(lastQuizClick, now) <= FlowWait.Seconds.Length) {
    r.Step = "已点「章节测验」，等页面加载…（" + FlowWait.Text(lastQuizClick, now) + "）";
    return;
   }
   if (lastQuizClick != DateTime.MinValue) lastQuizClick = DateTime.MinValue;

   string qtab = ChaoXingPage.ClickTab(Host, true);
   if (qtab == "clicked") {
    lastQuizClick = now; quizTabWaited = true;
    Log("点「章节测验」标签（要进下一节，得先过测验页）→ 等页面加载…");
    r.Step = "已点「章节测验」，等页面加载…（第 1/" + FlowWait.Seconds.Length + " 级）";
    return;
   }
   if (qtab == "active" && !quizTabWaited) {
    quizTabWaited = true; lastQuizClick = now;
    r.Step = "「章节测验」标签已选中，等题目加载…（第 1/" + FlowWait.Seconds.Length + " 级）";
    return;
   }
   if (qtab.Length == 0) {
    if (ChaoXingPage.ClickText(Host, "章节测验")) { lastQuizClick = now; Log("点「章节测验」→ 等测验页打开"); r.Step = "已点「章节测验」，等页面打开…"; return; }
    if (CalShotAllowed()) {
     string calHow;
     if (CalibrationUse.Click(Host, ChaoXingPage.BgCaptureMode(Host, CaptureMode), InputMode, Calibration.RoleQuiz, out calHow)) {
      lastQuizClick = now; Log("点「章节测验」（" + calHow + "）→ 等测验页打开"); r.Step = "已点「章节测验」，等页面打开…"; return;
     }
    }
   }
   quizEnterTries++;
   if (quizEnterTries > 8) {
    if (!quizEnterNotified) {
     quizEnterNotified = true;
     NotifyLimit("进「章节测验」页", "「章节测验」入口已经试了 8 次（上限）还是没进去 → 改试「下一节」");
    }
    try { ChaoXingPage.ScrollNextIntoView(Host); } catch (Exception) { }
    string hit = ChaoXingPage.ClickNext(Host);
    if (hit.Length > 0) {
     nextConfirmClicks = 0; lastNextConfirmAt = DateTime.MinValue;
     lastNextClick = now; Phase = VideoPhase.WaitingNext;
     Log("没找到「章节测验」入口 → 直接点「下一节」→ " + hit);
     r.Step = "没有测验入口，已直接点「下一节」";
     return;
    }
    r.Step = "找不到「章节测验」入口，也找不到「下一节」…";
    return;
   }
   r.Step = "正在进入「章节测验」页（下一节的入口）…";
  }

  // 在测验页：往下滚 → 找「下一节」→ 点它（点完的确认弹窗由 Tick 顶部的 TryNextConfirm 处理）
  void FindNextOnQuizPage(DateTime now, StudyTick r) {
   r.State = "测验页 · 找下一节";
   nextSearchTicks++;
   if (nextSearchTicks > 60) {
    Log("页面现状：" + ChaoXingPage.Describe(Host));
    StopLimit(r, "测验页找下一节", "找了两分钟也没找到「下一节」——这一轮可能学完了");
    return;
   }
   try { ChaoXingPage.ScrollNextIntoView(Host); } catch (Exception) { }
   for (int i = 0; i < 8; i++) {
    string hit = ChaoXingPage.ClickNext(Host);
    if (hit.Length == 0 && CalShotAllowed()) { string nh; if (CalibrationUse.Click(Host, ChaoXingPage.BgCaptureMode(Host, CaptureMode), InputMode, Calibration.RoleNext, out nh)) hit = nh; }
    if (hit.Length > 0) {
     nextConfirmClicks = 0; lastNextConfirmAt = DateTime.MinValue;
     // 6.6.0-r：这里不再把 nextRetry 归零 —— 否则 WaitingNext 刚 +1，下一 tick 点「下一节」又清回 0，
     //          永远到不了 5，nextRetry>=5 的托盘通知就成了死代码。重试预算只在「页面真的到了/等待结束」时清。
     lastNextClick = now; nextSearchTicks = 0; quizTabWaited = false; tabTries = 0; videoScrolled = false;
     Phase = VideoPhase.WaitingNext;
     Log("点「下一节」→ " + hit);
     r.Step = "已点「下一节」→ 等下一个视频…";
     return;
    }
    if (ChaoXingPage.ScrollBy(Host, 500) <= 0) break;
   }
   r.Step = "在测验页最下面找「下一节」…（先往下滚）";
  }

  void WaitingNext(DateTime now, StudyTick r) {
   r.State = "学习页 · 等下一节加载";
   if (lastNextClick != DateTime.MinValue) {
    int st = FlowWait.Stage(lastNextClick, now);
    if (st <= FlowWait.Seconds.Length) {
     var vn = ChaoXingPage.ReadVideo(Host);
     if (!vn.HasVideo) {
      // 6.0.0：点了「下一节」等了 5 秒页面还没变化 → 重试（最多 3 次）
      if (st >= 3 && nextRetry < 5) {
       nextRetry++; lastNextClick = DateTime.MinValue; nextSearchTicks = 0; nextConfirmClicks = 0; lastNextConfirmAt = DateTime.MinValue;
       Phase = VideoPhase.FindingNextOnQuizPage;
       Log("点了「下一节」页面没变化，重试一次");
       r.Step = "页面没变化，重试点「下一节」";
       return;
      }
      if (st >= 3 && nextRetry >= 5 && !nextRetryNotified) {
       nextRetryNotified = true;
       NotifyLimit("等下一节加载", "连续 5 次点「下一节」页面都没变化（重试上限）→ 不再重试，等这次等待结束后回「找视频」重新找");
      }
      r.Step = "刚点了「下一节」，等新页面加载…（" + FlowWait.Text(lastNextClick, now) + "）";
      return;
     }
    }
    lastNextClick = DateTime.MinValue;
    nextConfirmClicks = 0; lastNextConfirmAt = DateTime.MinValue;
   }
   // 6.6.0-r：这一轮「等下一节」结束（新页面到了 / 等待超时）→ 重试预算归零，下一轮从头计。
   nextRetry = 0; nextRetryNotified = false;
   Phase = VideoPhase.SearchingVideo;
   scrollAttempts = 0; bottomHits = 0; videoScrolled = false; tabTries = 0;
   Log("新页面到了 → 回去找视频");
   r.Step = "新页面到了 → 回去找视频";
   SearchVideo(now, r);
  }
 }
}
