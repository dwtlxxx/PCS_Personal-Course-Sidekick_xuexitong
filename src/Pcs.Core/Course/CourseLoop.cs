using System;
using System.Drawing;

namespace CoursePilot.Course {
 // M6b：把「判定」变成「执行 + 验证」的闭合回路；执行器与画面来源都可注入，便于离线验证
 public interface ICourseActuator {
  void Play();
  void MutedPlay();
  void ClickPlayButton();
  void Alert(string reason);
  // 返回是否真的发出了点击（false = 没找到按钮 / 没标定 / 标定失效）——避免“没点也记账”
  bool ClickNext();
  bool ClickBackToStudy();
 }

 public interface ICourseVerifier {
  bool NextSucceeded(Bitmap before, Bitmap after);
 }

 // 默认验证：点下一节前后画面应有明显变化（帧差 ≥ 2.5）
 // 「页面是否真的前进」≠「画面在不在动」：只看顶部标题/进度带与底部控件带的变化，
 // 视频播放产生的中部运动会被忽略（避免同页动画被当成已跳转）。
 public sealed class FrameDiffVerifier : ICourseVerifier {
  public double TopStripThreshold = 1.2;
  public double BottomStripThreshold = 1.2;
  public bool NextSucceeded(Bitmap before, Bitmap after) {
   if (before == null || after == null) return false;
   if (before.Size != after.Size) return false;
   double top = FrameDiff.RegionEnergy(before, after, 0.0, 0.18);
   double bottom = FrameDiff.RegionEnergy(before, after, 0.82, 1.0);
   return top >= TopStripThreshold || bottom >= BottomStripThreshold;
  }
 }

 public sealed class CourseLoopResult {
  public CourseState State = CourseState.Unknown;
  public AdvanceAction Action = AdvanceAction.None;
  public KeepAliveStep KeepAlive = KeepAliveStep.None;
  public bool Acted;
  public bool Verified = true;
  public string Reason = "";
  public override string ToString() { return State + "/" + Action + (Acted ? "/acted" : "") + (Verified ? "" : "/unverified") + " " + Reason; }
 }

 public sealed class CourseLoop {
  public IVideoProbe Probe;
  public AdvancePolicy Advance = new AdvancePolicy();
  public KeepAlivePolicy KeepAlive = new KeepAlivePolicy();
  public ICourseActuator Actuator;
  public ICourseVerifier Verifier = new FrameDiffVerifier();
  public Func<Bitmap> Capture;
  public bool QuizEvidenceDetected;

  public long Ticks; public int PlayCalls, AlertCalls, NextClicks, BackCalls, UnverifiedNext;

  public int BackCooldownSeconds = 15;
  public int VerifyWaitMilliseconds = 800;
  public int MaxUnverifiedInARow = 2;
  DateTime lastBack = DateTime.MinValue;
  int unverifiedInARow;

