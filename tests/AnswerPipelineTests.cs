using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using CoursePilot;
using CoursePilot.Answering;

class AnswerPipelineTests {
 static int passed, failed; static readonly StringBuilder report = new StringBuilder();
 static void Check(string name, Action test) { try { test(); passed++; W("PASS " + name); } catch (Exception ex) { failed++; W("FAIL " + name + ": " + ex.Message); } }
 static void W(string t) { Console.WriteLine(t); report.AppendLine(t); }
 static void Assert(bool ok, string msg) { if (!ok) throw new Exception(msg); }
 static Bitmap Noise(int w, int h, int seed) { var b = new Bitmap(w, h); var rnd = new Random(seed); for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) b.SetPixel(x, y, Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256))); return b; }
 static AiAnswer Raw(int px, int py, double conf) {
  var a = new AiAnswer(); a.Question = "题目"; a.Answer = "A"; a.Explanation = "说明"; a.Confidence = conf;
  var p = new AnswerPoint(); p.Label = "A"; p.X = px; p.Y = py; p.Text = "";
  a.Points.Add(p);
  return a;
 }

 sealed class FakeWebHost : IWebAnswerHost {
  public Size Viewport = new Size(1280, 800);
  public Size Size { get { return Viewport; } }
  public List<string> Actions = new List<string>();
  public string ClipboardText = ""; public string PendingReply = "";
  public void Activate() { Actions.Add("activate"); }
  public void Click(Point p) { Actions.Add("click:" + p.X + "," + p.Y); if (p == new Point(900, 700) && !string.IsNullOrEmpty(PendingReply)) ClipboardText = PendingReply; }
  public void PasteImage(Bitmap image) { Actions.Add("paste-image:" + image.Width + "x" + image.Height); }
  public void PasteText(string text) { Actions.Add("paste-text"); LastPrompt = text; }
  public string ReadClipboard() { return ClipboardText; }
  public void Delay(int ms) { Actions.Add("delay:" + ms); }
  public string LastPrompt = "";
 }

 [STAThread] static int Main(string[] args) {
  W("Answer pipeline verification " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

  Check("small image is not resized", delegate {
   using (var bmp = Noise(320, 200, 1)) { var p = ImagePrep.Prepare(bmp); Assert(p.Width == 320 && p.Height == 200, p.ToString()); Assert(p.MediaType == "image/png", p.MediaType); Assert(p.DataUrl.StartsWith("data:image/png;base64,"), "data url"); }
  });
  Check("large image is scaled to 1600 long edge", delegate {
   using (var bmp = Noise(3200, 1600, 2)) { var p = ImagePrep.Prepare(bmp); Assert(p.Width == 1600 && p.Height == 800, p.ToString()); Assert(p.OriginalWidth == 3200, "original width"); }
  });
  Check("unfit size throws with readable message", delegate {
   using (var bmp = Noise(800, 600, 3)) { try { ImagePrep.Prepare(bmp, 400, 200); throw new Exception("should fail"); } catch (InvalidOperationException ex) { Assert(ex.Message.Contains("过大"), ex.Message); } }
  });
  Check("points map into question region", delegate {
   var region = new Rectangle(100, 50, 500, 300);
   var o = AnswerMapping.ToOutcome(Raw(500, 500, 0.9), region, 0.75);
   Assert(o.Points.Count == 1, "points");
   Assert(o.Points[0].Point.X == 100 + 250, "x " + o.Points[0].Point.X);
   Assert(o.Points[0].Point.Y == 50 + 150, "y " + o.Points[0].Point.Y);
  });
  Check("edge coordinates map to region bounds", delegate {
   var region = new Rectangle(10, 20, 101, 51);
   var o = AnswerMapping.ToOutcome(Raw(1000, 1000, 0.9), region, 0.75);
   Assert(o.Points[0].Point.X == 10 + 100, "x " + o.Points[0].Point.X);
   Assert(o.Points[0].Point.Y == 20 + 50, "y " + o.Points[0].Point.Y);
  });
  Check("empty points require review", delegate {
   var a = new AiAnswer(); a.Answer = "A"; a.Confidence = 0.99;
   var o = AnswerMapping.ToOutcome(a, new Rectangle(0, 0, 100, 100), 0.75);
   Assert(o.NeedsReview, "should need review"); Assert(o.ReviewReason.Contains("没有给出"), o.ReviewReason);
  });
  Check("low confidence requires review", delegate {
   var o = AnswerMapping.ToOutcome(Raw(500, 500, 0.5), new Rectangle(0, 0, 100, 100), 0.75);
   Assert(o.NeedsReview, "should need review"); Assert(o.ReviewReason.Contains("0.50"), o.ReviewReason);
  });
  Check("high confidence needs no review", delegate {
   var o = AnswerMapping.ToOutcome(Raw(500, 500, 0.92), new Rectangle(0, 0, 100, 100), 0.75);
   Assert(!o.NeedsReview, "should not need review: " + o.ReviewReason);
  });
  Check("applier blocks duplicate apply", delegate {
   var a = new AnswerApplier(); Assert(a.CanApply(), "initial"); a.MarkApplied(); Assert(!a.CanApply(), "after apply"); try { a.MarkApplied(); throw new Exception("should fail"); } catch (InvalidOperationException) { }
  });
  Check("applier locks after failure and resets with new screenshot", delegate {
   var a = new AnswerApplier(); a.MarkFailed("目标位置失效"); Assert(!a.CanApply(), "locked"); Assert(a.Failure.Contains("失效"), a.Failure);
   a.ResetWithNewScreenshot(); Assert(a.CanApply(), "reset");
  });
  Check("reset without failure is rejected", delegate {
   var a = new AnswerApplier(); try { a.ResetWithNewScreenshot(); throw new Exception("should fail"); } catch (InvalidOperationException) { }
  });
  Check("prompt carries this round nonce", delegate {
   string nonce = WebAnswerFlow.NewNonce();
   Assert(nonce.Length == 12, "nonce " + nonce);
   string prompt = WebAnswerFlow.BuildPrompt("基础提示", nonce);
   Assert(prompt.Contains(nonce), "nonce in prompt"); Assert(prompt.Contains("0-1000"), "coordinate rule");
  });
  Check("reply verification rejects old rounds", delegate {
   string nonce = "abc123def456";
   Assert(WebAnswerFlow.VerifyReply("{\"answer\":\"A\"} " + nonce, nonce), "fresh reply");
   Assert(!WebAnswerFlow.VerifyReply("{\"answer\":\"A\"}", nonce), "old reply must be rejected");
   Assert(!WebAnswerFlow.VerifyReply(null, nonce), "null");
  });
  Check("web flow runs the expected action sequence", delegate {
   var host = new FakeWebHost();
   string nonce = "nonce1234567";
   host.PendingReply = "{\"answer\":\"A\",\"points\":[]} " + nonce;
   var s = new WebAnswerSettings(); s.InputPoint = new Point(100, 100); s.SendPoint = new Point(200, 200); s.CopyPoint = new Point(900, 700); s.WaitSeconds = 5;
   using (var q = new Bitmap(300, 200)) {
    string reply = WebAnswerFlow.Run(host, q, s, nonce, null);
    Assert(reply.Contains(nonce), "reply");
    Assert(host.Actions.Contains("paste-image:300x200"), "image pasted");
    Assert(host.Actions.Contains("paste-text"), "prompt pasted");
    Assert(host.LastPrompt.Contains(nonce), "prompt nonce");
   }
  });
  Check("web flow rejects stale clipboard as timeout", delegate {
   var host = new FakeWebHost();
   host.PendingReply = "{\"answer\":\"OLD\"}";
   var s = new WebAnswerSettings(); s.InputPoint = new Point(1, 1); s.SendPoint = new Point(2, 2); s.CopyPoint = new Point(900, 700); s.WaitSeconds = 1;
   using (var q = new Bitmap(100, 100)) {
    try { WebAnswerFlow.Run(host, q, s, "nonce9999999", null); throw new Exception("should fail"); }
    catch (TimeoutException ex) { Assert(ex.Message.Contains("旧回复") || ex.Message.Contains("超时"), ex.Message); }
   }
  });
  Check("web flow rejects size change", delegate {
   var host = new FakeWebHost(); host.Viewport = new Size(1000, 700);
   var s = new WebAnswerSettings(); s.InputPoint = new Point(1, 1); s.SendPoint = new Point(2, 2); s.CopyPoint = new Point(3, 3);
   using (var q = new Bitmap(100, 100)) {
    try { WebAnswerFlow.Run(host, q, s, "nonce", null); throw new Exception("should fail"); }
    catch (InvalidOperationException ex) { Assert(ex.Message.Contains("尺寸"), ex.Message); }
   }
  });
  Check("web flow requires calibrated points", delegate {
   var host = new FakeWebHost(); var s = new WebAnswerSettings();
   using (var q = new Bitmap(100, 100)) {
    try { WebAnswerFlow.Run(host, q, s, "nonce", null); throw new Exception("should fail"); }
    catch (InvalidOperationException ex) { Assert(ex.Message.Contains("标定"), ex.Message); }
   }
  });

  W("RESULT: " + passed + " passed, " + failed + " failed.");
  return failed == 0 ? 0 : 1;
 }
}