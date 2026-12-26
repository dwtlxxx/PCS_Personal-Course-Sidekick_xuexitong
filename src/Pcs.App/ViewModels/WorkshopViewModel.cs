using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;

namespace Pcs {
 // 一个可执行步骤：名字 + 点击点 + 「点完会发生」+ 锚点图
 public sealed class WorkStep {
  public string Name = "";
  public bool Enabled = true;
  public Point ClickPoint = new Point(-1, -1);
  public string Expectation = "";
  public string AnchorPath = "";
  public string Note = "";

  public bool HasPoint { get { return ClickPoint.X >= 0 && ClickPoint.Y >= 0; } }

  public override string ToString() {
   string tail = "";
   if (HasPoint) tail = "（点击 " + ClickPoint.X + "," + ClickPoint.Y + (string.IsNullOrEmpty(Expectation) ? "" : "，点完：" + Expectation) + "）";
   else if (!string.IsNullOrEmpty(Expectation)) tail = "（" + Expectation + "）";
   return Name + tail;
  }
 }

 // 任务工坊：步骤编排 + 草稿 + 任务包（.csp-task）
 public sealed class WorkshopViewModel : Observable {
  public Action<string> LogAppended;
  // 5.24.0：构造注入
  public IHost Host;
  public IStore Store;
  public List<WorkStep> Steps = new List<WorkStep>();
  public string TaskName = "未命名任务";
  public string Url = "https://";
  public string SaveMode = Options.SaveModes[0];
  // 5.20.0：View 不再静态摸 Options
  public string[] SaveModeList { get { return Options.SaveModes; } }
  public string DemoCaptureMode { get { return Options.Read("capture", Options.CaptureModes[0]); } }
  public string DemoInputMode { get { return Options.Read("input", Options.InputModes[0]); } }
  public string LastDemoSummary = "";
  public string PageAnchor = "";

  public string DraftPath { get { return Path.Combine(Store.Data, "ui-workshop.ini"); } }
  public string AnchorDir { get { return Path.Combine(Store.Data, "workshop"); } }

  public WorkshopViewModel(IHost host = null, IStore store = null) {
   Host = host ?? new BrowserHostAdapter();
   Store = store ?? new CoreStore();
   SaveMode = Options.Read("workshop.saveMode", Options.SaveModes[0]);
   Load();
  }

  public void AddLog(string line) { var h = LogAppended; if (h != null) h(line); }

  public void SetSaveMode(string mode) { SaveMode = mode; Options.Write("workshop.saveMode", mode); }

  public WorkStep AddStep(string name) {
   if (string.IsNullOrEmpty(name)) return null;
   var s = new WorkStep(); s.Name = name;
   Steps.Add(s);
   AddLog("已添加步骤：" + name);
   return s;
  }

  public bool RenameStep(int index, string name) {
   if (index < 0 || index >= Steps.Count || string.IsNullOrEmpty(name)) return false;
   AddLog("步骤改名：" + Steps[index].Name + " → " + name);
   Steps[index].Name = name;
   return true;
  }

  public bool RemoveStep(int index) {
   if (index < 0 || index >= Steps.Count) return false;
   AddLog("已删除步骤：" + Steps[index]);
   Steps.RemoveAt(index);
   return true;
  }

  public bool MoveStep(int index, int delta) {
   int to = index + delta;
   if (index < 0 || index >= Steps.Count || to < 0 || to >= Steps.Count) return false;
   var tmp = Steps[index]; Steps[index] = Steps[to]; Steps[to] = tmp;
   return true;
  }

  // 示范一次的结果写成一个可执行步骤（点击点 + 预期 + 锚点图）
  public WorkStep AddStepFromDemo(Point clickPoint, string expectation, string note, string anchorPath) {
   if (clickPoint.X < 0) { AddLog("示范没有确认点击点，未写入步骤"); return null; }
   var s = new WorkStep();
   s.Name = "点击目标 " + Steps.Count;
   s.ClickPoint = clickPoint;
   s.Expectation = expectation ?? "";
   s.Note = note ?? "";
   s.AnchorPath = anchorPath ?? "";
   Steps.Add(s);
   LastDemoSummary = s.ToString() + (string.IsNullOrEmpty(note) ? "" : "　" + note);
   AddLog("示范结果已写入步骤：" + s);
   return s;
  }

