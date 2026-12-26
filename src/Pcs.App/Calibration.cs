using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using CoursePilot;

namespace Pcs {
 // ============ 示范标定（v2）============
 // 标定的对象不是「一个坐标」，而是「一个可复验的元素位置」：
 //   角色（这个点做什么）+ 锚点模板（圈出来的那块裁剪图）+ 点击偏移 + 上下文（视口/截图/输入方式）。
 // 运行时先用当前画面重新匹配模板（位置漂移也找得到），模板找不到就不点，并标为失效。
 public sealed class CalibrationPoint {
  public string Role = "";
  public int X = -1, Y = -1;                    // 点击点（截图 / 视口 px）
  public int AnchorX = -1, AnchorY = -1;        // 圈选框在截图里的位置
  public int AnchorW = 0, AnchorH = 0;
  public string AnchorPath = "";                 // 圈选框的裁剪模板（PNG）
  public string TextHint = "";                   // 可选：网页文字线索
  public string CssHint = "";                    // 可选：CSS 选择器线索
  public string Expectation = "";                // 「点完会发生」
  public string CaptureMode = "";
  public string InputMode = "";
  public int ViewportW = 0, ViewportH = 0;
  public double Score = 0, Separability = 0;
  public int Candidates = 0;
  public string CreatedAt = "";
  public string VerifiedAt = "";
  public int FailCount = 0;
  public bool Stale = false;
  public bool Legacy = false;                    // 旧版 ini（没有模板/上下文）：不可用，要重新示范

  public bool HasPoint { get { return X >= 0 && Y >= 0; } }
  public bool HasAnchor { get { return AnchorW > 0 && AnchorH > 0 && !string.IsNullOrEmpty(AnchorPath); } }
  public bool HasContext { get { return ViewportW > 0 && ViewportH > 0 && !string.IsNullOrEmpty(CaptureMode); } }
  public bool Usable { get { return HasPoint && !Stale && !Legacy; } }

  // 这条标定能不能在当前环境下用：视口大小 + 截图方式 + 输入方式必须与标定时一致
  public bool ContextMatches(int vw, int vh, string captureMode, string inputMode) {
   return HasContext && ViewportW == vw && ViewportH == vh && CaptureMode == captureMode && InputMode == inputMode;
  }

  public string Describe() {
   string s = Role + " (" + X + "," + Y + ")";
   if (Stale) return s + " · 已失效，请重新示范";
   if (Legacy) return s + " · 旧版标定，请重新示范";
   if (!HasAnchor) return s + " · 无模板，仅坐标";
   return s + " · 模板 " + AnchorW + "×" + AnchorH;
  }
 }

 public static class Calibration {
  // 5.6.0：「示范」按流程拆成 4 个独立角色（对应 找视频→保活→任务点已完成→章节测验→下一节）
  public const string RolePlay = "播放按钮";
  public const string RoleDone = "任务点已完成";
  public const string RoleQuiz = "章节测验入口";
  public const string RoleNext = "下一节";

  public static readonly string[] Roles = new string[] { RolePlay, RoleDone, RoleQuiz, RoleNext };

  public static string Path { get { return System.IO.Path.Combine(Store.Data, "pcs-calibration.ini"); } }
  public static string TemplateDir { get { return System.IO.Path.Combine(Store.Data, "calibration"); } }

  public static string SlugOf(string role) {
   if (role == RolePlay) return "play";
   if (role == RoleDone) return "done";
   if (role == RoleQuiz) return "quiz";
   if (role == RoleNext) return "next";
   return "other";
  }

  public static List<CalibrationPoint> All() {
   var list = new List<CalibrationPoint>();
   try {
    if (!File.Exists(Path)) return list;
    var d = Store.Read(Path);
    foreach (var kv in d) {
     var p = Parse(kv.Key, kv.Value);
     if (p != null && Array.IndexOf(Roles, p.Role) >= 0) list.Add(p);
    }
   } catch (Exception) { }
   return list;
  }

  public static CalibrationPoint Get(string role) {
   foreach (var p in All()) if (p.Role == role) return p;
   return null;
  }

  // 可用（非旧版、非失效、有点）的条数：预检与界面文案都按这个数
  public static int UsableCount() {
   int n = 0;
   foreach (var p in All()) if (p.Usable) n++;
   return n;
  }

  // 保存一条标定；返回是否写成功了（失败必须让用户看到，不能像旧版那样吞掉）
  public static bool Save(CalibrationPoint p) {
   if (p == null || string.IsNullOrEmpty(p.Role)) return false;
   try {
    var d = File.Exists(Path) ? Store.Read(Path) : new Dictionary<string, string>();
    d[p.Role] = Serialize(p);
    var sb = new StringBuilder();
    foreach (var kv in d) sb.AppendLine(kv.Key + "=" + kv.Value);
    try { if (File.Exists(Path)) File.Copy(Path, Path + ".bak", true); } catch (Exception) { }
    Store.Atomic(Path, sb.ToString());
    return true;
   } catch (Exception) { return false; }
  }

