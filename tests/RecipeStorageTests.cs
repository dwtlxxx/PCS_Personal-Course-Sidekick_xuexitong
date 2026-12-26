using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using CoursePilot;
using CoursePilot.Storage;

class RecipeStorageTests {
 static int passed, failed; static readonly StringBuilder report = new StringBuilder();
 static void Check(string name, Action test) { try { test(); passed++; Write("PASS " + name); } catch (Exception ex) { failed++; Write("FAIL " + name + ": " + ex.Message); } }
 static void Write(string text) { Console.WriteLine(text); report.AppendLine(text); }
 static void Assert(bool ok, string message) { if (!ok) throw new Exception(message); }
 static string TempDir() { string d = Path.Combine(Path.GetTempPath(), "csp-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }
 static string MakePng(string dir, string name, int seed) {
  string path = Path.Combine(dir, name);
  using (var bmp = new Bitmap(48, 32)) {
   var rnd = new Random(seed);
   for (int y = 0; y < 32; y++) for (int x = 0; x < 48; x++) bmp.SetPixel(x, y, Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256)));
   bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
  }
  return path;
 }
 static TaskProfile SampleProfile(string templatePath) {
  var p = new TaskProfile();
  p.Id = "demo-1"; p.Name = "示例任务"; p.Platform = "超星学习通"; p.Url = "https://www.chaoxing.com";
  p.Notes = "说明"; p.Loop = false; p.MaxRounds = 7; p.MaxIdleRounds = 9; p.PollIntervalMs = 1800; p.Calibrated = true;
  var s = new TaskStep();
  s.Name = "播放"; s.Enabled = true; s.Role = "play"; s.Observe = "video"; s.Action = "click"; s.RecognitionMethod = "gray";
  s.TemplatePath = templatePath; s.Threshold = 0.9; s.Region = new Rectangle(1, 2, 30, 40);
  s.ReferenceWidth = 1280; s.ReferenceHeight = 800; s.ClickPoint = new Point(5, 6);
  s.UseFixedPoint = true; s.FallbackToPoint = true; s.TimeoutSeconds = 4; s.DelayMs = 1200; s.CooldownSeconds = 20; s.ScrollDelta = -300; s.Text = "文字"; s.StopOnFailure = true;
  p.Steps.Add(s);
  return p;
 }
 [STAThread] static int Main(string[] args) {
  Write("Recipe / storage verification " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
  string work = TempDir();
  string png = MakePng(work, "t.png", 7);

  Check("v3 xml round trip keeps profile fields", delegate {
   var p = SampleProfile(png);
   var doc = RecipeCodec.FromProfile(p, x => "assets/0.png");
   string xml = RecipeCodec.ToXml(doc).ToString(SaveOptions.None);
   var back = RecipeCodec.FromXml(xml);
   Assert(back.Mode == "CSP.RECIPE.3", "mode " + back.Mode);
   Assert(back.Name == "示例任务", "name"); Assert(back.Url == "https://www.chaoxing.com", "url");
   Assert(back.Loop == false, "loop"); Assert(back.MaxRounds == 7, "maxRounds"); Assert(back.MaxIdle == 9, "maxIdle"); Assert(back.Poll == 1800, "poll");
   Assert(back.Steps.Count == 1, "steps"); var s = back.Steps[0];
   Assert(s.Role == "play" && s.Observe == "video", "role/observe");
   Assert(Math.Abs(s.Threshold - 0.9) < 0.001, "threshold " + s.Threshold);
   Assert(s.Region == "1,2,30,40", "region " + s.Region); Assert(s.Size == "1280,800", "size"); Assert(s.Point == "5,6", "point");
   Assert(s.Fixed && s.Fallback && s.StopFail, "flags"); Assert(s.Timeout == 4 && s.Delay == 1200 && s.Cooldown == 20 && s.Scroll == -300, "timings");
   Assert(s.Text == "文字", "text"); Assert(s.Template == "assets/0.png", "asset ref");
  });

  Check("v2 mode is accepted and new fields default", delegate {
   string xml = "<recipe mode=\"CSP.RECIPE.2\" version=\"2\"><name>旧任务</name><platform>超星学习通</platform><steps><step><name>旧步骤</name><action>click</action><recognition>gray</recognition><threshold>0.88</threshold><size>1280,800</size><point>-1,-1</point></step></steps></recipe>";
   var doc = RecipeCodec.FromXml(xml);
   Assert(doc.Mode == "CSP.RECIPE.3", "upgraded mode");
   Assert(doc.Name == "旧任务" && doc.Steps.Count == 1, "fields");
   Assert(doc.Steps[0].Role == "" && doc.Steps[0].Observe == "", "new fields default empty");
  });

  Check("unknown action falls back to click", delegate {
   string xml = "<recipe mode=\"CSP.RECIPE.3\"><steps><step><name>s</name><action>teleport</action></step></steps></recipe>";
   var doc = RecipeCodec.FromXml(xml);
   var p = RecipeCodec.ToProfile(doc, x => "");
   Assert(p.Steps[0].Action == "click", "action " + p.Steps[0].Action);
  });

  Check("bad root rejected with clear message", delegate {
   try { RecipeCodec.FromXml("<root/>"); throw new Exception("should fail"); }
   catch (InvalidDataException ex) { Assert(ex.Message.Contains("recipe"), "message " + ex.Message); }
  });

  Check("unknown mode rejected with clear message", delegate {
   try { RecipeCodec.FromXml("<recipe mode=\"CSP.RECIPE.9\"><steps/></recipe>"); throw new Exception("should fail"); }
   catch (InvalidDataException ex) { Assert(ex.Message.Contains("CSP.RECIPE.9"), "message"); }
  });

  Check("too many steps rejected", delegate {
   var sb = new StringBuilder("<recipe mode=\"CSP.RECIPE.3\"><steps>");
   for (int i = 0; i < 201; i++) sb.Append("<step><name>s</name></step>");
   sb.Append("</steps></recipe>");
   try { RecipeCodec.FromXml(sb.ToString()); throw new Exception("should fail"); }
   catch (InvalidDataException ex) { Assert(ex.Message.Contains("200"), "message"); }
  });

  Check("package save/load round trip", delegate {
   var p = SampleProfile(png);
   string pkg = Path.Combine(work, "demo.csp-task");
   RecipePackage.Save(p, pkg);
   Assert(File.Exists(pkg), "package exists");
   var loaded = RecipePackage.Load(pkg);
   Assert(loaded.Name == "示例任务" && loaded.Url == "https://www.chaoxing.com", "meta");
   Assert(loaded.Steps.Count == 1 && loaded.Steps[0].Role == "play", "step meta");
   Assert(loaded.Calibrated == false, "calibration reset");
   Assert(File.Exists(loaded.Steps[0].TemplatePath), "asset extracted");
  });

  Check("package dedupes identical assets", delegate {
   var p = SampleProfile(png); p.Steps[0].GuardPath = png; p.Steps[0].VerifyPath = png;
   string pkg = Path.Combine(work, "dedupe.csp-task");
   RecipePackage.Save(p, pkg);
   using (var zip = ZipFile.OpenRead(pkg)) {
    int assets = zip.Entries.Count(e => e.FullName.StartsWith("assets/"));
    Assert(assets == 1, "asset entries " + assets);
   }
  });

  Check("legacy task.ini package is imported", delegate {
   var p = SampleProfile(png);
   string legacy = Path.Combine(work, "legacy.coursepack");
   Store.Export(p, legacy);
   var loaded = RecipePackage.Load(legacy);
   Assert(loaded.Steps.Count == 1 && loaded.Steps[0].Name == "播放", "legacy step");
   Assert(loaded.Calibrated == false, "legacy calibration reset");
  });

  Check("legacy folder migration normalizes missing absolute path", delegate {
   string data = Path.Combine(work, "data"); Directory.CreateDirectory(data);
   string assets = Path.Combine(work, "assets", "chaoxing"); Directory.CreateDirectory(assets);
   File.Copy(png, Path.Combine(assets, "video_tab.png"), true);
   var p = SampleProfile(Path.Combine("D:\\Desktop\\gone", "video_tab.png"));
   Store.Atomic(Path.Combine(data, "task-0.ini"), Store.ProfileText(p, x => x));
   Store.Atomic(Path.Combine(data, "tasks.ini"), "count=1");
   var warnings = new List<string>();
   var list = RecipePackage.LoadLegacyFolder(data, warnings);
   Assert(list.Count == 1, "count " + list.Count);
   Assert(list[0].Id == "legacy-0", "id " + list[0].Id);
   Assert(list[0].Steps[0].TemplatePath.EndsWith("video_tab.png", StringComparison.OrdinalIgnoreCase), "template " + list[0].Steps[0].TemplatePath);
  });

  Check("missing template produces warning", delegate {
   string data = Path.Combine(work, "data2"); Directory.CreateDirectory(data);
   var p = SampleProfile(Path.Combine("D:\\Desktop\\gone", "absent.png"));
   Store.Atomic(Path.Combine(data, "task-0.ini"), Store.ProfileText(p, x => x));
   Store.Atomic(Path.Combine(data, "tasks.ini"), "count=1");
   var warnings = new List<string>();
   var list = RecipePackage.LoadLegacyFolder(data, warnings);
   Assert(list[0].Steps[0].TemplatePath == "", "template cleared");
   Assert(warnings.Count == 1 && warnings[0].Contains("absent.png"), "warning " + (warnings.Count > 0 ? warnings[0] : "none"));
  });

  Check("not a zip rejected", delegate {
   string bad = Path.Combine(work, "bad.csp-task"); File.WriteAllText(bad, "not a zip");
   try { RecipePackage.Load(bad); throw new Exception("should fail"); }
   catch (InvalidDataException) { }
  });

  Check("zip path traversal rejected", delegate {
   string evil = Path.Combine(work, "evil.csp-task");
   using (var f = new FileStream(evil, FileMode.Create)) using (var zip = new ZipArchive(f, ZipArchiveMode.Create)) {
    var r = zip.CreateEntry("recipe.xml"); using (var w = new StreamWriter(r.Open())) w.Write("<recipe mode=\"CSP.RECIPE.3\"><steps/></recipe>");
    zip.CreateEntry("../evil.txt");
   }
   try { RecipePackage.Load(evil); throw new Exception("should fail"); }
   catch (InvalidDataException ex) { Assert(ex.Message.Contains("越界") || ex.Message.Contains("不支持"), "message " + ex.Message); }
  });

  Check("unsupported entry rejected", delegate {
   string bad = Path.Combine(work, "extra.csp-task");
   using (var f = new FileStream(bad, FileMode.Create)) using (var zip = new ZipArchive(f, ZipArchiveMode.Create)) {
    var r = zip.CreateEntry("recipe.xml"); using (var w = new StreamWriter(r.Open())) w.Write("<recipe mode=\"CSP.RECIPE.3\"><steps/></recipe>");
    zip.CreateEntry("run.exe");
   }
   try { RecipePackage.Load(bad); throw new Exception("should fail"); }
   catch (InvalidDataException ex) { Assert(ex.Message.Contains("不支持"), "message " + ex.Message); }
  });

  Check("package without recipe rejected", delegate {
   string bad = Path.Combine(work, "empty.csp-task");
   using (var f = new FileStream(bad, FileMode.Create)) using (var zip = new ZipArchive(f, ZipArchiveMode.Create)) { zip.CreateEntry("assets/0.png"); }
   try { RecipePackage.Load(bad); throw new Exception("should fail"); }
   catch (InvalidDataException ex) { Assert(ex.Message.Contains("recipe.xml") || ex.Message.Contains("task.ini"), "message"); }
  });

  Check("real v1.1.0 sample coursepack loads", delegate {
   string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "samples");
   string sample = "";
   if (Directory.Exists(dir)) { string[] files = Directory.GetFiles(dir, "*.coursepack"); if (files.Length > 0) sample = files[0]; }
   if (string.IsNullOrEmpty(sample)) { Write("SKIP real sample not found in " + dir); return; }
   var loaded = RecipePackage.Load(sample);
   Assert(loaded.Steps.Count > 0, "steps " + loaded.Steps.Count);
   Assert(loaded.Calibrated == false, "calibration reset");
   Assert(!string.IsNullOrEmpty(loaded.Name), "name kept");
  });

  Write("RESULT: " + passed + " passed, " + failed + " failed.");
  return failed == 0 ? 0 : 1;
 }
}