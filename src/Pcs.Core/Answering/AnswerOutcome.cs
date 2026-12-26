using System;
using System.Collections.Generic;
using System.Drawing;

namespace CoursePilot.Answering {
 public sealed class AnswerPointAbs {
  public string Label = ""; public Point Point; public string Text = "";
  public override string ToString() { return Label + "@(" + Point.X + "," + Point.Y + ")" + (string.IsNullOrEmpty(Text) ? "" : " " + Text); }
 }

 public sealed class AnswerOutcome {
  public string Question = ""; public string Answer = ""; public string Explanation = "";
  public double Confidence;
  public List<AnswerPointAbs> Points = new List<AnswerPointAbs>();
  public bool NeedsReview; public string ReviewReason = "";
  public Rectangle QuestionRegion = Rectangle.Empty;
 }

 // 归一化坐标(0..1000) → 题目区域绝对坐标；复核判定（REQ-009）
 public static class AnswerMapping {
  public static AnswerOutcome ToOutcome(AiAnswer raw, Rectangle questionRegion, double minimumConfidence) {
   if (raw == null) throw new ArgumentNullException("raw");
   var o = new AnswerOutcome();
   o.Question = raw.Question; o.Answer = raw.Answer; o.Explanation = raw.Explanation; o.Confidence = raw.Confidence;
   o.QuestionRegion = questionRegion;
   if (raw.Points != null) {
    foreach (var p in raw.Points) {
     if (p == null) continue;
     var a = new AnswerPointAbs(); a.Label = p.Label; a.Text = p.Text;
     a.Point = new Point(
      questionRegion.X + (int)Math.Round(p.X * (questionRegion.Width - 1) / 1000.0),
      questionRegion.Y + (int)Math.Round(p.Y * (questionRegion.Height - 1) / 1000.0));
     o.Points.Add(a);
    }
   }
   if (o.Points.Count == 0) { o.NeedsReview = true; o.ReviewReason = "模型没有给出可点击的位置，需要人工确认。"; }
   else if (o.Confidence < minimumConfidence) { o.NeedsReview = true; o.ReviewReason = "置信度 " + o.Confidence.ToString("0.00") + " 低于门槛 " + minimumConfidence.ToString("0.00") + "，需要人工确认。"; }
   else { o.NeedsReview = false; o.ReviewReason = ""; }
   return o;
  }
 }

 public enum ApplyState { NotApplied = 0, Applied = 1, FailedLocked = 2 }

 // 答案应用状态机：失败后禁止重复应用，必须重新截图（对齐 v3 的答案安全规则）
 public sealed class AnswerApplier {
  public ApplyState State = ApplyState.NotApplied;
  public string Failure = "";
  public bool CanApply() { return State == ApplyState.NotApplied; }
  public void MarkApplied() { if (State != ApplyState.NotApplied) throw new InvalidOperationException("已经应用过答案，不能重复应用。"); State = ApplyState.Applied; }
  public void MarkFailed(string reason) { Failure = reason ?? "应用失败"; State = ApplyState.FailedLocked; }
  public void ResetWithNewScreenshot() {
   if (State != ApplyState.FailedLocked) throw new InvalidOperationException("只有失败锁定的答案才需要重新截图。");
   State = ApplyState.NotApplied; Failure = "";
  }
 }
}