  public static bool Remove(string role) {
   try {
    if (!File.Exists(Path)) return false;
    var d = Store.Read(Path);
    if (!d.Remove(role)) return false;
    var sb = new StringBuilder();
    foreach (var kv in d) sb.AppendLine(kv.Key + "=" + kv.Value);
    Store.Atomic(Path, sb.ToString());
    return true;
   } catch (Exception) { return false; }
  }

  // 清掉全部（包括旧版残留的未知 key）
  public static void Clear() {
   try {
    if (!File.Exists(Path)) return;
    try { File.Copy(Path, Path + ".bak", true); } catch (Exception) { }
    Store.Atomic(Path, "");
   } catch (Exception) { }
  }

  static string B64(string s) { return Store.Enc(s ?? ""); }
  static string UnB64(string s) { return string.IsNullOrEmpty(s) ? "" : Store.Dec(s); }

  static string Serialize(CalibrationPoint p) {
   var sb = new StringBuilder();
   sb.Append("v2");
   sb.Append('|').Append(p.X).Append('|').Append(p.Y);
   sb.Append('|').Append(p.AnchorX).Append('|').Append(p.AnchorY).Append('|').Append(p.AnchorW).Append('|').Append(p.AnchorH);
   sb.Append('|').Append(B64(p.AnchorPath));
   sb.Append('|').Append(B64(p.TextHint));
   sb.Append('|').Append(B64(p.CssHint));
   sb.Append('|').Append(B64(p.Expectation));
   sb.Append('|').Append(B64(p.CaptureMode));
   sb.Append('|').Append(B64(p.InputMode));
   sb.Append('|').Append(p.ViewportW).Append('|').Append(p.ViewportH);
   sb.Append('|').Append(p.Score.ToString("0.####", CultureInfo.InvariantCulture));
   sb.Append('|').Append(p.Separability.ToString("0.####", CultureInfo.InvariantCulture));
   sb.Append('|').Append(p.Candidates);
   sb.Append('|').Append(B64(p.CreatedAt));
   sb.Append('|').Append(B64(p.VerifiedAt));
   sb.Append('|').Append(p.FailCount);
   sb.Append('|').Append(p.Stale ? "1" : "0");
   return sb.ToString();
  }

  static int IntOf(string[] a, int i, int def) {
   int v; return i < a.Length && int.TryParse(a[i], out v) ? v : def;
  }
  static double DblOf(string[] a, int i, double def) {
   double v; return i < a.Length && double.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
  }

  static CalibrationPoint Parse(string role, string value) {
   if (string.IsNullOrEmpty(value)) return null;
   var a = value.Split('|');
   if (a.Length >= 2 && a[0] == "v2") {
    if (a.Length < 22) return null;
    var p = new CalibrationPoint();
    p.Role = role;
    p.X = IntOf(a, 1, -1); p.Y = IntOf(a, 2, -1);
    p.AnchorX = IntOf(a, 3, -1); p.AnchorY = IntOf(a, 4, -1);
    p.AnchorW = IntOf(a, 5, 0); p.AnchorH = IntOf(a, 6, 0);
    p.AnchorPath = UnB64(a[7]);
    p.TextHint = UnB64(a[8]);
    p.CssHint = UnB64(a[9]);
    p.Expectation = UnB64(a[10]);
    p.CaptureMode = UnB64(a[11]);
    p.InputMode = UnB64(a[12]);
    p.ViewportW = IntOf(a, 13, 0); p.ViewportH = IntOf(a, 14, 0);
    p.Score = DblOf(a, 15, 0); p.Separability = DblOf(a, 16, 0);
    p.Candidates = IntOf(a, 17, 0);
    p.CreatedAt = UnB64(a[18]); p.VerifiedAt = UnB64(a[19]);
    p.FailCount = IntOf(a, 20, 0);
    p.Stale = a[21] == "1";
    return p;
   }
   // 旧版格式：x|y|note|anchorPath —— 没有模板也没有上下文，只能当「遗留、不可用」
   if (a.Length >= 2) {
    int x, y;
    if (!int.TryParse(a[0], out x) || !int.TryParse(a[1], out y)) return null;
    var p = new CalibrationPoint();
    p.Role = role; p.X = x; p.Y = y; p.Legacy = true;
    if (a.Length > 2) p.Expectation = a[2];
    if (a.Length > 3) p.AnchorPath = a[3];
    return p;
   }
   return null;
  }
 }
}
