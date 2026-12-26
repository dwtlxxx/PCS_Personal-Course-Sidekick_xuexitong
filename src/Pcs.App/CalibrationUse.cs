using System;
using System.Drawing;
using System.IO;
using System.Web.Script.Serialization;
using CoursePilot;

namespace Pcs {
 // 5.6.0：「示范一次」录下的 4 个阶段模板 → 只在 DOM 文字/结构认不出来时兜底。
 public static class CalibrationUse {
  // 截当前画面：先走 Host.Capture；导航后 CDP 视口往往变成 1274×759（≠设置值），
  // Host.Capture 的 AssertViewport 会抛 —— 退回不检查视口的 CaptureRegion（按 innerWidth/Height）。
  public static Bitmap Grab(IHost host, string captureMode) {
   if (host == null) return null;
   try { return host.Capture(captureMode); } catch (Exception) { }
   try {
    string s = host.Eval("JSON.stringify([innerWidth,innerHeight])");
    if (string.IsNullOrEmpty(s) || s[0] != '[') return null;
    var a = new JavaScriptSerializer().DeserializeObject(s) as object[];
    if (a == null || a.Length < 2) return null;
    int w = Convert.ToInt32(a[0]), h = Convert.ToInt32(a[1]);
    if (w < 50 || h < 50) return null;
    return host.CaptureRegion(0, 0, w, h, 1);
   } catch (Exception) { return null; }
  }

  public static bool Find(IHost host, string captureMode, string inputMode, string role, out Point point, out double score) {
   point = new Point(-1, -1); score = 0;
   var p = Calibration.Get(role);
   if (p == null || p.Legacy || p.Stale || !p.HasAnchor || !p.HasPoint) return false;
   if (!File.Exists(p.AnchorPath)) return false;
   Bitmap shot = Grab(host, captureMode);
   if (shot == null) return false;
   try {
    // 5.12.0：视口宽高可能差一点（实测同一窗口 innerWidth 会在 1280×800 / 1274×759 之间变）→ 尺寸给容差，截图/输入方式仍要一致
    if (p.CaptureMode != captureMode || p.InputMode != inputMode) return false;
    if (Math.Abs(p.ViewportW - shot.Width) > 32 || Math.Abs(p.ViewportH - shot.Height) > 80) return false;
    Bitmap tpl;
    try { tpl = new Bitmap(p.AnchorPath); } catch (Exception) { return false; }
    using (tpl) {
     var m = Vision.Match(shot, tpl, Rectangle.Empty, 0.80, 1.0);
     if (!m.Found) return false;
     score = m.Score;
     int x = m.Bounds.X + (p.X - p.AnchorX), y = m.Bounds.Y + (p.Y - p.AnchorY);
     if (x < 0 || y < 0 || x >= shot.Width || y >= shot.Height) return false;
     point = new Point(x, y);
     return true;
    }
   } catch (Exception) { return false; }
   finally { shot.Dispose(); }
  }

  public static bool Click(IHost host, string captureMode, string inputMode, string role, out string how) {
   how = ""; Point pt; double sc;
   if (!Find(host, captureMode, inputMode, role, out pt, out sc)) return false;
   try {
    host.ClickAt(pt.X, pt.Y);
    how = "示范模板「" + role + "」(" + sc.ToString("0.00") + ") → 点 (" + pt.X + "," + pt.Y + ")";
    return true;
   } catch (Exception ex) { how = "示范模板点击失败：" + ex.Message; return false; }
  }
 }
}
