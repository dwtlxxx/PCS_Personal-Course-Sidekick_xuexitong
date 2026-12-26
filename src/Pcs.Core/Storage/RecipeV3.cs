using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace CoursePilot.Storage {
 // v3 任务格式：CSP.RECIPE.3（可读 CSP.RECIPE.2）
 public sealed class RecipeStepDoc {
  public string Name = "新步骤"; public bool Enabled = true;
  public string Role = ""; public string Observe = ""; public string Proof = "";
  public string Action = "click"; public string Recognition = "gray"; public string Search = "";
  public string Template = ""; public string Guard = ""; public string Verify = "";
  public double Threshold = 0.88;
  public string Region = "0,0,0,0"; public string Size = "1280,800"; public string Point = "-1,-1";
  public bool Fixed = false; public bool Fallback = false;
  public int Timeout = 3; public int Delay = 1500; public int Cooldown = 15; public int Scroll = -450;
  public string Text = ""; public bool StopFail = false;
 }

 public sealed class RecipeDoc {
  public string Mode = RecipeCodec.Mode3; public int Version = 3;
  public string Id = ""; public string Name = "自定义任务"; public string Platform = "通用"; public string Url = ""; public string Notes = "";
  public bool Loop = true; public int MaxRounds = 1000; public int MaxIdle = 30; public int Poll = 2500; public bool Calibrated = false;
  public List<RecipeStepDoc> Steps = new List<RecipeStepDoc>();
  public List<string> Warnings = new List<string>();
 }

 public static class RecipeCodec {
  public const string Mode3 = "CSP.RECIPE.3";
  public const string Mode2 = "CSP.RECIPE.2";

  public static XElement ToXml(RecipeDoc d) {
   var root = new XElement("recipe",
    new XAttribute("mode", d.Mode),
    new XAttribute("version", d.Version.ToString(CultureInfo.InvariantCulture)),
    new XElement("id", d.Id),
    new XElement("name", d.Name),
    new XElement("platform", d.Platform),
    new XElement("url", d.Url),
    new XElement("notes", d.Notes),
    new XElement("loop", d.Loop ? "true" : "false"),
    new XElement("maxRounds", d.MaxRounds.ToString(CultureInfo.InvariantCulture)),
    new XElement("maxIdle", d.MaxIdle.ToString(CultureInfo.InvariantCulture)),
    new XElement("poll", d.Poll.ToString(CultureInfo.InvariantCulture)),
    new XElement("calibrated", d.Calibrated ? "true" : "false"));
   var steps = new XElement("steps");
   foreach (var s in d.Steps) {
    steps.Add(new XElement("step",
     new XAttribute("role", s.Role ?? ""),
     new XAttribute("observe", s.Observe ?? ""),
     new XAttribute("proof", s.Proof ?? ""),
     new XElement("name", s.Name),
     new XElement("enabled", s.Enabled ? "true" : "false"),
     new XElement("action", s.Action),
     new XElement("recognition", s.Recognition),
     new XElement("search", s.Search ?? ""),
     new XElement("template", s.Template ?? ""),
     new XElement("guard", s.Guard ?? ""),
     new XElement("verify", s.Verify ?? ""),
     new XElement("threshold", s.Threshold.ToString("0.###", CultureInfo.InvariantCulture)),
     new XElement("region", s.Region), new XElement("size", s.Size), new XElement("point", s.Point),
     new XElement("fixed", s.Fixed ? "true" : "false"),
     new XElement("fallback", s.Fallback ? "true" : "false"),
     new XElement("timeout", s.Timeout.ToString(CultureInfo.InvariantCulture)),
     new XElement("delay", s.Delay.ToString(CultureInfo.InvariantCulture)),
     new XElement("cooldown", s.Cooldown.ToString(CultureInfo.InvariantCulture)),
     new XElement("scroll", s.Scroll.ToString(CultureInfo.InvariantCulture)),
     new XElement("text", s.Text ?? ""),
     new XElement("stopFail", s.StopFail ? "true" : "false")));
   }
   root.Add(steps);
   return root;
  }

  public static RecipeDoc FromXml(string xml) {
   XDocument doc;
   try { doc = XDocument.Parse(xml); } catch (Exception ex) { throw new InvalidDataException("任务文件不是有效的 XML，可能已损坏：" + ex.Message); }
   if (doc.Root == null || doc.Root.Name.LocalName != "recipe") throw new InvalidDataException("任务文件的根节点不是 recipe，无法识别。");
   var root = doc.Root;
   string mode = (string)root.Attribute("mode") ?? "";
   if (mode != Mode3 && mode != Mode2) throw new InvalidDataException("任务格式版本无法识别（mode=" + mode + "）。仅支持 " + Mode3 + " 与 " + Mode2 + "。");
   var d = new RecipeDoc();
   d.Mode = Mode3; d.Version = 3;
   d.Id = Elem(root, "id", ""); d.Name = Elem(root, "name", "自定义任务"); d.Platform = Elem(root, "platform", "通用");
   d.Url = Elem(root, "url", ""); d.Notes = Elem(root, "notes", "");
   d.Loop = Bool(root, "loop", true); d.MaxRounds = Int(root, "maxRounds", 1000); d.MaxIdle = Int(root, "maxIdle", 30);
   d.Poll = Int(root, "poll", 2500); d.Calibrated = Bool(root, "calibrated", false);
   var steps = root.Element("steps");
   if (steps != null) {
    foreach (var e in steps.Elements("step")) {
     var s = new RecipeStepDoc();
     s.Role = (string)e.Attribute("role") ?? "";
     s.Observe = (string)e.Attribute("observe") ?? "";
     s.Proof = (string)e.Attribute("proof") ?? "";
     s.Name = Elem(e, "name", "新步骤"); s.Enabled = Bool(e, "enabled", true);
     s.Action = Elem(e, "action", "click"); s.Recognition = Elem(e, "recognition", "gray"); s.Search = Elem(e, "search", "");
     s.Template = Elem(e, "template", ""); s.Guard = Elem(e, "guard", ""); s.Verify = Elem(e, "verify", "");
     s.Threshold = Real(e, "threshold", 0.88);
     s.Region = Elem(e, "region", "0,0,0,0"); s.Size = Elem(e, "size", "1280,800"); s.Point = Elem(e, "point", "-1,-1");
     s.Fixed = Bool(e, "fixed", false); s.Fallback = Bool(e, "fallback", false);
     s.Timeout = Int(e, "timeout", 3); s.Delay = Int(e, "delay", 1500); s.Cooldown = Int(e, "cooldown", 15); s.Scroll = Int(e, "scroll", -450);
     s.Text = Elem(e, "text", ""); s.StopFail = Bool(e, "stopFail", false);
     d.Steps.Add(s);
    }
   }
   if (d.Steps.Count > 200) throw new InvalidDataException("任务步骤过多：每个任务最多 200 步。");
   return d;
  }

  public static RecipeDoc FromProfile(TaskProfile p, Func<string,string> assetRef) {
   var d = new RecipeDoc();
   d.Id = p.Id; d.Name = p.Name; d.Platform = p.Platform; d.Url = p.Url; d.Notes = p.Notes;
   d.Loop = p.Loop; d.MaxRounds = p.MaxRounds; d.MaxIdle = p.MaxIdleRounds; d.Poll = p.PollIntervalMs; d.Calibrated = p.Calibrated;
   foreach (var st in p.Steps) {
    var s = new RecipeStepDoc();
    s.Name = st.Name; s.Enabled = st.Enabled; s.Role = st.Role; s.Observe = st.Observe; s.Proof = st.Proof;
    s.Action = st.Action; s.Recognition = st.RecognitionMethod; s.Search = st.SearchText;
    s.Template = assetRef(st.TemplatePath); s.Guard = assetRef(st.GuardPath); s.Verify = assetRef(st.VerifyPath);
    s.Threshold = st.Threshold;
    s.Region = st.Region.X + "," + st.Region.Y + "," + st.Region.Width + "," + st.Region.Height;
    s.Size = st.ReferenceWidth + "," + st.ReferenceHeight;
    s.Point = st.ClickPoint.X + "," + st.ClickPoint.Y;
    s.Fixed = st.UseFixedPoint; s.Fallback = st.FallbackToPoint;
    s.Timeout = st.TimeoutSeconds; s.Delay = st.DelayMs; s.Cooldown = st.CooldownSeconds; s.Scroll = st.ScrollDelta;
    s.Text = st.Text; s.StopFail = st.StopOnFailure;
    d.Steps.Add(s);
   }
   return d;
  }

  public static TaskProfile ToProfile(RecipeDoc d, Func<string,string> assetPath) {
   var p = new TaskProfile();
   p.Id = d.Id; p.Name = d.Name; p.Platform = d.Platform; p.Url = d.Url; p.Notes = d.Notes;
   p.Loop = d.Loop; p.MaxRounds = Clamp(d.MaxRounds, 1, 10000); p.MaxIdleRounds = Clamp(d.MaxIdle, 1, 300);
   p.PollIntervalMs = Clamp(d.Poll, 500, 60000); p.Calibrated = false;
   foreach (var s in d.Steps) {
    var st = new TaskStep();
    st.Name = s.Name; st.Enabled = s.Enabled; st.Role = s.Role; st.Observe = s.Observe; st.Proof = s.Proof;
    st.Action = Allowed(s.Action) ? s.Action : "click";
    st.RecognitionMethod = s.Recognition; st.SearchText = s.Search;
    st.TemplatePath = assetPath(s.Template); st.GuardPath = assetPath(s.Guard); st.VerifyPath = assetPath(s.Verify);
    st.Threshold = Math.Max(0.5, Math.Min(0.99, s.Threshold));
    st.Region = Rect(s.Region); st.ReferenceWidth = Clamp(Size(s.Size, 0), 1, 20000); st.ReferenceHeight = Clamp(Size(s.Size, 1), 1, 20000);
    st.ClickPoint = PointOf(s.Point);
    st.UseFixedPoint = s.Fixed; st.FallbackToPoint = s.Fallback;
    st.TimeoutSeconds = Clamp(s.Timeout, 1, 120); st.DelayMs = Clamp(s.Delay, 100, 60000);
    st.CooldownSeconds = Clamp(s.Cooldown, 1, 3600); st.ScrollDelta = Clamp(s.Scroll, -2400, 2400);
    st.Text = s.Text; st.StopOnFailure = s.StopFail;
    p.Steps.Add(st);
   }
   return p;
  }

  static string Elem(XElement e, string name, string fallback) { var c = e.Element(name); return c == null ? fallback : c.Value; }
  static int Int(XElement e, string name, int fallback) { string v = Elem(e, name, ""); int n; return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : fallback; }
  static double Real(XElement e, string name, double fallback) { string v = Elem(e, name, ""); double n; return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out n) ? n : fallback; }
  static bool Bool(XElement e, string name, bool fallback) { string v = Elem(e, name, ""); bool b; return bool.TryParse(v, out b) ? b : fallback; }
  static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
  static bool Allowed(string action) { return action == "click" || action == "wait" || action == "scroll" || action == "key" || action == "ai" || action == "stop"; }
  static Rectangle Rect(string text) { var a = Ints(text); return a == null || a.Length != 4 ? Rectangle.Empty : new Rectangle(a[0], a[1], a[2], a[3]); }
  static int Size(string text, int index) { var a = Ints(text); return a == null || a.Length != 2 ? (index == 0 ? 1280 : 800) : a[index]; }
  static Point PointOf(string text) { var a = Ints(text); return a == null || a.Length != 2 ? new Point(-1, -1) : new Point(a[0], a[1]); }
  static int[] Ints(string text) { if (string.IsNullOrEmpty(text)) return null; var parts = text.Split(','); var list = new List<int>(); foreach (var p in parts) { int n; if (!int.TryParse(p.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return null; list.Add(n); } return list.ToArray(); }
 }
}