  // 保存草稿（本机 ini）：步骤、点击点、预期、锚点图路径都保留
  public string Save() {
   try {
    Directory.CreateDirectory(Store.Data);
    if (SaveMode != "仅步骤" && Host.IsConnected) {
     try {
      using (Bitmap shot = Host.Capture(Options.Read("capture", Options.CaptureModes[0]))) {
       Directory.CreateDirectory(AnchorDir);
       string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
       string path = Path.Combine(AnchorDir, (SaveMode == "步骤 + 整页截图" ? "page-" : "anchor-") + stamp + ".png");
       shot.Save(path, System.Drawing.Imaging.ImageFormat.Png);
       PageAnchor = path;
       AddLog("已保存画面：" + path);
      }
     } catch (Exception ex) { AddLog("保存画面失败（步骤照常保存）：" + ex.Message); }
    } else if (SaveMode != "仅步骤") {
     AddLog("未连接课程窗口：本次只保存步骤，没有新增画面");
    }
    Store.Atomic(DraftPath, SerializeSteps());
    AddLog("草稿已保存：" + DraftPath);
    return "已保存（" + Steps.Count + " 个步骤）";
   } catch (Exception ex) {
    AddLog("保存失败：" + ex.Message);
    return "保存失败：" + ex.Message;
   }
  }

  string SerializeSteps() {
   var sb = new StringBuilder();
   sb.AppendLine("name=" + TaskName);
   sb.AppendLine("url=" + Url);
   sb.AppendLine("saveMode=" + SaveMode);
   sb.AppendLine("pageAnchor=" + PageAnchor);
   sb.AppendLine("count=" + Steps.Count);
   for (int i = 0; i < Steps.Count; i++) {
    var s = Steps[i];
    sb.AppendLine("step" + i + "=" + Esc(s.Name) + "|" + s.ClickPoint.X + "|" + s.ClickPoint.Y + "|"
     + Esc(s.Expectation) + "|" + Esc(s.AnchorPath) + "|" + (s.Enabled ? "1" : "0") + "|" + Esc(s.Note));
   }
   return sb.ToString();
  }

  public void Load() {
   try {
    if (!File.Exists(DraftPath)) return;
    var d = Store.Read(DraftPath);
    FeedHeader(Store.Get(d, "name", ""), Store.Get(d, "url", ""));
    PageAnchor = Store.Get(d, "pageAnchor", "");
    int count = Store.Num(d, "count", 0);
    Steps.Clear();
    for (int i = 0; i < count; i++) {
     var s = ParseStep(Store.Get(d, "step" + i, ""));
     if (s != null) Steps.Add(s);
    }
    if (Steps.Count > 0) AddLog("已载入上次草稿：" + Steps.Count + " 个步骤");
   } catch (Exception ex) { AddLog("载入草稿失败：" + ex.Message); }
  }

  void FeedHeader(string name, string url) {
   if (!string.IsNullOrEmpty(name)) TaskName = name;
   if (!string.IsNullOrEmpty(url)) Url = url;
  }

  // 草稿文本格式：name|x|y|expectation|anchor|enabled|note（旧版只有一行文字，按名字兼容）
  static WorkStep ParseStep(string raw) {
   if (string.IsNullOrEmpty(raw)) return null;
   var parts = raw.Split('|');
   var s = new WorkStep();
   if (parts.Length < 5) { s.Name = raw; return s; }
   s.Name = Unesc(parts[0]);
   int x, y;
   if (int.TryParse(parts[1], out x) && int.TryParse(parts[2], out y)) s.ClickPoint = new Point(x, y);
   s.Expectation = Unesc(parts[3]);
   s.AnchorPath = Unesc(parts[4]);
   if (parts.Length > 5) s.Enabled = parts[5] != "0";
   if (parts.Length > 6) s.Note = Unesc(parts[6]);
   return s;
  }

  static string Esc(string v) { return (v ?? "").Replace("|", "／").Replace("\r", " ").Replace("\n", " "); }
  static string Unesc(string v) { return v ?? ""; }

  // 导入/导出草稿（纯文本，给别人看或备份用）
  public string ExportDraft(string path) {
   try {
    File.WriteAllText(path, SerializeSteps(), new UTF8Encoding(false));
    AddLog("已导出草稿：" + path);
    return "已导出到 " + path;
   } catch (Exception ex) { AddLog("导出失败：" + ex.Message); return "导出失败：" + ex.Message; }
  }

  public string ImportDraft(string path) {
   try {
    var d = Store.Read(path);
    FeedHeader(Store.Get(d, "name", ""), Store.Get(d, "url", ""));
    int count = Store.Num(d, "count", 0);
    if (count <= 0) return "这个文件里没有步骤";
    Steps.Clear();
    for (int i = 0; i < count; i++) {
     var s = ParseStep(Store.Get(d, "step" + i, ""));
     if (s != null) Steps.Add(s);
    }
    AddLog("已导入草稿：" + path + "（" + Steps.Count + " 个步骤）");
    return "已导入 " + Steps.Count + " 个步骤";
   } catch (Exception ex) { AddLog("导入失败：" + ex.Message); return "导入失败：" + ex.Message; }
  }
 }
}
