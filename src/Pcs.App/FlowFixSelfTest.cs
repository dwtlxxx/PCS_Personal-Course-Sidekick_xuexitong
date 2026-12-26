using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Text;

namespace Pcs {
 // 6.6.0 第 4/6/7 条自测：重试超限托盘通知 / 章节测验已完成直接下一节 / 借道次数用尽改点「章节测验」入口。
 // 自带脚本化假页面 PageSim（Program.cs 的 FakePage 是 sealed，且装不下「章节测验入口点了没反应」等新状态）。
 // 接 Program.SelfTest：checks += FlowFixSelfTest.Checks; failures += FlowFixSelfTest.Run(report);
 public static class FlowFixSelfTest {
  public const int Checks = 167;

  // 按被问到的 JS 关键字回答「页面现在是什么状态」的脚本化假页面（FakeHost.EvalHook 用）。
  sealed class PageSim {
   public bool Quiz;                    // 页面上有测验内容（QuizEvidence>=2）
   public bool TabEvidence;             // 6.6.0-r：只有「章节测验」标签被选中带来的 QuizEvidence(+2)，页面上没有题目
   public bool SubmitVisible = true;    // 可见「提交」按钮 → qsig==1；false → qsig==2
   public bool TaskDone;                // 「任务点已完成」——旧 TaskDone 语义：任意 frame 有完成标记（视频 frame 也算）
   public bool QuizTaskDone;            // 6.6.1：与 .TiMu 同一个文档（测验 frame 自己）的完成标记
   public bool NextAvailable;
   public bool NextConfirm;
   public bool ScrollBottom;
   public bool Video;                   // 有视频
   public string QuizTab = "clicked";   // ClickTab(true) 的返回：clicked / active / ""
   public bool TextEntry;               // ClickText("章节测验") 是否成功
   public int QuizTabCalls, TextEntryCalls, NextClicks, ScrollNextCalls, Scrolls;

   public string Answer(string js) {
   if (js.IndexOf("__pcsSubVis", StringComparison.Ordinal) >= 0) return (Quiz && SubmitVisible) ? "1" : "0";
   if (js.IndexOf("__pcsSubFrame", StringComparison.Ordinal) >= 0) return "0";
   // 6.6.1：QuizCompleted 只认与 .TiMu 同一个文档的完成标记（QuizTaskDone）；TaskDone 仍是任意 frame 的全局标记。
   if (js.IndexOf("__pcsFrameQuizDone", StringComparison.Ordinal) >= 0) return (Quiz && QuizTaskDone) ? "1" : "0";
   if (js.IndexOf("__pcsQuizDone", StringComparison.Ordinal) >= 0) return Quiz ? (QuizTaskDone ? "1" : "0") : "";
   if (js.IndexOf("__pcsQType", StringComparison.Ordinal) >= 0) return "";
    if (js.IndexOf("__nextConfirm", StringComparison.Ordinal) >= 0) return NextConfirm ? "下一节@5" : "";
    if (js.IndexOf("__scrollNext", StringComparison.Ordinal) >= 0) { ScrollNextCalls++; return NextAvailable ? "1" : "0"; }
    if (js.IndexOf("__quizVisible", StringComparison.Ordinal) >= 0) return Quiz ? "1" : "0";
    if (js.IndexOf("__quizReady", StringComparison.Ordinal) >= 0) return Quiz ? "1" : "0";
    if (js.IndexOf("__quizRect", StringComparison.Ordinal) >= 0) return Quiz ? "0,0,834,1115" : "";
    if (js.IndexOf("scrollingElement", StringComparison.Ordinal) >= 0) { Scrolls++; return ScrollBottom ? "0" : "600"; }
   if (js.IndexOf("questionList", StringComparison.Ordinal) >= 0) return Quiz ? "2" : (TabEvidence ? "2" : "0");
    if (js.IndexOf("__pcsVQ", StringComparison.Ordinal) >= 0) return "";
   if (js.IndexOf("__pcsSQ", StringComparison.Ordinal) >= 0) return "1";
   if (js.IndexOf("__pcsFrame", StringComparison.Ordinal) >= 0) return "0";
   // 6.6.1 高1「真的走一次 AskVision」用例：题目数 = 1；自动填写回读 = 第 1 题勾了 B。
   if (js.IndexOf("return String(n)", StringComparison.Ordinal) >= 0) return Quiz ? "1" : "0";
   if (js.IndexOf("checkedTokens", StringComparison.Ordinal) >= 0) return "{\"n\":1,\"filled\":1,\"parts\":[\"1:B\"],\"missing\":[],\"chk\":1,\"opts\":[\"B\"],\"sel\":[\"B\"],\"nums\":[\"1\"],\"jmaps\":[\"\"]}";
   if (js.IndexOf("任务点已完成", StringComparison.Ordinal) >= 0) return TaskDone ? "1" : "0";
    if (js.IndexOf("dct2", StringComparison.Ordinal) >= 0) { QuizTabCalls++; return QuizTab; }
    if (js.IndexOf("dct1", StringComparison.Ordinal) >= 0) return "active";
    if (js.IndexOf("章节测验", StringComparison.Ordinal) >= 0) { TextEntryCalls++; return TextEntry ? "1" : "0"; }
    if (js.IndexOf("right2", StringComparison.Ordinal) >= 0) { if (NextAvailable) { NextClicks++; return "selector:#right2"; } return ""; }
    if (js.IndexOf("下一节", StringComparison.Ordinal) >= 0) return "0";
    if (js.IndexOf("verifyCodeWin", StringComparison.Ordinal) >= 0) return "0";
    if (js.IndexOf("confirmSubWin", StringComparison.Ordinal) >= 0) return "";
    if (js.IndexOf("v.play", StringComparison.Ordinal) >= 0) return "ok";
    if (js.IndexOf("querySelector('video')", StringComparison.Ordinal) >= 0) return Video ? "[{\"t\":10,\"d\":600,\"p\":true,\"e\":false,\"r\":4}]" : "[]";
    return "";
   }
  }

  sealed class QSim {
   public readonly FakeHost Host = new FakeHost();
   public readonly PageSim Page = new PageSim();
   public readonly QuizFlow Flow = new QuizFlow();
   public readonly List<string> Titles = new List<string>();
   public readonly List<string> Texts = new List<string>();
   public readonly StringBuilder Log = new StringBuilder();
   public readonly DateTime T0 = new DateTime(2026, 1, 1, 12, 0, 0);
   public QSim() {
    Host.Connected = true;
    Host.EvalHook = Page.Answer;
    Flow.Host = Host;
    Flow.CaptureMode = Options.CaptureModes[0];
    Flow.InputMode = Options.InputModes[0];
    Flow.Log = delegate(string line) { Log.AppendLine(line); };
    Flow.Notify = delegate(string title, string text) { Titles.Add(title); Texts.Add(text); };
   }
   public StudyTick At(int sec) { return Flow.Tick(T0.AddSeconds(sec)); }
  }

