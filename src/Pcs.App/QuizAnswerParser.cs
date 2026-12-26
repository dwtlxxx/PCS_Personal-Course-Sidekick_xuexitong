using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Pcs {
 // 5.5.0 自动答题：把 AI 答案文本解析成「题号 → 答案」。
 // 严格格式（题号|答案，题号 1..expected 连续全覆盖）优先；不成走宽松兜底（原 ParseAnswerMap 逻辑）。
 public sealed class QuizQuestion {
  public int Number;            // 6.5.0：一律按 .TiMu 的 DOM 顺序编号（1..N），不看页面显示的题号
  public string Answer;         // "B" / "AC" / "对" / "错"；没认出为 ""
  public List<string> Options;  // 页面上的选项字母（填充时回填；解析阶段为空）
  public List<string> Selected; // input:checked 实际回读到的已选项
  public bool Filled;           // 这一题是否确认勾选成功
  public string Readback = "";  // 回读原串：如 "AC" / "对"
  public string JudgeMap = "";  // 判断题选项字母 → 对/错（如 "A=对;B=错"）
  public string DisplayNumber = ""; // 页面自己显示的题号（只用于诊断；对位不靠它）
 }

 public sealed class QuizParseResult {
  public List<QuizQuestion> Questions;
  public bool Strict;
  public string Message;
 }

 public sealed class QuizFillResult {
  public int Total;                    // 页面上的题目数（.TiMu，DOM 顺序 1..Total）
  public int Filled;                   // 按 DOM 顺序对上、且 input:checked 回读确认勾上的题数
  public List<int> Missing;            // 没勾上的题号（DOM 顺序 1..Total）
  public List<QuizQuestion> Questions; // 解析出的题目（带 Selected / Readback / Filled 回填）
  public List<QuizQuestion> Slots = new List<QuizQuestion>(); // 每个 .TiMu 的回读快照（DOM 顺序）
  public bool Aligned;                 // 解析出的答案题号是否正好覆盖 1..Total（题号异常时为 false，不许提交）
  public bool AllFilled { get { return Total > 0 && Aligned && Filled == Total && (Missing == null || Missing.Count == 0); } }
  public string Message;
 }

 public static class QuizAnswerParser {
  // 统一入口：先严格，不成走宽松。expected 是页面题数（0 = 不校验全覆盖）。
  public static QuizParseResult Parse(string text, int expected) {
   QuizParseResult r = new QuizParseResult();
   r.Questions = new List<QuizQuestion>();
   Dictionary<int, string> strict = ParseStrictMap(text, expected);
   if (strict != null) {
    r.Strict = true;
    r.Questions = ToQuestions(strict);
    r.Message = "严格格式 " + strict.Count + " 题";
    return r;
   }
   Dictionary<int, string> loose = LooseMap(text);
   r.Strict = false;
   r.Questions = ToQuestions(loose);
   r.Message = loose.Count == 0 ? "没从 AI 答案里认出「题号 + 选项」" : "宽松解析 " + loose.Count + " 题";
   return r;
  }

  // 严格：每行「题号|答案」，答案 A-F 组合 / 对 / 错 / 看不清；题号 1..expected 连续全覆盖。
  // 返回 null 表示「不是严格格式」，交给宽松兜底。
  static Dictionary<int, string> ParseStrictMap(string text, int expected) {
   Dictionary<int, string> map = new Dictionary<int, string>();
   if (string.IsNullOrEmpty(text)) return null;
   string[] lines = text.Replace("\r", "\n").Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
   Regex rx = new Regex(@"^\s*([0-9]{1,3})\s*\|\s*([A-Fa-f]{1,6}|对|错|看不清)\s*$");
   foreach (string raw in lines) {
    string line = raw.Trim();
    if (line.Length == 0) continue;
    Match m = rx.Match(line);
    if (!m.Success) return null;
    int n;
    if (!int.TryParse(m.Groups[1].Value, out n)) return null;
    string a = m.Groups[2].Value.ToUpperInvariant();
    if (a == "看不清") continue;
    map[n] = a;
   }
   if (map.Count == 0) return null;
   if (expected > 0) {
    for (int i = 1; i <= expected; i++) if (!map.ContainsKey(i)) return null;
    if (map.Count != expected) return null;
   }
   return map;
  }

  // 宽松：沿用旧 ParseAnswerMap 的题号正则 + 逐字 A-F + 判断题 + 行序兜底。
  internal static Dictionary<int, string> LooseMap(string text) {
   Dictionary<int, string> map = new Dictionary<int, string>();
   if (string.IsNullOrEmpty(text)) return map;
   string t = text.Replace("\r", "\n").Replace("：", ":").Replace("，", ",").Replace("（", "(").Replace("）", ")");
   int cut = t.IndexOf("解释:");
   if (cut < 0) cut = t.IndexOf("解释：");
   if (cut >= 0) t = t.Substring(0, cut);
   Regex rx = new Regex(@"(?<![0-9])([0-9]{1,3})\s*(?:题)?\s*[\.、:\)\-]?\s*");
   MatchCollection ms = rx.Matches(t);
   for (int i = 0; i < ms.Count; i++) {
    int n;
    if (!int.TryParse(ms[i].Groups[1].Value, out n)) continue;
    int start = ms[i].Index + ms[i].Length;
    int end = i + 1 < ms.Count ? ms[i + 1].Index : Math.Min(t.Length, start + 40);
    if (end <= start) continue;
    string seg = t.Substring(start, Math.Min(end - start, 60));
    string c = ExtractChoice(seg);
    if (c.Length > 0 && !map.ContainsKey(n)) map[n] = c;
   }
   if (map.Count == 0) {
    string[] lines = t.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
    int idx = 1;
    foreach (string raw in lines) {
     string line = raw.Trim().TrimStart('-', '*', ' ', '>', '|').Trim();
     if (line.Length == 0) continue;
     if (Regex.IsMatch(line, @"^(答案|答案如下|理由|解释|解析)")) continue;
     string c = ExtractChoice(line);
     if (c.Length > 0) map[idx++] = c;
    }
   }
   return map;
  }

  // 从一段文字里认出单个选项：单个字母先认 / 对错 / 逐字 A-F 组合。
  static string ExtractChoice(string seg) {
   string t = (seg ?? "").Replace("*", "").Replace("\u0060", "").Replace("_", "").Trim(); // \u0060 是反引号，去 markdown 行内码
   while (t.Length > 0 && (t[0] == ' ' || t[0] == '\t' || t[0] == ':' || t[0] == '-' || t[0] == '>' || t[0] == '|')) t = t.Substring(1);
   if (t.StartsWith("答案")) t = t.Substring(2).TrimStart(' ', ':', '：', '|');
   if (t.StartsWith("选择")) t = t.Substring(2);
   else if (t.StartsWith("选项")) t = t.Substring(2);
   else if (t.StartsWith("选")) t = t.Substring(1);
   string head0 = t.Length > 16 ? t.Substring(0, 16) : t;
   string s0 = head0.Trim();
   if (s0.Length == 1 && "ABCDEF".IndexOf(char.ToUpperInvariant(s0[0])) >= 0) return s0.ToUpperInvariant();
   if (Regex.IsMatch(head0, @"^(对|正确|是|√|T\b|true\b)", RegexOptions.IgnoreCase)) return "对";
   if (Regex.IsMatch(head0, @"^(错|错误|否|×|F\b|false\b)", RegexOptions.IgnoreCase)) return "错";
   StringBuilder sb = new StringBuilder();
   for (int i = 0; i < t.Length; i++) {
    char c = char.ToUpperInvariant(t[i]);
    if (c >= 'A' && c <= 'F') { sb.Append(c); continue; }
    if (sb.Length > 0 && (c == ',' || c == '、' || c == ' ' || c == '/' || c == '和')) continue;
    break;
   }
   if (sb.Length > 0) return sb.ToString();
   string head = head0;
   if (head.IndexOf("正确") >= 0) return "对";
   if (head.IndexOf("错误") >= 0) return "错";
   return "";
  }

  static List<QuizQuestion> ToQuestions(Dictionary<int, string> map) {
   List<QuizQuestion> list = new List<QuizQuestion>();
   List<int> keys = new List<int>(map.Keys);
   keys.Sort();
   foreach (int k in keys) {
    QuizQuestion q = new QuizQuestion();
    q.Number = k;
    q.Answer = map[k];
    q.Options = new List<string>();
    q.Selected = new List<string>();
    q.Filled = false;
    list.Add(q);
   }
   return list;
  }
 }
}
