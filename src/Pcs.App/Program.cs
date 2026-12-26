using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Reflection;
using System.Windows.Forms;
using CoursePilot.Course;
using CoursePilot.Coaching;

namespace Pcs {
 // 自测用的脚本化视频探针：按顺序吐出预设的播放状态
 sealed class ScriptProbe : IVideoProbe {
  public VideoSample Current = new VideoSample();
  public VideoSample Sample() { return Current; }
 }

 // 自测用的假学习页：按脚本里被问到的关键字，回答「学习通页面现在是什么状态」
 sealed class FakePage {
  public bool Video = true, Paused = true, Ended;
  public double Time = 10, Duration = 600;
  public bool TaskDone, Quiz, NextAvailable, ScrollBottom;
  public bool NextConfirm;   // 5.9.0：点「下一节」后屏幕中央的确认弹窗
  public bool SubmitVisible = true;   // 6.5.3：测验页上有没有可见的「提交」按钮（成绩/查看答案页 = false）
  public string QType = "";            // 6.5.3：题型探测 JSON（"" = 无不支持题型）
  public int Clicks, Scrolls;
  public int NextScrollCalls;   // 5.31.0：测验页点「答完了」后有没有把「下一节」滚进视口
  public int VideoTabChecks;    // 5.32.0：视频模式有没有先点/看「视频」标签
  public string Answer(string js) {
   if (js.IndexOf("__pcsSubVis", StringComparison.Ordinal) >= 0) return (Quiz && SubmitVisible) ? "1" : "0";
   if (js.IndexOf("__pcsQType", StringComparison.Ordinal) >= 0) return QType;
   if (js.IndexOf("__nextConfirm", StringComparison.Ordinal) >= 0) return NextConfirm ? "下一节@5" : "";
   if (js.IndexOf("__scrollNext", StringComparison.Ordinal) >= 0) { NextScrollCalls++; return NextAvailable ? "1" : "0"; }
   if (js.IndexOf("__quizVisible", StringComparison.Ordinal) >= 0) return Quiz ? "1" : "0";
   if (js.IndexOf("scrollIntoView", StringComparison.Ordinal) >= 0) return "1";   // 5.11.0 ScrollToVideo
   if (js.IndexOf("querySelector('video')", StringComparison.Ordinal) >= 0) {
    if (!Video) return "[]";
    return "[{\"t\":" + Time.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"d\":" + Duration.ToString(System.Globalization.CultureInfo.InvariantCulture)
     + ",\"p\":" + (Paused ? "true" : "false") + ",\"e\":" + (Ended ? "true" : "false") + ",\"r\":4}]";
   }
   if (js.IndexOf("__quizReady", StringComparison.Ordinal) >= 0) return Quiz ? "1" : "0";
   if (js.IndexOf("__quizRect", StringComparison.Ordinal) >= 0) return Quiz ? "0,0,834,1115" : "";
   if (js.IndexOf("scrollingElement", StringComparison.Ordinal) >= 0) { Scrolls++; return ScrollBottom ? "0" : "600"; }
   if (js.IndexOf("questionList", StringComparison.Ordinal) >= 0) return Quiz ? "2" : "0";
   if (js.IndexOf("任务点已完成", StringComparison.Ordinal) >= 0) return TaskDone ? "1" : "0";
   if (js.IndexOf("dct2", StringComparison.Ordinal) >= 0) { if (Quiz) return "active"; Clicks++; return "clicked"; }   // 5.8.0 ClickTab：章节测验标签
   if (js.IndexOf("dct1", StringComparison.Ordinal) >= 0) { VideoTabChecks++; return "active"; }   // 5.8.0 ClickTab：视频标签（5.32.0 计数）
   if (js.IndexOf("章节测验", StringComparison.Ordinal) >= 0) { if (Quiz) return "0"; Clicks++; return "1"; }
   if (js.IndexOf("right2", StringComparison.Ordinal) >= 0) { if (NextAvailable) { Clicks++; return "selector:#right2"; } return ""; }
   if (js.IndexOf("v.play", StringComparison.Ordinal) >= 0) return "ok";
   if (js.IndexOf(".click()", StringComparison.Ordinal) >= 0) return "video";
   return "";
  }
 }

 static partial class Program {
  [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);

  [STAThread] static int Main(string[] args) {
   try { return Run(args); }
   catch (Exception ex) {
    string log = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
    try { File.WriteAllText(log, ex.ToString()); } catch (Exception) { }
    try { MessageBox.Show("PCS 启动失败：" + ex.Message + "\n\n详细信息：" + log, "PCS 启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch (Exception) { }
    return 3;
   }
  }

  static int Run(string[] args) {
   try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch (Exception) { }
   // --selftest 自己会把 Store.Root 指到 outDir\data-root；不先建 exe 旁的「个人配置」，避免自测污染 build\bin。
   bool selfTestRun = args.Length > 0 && args[0] == "--selftest";
   if (!selfTestRun) PrepareDataRoot();
   try {
    float uiScale = Options.UiScaleFactor(Options.Read("uiScale", "跟随系统"));
    AppTheme.SetScaleOverride(uiScale > 0f ? uiScale : 1f);   // 5.13.0：「跟随系统」默认按 100% 画 → 窗口=设计值 1200×900（之前按 150% → 1800×1350）
   } catch (Exception) { }
   Application.EnableVisualStyles();
   Application.SetCompatibleTextRenderingDefault(false);

   if (args.Length > 0 && (args[0] == "--open-diag" || args[0] == "--open")) return OpenDiagnostics(args);

   if (args.Length > 0 && args[0] == "--selftest") {
    string dir = args.Length > 1 ? args[1] : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest");
    return SelfTest(dir);
   }

   if (args.Length > 0 && args[0] == "--ui-diag") {
    string path = args.Length > 1 ? args[1] : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui-diag.txt");
    return UiDiag(path);
   }

   try { DefaultCalibrationData.Seed(); } catch (Exception) { }   // 5.12.0：内置默认标定（用户 5.11.0 示范的 4 个节点）
   int autoExit = 0;
   bool isSmoke = args.Length > 1 && args[0] == "--smoke" && int.TryParse(args[1], out autoExit);
   try {
    // 自检/冒烟模式不要弹模态框（否则脚本会卡住）
    if (!isSmoke) {
     if (!FirstRun.DisclaimerAccepted) {
      using (var d = new DisclaimerForm()) {
       if (d.ShowDialog() != DialogResult.OK) return 0;
       FirstRun.AcceptDisclaimer(FirstRun.StatePath);
      }
     }
    }
   } catch (Exception) { }

   var form = new MainForm();
   if (isSmoke) {
    var timer = new Timer();
    timer.Interval = Math.Max(500, autoExit);
    timer.Tick += delegate {
     timer.Stop();
     string logPath = Environment.GetEnvironmentVariable("PCS5_SMOKE_LOG");
     if (string.IsNullOrEmpty(logPath)) logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "smoke.log");
     try { File.AppendAllText(logPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " 启动成功 page=" + form.CurrentPage + " size=" + form.ClientSize.Width + "x" + form.ClientSize.Height + " dpi=" + AppTheme.DpiScale.ToString("0.00") + Environment.NewLine, Encoding.UTF8); } catch (Exception) { }
     form.Close();
    };
    timer.Start();
   }
   Application.Run(form);
   try { TrayNotify.Shutdown(); } catch (Exception) { }   // 6.6.0-r：正常退出（非自测）也要释放 NotifyIcon / 结束托盘消息循环
   return 0;
  }

  // 打开课程诊断：逐步记录，生成可分发的日志，便于定位“网页打不开”
  static int OpenDiagnostics(string[] args) {
   string url = args.Length > 1 && args[1].StartsWith("http") ? args[1] : "https://mooc1.chaoxing.com/";
   string logPath = args.Length > 2 ? args[2] : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "open-diag.log");
   try { string dir = Path.GetDirectoryName(Path.GetFullPath(logPath)); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir); } catch (Exception) { }
   StreamWriter writer = null;
   StringBuilder sb = new StringBuilder();
   try { writer = new StreamWriter(logPath, false, new UTF8Encoding(false)); writer.AutoFlush = true; } catch (Exception) { }
   Action<string> log = delegate(string line) {
    string text = DateTime.Now.ToString("HH:mm:ss.fff") + " " + line;
    sb.AppendLine(text);
    if (writer != null) { try { writer.WriteLine(text); } catch (Exception) { } }
   };
   try {
    log("diag start, url=" + url + " log=" + logPath);
    string edge = FindEdge();
    log("edge=" + (edge == null ? "NOT FOUND" : edge));
    try { Environment.SetEnvironmentVariable("CSP_FAST_DIAG", "1"); } catch (Exception) { }
    string[] modes = new string[] { "normal-window", "legacy+origins", "exact-legacy" };
    foreach (string mode in modes) {
     log("=== 尝试模式：" + mode + " ===");
     string modeValue = mode == "exact-legacy" ? "2" : (mode == "legacy+origins" ? "1" : "0");
     try { Environment.SetEnvironmentVariable("CSP_LEGACY_LAUNCH", modeValue); Environment.SetEnvironmentVariable("CSP_IGNORE_SESSION", "1"); } catch (Exception) { }
     try {
      log("调用 BrowserHost.Open …");
      CoursePilot.BrowserHost.Current.Open(url, 1280, 800);
      log("Open 成功：IsConnected=" + CoursePilot.BrowserHost.Current.IsConnected + " viewport=" + CoursePilot.BrowserHost.Current.ViewportSize + " handle=" + CoursePilot.BrowserHost.Current.Handle);
      try { log("document.title=" + CoursePilot.BrowserHost.Current.EvalText("document.title")); } catch (Exception exEval) { log("Eval 失败：" + exEval.GetType().Name + " " + exEval.Message); }
      try { using (var bmp = CoursePilot.BrowserHost.Current.Capture()) { log("Capture OK " + bmp.Width + "x" + bmp.Height); } } catch (Exception exCap) { log("Capture 失败：" + exCap.GetType().Name + " " + exCap.Message); }
     } catch (Exception ex) {
      log("模式 " + mode + " 失败：" + ex.GetType().Name + "：" + ex.Message);
      Exception inner = ex.InnerException;
      int depth = 0;
      while (inner != null && depth < 4) { log("  inner：" + inner.GetType().Name + "：" + inner.Message); inner = inner.InnerException; depth++; }
     } finally {
      try { CoursePilot.BrowserHost.Current.ShutdownDedicated(); log("已关闭本次诊断的专用 Edge"); } catch (Exception) { }
     }
    }
    try { Environment.SetEnvironmentVariable("CSP_LEGACY_LAUNCH", null); } catch (Exception) { }
    try { WriteBrowserLogTail(log); } catch (Exception) { }
    log("diag end");
   } finally {
    try { if (writer != null) writer.Dispose(); } catch (Exception) { }
   }
   try { MessageBox.Show("诊断完成，日志：\n" + logPath, "PCS 打开课程诊断", MessageBoxButtons.OK, MessageBoxIcon.Information); } catch (Exception) { }
   return 0;
  }