  public CourseLoopResult Tick(DateTime now) {
   Ticks++;
   var result = new CourseLoopResult();
   VideoSample video = Probe == null ? new VideoSample() : Probe.Sample();
   AdvanceDecision decision = Advance.Evaluate(video, QuizEvidenceDetected, now);
   result.State = decision.State; result.Reason = decision.Reason;

   if (decision.State == CourseState.QuizPage) {
    result.Action = AdvanceAction.BackToStudy;
    double sinceBack = Math.Max(0.0, (now - lastBack).TotalSeconds);
    if (lastBack != DateTime.MinValue && sinceBack < BackCooldownSeconds) {
     result.Reason = result.Reason + "（退回冷却中，剩余 " + (int)(BackCooldownSeconds - sinceBack) + " 秒）";
     return result;
    }
    if (Actuator == null) { result.Reason = result.Reason + "（无执行器，跳过点击）"; return result; }
    bool backClicked = Actuator.ClickBackToStudy();
    if (!backClicked) { result.Reason = result.Reason + "（没找到可点的入口，未点击）"; return result; }
    BackCalls++; result.Acted = true; lastBack = now;
    KeepAlive.Reset();
    result.Reason = result.Reason + "（已点击并进入冷却）";
    return result;
   }

   if (decision.Action == AdvanceAction.NextLesson) {
    result.Action = AdvanceAction.NextLesson;
    if (Actuator == null) { result.Reason = result.Reason + "（无执行器，跳过点击）"; return result; }
    if (unverifiedInARow >= MaxUnverifiedInARow) {
     result.Action = AdvanceAction.Alert;
     result.Reason = "连续 " + unverifiedInARow + " 次点击后页面没有变化，已暂停自动推进，请人工检查";
     Actuator.Alert(result.Reason); AlertCalls++;
     return result;
    }
    Bitmap before = null; Bitmap after = null;
    try {
     if (Capture != null) before = Capture();
     bool clicked = Actuator.ClickNext();
     if (!clicked) { result.Reason = result.Reason + "（没找到可点的按钮，未点击）"; return result; }
     NextClicks++; result.Acted = true;
     if (before != null && Capture != null) {
      int waited = 0; bool ok = false;
      while (true) {
       if (waited > 0) System.Threading.Thread.Sleep(200);
       after = Capture();
       ok = Verifier == null ? true : Verifier.NextSucceeded(before, after);
       if (ok || waited >= VerifyWaitMilliseconds) break;
       waited += 200;
       if (after != null) { after.Dispose(); after = null; }
      }
      result.Verified = ok;
      // 只有「点了并且验证通过」才记为一次推进（旧版是点击前就记账，失败也吃冷却/配额）
      if (ok) { unverifiedInARow = 0; Advance.RecordAdvance(now); }
      else { unverifiedInARow++; UnverifiedNext++; result.Reason = result.Reason + "（点击后画面未变化，第 " + unverifiedInARow + " 次）"; }
     } else {
      result.Verified = false;
      result.Reason = result.Reason + "（没有截图，未验证）";
      Advance.RecordAdvance(now);
     }
    } finally {
     if (before != null) before.Dispose();
     if (after != null) after.Dispose();
    }
    KeepAlive.Reset();
    return result;
   }

   bool keepAliveAllowed = video.HasVideo && (decision.State == CourseState.Playing || decision.State == CourseState.Paused);
   if (!keepAliveAllowed) { KeepAlive.Reset(); return result; }
   bool paused = video.Paused;
   double time = video.Time;
   int stalled;
   KeepAliveStep step = KeepAlive.Observe(time, paused, now, out stalled);
   result.KeepAlive = step;
   if (step != KeepAliveStep.None) {
    result.Action = step == KeepAliveStep.Alert ? AdvanceAction.Alert : AdvanceAction.KeepAlivePlay;
    result.Acted = true;
    if (Actuator != null) {
     if (step == KeepAliveStep.CallPlay) { Actuator.Play(); PlayCalls++; }
     else if (step == KeepAliveStep.MutedPlay) { Actuator.MutedPlay(); PlayCalls++; }
     else if (step == KeepAliveStep.ClickPlayButton) { Actuator.ClickPlayButton(); PlayCalls++; }
     else { Actuator.Alert("视频长时间没有进度，需要人工检查"); AlertCalls++; }
    }
   }
   return result;
  }

  // 新一轮运行前清掉上一轮累积的判定状态（否则「未验证 2 次」会把之后所有运行永久锁死）
  public void ResetForNewRun() {
   unverifiedInARow = 0;
   lastBack = DateTime.MinValue;
   Advance = new AdvancePolicy();
   KeepAlive.Reset();
  }

  public string Summary() {
   return "tick=" + Ticks + " play=" + PlayCalls + " next=" + NextClicks + " back=" + BackCalls + " alert=" + AlertCalls + " unverifiedNext=" + UnverifiedNext + " advances=" + Advance.RecordedAdvances;
  }
 }

 // 测试/离线用的记录型执行器
 public sealed class RecordingActuator : ICourseActuator {
  public readonly System.Collections.Generic.List<string> Calls = new System.Collections.Generic.List<string>();
  public void Play() { Calls.Add("play"); }
  public void MutedPlay() { Calls.Add("muted-play"); }
  public void ClickPlayButton() { Calls.Add("click-play-button"); }
  public void Alert(string reason) { Calls.Add("alert:" + reason); }
  public bool ClickNext() { Calls.Add("next"); return true; }
  public bool ClickBackToStudy() { Calls.Add("back-to-study"); return true; }
 }
}