  sealed class VSim {
   public readonly FakeHost Host = new FakeHost();
   public readonly PageSim Page = new PageSim();
   public readonly VideoFlow Flow = new VideoFlow();
   public readonly List<string> Titles = new List<string>();
   public readonly List<string> Texts = new List<string>();
   public readonly StringBuilder Log = new StringBuilder();
   public readonly DateTime T0 = new DateTime(2026, 1, 1, 12, 0, 0);
   public VSim() {
    Host.Connected = true;
    Host.EvalHook = Page.Answer;
    Flow.Host = Host;
    Flow.CaptureMode = Options.CaptureModes[0];
    Flow.InputMode = Options.InputModes[0];
    Flow.Log = delegate(string line) { Log.AppendLine(line); };
    Flow.Notify = delegate(string title, string text) { Titles.Add(title); Texts.Add(text); };
   }
   public StudyTick At(int sec) { return Flow.Tick(T0.AddSeconds(sec)); }
  }

  static void Expect(StringBuilder report, ref int failures, bool cond, string msg) {
   if (cond) return;
   report.AppendLine("FAIL 6.6.0 " + msg);
   failures++;
  }

  static void SetPrivate(object o, string name, object value) {
   FieldInfo f = o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
   if (f != null) f.SetValue(o, value);
  }

  static int CountOf(string hay, string needle) {
   int n = 0, p = 0;
   while ((p = hay.IndexOf(needle, p, StringComparison.Ordinal)) >= 0) { n++; p += needle.Length; }
   return n;
  }

  public static int Run(StringBuilder report) {
   int failures = 0;

   // ================= 第 4 条：重试到上限 → 托盘气泡（用注入的 Notify 捕获） ===================

   // Q1) QuizFlow：下一节确认弹窗连点 3 次还不消失 → 第 7 秒 Stop + 只通知一次，标题说清是哪一处，正文=StopReason。
   {
    var s = new QSim();
    s.Page.Quiz = false; s.Page.NextAvailable = true; s.Page.NextConfirm = true; s.Page.QuizTab = "";
    s.Flow.QuizFinished();
    StudyTick last = null; int stopAt = -1;
    for (int sec = 0; sec <= 12; sec++) { last = s.At(sec); if (last.Stop) { stopAt = sec; break; } }
    Expect(report, ref failures, last != null && last.Stop, "quiz next-confirm limit must Stop");
    Expect(report, ref failures, stopAt == 7, "quiz next-confirm stop tick should be 7, got " + stopAt);
    Expect(report, ref failures, s.Titles.Count == 1, "quiz next-confirm limit must notify exactly once, got " + s.Titles.Count);
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0] == "重试超限：「下一节」确认弹窗", "quiz next-confirm notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && s.Texts[0].IndexOf("确认弹窗连续点了 3 次") >= 0 && s.Texts[0].IndexOf("已停下") >= 0, "quiz next-confirm notify text should carry original StopReason");
    Expect(report, ref failures, s.Texts.Count == 1 && last != null && s.Texts[0] == last.StopReason, "quiz next-confirm notify text should equal StopReason");
   }

   // Q2) QuizFlow：找下一节 60 tick 上限 → Stop + 通知「找下一节」。
   {
    var s = new QSim();
    s.Page.Quiz = false; s.Page.NextAvailable = false; s.Page.NextConfirm = false; s.Page.ScrollBottom = true; s.Page.QuizTab = "";
    s.Flow.QuizFinished();
    StudyTick last = null; int stopAt = -1;
    for (int sec = 0; sec <= 80; sec++) { last = s.At(sec); if (last.Stop) { stopAt = sec; break; } }
    Expect(report, ref failures, last != null && last.Stop, "quiz FindNext search limit must Stop");
    Expect(report, ref failures, stopAt == 60, "quiz FindNext search stop tick should be 60, got " + stopAt);
    Expect(report, ref failures, s.Titles.Count == 1, "quiz FindNext search limit must notify exactly once, got " + s.Titles.Count);
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0] == "重试超限：找下一节", "quiz FindNext notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && s.Texts[0].IndexOf("找了两分钟也没找到「下一节」") >= 0, "quiz FindNext notify text should carry original reason");
   }

   // Q3) 其余停点共用 StopLimit：视觉双校验超限 / 重新截图作答重试超限（反射直接调私有处理函数，验证出口统一）。
   {
    var s = new QSim();
    SetPrivate(s.Flow, "visualRetries", 2);
    var tick = new StudyTick();
    typeof(QuizFlow).GetMethod("HandleVisualFailure", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(s.Flow, new object[] { "测试差异", tick });
    Expect(report, ref failures, tick.Stop, "visual retry limit must Stop");
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0] == "重试超限：代码+图像双校验", "visual retry limit notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && s.Texts[0].IndexOf("连续 3 次没通过") >= 0, "visual retry limit notify should carry StopReason");
   }
   {
    var s = new QSim();
    SetPrivate(s.Flow, "askRetries", 3);
    var tick = new StudyTick();
    typeof(QuizFlow).GetMethod("RetryQuiz", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(s.Flow, new object[] { "没勾上题", tick });
    Expect(report, ref failures, tick.Stop, "ask retry limit must Stop");
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0] == "重试超限：重新截图作答", "ask retry limit notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && s.Texts[0].IndexOf("重试 3 次也没成功") >= 0, "ask retry limit notify should carry StopReason");
   }

   // ================= 第 6 条：章节测验已完成 → 直接下一节（QuizFinished → FindNext 那套） ================

