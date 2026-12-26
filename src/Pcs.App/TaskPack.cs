using System;
using System.Drawing;
using System.IO;
using CoursePilot;
using CoursePilot.Storage;

namespace Pcs {
 // ============ 任务包（.csp-task）============
 // 格式沿用 Core 的 recipe.xml + assets/*.png（v3 格式，兼容 v2/v1 导入），
 // 这样导出的包既能给本程序用，也能和 v4/历史版本互通。
 public static class TaskPack {
  public const string Extension = ".csp-task";
  public const string Filter = "PCS 任务包 (*.csp-task)|*.csp-task|所有文件 (*.*)|*.*";

  public static string Export(WorkshopViewModel vm, string path) {
   if (vm == null) throw new ArgumentNullException("vm");
   if (vm.Steps.Count == 0) return "还没有步骤：先在左边添加或示范一次";
   var profile = new TaskProfile();
   profile.Name = vm.TaskName;
   profile.Url = vm.Url;
   profile.Platform = "通用";
   bool allPoints = true;
   foreach (var st0 in vm.Steps) if (!st0.HasPoint) allPoints = false;
   profile.Calibrated = allPoints;   // 只有每步都有点击点才算「已标定」
   profile.Notes = "由 PCS 任务工坊导出";

   int lost = 0;
   foreach (var s in vm.Steps) {
    var st = new TaskStep();
    st.Name = s.Name;
    st.Action = "click";
    st.Enabled = s.Enabled;
    st.UseFixedPoint = s.HasPoint;
    st.FallbackToPoint = s.HasPoint;
    if (s.HasPoint) st.ClickPoint = new Point(s.ClickPoint.X, s.ClickPoint.Y);
    st.Text = s.Expectation ?? "";
    st.Role = s.Note ?? "";
    st.ReferenceWidth = 1280;
    st.ReferenceHeight = 800;
    // 锚点图不存在就置空，避免 Save 抛「模板图片不存在」导致整个导出失败
    if (!string.IsNullOrEmpty(s.AnchorPath) && File.Exists(s.AnchorPath)) st.TemplatePath = s.AnchorPath;
    else if (!string.IsNullOrEmpty(s.AnchorPath)) { lost++; AddLog(vm, "锚点图缺失，已跳过：" + s.AnchorPath); }
    profile.Steps.Add(st);
   }
   SaveSafely(profile, path);
   string msg = "已导出任务包：" + path + "（" + profile.Steps.Count + " 个步骤" + (lost > 0 ? "，" + lost + " 张锚点图缺失" : "") + "）";
   AddLog(vm, msg);
   return msg;
  }

  public static string Import(WorkshopViewModel vm, string path) {
   if (vm == null) throw new ArgumentNullException("vm");
   var profile = RecipePackage.Load(path);
   vm.TaskName = string.IsNullOrEmpty(profile.Name) ? vm.TaskName : profile.Name;
   vm.Url = string.IsNullOrEmpty(profile.Url) ? vm.Url : profile.Url;
   vm.Steps.Clear();
   string dir = Path.Combine(Store.Data, "workshop", "imported");
   int copied = 0;
   foreach (var st in profile.Steps) {
    var s = new WorkStep();
    s.Name = st.Name;
    s.Enabled = st.Enabled;
    s.Expectation = st.Text ?? "";
    s.Note = st.Role ?? "";
    if (st.UseFixedPoint && st.ClickPoint.X >= 0 && st.ClickPoint.Y >= 0) s.ClickPoint = new Point(st.ClickPoint.X, st.ClickPoint.Y);
    // 任务包里的模板被解到临时目录，复制到本机数据目录，避免临时文件被清理后锚点丢失
    if (!string.IsNullOrEmpty(st.TemplatePath) && File.Exists(st.TemplatePath)) {
     try {
      Directory.CreateDirectory(dir);
      string dst = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + copied + ".png");
      File.Copy(st.TemplatePath, dst, true);
      s.AnchorPath = dst;
      copied++;
     } catch (Exception) { }
    }
    vm.Steps.Add(s);
   }
   string msg = "已导入任务包：" + Path.GetFileName(path) + "（" + vm.Steps.Count + " 个步骤"
    + (copied > 0 ? "，" + copied + " 张锚点图" : "") + "）";
   AddLog(vm, msg);
   return msg;
  }

  // Core 的 RecipePackage.Save 覆盖已有文件时用 File.Replace，在本机某些目录会抛
  // UnauthorizedAccessException（和之前 Store.Atomic 踩的是同一个坑）。
  // Core 按约定不改，这里绕开：先写到一个不存在的临时名（走 File.Move），再覆盖目标。
  static void SaveSafely(TaskProfile profile, string path) {
   string full = Path.GetFullPath(path);
   string dir = Path.GetDirectoryName(full);
   if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
   string tmp = full + ".tmp-" + Guid.NewGuid().ToString("N").Substring(0, 8);
   try {
    RecipePackage.Save(profile, tmp);
    if (File.Exists(full)) File.Copy(tmp, full, true); else File.Move(tmp, full);
   } finally {
    try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
   }
  }

  static void AddLog(WorkshopViewModel vm, string line) {
   try { vm.AddLog(line); } catch (Exception) { }
  }
 }
}
