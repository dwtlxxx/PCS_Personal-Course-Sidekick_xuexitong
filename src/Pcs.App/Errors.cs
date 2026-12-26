using System;
using System.Collections.Generic;

namespace Pcs {
 // ============ 错误码 ============
 // 目的：日志和弹窗里出现「[E3] …（建议：…）」这种可检索、可对照的说明，
 // 用户报问题时只要贴一行，就能定位是连接、视口、截图、定位、输入、AI 还是文件问题。
 public static class Errors {
  public const string Connect = "E1";   // 浏览器没连上 / 启动失败
  public const string Viewport = "E2";  // 视口不是 1280×800
  public const string Capture = "E3";   // 截图失败
  public const string Locate = "E4";    // 识别 / 网页定位失败
  public const string Input = "E5";     // 输入被系统拒绝
  public const string Ai = "E6";        // AI 接口问题
  public const string File = "E7";      // 任务包 / 文件读写问题

  static readonly Dictionary<string, string> hints = new Dictionary<string, string>();

  static Errors() {
   hints[Connect] = "点「打开课程」重新连接；仍失败就用「打不开网页时点我.cmd」生成诊断日志";
   hints[Viewport] = "不要缩放网页；重新打开课程以恢复 1280×800 视口";
   hints[Capture] = "确认课程窗口可见、未被遮挡；或换一种截图方式";
   hints[Locate] = "确认目标在当前页面可见；图标按钮建议在「示范一次」里用网页文字/CSS 定位";
   hints[Input] = "把窗口切到前台，或改用浏览器（CDP）输入；权限不足时不要用 SendInput";
   hints[Ai] = "先点「测试接口」；检查地址是否为 /v1/chat/completions、模型是否支持图片、密钥是否有效";
   hints[File] = "确认文件是本程序导出的任务包（.csp-task），且不超过 30 MB";
  }

  public static string Hint(string code) {
   string v;
   return hints.TryGetValue(code ?? "", out v) ? v : "把这一行日志发回即可定位";
  }

  // 日志/提示统一入口：带错误码 + 一句可执行的建议
  public static string Format(string code, string message) {
   string m = string.IsNullOrEmpty(message) ? "出现未知问题" : message.Trim();
   return "[" + code + "] " + m + "（建议：" + Hint(code) + "）";
  }

  public static string Format(string code, Exception ex) {
   if (ex == null) return Format(code, "出现未知问题");
   return Format(code, ex.Message);
  }

  public static IList<string> Codes { get { return new List<string>(hints.Keys).AsReadOnly(); } }
 }
}