  static void WriteBrowserLogTail(Action<string> log) {
   try {
    string p = Path.Combine(CoursePilot.Store.Data, "edge-launch.log");
    if (!File.Exists(p)) return;
    string[] lines = File.ReadAllLines(p, Encoding.UTF8);
    int from = Math.Max(0, lines.Length - 40);
    for (int i = from; i < lines.Length; i++) log("  core: " + lines[i]);
   } catch (Exception) { }
  }

  static string FindEdge() {
   string[] candidates = new string[] {
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe"),
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Edge\Application\msedge.exe")
   };
   foreach (string c in candidates) if (File.Exists(c)) return c;
   return null;
  }

  // 5.3.0：所有数据/日志只写**软件本体**（exe 同目录的「个人配置」）。其它地方一律不写（不再退 C 盘）。
  static void PrepareDataRoot() {
   string appRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "个人配置");
   Directory.CreateDirectory(appRoot);
   string probe = Path.Combine(appRoot, ".writable-probe");
   File.WriteAllText(probe, "1");
   CoursePilot.Store.Root = appRoot;
   CoursePilot.Store.Init();
   MigrateOldData(appRoot);
  }

  // 旧版本把配置放在了 %LOCALAPPDATA%\PCS：第一次用新目录时把设置/标定复制过来（复制完不再用旧路径）
  static void MigrateOldData(string newRoot) {
   try {
    string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCS");
    string oldData = Path.Combine(old, "data");
    if (!Directory.Exists(oldData)) return;
    string newData = Path.Combine(newRoot, "data");
    if (File.Exists(Path.Combine(newData, "ui-options.ini"))) return;
    Directory.CreateDirectory(newData);
    foreach (var f in new string[] { "ui-options.ini", "pcs-calibration.ini", "pcs-calibration.ini.bak", "ui-state.ini", "browser-session.ini" }) {
     string src = Path.Combine(oldData, f);
     if (File.Exists(src)) File.Copy(src, Path.Combine(newData, f), true);
    }
    string cal = Path.Combine(oldData, "calibration");
    if (Directory.Exists(cal)) {
     Directory.CreateDirectory(Path.Combine(newData, "calibration"));
     foreach (var f in Directory.GetFiles(cal)) File.Copy(f, Path.Combine(newData, "calibration", Path.GetFileName(f)), true);
    }
   } catch (Exception) { }
  }

  // ---------------- 自测 ----------------
  static int SelfTest(string dir) {
   Directory.CreateDirectory(dir);
   try {
    string dataRoot = Path.Combine(dir, "data-root-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
    Directory.CreateDirectory(dataRoot);
    CoursePilot.Store.Root = dataRoot;
    CoursePilot.Store.Init();
   } catch (Exception) { }
   var report = new StringBuilder();
   int checks = 0, failures = 0;
   // 自测一律跟随系统 DPI，避免用户把「界面缩放」设成固定值后截图尺寸漂移
   AppTheme.SetScaleOverride(1f);   // 5.13.0：自测也按真实默认（100% → 1200×900）跑
   // 自测关掉动效：截图与断言必须是确定性的终态
   Motion.Enabled = false;
   Motion.StopAll();
   report.AppendLine("PCS SELFTEST " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
   report.AppendLine("dpiScale=" + AppTheme.DpiScale.ToString("0.00") + " screen=" + Screen.PrimaryScreen.Bounds.Width + "x" + Screen.PrimaryScreen.Bounds.Height);

   // 1) 选项表：已恢复的能力必须在列表里，且映射到真实枚举
   {
    checks += 14;
    var bad = new System.Collections.Generic.List<string>();
    if (Options.CaptureModes.Length < 3) bad.Add("capture modes < 3");
    if (Options.InputModes.Length < 4) bad.Add("input modes < 4");
    if (Array.IndexOf(Options.FinishActions, "继续下一门（自动点下一门/下一章）") < 0) bad.Add("finish action missing 继续下一门");
    if (Options.AnswerChannels.Length < 2) bad.Add("answer channels < 2");
    if (Options.Providers.Length < 5) bad.Add("providers < 5");
    if (Options.SaveModes.Length < 3) bad.Add("save modes < 3");
    if (Options.Capture(Options.CaptureModes[1]) != CoursePilot.CaptureMethod.PrintWindow) bad.Add("capture map PrintWindow");
    if (Options.Capture(Options.CaptureModes[2]) != CoursePilot.CaptureMethod.Screen) bad.Add("capture map Screen");
    if (Options.Capture(Options.CaptureModes[0]) != CoursePilot.CaptureMethod.BrowserCdp) bad.Add("capture map CDP");
    if (Options.Input(Options.InputModes[1]) != CoursePilot.InputMethod.SendInput) bad.Add("input map SendInput");
    if (Options.Input(Options.InputModes[2]) != CoursePilot.InputMethod.PostMessage) bad.Add("input map PostMessage");
    if (Options.Input(Options.InputModes[3]) != CoursePilot.InputMethod.UIAutomation) bad.Add("input map UIA");
    if (!Options.PairingOk(Options.CaptureModes[0], Options.InputModes[0])) bad.Add("pairing cdpc+cdp should be ok");
    if (Options.PairingOk(Options.CaptureModes[1], Options.InputModes[0])) bad.Add("pairing printwindow+cdp should fail");
    if (Options.ProviderEndpoint("硅基流动").IndexOf("siliconflow", StringComparison.OrdinalIgnoreCase) < 0) bad.Add("siliconflow endpoint");
    if (Array.IndexOf(Options.Providers, "DeepSeek") < 0) bad.Add("DeepSeek provider missing");
    if (Options.ProviderEndpoint("DeepSeek").IndexOf("api.deepseek.com", StringComparison.OrdinalIgnoreCase) < 0) bad.Add("DeepSeek endpoint");
    if (Options.ProviderModel("DeepSeek") != "deepseek-v4-flash-vision-exp") bad.Add("DeepSeek default model");
    foreach (string b in bad) { report.AppendLine("FAIL OPTION " + b); failures++; }
    checks += 2;
    string probeKey = "selftest" + Guid.NewGuid().ToString("N");
    Options.Write(probeKey, "v1");
    if (Options.Read(probeKey, "") != "v1") { report.AppendLine("FAIL options persistence"); failures++; }

    string secret = "sk-" + Guid.NewGuid().ToString("N");
    if (Options.Unprotect(Options.Protect(secret)) != secret) { report.AppendLine("FAIL DPAPI roundtrip"); failures++; }
    checks += 2;
    if (Options.UiScaleFactor("150%") != 1.5f) { report.AppendLine("FAIL ui scale 150%"); failures++; }
    if (Options.UiScaleFactor("跟随系统") != 0f) { report.AppendLine("FAIL ui scale follow system"); failures++; }
   }

   // 2) 首次声明 / 5 次视口提醒 逻辑自检
   {
    string st = Path.Combine(dir, "firstrun-test-" + Guid.NewGuid().ToString("N") + ".ini");
    checks += 4;
    if (!FirstRun.ShouldShowViewportHint(st)) { report.AppendLine("FAIL viewport hint should show initially"); failures++; }
    for (int i = 0; i < 5; i++) FirstRun.MarkViewportHint(st);
    if (FirstRun.ShouldShowViewportHint(st)) { report.AppendLine("FAIL viewport hint should stop after 5"); failures++; }
    FirstRun.MarkViewportHint(st);
    if (FirstRun.ViewportHintCountOf(st) != 5) { report.AppendLine("FAIL hint count should stay 5, got " + FirstRun.ViewportHintCountOf(st)); failures++; }
    FirstRun.AcceptDisclaimer(st);
    if (!FirstRun.DisclaimerAcceptedAt(st)) { report.AppendLine("FAIL disclaimer flag not persisted"); failures++; }
   }

   // 3a) 5.24.0 构造注入：所有依赖都能从外面塞进来（不传就用默认实现）
   {
    var fh = new FakeHost(); var fst = new FakeStore(); var fai = new FakeAi(); var fpf = new FakePreflight(); var fco = new FakeCoach();
    using (var inj = new LongGrassViewModel(fh, fst, fai, fpf)) {
     checks += 4;
     if (!ReferenceEquals(inj.Host, fh)) { report.AppendLine("FAIL DI LongGrass Host"); failures++; }
     if (!ReferenceEquals(inj.Store, fst)) { report.AppendLine("FAIL DI LongGrass Store"); failures++; }
     if (!ReferenceEquals(inj.Ai, fai)) { report.AppendLine("FAIL DI LongGrass Ai"); failures++; }
     if (!ReferenceEquals(inj.PreflightSvc, fpf)) { report.AppendLine("FAIL DI LongGrass Preflight"); failures++; }
     checks += 2;
     if (inj.Matcher == null) { report.AppendLine("FAIL DI LongGrass Matcher default missing"); failures++; }
     if (inj.VideoProbes == null) { report.AppendLine("FAIL DI LongGrass VideoProbes default missing"); failures++; }
     inj.PreflightSvc.CanStart(inj.BuildCheckRows());
     checks += 1;
     if (fpf.Calls == 0) { report.AppendLine("FAIL DI preflight fake not used"); failures++; }
     if (!ReferenceEquals(inj.Video.Host, fh) || !ReferenceEquals(inj.Quiz.Host, fh)) { report.AppendLine("FAIL DI VideoFlow/QuizFlow Host should be the injected host"); failures++; }
    }
    using (var aw = new AnswerViewModel(fh, fai)) {
     checks += 2;
     if (!ReferenceEquals(aw.Host, fh)) { report.AppendLine("FAIL DI Answer Host"); failures++; }
     if (!ReferenceEquals(aw.Ai, fai)) { report.AppendLine("FAIL DI Answer Ai"); failures++; }
    }
    var wv = new WorkshopViewModel(fh, fst);
    checks += 1;
    if (!ReferenceEquals(wv.Store, fst)) { report.AppendLine("FAIL DI Workshop Store"); failures++; }
    var sv = new SettingsViewModel(fst);
    checks += 1;
    if (!ReferenceEquals(sv.Store, fst)) { report.AppendLine("FAIL DI Settings Store"); failures++; }
   }

   // 3b) 5.26.0 architecture guard：ViewModel / View 的成员里不能出现 CoursePilot 类型
   {
    checks += 1;
    int coreRefs = 0; string where = "";
    var asm = typeof(MainForm).Assembly;
    foreach (Type t in asm.GetTypes()) {
     if (!(t.Name.EndsWith("ViewModel") || t.Name.EndsWith("View"))) continue;
     foreach (MemberInfo mi in t.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)) {
      Type ft = null;
      var mth = mi as MethodInfo;
      if (mth != null) {
       if (TypeTouchesCore(mth.ReturnType)) { coreRefs++; where += t.Name + "." + mth.Name + " ret; "; }
       foreach (var pp in mth.GetParameters()) if (TypeTouchesCore(pp.ParameterType)) { coreRefs++; where += t.Name + "." + mth.Name + "(" + pp.Name + "); "; }
       continue;
      }
      var fi = mi as FieldInfo; if (fi != null) ft = fi.FieldType;
      var pi = mi as PropertyInfo; if (pi != null) ft = pi.PropertyType;
      if (ft != null && TypeTouchesCore(ft)) { coreRefs++; where += t.Name + "." + mi.Name + "; "; }
     }
    }
    if (coreRefs > 0) { report.AppendLine("FAIL architecture guard: ViewModel/View still touch Core types: " + coreRefs + " → " + where); failures++; }
   }

   // 3) 平台联动 + 开始/停止 条件（用 FakeHost，不碰真浏览器）
   {
    var probeVm = new LongGrassViewModel();
    probeVm.Host = new FakeHost();
    probeVm.ApplyPlatform("智慧树");
    checks += 8;
    if (LongGrassViewModel.Platforms.Length != 1 || LongGrassViewModel.Platforms[0] != "超星学习通") { report.AppendLine("FAIL only chaoxing platform should remain"); failures++; }
    if (probeVm.Platform != "超星学习通") { report.AppendLine("FAIL legacy platform should normalize to chaoxing: " + probeVm.Platform); failures++; }
    if (probeVm.Url.IndexOf("chaoxing", StringComparison.OrdinalIgnoreCase) < 0) { report.AppendLine("FAIL platform url not auto-filled: " + probeVm.Url); failures++; }
    if (!LongGrassViewModel.IsWebUrl("https://mooc1.chaoxing.com/") || LongGrassViewModel.IsWebUrl("ftp://x") || LongGrassViewModel.IsWebUrl("")) { report.AppendLine("FAIL web url validation"); failures++; }
    probeVm.SetUrl("https://mooc1.chaoxing.com/course/123");
    if (probeVm.Url != "https://mooc1.chaoxing.com/course/123") { report.AppendLine("FAIL url editable"); failures++; }
    probeVm.SetUrl("https://mooc1.chaoxing.com/");
    // 旧配置迁移：别的平台 + 它的官网地址 → 一律归一学习通，网址不得沿用旧平台
    Options.Write("platform", "智慧树"); Options.Write("url", "https://www.zhihuishu.com/");
    var mig = new LongGrassViewModel();
    if (mig.Platform != "超星学习通") { report.AppendLine("FAIL migration platform: " + mig.Platform); failures++; }
    if (mig.Url.IndexOf("zhihuishu", StringComparison.OrdinalIgnoreCase) >= 0) { report.AppendLine("FAIL migration should drop old platform url: " + mig.Url); failures++; }
    if (Options.Read("platform", "") != "超星学习通") { report.AppendLine("FAIL migration not persisted: " + Options.Read("platform", "")); failures++; }
    mig.Dispose();
    Options.Write("platform", "超星学习通"); Options.Write("url", "https://mooc1.chaoxing.com/");
    if (LongGrassViewModel.StudyModes.Length != 2) { report.AppendLine("FAIL should have exactly 2 tasks: " + LongGrassViewModel.StudyModes.Length); failures++; }
    if (probeVm.StudyMode != LongGrassViewModel.StudyModes[0]) { report.AppendLine("FAIL default task should be 播放视频: " + probeVm.StudyMode); failures++; }
    probeVm.SetStudyMode(LongGrassViewModel.StudyModes[1]);
    if (!probeVm.IsQuizMode) { report.AppendLine("FAIL quiz task should stick"); failures++; }
    probeVm.SetStudyMode(LongGrassViewModel.StudyModes[0]);
    if (probeVm.IsQuizMode) { report.AppendLine("FAIL video task should stick"); failures++; }
    if (probeVm.CanStart) { report.AppendLine("FAIL CanStart should be false before opening course"); failures++; }

    checks += 8;
    if (string.IsNullOrEmpty(probeVm.StartBlockReason)) { report.AppendLine("FAIL StartBlockReason should explain why start is disabled"); failures++; }
    var fake = (FakeHost)probeVm.Host;
    fake.Connected = true;
    if (!probeVm.CanStart) { report.AppendLine("FAIL CanStart should be true after connect: " + probeVm.StartBlockReason); failures++; }
    probeVm.SetInput(Options.InputModes[0]);
    probeVm.SetCapture(Options.CaptureModes[1]);
    // 5.1.0：新流程用页面 DOM 点击，不走坐标 → 截图/输入不配对只是提醒，不再挡「开始」
    if (!probeVm.CanStart) { report.AppendLine("FAIL mismatch should not block start in 5.1.0: " + probeVm.StartBlockReason); failures++; }
    bool mismatchWarned = false;
    foreach (var it in probeVm.BuildCheckRows()) if (it.Id == "pair" && it.Level == CheckState.Warn) mismatchWarned = true;
    if (!mismatchWarned) { report.AppendLine("FAIL pair mismatch should be a warning in preflight"); failures++; }
    probeVm.SetCapture(Options.CaptureModes[0]);
    if (!probeVm.CanStart) { report.AppendLine("FAIL CanStart should recover after fixing mismatch"); failures++; }
    if (!probeVm.Start()) { report.AppendLine("FAIL Start should succeed when conditions met"); failures++; }
    if (!probeVm.Running || !probeVm.CanStop) { report.AppendLine("FAIL Running/CanStop after Start"); failures++; }
    probeVm.Stop("");
    if (probeVm.Running || probeVm.CanStop) { report.AppendLine("FAIL still running after Stop"); failures++; }
    checks += 2;
    probeVm.SetCapture("窗口截图（PrintWindow，可后台）");
    if (Options.PairingText(probeVm.CaptureMode, probeVm.InputMode).IndexOf("配对不一致") < 0) { report.AppendLine("FAIL PairingText mismatch text"); failures++; }
    probeVm.SetCapture(Options.CaptureModes[0]);
    probeVm.Dispose();
   }

   // 4) 任务工坊：增删改 + 草稿 + 任务包（.csp-task）往返
   {
    var wm = new WorkshopViewModel();
    wm.Steps.Clear();
    wm.AddStep("打开视频页");
    wm.AddStep("点下一节");
    checks += 6;
    if (wm.Steps.Count != 2) { report.AppendLine("FAIL workshop add"); failures++; }
    if (!wm.MoveStep(0, 1) || wm.Steps[0].Name != "点下一节") { report.AppendLine("FAIL workshop move"); failures++; }
    if (!wm.RenameStep(0, "步骤A") || wm.Steps[0].Name != "步骤A") { report.AppendLine("FAIL workshop rename"); failures++; }
    if (!wm.RemoveStep(1) || wm.Steps.Count != 1) { report.AppendLine("FAIL workshop remove"); failures++; }
    string saveText = wm.Save();
    if (saveText.IndexOf("失败") >= 0 || !File.Exists(wm.DraftPath)) { report.AppendLine("FAIL workshop save: " + saveText); failures++; }
    string draftPath = Path.Combine(dir, "workshop-export.ini");
    wm.ExportDraft(draftPath);
    if (!File.Exists(draftPath)) { report.AppendLine("FAIL workshop draft export"); failures++; }

    // 草稿往返
    checks += 3;
    var wm2 = new WorkshopViewModel();
    wm2.Steps.Clear();
    string imp = wm2.ImportDraft(draftPath);
    if (imp.IndexOf("失败") >= 0 || wm2.Steps.Count != 1) { report.AppendLine("FAIL workshop draft import: " + imp); failures++; }
    if (wm2.Steps[0].Name != "步骤A") { report.AppendLine("FAIL workshop draft content"); failures++; }
    if (wm2.TaskName != wm.TaskName) { report.AppendLine("FAIL workshop draft name"); failures++; }

    // 任务包往返：带上点击点、预期、锚点图
    checks += 6;
    var packVm = new WorkshopViewModel();
    packVm.Steps.Clear();
    packVm.TaskName = "超星·测试任务";
    packVm.Url = "https://mooc1.chaoxing.com/";
    string fixtures = Path.Combine(dir, "fixtures");
    Directory.CreateDirectory(fixtures);
    string anchor = Path.Combine(fixtures, "anchor-test.png");
    using (var bmp = new Bitmap(64, 32)) { using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.White); g.FillRectangle(Brushes.SteelBlue, 4, 4, 20, 12); } bmp.Save(anchor, System.Drawing.Imaging.ImageFormat.Png); }
    var st1 = packVm.AddStep("点播放");
    st1.ClickPoint = new Point(640, 400); st1.Expectation = "页面变了"; st1.AnchorPath = anchor;
    var st2 = packVm.AddStep("点下一节");
    st2.ClickPoint = new Point(1000, 700); st2.Expectation = "出现这个图";
    string packPath = Path.Combine(dir, "demo-task.csp-task");
    string packMsg = TaskPack.Export(packVm, packPath);
    if (packMsg.IndexOf("失败") >= 0 || !File.Exists(packPath)) { report.AppendLine("FAIL taskpack export: " + packMsg); failures++; }
    var packIn = new WorkshopViewModel();
    packIn.Steps.Clear();
    string inMsg = TaskPack.Import(packIn, packPath);
    if (inMsg.IndexOf("失败") >= 0 || packIn.Steps.Count != 2) { report.AppendLine("FAIL taskpack import: " + inMsg); failures++; }
    if (packIn.Steps[0].Name != "点播放" || packIn.Steps[0].ClickPoint.X != 640) { report.AppendLine("FAIL taskpack step point"); failures++; }
    if (packIn.Steps[0].Expectation != "页面变了") { report.AppendLine("FAIL taskpack expectation"); failures++; }
    if (string.IsNullOrEmpty(packIn.Steps[0].AnchorPath) || !File.Exists(packIn.Steps[0].AnchorPath)) { report.AppendLine("FAIL taskpack anchor not restored"); failures++; }
    if (packIn.TaskName != "超星·测试任务") { report.AppendLine("FAIL taskpack name: " + packIn.TaskName); failures++; }
    if (packIn.Steps[1].ClickPoint.Y != 700) { report.AppendLine("FAIL taskpack second step point"); failures++; }
   }


   // 5) 答题 / 设置 的配置持久化
   {
    var am = new AnswerViewModel();
    am.Host = new FakeHost();
    am.SetProvider("OpenRouter");
    checks += 4;
    if (am.Endpoint.IndexOf("openrouter", StringComparison.OrdinalIgnoreCase) < 0) { report.AppendLine("FAIL answer provider endpoint"); failures++; }
    am.Model = "test-model"; am.ApiKey = "sk-test";
    am.SaveSettings();
    var am2 = new AnswerViewModel();
    if (am2.Model != "test-model") { report.AppendLine("FAIL answer model persistence"); failures++; }
    if (am2.ApiKey != "sk-test") { report.AppendLine("FAIL answer key persistence"); failures++; }
    if (am2.Provider != "OpenRouter") { report.AppendLine("FAIL answer provider persistence"); failures++; }

    var sm = new SettingsViewModel();
    checks += 3;
    sm.SetKeepVisible(false);
    if (Options.ReadBool("keepVisible", true)) { report.AppendLine("FAIL keepVisible persistence"); failures++; }
    sm.SetKeepVisible(true);
    sm.SetCapture(Options.CaptureModes[1]);
    sm.SetInput(Options.InputModes[1]);
    if (sm.Save().IndexOf("已保存") < 0) { report.AppendLine("FAIL settings save"); failures++; }
    if (!File.Exists(Path.Combine(CoursePilot.Store.Data, "ui-settings.ini"))) { report.AppendLine("FAIL settings ini missing"); failures++; }
   }

   // 5.4) 动效工具：缓动端点、颜色插值、关闭时立即到终态
   {
    checks += 5;
    if (Motion.EaseOut(0) != 0) { report.AppendLine("FAIL ease 0"); failures++; }
    if (Math.Abs(Motion.EaseOut(1) - 1) > 0.0001) { report.AppendLine("FAIL ease 1"); failures++; }
    if (!(Motion.EaseOut(0.5) > 0.5)) { report.AppendLine("FAIL ease should be ease-out"); failures++; }
    Color mid = Motion.Lerp(Color.Black, Color.White, 0.5);
    if (mid.R < 120 || mid.R > 135) { report.AppendLine("FAIL color lerp: " + mid.R); failures++; }
    Motion.Enabled = false;
    double seen = -1;
    Motion.Run(200, delegate(double t) { seen = t; }, null);
    if (seen != 1) { report.AppendLine("FAIL motion disabled should jump to end"); failures++; }
   }

   // 5.5) 自绘下拉框：选项、选中、键盘可导航、Text 回读
   {
    var sb = new SelectBox();
    sb.SetItems(new string[] { "甲", "乙", "丙" });
    checks += 5;
    if (sb.Items.Count != 3) { report.AppendLine("FAIL select items"); failures++; }
    sb.SelectedIndex = 1;
    if (sb.SelectedItem != "乙" || sb.Text != "乙") { report.AppendLine("FAIL select index/text: " + sb.Text); failures++; }
    sb.SelectedIndex = 99;
    if (sb.SelectedIndex != 2) { report.AppendLine("FAIL select clamp: " + sb.SelectedIndex); failures++; }
    sb.Text = "甲";
    if (sb.SelectedIndex != 0) { report.AppendLine("FAIL select set-by-text"); failures++; }
    sb.SetItems(new string[] { "只有一个" });
    if (sb.SelectedIndex != 0 || sb.Text != "只有一个") { report.AppendLine("FAIL select resets on SetItems"); failures++; }
    sb.Dispose();
   }

   // 5.6) 标定 v2：模板 + 上下文 + 运行时找回 + 失效（不是只看「存了个坐标」）
   {
    Calibration.Clear();
    checks += 15;
    var fake = new FakeHost(); fake.Connected = true; fake.EvalResult = "";   // 模拟页面里找不到文字按钮
    var vm = new LongGrassViewModel(); vm.Host = fake;
    // 前面的设置测试会把全局 options 改成 PrintWindow/SendInput，这里显式切回默认的 CDP 组合
    vm.SetCapture(Options.CaptureModes[0]); vm.SetInput(Options.InputModes[0]);

    string fixDir = Path.Combine(dir, "fixtures"); Directory.CreateDirectory(fixDir);
    string tplPath = Path.Combine(fixDir, "cal-test-template.png");
    using (var shot0 = fake.Capture(vm.CaptureMode)) {
     var region = new Rectangle(536, 326, 208, 64);   // 比蓝色块略大一圈：纯色模板会被 Vision 的方差门槛拒绝
     using (var tpl = Coach.Crop(shot0, region)) tpl.Save(tplPath, ImageFormat.Png);
     var cp = new CalibrationPoint();
     cp.Role = Calibration.RoleNext; cp.X = 640; cp.Y = 358;
     cp.AnchorX = region.X; cp.AnchorY = region.Y; cp.AnchorW = region.Width; cp.AnchorH = region.Height;
     cp.AnchorPath = tplPath; cp.Expectation = "页面变了（进入下一节）";
     cp.CaptureMode = vm.CaptureMode; cp.InputMode = vm.InputMode;
     cp.ViewportW = shot0.Width; cp.ViewportH = shot0.Height;
     cp.Score = 1.0; cp.Candidates = 1;
     cp.CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
     if (!Calibration.Save(cp)) { report.AppendLine("FAIL calibration v2 save"); failures++; }
    }
    var got = Calibration.Get(Calibration.RoleNext);
    if (got == null || got.X != 640 || got.AnchorW != 208 || !got.HasAnchor || !got.HasContext) { report.AppendLine("FAIL calibration v2 read back: " + (got == null ? "null" : (got.X + "," + got.AnchorW + " anchor=" + got.HasAnchor + " ctx=" + got.HasContext))); failures++; }
    if (Calibration.UsableCount() != 1) { report.AppendLine("FAIL usable count " + Calibration.UsableCount()); failures++; }

    // 文字没找到 → 用模板在当前画面里找回 → 点 (640,358)
    vm.ClickCalibrated(Calibration.RoleNext, "推进");
    if (fake.LastClickX != 640 || fake.LastClickY != 358) { report.AppendLine("FAIL template match click: got (" + fake.LastClickX + "," + fake.LastClickY + ")"); failures++; }
    bool sawTemplate = false; foreach (var line in vm.Log) if (line.IndexOf("用示范模板找回目标") >= 0) sawTemplate = true;
    if (!sawTemplate) { report.AppendLine("FAIL template match log missing"); failures++; }

    // 上下文不符（改了截图方式）→ 拒绝，不点
    int clicksBefore = fake.ClickCount;
    vm.SetCapture(Options.CaptureModes[1]);
    vm.ClickCalibrated(Calibration.RoleNext, "推进");
    if (fake.ClickCount != clicksBefore) { report.AppendLine("FAIL context mismatch should block click"); failures++; }
    bool toldCtx = false; foreach (var line in vm.Log) if (line.IndexOf("环境与现在不同") >= 0) toldCtx = true;
    if (!toldCtx) { report.AppendLine("FAIL context mismatch log missing"); failures++; }
    vm.SetCapture(Options.CaptureModes[0]);

    // 画面变了（模板找不到）→ 不盲点，并标失效
    fake.BlankCapture = true;
    clicksBefore = fake.ClickCount;
    vm.ClickCalibrated(Calibration.RoleNext, "推进");
    if (fake.ClickCount != clicksBefore) { report.AppendLine("FAIL anchor miss should not click"); failures++; }
    var afterMiss = Calibration.Get(Calibration.RoleNext);
    if (afterMiss == null || !afterMiss.Stale) { report.AppendLine("FAIL anchor miss should mark stale"); failures++; }
    // 失效之后，即使画面恢复也不再用它
    fake.BlankCapture = false;
    clicksBefore = fake.ClickCount;
    vm.ClickCalibrated(Calibration.RoleNext, "推进");
    if (fake.ClickCount != clicksBefore) { report.AppendLine("FAIL stale calibration should not be used"); failures++; }

    // 旧版格式（没有模板和上下文）→ 标记 Legacy，不可用
    Calibration.Clear();
    File.WriteAllText(Calibration.Path, Calibration.RoleNext + "=638|356|点完：页面变了|" + tplPath + "\n", new UTF8Encoding(false));
    var legacy = Calibration.Get(Calibration.RoleNext);
    if (legacy == null || !legacy.Legacy) { report.AppendLine("FAIL legacy record should be flagged"); failures++; }
    clicksBefore = fake.ClickCount;
    vm.ClickCalibrated(Calibration.RoleNext, "推进");
    if (fake.ClickCount != clicksBefore) { report.AppendLine("FAIL legacy calibration should not be clicked"); failures++; }

    // 没有标定 → 不乱点
    Calibration.Clear();
    clicksBefore = fake.ClickCount;
    vm.ClickCalibrated(Calibration.RoleNext, "推进");
    if (fake.ClickCount != clicksBefore) { report.AppendLine("FAIL should not click without calibration"); failures++; }
    bool toldUser = false; foreach (var line in vm.Log) if (line.IndexOf("没有可用的示范标定") >= 0) toldUser = true;
    if (!toldUser) { report.AppendLine("FAIL missing no-calibration hint"); failures++; }
    vm.Dispose();
   }

   // 5.6b) 页面读视频状态（含同源 iframe 的查询）
   {
    checks += 3;
    var pf = new FakeHost(); pf.Connected = true;
    pf.EvalResult = "[{\"t\":12.5,\"d\":600,\"p\":false,\"e\":false,\"r\":4}]";
    var vs = ChaoXingPage.ReadVideo(pf);
    if (!vs.HasVideo || Math.Abs(vs.Time - 12.5) > 0.01) { report.AppendLine("FAIL video probe did not read state"); failures++; }
    if (ChaoXingPage.VideoJs.IndexOf("iframe") < 0) { report.AppendLine("FAIL video probe should look inside iframes"); failures++; }
    pf.EvalResult = "fake-eval";
    if (ChaoXingPage.ReadVideo(pf).HasVideo) { report.AppendLine("FAIL non-json eval should not count as video"); failures++; }
   }

   // 5.6c) 灰色三角形播放按钮（视觉兜底）
   {
    checks += 3;
    using (var bmp = new Bitmap(400, 300)) {
     using (var g = Graphics.FromImage(bmp)) {
      g.Clear(Color.White);
      g.FillPolygon(Brushes.Gray, new Point[] { new Point(150, 100), new Point(150, 180), new Point(220, 140) });
     }
     Point cc;
     if (!PlayTriangle.Find(bmp, new Rectangle(0, 0, 400, 300), out cc)) { report.AppendLine("FAIL play triangle not found"); failures++; }
     if (Math.Abs(cc.X - 185) > 8 || Math.Abs(cc.Y - 140) > 8) { report.AppendLine("FAIL play triangle center off: " + cc); failures++; }
     using (var white = new Bitmap(400, 300)) {
      using (var g2 = Graphics.FromImage(white)) g2.Clear(Color.White);
      Point cc2;
      if (PlayTriangle.Find(white, new Rectangle(0, 0, 400, 300), out cc2)) { report.AppendLine("FAIL blank page should not find a triangle"); failures++; }
     }
    }
   }

   // 5.6d) 5.4.0：同源 iframe 递归到第 3 层；任务点已完成是 aria-label 不是 innerText
   {
    checks += 3;
    if (ChaoXingPage.VideoJs.IndexOf("__q=[document]") < 0) { report.AppendLine("FAIL deep docs traversal missing in VideoJs"); failures++; }
    string seen = "";
    var fh = new FakeHost(); fh.EvalHook = delegate(string js) { seen = js; return "0"; };
    ChaoXingPage.TaskDone(fh);
    if (seen.IndexOf("aria-label") < 0) { report.AppendLine("FAIL TaskDone should look at aria-label"); failures++; }
    if (seen.IndexOf("ans-job-finished") < 0) { report.AppendLine("FAIL TaskDone should look at ans-job-finished"); failures++; }
   }

   // 5.6e) 5.5.0 自动答题：从 AI 答案文本里认出 题号 → 选项字母 / 对错
   {
    checks += 4;
    var am = QuizAutoFill.ParseAnswerMap("1. B  2. AC  3. 对  4. 错");
    if (am.Count != 4 || am[1] != "B" || am[2] != "AC" || am[3] != "对" || am[4] != "错") { report.AppendLine("FAIL answer map 1: " + string.Join(",", am)); failures++; }
    var am2 = QuizAutoFill.ParseAnswerMap("答案：1、A  2、BD  3、正确");
    if (am2.Count != 3 || am2[1] != "A" || am2[2] != "BD" || am2[3] != "对") { report.AppendLine("FAIL answer map 2"); failures++; }
    var am3 = QuizAutoFill.ParseAnswerMap("1. C\n2. AD\n解释：第2题如果不确定可以选A或D");
    if (am3.Count != 2 || am3[1] != "C" || am3[2] != "AD") { report.AppendLine("FAIL answer map 3"); failures++; }
    if (QuizAutoFill.ParseAnswerMap("看不清").Count != 0) { report.AppendLine("FAIL answer map should be empty for unclear answer"); failures++; }
   }

   // 6.5.1) 图像识别双校验纯函数：Canon / ParseObserved / Compare / 填写提示词 / 防反选 / 坐标换算（断言在 QuizVisualSelfTest.cs）
   {
    checks += QuizVisualSelfTest.Checks;
    failures += QuizVisualSelfTest.Run(report);
   }

   // 6.5.2 终审遗留三条（VideoFlow 确认弹窗 / Canon 对错白名单 / WebQuizSession PageBusy）
   {
    checks += FinalReviewSelfTest.Checks;
    failures += FinalReviewSelfTest.Run(report);
   }

   // 6.5.6) DeepSeek 深度思考 JS / 弹窗按钮按文字自适应（断言在 DeepThinkSelfTest.cs）
   {
    int dtChecks = 0;
    failures += DeepThinkSelfTest.Run(report, out dtChecks);
    checks += dtChecks;
   }

   // 6.5.3) 积压四项：可见提交按钮守卫 / 不支持题型 / 图像识别记录 / 跨域 frame 兜底（断言在 Backlog653SelfTest.cs）
   {
    checks += Backlog653SelfTest.Checks;
    failures += Backlog653SelfTest.Run(report);
   }

   // 6.6.0) 开屏警告四条内容 + 同意勾选 + 按版本首次 + 托盘气泡（断言在 WarningSelfTest.cs）
   {
    int wnChecks = 0;
    failures += WarningSelfTest.Run(report, out wnChecks);
    checks += wnChecks;
   }
   // 6.6.0) 重试超限通知 / 章节测验已完成直接下一节 / 借道次数用尽改点章节测验入口（断言在 FlowFixSelfTest.cs）
   {
    checks += FlowFixSelfTest.Checks;
    failures += FlowFixSelfTest.Run(report);
   }
   // 6.6.0) 网页 AI 上传失败兜底 / 拒绝回答 / 同步合成粘贴（断言在 WebFallbackSelfTest.cs）
   {
    int wfChecks = 0;
    failures += WebFallbackSelfTest.Run(report, out wfChecks);
    checks += wfChecks;
   }

   // 5.6f) 5.6.0：示范拆成 4 个流程角色；CalibrationUse 能用模板在当前画面找回点击点
   {
    checks += 4;
    if (Calibration.Roles.Length != 4 || Calibration.Roles[0] != Calibration.RolePlay || Calibration.Roles[1] != Calibration.RoleDone
        || Calibration.Roles[2] != Calibration.RoleQuiz || Calibration.Roles[3] != Calibration.RoleNext) { report.AppendLine("FAIL calibration roles should be the 4 flow stages: " + string.Join(",", Calibration.Roles)); failures++; }
    Calibration.Clear();
    var ff = new FakeHost(); ff.Connected = true;
    string cup = Path.Combine(dir, "fixtures", "cal-use-template.png");
    using (var shot = ff.Capture(Options.CaptureModes[0])) {
     var region = new Rectangle(536, 326, 208, 64);
     using (var tpl = Coach.Crop(shot, region)) tpl.Save(cup, ImageFormat.Png);
     var cp2 = new CalibrationPoint();
     cp2.Role = Calibration.RoleDone; cp2.X = 640; cp2.Y = 358;
     cp2.AnchorX = region.X; cp2.AnchorY = region.Y; cp2.AnchorW = region.Width; cp2.AnchorH = region.Height;
     cp2.AnchorPath = cup; cp2.CaptureMode = Options.CaptureModes[0]; cp2.InputMode = Options.InputModes[0];
     cp2.ViewportW = shot.Width; cp2.ViewportH = shot.Height; cp2.CreatedAt = "x";
     if (!Calibration.Save(cp2)) { report.AppendLine("FAIL caluse save"); failures++; }
    }
    Point hp; double hs;
    if (!CalibrationUse.Find(ff, Options.CaptureModes[0], Options.InputModes[0], Calibration.RoleDone, out hp, out hs)) { report.AppendLine("FAIL CalibrationUse.Find should find the demo template"); failures++; }
    else if (hp.X != 640 || hp.Y != 358) { report.AppendLine("FAIL CalibrationUse.Find point " + hp); failures++; }
    Point hp2; double hs2;
    if (CalibrationUse.Find(ff, Options.CaptureModes[0], Options.InputModes[1], Calibration.RoleDone, out hp2, out hs2)) { report.AppendLine("FAIL CalibrationUse.Find should reject mismatched context"); failures++; }
    Calibration.Clear();
    using (var scf = new StageChooserForm(ff, Options.CaptureModes[0], Options.InputModes[0])) {
     scf.Show(); Pump();
     checks += 1;
     if (!scf.Visible) { report.AppendLine("FAIL stage chooser not visible"); failures++; }
     failures += GeometryAudit(scf, "stage-chooser", report);
     failures += TextAudit(scf, "stage-chooser", report);
     scf.Hide();
    }
   }

   // 5.6g) 5.7.0：TaskDone 不能用 innerText 兜底（测验页会误报已完成 → 第一步就切下一节）；示范的一步式截图表单
   {
    checks += 3;
    var fh = new FakeHost(); fh.Connected = true;
    string tj = ""; fh.EvalHook = delegate(string js) { tj = js; return "0"; };
    ChaoXingPage.TaskDone(fh);
    if (tj.IndexOf("innerText") >= 0) { report.AppendLine("FAIL TaskDone should not use innerText (false positive on quiz pages)"); failures++; }
    using (var cf = new StageCaptureForm(fh, Options.CaptureModes[0], Options.InputModes[0], Calibration.RolePlay)) {
     cf.Show(); Pump();
     if (cf.ShotForTest() == null) { report.AppendLine("FAIL StageCaptureForm no screenshot"); failures++; }
     failures += GeometryAudit(cf, "stage-capture", report);
     failures += TextAudit(cf, "stage-capture", report);
     cf.SelectForTest(new Rectangle(536, 326, 208, 64));
     cf.SaveForTest();
     var cps = Calibration.Get(Calibration.RolePlay);
     if (cps == null || cps.AnchorW != 208 || cps.AnchorH != 64) { report.AppendLine("FAIL StageCaptureForm save"); failures++; }
    }
    Calibration.Clear();
   }

   // 5.6h) 5.8.0：刷视频点「视频」标签(#dct1)、刷题点「章节测验」标签(#dct2) —— 两种模式点的不是同一个
   {
    checks += 2;
    var ft = new FakeHost(); string tj1 = "";
    ft.EvalHook = delegate(string js) { tj1 = js; return ""; };
    ChaoXingPage.ClickTab(ft, false);
    if (tj1.IndexOf("dct1") < 0 || tj1.IndexOf("dct2") >= 0) { report.AppendLine("FAIL ClickTab(video) should target dct1"); failures++; }
    ChaoXingPage.ClickTab(ft, true);
    if (tj1.IndexOf("dct2") < 0) { report.AppendLine("FAIL ClickTab(quiz) should target dct2"); failures++; }
   }

   // 5.7) 5.36.0 「播放视频（刷课）」：找视频 → 保活 → 任务点已完成 → 进「章节测验」页（过路、不做题）→ 点「下一节」→ 确认 → 下一段视频
   {
    checks += 15;
    var fake = new FakeHost(); fake.Connected = true;
    var page = new FakePage();
    fake.EvalHook = page.Answer;
    var vm = new LongGrassViewModel(); vm.Host = fake;
    vm.SetCapture(Options.CaptureModes[0]); vm.SetInput(Options.InputModes[0]);
    vm.SetStudyMode(LongGrassViewModel.StudyModes[0]);
    bool started = vm.Start();       // 会立刻 Tick 一次
    if (!started) { report.AppendLine("FAIL video flow start: " + vm.StartBlockReason); failures++; }
    if (vm.Video.Phase != VideoPhase.Watching) { report.AppendLine("FAIL video flow should find the video after start: " + vm.Video.Phase); failures++; }
    bool sawScrollTo = false; foreach (var line in vm.Log) if (line.IndexOf("已滚到视频位置") >= 0) sawScrollTo = true;
    if (!sawScrollTo) { report.AppendLine("FAIL 5.11.0 video flow should scroll to the video before watching"); failures++; }
    vm.Tick();   // 暂停 → 保活 play()
    bool sawPlay = false; foreach (var line in vm.Log) if (line.IndexOf("保活") >= 0) sawPlay = true;
    if (!sawPlay) { report.AppendLine("FAIL flow keepalive play not triggered"); failures++; }
    page.Ended = true; page.Time = 600; page.TaskDone = true;
    vm.Tick();   // 任务点已完成 → 进「章节测验」页（下一节入口）
    if (vm.Video.Phase != VideoPhase.EnteringQuizPage) { report.AppendLine("FAIL video flow should enter quiz page after taskdone: " + vm.Video.Phase); failures++; }
    vm.Tick();   // 点「章节测验」标签
    bool sawQuizTab = false; foreach (var line in vm.Log) if (line.IndexOf("点「章节测验」标签") >= 0) sawQuizTab = true;
    if (!sawQuizTab) { report.AppendLine("FAIL video flow should click 章节测验 tab as the doorway to 下一节"); failures++; }
    page.Quiz = true; page.TaskDone = false; page.Ended = false; page.Time = 0;
    vm.Tick();   // 进了测验页 → 去下面找「下一节」（不做题）
    if (vm.Video.Phase != VideoPhase.FindingNextOnQuizPage) { report.AppendLine("FAIL video flow should look for 下一节 on quiz page: " + vm.Video.Phase); failures++; }
    page.Quiz = false; page.NextAvailable = true; page.Video = true;
    vm.Tick();   // 滚到「下一节」→ 点它 → 等新页面
    bool sawNext = false; foreach (var line in vm.Log) if (line.IndexOf("点「下一节」") >= 0) sawNext = true;
    if (!sawNext) { report.AppendLine("FAIL video flow should click 下一节 on quiz page"); failures++; }
    if (vm.Video.Phase != VideoPhase.WaitingNext) { report.AppendLine("FAIL video flow phase after 下一节: " + vm.Video.Phase); failures++; }
    page.NextConfirm = true;
    vm.Tick();   // 屏幕中央又弹一个「下一节」确认框 → 再点它
    bool sawConfirm = false; foreach (var line in vm.Log) if (line.IndexOf("屏幕中央又弹出一个「下一节」") >= 0) sawConfirm = true;
    if (!sawConfirm) { report.AppendLine("FAIL next confirm popup should be clicked"); failures++; }
    page.NextConfirm = false;
    vm.Tick();   // 新页面 → 下一段视频
    if (vm.Video.Phase != VideoPhase.Watching) { report.AppendLine("FAIL video flow should find next video: " + vm.Video.Phase); failures++; }
    bool sawQuizAnswer = false; foreach (var line in vm.Log) if (line.IndexOf("测验整块截图") >= 0 || line.IndexOf("AI 答题结果") >= 0) sawQuizAnswer = true;
    if (sawQuizAnswer) { report.AppendLine("FAIL video-only flow must not do quiz screenshot/AI"); failures++; }
    vm.Stop(""); vm.Dispose();
   }

   // 5.32.0：视频模式：页面停在「章节测验」标签上时，必须先点「视频」标签 —— 不能凭页面里的「任务点已完成」直接跳下一节
   {
    checks += 2;
    var fh = new FakeHost(); fh.Connected = true;
    var pg = new FakePage(); pg.Video = true; pg.TaskDone = true;
    fh.EvalHook = pg.Answer;
    var vm = new LongGrassViewModel(); vm.Host = fh;
    vm.SetCapture(Options.CaptureModes[0]); vm.SetInput(Options.InputModes[0]);
    vm.SetStudyMode(LongGrassViewModel.StudyModes[0]);
    vm.Start();
    if (pg.VideoTabChecks <= 0) { report.AppendLine("FAIL video mode should check/click 视频 tab before TaskDone"); failures++; }
    if (vm.Video.Phase != VideoPhase.EnteringQuizPage) { report.AppendLine("FAIL video mode with TaskDone should go to EnteringQuizPage, got " + vm.Video.Phase); failures++; }
    vm.Stop(""); vm.Dispose();
   }

   // 6.0.0：保活状态机：7 秒没进度才升级，CallPlay 然后 MutedPlay 然后 ClickPlayButton 然后 Alert，Alert 之后锁定
   {
    checks += 7;
    var ka = new KeepAlivePolicy();
    var t0 = new DateTime(2026, 1, 1, 0, 0, 0);
    int st;
    if (ka.Observe(0, false, t0, out st) != KeepAliveStep.None) { report.AppendLine("FAIL keepalive: fresh video should be None"); failures++; }
    if (ka.Observe(0, false, t0.AddSeconds(4), out st) != KeepAliveStep.None) { report.AppendLine("FAIL keepalive: before 7s stall should be None"); failures++; }
    if (ka.Observe(0, false, t0.AddSeconds(8), out st) != KeepAliveStep.CallPlay) { report.AppendLine("FAIL keepalive: after 7s stall should CallPlay, got " + st); failures++; }
    if (ka.Observe(0, false, t0.AddSeconds(16), out st) != KeepAliveStep.MutedPlay) { report.AppendLine("FAIL keepalive: next step should MutedPlay, got " + st); failures++; }
    if (ka.Observe(0, false, t0.AddSeconds(24), out st) != KeepAliveStep.ClickPlayButton) { report.AppendLine("FAIL keepalive: next step should ClickPlayButton, got " + st); failures++; }
    if (ka.Observe(0, false, t0.AddSeconds(32), out st) != KeepAliveStep.Alert) { report.AppendLine("FAIL keepalive: next step should Alert, got " + st); failures++; }
    if (ka.Observe(0, false, t0.AddSeconds(40), out st) != KeepAliveStep.None) { report.AppendLine("FAIL keepalive: after Alert should stay locked"); failures++; }
   }

   // 5.7b) 5.2.0 「做章节测验」模式：不跑视频/保活 → 章节测验 → 截图 AI → 答案 → 答完了 → 下一节 → 再找测验
   {
    checks += 11;
    var fake = new FakeHost(); fake.Connected = true;
    var page = new FakePage(); page.Video = false;
    fake.EvalHook = page.Answer;
    var vm = new LongGrassViewModel(); vm.Host = fake;
    vm.SetCapture(Options.CaptureModes[0]); vm.SetInput(Options.InputModes[0]);
    vm.SetStudyMode(LongGrassViewModel.StudyModes[1]);
    vm.Quiz.AskAi = delegate(Bitmap b) { return "答案：B"; };
    bool started = vm.Start();
    if (!started) { report.AppendLine("FAIL quiz flow start: " + vm.StartBlockReason); failures++; }
    if (vm.Quiz.Phase != QuizPhase.FindingQuiz) { report.AppendLine("FAIL quiz flow should start at FindingQuiz: " + vm.Quiz.Phase); failures++; }
    bool sawQuizClick = false; foreach (var line in vm.Log) if (line.IndexOf("点「章节测验」") >= 0) sawQuizClick = true;
    if (!sawQuizClick) { report.AppendLine("FAIL quiz flow should click 章节测验"); failures++; }
    page.Quiz = true;
    vm.Tick();   // 进入测验页
    vm.Tick();   // 截图 → 启后台线程问 AI
    for (int w = 0; w < 200 && string.IsNullOrEmpty(vm.QuizAnswer); w++) { System.Threading.Thread.Sleep(20); vm.Tick(); }
    if (vm.QuizAnswer != "答案：B") { report.AppendLine("FAIL quiz flow answer missing: " + vm.QuizAnswer); failures++; }
    bool sawKeepAlive = false; foreach (var line in vm.Log) if (line.IndexOf("保活") >= 0) sawKeepAlive = true;
    if (sawKeepAlive) { report.AppendLine("FAIL quiz mode must not run keepalive/video script"); failures++; }
    vm.Quiz.QuizFinished();
    page.Quiz = false; page.NextAvailable = true;
    vm.Tick();
    checks += 1;
    if (page.NextScrollCalls <= 0) { report.AppendLine("FAIL quiz flow should scroll 下一节 into view before clicking"); failures++; }
    bool sawNext = false; foreach (var line in vm.Log) if (line.IndexOf("点「下一节」") >= 0) sawNext = true;
    if (!sawNext) { report.AppendLine("FAIL quiz flow should click 下一节 after quiz"); failures++; }
    if (vm.Quiz.Phase != QuizPhase.ViaVideo) { report.AppendLine("FAIL quiz flow should go via video page after next: " + vm.Quiz.Phase); failures++; }
    vm.Tick();   // 6.1.0：借道视频页，再点一次「下一节」去下一节的章节小测
    bool sawVia = false; foreach (var line in vm.Log) if (line.IndexOf("借道视频页，再点一次「下一节」") >= 0) sawVia = true;
    if (!sawVia) { report.AppendLine("FAIL quiz flow should click 下一节 again on the borrowed video page"); failures++; }
    if (vm.Quiz.Phase != QuizPhase.FindingQuiz) { report.AppendLine("FAIL quiz flow should go back to FindingQuiz after borrowed video page next: " + vm.Quiz.Phase); failures++; }
    checks += 2;
    vm.Stop(""); vm.Dispose();
   }

   // 5.7c) 看不到视频就往下滚；滚到底三次还找不到才停（播放视频模式）
   {
    checks += 2;
    var fake = new FakeHost(); fake.Connected = true;
    var page = new FakePage(); page.Video = false;
    fake.EvalHook = page.Answer;
    var vm = new LongGrassViewModel(); vm.Host = fake;
    vm.SetCapture(Options.CaptureModes[0]); vm.SetInput(Options.InputModes[0]);
    vm.SetStudyMode(LongGrassViewModel.StudyModes[0]);
    vm.Start();
    if (page.Scrolls <= 0) { report.AppendLine("FAIL flow should scroll down to look for the video"); failures++; }
    page.ScrollBottom = true;
    for (int i = 0; i < 6 && vm.Running; i++) vm.Tick();   // 6.2.1：滚到底门槛 3 改 5
    if (vm.Running) { report.AppendLine("FAIL flow should stop after scrolling to the bottom without video"); failures++; }
    vm.Dispose();
   }

   // 5.8) 预检 8 项与「开始」同源：连接正常时应全部通过；断开时应报阻塞
   {
    checks += 5;
    var fake = new FakeHost(); fake.Connected = true; fake.EvalResult = "fake-eval";
    var vm = new LongGrassViewModel(); vm.Host = fake;
    var items = vm.BuildCheckRows();
    if (items.Count != 8) { report.AppendLine("FAIL preflight items != 8: " + items.Count); failures++; }
    if (!new CorePreflight().CanStart(items)) {
     report.AppendLine("FAIL preflight should pass when connected");
     foreach (var it in items) if (it.Level != CheckState.Ok) report.AppendLine("   - " + it.Title + "：" + it.Message);
     failures++;
    }
    int warns = 0;
    foreach (var it in items) if (it.Level == CheckState.Warn) warns++;
    if (warns == 0) { report.AppendLine("FAIL preflight should warn about missing calibration"); failures++; }
    fake.Connected = false;
    var items2 = vm.BuildCheckRows();
    if (new CorePreflight().CanStart(items2)) { report.AppendLine("FAIL preflight should block when disconnected"); failures++; }
    if (!vm.StartBlockReason.Contains("打开课程")) { report.AppendLine("FAIL block reason: " + vm.StartBlockReason); failures++; }
    vm.Dispose();
   }

   // 5.9) 首启引导标记 + 引导窗口能正常渲染
   {
    string gs = Path.Combine(dir, "guide-test-" + Guid.NewGuid().ToString("N") + ".ini");
    checks += 5;
    if (!FirstRun.ShouldShowGuide(gs)) { report.AppendLine("FAIL guide should show initially"); failures++; }
    FirstRun.MarkGuideSeen(gs);
    if (FirstRun.ShouldShowGuide(gs)) { report.AppendLine("FAIL guide should not show after seen"); failures++; }
    if (!FirstRun.GuideSeenAt(gs)) { report.AppendLine("FAIL guide flag not persisted"); failures++; }
    using (var gf = new GuideForm()) {
     gf.Show();
     for (int i = 0; i < 5; i++) Application.DoEvents();
     using (var bmp = new Bitmap(gf.Width, gf.Height)) {
      gf.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
      bmp.Save(Path.Combine(dir, "guide.png"), ImageFormat.Png);
     }
     if (!gf.Visible) { report.AppendLine("FAIL guide not visible"); failures++; }
     if (gf.Controls.Count == 0) { report.AppendLine("FAIL guide has no controls"); failures++; }
     gf.Hide();
    }
   }

   // 5.10) 任务包安全：坏包必须被拒绝，而不是带着半截数据进工坊
   {
    checks += 3;
    string bad = Path.Combine(dir, "bad-task.csp-task");
    using (var fs2 = new FileStream(bad, FileMode.Create)) using (var zip = new System.IO.Compression.ZipArchive(fs2, System.IO.Compression.ZipArchiveMode.Create)) {
     var e = zip.CreateEntry("evil.exe");
     using (var w = new StreamWriter(e.Open())) w.Write("MZ");
    }
    var wmBad = new WorkshopViewModel(); wmBad.Steps.Clear();
    bool rejected = false;
    try { TaskPack.Import(wmBad, bad); } catch (Exception) { rejected = true; }
    if (!rejected) { report.AppendLine("FAIL taskpack should reject non-recipe zip"); failures++; }
    if (wmBad.Steps.Count != 0) { report.AppendLine("FAIL rejected package still added steps"); failures++; }
    string missing = Path.Combine(dir, "no-such.csp-task");
    bool rejected2 = false;
    try { TaskPack.Import(wmBad, missing); } catch (Exception) { rejected2 = true; }
    if (!rejected2) { report.AppendLine("FAIL taskpack should reject missing file"); failures++; }
   }

   // 5.11) 错误码：每个码都有建议，格式可检索
   {
    checks += 4;
    if (Errors.Codes.Count < 7) { report.AppendLine("FAIL error codes < 7"); failures++; }
    string e1 = Errors.Format(Errors.Capture, "截图失败：空图");
    if (e1.IndexOf("[E3]") < 0 || e1.IndexOf("建议：") < 0) { report.AppendLine("FAIL error format: " + e1); failures++; }
    if (Errors.Hint(Errors.Ai).Length < 6) { report.AppendLine("FAIL error hint too short"); failures++; }
    if (Errors.Format("E9", "").IndexOf("未知问题") < 0) { report.AppendLine("FAIL unknown error text"); failures++; }
   }

   // 5.12) 网页文字 / CSS 定位（G6）：把浏览器返回的矩形变成点击点
   {
    checks += 4;
    var fake = new FakeHost(); fake.Connected = true;
    fake.FindResult = new Rectangle(500, 300, 200, 60);
    using (var demo = new DemoForm(fake, Options.CaptureModes[0], Options.InputModes[0])) {
     demo.Show();
     for (int i = 0; i < 4; i++) Application.DoEvents();
     Point got = demo.LocateForTest(1, "下一节");
     if (got.X != 600 || got.Y != 330) { report.AppendLine("FAIL web locate point: " + got); failures++; }
     if (fake.LastFindQuery != "text:下一节") { report.AppendLine("FAIL web locate query: " + fake.LastFindQuery); failures++; }
     fake.FindResult = new Rectangle(10, 20, 30, 10);
     Point got2 = demo.LocateForTest(2, ".next-btn");
     if (got2.X != 25 || got2.Y != 25) { report.AppendLine("FAIL css locate point: " + got2); failures++; }
     if (fake.LastFindQuery != "css:.next-btn") { report.AppendLine("FAIL css locate query"); failures++; }
     demo.Hide();
    }
   }

   // 5.13) 只读巡检（G12）：零点击、出报告
   {
    checks += 4;
    var fake = new FakeHost(); fake.Connected = true;
    fake.EvalResult = "[{\"t\":12.5,\"d\":600,\"p\":false,\"e\":false,\"r\":4}]";
    var vm = new LongGrassViewModel(); vm.Host = fake;
    string inspectPath = vm.RunInspect(1);
    if (!File.Exists(inspectPath)) { report.AppendLine("FAIL inspect report missing: " + inspectPath); failures++; }
    string text = File.Exists(inspectPath) ? File.ReadAllText(inspectPath, Encoding.UTF8) : "";
    if (text.IndexOf("零点击") < 0) { report.AppendLine("FAIL inspect should mention zero clicks"); failures++; }
    if (text.IndexOf("播放中") < 0) { report.AppendLine("FAIL inspect should read video state"); failures++; }
    if (fake.LastClickMode != "") { report.AppendLine("FAIL inspect must not click"); failures++; }
    vm.Dispose();
   }

   // 6) 界面：截图 + 几何/文字审计 + 开始停止按钮状态
   // 5.23.0：真实启动会 Seed 4 个默认标定 → 标定那一行的文案变长。以前自测里是「空标定」状态，测不到真实样子。
   try { DefaultCalibrationData.Seed(); } catch (Exception) { }
   using (var form = new MainForm()) {
    form.Show();
    Pump();
    // 6.5.9 应用图标：窗体显式 Icon、嵌入的 pcs.ico（7 个尺寸）、exe 的 /win32icon 三样都得在
    {
     checks += 4;
     if (form.Icon == null || form.Icon.Width < 16) { report.AppendLine("FAIL app icon: MainForm.Icon missing"); failures++; }
     byte[] icoBytes = null;
     using (var icoStream = typeof(MainForm).Assembly.GetManifestResourceStream(AppIcon.ResourceName)) {
      if (icoStream != null) { using (var ms = new MemoryStream()) { icoStream.CopyTo(ms); icoBytes = ms.ToArray(); } }
     }
     if (icoBytes == null || icoBytes.Length < 22 || icoBytes[0] != 0 || icoBytes[1] != 0 || icoBytes[2] != 1 || icoBytes[3] != 0) {
      report.AppendLine("FAIL app icon: embedded pcs.ico missing or bad header"); failures++;
     } else {
      int icoCount = icoBytes[4] | (icoBytes[5] << 8);
      if (icoCount != 7) { report.AppendLine("FAIL app icon: pcs.ico frame count=" + icoCount + " expected 7"); failures++; }
     }
     try {
      using (var exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath)) {
       if (exeIcon == null || exeIcon.Width < 16) { report.AppendLine("FAIL app icon: exe /win32icon missing"); failures++; }
      }
     } catch (Exception ex) { report.AppendLine("FAIL app icon: exe icon " + ex.Message); failures++; }
    }
    string[] names = new string[] { "longgrass", "workshop", "answer", "settings" };
    for (int page = 0; page < 4; page++) {
     form.SelectPage(page);
     Pump();
     using (var bmp = new Bitmap(form.Width, form.Height)) {
      form.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
      bmp.Save(Path.Combine(dir, names[page] + ".png"), ImageFormat.Png);
     }
     checks += 4;
     if (!form.Visible) { report.AppendLine("FAIL window not visible for " + names[page]); failures++; }
     if (form.ClientSize.Width < AppTheme.Px(900) || form.ClientSize.Height < AppTheme.Px(600)) { report.AppendLine("FAIL client too small for " + names[page] + ": " + form.ClientSize); failures++; }
     if (form.CurrentPage != page) { report.AppendLine("FAIL page switch for " + names[page]); failures++; }
     failures += GeometryAudit(form, names[page], report);
     failures += TextAudit(form, names[page], report);
     failures += OverlapAudit(form, names[page], report);
     failures += TextCutAudit(form, names[page], report);
    }
    // 6.5.6：默认窗口下「运行记录」底必须完整落在 content 可视区（不能被底部状态栏裁掉）
    {
     int logChecks = 0;
     failures += DeepThinkSelfTest.CheckLongGrassLog(form, false, report, out logChecks);
     checks += logChecks;
    }
    // 5.18.0：把窗口拉大（1400×1000）再截一张，看是不是跟着伸缩
    {
     var oldSize = form.ClientSize;
     form.ClientSize = new Size(AppTheme.Px(1400), AppTheme.Px(1000));
     form.SelectPage(0); Pump();
     using (var bmp = new Bitmap(form.Width, form.Height)) {
      form.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
      bmp.Save(Path.Combine(dir, "resized-1400x1000.png"), ImageFormat.Png);
     }
     failures += GeometryAudit(form, "large", report);
     failures += TextAudit(form, "large", report);
     failures += OverlapAudit(form, "large", report);
     failures += TextCutAudit(form, "large", report);
     form.ClientSize = oldSize; Pump();
     // 5.21.0：窗口拉小（1000×700）→ 页面保持设计尺寸、出滚动条（不是裁切）
     form.ClientSize = new Size(AppTheme.Px(1000), AppTheme.Px(700)); form.SelectPage(0); Pump();
     using (var bmp = new Bitmap(form.Width, form.Height)) {
      form.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
      bmp.Save(Path.Combine(dir, "resized-1000x700.png"), ImageFormat.Png);
     }
     form.ClientSize = oldSize; Pump();
    }

    // 5.25.0：窄窗口（880×800）→ 两列变单列（左列在上、右列在下），4 页都要过整套审计 + 截图
    {
     var oldNarrow = form.ClientSize;
     form.ClientSize = new Size(AppTheme.Px(880), AppTheme.Px(800)); Pump();
     for (int page = 0; page < 4; page++) {
      form.SelectPage(page); Pump();
      using (var bmp = new Bitmap(form.Width, form.Height)) {
       form.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
       bmp.Save(Path.Combine(dir, "narrow-" + names[page] + ".png"), ImageFormat.Png);
      }
      failures += GeometryAudit(form, "narrow-" + names[page], report);
      failures += TextAudit(form, "narrow-" + names[page], report);
      failures += OverlapAudit(form, "narrow-" + names[page], report);
      failures += TextCutAudit(form, "narrow-" + names[page], report);
     }
     // 5.25.0：确认真的重排成了单列 —— 长草页「运行参数」应该掉到「开始运行」下面
     form.SelectPage(0); Pump();
     Label p1 = null, p2 = null;
     foreach (Control cc in All(form)) { var lb = cc as Label; if (lb == null || !lb.Visible) continue; if (lb.Text == "运行参数") p1 = lb; if (lb.Text == "开始运行") p2 = lb; }
     checks += 1;
     int py1 = p1 == null ? -1 : p1.PointToScreen(Point.Empty).Y, py2 = p2 == null ? -1 : p2.PointToScreen(Point.Empty).Y;
     if (p1 == null || p2 == null || py1 <= py2) { report.AppendLine("FAIL narrow reflow should stack 运行参数 below 开始运行: p1=" + py1 + " p2=" + py2); failures++; }
     // 6.5.6：窄列时右列「运行记录」固定 260 高 —— 滚到底也必须完整可见
     {
      int logChecks = 0;
      failures += DeepThinkSelfTest.CheckLongGrassLog(form, true, report, out logChecks);
      checks += logChecks;
     }
     // 5.29.0：150% DPI 复测（AppTheme 缩放 1.5 → 窗口 1794×1280）—— 4 页截图 + 整套审计
     {
      AppTheme.SetScaleOverride(1.5f);
      try {
       using (var big = new MainForm()) {
        big.Show(); Pump();
        checks += 1;
        if (big.ClientSize.Width < 1700 || big.ClientSize.Height < 1200) { report.AppendLine("FAIL dpi150 window not scaled: " + big.ClientSize); failures++; }   // 1.5x: 1196*1.5=1794, 853*1.5=1280
        for (int page2 = 0; page2 < 4; page2++) {
         big.SelectPage(page2); Pump();
         using (var bmp2 = new Bitmap(big.Width, big.Height)) {
          big.DrawToBitmap(bmp2, new Rectangle(0, 0, bmp2.Width, bmp2.Height));
          bmp2.Save(Path.Combine(dir, "dpi150-" + names[page2] + ".png"), ImageFormat.Png);
         }
         failures += GeometryAudit(big, "dpi150-" + names[page2], report);
         failures += TextAudit(big, "dpi150-" + names[page2], report);
         failures += OverlapAudit(big, "dpi150-" + names[page2], report);
         failures += TextCutAudit(big, "dpi150-" + names[page2], report);
        }
        // 6.5.6：150% DPI 下运行记录底同样不能伸出 content 视口
        {
         int logChecks = 0;
         failures += DeepThinkSelfTest.CheckLongGrassLog(big, false, report, out logChecks);
         checks += logChecks;
        }
        big.Hide();
       }
      } finally { AppTheme.SetScaleOverride(1f); }
     }
     form.ClientSize = oldNarrow; Pump();
     // 恢复宽窗口后应该回到两列
     form.SelectPage(0); Pump();
     Label q1 = null, q2 = null;
     foreach (Control cc in All(form)) { var lb = cc as Label; if (lb == null || !lb.Visible) continue; if (lb.Text == "运行参数") q1 = lb; if (lb.Text == "开始运行") q2 = lb; }
     checks += 1;
     int qy1 = q1 == null ? -1 : q1.PointToScreen(Point.Empty).Y, qy2 = q2 == null ? -1 : q2.PointToScreen(Point.Empty).Y;
     if (q1 == null || q2 == null || qy1 >= qy2) { report.AppendLine("FAIL reflow should restore two columns after widening: q1=" + qy1 + " q2=" + qy2); failures++; }
    }

    // 开始/停止 初始必须是灰的（未连接课程）
    Button start = FindButton(form, "开始");
    Button stop = FindButton(form, "停止");
    checks += 3;
    if (start == null) { report.AppendLine("FAIL start button not found"); failures++; }
    else if (start.Enabled) { report.AppendLine("FAIL start button should be disabled before opening course"); failures++; }
    if (stop != null && stop.Enabled) { report.AppendLine("FAIL stop button should be disabled when not running"); failures++; }
    if (start != null && !string.IsNullOrEmpty(form.LongGrass.StartBlockReason) && start.Enabled) { report.AppendLine("FAIL start gating mismatch"); failures++; }
    checks += InspectControls(form, report);
    form.Hide();
   }

   // 7) 示范窗口：每一步的按钮都要可用、可见、可点；截图/审计
   using (var fake = new FakeHost()) {
    fake.Connected = true;
    using (var demo = new DemoForm(fake, Options.CaptureModes[0], Options.InputModes[0])) {
     demo.Show();
     Pump();
     checks += 3;
     if (!demo.Visible) { report.AppendLine("FAIL demo not visible"); failures++; }
     if (demo.ShotForTest() == null) { report.AppendLine("FAIL demo did not capture screenshot on load"); failures++; }
     if (demo.Controls.Count == 0) { report.AppendLine("FAIL demo has no controls"); failures++; }
     for (int s = 0; s < 5; s++) {
      demo.ShowStepForTest(s);
      Pump();
      using (var bmp = new Bitmap(demo.Width, demo.Height)) {
       demo.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
       bmp.Save(Path.Combine(dir, "demo-step" + s + ".png"), ImageFormat.Png);
      }
      checks += 4;
      Button up = FindButton(demo, "上一步");
      Button down = FindButton(demo, "下一步");
      Button finish = FindButton(demo, "完成");
      Button capture = FindButton(demo, "重新截图");
      Button recognize = FindButton(demo, "自动识别");
      Button testClick = FindButton(demo, "测试点击");
      if (capture == null || recognize == null || testClick == null || up == null || down == null || finish == null) { report.AppendLine("FAIL demo button missing at step " + s); failures++; continue; }
      if (!capture.Enabled || !recognize.Enabled || !testClick.Enabled) { report.AppendLine("FAIL demo action button disabled at step " + s); failures++; }
      if (finish.Enabled) { report.AppendLine("FAIL demo finish should be disabled before a click point exists (step " + s + ")"); failures++; }
      if (s == 0 && up.Enabled) { report.AppendLine("FAIL demo up should be disabled at step 0"); failures++; }
      if (s == 4 && down.Enabled) { report.AppendLine("FAIL demo down should be disabled at step 4"); failures++; }
      if (!down.Enabled && s < 4) { report.AppendLine("FAIL demo down disabled at step " + s); failures++; }
      failures += GeometryAudit(demo, "demo-step" + s, report);
      failures += TextAudit(demo, "demo-step" + s, report);
     }
     // 圈选 + 识别 + 完成 的闭环（用 FakeHost 的蓝色方块）
     demo.ShowStepForTest(1);
     Rectangle imgRect = demo.ImageRectForTest();
     Rectangle blueInImage = new Rectangle(534, 324, 212, 68);   // 6.0.0：连边框一起圈（纯色块的方差为 0，Vision 会判空）
     if (imgRect.Width > 0) {
      double k = (double)imgRect.Width / 1280.0;
      demo.SelectForTest(new Rectangle(imgRect.X + (int)(blueInImage.X * k), imgRect.Y + (int)(blueInImage.Y * k), Math.Max(8, (int)(blueInImage.Width * k)), Math.Max(8, (int)(blueInImage.Height * k))));
      demo.RecognizeForTest();
      Pump();
      checks += 3;
      if (demo.ClickPoint.X < 0) { report.AppendLine("FAIL demo recognize produced no click point imgRect=" + imgRect + " status=" + demo.StatusForTest()); failures++; }
      if (demo.CurrentStep != 2) { report.AppendLine("FAIL demo should be at step 2 after recognize, got " + demo.CurrentStep); failures++; }
      demo.ShowStepForTest(4);
      Pump();
      using (var bmp = new Bitmap(demo.Width, demo.Height)) {
       demo.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
       bmp.Save(Path.Combine(dir, "demo-recognized.png"), ImageFormat.Png);
      }
      Button fin2 = FindButton(demo, "完成");
      if (fin2 == null || !fin2.Enabled) { report.AppendLine("FAIL demo finish should be enabled after recognize"); failures++; }
      demo.FinishForTest();
      if (string.IsNullOrEmpty(demo.ResultSummary)) { report.AppendLine("FAIL demo finish produced no summary"); failures++; }
      checks += 3;
      if (string.IsNullOrEmpty(demo.SavedRole)) { report.AppendLine("FAIL demo finish should set saved role"); failures++; }
      var savedCal = Calibration.Get(demo.SavedRole);
      if (savedCal == null || !savedCal.HasAnchor || !File.Exists(savedCal.AnchorPath)) { report.AppendLine("FAIL demo finish should persist template calibration"); failures++; }
      if (savedCal != null && savedCal.AnchorW < 4) { report.AppendLine("FAIL demo anchor template too small"); failures++; }
     }
     demo.Hide();
    }
   }

   report.AppendLine("checks=" + checks + " failures=" + failures);
   report.AppendLine(failures == 0 ? "RESULT PASS" : "RESULT FAIL");
   string path = Path.Combine(dir, "selftest-report.txt");
   File.WriteAllText(path, report.ToString(), new UTF8Encoding(false));
   Console.WriteLine("report=" + path);
   Console.WriteLine("checks=" + checks + " failures=" + failures);
   Console.WriteLine(failures == 0 ? "RESULT PASS" : "RESULT FAIL");
   return failures == 0 ? 0 : 1;
  }

 }
}
