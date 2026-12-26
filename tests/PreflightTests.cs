using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using CoursePilot;
using CoursePilot.Coaching;

class PreflightTests {
 static int passed, failed; static readonly StringBuilder report = new StringBuilder();
 static void Check(string name, Action test) { try { test(); passed++; W("PASS " + name); } catch (Exception ex) { failed++; W("FAIL " + name + ": " + ex.Message); } }
 static void W(string t) { Console.WriteLine(t); report.AppendLine(t); }
 static void Assert(bool ok, string msg) { if (!ok) throw new Exception(msg); }

 static TaskProfile Task() {
  var p = new TaskProfile(); p.Name = "测试任务";
  var s = new TaskStep(); s.Name = "播放"; s.Enabled = true; s.Proof = "fp-1"; s.Action = "click";
  p.Steps.Add(s);
  return p;
 }
 static PreflightContext Ctx() {
  var c = new PreflightContext();
  c.Bound = true; c.ViewportWidth = 1280; c.ViewportHeight = 800;
  c.Screenshot = new Bitmap(1280, 800);
  c.Capture = CaptureMethod.BrowserCdp; c.Input = InputMethod.BrowserCdp;
  c.Task = Task();
  return c;
 }
 static PreflightItem Find(List<PreflightItem> items, string id) { foreach (var i in items) if (i.Id == id) return i; throw new Exception("missing item " + id); }

 [STAThread] static int Main(string[] args) {
  W("Preflight verification " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

  Check("ok context returns 8 items", delegate {
   var items = Preflight.Run(Ctx());
   Assert(items.Count == 8, "count " + items.Count);
   var ids = new List<string>(); foreach (var i in items) ids.Add(i.Id);
   Assert(ids.Distinct().Count() == 8, "ids not unique");
   foreach (var i in items) Assert(i.Level == CheckLevel.Ok, i.Id + " not ok: " + i.Message);
   Assert(Preflight.CanStart(items), "should be able to start");
  });

  Check("unbound blocks start", delegate {
   var c = Ctx(); c.Bound = false;
   var items = Preflight.Run(c);
   Assert(Find(items, "bound").Level == CheckLevel.Error, "bound level");
   Assert(!Preflight.CanStart(items), "should block");
   Assert(!string.IsNullOrEmpty(Find(items, "bound").Fix), "fix hint missing");
  });

  Check("wrong viewport blocks start", delegate {
   var c = Ctx(); c.ViewportWidth = 1600;
   var items = Preflight.Run(c);
   Assert(Find(items, "viewport").Level == CheckLevel.Error, "viewport");
   Assert(Find(items, "viewport").Message.Contains("1600"), "message");
  });

  Check("missing screenshot blocks start", delegate {
   var c = Ctx(); c.Screenshot = null;
   var items = Preflight.Run(c);
   Assert(Find(items, "capture").Level == CheckLevel.Error, "capture");
  });

  Check("screenshot size mismatch blocks start", delegate {
   var c = Ctx(); c.Screenshot = new Bitmap(800, 600);
   var items = Preflight.Run(c);
   Assert(Find(items, "capture").Level == CheckLevel.Error, "capture size");
  });

  Check("no enabled steps blocks start", delegate {
   var c = Ctx(); c.Task = new TaskProfile();
   var items = Preflight.Run(c);
   Assert(Find(items, "steps").Level == CheckLevel.Error, "steps");
  });

  Check("missing proof blocks start and names step", delegate {
   var c = Ctx(); c.Task.Steps[0].Proof = "";
   var items = Preflight.Run(c);
   var item = Find(items, "proof");
   Assert(item.Level == CheckLevel.Error, "proof level");
   Assert(item.Message.Contains("播放"), "message should name step: " + item.Message);
  });

  Check("pair mismatch blocks start", delegate {
   var c = Ctx(); c.Capture = CaptureMethod.PrintWindow;
   var items = Preflight.Run(c);
   Assert(Find(items, "pair").Level == CheckLevel.Error, "pair");
  });

  Check("missing guard image blocks start", delegate {
   var c = Ctx(); c.Task.Steps[0].GuardPath = Path.Combine(Path.GetTempPath(), "no-such-guard.png");
   var items = Preflight.Run(c);
   Assert(Find(items, "guard").Level == CheckLevel.Error, "guard");
  });

  Check("stop as first step blocks start", delegate {
   var c = Ctx(); c.Task.Steps[0].Action = "stop";
   var items = Preflight.Run(c);
   Assert(Find(items, "stop").Level == CheckLevel.Error, "stop");
  });

  Check("summary counts are readable", delegate {
   var items = Preflight.Run(Ctx());
   string s = Preflight.Summary(items);
   Assert(s.Contains("通过 8"), "summary " + s);
  });

  Check("all items have titles and messages", delegate {
   foreach (var i in Preflight.Run(Ctx())) { Assert(!string.IsNullOrEmpty(i.Title), "title"); Assert(!string.IsNullOrEmpty(i.Message), "message"); }
  });

  Check("can start is false when any item is error", delegate {
   var items = Preflight.Run(Ctx());
   items.Add(new PreflightItem { Id = "x", Title = "x", Level = CheckLevel.Error });
   Assert(!Preflight.CanStart(items), "should block");
  });

  W("RESULT: " + passed + " passed, " + failed + " failed.");
  return failed == 0 ? 0 : 1;
 }
}