using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;

namespace Pcs {
 // 5.22.0：ViewModel 只认这些门面接口；默认实现包 Core 的静态类（Store/AiService/Preflight）。
 // 想换实现/测试替身：给 vm.Store / vm.Ai / vm.PreflightSvc 赋值即可。
 public interface IStore {
  string Root { get; }
  string Data { get; }
  Dictionary<string,string> Read(string path);
  string Get(Dictionary<string,string> d, string k, string fallback);
  int Num(Dictionary<string,string> d, string k, int def);
  void Atomic(string path, string text);
 }
 public sealed class CoreStore : IStore {
  public string Root { get { return CoursePilot.Store.Root; } }
  public string Data { get { return CoursePilot.Store.Data; } }
  public Dictionary<string,string> Read(string path) { return CoursePilot.Store.Read(path); }
  public string Get(Dictionary<string,string> d, string k, string fallback) { return CoursePilot.Store.Get(d, k, fallback); }
  public int Num(Dictionary<string,string> d, string k, int def) { return CoursePilot.Store.Num(d, k, def); }
  public void Atomic(string path, string text) { CoursePilot.Store.Atomic(path, text); }
 }

 // 5.26.0：AI 请求/结果也换成 App 层 DTO（VM 不再 new CoursePilot.AiSettings / 拿 CoursePilot.AiAnswer）
 public sealed class AiRequest {
  public string Endpoint = "", ApiKey = "", Model = "";
  public int TimeoutSeconds = 60;
 }
 public sealed class AiOutcome {
  public string Question = "", Answer = "", Explanation = "";
  public double Confidence;
 }
 // 5.26.0：防休眠（Core Native.KeepAwake）也走接口
 public interface IAwakeService { void Set(bool on); }
 public sealed class CoreAwakeService : IAwakeService { public void Set(bool on) { CoursePilot.Native.KeepAwake(on); } }

 public interface IAnswerEngine {
  AiOutcome Ask(Bitmap shot, AiRequest request, CancellationToken token);
 }
 public sealed class CoreAnswerEngine : IAnswerEngine {
  public AiOutcome Ask(Bitmap shot, AiRequest request, CancellationToken token) {
   var st = new CoursePilot.AiSettings();
   st.Endpoint = request.Endpoint; st.ApiKey = request.ApiKey; st.Model = request.Model; st.TimeoutSeconds = request.TimeoutSeconds;
   var a = CoursePilot.AiService.Ask(shot, st, token);
   return new AiOutcome { Question = a.Question, Answer = a.Answer, Explanation = a.Explanation, Confidence = a.Confidence };
  }
 }

 // 5.26.0：模板定位 / 视频探针也走 App 层接口
 public sealed class MatchOutcome { public bool Found; public Rectangle Bounds; public double Score; }
 public interface ITemplateMatcher { MatchOutcome Match(Bitmap scene, Bitmap template, double threshold); }
 public sealed class CoreTemplateMatcher : ITemplateMatcher {
  public MatchOutcome Match(Bitmap scene, Bitmap template, double threshold) {
   var m = CoursePilot.Vision.Match(scene, template, Rectangle.Empty, threshold, 1.0);
   return new MatchOutcome { Found = m.Found, Bounds = m.Bounds, Score = m.Score };
  }
 }
 public sealed class VideoReading { public bool HasVideo, Paused, Ended; public double Time, Duration; public string Error = ""; }
 public interface IVideoProbeReader { VideoReading Read(); }
 public interface IVideoProbeFactory { IVideoProbeReader Create(Func<string,string> eval); }
 public sealed class CoreVideoProbeFactory : IVideoProbeFactory {
  public IVideoProbeReader Create(Func<string,string> eval) { return new CoreVideoProbeReader(new CoursePilot.Course.CdpVideoProbe(eval)); }
 }
 sealed class CoreVideoProbeReader : IVideoProbeReader {
  readonly CoursePilot.Course.IVideoProbe inner;
  public CoreVideoProbeReader(CoursePilot.Course.IVideoProbe p) { inner = p; }
  public VideoReading Read() {
   var s = inner.Sample();
   return new VideoReading { HasVideo = s.HasVideo, Paused = s.Paused, Ended = s.Ended, Time = s.Time, Duration = s.Duration, Error = s.Error ?? "" };
  }
 }

 // 5.26.0：预检的结果类型改成 App 层自己的（VM 不再引用 CoursePilot.Coaching.PreflightItem / CheckLevel）
 public enum CheckState { Ok = 0, Warn = 1, Error = 2 }
 public sealed class CheckRow {
  public string Id = ""; public string Title = ""; public CheckState Level = CheckState.Ok;
  public string Message = ""; public string Fix = "";
  public override string ToString() { return Title + "：" + Message; }
 }
 public interface IPreflight {
  string Summary(List<CheckRow> items);
  bool CanStart(List<CheckRow> items);
 }
 public sealed class CorePreflight : IPreflight {
  public string Summary(List<CheckRow> items) {
   int ok = 0, warn = 0, error = 0;
   foreach (var i in items) { if (i.Level == CheckState.Ok) ok++; else if (i.Level == CheckState.Warn) warn++; else error++; }
   return "预检：通过 " + ok + " 项，警告 " + warn + " 项，阻塞 " + error + " 项";
  }
  public bool CanStart(List<CheckRow> items) {
   foreach (var i in items) if (i.Level == CheckState.Error) return false;
   return true;
  }
 }

 public interface ICoachService {
  List<CoursePilot.Coaching.Candidate> Top(Bitmap scene, Bitmap template, Rectangle roi, double threshold, int max);
  Bitmap Crop(Bitmap scene, Rectangle region);
  double Separability(List<CoursePilot.Coaching.Candidate> candidates);
  string Conclusion(List<CoursePilot.Coaching.Candidate> candidates, double minSeparability);
 }
 public sealed class CoreCoachService : ICoachService {
  public List<CoursePilot.Coaching.Candidate> Top(Bitmap scene, Bitmap template, Rectangle roi, double threshold, int max) { return CoursePilot.Coaching.Coach.Top(scene, template, roi, threshold, max); }
  public Bitmap Crop(Bitmap scene, Rectangle region) { return CoursePilot.Coaching.Coach.Crop(scene, region); }
  public double Separability(List<CoursePilot.Coaching.Candidate> candidates) { return CoursePilot.Coaching.Coach.Separability(candidates); }
  public string Conclusion(List<CoursePilot.Coaching.Candidate> candidates, double minSeparability) { return CoursePilot.Coaching.Coach.Conclusion(candidates, minSeparability); }
 }
}
