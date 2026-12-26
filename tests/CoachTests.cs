using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using CoursePilot;
using CoursePilot.Coaching;

class CoachTests {
 static int passed, failed; static readonly StringBuilder report = new StringBuilder();
 static void Check(string name, Action test) { try { test(); passed++; W("PASS " + name); } catch (Exception ex) { failed++; W("FAIL " + name + ": " + ex.Message); } }
 static void W(string t) { Console.WriteLine(t); report.AppendLine(t); }
 static void Assert(bool ok, string msg) { if (!ok) throw new Exception(msg); }

 static Bitmap Template() {
  var bmp = new Bitmap(40, 24);
  var rnd = new Random(1234);
  for (int y = 0; y < 24; y++) for (int x = 0; x < 40; x++) bmp.SetPixel(x, y, Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256)));
  return bmp;
 }
 static Bitmap Scene(Bitmap template, Point[] spots) {
  var scene = new Bitmap(400, 300);
  using (var g = Graphics.FromImage(scene)) {
   g.Clear(Color.White);
   foreach (var p in spots) g.DrawImageUnscaled(template, p.X, p.Y);
  }
  return scene;
 }

 [STAThread] static int Main(string[] args) {
  W("Coach verification " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
  using (var template = Template()) {
   var spots = new Point[] { new Point(30, 40), new Point(200, 60), new Point(120, 200) };
   using (var scene = Scene(template, spots)) {
    Check("finds multiple candidates", delegate {
     var list = Coach.Top(scene, template, Rectangle.Empty, 0.85, 5);
     Assert(list.Count >= 3, "candidates " + list.Count);
    });
    Check("candidates are ordered by score", delegate {
     var list = Coach.Top(scene, template, Rectangle.Empty, 0.85, 5);
     for (int i = 1; i < list.Count; i++) Assert(list[i - 1].Score >= list[i].Score - 1e-9, "order broken");
    });
    Check("candidate positions are near planted spots", delegate {
     var list = Coach.Top(scene, template, Rectangle.Empty, 0.85, 5);
     int matched = 0;
     foreach (var p in spots) foreach (var c in list) if (Math.Abs(c.Bounds.X - p.X) <= 2 && Math.Abs(c.Bounds.Y - p.Y) <= 2) { matched++; break; }
     Assert(matched == 3, "matched " + matched);
    });
    Check("max limit respected", delegate {
     var list = Coach.Top(scene, template, Rectangle.Empty, 0.85, 1);
     Assert(list.Count == 1, "count " + list.Count);
    });
   }
   Check("no false positive when template absent", delegate {
    using (var blank = new Bitmap(400, 300)) { using (var g = Graphics.FromImage(blank)) g.Clear(Color.White); var list = Coach.Top(blank, template, Rectangle.Empty, 0.85, 5); Assert(list.Count == 0, "count " + list.Count); }
   });
   Check("separability of single candidate is 1", delegate {
    var list = new List<Candidate>(); list.Add(new Candidate { Score = 0.9 });
    Assert(Math.Abs(Coach.Separability(list) - 1) < 1e-9, "sep");
   });
   Check("separability of two candidates is score gap", delegate {
    var list = new List<Candidate>(); list.Add(new Candidate { Score = 0.95 }); list.Add(new Candidate { Score = 0.85 });
    Assert(Math.Abs(Coach.Separability(list) - 0.1) < 1e-9, "sep " + Coach.Separability(list));
   });
   Check("verdict confident for unique high score", delegate {
    var list = new List<Candidate>(); list.Add(new Candidate { Score = 0.95 });
    Assert(Coach.Verdict(list, 0.06) == "confident", "verdict");
   });
   Check("verdict weak for close competitors", delegate {
    var list = new List<Candidate>(); list.Add(new Candidate { Score = 0.95 }); list.Add(new Candidate { Score = 0.93 });
    Assert(Coach.Verdict(list, 0.06) == "weak", "verdict");
   });
   Check("verdict none for empty list", delegate { Assert(Coach.Verdict(new List<Candidate>(), 0.06) == "none", "verdict"); });
   Check("conclusion text is human readable", delegate {
    var one = new List<Candidate>(); one.Add(new Candidate { Score = 0.95 });
    Assert(Coach.Conclusion(one, 0.06).Contains("认得出"), "confident text");
    var two = new List<Candidate>(); two.Add(new Candidate { Score = 0.95 }); two.Add(new Candidate { Score = 0.94 });
    Assert(Coach.Conclusion(two, 0.06).Contains("不太明显"), "weak text");
    Assert(Coach.Conclusion(new List<Candidate>(), 0.06).Contains("没找到"), "none text");
   });
   Check("crop returns requested size", delegate {
    using (var scene = Scene(template, spots)) using (var crop = Coach.Crop(scene, new Rectangle(30, 40, 40, 24))) { Assert(crop.Width == 40 && crop.Height == 24, "size " + crop.Size); }
   });
   Check("crop rejects too small region", delegate {
    using (var scene = Scene(template, spots)) { try { Coach.Crop(scene, new Rectangle(1, 1, 2, 2)); throw new Exception("should fail"); } catch (InvalidOperationException) { } }
   });
   Check("evidence fingerprint is stable and viewport sensitive", delegate {
    string a = EvidenceCard.FingerprintOf(template, 1280, 800);
    string b = EvidenceCard.FingerprintOf(template, 1280, 800);
    string c = EvidenceCard.FingerprintOf(template, 1600, 900);
    Assert(a.Length == 64, "len " + a.Length);
    Assert(a == b, "not stable");
    Assert(a != c, "viewport not part of fingerprint");
   });
   Check("evidence card save and load round trip", delegate {
    var list = new List<Candidate>(); list.Add(new Candidate { Score = 0.93, Bounds = new Rectangle(10, 20, 30, 40) });
    var card = EvidenceCard.Create("任务", "播放", 1280, 800, list, template, "t.png");
    string path = Path.Combine(Path.GetTempPath(), "csp-evidence-" + Guid.NewGuid().ToString("N") + ".txt");
    card.Save(path);
    var back = EvidenceCard.Load(path);
    Assert(back.TaskName == "任务" && back.StepName == "播放", "names");
    Assert(Math.Abs(back.Score - 0.93) < 0.001, "score");
    Assert(back.ViewportWidth == 1280 && back.ViewportHeight == 800, "viewport");
    Assert(back.Fingerprint == card.Fingerprint, "fingerprint");
   });
   Check("evidence card records candidate count", delegate {
    var list = new List<Candidate>(); list.Add(new Candidate { Score = 0.9 }); list.Add(new Candidate { Score = 0.8 });
    var card = EvidenceCard.Create("t", "s", 1280, 800, list, template, "");
    Assert(card.CandidateCount == 2, "count " + card.CandidateCount);
    Assert(card.Separability > 0.09 && card.Separability < 0.11, "sep " + card.Separability);
   });
  }
  W("RESULT: " + passed + " passed, " + failed + " failed.");
  return failed == 0 ? 0 : 1;
 }
}