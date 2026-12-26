using System;
using System.Collections.Generic;
using System.Drawing;

namespace CoursePilot {
 public enum InputMethod { PostMessageWindowPos, PostMessage, SendInput, SendMessage, PostMessageCursor, SendMessageCursor, MouseEvent, UIAutomation, BrowserCdp }
 public enum CaptureMethod { PrintWindow, Screen, BrowserCdp }
 public sealed class WindowInfo { public IntPtr Handle; public string Title; public int ProcessId; public override string ToString(){ return Title + "  [" + Handle.ToInt64().ToString("X") + "]"; } }
 public sealed class MatchResult { public bool Found; public double Score; public Rectangle Bounds; }
 public sealed class TaskStep {
  public string Role = ""; public string Observe = ""; public string Proof = "";
  public string Name = "新步骤"; public bool Enabled = true; public string Action = "click";
  public string RecognitionMethod = "gray"; public string SearchText = ""; public string TemplatePath = ""; public string GuardPath = ""; public string VerifyPath = "";
  public double Threshold = 0.88; public Rectangle Region = Rectangle.Empty;
  public int ReferenceWidth = 1280; public int ReferenceHeight = 720;
  public Point ClickPoint = new Point(-1,-1); public bool UseFixedPoint = false;
  public bool FallbackToPoint = false; public int TimeoutSeconds = 3; public int DelayMs = 1500;
  public int CooldownSeconds = 15; public int ScrollDelta = -450; public string Text = "";
  public bool StopOnFailure = false;
 }
 public sealed class TaskProfile {
  public string Id = ""; public string Url = "";
  public string Name = "自定义任务"; public string Platform = "通用"; public string Notes = "";
  public bool Calibrated = false; public bool Loop = true; public int MaxRounds = 1000;
  public int MaxIdleRounds = 30; public int PollIntervalMs = 2500;
  public List<TaskStep> Steps = new List<TaskStep>();
 }
 public sealed class AiSettings {
  public string Mode = "API"; public string Provider = "自定义兼容接口";
  public string Endpoint = ""; public string ApiKey = ""; public string Model = "";
  public int TimeoutSeconds = 90; public double MinimumConfidence = 0.80;
  public string WebUrl = ""; public long WebWindowHandle = 0;
  public Point WebInput = new Point(-1,-1); public Point WebSend = new Point(-1,-1); public Point WebCopy = new Point(-1,-1);
  public int WebWidth = 1280; public int WebHeight = 720; public int WebWaitSeconds = 45;
  public bool ReviewBeforeFill = true;
 }
 public sealed class AnswerPoint { public string Label = ""; public int X; public int Y; public string Text = ""; }
 public sealed class AiAnswer { public string Question = ""; public string Answer = ""; public string Explanation = ""; public double Confidence; public string Raw = ""; public List<AnswerPoint> Points = new List<AnswerPoint>(); }
 public sealed class ProviderInfo { public string Name; public string Endpoint; public string Model; public string HelpUrl; public string Note; public override string ToString(){ return Name; } }
}
