using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;

namespace CoursePilot.Coaching {
 public sealed class Candidate {
  public Rectangle Bounds;
  public double Score;
  public override string ToString() { return "(" + Bounds.X + "," + Bounds.Y + " " + Bounds.Width + "x" + Bounds.Height + ") " + Score.ToString("0.000"); }
 }

 // 示范辅助：把一个目标变成候选列表 + 人话结论（REQ-021）
 public static class Coach {
  // 迭代式取前 N 个候选：每命中一次就把该区域涂白，再找下一个
  public static List<Candidate> Top(Bitmap scene, Bitmap template, Rectangle roi, double threshold, int max) {
   if (scene == null) throw new ArgumentNullException("scene");
   if (template == null) throw new ArgumentNullException("template");
   if (max < 1) max = 1;
   if (max > 20) max = 20;
   var result = new List<Candidate>();
   using (var scratch = new Bitmap(scene)) {
    for (int i = 0; i < max; i++) {
     MatchResult m = Vision.Match(scratch, template, roi, threshold, 1.0);
     if (!m.Found) break;
     var c = new Candidate(); c.Bounds = m.Bounds; c.Score = m.Score;
     result.Add(c);
     using (var g = Graphics.FromImage(scratch)) using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, m.Bounds);
    }
   }
   return result;
  }

  public static Bitmap Crop(Bitmap scene, Rectangle region) {
   if (scene == null) throw new ArgumentNullException("scene");
   Rectangle r = Rectangle.Intersect(new Rectangle(0, 0, scene.Width, scene.Height), region);
   if (r.Width < 4 || r.Height < 4) throw new InvalidOperationException("框选范围太小（至少 4×4 像素），请重新圈一次。");
   var bmp = new Bitmap(r.Width, r.Height);
   using (var g = Graphics.FromImage(bmp)) g.DrawImage(scene, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel);
   return bmp;
  }

  public static double Separability(List<Candidate> candidates) {
   if (candidates == null || candidates.Count == 0) return 0;
   if (candidates.Count == 1) return 1;
   return candidates[0].Score - candidates[1].Score;
  }

  public static string Verdict(List<Candidate> candidates, double minSeparability) {
   if (candidates == null || candidates.Count == 0) return "none";
   if (candidates[0].Score < 0.8) return "weak";
   if (candidates.Count > 1 && Separability(candidates) < minSeparability) return "weak";
   return "confident";
  }

  public static string Conclusion(List<Candidate> candidates, double minSeparability) {
   string verdict = Verdict(candidates, minSeparability);
   if (verdict == "none") return "没找到任何像它的地方。请确认画面是当前页面，或把范围放大、换一个更明显的元素。";
   string top = candidates[0].Score.ToString("0.00");
   if (verdict == "confident") {
    if (candidates.Count == 1) return "我认得出（" + top + "，页面里只有 1 处像它）。";
    return "我认得出（" + top + "，页面里有 " + candidates.Count + " 处像它，取了最像的一处）。";
   }
   return "不太明显（" + top + "，还有 " + (candidates.Count - 1) + " 处相似，分离度 " + Separability(candidates).ToString("0.00") + "）。建议换一个特征更明显的元素，或把范围缩小。";
  }
 }

 // 证据卡：每一步示范留一张可核对、可导出的凭据（REQ-021）
 public sealed class EvidenceCard {
  public string TaskName = "";
  public string StepName = "";
  public int ViewportWidth = 1280;
  public int ViewportHeight = 800;
  public double Score;
  public double Separability;
  public int CandidateCount;
  public string CapturedAt = "";
  public string Fingerprint = "";
  public string TemplatePath = "";

  public static EvidenceCard Create(string taskName, string stepName, int width, int height, List<Candidate> candidates, Bitmap template, string templatePath) {
   var card = new EvidenceCard();
   card.TaskName = taskName; card.StepName = stepName;
   card.ViewportWidth = width; card.ViewportHeight = height;
   if (candidates != null && candidates.Count > 0) { card.Score = candidates[0].Score; card.CandidateCount = candidates.Count; card.Separability = Coach.Separability(candidates); }
   card.CapturedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
   card.Fingerprint = FingerprintOf(template, width, height);
   card.TemplatePath = templatePath ?? "";
   return card;
  }

  public static string FingerprintOf(Bitmap template, int width, int height) {
   if (template == null) return "";
   byte[] bytes;
   using (var ms = new System.IO.MemoryStream()) { template.Save(ms, ImageFormat.Png); bytes = ms.ToArray(); }
   using (var sha = System.Security.Cryptography.SHA256.Create()) {
    byte[] head = Encoding.UTF8.GetBytes("|" + width + "x" + height);
    byte[] all = new byte[bytes.Length + head.Length];
    Array.Copy(bytes, all, bytes.Length); Array.Copy(head, 0, all, bytes.Length, head.Length);
    byte[] hash = sha.ComputeHash(all);
    var sb = new StringBuilder();
    foreach (byte b in hash) sb.Append(b.ToString("x2"));
    return sb.ToString();
   }
  }

  public void Save(string path) {
   var sb = new StringBuilder();
   sb.AppendLine("; CSP evidence card v1");
   sb.AppendLine("task=" + TaskName); sb.AppendLine("step=" + StepName);
   sb.AppendLine("viewport=" + ViewportWidth + "x" + ViewportHeight);
   sb.AppendLine("score=" + Score.ToString("0.000")); sb.AppendLine("separability=" + Separability.ToString("0.000"));
   sb.AppendLine("candidates=" + CandidateCount); sb.AppendLine("capturedAt=" + CapturedAt);
   sb.AppendLine("fingerprint=" + Fingerprint); sb.AppendLine("template=" + TemplatePath);
   Store.Atomic(path, sb.ToString());
  }

  public static EvidenceCard Load(string path) {
   var d = Store.Read(path);
   var card = new EvidenceCard();
   card.TaskName = Store.Get(d, "task", ""); card.StepName = Store.Get(d, "step", "");
   card.Score = Store.Real(d, "score", 0); card.Separability = Store.Real(d, "separability", 0);
   card.CandidateCount = Store.Num(d, "candidates", 0); card.CapturedAt = Store.Get(d, "capturedAt", "");
   card.Fingerprint = Store.Get(d, "fingerprint", ""); card.TemplatePath = Store.Get(d, "template", "");
   string vp = Store.Get(d, "viewport", "1280x800");
   string[] parts = vp.Split('x');
   if (parts.Length == 2) { card.ViewportWidth = int.Parse(parts[0]); card.ViewportHeight = int.Parse(parts[1]); }
   return card;
  }
 }
}