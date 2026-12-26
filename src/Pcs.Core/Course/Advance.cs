using System;
using System.Collections.Generic;

namespace CoursePilot.Course {
 public enum CourseState { Unknown = 0, Playing = 1, Paused = 2, LessonDone = 3, QuizPage = 4 }
 public enum AdvanceAction { None = 0, KeepAlivePlay = 1, NextLesson = 2, BackToStudy = 3, Alert = 4 }

 public sealed class AdvanceDecision {
  public CourseState State; public AdvanceAction Action; public string Reason = "";
  public override string ToString() { return State + "/" + Action + "：" + Reason; }
 }

 // 四态机 + 防跳测验 + 去重/限流（REQ-024）
 public sealed class AdvancePolicy {
  public double DoneToleranceSeconds = 0.0;
  public int DedupSeconds = 15;
  public int MaxAdvancesPerTenMinutes = 8;
  readonly List<DateTime> advances = new List<DateTime>();

  public int RecordedAdvances { get { return advances.Count; } }

  public AdvanceDecision Evaluate(VideoSample video, bool quizEvidence, DateTime now) {
   var d = new AdvanceDecision();
   if (quizEvidence) { d.State = CourseState.QuizPage; d.Action = AdvanceAction.BackToStudy; d.Reason = "检测到测验页证据，退回学习页签"; return d; }
   if (video == null || !video.HasVideo) { d.State = CourseState.Unknown; d.Action = AdvanceAction.None; d.Reason = "页面没有视频元素（可能是非视频页）"; return d; }
   if (!string.IsNullOrEmpty(video.Error)) { d.State = CourseState.Unknown; d.Action = AdvanceAction.None; d.Reason = "读取视频状态失败：" + video.Error; return d; }
   double remaining = video.Duration - video.Time;
   bool done = video.Ended || (video.Duration > 0 && remaining <= DoneToleranceSeconds);
   if (done) {
    d.State = CourseState.LessonDone;
    string block;
    if (!CanAdvance(now, out block)) { d.Action = AdvanceAction.None; d.Reason = block; return d; }
    d.Action = AdvanceAction.NextLesson; d.Reason = "本课已播完，进入下一节";
    return d;
   }
   if (video.Paused) { d.State = CourseState.Paused; d.Action = AdvanceAction.KeepAlivePlay; d.Reason = "视频处于暂停状态"; return d; }
   d.State = CourseState.Playing; d.Action = AdvanceAction.None; d.Reason = "播放中";
   return d;
  }

  // 只有「真的点了、并且验证通过」才记账，避免幻影推进
  public void RecordAdvance(DateTime now) { advances.Add(now); Prune(now); }

  public bool CanAdvance(DateTime now, out string reason) {
   reason = "";
   Prune(now);
   if (advances.Count > 0) {
    double since = Math.Max(0.0, (now - advances[advances.Count - 1]).TotalSeconds);
    if (since < DedupSeconds) { reason = "距上次跳转仅 " + ((int)since) + " 秒，冷却 " + DedupSeconds + " 秒内不再点击"; return false; }
   }
   if (advances.Count >= MaxAdvancesPerTenMinutes) { reason = "10 分钟内已跳转 " + advances.Count + " 次，达到上限 " + MaxAdvancesPerTenMinutes + " 次，暂停以免触发风控"; return false; }
   return true;
  }

  public int AdvancesInLastTenMinutes(DateTime now) { Prune(now); return advances.Count; }

  void Prune(DateTime now) { advances.RemoveAll(delegate(DateTime t) { double m = (now - t).TotalMinutes; return m > 10 || m < -0.05; }); }
 }

 // 防跳测验：多证据打分（容器/题型/提交键/页签标题），>=2 分判定为测验页
 public sealed class QuizEvidence {
  public bool HasQuizContainer; public bool HasQuestionMark; public bool HasSubmitButton; public string TabTitle = "";
  public int Score() { int s = 0; if (HasQuizContainer) s++; if (HasQuestionMark) s++; if (HasSubmitButton) s++; if (!string.IsNullOrEmpty(TabTitle) && (TabTitle.Contains("测验") || TabTitle.Contains("作业") || TabTitle.Contains("考试"))) s++; return s; }
  public bool IsQuizPage() { return Score() >= 2; }
  public string Describe() { return "测验证据分 " + Score() + "（容器 " + HasQuizContainer + "/题目 " + HasQuestionMark + "/提交 " + HasSubmitButton + "/页签 " + TabTitle + "）"; }
 }

 // 保活阶梯：停滞 → play() → 静音 play() → 点播放模板 → 报错暂停（REQ-008/024）
 public enum KeepAliveStep { None = 0, CallPlay = 1, MutedPlay = 2, ClickPlayButton = 3, Alert = 4 }

 public sealed class KeepAlivePolicy {
  public int StallSeconds = 7;
  public double ProgressEpsilon = 0.05;
  double lastTime = double.NaN;
  DateTime lastProgress = DateTime.MinValue;
  int attempts;
  KeepAliveStep current = KeepAliveStep.None;

  public KeepAliveStep LastStep { get { return current; } }

  public bool Alerted { get { return current == KeepAliveStep.Alert; } }

  public KeepAliveStep Observe(double currentTime, bool paused, DateTime now, out int stalledSeconds) {
   stalledSeconds = 0;
   // 新视频/重播：currentTime 明显回退 → 视为进度重置，避免整章被误判停滞
   if (!double.IsNaN(lastTime) && currentTime < lastTime - 1.0) Reset();
   if (Alerted) return KeepAliveStep.None;
   bool progressed = double.IsNaN(lastTime) || currentTime > lastTime + ProgressEpsilon;
   if (progressed) {
    lastTime = currentTime; lastProgress = now; attempts = 0; current = KeepAliveStep.None;
    if (paused) { attempts = 1; current = KeepAliveStep.CallPlay; return current; }
    return KeepAliveStep.None;
   }
   if (lastProgress == DateTime.MinValue) lastProgress = now;
   stalledSeconds = (int)(now - lastProgress).TotalSeconds;
   if (stalledSeconds < StallSeconds) return KeepAliveStep.None;
   attempts++;
   if (attempts == 1) current = KeepAliveStep.CallPlay;
   else if (attempts == 2) current = KeepAliveStep.MutedPlay;
   else if (attempts == 3) current = KeepAliveStep.ClickPlayButton;
   else current = KeepAliveStep.Alert;
   lastProgress = now;
   return current;
  }

  public void Reset() { lastTime = double.NaN; lastProgress = DateTime.MinValue; attempts = 0; current = KeepAliveStep.None; }
 }
}