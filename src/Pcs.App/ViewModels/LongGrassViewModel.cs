using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Thread = System.Threading.Thread;

namespace Pcs {
 public sealed class LongGrassViewModel : Observable, IDisposable {
  readonly Timer timer = new Timer();
  readonly List<string> log = new List<string>();
  public Action<string> LogAppended;
  public Action<string> Finished;
  public Action StateChanged;

  // 5.24.0：构造注入（不传就新建默认实现，方便旧调用方与自测）；换替身只需 new LongGrassViewModel(host, store, ai, preflight, flow)
  public IHost Host;
  public IStore Store;
  public IAwakeService Awake = new CoreAwakeService();
  public IAnswerEngine Ai;
  public IPreflight PreflightSvc;
  public ITemplateMatcher Matcher;
  public IVideoProbeFactory VideoProbes;
  // 5.36.0：两种模式分别是两个类 —— VideoFlow（刷课）/ QuizFlow（做题），互不引用
  public VideoFlow Video;
  public QuizFlow Quiz;

  // 5.2.0：一次只做一件事，二选一；做完一个再切另一个、从头开始
  public static readonly string[] StudyModes = new string[] { "播放视频", "做章节测验" };
  public string StudyMode = StudyModes[0];
  public bool IsQuizMode { get { return StudyMode == StudyModes[1]; } }

  // 2026-12-20：只支持超星学习通。其它平台的入口与预设已全部移除。
  public static readonly string[] Platforms = new string[] { "超星学习通" };
  public static readonly string[] PlatformUrls = new string[] { "https://mooc1.chaoxing.com/" };

  public string Platform = Platforms[0];
  public string Url = PlatformUrls[0];
  public string KeepAliveMode = "自动阶梯";
  public string CaptureMode = Options.CaptureModes[0];
  public string InputMode = Options.InputModes[0];
  public string OnFinish = Options.FinishActions[0];
  public int IntervalSeconds = 2;
  // 5.20.0：View 不再静态摸 Options
  public string[] KeepAliveModeList { get { return Options.KeepAliveModes; } }
  public string[] InputModeList { get { return Options.InputModes; } }
  public string[] CaptureModeList { get { return Options.CaptureModes; } }
  public string[] FinishActionList { get { return Options.FinishActions; } }
  public bool KeepVisible { get { return Options.ReadBool("keepVisible", true); } set { Options.Write("keepVisible", value ? "true" : "false"); } }

  string stateText = "未连接课程窗口";
  string stepText = "空闲";
  string keepAliveText = "保活：正常";
  bool running;
  bool opening;
  bool preflighting;
  bool inspecting;
  bool keepAwake;
  DateTime startedAt = DateTime.MinValue;

  public LongGrassViewModel(IHost host = null, IStore store = null, IAnswerEngine ai = null, IPreflight preflight = null, VideoFlow video = null, QuizFlow quiz = null, ITemplateMatcher matcher = null, IVideoProbeFactory videoProbes = null) {
   Host = host ?? new BrowserHostAdapter();
   Store = store ?? new CoreStore();
   Ai = ai ?? new CoreAnswerEngine();
   PreflightSvc = preflight ?? new CorePreflight();
   Matcher = matcher ?? new CoreTemplateMatcher();
   VideoProbes = videoProbes ?? new CoreVideoProbeFactory();
   Video = video ?? new VideoFlow();
   Quiz = quiz ?? new QuizFlow();
   Video.Host = Host; Quiz.Host = Host;   // 5.24.0：构造时就把注入的 IHost 接上
   timer.Tick += delegate { Tick(); };

   IntervalSeconds = Options.ReadInt("interval", 2);
   KeepAliveMode = Options.Read("keepalive", Options.KeepAliveModes[0]);
   CaptureMode = Options.Read("capture", Options.CaptureModes[0]);
   InputMode = Options.Read("input", Options.InputModes[0]);
   OnFinish = Options.Read("finish", Options.FinishActions[0]);
   StudyMode = Options.Read("studyMode", StudyModes[0]);
   if (StudyMode != StudyModes[1]) StudyMode = StudyModes[0];
   // 真实探针：通过 CDP 读页面里 video 的状态（旧版这里是 FakeVideoProbe，永远读不到视频、运行什么都不做）
   Video.Log = delegate(string line) { AddLog(line); };
   Quiz.Log = delegate(string line) { AddLog(line); };
   Quiz.AskAi = AskAi;
   Quiz.AskVision = AskVision;   // 6.5.0：视觉复核 / 图像识别填写（带提示词的视觉通道）
   // 旧版本可能存着别的平台（智慧树…）与对应的官网地址：一律归一为学习通，旧的官方地址不再沿用。
   // 学习通 / 学习通别名 / 自定义（学校专用入口）的旧网址保留，只要它是 http(s)。
   string savedPlatform = Options.Read("platform", Platforms[0]);
   string savedUrl = Options.Read("url", "");
   ApplyPlatform(savedPlatform);
   bool keepUrl = savedPlatform == Platforms[0] || savedPlatform == "学习通" || savedPlatform == "自定义";
   if (keepUrl && IsWebUrl(savedUrl)) { Url = savedUrl; Options.Write("url", Url); }
   else if (savedPlatform != Platforms[0]) { Options.Write("platform", Platforms[0]); Options.Write("url", Url); }
  }

