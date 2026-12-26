using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;

namespace CoursePilot.Coaching {
 public enum CheckLevel { Ok = 0, Warn = 1, Error = 2 }

 public sealed class PreflightItem {
  public string Id = ""; public string Title = ""; public CheckLevel Level = CheckLevel.Ok;
  public string Message = ""; public string Fix = "";
  public override string ToString() { return Title + "：" + Message; }
 }

 public sealed class PreflightContext {
  public bool Bound; public int ViewportWidth = 1280; public int ViewportHeight = 800;
  public Bitmap Screenshot;
  public CaptureMethod Capture = CaptureMethod.BrowserCdp; public InputMethod Input = InputMethod.BrowserCdp;
  public TaskProfile Task;
 }

 // 开始前的 8 项预检：把「开始按钮为什么灰」变成可读原因（REQ-021/022）
 public static class Preflight {
  public static List<PreflightItem> Run(PreflightContext c) {
   var items = new List<PreflightItem>();
   items.Add(Check("bound", "课程页绑定", c.Bound,
    "已绑定课程页", "还没有打开并绑定课程页面", "点「打开课程」，手动登录进入课程后点「选择课程页」绑定。"));
   bool viewportOk = c.ViewportWidth == 1280 && c.ViewportHeight == 800;
   items.Add(Check("viewport", "课程视口", viewportOk,
    "视口 1280×800 正常", "视口为 " + c.ViewportWidth + "×" + c.ViewportHeight + "，不是 1280×800",
    "课程窗口被改过大小或缩放；点「恢复视口」后重新截图。"));
   bool shotOk = c.Screenshot != null && c.Screenshot.Width == c.ViewportWidth && c.Screenshot.Height == c.ViewportHeight;
   items.Add(Check("capture", "页面截图", shotOk,
    "截图成功（" + (c.Screenshot == null ? "无" : c.Screenshot.Width + "×" + c.Screenshot.Height) + "）",
    "截图失败或尺寸不符", "确认课程窗口可见（未最小化、未被遮挡），再点「更新画面」。"));
   var enabled = new List<TaskStep>();
   if (c.Task != null) foreach (var s in c.Task.Steps) if (s.Enabled) enabled.Add(s);
   items.Add(Check("steps", "启用步骤", enabled.Count > 0,
    "启用步骤 " + enabled.Count + " 个", "任务里没有启用的步骤", "在任务工坊勾选或添加步骤，或先示范一个动作。"));
   var missing = new List<string>();
   foreach (var s in enabled) if (string.IsNullOrEmpty(s.Proof)) missing.Add(s.Name);
   items.Add(Check("proof", "标定证明", missing.Count == 0,
    "全部启用步骤已有标定证明", "有 " + missing.Count + " 个步骤没有标定证明：" + Join(missing),
    "对这些步骤点「示范一次」，完成后会自动写入证明。"));
   bool pairOk = (c.Input == InputMethod.BrowserCdp) == (c.Capture == CaptureMethod.BrowserCdp);
   items.Add(Check("pair", "截图与输入配对", pairOk,
    "配对正确（" + c.Capture + " / " + c.Input + "）", "浏览器截图必须配浏览器输入，Windows 截图必须配 Windows 输入",
    "到设置里把截图/输入改成同一体系，然后重新截图测试。"));
   var guards = new List<string>();
   foreach (var s in enabled) if (!string.IsNullOrEmpty(s.GuardPath) && !File.Exists(s.GuardPath)) guards.Add(s.Name);
   items.Add(Check("guard", "前置条件图", guards.Count == 0,
    "前置条件图齐全", "有 " + guards.Count + " 个步骤的图丢了：" + Join(guards),
    "重新示范这些步骤，或导入任务后重新标定。"));
   bool stopFirst = enabled.Count > 0 && enabled[0].Action == "stop";
   items.Add(stopFirst ? new PreflightItem { Id = "stop", Title = "前序停止条件", Level = CheckLevel.Error, Message = "第一个启用步骤就是「停止」", Fix = "把停止步移到最后，或先启用要执行的动作。" }
    : new PreflightItem { Id = "stop", Title = "前序停止条件", Level = CheckLevel.Ok, Message = "没有前置停止条件", Fix = "" });
   return items;
  }

  public static bool CanStart(List<PreflightItem> items) {
   foreach (var i in items) if (i.Level == CheckLevel.Error) return false;
   return true;
  }

  public static string Summary(List<PreflightItem> items) {
   int ok = 0, warn = 0, error = 0;
   foreach (var i in items) { if (i.Level == CheckLevel.Ok) ok++; else if (i.Level == CheckLevel.Warn) warn++; else error++; }
   return "预检：通过 " + ok + " 项，警告 " + warn + " 项，阻塞 " + error + " 项";
  }

  static PreflightItem Check(string id, string title, bool ok, string okMessage, string badMessage, string fix) {
   var item = new PreflightItem();
   item.Id = id; item.Title = title;
   if (ok) { item.Level = CheckLevel.Ok; item.Message = okMessage; }
   else { item.Level = CheckLevel.Error; item.Message = badMessage; item.Fix = fix; }
   return item;
  }

  static string Join(List<string> items) {
   var sb = new StringBuilder();
   for (int i = 0; i < items.Count; i++) { if (i > 0) sb.Append("、"); sb.Append(items[i]); }
   return sb.ToString();
  }
 }
}