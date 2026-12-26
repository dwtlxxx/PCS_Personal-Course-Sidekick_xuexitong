using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
namespace CoursePilot {
 public sealed class Runner : IDisposable {
  public event Action<string> Log;public event Action<bool> Finished;public event Action<int,int> Progress;
  public Func<Bitmap,Rectangle,CancellationToken,bool> Answer;
  CancellationTokenSource cancel;Thread worker;volatile bool inAi;readonly ManualResetEventSlim resume=new ManualResetEventSlim(true);
  public bool Running {get{return worker!=null&&worker.IsAlive;}} public bool Paused{get{return !resume.IsSet;}}
  void Say(string s){if(Log!=null)Log(s);}
  public void Pause(){if(inAi){Stop();Say("答题交互期间已中止当前任务；重新开始前请核对已填写的内容。");return;}if(Paused){resume.Set();Say("已继续任务。");}else{resume.Reset();Say("任务已暂停。再次点击继续；F8 可随时停止。");}}
  public void Stop(){if(cancel!=null)cancel.Cancel();resume.Set();}
  public void Start(TaskProfile task,IntPtr hwnd,AppConfig config){if(Running)throw new InvalidOperationException("任务正在运行，请先停止。");Interaction.Validate(config.Input,config.Capture);if(!task.Calibrated)throw new InvalidOperationException("任务还没有校准。请先在任务工坊截取当前页面、测试识别，再勾选「已在当前页面校准」。");if(!task.Steps.Any(s=>s.Enabled))throw new InvalidOperationException("请至少启用一个步骤。");if(config.Capture==CaptureMethod.BrowserCdp?!BrowserHost.Current.IsConnected:!Native.IsValid(hwnd))throw new InvalidOperationException("课程窗口已关闭或尚未选择，请点击打开课程。");cancel=new CancellationTokenSource();resume.Set();worker=new Thread(()=>Run(task,hwnd,config,cancel.Token));worker.IsBackground=true;worker.SetApartmentState(ApartmentState.STA);worker.Start();}
  void Wait(int ms,CancellationToken ct){ct.ThrowIfCancellationRequested();if(ct.WaitHandle.WaitOne(ms))ct.ThrowIfCancellationRequested();resume.Wait(ct);}
  Rectangle Scale(Rectangle r,TaskStep s,Size size){if(r.IsEmpty)return new Rectangle(Point.Empty,size);return Rectangle.Intersect(new Rectangle(Point.Empty,size),new Rectangle((int)(r.X*(double)size.Width/s.ReferenceWidth),(int)(r.Y*(double)size.Height/s.ReferenceHeight),(int)(r.Width*(double)size.Width/s.ReferenceWidth),(int)(r.Height*(double)size.Height/s.ReferenceHeight)));}
  MatchResult Find(Bitmap image,string path,TaskStep step){if(string.IsNullOrEmpty(path))return new MatchResult{Found=true,Score=1,Bounds=Rectangle.Empty};if(!File.Exists(path))throw new FileNotFoundException("模板图片丢失，请在任务工坊重新框选并保存。",path);Rectangle roi=Scale(step.Region,step,image.Size);if(!step.Region.IsEmpty&&(roi.Width<2||roi.Height<2))return new MatchResult{Found=false,Score=0};using(var t=new Bitmap(path))return Recognition.Match(image,t,roi,step.Threshold,(double)image.Width/step.ReferenceWidth,step.RecognitionMethod=="text"||step.RecognitionMethod=="css"?"gray":step.RecognitionMethod);}
  Point Fixed(TaskStep s,Size size){return new Point((int)Math.Round(s.ClickPoint.X*(double)size.Width/s.ReferenceWidth),(int)Math.Round(s.ClickPoint.Y*(double)size.Height/s.ReferenceHeight));}
  void Run(TaskProfile task,IntPtr hwnd,AppConfig config,CancellationToken ct){bool ok=false;var last=new Dictionary<TaskStep,DateTime>();var answered=new Dictionary<TaskStep,Bitmap>();int idle=0;int total=0;DateTime activated=DateTime.MinValue;
   try{Native.KeepAwake(config.KeepAwake);Say("开始「"+task.Name+"」。F8 停止；所有点击只发送到已选窗口。");
    for(int round=1;round<=task.MaxRounds;round++){resume.Wait(ct);bool did=false;
     foreach(var step in task.Steps.Where(s=>s.Enabled)){ct.ThrowIfCancellationRequested();resume.Wait(ct);if(config.Capture==CaptureMethod.BrowserCdp)hwnd=BrowserHost.Current.Handle;if(config.Capture==CaptureMethod.BrowserCdp?!BrowserHost.Current.IsConnected:!Native.IsValid(hwnd))throw new InvalidOperationException("课程窗口已关闭。任务已停止，请点击打开课程重新连接。");if(config.Capture!=CaptureMethod.BrowserCdp&&Native.IsMinimized(hwnd))throw new InvalidOperationException("课程窗口已最小化。请恢复窗口后继续，浏览器最小化可能停止绘制画面。");DateTime previous;if(last.TryGetValue(step,out previous)&&(DateTime.UtcNow-previous).TotalSeconds<step.CooldownSeconds)continue;
      if(config.KeepVisible&&Native.IsValid(hwnd)&&(DateTime.UtcNow-activated).TotalSeconds>30){Native.Activate(hwnd);activated=DateTime.UtcNow;}
      bool matched=false;DateTime deadline=DateTime.UtcNow.AddSeconds(step.TimeoutSeconds);
      do{using(var shot=Interaction.Capture(hwnd,config.Capture)){if(!Find(shot,step.GuardPath,step).Found)break;var match=step.RecognitionMethod=="text"||step.RecognitionMethod=="css"?Interaction.FindDocument(hwnd,step.RecognitionMethod,step.SearchText,config.Capture):Find(shot,step.TemplatePath,step);if((step.RecognitionMethod=="text"||step.RecognitionMethod=="css")&&!step.Region.IsEmpty&&!Scale(step.Region,step,shot.Size).Contains(match.Bounds))match.Found=false;bool fixedAllowed=step.UseFixedPoint||(step.FallbackToPoint&&!match.Found);
        if(!match.Found&&!fixedAllowed){Wait(400,ct);continue;}if(step.Action=="click"&&string.IsNullOrEmpty(step.TemplatePath)&&!step.UseFixedPoint&&step.RecognitionMethod!="text"&&step.RecognitionMethod!="css")throw new InvalidOperationException("步骤「"+step.Name+"」没有识别图或点击位置，请先到工坊框选。");
        if(step.Action=="ai"&&answered.ContainsKey(step)&&Vision.SameContent(shot,answered[step]))break;Point point=fixedAllowed?Fixed(step,shot.Size):new Point(match.Bounds.X+match.Bounds.Width/2,match.Bounds.Y+match.Bounds.Height/2);if(step.Action=="scroll"&&match.Bounds.IsEmpty&&!fixedAllowed)point=new Point(shot.Width/2,shot.Height/2);
        if((step.Action=="click"||step.Action=="scroll")&&(point.X<0||point.Y<0||point.X>=shot.Width||point.Y>=shot.Height))throw new InvalidOperationException("标记的点击位置超出窗口，请重新标定当前页面。");
        ct.ThrowIfCancellationRequested();Say("执行："+step.Name+(match.Bounds.IsEmpty?"":"（匹配 "+match.Score.ToString("P0")+"）"));
        if(step.Action=="click")Interaction.Click(hwnd,point,config.Input);
        else if(step.Action=="scroll")Interaction.Scroll(hwnd,point,step.ScrollDelta,config.Input);
        else if(step.Action=="key")Interaction.KeyChord(hwnd,step.Text,config.Input);
        else if(step.Action=="ai"){if(Answer==null)throw new InvalidOperationException("答题功能尚未连接。");inAi=true;try{if(!Answer(shot,Scale(step.Region,step,shot.Size),ct))throw new OperationCanceledException("答题操作已取消。");if(answered.ContainsKey(step))answered[step].Dispose();answered[step]=Interaction.Capture(hwnd,config.Capture);}finally{inAi=false;}}
        else if(step.Action=="stop"){Say("已到达停止步骤。");ok=true;return;}
        Wait(step.DelayMs,ct);
        if(!string.IsNullOrEmpty(step.VerifyPath)){bool verified=false;DateTime verifyDeadline=DateTime.UtcNow.AddSeconds(step.TimeoutSeconds);do{using(var after=Interaction.Capture(hwnd,config.Capture))verified=Find(after,step.VerifyPath,step).Found;if(verified)break;Wait(400,ct);}while(DateTime.UtcNow<verifyDeadline);if(!verified)throw new InvalidOperationException("已执行「"+step.Name+"」，但未出现预期结果。为避免重复点击已停止；请核对页面或更换输入方式。");}
        matched=true;did=true;last[step]=DateTime.UtcNow;total++;if(Progress!=null)Progress(round,total);break;
       }}while(DateTime.UtcNow<deadline);
      if(!matched&&step.StopOnFailure)throw new InvalidOperationException("没有找到「"+step.Name+"」。请核对浏览器缩放、页面是否被弹窗遮挡，或重新框选模板。");
     }
     idle=did?0:idle+1;if(!task.Loop){Say("单轮步骤已检查完成，实际执行 "+total+" 次。");ok=true;return;}if(idle>=task.MaxIdleRounds)throw new InvalidOperationException("连续 "+idle+" 轮没有找到可执行步骤。请检查是否播放中、已结束、登录过期或页面变化；视频较长时可在工坊增大空闲上限。");if(idle==1||idle%10==0)Say("正在等待页面条件（空闲 "+idle+" / "+task.MaxIdleRounds+" 轮）…");Wait(task.PollIntervalMs,ct);
    }Say("已达到设定的轮数上限，任务结束。");ok=true;
   }catch(OperationCanceledException){Say("任务已停止。");}catch(Exception ex){Say("需要处理："+Errors.Explain(ex));}finally{foreach(var image in answered.Values)image.Dispose();Native.KeepAwake(false);if(Finished!=null)Finished(ok);}
  }
  public void Dispose(){Stop();}
 }
 public static class Errors {
  public static string Explain(Exception e){if(e is UnauthorizedAccessException)return "没有访问权限。请将软件放在可写文件夹；若目标浏览器以管理员身份运行，请让两者使用相同权限。";if(e is OutOfMemoryException)return "截图或模板过大、内存不足。请减小图片尺寸并关闭无关程序后重试。";if(e is IOException)return "文件读写失败："+e.Message+" 请确认磁盘空间充足、文件未被占用。";if(e is System.Net.Http.HttpRequestException)return "无法连接 AI 服务。请检查接口地址与当前网络，然后重试。";return e.Message;}
 }
}