  public string StateText { get { return stateText; } }
  public string StepText { get { return stepText; } }
  public string KeepAliveText { get { return keepAliveText; } }
  public bool Running { get { return running; } }
  public bool IsOpening { get { return opening; } }
  public bool IsPreflighting { get { return preflighting; } }
  public bool IsInspecting { get { return inspecting; } }
  public IList<string> Log { get { return log; } }

  // ---------- 开始 / 停止 的前置条件（界面上按钮会跟着变灰并给出原因）----------
  public bool CanStart {
   get {
    if (running || opening) return false;
    if (!Host.IsConnected) return false;
    return true;
   }
  }
  public bool CanStop { get { return running; } }

  public string StartBlockReason {
   get {
    if (running) return "正在运行：先点「停止」才能重新开始。";
    if (opening) return "正在打开浏览器，请稍候。";
    if (!Host.IsConnected) return "还没连接课程窗口：先点「打开课程」，在弹出的浏览器里登录并进入视频页。";
    return "";
   }
  }

  public string LogFilePath = "";

  public void AddLog(string line) {
   string clean = HumanText.Clean(line);   // 6.0.0：日志文案自然化
   string stamped = DateTime.Now.ToString("HH:mm:ss") + " " + clean;
   log.Add(stamped);
   while (log.Count > 300) log.RemoveAt(0);
   WriteLogFile(stamped);
   var h = LogAppended; if (h != null) h(clean);
  }

