using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace CoursePilot {
 public static class Presets {
  public static List<TaskProfile> Create(string root) {
   string a=Path.Combine(root,"assets","chaoxing");
   var cx=new TaskProfile {
    Name="超星学习通 · 截图模板", Platform="超星学习通", Calibrated=false, Loop=false,
    MaxRounds=1, MaxIdleRounds=5, PollIntervalMs=2500,
    Notes="来自用户提供的 1881×1349 测验页原图，已提供 7 张真实按钮/标记模板。先抓取当前窗口并重新标定，再启用需要的步骤。默认只执行一轮。没有视频播放画面，所以播放、播放结束及续播需自行截图补充。目录里的绿色对勾属于各自条目，不能当成当前视频已完成；下一节也可能进入测验。"
   };
   cx.Steps.Add(ImageStep("视频页签（先标定）",a,"video_tab.png","click"));
   cx.Steps.Add(ImageStep("章节测验页签（按需启用）",a,"quiz_tab.png","click"));
   cx.Steps.Add(ImageStep("暂时保存（按需启用）",a,"save.png","click"));
   cx.Steps.Add(ImageStep("提交（默认关闭）",a,"submit.png","click"));
   var next=ImageStep("下一节（需配置当前完成条件）",a,"next.png","click");
   next.CooldownSeconds=30;next.DelayMs=5000;next.StopOnFailure=true;
   cx.Steps.Add(next);
   cx.Steps.Add(ImageStep("绿色完成标记（仅识别）",a,"completed.png","wait"));
   cx.Steps.Add(ImageStep("橙色待完成标记（仅识别）",a,"pending.png","wait"));
   // 2026-12-20：除超星学习通外的平台已下线，这里只保留学习通的模板。
   var list=new List<TaskProfile>();list.Add(cx);
   return list;
  }
  static TaskStep ImageStep(string name,string folder,string file,string action) {
   return new TaskStep {Name=name,Action=action,Enabled=false,TemplatePath=Path.Combine(folder,file),ReferenceWidth=1881,ReferenceHeight=1349,Region=Rectangle.Empty,Threshold=0.90,DelayMs=1500,CooldownSeconds=20,TimeoutSeconds=3,UseFixedPoint=false,FallbackToPoint=false};
  }
  static TaskStep EmptyStep(string name,string action) {
   return new TaskStep {Name=name,Action=action,Enabled=false,Threshold=0.90,DelayMs=2000,CooldownSeconds=20,TimeoutSeconds=3,StopOnFailure=true};
  }
 }
}
