using System;

namespace Pcs {
 // 5.36.0：两种模式彻底拆开 —— 播放视频 = VideoFlow，做章节测验 = QuizFlow。
 // 两个类互不认识、各有自己的 Phase；这里只留公共的值类型（StudyTick）和「多级等待」的小工具。
 public enum VideoPhase { SearchingVideo, Watching, EnteringQuizPage, FindingNextOnQuizPage, WaitingNext, Finished }
 public enum QuizPhase { FindingQuiz, QuizPage, WaitingNext, ViaVideo, Finished }

 public sealed class StudyTick {
  public string State = "";
  public string Step = "";
  public string Answer = "";
  public bool AnswerReady;
  public bool Stop;
  public string StopReason = "";
 }

 // 多级等待：2 → 5 → 10 → 20 → 35 秒。纯工具，不带任何模式分支。
 static class FlowWait {
  public static readonly int[] Seconds = new int[] { 2, 5, 10, 20, 35 };
  public static int Stage(DateTime since, DateTime now) {
   if (since == DateTime.MinValue) return 0;
   double s = (now - since).TotalSeconds;
   for (int i = 0; i < Seconds.Length; i++) if (s < Seconds[i]) return i + 1;
   return Seconds.Length + 1;
  }
  public static string Text(DateTime since, DateTime now) {
   int st = Stage(since, now);
   int sec = Math.Max(0, (int)(now - since).TotalSeconds);
   if (st <= Seconds.Length) return "第 " + st + "/" + Seconds.Length + " 级（已等 " + sec + " 秒）";
   return "已等 " + sec + " 秒";
  }
 }
}
