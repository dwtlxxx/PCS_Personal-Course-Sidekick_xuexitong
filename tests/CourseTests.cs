using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using CoursePilot.Course;

class CourseTests {
 static int passed, failed; static readonly StringBuilder report = new StringBuilder();
 static void Check(string name, Action test) { try { test(); passed++; W("PASS " + name); } catch (Exception ex) { failed++; W("FAIL " + name + ": " + ex.Message); } }
 static void W(string t) { Console.WriteLine(t); report.AppendLine(t); }
 static void Assert(bool ok, string msg) { if (!ok) throw new Exception(msg); }
 static Bitmap Frame(int w, int h, Color bg) { var b = new Bitmap(w, h); using (var g = Graphics.FromImage(b)) g.Clear(bg); return b; }
 static VideoSample Video(double time, double duration, bool paused, bool ended) { var v = new VideoSample(); v.HasVideo = true; v.Time = time; v.Duration = duration; v.Paused = paused; v.Ended = ended; v.ReadyState = 4; return v; }

 [STAThread] static int Main(string[] args) {
  W("Course verification " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
  var t0 = new DateTime(2026, 11, 17, 10, 0, 0);

  Check("identical frames have zero energy", delegate {
   using (var a = Frame(400, 300, Color.White)) using (var b = Frame(400, 300, Color.White)) {
    double e = FrameDiff.Energy(a, b); Assert(e < 0.01, "energy " + e); Assert(FrameDiff.IsStatic(e), "static");
   }
  });
  Check("moved content is detected as playing", delegate {
   using (var a = Frame(400, 300, Color.White)) using (var b = Frame(400, 300, Color.White)) {
    using (var g = Graphics.FromImage(a)) g.FillRectangle(Brushes.Black, 20, 20, 120, 120);
    using (var g2 = Graphics.FromImage(b)) g2.FillRectangle(Brushes.Black, 200, 120, 120, 120);
    double e = FrameDiff.Energy(a, b); Assert(e >= FrameDiff.PlayingThreshold, "energy " + e); Assert(FrameDiff.IsPlaying(e), "playing");
   }
  });
  Check("size mismatch is rejected", delegate {
   using (var a = Frame(400, 300, Color.White)) using (var b = Frame(320, 240, Color.White)) {
    try { FrameDiff.Energy(a, b); throw new Exception("should fail"); } catch (InvalidOperationException ex) { Assert(ex.Message.Contains("尺寸"), ex.Message); }
   }
  });
  Check("average uses trailing window", delegate {
   var values = new List<double>(); values.Add(10); values.Add(20); values.Add(30);
   Assert(Math.Abs(FrameDiff.Average(values, 2) - 25) < 1e-9, "avg");
   Assert(Math.Abs(FrameDiff.Average(new List<double>(), 3)) < 1e-9, "empty");
  });

  Check("cdp probe parses video state", delegate {
   string json = "[{\"t\":12.5,\"d\":600,\"p\":false,\"e\":false,\"r\":4}]";
   var probe = new CdpVideoProbe(delegate(string js) { return json; });
   var v = probe.Sample();
   Assert(v.HasVideo, "has video"); Assert(Math.Abs(v.Time - 12.5) < 1e-9, "time"); Assert(Math.Abs(v.Duration - 600) < 1e-9, "duration"); Assert(!v.Paused && !v.Ended, "flags");
  });
  Check("cdp probe handles empty page", delegate {
   var probe = new CdpVideoProbe(delegate(string js) { return "[]"; });
   var v = probe.Sample(); Assert(!v.HasVideo, "no video");
  });
  Check("cdp probe degrades on bad json", delegate {
   var probe = new CdpVideoProbe(delegate(string js) { return "not-json"; });
   var v = probe.Sample(); Assert(!v.HasVideo, "no video"); Assert(!string.IsNullOrEmpty(v.Error), "error message");
  });
  Check("fake probe counts calls", delegate {
   var probe = new FakeVideoProbe(); probe.Sample(); probe.Sample(); Assert(probe.Calls == 2, "calls");
  });

  Check("no video yields unknown", delegate {
   var d = new AdvancePolicy().Evaluate(new VideoSample(), false, t0);
   Assert(d.State == CourseState.Unknown && d.Action == AdvanceAction.None, d.ToString());
  });
  Check("playing yields no action", delegate {
   var d = new AdvancePolicy().Evaluate(Video(10, 600, false, false), false, t0);
   Assert(d.State == CourseState.Playing && d.Action == AdvanceAction.None, d.ToString());
  });
  Check("near end without ended does not advance", delegate {
   var p = new AdvancePolicy();
   var d = p.Evaluate(Video(599.5, 600, false, false), false, t0);
   Assert(d.State == CourseState.Playing && d.Action == AdvanceAction.None, d.ToString());
   Assert(p.RecordedAdvances == 0, "recorded");
  });
  Check("advance recorded only after execution", delegate {
   var p = new AdvancePolicy();
   var d = p.Evaluate(Video(600, 600, false, true), false, t0);
   Assert(d.Action == AdvanceAction.NextLesson, d.ToString());
   Assert(p.RecordedAdvances == 0, "recorded before execution");
   p.RecordAdvance(t0);
   Assert(p.RecordedAdvances == 1, "recorded after execution");
  });
  Check("ended flag yields next lesson", delegate {
   var d = new AdvancePolicy().Evaluate(Video(300, 600, false, true), false, t0);
   Assert(d.Action == AdvanceAction.NextLesson, d.ToString());
  });
  Check("dedup blocks immediate second advance", delegate {
   var p = new AdvancePolicy();
   p.Evaluate(Video(600, 600, false, true), false, t0);
   p.RecordAdvance(t0);
   var d = p.Evaluate(Video(600, 600, false, true), false, t0.AddSeconds(5));
   Assert(d.State == CourseState.LessonDone && d.Action == AdvanceAction.None, d.ToString());
   Assert(d.Reason.Contains("冷却"), d.Reason);
  });
  Check("advance allowed after dedup window", delegate {
   var p = new AdvancePolicy();
   p.Evaluate(Video(600, 600, false, true), false, t0);
   var d = p.Evaluate(Video(600, 600, false, true), false, t0.AddSeconds(16));
   Assert(d.Action == AdvanceAction.NextLesson, d.ToString());
  });
  Check("rate limit blocks after 8 advances", delegate {
   var p = new AdvancePolicy();
   for (int i = 0; i < 8; i++) { p.Evaluate(Video(600, 600, false, true), false, t0.AddSeconds(i * 20)); p.RecordAdvance(t0.AddSeconds(i * 20)); }
   var d = p.Evaluate(Video(600, 600, false, true), false, t0.AddSeconds(170));
   Assert(d.Action == AdvanceAction.None, d.ToString());
   Assert(d.Reason.Contains("上限"), d.Reason);
  });
  Check("old advances are pruned", delegate {
   var p = new AdvancePolicy();
   p.Evaluate(Video(600, 600, false, true), false, t0);
   Assert(p.AdvancesInLastTenMinutes(t0.AddMinutes(11)) == 0, "prune");
  });
  Check("quiz evidence redirects to study tab", delegate {
   var q = new QuizEvidence(); q.HasQuizContainer = true; q.HasSubmitButton = true;
   var d = new AdvancePolicy().Evaluate(Video(10, 600, false, false), q.IsQuizPage(), t0);
   Assert(d.State == CourseState.QuizPage && d.Action == AdvanceAction.BackToStudy, d.ToString());
  });
  Check("single quiz evidence is not enough", delegate {
   var q = new QuizEvidence(); q.HasQuizContainer = true;
   Assert(!q.IsQuizPage(), "score " + q.Score());
   q.HasQuestionMark = true; Assert(q.IsQuizPage(), "score " + q.Score());
  });
  Check("paused video triggers keep alive play", delegate {
   var d = new AdvancePolicy().Evaluate(Video(30, 600, true, false), false, t0);
   Assert(d.State == CourseState.Paused && d.Action == AdvanceAction.KeepAlivePlay, d.ToString());
  });

  Check("progress keeps keepalive idle", delegate {
   var k = new KeepAlivePolicy(); int stall;
   Assert(k.Observe(1, false, t0, out stall) == KeepAliveStep.None, "first");
   Assert(k.Observe(5, false, t0.AddSeconds(4), out stall) == KeepAliveStep.None, "progress");
  });
  Check("stall below threshold waits", delegate {
   var k = new KeepAlivePolicy(); int stall;
   k.Observe(1, false, t0, out stall);
   Assert(k.Observe(1, false, t0.AddSeconds(3), out stall) == KeepAliveStep.None, "early");
  });
  Check("stall escalates play → muted → click → alert", delegate {
   var k = new KeepAlivePolicy(); int stall;
   k.Observe(1, false, t0, out stall);
   Assert(k.Observe(1, false, t0.AddSeconds(8), out stall) == KeepAliveStep.CallPlay, "1st");
   Assert(k.Observe(1, false, t0.AddSeconds(16), out stall) == KeepAliveStep.MutedPlay, "2nd");
   Assert(k.Observe(1, false, t0.AddSeconds(24), out stall) == KeepAliveStep.ClickPlayButton, "3rd");
   Assert(k.Observe(1, false, t0.AddSeconds(32), out stall) == KeepAliveStep.Alert, "4th");
  });
  Check("progress resets escalation", delegate {
   var k = new KeepAlivePolicy(); int stall;
   k.Observe(1, false, t0, out stall);
   k.Observe(1, false, t0.AddSeconds(8), out stall);
   Assert(k.Observe(9, false, t0.AddSeconds(9), out stall) == KeepAliveStep.None, "reset");
   Assert(k.LastStep == KeepAliveStep.None, "last step");
  });
  Check("paused immediately asks for play", delegate {
   var k = new KeepAlivePolicy(); int stall;
   Assert(k.Observe(1, true, t0, out stall) == KeepAliveStep.CallPlay, "paused");
  });
  Check("reset clears state", delegate {
   var k = new KeepAlivePolicy(); int stall;
   k.Observe(1, true, t0, out stall);
   k.Reset();
   Assert(k.Observe(1, false, t0.AddSeconds(1), out stall) == KeepAliveStep.None, "after reset");
  });

  Check("three lesson offline sequence advances once per lesson", delegate {
   var p = new AdvancePolicy(); var k = new KeepAlivePolicy(); int stall; var now = t0; int advanced = 0;
   for (int lesson = 0; lesson < 3; lesson++) {
    for (int step = 0; step < 5; step++) { now = now.AddSeconds(10); k.Observe(lesson * 300 + step * 10, false, now, out stall); }
    now = now.AddSeconds(20);
    var d = p.Evaluate(Video((lesson + 1) * 300, (lesson + 1) * 300, false, true), false, now);
    if (d.Action == AdvanceAction.NextLesson) { advanced++; p.RecordAdvance(now); }
   }
   Assert(advanced == 3, "advanced " + advanced);
   Assert(p.RecordedAdvances == 3, "recorded " + p.RecordedAdvances);
  });

  W("RESULT: " + passed + " passed, " + failed + " failed.");
  return failed == 0 ? 0 : 1;
 }
}