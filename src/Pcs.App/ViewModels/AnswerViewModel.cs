using System;
using System.Drawing;
using System.Threading;

namespace Pcs {
 public sealed class AnswerViewModel : Observable, IDisposable {
  public Action<string> LogAppended;
  // 5.24.0：构造注入
  public IHost Host;
  public IAnswerEngine Ai;

  public string Channel = Options.AnswerChannels[0];
  public string Provider = "DeepSeek";
  public string Endpoint = Options.ProviderEndpoint("DeepSeek");
  public string Model = "";
  public string ApiKey = "";
  public int ConfidencePercent = 75;
  public string ResultText = "";
  public string QuestionText = "";
  public bool Busy { get { return busy; } }
  // 5.20.0：View 不再静态摸 Options
  public string[] ChannelList { get { return Options.AnswerChannels; } }
  public string[] ProviderList { get { return Options.Providers; } }
  public string ProviderModelFor(string provider) { return Options.ProviderModel(provider); }
  public string WebUrl { get { return Options.Read("ai.webUrl", "https://chat.deepseek.com/"); } set { Options.Write("ai.webUrl", value ?? ""); } }

  Bitmap shot;
  bool busy;
  CancellationTokenSource cts;

  public AnswerViewModel(IHost host = null, IAnswerEngine ai = null) {
   Host = host ?? new BrowserHostAdapter();
   Ai = ai ?? new CoreAnswerEngine();
   Channel = Options.Read("ai.channel", Options.AnswerChannels[0]);
   Provider = Options.Read("ai.provider", "DeepSeek");
   Endpoint = Options.Read("ai.endpoint", Options.ProviderEndpoint(Provider));
   Model = Options.Read("ai.model", "");
   ApiKey = Options.Unprotect(Options.Read("ai.key", ""));
   ConfidencePercent = Math.Max(0, Math.Min(100, Options.ReadInt("ai.confidence", 75)));
  }

  public void SetChannel(string channel) { Channel = channel; Options.Write("ai.channel", channel); AddLog("调用方式：" + channel); }
  public void SetProvider(string provider) {
   Provider = provider;
   Endpoint = Options.ProviderEndpoint(provider);
   Options.Write("ai.provider", provider);
   Options.Write("ai.endpoint", Endpoint);
  }
  public void SaveSettings() {
   Options.Write("ai.channel", Channel);
   Options.Write("ai.provider", Provider);
   Options.Write("ai.endpoint", Endpoint);
   Options.Write("ai.model", Model);
   Options.Write("ai.key", Options.Protect(ApiKey));
   Options.Write("ai.confidence", ConfidencePercent.ToString());
   AddLog("接口配置已保存（密钥用 DPAPI 加密，只存本机）");
  }

  public void AddLog(string line) { var h = LogAppended; if (h != null) h(line); }

  public bool Capture() {
   if (busy) { AddLog("正在处理，请稍候"); return false; }
   if (!Host.IsConnected) { AddLog("还没有课程窗口：先去「一键长草」点「打开课程」并登录"); return false; }
   busy = true;
   try {
    if (shot != null) { shot.Dispose(); shot = null; }
    string mode = Options.Read("capture", Options.CaptureModes[0]);
    shot = Host.Capture(mode);
    AddLog("已截取题目画面 " + shot.Width + "×" + shot.Height + "（" + mode + "）");
    return true;
   } catch (Exception ex) {
    AddLog("截取失败：" + ex.Message);
    return false;
   } finally { busy = false; }
  }

  // API 直传：同步执行，调用方要放在后台线程（避免界面卡死）
  public bool Send() {
   if (busy) { AddLog("正在处理，请稍候"); return false; }
   if (shot == null) { AddLog("请先点「截取题目」"); return false; }
   if (Channel == Options.AnswerChannels[1]) return SendWeb();
   if (string.IsNullOrEmpty(ApiKey)) { AddLog("请先填写密钥（不会写入日志）"); return false; }
   var settings = new AiRequest();
   settings.Endpoint = Endpoint;
   settings.Model = Model;
   settings.ApiKey = ApiKey;
   settings.TimeoutSeconds = 60;
   busy = true;
   cts = new CancellationTokenSource();
   AddLog("正在请求 AI…（" + Provider + "）");
   try {
    var answer = Ai.Ask(shot, settings, cts.Token);
    bool review = answer.Confidence < (ConfidencePercent / 100.0);
    ResultText = (review ? "需要人工确认（置信度 " + answer.Confidence.ToString("0.00") + "）\r\n" : "") + answer.Answer;
    AddLog(review ? "答案置信度偏低，请人工确认" : "已返回答案");
    return true;
   } catch (Exception ex) {
    ResultText = "失败：" + ex.Message;
    AddLog(Errors.Format(Errors.Ai, "答题失败：" + ex.Message));
    return false;
   } finally {
    busy = false;
    if (cts != null) { cts.Dispose(); cts = null; }
   }
  }


  public bool SendWeb() {
   if (!Host.IsConnected) { AddLog("网页通道需要先打开课程/对话网页"); return false; }
   busy = true;
   try {
    var sess = new WebQuizSession(Host, AddLog);
    string text = sess.Ask(shot, WebQuizSession.BuildScreenshotPrompt());
    ResultText = text;
    AddLog("已读取网页回复（" + text.Length + " 字）");
    return true;
   } catch (Exception ex) {
    AddLog("网页通道失败：" + ex.Message);
    ResultText = "网页通道失败：" + ex.Message;
    return false;
   } finally { busy = false; if (cts != null) { cts.Dispose(); cts = null; } }
  }

  // 连通性测试：发一张 64×64 的“OK”图，能返回文字就说明地址/密钥/模型都能用
  public string TestConnection() {
   if (Channel == Options.AnswerChannels[1]) return "网页通道不需要接口测试";
   if (string.IsNullOrEmpty(ApiKey) || string.IsNullOrEmpty(Endpoint)) return "请先填写接口地址与密钥";
   try {
    using (var bmp = new Bitmap(120, 60)) {
     using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.White); g.DrawString("OK", Skin.Title, Brushes.Black, 4, 4); }
     var settings = new AiRequest(); settings.Endpoint = Endpoint; settings.Model = Model; settings.ApiKey = ApiKey; settings.TimeoutSeconds = 30;
     var a = Ai.Ask(bmp, settings, CancellationToken.None);
     AddLog("连通性测试通过：" + (a.Answer == null ? "" : a.Answer.Substring(0, Math.Min(40, a.Answer.Length))));
     return "接口可用";
    }
   } catch (Exception ex) { string e = Errors.Format(Errors.Ai, "连通性测试失败：" + ex.Message); AddLog(e); return e; }
  }

  public void Cancel() {
   if (cts != null) { try { cts.Cancel(); } catch (Exception) { } }
   AddLog("已请求取消");
  }

  public void Dispose() { if (shot != null) shot.Dispose(); if (cts != null) cts.Dispose(); }
 }
}
