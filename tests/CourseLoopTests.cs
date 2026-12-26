using System;
using System.Drawing;
using System.Text;
using CoursePilot.Course;

class CourseLoopTests {
 static int passed, failed; static readonly StringBuilder report = new StringBuilder();
 static void Check(string name, Action test) { try { test(); passed++; W("PASS " + name); } catch (Exception ex) { failed++; W("FAIL " + name + ": " + ex.Message); } }
 static void W(string t) { Console.WriteLine(t); report.AppendLine(t); }
 static void Assert(bool ok, string msg) { if (!ok) throw new Exception(msg); }
 static VideoSample Video(double time, double duration, bool paused, bool ended) { var v = new VideoSample(); v.HasVideo = true; v.Time = time; v.Duration = duration; v.Paused = paused; v.Ended = ended; v.ReadyState = 4; return v; }
 static Bitmap Frame(int offset) { var b = new Bitmap(320, 180); using (var g = Graphics.FromImage(b)) { g.Clear(Color.White); g.FillRectangle(Brushes.Black, 20 + offset, 20, 80, 80); } return b; }

 [STAThread] static int Main(string[] args) {
  W("CourseLoop verification " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
  var t0 = new DateTime(2026, 11, 17, 10, 0, 0);

  Check("playing does nothing", delegate {
   var probe = new FakeVideoProbe(); probe.Current = Video(10, 600, false, false);
   var act = new RecordingActuator(); var loop = new CourseLoop(); loop.Probe = probe; loop.Actuator = act;
   var r = loop.Tick(t0);
   Assert(r.State == CourseState.Playing, r.ToString()); Assert(!r.Acted, "should not act"); Assert(act.Calls.Count == 0, "calls " + act.Calls.Count);
  });

  Check("paused asks play once per stall window", delegate {
   var probe = new FakeVideoProbe(); probe.Current = Video(10, 600, true, false);
   var act = new RecordingActuator(); var loop = new CourseLoop(); loop.Probe = probe; loop.Actuator = act;
   var r = loop.Tick(t0);
   Assert(act.Calls.Count == 1 && act.Calls[0] == "play", string.Join(",", act.Calls));
   Assert(r.Action == AdvanceAction.KeepAlivePlay, r.ToString());
  });

  Check("keepalive ladder escalates", delegate {
   var probe = new FakeVideoProbe(); probe.Current = Video(10, 600, false, false);
   var act = new RecordingActuator(); var loop = new CourseLoop(); loop.Probe = probe; loop.Actuator = act;
   loop.Tick(t0);
   loop.Tick(t0.AddSeconds(8));
   loop.Tick(t0.AddSeconds(16));
   loop.Tick(t0.AddSeconds(24));
   loop.Tick(t0.AddSeconds(32));
   string joined = string.Join(",", act.Calls);
   Assert(act.Calls.Contains("play"), joined);
   Assert(act.Calls.Contains("muted-play"), joined);
   Assert(act.Calls.Contains("click-play-button"), joined);
   Assert(joined.Contains("alert:"), joined);
  });

  Check("progress resets ladder", delegate {
   var probe = new FakeVideoProbe(); probe.Current = Video(10, 600, false, false);
   var act = new RecordingActuator(); var loop = new CourseLoop(); loop.Probe = probe; loop.Actuator = act;
   loop.Tick(t0); loop.Tick(t0.AddSeconds(8));
   int afterStall = act.Calls.Count;
   probe.Current = Video(30, 600, false, false);
   var r = loop.Tick(t0.AddSeconds(9));
   Assert(act.Calls.Count == afterStall, "no new calls after progress"); Assert(r.KeepAlive == KeepAliveStep.None, r.ToString());
  });

  Check("lesson done clicks next and verifies change", delegate {
   var probe = new FakeVideoProbe(); probe.Current = Video(600, 600, false, true);
   var act = new RecordingActuator(); var loop = new CourseLoop(); loop.Probe = probe; loop.Actuator = act;
   int n = 0; loop.Capture = delegate { n++; return Frame(n * 60); };
   var r = loop.Tick(t0);
   Assert(r.Action == AdvanceAction.NextLesson, r.ToString());
   Assert(act.Calls.Count == 1 && act.Calls[0] == "next", string.Join(",", act.Calls));
   Assert(r.Verified, "should verify page changed");
  });

  Check("dedup blocks second next click", delegate {
   var probe = new FakeVideoProbe(); probe.Current = Video(600, 600, false, true);
   var act = new RecordingActuator(); var loop = new CourseLoop(); loop.Probe = probe; loop.Actuator = act;
   int n = 0; loop.Capture = delegate { n++; return Frame(n * 60); };
   loop.Tick(t0);
   var r = loop.Tick(t0.AddSeconds(5));
   Assert(act.Calls.Count == 1, "calls " + act.Calls.Count);
   Assert(r.Reason.Contains("冷却"), r.Reason);
  });

  Check("unchanged page reports unverified", delegate {
   var probe = new FakeVideoProbe(); probe.Current = Video(600, 600, false, true);
   var act = new RecordingActuator(); var loop = new CourseLoop(); loop.Probe = probe; loop.Actuator = act;
   loop.Capture = delegate { return Frame(0); };
   var r = loop.Tick(t0);
   Assert(!r.Verified, "should be unverified"); Assert(loop.UnverifiedNext == 1, "counter " + loop.UnverifiedNext); Assert(r.Reason.Contains("未变化"), r.Reason);
  });

  Check("quiz evidence goes back to study", delegate {
   var probe = new FakeVideoProbe(); probe.Current = Video(10, 600, false, false);
   var act = new RecordingActuator(); var loop = new CourseLoop(); loop.Probe = probe; loop.Actuator = act; loop.QuizEvidenceDetected = true;
   var r = loop.Tick(t0);
   Assert(r.State == CourseState.QuizPage, r.ToString());
   Assert(act.Calls.Count == 1 && act.Calls[0] == "back-to-study", string.Join(",", act.Calls));
  });

  Check("rate limit stops further next clicks", delegate {
   var probe = new FakeVideoProbe(); probe.Current = Video(600, 600, false, true);
   var act = new RecordingActuator(); var loop = new CourseLoop(); loop.Probe = probe; loop.Actuator = act;
   int n = 0; loop.Capture = delegate { n++; return Frame((n % 2) * 60); };   // 帧一直有变化（2026-12-20：只有验证通过才记账）
   loop.MaxUnverifiedInARow = 99;
   for (int i = 0; i < 8; i++) loop.Tick(t0.AddSeconds(i * 20));
   int clicks = 0; foreach (var c in act.Calls) if (c == "next") clicks++;
   var r = loop.Tick(t0.AddSeconds(170));
   int after = 0; foreach (var c in act.Calls) if (c == "next") after++;
   Assert(after == clicks, "should not click after limit");
   Assert(r.Reason.Contains("上限"), r.Reason);
  });


  Check("null probe is safe", delegate {
   var loop = new CourseLoop(); var act = new RecordingActuator(); loop.Actuator = act;
   var r = loop.Tick(t0);
   Assert(r.State == CourseState.Unknown, r.ToString()); Assert(act.Calls.Count == 0, "no calls");
  });

  Check("summary reports counters", delegate {
   var probe = new FakeVideoProbe(); probe.Current = Video(10, 600, true, false);
   var loop = new CourseLoop(); loop.Probe = probe; loop.Actuator = new RecordingActuator();
   loop.Tick(t0);
   string s = loop.Summary();
   Assert(s.Contains("play=1"), s); Assert(s.Contains("tick=1"), s);
  });

  Check("verifier rejects size mismatch", delegate {
   var v = new FrameDiffVerifier();
   using (var a = new Bitmap(100, 100)) using (var b = new Bitmap(120, 120)) { Assert(!v.NextSucceeded(a, b), "size mismatch"); }
  });

  Check("verifier ignores center-only motion", delegate {
   var v = new FrameDiffVerifier();
   using (var a = new Bitmap(320, 180)) using (var b = new Bitmap(320, 180)) {
    using (var ga = Graphics.FromImage(a)) { ga.Clear(Color.White); ga.FillRectangle(Brushes.Black, 80, 70, 60, 40); }
    using (var gb = Graphics.FromImage(b)) { gb.Clear(Color.White); gb.FillRectangle(Brushes.Black, 160, 70, 60, 40); }
    Assert(!v.NextSucceeded(a, b), "center motion should not count as page change");
   }
  });

  Check("verifier detects top strip change", delegate {
   var v = new FrameDiffVerifier();
   using (var a = new Bitmap(320, 180)) using (var b = new Bitmap(320, 180)) {
    using (var ga = Graphics.FromImage(a)) ga.Clear(Color.White);
    using (var gb = Graphics.FromImage(b)) { gb.Clear(Color.White); gb.FillRectangle(Brushes.Black, 0, 0, 320, 14); }
    Assert(v.NextSucceeded(a, b), "top strip change should count as page change");
   }
  });

  Check("verifier accepts clear change", delegate {
   var v = new FrameDiffVerifier();
   using (var a = Frame(0)) using (var b = Frame(120)) { Assert(v.NextSucceeded(a, b), "should detect change"); }
  });

  W("RESULT: " + passed + " passed, " + failed + " failed.");
  return failed == 0 ? 0 : 1;
 }
}