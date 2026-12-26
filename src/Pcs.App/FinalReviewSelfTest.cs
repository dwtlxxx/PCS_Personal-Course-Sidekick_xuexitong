using System;
using System.Collections.Generic;
using System.Text;

namespace Pcs {
 // 6.5.2 终审遗留三条的自测断言：
 //   ① VideoFlow.TryNextConfirm 冷却 / 上限 / 仅首次重置等待计时（与 QuizFlow 同款）；
 //   ② QuizVisual.Canon 对/错分支剩字归空（断言在 QuizVisualSelfTest.cs）；
 //   ③ WebQuizSession 同文接受：即使 grewNode 也必须 PageBusy() 为假。
 // 单独成文件，Program.SelfTest 里用 checks += FinalReviewSelfTest.Checks 计入。
 public static class FinalReviewSelfTest {
  public const int Checks = 11;

  sealed class VideoConfirmSim {
   public readonly FakeHost Host = new FakeHost();
   public readonly FakePage Page = new FakePage();
   public readonly VideoFlow Flow = new VideoFlow();
   public readonly StringBuilder Log = new StringBuilder();
   public readonly List<int> ClickTicks = new List<int>();
   int tick;
   public VideoConfirmSim() {
    Host.Connected = true;
    Host.EvalHook = delegate(string js) {
     if (Page.NextConfirm && js.IndexOf("__nextConfirm", StringComparison.Ordinal) >= 0
      && js.IndexOf("var __pcsClick=1", StringComparison.Ordinal) >= 0) ClickTicks.Add(tick);
     return Page.Answer(js);
    };
    Flow.Host = Host; Flow.CaptureMode = Options.CaptureModes[0]; Flow.InputMode = Options.InputModes[0];
    Flow.Log = delegate(string line) { Log.AppendLine(line); };
   }
   public StudyTick TickAt(int sec) {
    tick = sec;
    return Flow.Tick(new DateTime(2026, 1, 1, 12, 0, 0).AddSeconds(sec));
   }
  }

  // 走过：找视频 → 任务点已完成 → 章节测验页 → 点「下一节」→ WaitingNext（lastNextClick = 第 4 秒）。
  static VideoConfirmSim ReachConfirm() {
   var s = new VideoConfirmSim();
   s.TickAt(0);
   s.Page.TaskDone = true;
   s.TickAt(1);
   s.TickAt(2);
   s.Page.Quiz = true; s.Page.TaskDone = false; s.Page.NextAvailable = true; s.Page.NextConfirm = true;
   s.TickAt(3);
   s.TickAt(4);
   return s;
  }

  static string Ticks(List<int> xs) {
   var sb = new StringBuilder();
   for (int i = 0; i < xs.Count; i++) { if (i > 0) sb.Append(","); sb.Append(xs[i]); }
   return sb.ToString();
  }

  public static int Run(StringBuilder report) {
   int failures = 0;

   // ① 弹窗永远点不掉：冷却 2 秒 → 点击只发生在 5/7/9 秒；3 次后只读探测仍在 → Stop，不再点。
   {
    var s = ReachConfirm();
    if (s.Flow.Phase != VideoPhase.WaitingNext) { report.AppendLine("FAIL video-confirm sim should reach WaitingNext, got " + s.Flow.Phase); failures++; }
    StudyTick last = null;
    for (int sec = 5; sec <= 11; sec++) last = s.TickAt(sec);
    if (last == null || !last.Stop || last.StopReason.IndexOf("确认弹窗连续点了 3 次") < 0) { report.AppendLine("FAIL video stuck confirm should Stop after 3 clicks, got: " + (last == null ? "null" : last.Step)); failures++; }
    if (s.ClickTicks.Count != 3) { report.AppendLine("FAIL video confirm should click exactly 3 times, got " + s.ClickTicks.Count + " at " + Ticks(s.ClickTicks)); failures++; }
    else if (s.ClickTicks[0] != 5 || s.ClickTicks[1] != 7 || s.ClickTicks[2] != 9) { report.AppendLine("FAIL video confirm cooldown 2s not respected, click ticks=" + Ticks(s.ClickTicks)); failures++; }
    string vl = s.Log.ToString();
    if (vl.IndexOf("第 1/3 次") < 0 || vl.IndexOf("第 3/3 次") < 0 || vl.IndexOf("第 4/3 次") >= 0) { report.AppendLine("FAIL video confirm log should show exactly 3 capped clicks"); failures++; }
   }

   // ① 仅首次点弹窗才重置等待计时：第 3 次点击后隐藏弹窗，距首次点击（5s）已 6s → 应走「页面没变化重试」；
   //    若每次点击都把 lastNextClick 刷成 now，则距第 3 次点击（9s）才 2s → 不会重试。
   {
    var s = ReachConfirm();
    for (int sec = 5; sec <= 10; sec++) s.TickAt(sec);
    s.Page.NextConfirm = false; s.Page.Video = false;
    StudyTick last = s.TickAt(11);
    if (s.ClickTicks.Count != 3) { report.AppendLine("FAIL video confirm timer sim should click 3 times, got " + s.ClickTicks.Count); failures++; }
    if (s.Flow.Phase != VideoPhase.FindingNextOnQuizPage) { report.AppendLine("FAIL video confirm only first click may reset wait timer; phase=" + s.Flow.Phase + " step=" + last.Step); failures++; }
    if (last.Step.IndexOf("页面没变化，重试点「下一节」") < 0 && s.Log.ToString().IndexOf("页面没变化，重试一次") < 0) { report.AppendLine("FAIL video confirm timer sim should trigger page-unchanged retry at 6s after first click, step=" + last.Step); failures++; }
   }

   // ③ WebQuizSession 同文接受：grewNode 不能绕过 PageBusy（页面还忙时稳定再久也不收旧文）。
   if (WebQuizSession.AcceptSameText(3, true, true)) { report.AppendLine("FAIL same-text reply must not accept while page is busy even with grewNode"); failures++; }
   if (!WebQuizSession.AcceptSameText(3, true, false)) { report.AppendLine("FAIL same-text grewNode reply should accept at 3s when page is not busy"); failures++; }
   if (WebQuizSession.AcceptSameText(2, true, false)) { report.AppendLine("FAIL same-text grewNode reply must wait at least 3s"); failures++; }
   if (!WebQuizSession.AcceptSameText(10, false, false)) { report.AppendLine("FAIL same-text reply without grewNode should accept at 10s when page is not busy"); failures++; }
   if (WebQuizSession.AcceptSameText(9, false, false) || WebQuizSession.AcceptSameText(20, false, true)) { report.AppendLine("FAIL same-text reply without grewNode must wait 10s and page-not-busy"); failures++; }

   return failures;
  }
 }
}
