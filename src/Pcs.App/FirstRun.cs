using System;
using System.Collections.Generic;
using System.IO;
using CoursePilot;

namespace Pcs {
 // 首次免责声明（6.6.0 起每个版本首次）+ 前 5 次打开课程的固定视口提醒（对齐 v1.1.0/v3 文档要求）
 public static class FirstRun {
  public const int ViewportHintLimit = 5;

  public static string StatePath {
   get { return Path.Combine(Store.Data, "ui-state.ini"); }
  }

  // 6.6.0：免责声明改成「每个版本首次启动出一次」—— 只认 disclaimerAcceptedVersion == 当前 ProductInfo.Version。
  // 旧版只写过 disclaimerAccepted=true 的（没有版本号）不算本版已接受，本版仍会弹出一次。
  public static bool DisclaimerAccepted { get { return DisclaimerAcceptedAt(StatePath); } }
  public static string DisclaimerAcceptedVersion { get { return DisclaimerAcceptedVersionAt(StatePath); } }
  public static int ViewportHintCount { get { return ViewportHintCountOf(StatePath); } }
  public static bool DisclaimerAcceptedAt(string path) { return string.Equals(DisclaimerAcceptedVersionAt(path), ProductInfo.Version, StringComparison.Ordinal); }
  public static string DisclaimerAcceptedVersionAt(string path) { return Str(path, "disclaimerAcceptedVersion", ""); }
  public static bool ShouldShowDisclaimer(string path) { return !DisclaimerAcceptedAt(path); }
  public static int ViewportHintCountOf(string path) { return Num(path, "viewportHints", 0); }

  // 接受 = 记下当前版本；同时保留旧的 disclaimerAccepted=true（旧读取方仍能读到），并保留文件里其它键。
  public static void AcceptDisclaimer(string path) {
   var d = File.Exists(path) ? Store.Read(path) : new Dictionary<string, string>();
   d["disclaimerAccepted"] = "true";
   d["disclaimerAcceptedVersion"] = ProductInfo.Version;
   Save(path, d);
  }

  // 基础配置引导：只在没看过时自动弹一次，之后可从设置重开
  public static bool GuideSeenAt(string path) { return Bool(path, "guideSeen", false); }
  public static bool ShouldShowGuide(string path) { return !GuideSeenAt(path); }
  public static void MarkGuideSeen(string path) { Set(path, "guideSeen", "true"); }
  public static bool ShouldShowViewportHint(string path) { return Num(path, "viewportHints", 0) < ViewportHintLimit; }
  public static int MarkViewportHint(string path) {
   int used = Num(path, "viewportHints", 0);
   if (used < ViewportHintLimit) { used++; Set(path, "viewportHints", used.ToString()); }
   return used;
  }

  static bool Bool(string path, string key, bool fallback) {
   if (!File.Exists(path)) return fallback;
   var d = Store.Read(path); return Store.Bool(d, key, fallback);
  }
  static int Num(string path, string key, int fallback) {
   if (!File.Exists(path)) return fallback;
   var d = Store.Read(path); return Store.Num(d, key, fallback);
  }
  static string Str(string path, string key, string fallback) {
   if (!File.Exists(path)) return fallback;
   var d = Store.Read(path);
   string v;
   return d.TryGetValue(key, out v) ? v : fallback;
  }
  static void Set(string path, string key, string value) {
   var d = File.Exists(path) ? Store.Read(path) : new Dictionary<string, string>();
   d[key] = value;
   Save(path, d);
  }
  static void Save(string path, Dictionary<string, string> d) {
   var sb = new System.Text.StringBuilder();
   foreach (var kv in d) sb.AppendLine(kv.Key + "=" + kv.Value);
   Store.Atomic(path, sb.ToString());
  }
 }
}
