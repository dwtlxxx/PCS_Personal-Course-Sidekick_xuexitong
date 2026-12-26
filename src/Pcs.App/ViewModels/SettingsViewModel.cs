using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Pcs {
 public sealed class SettingsViewModel : Observable, IDisposable {
  public Action<string> LogAppended;
  public IStore Store;
  public IAwakeService Awake = new CoreAwakeService();
  public string CaptureMethod = Options.CaptureModes[0];
  public string InputMethod = Options.InputModes[0];
  public bool PreventSleep = true;
  public bool KeepVisible = true;
  public string LogLevel = "普通";
  public string UiScale = "跟随系统";
  public bool MotionEnabled = true;
  public string Viewport = "1280 × 800";
  public string DataDir { get { return Store.Root; } }
  // 5.20.0：View 不再静态摸 Options —— 下拉列表与配对提示都从 VM 出
  public string[] CaptureModeList { get { return Options.CaptureModes; } }
  public string[] InputModeList { get { return Options.InputModes; } }
  public string[] LogLevelList { get { return Options.LogLevels; } }
  public string[] UiScaleList { get { return Options.UiScales; } }
  public bool PairingOk { get { return Options.PairingOk(CaptureMethod, InputMethod); } }
  public string PairingText { get { return Options.PairingText(CaptureMethod, InputMethod); } }

  public SettingsViewModel(IStore store = null) {
   Store = store ?? new CoreStore();
   CaptureMethod = Options.Read("capture", CaptureMethod);
   InputMethod = Options.Read("input", InputMethod);
   PreventSleep = Options.ReadBool("preventSleep", true);
   KeepVisible = Options.ReadBool("keepVisible", true);
   LogLevel = Options.Read("logLevel", "普通");
   UiScale = Options.Read("uiScale", "跟随系统");
   MotionEnabled = Options.ReadBool("motionEnabled", true);
   Motion.Enabled = MotionEnabled;
  }

  public void SetPreventSleep(bool on) {
   PreventSleep = on;
   try { Awake.Set(on); } catch (Exception) { }
   Options.Write("preventSleep", on ? "true" : "false");
  }
  public void SetKeepVisible(bool on) { KeepVisible = on; Options.Write("keepVisible", on ? "true" : "false"); }
  public void SetLogLevel(string level) { LogLevel = level; Options.Write("logLevel", level); }
  public void SetUiScale(string scale) { UiScale = scale; Options.Write("uiScale", scale); }
  public void SetMotion(bool on) { MotionEnabled = on; Motion.Enabled = on; Options.Write("motionEnabled", on ? "true" : "false"); }
  public void SetCapture(string mode) { CaptureMethod = mode; Options.Write("capture", mode); }
  public void SetInput(string mode) { InputMethod = mode; Options.Write("input", mode); }

  public void AddLog(string line) { var h = LogAppended; if (h != null) h(line); }

  public string Save() {
   try {
    SetCapture(CaptureMethod); SetInput(InputMethod);
    Options.Write("preventSleep", PreventSleep ? "true" : "false");
    Options.Write("keepVisible", KeepVisible ? "true" : "false");
    Options.Write("uiScale", UiScale);
    var sb = new StringBuilder();
    sb.AppendLine("capture=" + CaptureMethod);
    sb.AppendLine("input=" + InputMethod);
    sb.AppendLine("preventSleep=" + PreventSleep);
    sb.AppendLine("keepVisible=" + KeepVisible);
    sb.AppendLine("logLevel=" + LogLevel);
    sb.AppendLine("uiScale=" + UiScale);
    sb.AppendLine("viewport=" + Viewport);
    string path = Path.Combine(Store.Data, "ui-settings.ini");
    if (File.Exists(path)) { try { File.Copy(path, path + ".bak", true); } catch (Exception) { } }
    Store.Atomic(path, sb.ToString());
    AddLog("设置已保存");
    return "已保存";
   } catch (Exception ex) { AddLog("保存失败：" + ex.Message); return "保存失败：" + ex.Message; }
  }

  public void OpenLogFolder() {
   try {
    string dir = Path.Combine(Store.Root, "运行记录");
    Directory.CreateDirectory(dir);
    Process.Start("explorer.exe", "\"" + dir + "\"");
    AddLog("已打开日志目录：" + dir);
   } catch (Exception ex) { AddLog("打开日志目录失败：" + ex.Message); }
  }

  public void OpenDataFolder() {
   try {
    Directory.CreateDirectory(Store.Root);
    Process.Start("explorer.exe", "\"" + Store.Root + "\"");
    AddLog("已打开数据目录：" + Store.Root);
   } catch (Exception ex) { AddLog("打开数据目录失败：" + ex.Message); }
  }

  // 不删文件：把现有配置改名成 .bak-时间戳（可恢复），下次启动按默认值重建
  public string BackupAndReset() {
   try {
    string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
    int n = 0;
    string[] names = new string[] { "ui-options.ini", "ui-settings.ini", "ui-workshop.ini", "ui-state.ini" };
    foreach (string name in names) {
     string p = Path.Combine(Store.Data, name);
     if (File.Exists(p)) { File.Move(p, p + ".bak-" + stamp); n++; }
    }
    AddLog("已备份 " + n + " 个配置文件（位置：" + Store.Data + "，后缀 .bak-" + stamp + "）");
    if (n == 0) return "没有需要备份的配置";
    return "已备份 " + n + " 个配置，重启程序后恢复默认";
   } catch (Exception ex) { AddLog("备份失败：" + ex.Message); return "备份失败：" + ex.Message; }
  }

  public void Dispose() { try { Awake.Set(false); } catch (Exception) { } }
 }
}