  // 5.1.0：运行记录落到磁盘（运行记录\run-时间.log），用户随时能打开排查
  void WriteLogFile(string line) {
   try {
    if (string.IsNullOrEmpty(LogFilePath)) {
     string dir = Path.Combine(Store.Root, "运行记录"); Directory.CreateDirectory(dir);
     LogFilePath = Path.Combine(dir, "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
    }
    File.AppendAllText(LogFilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + line + Environment.NewLine, new UTF8Encoding(false));
   } catch (Exception) { }
  }
  void Notify() { var h = StateChanged; if (h != null) h(); }

  public static bool IsWebUrl(string u) {
   return !string.IsNullOrEmpty(u) && (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
  }

  // 固定为超星学习通（旧的平台名一律归一）
  public void ApplyPlatform(string platform) {
   Platform = Platforms[0];
   Url = PlatformUrls[0];
   AddLog("平台：" + Platform + "，网址：" + Url);
   Options.Write("platform", Platform);
   Options.Write("url", Url);
   Notify();
  }

  // 5.2.0：播放视频 / 做章节测验 二选一
  public void SetStudyMode(string mode) {
   StudyMode = mode == StudyModes[1] ? StudyModes[1] : StudyModes[0];
   Options.Write("studyMode", StudyMode);
   AddLog(IsQuizMode
    ? "切到「做章节测验」：先做网页 AI 自检，再找章节测验，截图给 AI 答题并自动提交，点两个下一节，借道视频页再点下一节，回下一节章节小测。"
    : "切到「播放视频」：滚到视频，保活播放，任务点完成后进章节测验页借道，点两个下一节，到下一段视频。");
   Notify();
  }

  // ---------- 参数（下拉框）----------
  public void SetKeepAlive(string mode) { KeepAliveMode = mode; Options.Write("keepalive", mode); Notify(); }
  public void SetCapture(string mode) { CaptureMode = mode; Options.Write("capture", mode); Notify(); }
  public void SetInput(string mode) { InputMode = mode; Options.Write("input", mode); Notify(); }
  public void SetFinish(string mode) { OnFinish = mode; Options.Write("finish", mode); Notify(); }
  public void SetInterval(int seconds) { IntervalSeconds = Math.Max(1, seconds); Options.Write("interval", IntervalSeconds.ToString()); if (running) timer.Interval = IntervalSeconds * 1000; Notify(); }
  public void SetUrl(string url) { Url = url; Options.Write("url", url); }

  public Bitmap CaptureScreen() { return Host.Capture(CaptureMode); }
  public void ClickAt(int x, int y) { Host.Click(x, y, InputMode); }
  public void ActivateWindow() { Host.Activate(); }

  public string OpenCourse() {
   if (opening) return stateText;
   opening = true; stateText = "正在打开浏览器…"; stepText = "打开中（10–40 秒）"; Notify();
   try {
    string[] modes = new string[] { "0", "1", "2" };
    string[] labels = new string[] { "普通窗口", "旧版app+放行", "旧版app精确" };
    for (int i = 0; i < modes.Length; i++) {
     try {
      Environment.SetEnvironmentVariable("CSP_LEGACY_LAUNCH", modes[i]);
      Host.Open(Url);
      Size vp = Host.Viewport;
      stateText = "已连接" + (vp.Width > 0 ? "（" + vp.Width + "×" + vp.Height + "）" : "");
      stepText = "已打开课程（" + labels[i] + "），请登录";
      AddLog("已打开：" + Url + "（" + labels[i] + "）");
      Environment.SetEnvironmentVariable("CSP_LEGACY_LAUNCH", null);
      Notify();
      return stateText;
     } catch (Exception ex) {
      AddLog("打开失败（" + labels[i] + "）：" + Errors.Format(Errors.Connect, ex));
      try { Host.Close(); } catch (Exception) { }
     }
    }
    stateText = "未连接课程窗口"; stepText = "打开课程失败"; AddLog("三种启动方式都失败，请点「打不开网页时点我.cmd」看诊断日志");
    return stateText;
   } finally {
    Environment.SetEnvironmentVariable("CSP_LEGACY_LAUNCH", null);
    opening = false; Notify();
   }
  }

  public string RunPreflight() {
   if (preflighting) return "预检进行中";
   preflighting = true; Notify();
   try {
    var items = BuildCheckRows();
    string summary = PreflightSvc.Summary(items) + (PreflightSvc.CanStart(items) ? "，可以开始" : "，暂不能开始");
    AddLog("预检：" + summary);
    foreach (var it in items) {
     if (it.Level == CheckState.Ok) continue;
     AddLog("  · " + it.Title + "：" + it.Message + (string.IsNullOrEmpty(it.Fix) ? "" : "（" + it.Fix + "）"));
    }
    return summary;
   } catch (Exception ex) { AddLog("预检失败：" + ex.Message); return "预检失败"; }
   finally { preflighting = false; Notify(); }
  }

  // 预检项与「开始」共用同一套判据：每一条都是 CanStart / Start() 真实会卡的关卡
  public List<CheckRow> BuildCheckRows() {
   var items = new List<CheckRow>();
   bool bound = Host.IsConnected;
   items.Add(Item("bound", "课程页绑定", bound,
    "已绑定课程页", "还没有打开并绑定课程页面", "点「打开课程」，登录后进入视频页"));

   Size vp = bound ? Host.SizeOf(CaptureMode) : Size.Empty;
   bool viewportOk = bound && vp.Width == 1280 && vp.Height == 800;
   var viewportItem = Item("viewport", "课程视口", viewportOk,
    "视口 1280×800 正常", bound ? ("视口为 " + vp.Width + "×" + vp.Height + "（不影响新的页面流程，只影响坐标示范）") : "尚未连接，读不到视口",
    "只影响坐标示范；新版用页面文字/元素找按钮，不需要 1280×800");
   if (!viewportOk) viewportItem.Level = CheckState.Warn;   // 5.1.0：不再因为视口大小卡开始
   items.Add(viewportItem);

   bool shotOk = false;
   string shotMsg = "尚未连接，无法截图";
   if (bound) {
    Bitmap shot = null;
    try { shot = Host.Capture(CaptureMode); shotOk = shot != null && shot.Width > 0; shotMsg = shotOk ? ("截图正常（" + shot.Width + "×" + shot.Height + "）") : "截图返回空图"; }
    catch (Exception ex) { shotOk = false; shotMsg = "截图失败：" + ex.Message; }
    finally { if (shot != null) { try { shot.Dispose(); } catch (Exception) { } } }
   }
   var captureItem = Item("capture", "页面截图", shotOk, shotMsg, shotMsg, "确认课程窗口可见、未被遮挡；或换个截图方式（只影响章节测验截图）");
   if (!shotOk) captureItem.Level = CheckState.Warn;   // 截图只用于章节测验，不挡视频
   items.Add(captureItem);

   bool pairOk = Options.PairingOk(CaptureMode, InputMode)
    && (Options.IsBrowserCapture(CaptureMode) == Options.IsBrowserInput(InputMode));   // 5.26.0：不再引用 Core 的 CaptureMethod/InputMethod 枚举
   var pairItem = Item("pair", "截图与输入配对", pairOk,
    "配对正确（" + CaptureMode + " / " + InputMode + "）",
    "截图与输入不是同一体系：" + CaptureMode + " / " + InputMode + "（新流程走页面 DOM，不受影响；只影响坐标示范）",
    "到「设置」把两者改成同一体系（只影响坐标示范，不挡开始）");
   if (!pairOk) pairItem.Level = CheckState.Warn;   // 5.1.0：新流程用 DOM 点击，不再卡配对
   items.Add(pairItem);

   items.Add(Item("actions", "要做的事", true, StudyMode + "（一次只做这一件）", "", ""));

   // 只有「做章节测验」才需要 AI；没配只是提醒
   bool quizOn = IsQuizMode;
   bool aiOk = true;
   string aiMsg = "现在是「播放视频」模式：不用 AI";
   if (quizOn) {
    string ch = Options.Read("ai.channel", Options.AnswerChannels[0]);
    if (ch == Options.AnswerChannels[1]) { aiOk = true; aiMsg = "网页通道：用网页版 AI 回答题目截图"; }
    else {
     string ep = Options.Read("ai.endpoint", ""); string key = Options.Read("ai.key", "");
     aiOk = !string.IsNullOrEmpty(ep) && !string.IsNullOrEmpty(key);
     aiMsg = aiOk ? "API 答题已配置" : "启用了章节测验，但还没填 API 地址 / 密钥（去「答题设置」填好并点「保存配置」）";
    }
   }
   var aiItem = Item("ai", "AI 答题配置", aiOk, aiMsg, aiMsg, "去「答题设置」填好并保存；或者把「要做的事」切到「播放视频」");
   if (!aiOk) aiItem.Level = CheckState.Warn;   // 提醒，但不挡开始
   items.Add(aiItem);

   int calibrated = Calibration.UsableCount();
   int legacyCount = 0; foreach (var c in Calibration.All()) if (c.Legacy) legacyCount++;
   string calBad = legacyCount > 0
    ? "有 " + legacyCount + " 条旧版标定（没有模板/上下文），需要重新示范"
    : "还没示范过流程节点（播放按钮 / 任务点已完成 / 章节测验入口 / 下一节）—— 自动识别认不出来时才会用到";
   items.Add(Item("calibration", "流程示范", calibrated > 0,
    "已示范 " + calibrated + "/4 个流程节点（播放按钮 / 任务点已完成 / 章节测验入口 / 下一节）", calBad,
    "点「示范一次」，按流程选一步示范（可选；自动识别认不出来时才用得上）"));

   items.Add(Item("stop", "前序停止条件", true, "没有前置停止条件", "", ""));
   return items;
  }

  static CheckRow Item(string id, string title, bool ok, string okMessage, string badMessage, string fix) {
   var it = new CheckRow();
   it.Id = id; it.Title = title;
   if (ok) { it.Level = CheckState.Ok; it.Message = okMessage; }
   else { it.Level = CheckState.Error; it.Message = badMessage; it.Fix = fix; }
   // 标定不是硬性阻塞：缺失只算提醒
   if (!ok && id == "calibration") { it.Level = CheckState.Warn; it.Message = badMessage; }
   return it;
  }

  // ---------- 只读巡检（零点击）：只观察 + 记录，验证「连接/识别」这条链是否通 ----------
  public string RunInspect(int seconds) {
   if (inspecting) return "巡检进行中";
   if (!Host.IsConnected) { AddLog("[E1] 只读巡检需要先打开课程并登录"); return "未连接课程窗口"; }
   inspecting = true; Notify();
   var sb = new StringBuilder();
   string lastState = "";
   int steps = Math.Max(1, Math.Min(60, seconds));
   var probe = VideoProbes.Create(delegate(string js) { return Host.Eval(js); });
   try {
    sb.AppendLine("PCS 只读巡检 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
    sb.AppendLine("平台：" + Platform + "　网址：" + Url);
    sb.AppendLine("截图方式：" + CaptureMode + "　只观察，不点击任何东西。");
    sb.AppendLine();
    for (int i = 0; i < steps; i++) {
     var sample = probe.Read();
     string state = sample.HasVideo ? (sample.Ended ? "本课结束" : (sample.Paused ? "已暂停" : "播放中")) : ("未识别到视频" + (string.IsNullOrEmpty(sample.Error) ? "" : "（" + sample.Error + "）"));
     string title = "";
     try { title = Host.Eval("document.title"); } catch (Exception) { }
     string line = DateTime.Now.ToString("HH:mm:ss") + "　第 " + (i + 1) + "/" + steps + " 次：" + state
      + (sample.HasVideo ? "　" + sample.Time.ToString("0.0") + " / " + sample.Duration.ToString("0.0") + " 秒" : "")
      + (string.IsNullOrEmpty(title) ? "" : "　| " + title);
     sb.AppendLine(line);
     AddLog("巡检：" + line);
     if (state != lastState) lastState = state;
     if (i < steps - 1) Thread.Sleep(1000);
    }
    sb.AppendLine();
    sb.AppendLine("本次巡检零点击：没有发送任何鼠标或键盘事件，可安全用于「先看看页面是什么」或改版后体检。");
    string dir = Path.Combine(Store.Data, "巡检");
    Directory.CreateDirectory(dir);
    string path = Path.Combine(dir, "inspect-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
    File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    AddLog("巡检完成（零点击），报告已保存：" + path);
    return path;
   } catch (Exception ex) {
    AddLog("[E4] 巡检失败：" + ex.Message);
    return "巡检失败：" + ex.Message;
   } finally {
    inspecting = false; Notify();
   }
  }

  // ---------- 运行 ----------
  public bool Start() {
   string why = StartBlockReason;
   if (!string.IsNullOrEmpty(why)) { AddLog("不能开始：" + why); Notify(); return false; }
   try {
    var items = BuildCheckRows();
    if (!PreflightSvc.CanStart(items)) {
     AddLog("不能开始：预检未通过");
     foreach (var it in items) if (it.Level == CheckState.Error) AddLog("  · " + it.Title + "：" + it.Message);
     Notify();
     return false;
    }
   } catch (Exception ex) { AddLog("开始前预检出错（继续尝试）：" + ex.Message); }
   selfCheckState = 0; selfCheckPassed = false; selfCheckWhy = "";
   // 6.6.0-r：上一轮自检线程（Stop 已作废）可能还在收尾 —— 等它退出后再开新一轮，绝不并发共用同一个 WebQuizSession。
   Thread oldCheck = selfCheckThread;
   if (oldCheck != null && oldCheck.IsAlive) {
    AddLog("上一轮网页 AI 自检还在收尾（已取消），等它退出后再开始…");
    try { oldCheck.Join(8000); } catch (Exception) { }
    if (oldCheck.IsAlive) {
     AddLog("上一轮网页 AI 自检还没退出，先不开始（避免两个线程同时用网页 AI）。请稍等再点「开始」");
     Notify();
     return false;
    }
   }
   if (IsQuizMode) {
    string ch0 = Options.Read("ai.channel", Options.AnswerChannels[0]);
    if (ch0 == Options.AnswerChannels[1]) {
     // 6.1.2：自检放到后台线程，不在 UI 线程 Thread.Sleep，否则开网页 DS 窗口时界面会卡死
     selfCheckGen++;
     int myGen = selfCheckGen; selfCheckStartedAt = DateTime.Now;
     selfCheckState = 1;
     AddLog("网页 AI 前置自检：开窗口，等输入框，发一句试回复…（后台进行，界面不卡）");
     if (webQuiz == null) webQuiz = new WebQuizSession(Host, delegate(string line) { AddLog(line); });   // 6.1.8：自检和正式答题共用一个通道实例，不重复开 DeepSeek 窗口
     var wq = webQuiz;
     var th = new Thread(delegate() {
      string scWhy = ""; bool fatal = false;
      for (int attempt = 1; attempt <= 3; attempt++) {
       if (myGen != selfCheckGen) return;   // 6.6.0-r：已 Stop / 新一轮 → 不再重试，也不再碰共享会话
       try { scWhy = wq.SelfCheck(delegate { return myGen != selfCheckGen; }); }
       catch (WebQuizStoppedException ex) { scWhy = ex.Message; fatal = true; }   // 到上限：不再当普通失败重试
       catch (Exception ex) { scWhy = ex.Message; }
       if (myGen != selfCheckGen) return;   // 6.2.0：这轮已经被 Stop 或新一轮作废了
       if (string.IsNullOrEmpty(scWhy) || fatal) break;
       AddLog("网页 AI 自检第 " + attempt + " 次没过：" + scWhy);
      }
      if (myGen != selfCheckGen) return;
      if (fatal) AddLog("网页 AI 自检到达上限，直接停下等用户：" + scWhy);
      selfCheckWhy = scWhy ?? "";
      selfCheckPassed = string.IsNullOrEmpty(scWhy);
      selfCheckState = 2;
     });
     th.IsBackground = true;
     selfCheckThread = th;
     th.Start();
    }
   }
   if (IsQuizMode) Quiz.Reset(); else Video.Reset();   // 5.36.0：只 reset 当前模式的流程
   LogFilePath = "";        // 每次开始新起一份运行日志
   AddLog("===== 开始运行（6.6.2）=====");
   AddLog("要做的事：" + StudyMode + "（一次只做这一件；做完可切另一个从头开始）");
   AddLog("网址：" + Url + "　截图：" + CaptureMode + "　输入：" + InputMode + "　间隔：" + IntervalSeconds + " 秒");
   running = true; startedAt = DateTime.Now; stepText = "运行中";
   keepAwake = Options.ReadBool("preventSleep", true);
   if (keepAwake) { try { Awake.Set(true); } catch (Exception ex) { AddLog("防休眠设置失败：" + ex.Message); keepAwake = false; } }
   AddLog("完成后：" + OnFinish);
   timer.Interval = Math.Max(1, IntervalSeconds) * 1000;
   timer.Start();
   Tick();
   Notify();
   return true;
  }

  public void ToggleRun() { if (running) Stop(""); else Start(); }

  // 章节测验的 AI 答案（界面/日志里显示）
  public string QuizAnswer { get { return Quiz.AnswerText; } }
  // 5.36.0：界面用「现在是不是在测验页」这个布尔，不再直接摸 Flow.Phase
  public bool IsQuizPage { get { return IsQuizMode && Quiz.Phase == QuizPhase.QuizPage; } }
  // 6.1.2：网页 AI 自检放后台线程跑，界面不卡
  volatile int selfCheckState;   // 0 不用自检，1 自检中，2 出结果了
  volatile int selfCheckGen;   // 6.2.0：自检代际。Stop 后旧自检线程回来不许再写结果
   Thread selfCheckThread;   // 6.6.0-r：本轮自检线程（重启前等它退出，防并发共用同一 WebQuizSession）
   DateTime selfCheckStartedAt = DateTime.MinValue;   // 6.6.0-r：watchdog 用真实流逝时间算（不再按 tick 数算）
   // 6.6.0-r：自检 watchdog。单次 SelfCheck 最坏 ≈ 等输入框 30s + 3 轮 × 3 次 × 120s 回复超时（=18min）≈ 19min；
   //          外层最多尝试 3 次 → 约 1 小时；另留 5 分钟余量。旧值 520s（260 tick×2s）远小于单次最坏，会误杀正常自检。
   internal static readonly int SelfCheckWorstSecondsPerAttempt = 30 + WebQuizSession.MaxUploadRounds * WebQuizSession.FailuresPerRound * WebQuizSession.ReplyTimeoutSeconds + 120;
   internal static readonly int SelfCheckWatchdogSeconds = 3 * SelfCheckWorstSecondsPerAttempt + 300;
   internal static bool SelfCheckTimedOut(double elapsedSeconds) { return elapsedSeconds > SelfCheckWatchdogSeconds; }
  volatile string selfCheckWhy = "";
  volatile bool selfCheckPassed;
  public void NotifyQuizDone() {
   if (!running) { AddLog("当前已停止，点「答完了」不会继续；请先点「开始」重新运行"); Notify(); return; }   // 6.5.2：停表后按钮不可见/不假装已继续
   Quiz.QuizFinished(); AddLog("用户点了「答完了」→ 找下一节");
  }

  public void Stop(string reason) {
   selfCheckGen++;   // 6.2.0：作废正在跑的自检线程结果
   if (!running) { AddLog("当前没有在运行，无需停止"); Notify(); return; }
   running = false;
   timer.Stop();
   if (keepAwake) { try { Awake.Set(false); } catch (Exception) { } keepAwake = false; }
   stepText = string.IsNullOrEmpty(reason) ? "已停止" : reason;
   AddLog(string.IsNullOrEmpty(reason) ? "已停止" : "已停止：" + reason);
   if (!string.IsNullOrEmpty(LogFilePath)) AddLog("运行记录文件：" + LogFilePath);
   Notify();
   if (reason == "本课已完成" && OnFinish == "停止并通知") { var hf = Finished; if (hf != null) hf("本课已完成"); }
  }

  public void Tick() {
   if (!running) return;
   if (selfCheckState == 1) {
    double checkElapsed = selfCheckStartedAt == DateTime.MinValue ? 0 : (DateTime.Now - selfCheckStartedAt).TotalSeconds;
    if (SelfCheckTimedOut(checkElapsed)) { AddLog("网页 AI 自检总超时（" + SelfCheckWatchdogSeconds + " 秒），已停下"); Stop("网页 AI 自检总超时"); return; }
    stateText = "网页 AI 自检中"; stepText = "等网页 AI 窗口和回复，后台进行，界面不卡"; Notify(); return;
   }
   if (selfCheckState == 2) {
    selfCheckState = 3;
    if (selfCheckPassed) AddLog("网页 AI 自检通过");
    else { AddLog("网页 AI 自检没过，不能开始：" + selfCheckWhy); Stop("网页 AI 自检没过：" + selfCheckWhy); return; }
   }
   try {
    if (!Host.IsConnected) { Stop("课程窗口已断开，请重新打开课程"); return; }
    Video.Host = Host; Quiz.Host = Host;
    Video.CaptureMode = CaptureMode; Quiz.CaptureMode = CaptureMode;
    Video.InputMode = InputMode; Quiz.InputMode = InputMode;
    Video.KeepAliveMode = KeepAliveMode;
    var r = IsQuizMode ? Quiz.Tick(DateTime.Now) : Video.Tick(DateTime.Now);   // 5.36.0：两个流程，没有模式分支共用
    stateText = r.State;
    if (!string.IsNullOrEmpty(r.Step)) stepText = r.Step;
    keepAliveText = "流程：" + (IsQuizMode ? Quiz.PhaseLabel : Video.PhaseLabel);
    if (r.Stop) { Stop(r.StopReason); return; }
    Notify();
   } catch (Exception ex) {
    stepText = "读取失败"; AddLog("读取课程状态失败：" + ex.Message); Notify();
   }
  }


  // 章节测验的 AI 答题：读「答题设置」保存过的 AI 配置
  string AskAi(Bitmap shot) {
   string channel = Options.Read("ai.channel", Options.AnswerChannels[0]);
   if (channel == Options.AnswerChannels[1]) return AskAiWeb(shot);
   var st = new AiRequest();
   st.Endpoint = Options.Read("ai.endpoint", Options.ProviderEndpoint(Options.Read("ai.provider", "DeepSeek")));
   st.Model = Options.Read("ai.model", "");
   st.ApiKey = Options.Unprotect(Options.Read("ai.key", ""));
   st.TimeoutSeconds = 60;
   if (string.IsNullOrEmpty(st.Endpoint) || string.IsNullOrEmpty(st.ApiKey))
    throw new InvalidOperationException("还没填 AI 接口地址 / 密钥（去「答题设置」填好并点「保存配置」）");
   AddLog("把测验截图发给 AI（" + st.Endpoint + "）…");
   var ans = Ai.Ask(shot, st, System.Threading.CancellationToken.None);
   string text = ans.Answer ?? "";
   if (!string.IsNullOrEmpty(ans.Explanation)) text += "\r\n解释：" + ans.Explanation;
   if (ans.Confidence > 0) text += "\r\n置信度：" + ans.Confidence.ToString("0.00");
   return text;
  }

  WebQuizSession webQuiz;
  string AskAiWeb(Bitmap shot) { return AskAiWeb(shot, WebQuizSession.BuildQuizPrompt()); }
  string AskAiWeb(Bitmap shot, string prompt) {
   if (webQuiz == null) webQuiz = new WebQuizSession(Host, delegate(string line) { AddLog(line); });
   return webQuiz.Ask(shot, prompt);
  }

  // 6.5.0：视觉复核 / 图像识别填写用：同一条答题 AI 通道，但带自定义提示词。
  // API 通道走 AiService.AskText（不按答题 JSON 解析，直接返回模型文本）；
  // 网页通道走 WebQuizSession.AskDirect：不往 prompt 末尾硬加「编号 Nxxx」行（会破坏「只输出这些行」），由提示词自己的结束标记判断完成。
  string AskVision(Bitmap shot, string prompt) {
   string channel = Options.Read("ai.channel", Options.AnswerChannels[0]);
   if (channel == Options.AnswerChannels[1]) {
    if (webQuiz == null) webQuiz = new WebQuizSession(Host, delegate(string line) { AddLog(line); });
    return webQuiz.AskDirect(shot, prompt);
   }
   var st = new AiRequest();
   st.Endpoint = Options.Read("ai.endpoint", Options.ProviderEndpoint(Options.Read("ai.provider", "DeepSeek")));
   st.Model = Options.Read("ai.model", "");
   st.ApiKey = Options.Unprotect(Options.Read("ai.key", ""));
   st.TimeoutSeconds = 60;
   if (string.IsNullOrEmpty(st.Endpoint) || string.IsNullOrEmpty(st.ApiKey))
    throw new InvalidOperationException("还没填 AI 接口地址 / 密钥（去「答题设置」填好并点「保存配置」）");
   AddLog("把测验截图发给 AI 做视觉识别 / 复核（" + st.Endpoint + "）…");
   var settings = new CoursePilot.AiSettings();
   settings.Mode = "API"; settings.Endpoint = st.Endpoint; settings.ApiKey = st.ApiKey; settings.Model = st.Model; settings.TimeoutSeconds = st.TimeoutSeconds;
   return CoursePilot.AiService.AskText(shot, settings, System.Threading.CancellationToken.None, prompt);
  }


  // ---------- 真实网页动作（不再只写日志）----------
  public string Eval(string js) { return Host.Eval(js); }

  // 用示范标定的点兜底：先核上下文 → 再用锚点模板在当前画面里找 → 找不到就不点、标失效。
  public bool ClickCalibrated(string role, string label) {
   var p = Calibration.Get(role);
   if (p == null || !p.HasPoint) { AddLog(label + "：没有可用的示范标定（去「示范一次」标一下）"); return false; }
   if (p.Legacy) { AddLog(label + "：找到一条旧版标定（没有模板和上下文），请重新示范一次"); return false; }
   if (p.Stale) { AddLog(label + "：标定「" + role + "」已标记失效（点击后页面没变化），请重新示范"); return false; }
   Size vp = Host.Viewport;
   if (!p.ContextMatches(vp.Width, vp.Height, CaptureMode, InputMode)) {
    AddLog(label + "：标定时的环境与现在不同（标定 " + p.ViewportW + "×" + p.ViewportH + " " + p.CaptureMode + "/" + p.InputMode
     + "，现在 " + vp.Width + "×" + vp.Height + " " + CaptureMode + "/" + InputMode + "）→ 不点旧坐标，请重新示范");
    return false;
   }
   try {
    if (p.HasAnchor) {
     if (!File.Exists(p.AnchorPath)) { MarkCalibrationStale(p, label + "：锚点模板文件不见了"); return false; }
     using (var now = Host.Capture(CaptureMode))
     using (var tpl = new Bitmap(p.AnchorPath)) {
      var m = Matcher.Match(now, tpl, 0.80);
      if (!m.Found) {
       MarkCalibrationStale(p, label + "：当前画面里找不到示范的锚点（页面改了或换了课）");
       return false;
      }
      int atX = m.Bounds.X + (p.X - p.AnchorX), atY = m.Bounds.Y + (p.Y - p.AnchorY);
      atX = Math.Max(0, Math.Min(now.Width - 1, atX));
      atY = Math.Max(0, Math.Min(now.Height - 1, atY));
      Host.Click(atX, atY, InputMode);
      AddLog(label + "：用示范模板找回目标（" + m.Score.ToString("0.00") + "）→ 点击 (" + atX + ", " + atY + ")");
      return true;
     }
    }
    Host.Click(p.X, p.Y, InputMode);
    AddLog(label + "：页面没找到按钮，改用示范点 (" + p.X + ", " + p.Y + ")（这条标定没有模板，无法复核）");
    return true;
   } catch (Exception ex) {
    AddLog(label + "：" + Errors.Format(Errors.Input, "用标定点点击失败：" + ex.Message));
    return false;
   }
  }

  void MarkCalibrationStale(CalibrationPoint p, string why) {
   p.Stale = true; p.FailCount = Math.Max(1, p.FailCount + 1);
   Calibration.Save(p);
   AddLog(why + " → 这条标定已标记失效，请重新示范");
  }

  static string Join(List<string> items) {
   var sb = new StringBuilder();
   for (int i = 0; i < items.Count; i++) { if (i > 0) sb.Append("、"); sb.Append(items[i]); }
   return sb.ToString();
  }

  public void Dispose() {
   timer.Stop(); timer.Dispose();

   if (keepAwake) { try { Awake.Set(false); } catch (Exception) { } keepAwake = false; }
  }
 }
}
