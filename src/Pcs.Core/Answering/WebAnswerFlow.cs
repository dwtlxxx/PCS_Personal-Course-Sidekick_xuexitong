using System;
using System.Drawing;
using System.Text;

namespace CoursePilot.Answering {
 // 网页答题需要的外部能力（真实实现用 SendInput + 剪贴板，测试用 Fake）
 public interface IWebAnswerHost {
  Size Size { get; }
  void Activate();
  void Click(Point point);
  void PasteImage(Bitmap image);
  void PasteText(string text);
  string ReadClipboard();
  void Delay(int milliseconds);
 }

 public sealed class WebAnswerSettings {
  public Point InputPoint = new Point(-1, -1);
  public Point SendPoint = new Point(-1, -1);
  public Point CopyPoint = new Point(-1, -1);
  public int ViewportWidth = 1280;
  public int ViewportHeight = 800;
  public int WaitSeconds = 45;
  public string BasePrompt = "";
 }

 public static class WebAnswerFlow {
  public const string Sentinel = "CSP-WAIT";

  public static string NewNonce() { return Guid.NewGuid().ToString("N").Substring(0, 12); }

  public static string BuildPrompt(string basePrompt, string nonce) {
   var sb = new StringBuilder();
   if (!string.IsNullOrEmpty(basePrompt)) sb.Append(basePrompt).Append('\n');
   sb.Append("本轮标识：").Append(nonce).Append('\n');
   sb.Append("请只返回一个 JSON：{question,answer,explanation,confidence,points[{label,x,y,text}]}；");
   sb.Append("坐标用 0-1000 整数表示题目区域内的相对位置；不要标注提交/下一题按钮；看不清就降低 confidence。");
   return sb.ToString();
  }

  public static bool VerifyReply(string clipboard, string nonce) {
   if (string.IsNullOrEmpty(clipboard)) return false;
   if (string.IsNullOrEmpty(nonce)) return false;
   if (clipboard.IndexOf(nonce, StringComparison.OrdinalIgnoreCase) < 0) return false;
   if (clipboard.IndexOf("answer", StringComparison.OrdinalIgnoreCase) < 0) return false;
   return true;
  }

  // 全流程：输入框 → 粘贴图片 → 粘贴提示词 → 发送 → 轮询复制回复
  public static string Run(IWebAnswerHost host, Bitmap question, WebAnswerSettings s, string nonce, Action<string> log) {
   if (host == null) throw new ArgumentNullException("host");
   if (question == null) throw new ArgumentNullException("question");
   if (s == null) throw new ArgumentNullException("s");
   ValidatePoints(s);
   Size size = host.Size;
   if (size.Width != s.ViewportWidth || size.Height != s.ViewportHeight) throw new InvalidOperationException("答题窗口尺寸变了（" + size.Width + "×" + size.Height + "），标定的三个位置已失效，请重新标定。");
   host.Activate();
   host.Click(s.InputPoint);
   host.PasteImage(question);
   host.Delay(3000);
   host.PasteText(BuildPrompt(s.BasePrompt, nonce));
   host.Delay(500);
   host.Click(s.SendPoint);
   if (log != null) log("已发送题目，等待回复（最多 " + s.WaitSeconds + " 秒）");
   int waited = 0;
   while (waited < s.WaitSeconds * 1000) {
    host.Delay(1000); waited += 1000;
    if (host.Size.Width != s.ViewportWidth || host.Size.Height != s.ViewportHeight) throw new InvalidOperationException("答题窗口尺寸在等待回复时发生变化，已中止。");
    host.Click(s.CopyPoint);
    host.Delay(300);
    string text = host.ReadClipboard();
    if (VerifyReply(text, nonce)) return text;
   }
   throw new TimeoutException("等待回复超时（或复制到的是旧回复，缺少本轮标识）。可以手动复制本轮完整回复后粘贴。");
  }

  static void ValidatePoints(WebAnswerSettings s) {
   if (s.InputPoint.X < 0 || s.SendPoint.X < 0 || s.CopyPoint.X < 0) throw new InvalidOperationException("网页答题的输入框、发送按钮、复制回复按钮还没有全部标定。请按顺序点这三个位置。");
   if (s.InputPoint.X >= s.ViewportWidth || s.SendPoint.X >= s.ViewportWidth || s.CopyPoint.X >= s.ViewportWidth || s.InputPoint.Y >= s.ViewportHeight || s.SendPoint.Y >= s.ViewportHeight || s.CopyPoint.Y >= s.ViewportHeight) throw new InvalidOperationException("标定位置超出了窗口范围，请重新标定。");
  }
 }
}