   // C1) 可作答测验页(qsig==1) + 测验 frame 自己的完成标记 → 不进 QuizPage、不答题 → WaitingNext；下一 tick 走「点下一节 → ViaVideo」。
   {
    var s = new QSim();
    s.Page.Quiz = true; s.Page.TaskDone = true; s.Page.QuizTaskDone = true; s.Page.SubmitVisible = true; s.Page.NextAvailable = true;
    StudyTick t0 = s.At(0);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.WaitingNext, "done quiz (qsig==1) should go to WaitingNext, got " + s.Flow.Phase);
    Expect(report, ref failures, t0.Step.IndexOf("章节测验已完成") >= 0, "done quiz step should say 章节测验已完成: " + t0.Step);
    Expect(report, ref failures, s.Log.ToString().IndexOf("发现章节测验已完成") >= 0, "done quiz skip should be logged");
    s.At(1);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.ViaVideo, "done quiz should then click 下一节 → ViaVideo, got " + s.Flow.Phase);
    Expect(report, ref failures, s.Log.ToString().IndexOf("点「下一节」→ ") >= 0, "done quiz should reuse the 答完了→找下一节 click path");
    Expect(report, ref failures, s.Page.NextClicks == 1, "done quiz should click 下一节 exactly once, got " + s.Page.NextClicks);
   }

   // C2) 查看答案/成绩页(qsig==2，无可见提交按钮) + 测验 frame 自己的完成标记 → 也算已完成 → WaitingNext。
   {
    var s = new QSim();
    s.Page.Quiz = true; s.Page.SubmitVisible = false; s.Page.TaskDone = true; s.Page.QuizTaskDone = true;
    StudyTick t0 = s.At(0);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.WaitingNext, "done quiz (qsig==2) should go to WaitingNext, got " + s.Flow.Phase);
    Expect(report, ref failures, t0.Step.IndexOf("章节测验已完成") >= 0, "done quiz (qsig==2) step should say 章节测验已完成: " + t0.Step);
    Expect(report, ref failures, s.Log.ToString().IndexOf("发现章节测验已完成") >= 0, "done quiz (qsig==2) skip should be logged");
   }

   // C3) 反例：只有 TaskDone（视频任务点完成）、页面上没有测验证据(qsig==0) → 不能误判测验已完成。
   {
    var s = new QSim();
    s.Page.Quiz = false; s.Page.TaskDone = true; s.Page.QuizTab = "clicked";
    StudyTick t0 = s.At(0);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.FindingQuiz, "TaskDone without quiz evidence must not finish quiz, got " + s.Flow.Phase);
    Expect(report, ref failures, s.Log.ToString().IndexOf("发现章节测验已完成") < 0, "TaskDone without quiz evidence must not log quiz done");
    Expect(report, ref failures, t0.Step.IndexOf("已点「章节测验」") >= 0, "TaskDone without quiz evidence should continue normal 找章节测验: " + t0.Step);
   }

   // C4) 进了 QuizPage 还没答题时 TaskDone 变真 → HandleQuizPage 也认，直接 WaitingNext。
   {
    var s = new QSim();
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = false; s.Page.QuizTab = "active";
    s.At(0);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.QuizPage, "fresh quiz should enter QuizPage, got " + s.Flow.Phase);
    s.Page.TaskDone = true; s.Page.QuizTaskDone = true;
    StudyTick t1 = s.At(1);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.WaitingNext, "TaskDone appearing on QuizPage should finish quiz, got " + s.Flow.Phase);
    Expect(report, ref failures, s.Log.ToString().IndexOf("发现章节测验已完成") >= 0, "HandleQuizPage done check should be logged");
    Expect(report, ref failures, t1.Step.IndexOf("章节测验已完成") >= 0, "HandleQuizPage done step should say 章节测验已完成: " + t1.Step);
   }

   // C5) FindNext 的「还在测验页」分支：TaskDone → 已完成 → 直接走找下一节；没有 TaskDone 仍保留原「还在测验页」提示。
   {
    var s = new QSim();
    s.Flow.Phase = QuizPhase.WaitingNext; s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = true; s.Page.QuizTaskDone = true;
    StudyTick t = s.At(0);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.WaitingNext, "FindNext done-quiz keeps WaitingNext");
    Expect(report, ref failures, s.Log.ToString().IndexOf("发现章节测验已完成") >= 0, "FindNext 还在测验页 + TaskDone should finish quiz");
    Expect(report, ref failures, t.Step.IndexOf("章节测验已完成") >= 0, "FindNext done step: " + t.Step);
    var s2 = new QSim();
    s2.Flow.Phase = QuizPhase.WaitingNext; s2.Page.Quiz = true; s2.Page.SubmitVisible = true; s2.Page.TaskDone = false;
    StudyTick t2 = s2.At(0);
    Expect(report, ref failures, t2.Step.IndexOf("还在测验页") >= 0, "FindNext without TaskDone keeps 还在测验页: " + t2.Step);
    Expect(report, ref failures, s2.Log.ToString().IndexOf("发现章节测验已完成") < 0, "FindNext without TaskDone must not finish quiz");
   }

   // ================= 第 7 条：借道次数用尽 → 改点「章节测验」入口；找不到 → 通知 + 停 ==================

   // F1) ViaVideo 的 nextFindClicks 用尽（正常走完整循环，跑到「累计点了 5 次」）→ 不是 Stop，而是点「章节测验」标签 → 下一 tick 进 QuizPage。
   {
    var s = new QSim();
    s.Flow.Phase = QuizPhase.ViaVideo; s.Page.Quiz = false; s.Page.NextAvailable = true; s.Page.QuizTab = "clicked";
    StudyTick last = null; int fb = -1;
    for (int sec = 0; sec <= 500; sec++) { last = s.At(sec); if (s.Log.ToString().IndexOf("借道次数用尽") >= 0) { fb = sec; break; } if (last.Stop) break; }
    Expect(report, ref failures, fb >= 0 && last != null && !last.Stop, "ViaVideo exhaustion should fall back to clicking 章节测验 (not Stop), fb=" + fb);
    Expect(report, ref failures, s.Log.ToString().IndexOf("借道兜底：已点「章节测验」入口") >= 0, "fallback should log clicking 章节测验 entry");
    Expect(report, ref failures, s.Page.QuizTabCalls >= 1, "fallback should call ClickTab(true), calls=" + s.Page.QuizTabCalls);
    Expect(report, ref failures, s.Titles.Count == 0, "successful fallback must not notify, got " + s.Titles.Count);
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = false; s.Page.QuizTab = "active";
    s.At(fb + 1);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.QuizPage, "after fallback click, quiz page should be entered, got " + s.Flow.Phase);
   }

   // F2) ViaVideo 同款兜底：ClickTab 找不到入口 → 改用 ClickText("章节测验") 文字入口 → 成功。
   {
    var s = new QSim();
    s.Flow.Phase = QuizPhase.ViaVideo; s.Page.Quiz = false; s.Page.NextAvailable = true; s.Page.QuizTab = ""; s.Page.TextEntry = true;
    StudyTick last = null; int fb = -1;
    for (int sec = 0; sec <= 500; sec++) { last = s.At(sec); if (s.Log.ToString().IndexOf("借道次数用尽") >= 0) { fb = sec; break; } if (last.Stop) break; }
    Expect(report, ref failures, fb >= 0 && last != null && !last.Stop, "ViaVideo fallback should use text entry when ClickTab misses, fb=" + fb);
    Expect(report, ref failures, s.Log.ToString().IndexOf("文字入口") >= 0, "text-entry fallback should be logged");
    Expect(report, ref failures, s.Page.TextEntryCalls >= 1, "ClickText(章节测验) should be tried, calls=" + s.Page.TextEntryCalls);
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.QuizTab = "active";
    s.At(fb + 1);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.QuizPage, "text-entry fallback should reach QuizPage, got " + s.Flow.Phase);
    Expect(report, ref failures, s.Titles.Count == 0, "successful text-entry fallback must not notify");
   }

   // F3) 找不到任何「章节测验」入口 → 托盘气泡（标题点名「找不到「章节测验」入口」）+ Stop，StopReason 带原超限原因。
   {
    var s = new QSim();
    s.Flow.Phase = QuizPhase.ViaVideo; s.Page.Quiz = false; s.Page.NextAvailable = true; s.Page.QuizTab = ""; s.Page.TextEntry = false;
    StudyTick last = null;
    for (int sec = 0; sec <= 500; sec++) { last = s.At(sec); if (last.Stop) break; }
    Expect(report, ref failures, last != null && last.Stop, "no quiz entry fallback must Stop");
    Expect(report, ref failures, s.Titles.Count == 1, "no quiz entry fallback must notify once, got " + s.Titles.Count);
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0].IndexOf("重试超限") >= 0 && s.Titles[0].IndexOf("找不到「章节测验」入口") >= 0, "no-entry notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && s.Texts[0].IndexOf("「下一节」累计点了 5 次") >= 0 && s.Texts[0].IndexOf("已停下") >= 0, "no-entry notify text should carry 超限原因: " + (s.Texts.Count > 0 ? s.Texts[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && last != null && s.Texts[0] == last.StopReason, "no-entry notify text should equal StopReason");
   }

   // F4) 兜底点过「章节测验」一次后页面仍没到测验页 → 6.6.0-r 起 nextFindClicks 已清零，会继续点「下一节」走完一轮
   //     直到再次到上限 → 不再兜底 → 以「重试超限」通知 + Stop（入口只点过 1 次）。
   {
    var s = new QSim();
    s.Flow.Phase = QuizPhase.ViaVideo; s.Page.Quiz = false; s.Page.NextAvailable = true; s.Page.QuizTab = "clicked";
    StudyTick last = null; int fb = -1;
    for (int sec = 0; sec <= 500; sec++) { last = s.At(sec); if (s.Log.ToString().IndexOf("借道次数用尽") >= 0) { fb = sec; break; } if (last.Stop) break; }
    s.Page.QuizTab = "active";   // 点过了，标签已选中，但测验页一直没加载出来
    bool stopped = false;
    // 6.6.0-r：清洗 nextFindClicks 后要再走一轮「下一节」（每次等 35s）才会再撞上限 → 给足 tick 预算。
    for (int sec = fb + 1; sec <= fb + 300; sec++) { last = s.At(sec); if (last.Stop) { stopped = true; break; } }
    Expect(report, ref failures, fb >= 0 && stopped, "fallback-stall: should eventually Stop, fb=" + fb + " stopped=" + stopped);
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0].IndexOf("重试超限") == 0, "fallback-stall notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, CountOf(s.Log.ToString(), "改识别「章节测验」入口") == 1, "fallback-stall: quiz-entry fallback must be attempted exactly once, got " + CountOf(s.Log.ToString(), "改识别「章节测验」入口"));
   }

   // F4b) 一次性守卫（viaEntryFallbackTried 已置位）：借道再到上限 → 不再点入口，直接「重试超限：借道次数用尽」+ Stop。
   {
    var s = new QSim();
    s.Flow.Phase = QuizPhase.ViaVideo; s.Page.Quiz = false; s.Page.NextAvailable = false;
    SetPrivate(s.Flow, "viaEntryFallbackTried", true);
    SetPrivate(s.Flow, "nextFindClicks", 5);
    StudyTick t = s.At(0);
    Expect(report, ref failures, t.Stop, "guard: exhaustion after a prior fallback must Stop");
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0] == "重试超限：借道次数用尽", "guard notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && s.Texts[0].IndexOf("已经试过「章节测验」入口兜底还是没到") >= 0, "guard notify text: " + (s.Texts.Count > 0 ? s.Texts[0] : ""));
    Expect(report, ref failures, s.Page.QuizTabCalls == 0, "guard: must not click 章节测验 entry again, calls=" + s.Page.QuizTabCalls);
   }

   // F5) FindQuiz 的 nextRetry==5（借道 5 次都没等到新测验页）也走兜底：点「章节测验」→ 下一 tick 进 QuizPage。
   {
    var s = new QSim();
    s.Flow.Phase = QuizPhase.FindingQuiz; s.Page.Quiz = false; s.Page.QuizTab = "clicked";
    SetPrivate(s.Flow, "lastNextClick", s.T0);
    SetPrivate(s.Flow, "nextRetry", 5);
    s.At(40);
    Expect(report, ref failures, s.Log.ToString().IndexOf("连续 5 次点「下一节」都没等到新的测验页") >= 0, "FindQuiz nextRetry exhaustion should enter fallback");
    Expect(report, ref failures, s.Log.ToString().IndexOf("借道兜底：已点「章节测验」入口") >= 0, "FindQuiz nextRetry fallback should click 章节测验");
    Expect(report, ref failures, s.Titles.Count == 0, "FindQuiz nextRetry fallback success must not notify");
    s.Page.Quiz = true; s.Page.SubmitVisible = true;
    s.At(41);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.QuizPage, "FindQuiz nextRetry fallback should reach QuizPage, got " + s.Flow.Phase);
    Expect(report, ref failures, s.Page.QuizTabCalls >= 1, "FindQuiz nextRetry fallback should call ClickTab(true)");
   }

   // ================= VideoFlow：确认弹窗上限 / 找下一节上限 / 入口重试 / nextRetry / 找视频 / 保活 ==================

   // V1) VideoFlow：下一节确认弹窗 3 次上限 → Stop + 通知（和第 6.5.2 的冷却守卫兼容）。
   {
    var s = new VSim();
    s.Page.Video = true; s.Page.Quiz = false;
    s.At(0);
    Expect(report, ref failures, s.Flow.Phase == VideoPhase.Watching, "video flow should start Watching, got " + s.Flow.Phase);
    s.Page.TaskDone = true; s.At(1);
    Expect(report, ref failures, s.Flow.Phase == VideoPhase.EnteringQuizPage, "video flow TaskDone → EnteringQuizPage, got " + s.Flow.Phase);
    s.At(2);   // 点「章节测验」标签 → clicked
    Expect(report, ref failures, s.Flow.Phase == VideoPhase.EnteringQuizPage, "after tab click stays EnteringQuizPage, got " + s.Flow.Phase);
    s.Page.Quiz = true; s.Page.TaskDone = false; s.Page.NextAvailable = true; s.Page.NextConfirm = true;
    s.At(3);
    Expect(report, ref failures, s.Flow.Phase == VideoPhase.FindingNextOnQuizPage, "video flow on quiz page → FindingNextOnQuizPage, got " + s.Flow.Phase);
    StudyTick last = null; int stopAt = -1;
    for (int sec = 4; sec <= 20; sec++) { last = s.At(sec); if (last.Stop) { stopAt = sec; break; } }
    Expect(report, ref failures, last != null && last.Stop, "video next-confirm limit must Stop");
    Expect(report, ref failures, stopAt == 11, "video next-confirm stop tick should be 11, got " + stopAt);
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0] == "重试超限：「下一节」确认弹窗", "video next-confirm notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && s.Texts[0].IndexOf("确认弹窗连续点了 3 次") >= 0, "video next-confirm notify text should carry StopReason");
    Expect(report, ref failures, s.Texts.Count == 1 && last != null && s.Texts[0] == last.StopReason, "video next-confirm notify text should equal StopReason");
   }

   // V2) VideoFlow：测验页找下一节 60 tick 上限 → Stop + 通知。
   {
    var s = new VSim();
    s.Page.Video = true; s.Page.Quiz = false;
    s.At(0); s.Page.TaskDone = true; s.At(1); s.At(2);
    s.Page.Quiz = true; s.Page.TaskDone = false; s.Page.NextAvailable = false; s.Page.NextConfirm = false; s.Page.ScrollBottom = true;
    s.At(3);
    Expect(report, ref failures, s.Flow.Phase == VideoPhase.FindingNextOnQuizPage, "video FindNextOnQuizPage expected, got " + s.Flow.Phase);
    StudyTick last = null; int stopAt = -1;
    for (int sec = 4; sec <= 80; sec++) { last = s.At(sec); if (last.Stop) { stopAt = sec; break; } }
    Expect(report, ref failures, last != null && last.Stop, "video FindNextOnQuizPage search limit must Stop");
    Expect(report, ref failures, stopAt == 64, "video FindNextOnQuizPage stop tick should be 64, got " + stopAt);
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0] == "重试超限：测验页找下一节", "video FindNextOnQuizPage notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && s.Texts[0].IndexOf("找了两分钟也没找到「下一节」") >= 0, "video FindNextOnQuizPage notify text should carry reason");
   }

   // V3) VideoFlow：EnterQuizPage 的 quizEnterTries>8 到了上限 → 不 Stop，但托盘通知一次（不刷屏）。
   {
    var s = new VSim();
    s.Page.Video = true; s.Page.Quiz = false; s.Page.QuizTab = ""; s.Page.TextEntry = false; s.Page.NextAvailable = false; s.Page.ScrollBottom = true;
    s.At(0); s.Page.TaskDone = true; s.At(1);
    StudyTick last = null;
    for (int sec = 2; sec <= 30; sec++) last = s.At(sec);
    Expect(report, ref failures, s.Flow.Phase == VideoPhase.EnteringQuizPage, "EnterQuizPage exhausted should stay EnteringQuizPage, got " + s.Flow.Phase);
    Expect(report, ref failures, s.Titles.Count == 1, "quizEnterTries>8 should notify exactly once, got " + s.Titles.Count);
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0] == "重试超限：进「章节测验」页", "EnterQuizPage notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && s.Texts[0].IndexOf("8 次") >= 0, "EnterQuizPage notify text should mention 8 次: " + (s.Texts.Count > 0 ? s.Texts[0] : ""));
   }

   // V4) VideoFlow：WaitingNext 的 nextRetry 真能沿真实路径数到 5（不再用反射置 5）→ 通知一次（不是 Stop）→
   //     等待结束后回 SearchingVideo，重试预算归零。
   {
    var s = new VSim();
    s.Page.Video = false; s.Page.Quiz = false; s.Page.ScrollBottom = true; s.Page.NextAvailable = true;
    s.Flow.Phase = VideoPhase.FindingNextOnQuizPage;   // 真实起点：测验页找到「下一节」→ 点它 → 等不到视频 → 重试 …
    StudyTick last = null; int notifyAt = -1; int searchAt = -1;
    for (int sec = 0; sec <= 120; sec++) {
     last = s.At(sec);
     if (notifyAt < 0 && s.Titles.Count > 0) notifyAt = sec;
     if (s.Flow.Phase == VideoPhase.SearchingVideo) { searchAt = sec; break; }
    }
    Expect(report, ref failures, notifyAt >= 0, "real WaitingNext path should reach nextRetry>=5 notify");
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0] == "重试超限：等下一节加载", "WaitingNext notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && s.Texts[0].IndexOf("连续 5 次点「下一节」") >= 0, "WaitingNext notify text should say 连续 5 次: " + (s.Texts.Count > 0 ? s.Texts[0] : ""));
    Expect(report, ref failures, last != null && !last.Stop, "WaitingNext exhaustion is a notify, not Stop");
    Expect(report, ref failures, s.Page.NextClicks == 6, "real path should retry 下一节 5 more times (1 initial + 5 retries = 6 clicks) before the limit, got " + s.Page.NextClicks);
    Expect(report, ref failures, searchAt >= 0 && s.Flow.Phase == VideoPhase.SearchingVideo, "after wait ends should fall to SearchingVideo, got " + s.Flow.Phase);
    Expect(report, ref failures, s.Titles.Count == 1, "WaitingNext exhaustion must notify only once (no spam)");
   }

   // V5) VideoFlow：找视频滚到底 5 次上限 → Stop + 通知。
   {
    var s = new VSim();
    s.Page.Video = false; s.Page.Quiz = false; s.Page.ScrollBottom = true;
    StudyTick last = null; int stopAt = -1;
    for (int sec = 0; sec <= 10; sec++) { last = s.At(sec); if (last.Stop) { stopAt = sec; break; } }
    Expect(report, ref failures, last != null && last.Stop, "video search bottomHits limit must Stop");
    Expect(report, ref failures, stopAt == 4, "video search stop tick should be 4, got " + stopAt);
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0] == "重试超限：找视频", "video search notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && s.Texts[0].IndexOf("滚到底了") >= 0, "video search notify text should carry reason");
    Expect(report, ref failures, s.Texts.Count == 1 && last != null && s.Texts[0] == last.StopReason, "video search notify text should equal StopReason");
   }

   // V6) VideoFlow：保活阶梯用完（Alert）→ Stop + 通知。
   {
    var s = new VSim();
    s.Page.Video = true; s.Page.Quiz = false;
    s.At(0);
    s.At(1); s.At(8); s.At(15);
    StudyTick last = s.At(22);
    Expect(report, ref failures, last != null && last.Stop, "keepalive ladder Alert must Stop");
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0] == "重试超限：保活阶梯", "keepalive notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
    Expect(report, ref failures, s.Texts.Count == 1 && s.Texts[0].IndexOf("保活阶梯已用完") >= 0, "keepalive notify text should carry reason");
    Expect(report, ref failures, s.Titles.Count == 1 && last != null && s.Texts[0] == last.StopReason, "keepalive notify text should equal StopReason");
   }

   // ================= 6.6.0-r 复盘 高1：网页 AI「到上限」异常 → QuizFlow 直接停，不再 askRetries 重试 =================
   {
    var s = new QSim();
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = false; s.Page.QuizTab = "active";
    int calls = 0;
    string boom = "网页 AI 已 4 次拒绝回答，先停下，请手动处理后再继续";
    s.Flow.AskAi = delegate(Bitmap b) { calls++; throw new WebQuizStoppedException(boom); };
    s.At(0);
    StudyTick last = null; int stopAt = -1;
    for (int sec = 1; sec <= 12; sec++) {
     last = s.At(sec);
     System.Threading.Thread.Sleep(15);
     if (last.Stop) { stopAt = sec; break; }
    }
    Expect(report, ref failures, last != null && last.Stop, "fatal web-quiz exception must Stop, stopAt=" + stopAt);
    Expect(report, ref failures, last != null && last.StopReason == boom, "fatal stop reason should carry the web-quiz message: " + (last == null ? "" : last.StopReason));
    Expect(report, ref failures, last != null && last.Step == last.StopReason, "fatal stop step should equal StopReason");
    Expect(report, ref failures, calls == 1, "fatal web-quiz exception must not be retried by askRetries, calls=" + calls);
    Expect(report, ref failures, s.Log.ToString().IndexOf("重试一次") < 0, "fatal web-quiz exception must not log/perform askRetries retry");
    Expect(report, ref failures, s.Log.ToString().IndexOf("直接停下等用户") >= 0, "fatal web-quiz stop should be logged");
    Expect(report, ref failures, s.Titles.Count == 0, "QuizFlow must not duplicate the tray notify (WebQuizSession already did), got " + s.Titles.Count);
   }

   // 高1 对照：普通异常（网络超时等）仍走 askRetries 重试一次，不能被误当「到上限」。
   {
    var s = new QSim();
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = false; s.Page.QuizTab = "active";
    int calls = 0;
    s.Flow.AskAi = delegate(Bitmap b) { calls++; throw new InvalidOperationException("网络超时"); };
    s.At(0);
    bool retry = false; StudyTick last = null;
    for (int sec = 1; sec <= 12; sec++) {
     last = s.At(sec);
     System.Threading.Thread.Sleep(15);
     if (s.Log.ToString().IndexOf("AI 答题失败，重试一次") >= 0) { retry = true; break; }
     if (last.Stop) break;
    }
    Expect(report, ref failures, retry && last != null && !last.Stop, "ordinary ask exception should still use askRetries retry");
    Expect(report, ref failures, calls >= 1, "ordinary ask exception should have called AskAi");
   }

   // 高1 视觉路径：AskVision 抛出到上限异常（askKind=1）→ 也直接 Stop，不再走 visualRetries 重试。
   {
    var s = new QSim();
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = false; s.Page.QuizTab = "active";
    s.At(0);
    SetPrivate(s.Flow, "askDone", true);
    SetPrivate(s.Flow, "askKind", 1);
    SetPrivate(s.Flow, "askError", "网页 AI 已 4 次拒绝回答，先停下，请手动处理后再继续");
    SetPrivate(s.Flow, "askFatal", true);
    StudyTick t = s.At(1);
    Expect(report, ref failures, t.Stop, "fatal web-quiz exception on the visual path must also Stop");
    Expect(report, ref failures, s.Log.ToString().IndexOf("直接停下等用户") >= 0, "fatal visual-path stop should be logged");
   }


   // 高1 视觉路径（6.6.1 补）：不再反射置 askFatal，真的走完 AskAi → 自动勾选 → BeginVisualReview → AskVision →
   //   AskVision 抛 WebQuizStoppedException → askFatal → 直接 Stop（不再走 visualRetries / 图像识别填写）。
   {
    var s = new QSim();
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.QuizTaskDone = false; s.Page.QuizTab = "active";
    int aiCalls = 0, visionCalls = 0;
    string boom = "网页 AI 已 4 次拒绝回答，先停下，请手动处理后再继续";
    s.Flow.AskAi = delegate(Bitmap b) { aiCalls++; return "1|B"; };
    s.Flow.AskVision = delegate(Bitmap b, string prompt) { visionCalls++; throw new WebQuizStoppedException(boom); };
    StudyTick last = null; int stopAt = -1;
    for (int sec = 0; sec <= 30; sec++) {
     last = s.At(sec);
     System.Threading.Thread.Sleep(20);
     if (last.Stop) { stopAt = sec; break; }
    }
    Expect(report, ref failures, last != null && last.Stop, "real AskVision path must Stop when the visual channel hits the web-AI limit, stopAt=" + stopAt);
    Expect(report, ref failures, last != null && last.StopReason == boom, "real AskVision stop reason should carry the web-quiz message: " + (last == null ? "" : last.StopReason));
    Expect(report, ref failures, aiCalls == 1, "real AskVision path should finish one AskAi round, aiCalls=" + aiCalls);
    Expect(report, ref failures, visionCalls == 1, "real AskVision path should really call AskVision once, visionCalls=" + visionCalls);
    Expect(report, ref failures, s.Log.ToString().IndexOf("开始图像识别复核") >= 0, "real AskVision path should reach BeginVisualReview");
    Expect(report, ref failures, s.Log.ToString().IndexOf("直接停下等用户") >= 0, "real AskVision fatal stop should be logged");
    Expect(report, ref failures, s.Log.ToString().IndexOf("视觉双校验没通过") < 0, "fatal AskVision exception must not look like a visual mismatch retry");
    Expect(report, ref failures, s.Log.ToString().IndexOf("图像识别填写") < 0, "fatal AskVision exception must not trigger visual-fill retries");
   }

   // 高1 异常可识别：WebQuizStoppedException 仍是 InvalidOperationException；IsStopException 认自己/内层，不认普通异常。
   {
    Expect(report, ref failures, new WebQuizStoppedException("x") is InvalidOperationException, "WebQuizStoppedException should derive from InvalidOperationException");
    Expect(report, ref failures, WebQuizSession.IsStopException(new WebQuizStoppedException("x")), "IsStopException must recognize WebQuizStoppedException");
    Expect(report, ref failures, WebQuizSession.IsStopException(new Exception("wrap", new WebQuizStoppedException("x"))), "IsStopException must unwrap inner WebQuizStoppedException");
    Expect(report, ref failures, !WebQuizSession.IsStopException(new InvalidOperationException("ordinary")), "IsStopException must not treat ordinary InvalidOperationException as fatal");
   }

   // ================= 6.6.0-r 复盘 高2：只有「确实是已加载的章节测验页」才认 TaskDone 已完成 =================

   // D1) 仅「章节测验」标签选中带来 QuizEvidence=2（页面没有题目 / QuizReady=false）+ 旧 TaskDone → 不能算测验已完成。
   {
    var s = new QSim();
    s.Page.Quiz = false; s.Page.TabEvidence = true; s.Page.TaskDone = true; s.Page.QuizTab = "clicked";
    StudyTick t0 = s.At(0);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.FindingQuiz, "tab-only evidence + TaskDone must not finish quiz, got " + s.Flow.Phase);
    Expect(report, ref failures, s.Log.ToString().IndexOf("发现章节测验已完成") < 0, "tab-only evidence + TaskDone must not log quiz done");
    Expect(report, ref failures, s.Log.ToString().IndexOf("没有可见的「提交」按钮") >= 0, "tab-only evidence (qsig==2) should still be treated as not-ready quiz");
    Expect(report, ref failures, t0.Step.IndexOf("已点「章节测验」") >= 0, "tab-only evidence should continue the normal 找章节测验 flow: " + t0.Step);
   }

   // D2) 刚点「下一节」还在等加载：旧视频 TaskDone + 标签证据（qsig==2，QuizReady=false）→ 不能马上判已完成，应继续等。
   {
    var s = new QSim();
    s.Page.Quiz = false; s.Page.TabEvidence = true; s.Page.TaskDone = true; s.Page.QuizTab = "active"; s.Page.NextAvailable = true;
    SetPrivate(s.Flow, "lastNextClick", s.T0);
    StudyTick t1 = s.At(1);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.FindingQuiz, "loading wait must not finish quiz on stale TaskDone, got " + s.Flow.Phase);
    Expect(report, ref failures, s.Log.ToString().IndexOf("发现章节测验已完成") < 0, "loading wait must not log quiz done");
    Expect(report, ref failures, t1.Step.IndexOf("等新页面加载") >= 0, "loading wait should keep waiting: " + t1.Step);
    StudyTick t36 = s.At(36);
    Expect(report, ref failures, !t36.Stop && s.Flow.Phase == QuizPhase.ViaVideo, "after wait expiry without quiz content should go back to ViaVideo retry, got " + s.Flow.Phase);
   }

   // D3) 等加载完成、题目真的出来（QuizReady=true）且 TaskDone → 才认已完成（QuizPage → WaitingNext）。
   {
    var s = new QSim();
    s.Page.Quiz = false; s.Page.TabEvidence = true; s.Page.TaskDone = true; s.Page.QuizTab = "clicked";
    s.At(0);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.FindingQuiz, "D3 setup: must not finish before quiz content");
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = true; s.Page.QuizTaskDone = true; s.Page.QuizTab = "active";
    s.At(1);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.QuizPage, "after quiz content loads should enter QuizPage, got " + s.Flow.Phase);
    StudyTick t2 = s.At(2);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.WaitingNext, "loaded quiz page + TaskDone should finish quiz, got " + s.Flow.Phase);
    Expect(report, ref failures, t2.Step.IndexOf("章节测验已完成") >= 0, "loaded done quiz should say 章节测验已完成: " + t2.Step);
   }

   // D4) 已进 QuizPage，但题目还没渲染（只剩标签证据 qsig==2）时 TaskDone → HandleQuizPage 也不能算已完成。
   {
    var s = new QSim();
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = false; s.Page.QuizTab = "active";
    s.At(0);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.QuizPage, "D4 setup: enter QuizPage");
    s.Page.Quiz = false; s.Page.TabEvidence = true; s.Page.TaskDone = true;
    StudyTick t1 = s.At(1);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.QuizPage, "HandleQuizPage must not finish on TaskDone before quiz content is ready, got " + s.Flow.Phase);
    Expect(report, ref failures, s.Log.ToString().IndexOf("发现章节测验已完成") < 0, "HandleQuizPage must not log quiz done when QuizReady=false");
    Expect(report, ref failures, t1.Step.IndexOf("测验页加载中") >= 0, "HandleQuizPage should keep waiting for quiz content: " + t1.Step);
   }


   // D5) 6.6.1 真正的高2：视频 frame 的完成标记还在（全局 TaskDone=true），新测验已渲染（QuizReady）但测验 frame 自己没有标记
   //     → qsig>0 + QuizReady + TaskDone 也不能把没答的新测验当「已完成」跳过。
   {
    var s = new QSim();
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = true; s.Page.QuizTaskDone = false; s.Page.QuizTab = "active";
    StudyTick t0 = s.At(0);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.QuizPage, "video-frame TaskDone + fresh ready quiz must enter QuizPage, got " + s.Flow.Phase);
    Expect(report, ref failures, t0.Step.IndexOf("章节测验已完成") < 0, "video-frame TaskDone + fresh quiz must not be marked done: " + t0.Step);
    Expect(report, ref failures, s.Log.ToString().IndexOf("发现章节测验已完成") < 0, "video-frame TaskDone + fresh quiz must not log quiz done");
    StudyTick t1 = s.At(1);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.QuizPage, "fresh quiz must stay in QuizPage for answering, got " + s.Flow.Phase);
    Expect(report, ref failures, t1.Step.IndexOf("章节测验已完成") < 0, "fresh quiz step must not say 已完成: " + t1.Step);
   }

   // D6) 测验 frame 自己带完成标记（TaskDone 也为真）→ 仍然判已完成，收窄不能把「真做完」也判没。
   {
    var s = new QSim();
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = true; s.Page.QuizTaskDone = true; s.Page.QuizTab = "active";
    StudyTick t0 = s.At(0);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.WaitingNext, "quiz-frame own completion marker must finish quiz, got " + s.Flow.Phase);
    Expect(report, ref failures, t0.Step.IndexOf("章节测验已完成") >= 0, "quiz-frame completion step: " + t0.Step);
    Expect(report, ref failures, s.Log.ToString().IndexOf("发现章节测验已完成") >= 0, "quiz-frame completion must be logged");
   }

   // D7) FindNext「还在测验页」分支同样只认测验 frame 自己的标记：只有视频 TaskDone 时不能判已完成。
   {
    var s = new QSim();
    s.Flow.Phase = QuizPhase.WaitingNext; s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = true; s.Page.QuizTaskDone = false;
    StudyTick t = s.At(0);
    Expect(report, ref failures, t.Step.IndexOf("还在测验页") >= 0, "FindNext: video-frame TaskDone only must stay 还在测验页: " + t.Step);
    Expect(report, ref failures, s.Log.ToString().IndexOf("发现章节测验已完成") < 0, "FindNext: video-frame TaskDone only must not finish quiz");
   }

   // D8) ChaoXingPage.QuizCompleted：只认「与 .TiMu 同文档」的完成标记；TaskDone 旧语义（任意 frame、视频任务点）保持不变；
   //     同源看不到 .TiMu 时走跨域逐帧兜底（要求同一帧内同时有 .TiMu + 完成标记）。
   {
    var h = new FakeHost(); h.Connected = true;
    bool quizMarker = false;
    h.EvalHook = delegate(string js) {
     if (js.IndexOf("__pcsFrameQuizDone", StringComparison.Ordinal) >= 0) return "0";
     if (js.IndexOf("__pcsQuizDone", StringComparison.Ordinal) >= 0) return quizMarker ? "1" : "0";
     if (js.IndexOf("任务点已完成", StringComparison.Ordinal) >= 0) return "1";
     return "";
    };
    Expect(report, ref failures, ChaoXingPage.TaskDone(h), "TaskDone old semantics must still see the video-frame marker");
    Expect(report, ref failures, !ChaoXingPage.QuizCompleted(h), "QuizCompleted must reject a completion marker without .TiMu in the same document");
    quizMarker = true;
    Expect(report, ref failures, ChaoXingPage.QuizCompleted(h), "QuizCompleted must accept a completion marker in the quiz document");
    quizMarker = false;
    ChaoXingPage.ResetFrameProbeCache();
    var xh2 = new FakeHost(); xh2.Connected = true;
    int fprobes = 0;
    xh2.EvalHook = delegate(string js) {
     if (js.IndexOf("__pcsFrameQuizDone", StringComparison.Ordinal) >= 0) { fprobes++; return "1"; }
     if (js.IndexOf("__pcsQuizDone", StringComparison.Ordinal) >= 0) return "";
     return "0";
    };
    Expect(report, ref failures, ChaoXingPage.QuizCompleted(xh2), "QuizCompleted must use the per-frame fallback when same-origin sees no quiz");
    Expect(report, ref failures, ChaoXingPage.QuizCompleted(xh2) && fprobes == 1, "cross-origin quiz-done probe must be cached within the TTL, probes=" + fprobes);
    ChaoXingPage.ResetFrameProbeCache();
    xh2.EvalHook = delegate(string js) {
     if (js.IndexOf("__pcsFrameQuizDone", StringComparison.Ordinal) >= 0) return "0";
     if (js.IndexOf("__pcsQuizDone", StringComparison.Ordinal) >= 0) return "";
     return "0";
    };
    Expect(report, ref failures, !ChaoXingPage.QuizCompleted(xh2), "QuizCompleted cross-origin fallback must reject frames without the marker");
    Expect(report, ref failures, ChaoXingPage.QuizCompletedJs.IndexOf(".TiMu") >= 0 && ChaoXingPage.QuizCompletedJs.IndexOf("ans-job-finished") >= 0 && ChaoXingPage.QuizCompletedJs.IndexOf("__pcsQuizDone") >= 0, "QuizCompletedJs must look for .TiMu + completion marker in the same document");
    Expect(report, ref failures, ChaoXingPage.FrameQuizDoneJs.IndexOf(".TiMu") >= 0 && ChaoXingPage.FrameQuizDoneJs.IndexOf("__pcsFrameQuizDone") >= 0, "FrameQuizDoneJs must require .TiMu + completion marker in one frame");
   }

   // ================= 6.6.0-r 复盘 中4：兜底不把 active 当成功；成功进入后清计数让流程继续 =================

   // G1) 借道用尽 → ClickTab 返回 active（没点到）→ 不能算成功，要继续走文字入口；文字入口成功后能进 QuizPage。
   {
    var s = new QSim();
    s.Flow.Phase = QuizPhase.ViaVideo; s.Page.Quiz = false; s.Page.NextAvailable = true; s.Page.QuizTab = "active"; s.Page.TextEntry = true;
    StudyTick last = null; int fb = -1;
    for (int sec = 0; sec <= 500; sec++) { last = s.At(sec); if (s.Log.ToString().IndexOf("借道次数用尽") >= 0) { fb = sec; break; } if (last.Stop) break; }
    Expect(report, ref failures, fb >= 0 && last != null && !last.Stop, "active tab must not count as fallback success; should try text entry instead, fb=" + fb);
    Expect(report, ref failures, s.Page.TextEntryCalls >= 1, "active tab fallback must try ClickText(章节测验), calls=" + s.Page.TextEntryCalls);
    Expect(report, ref failures, s.Log.ToString().IndexOf("文字入口") >= 0, "active tab fallback should log text-entry success");
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = false;
    s.At(fb + 1);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.QuizPage, "text-entry fallback after active tab should reach QuizPage, got " + s.Flow.Phase);
   }

   // G2) 借道用尽 → ClickTab active 且文字入口也没有 → 不是「成功」，继续找入口后找不到 → 通知「找不到入口」+ Stop。
   {
    var s = new QSim();
    s.Flow.Phase = QuizPhase.ViaVideo; s.Page.Quiz = false; s.Page.NextAvailable = true; s.Page.QuizTab = "active"; s.Page.TextEntry = false;
    StudyTick last = null;
    for (int sec = 0; sec <= 500; sec++) { last = s.At(sec); if (last.Stop) break; }
    Expect(report, ref failures, last != null && last.Stop, "active tab without any clickable entry must Stop");
    Expect(report, ref failures, s.Page.TextEntryCalls >= 1, "active tab must still try the text entry before giving up, calls=" + s.Page.TextEntryCalls);
    Expect(report, ref failures, s.Titles.Count == 1 && s.Titles[0].IndexOf("找不到「章节测验」入口") >= 0, "active tab no-entry notify title: " + (s.Titles.Count > 0 ? s.Titles[0] : ""));
   }

   // G3) 兜底成功（clicked）后 nextFindClicks 已清零 → 等完 FlowWait 不会在 269 立刻 Stop，而是继续点「下一节」；测验出来能进 QuizPage。
   {
    var s = new QSim();
    s.Flow.Phase = QuizPhase.ViaVideo; s.Page.Quiz = false; s.Page.NextAvailable = true; s.Page.QuizTab = "clicked";
    StudyTick last = null; int fb = -1;
    for (int sec = 0; sec <= 500; sec++) { last = s.At(sec); if (s.Log.ToString().IndexOf("借道次数用尽") >= 0) { fb = sec; break; } if (last.Stop) break; }
    Expect(report, ref failures, fb >= 0 && last != null && !last.Stop, "G3 setup: fallback should succeed via clicked, fb=" + fb);
    int clicksBefore = s.Page.NextClicks;
    s.Page.QuizTab = "active";
    StudyTick t36 = s.At(fb + 36);   // FlowWait 5 级（35s）走完 → 回到 FindQuiz
    Expect(report, ref failures, !t36.Stop, "after fallback success the stale nextFindClicks must not Stop at FindQuiz: " + t36.StopReason);
    Expect(report, ref failures, s.Page.NextClicks == clicksBefore + 1, "after fallback success flow should continue to click 下一节 again, clicks=" + s.Page.NextClicks);
    s.Page.Quiz = true; s.Page.SubmitVisible = true; s.Page.TaskDone = false;
    s.At(fb + 37);
    Expect(report, ref failures, s.Flow.Phase == QuizPhase.QuizPage, "after fallback success + wait the loaded quiz should enter QuizPage, got " + s.Flow.Phase);
   }


   return failures;
  }
 }
}
