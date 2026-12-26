using System;
using System.Drawing;
using System.IO;
using System.Text;
using CoursePilot;

namespace Pcs {
 // 6.5.3：积压四项的自测 —— 可见提交按钮守卫 / 不支持题型 / 图像识别记录 / 跨域 frame 兜底。
 internal static class Backlog653SelfTest {
  public const int Checks = 42;

  public static int Run(StringBuilder report) {
   int failures = 0;

   // ---- (a) 可见的「提交」按钮：匹配文字同 ClickSubmit + 可见性判断 ----
   {
    var sf = new FakeHost(); sf.Connected = true; string subJs = "";
    sf.EvalHook = delegate(string js) { subJs = js; return "1"; };
    if (!ChaoXingPage.SubmitButtonVisible(sf)) { report.AppendLine("FAIL 6.5.3 SubmitButtonVisible should accept '1'"); failures++; }
    if (subJs.IndexOf("__pcsSubVis") < 0 || subJs.IndexOf("提交答案") < 0 || subJs.IndexOf("交卷") < 0 || subJs.IndexOf("getBoundingClientRect") < 0 || subJs.IndexOf("visibility") < 0) { report.AppendLine("FAIL 6.5.3 SubmitVisibleJs must reuse ClickSubmit wording and check visibility"); failures++; }
    sf.EvalHook = delegate(string js) { return "0"; };
    if (ChaoXingPage.SubmitButtonVisible(sf)) { report.AppendLine("FAIL 6.5.3 SubmitButtonVisible should reject '0'"); failures++; }
    sf.EvalHook = delegate(string js) { throw new InvalidOperationException("boom"); };
    if (ChaoXingPage.SubmitButtonVisible(sf)) { report.AppendLine("FAIL 6.5.3 SubmitButtonVisible must swallow Eval errors"); failures++; }
    if (ChaoXingPage.SubmitVisibleFrameJs.IndexOf("__pcsSubFrame") < 0 || ChaoXingPage.SubmitVisibleFrameJs.IndexOf("提交答案") < 0 || ChaoXingPage.SubmitVisibleFrameJs.IndexOf("getBoundingClientRect") < 0) { report.AppendLine("FAIL 6.5.3 SubmitVisibleFrameJs must reuse submit wording + visibility + __pcsSubFrame marker"); failures++; }
   }

   // ---- (b) 题型判定纯函数：单选/多选/判断支持；填空/简答等明确不支持 ----
   {
    if (ChaoXingPage.UnsupportedTypeName("单选题", "0", false).Length != 0 || ChaoXingPage.UnsupportedTypeName("多选题", "1", false).Length != 0
      || ChaoXingPage.UnsupportedTypeName("判断题", "3", false).Length != 0 || ChaoXingPage.UnsupportedTypeName("不定项选择题", "", false).Length != 0
      || ChaoXingPage.UnsupportedTypeName("", "", false).Length != 0) { report.AppendLine("FAIL 6.5.3 supported question types must not be flagged"); failures++; }
    if (ChaoXingPage.UnsupportedTypeName("填空题", "2", true) != "填空题" || ChaoXingPage.UnsupportedTypeName("简答题", "4", true) != "简答题") { report.AppendLine("FAIL 6.5.3 title type 填空/简答 must be unsupported"); failures++; }
    if (ChaoXingPage.UnsupportedTypeName("", "2", true) != "填空题" || ChaoXingPage.UnsupportedTypeName("", "4", false) != "简答题") { report.AppendLine("FAIL 6.5.3 hidden answertype 2/4 must map to 填空/简答"); failures++; }
    if (ChaoXingPage.UnsupportedTypeName("", "", true) != "填空题/简答题" || ChaoXingPage.UnsupportedTypeName("", "9", false).IndexOf("answertype=9") < 0) { report.AppendLine("FAIL 6.5.3 text input / unknown answertype must be unsupported"); failures++; }
    if (ChaoXingPage.UnsupportedTypeName("论述题", "", false) != "论述题" || ChaoXingPage.UnsupportedTypeName("材料题", "", false) != "材料题") { report.AppendLine("FAIL 6.5.3 other essay types must be unsupported"); failures++; }
    if (ChaoXingPage.UnsupportedTypeName("单选题", "2", false).Length != 0 || ChaoXingPage.UnsupportedTypeName("多选题", "4", false).Length != 0 || ChaoXingPage.UnsupportedTypeName("判断题", "2", false).Length != 0) { report.AppendLine("FAIL 6.5.3 supported title type must win over conflicting answertype"); failures++; }
    if (ChaoXingPage.UnsupportedTypeName("其他题型", "2", false) != "填空题" || ChaoXingPage.UnsupportedTypeName("选择题", "", true) != "填空题/简答题") { report.AppendLine("FAIL 6.5.3 unknown title type must fall through to answertype/text input, not stop on raw tt"); failures++; }
   }

   // ---- (c) 题型探测 JS / JSON 解析 ----
   {
    var qh = new FakeHost(); qh.Connected = true;
    qh.EvalHook = delegate(string js) { if (js.IndexOf("__pcsQType") >= 0) return "[[1,\"单选题\",\"0\",0],[2,\"填空题\",\"2\",0]]"; return ""; };
    string ut = ChaoXingPage.UnsupportedQuestionType(qh);
    if (ut.IndexOf("第 2 题") < 0 || ut.IndexOf("填空题") < 0 || ut.IndexOf("第 1 题") >= 0) { report.AppendLine("FAIL 6.5.3 UnsupportedQuestionType parse: " + ut); failures++; }
    qh.EvalHook = delegate(string js) { if (js.IndexOf("__pcsQType") >= 0) return "[[1,\"单选题\",\"0\",0]]"; return ""; };
    if (ChaoXingPage.UnsupportedQuestionType(qh).Length != 0) { report.AppendLine("FAIL 6.5.3 UnsupportedQuestionType should be empty for supported-only quiz"); failures++; }
    if (ChaoXingPage.QuestionTypesJs.IndexOf(".Zy_TItle") < 0 || ChaoXingPage.QuestionTypesJs.IndexOf("answertype") < 0 || ChaoXingPage.QuestionTypesJs.IndexOf("textarea") < 0) { report.AppendLine("FAIL 6.5.3 QuestionTypesJs must read .Zy_TItle + answertype + textarea"); failures++; }
   }

   // ---- (d) 跨域 iframe 兜底：同源 0 时用逐帧计数（FakeHost 走 host.Eval，行为可测）----
   {
    ChaoXingPage.ResetFrameProbeCache();
    var xf = new FakeHost(); xf.Connected = true; string frJs = "";
    xf.EvalHook = delegate(string js) { if (js.IndexOf("__pcsFrame") >= 0) { frJs = js; return "2"; } return "0"; };
    if (ChaoXingPage.QuizQuestionCount(xf) != 2) { report.AppendLine("FAIL 6.5.3 QuizQuestionCount should fall back to per-frame count"); failures++; }
    if (frJs.IndexOf("__pcsFrame") < 0 || frJs.IndexOf(".TiMu") < 0) { report.AppendLine("FAIL 6.5.3 FrameQuestionCountJs should count .TiMu per frame"); failures++; }
    if (ChaoXingPage.QuizEvidence(xf) < 2 || !ChaoXingPage.QuizReady(xf)) { report.AppendLine("FAIL 6.5.3 cross-frame .TiMu should add evidence and ready"); failures++; }
    xf.EvalHook = delegate(string js) { if (js.IndexOf("__pcsFrame") >= 0) return "0"; return "0"; };
    ChaoXingPage.ResetFrameProbeCache();
    if (ChaoXingPage.QuizQuestionCount(xf) != 0 || ChaoXingPage.QuizEvidence(xf) != 0) { report.AppendLine("FAIL 6.5.3 cross-frame fallback must stay 0 when no frame has .TiMu"); failures++; }
   }

   // ---- (e) 图像识别记录：visual-*.json → 只读文本（时间 / kind / 是否通过 / 逐题 expected observed checked）----
   {
    string rdir = Path.Combine(Store.Data, "quizcalib-selftest");
    Directory.CreateDirectory(rdir);
    var vr1 = new QuizVisualResult(); vr1.Kind = "fill"; vr1.Time = "2026-01-02 03:04:05"; vr1.Passed = false; vr1.Total = 2; vr1.Message = "回读不一致";
    vr1.Rows.Add(new QuizVisualRow { Number = 1, Expected = "B", Observed = "B", Checked = "B", Agree = true });
    vr1.Rows.Add(new QuizVisualRow { Number = 2, Expected = "AC", Observed = "A", Checked = "A", Agree = false, Note = "少选了 C" });
    File.WriteAllText(Path.Combine(rdir, "visual-20260102-030405-000.json"), QuizVisual.ToJson(vr1), new UTF8Encoding(false));
    var vr2 = new QuizVisualResult(); vr2.Kind = "review"; vr2.Time = "2026-01-03 04:05:06"; vr2.Passed = true; vr2.Total = 2;
    vr2.Rows.Add(new QuizVisualRow { Number = 1, Expected = "B", Observed = "B", Checked = "B", Agree = true });
    vr2.Rows.Add(new QuizVisualRow { Number = 2, Expected = "AC", Observed = "AC", Checked = "AC", Agree = true });
    File.WriteAllText(Path.Combine(rdir, "visual-20260103-040506-000.json"), QuizVisual.ToJson(vr2), new UTF8Encoding(false));
    string rtxt = AnswerView.FormatVisualRecords(rdir, 5);
    if (rtxt.IndexOf("2026-01-03 04:05:06") < 0 || rtxt.IndexOf("review") < 0 || rtxt.IndexOf("通过") < 0 || rtxt.IndexOf("expected=B") < 0 || rtxt.IndexOf("observed=B") < 0 || rtxt.IndexOf("checked=B") < 0) { report.AppendLine("FAIL 6.5.3 records text missing time/kind/pass/expected observed checked"); failures++; }
    if (rtxt.IndexOf("2026-01-02 03:04:05") < 0 || rtxt.IndexOf("fill") < 0 || rtxt.IndexOf("未通过") < 0 || rtxt.IndexOf("observed=A  checked=A") < 0 || rtxt.IndexOf("少选了 C") < 0) { report.AppendLine("FAIL 6.5.3 records text missing failed fill row detail"); failures++; }
    if (rtxt.IndexOf("2026-01-03") < 0 || rtxt.IndexOf("2026-01-02") < 0 || rtxt.IndexOf("2026-01-03") > rtxt.IndexOf("2026-01-02")) { report.AppendLine("FAIL 6.5.3 records must list newest first"); failures++; }
    string rone = AnswerView.FormatVisualRecords(rdir, 1);
    if (rone.IndexOf("2026-01-03") < 0 || rone.IndexOf("2026-01-02") >= 0) { report.AppendLine("FAIL 6.5.3 records max=1 should show only newest"); failures++; }
    if (AnswerView.FormatVisualRecords(Path.Combine(rdir, "nope"), 5).IndexOf("还没有图像识别记录") < 0) { report.AppendLine("FAIL 6.5.3 records empty state text"); failures++; }
    if (rtxt.IndexOf("显示最近 2 条") < 0) { report.AppendLine("FAIL 6.5.3 records footer count"); failures++; }
   }

   // ---- (f) 流程：查看答案页不当新测验；真测验页可进；填空/简答题型明确停下 ----
   {
    var fh = new FakeHost(); fh.Connected = true;
    var fp = new FakePage(); fp.Video = false;
    fh.EvalHook = fp.Answer;
    var qf = new QuizFlow();
    qf.Host = fh; qf.CaptureMode = Options.CaptureModes[0]; qf.InputMode = Options.InputModes[0];
    var qlog = new StringBuilder();
    qf.Log = delegate(string s) { qlog.AppendLine(s); };
    int qai = 0;
    qf.AskAi = delegate(Bitmap b) { qai++; return "1|B"; };
    qf.Phase = QuizPhase.FindingQuiz;
    fp.Quiz = true; fp.SubmitVisible = false;
    qf.Tick(DateTime.Now);
    if (qf.Phase != QuizPhase.FindingQuiz) { report.AppendLine("FAIL 6.5.3 answer page with .TiMu but no visible submit must not enter QuizPage: " + qf.Phase); failures++; }
    if (qlog.ToString().IndexOf("没有可见的「提交」按钮") < 0 || qlog.ToString().IndexOf("查看答案") < 0) { report.AppendLine("FAIL 6.5.3 answer page skip must be logged"); failures++; }
    fp.SubmitVisible = true;
    qf.Tick(DateTime.Now.AddSeconds(1));
    if (qf.Phase != QuizPhase.QuizPage) { report.AppendLine("FAIL 6.5.3 a real quiz page with visible submit must still enter QuizPage: " + qf.Phase); failures++; }
    fp.QType = "[[1,\"填空题\",\"2\",0]]";
    StudyTick qlast = new StudyTick();
    for (int i = 0; i < 10 && !qlast.Stop; i++) { qlast = qf.Tick(DateTime.Now.AddMilliseconds(30)); System.Threading.Thread.Sleep(15); }
    if (!qlast.Stop || qlast.StopReason.IndexOf("不支持的题型") < 0 || qlast.StopReason.IndexOf("填空题") < 0) { report.AppendLine("FAIL 6.5.3 fill-in-blank type must stop with a clear reason: " + qlast.StopReason); failures++; }
    if (qai != 0 || fh.ClickCount != 0) { report.AppendLine("FAIL 6.5.3 unsupported type must stop before any AI call / click: ai=" + qai + " clicks=" + fh.ClickCount); failures++; }
    if (qlog.ToString().IndexOf("不支持") < 0) { report.AppendLine("FAIL 6.5.3 unsupported type must be logged"); failures++; }
   }


   // ---- (g) 6.5.3 终审 F2/F3：跨域提交按钮兜底、逐帧探测缓存（同一 host 2 秒只探一次）、同源没有时 qsig 仍能=1 ----
   {
    var ch = new FakeHost(); ch.Connected = true;
    ch.EvalHook = delegate(string js) {
     if (js.IndexOf("__pcsSubFrame") >= 0) return "1";
     if (js.IndexOf("__pcsFrame") >= 0) return "2";
     return "0";
    };
    ChaoXingPage.ResetFrameProbeCache();
    if (!ChaoXingPage.SubmitButtonVisible(ch)) { report.AppendLine("FAIL 6.5.3 cross-frame visible submit must make SubmitButtonVisible true"); failures++; }
    var cq = new FakeHost(); cq.Connected = true; int cprobes = 0;
    cq.EvalHook = delegate(string js) {
     if (js.IndexOf("__pcsFrame") >= 0) { cprobes++; return "2"; }
     if (js.IndexOf("__pcsSubFrame") >= 0) return "1";
     return "0";
    };
    ChaoXingPage.ResetFrameProbeCache();
    if (ChaoXingPage.QuizEvidence(cq) < 2 || !ChaoXingPage.QuizVisible(cq) || !ChaoXingPage.QuizReady(cq) || ChaoXingPage.QuizQuestionCount(cq) != 2) { report.AppendLine("FAIL 6.5.3 cached frame count must feed QuizEvidence/QuizVisible/QuizReady/QuizQuestionCount"); failures++; }
    if (cprobes != 1) { report.AppendLine("FAIL 6.5.3 frame count probe must run once per TTL, got " + cprobes); failures++; }
    ChaoXingPage.ResetFrameProbeCache();
    cq.EvalHook = delegate(string js) { return "0"; };
    if (ChaoXingPage.QuizEvidence(cq) != 0) { report.AppendLine("FAIL 6.5.3 frame probe cache must reset"); failures++; }
    // 跨域：同源没证据、没提交按钮，逐帧有 2 题 + 可见提交 → qsig 应为 1 并进入 QuizPage
    var xh = new FakeHost(); xh.Connected = true;
    xh.EvalHook = delegate(string js) {
     if (js.IndexOf("__pcsSubFrame") >= 0) return "1";
     if (js.IndexOf("__pcsFrame") >= 0) return "2";
     return "0";
    };
    ChaoXingPage.ResetFrameProbeCache();
    var xq = new QuizFlow(); xq.Host = xh; xq.CaptureMode = Options.CaptureModes[0]; xq.InputMode = Options.InputModes[0];
    xq.Phase = QuizPhase.FindingQuiz;
    StudyTick xt = xq.Tick(DateTime.Now);
    if (xq.Phase != QuizPhase.QuizPage) { report.AppendLine("FAIL 6.5.3 cross-frame submit must let qsig==1 enter QuizPage: " + xq.Phase); failures++; }
   }

   // ---- (h) 6.5.3 终审 F1：查看答案页（qsig==2）点完「下一节」后的等待不能被立即清掉；5 次上限必须兜底 ----
   {
    var lh = new FakeHost(); lh.Connected = true;
    var lp = new FakePage(); lp.Video = false; lp.Quiz = true; lp.SubmitVisible = false; lp.NextAvailable = true;
    lh.EvalHook = lp.Answer;
    var lq = new QuizFlow(); lq.Host = lh; lq.CaptureMode = Options.CaptureModes[0]; lq.InputMode = Options.InputModes[0];
    var llog = new StringBuilder(); lq.Log = delegate(string s) { llog.AppendLine(s); };
    int lai = 0; lq.AskAi = delegate(Bitmap b) { lai++; return "1|B"; };
    lq.Phase = QuizPhase.FindingQuiz;
    Func<string, int> countNext = delegate(string s) { int n = 0, p = 0; while ((p = s.IndexOf("点「下一节」→ ", p)) >= 0) { n++; p += 8; } return n; };
    DateTime lt = new DateTime(2026, 1, 1, 12, 0, 0);
    StudyTick lr = lq.Tick(lt);
    int lclicks = countNext(llog.ToString());
    int step = 0;
    while (step < 60 && lclicks == 0 && !lr.Stop) { step++; lr = lq.Tick(lt.AddSeconds(step)); lclicks = countNext(llog.ToString()); }
    if (lclicks != 1) { report.AppendLine("FAIL 6.5.3 answer-page next-click should happen once within FlowWait: clicks=" + lclicks + " stop=" + lr.Stop + " phase=" + lq.Phase); failures++; }
    DateTime clickedAt = lt.AddSeconds(step);
    lr = lq.Tick(clickedAt.AddSeconds(1));
    int lafter = countNext(llog.ToString());
    if (lafter != 1) { report.AppendLine("FAIL 6.5.3 qsig==2 after next click must wait (no immediate re-click): clicks=" + lafter); failures++; }
    bool lstop = false; int li = 1;
    for (li = 2; li <= 400; li++) { lr = lq.Tick(clickedAt.AddSeconds(li)); if (lr.Stop) { lstop = true; break; } }
    lclicks = countNext(llog.ToString());
    if (!lstop) { report.AppendLine("FAIL 6.5.3 qsig==2 answer page must hit a bounded stop (no infinite next-click loop)"); failures++; }
    if (lclicks > 5) { report.AppendLine("FAIL 6.5.3 nextFindClicks 5-click cap must hold on qsig==2 loop: clicks=" + lclicks); failures++; }
    if (lr.StopReason.IndexOf("「下一节」") < 0 || lr.StopReason.IndexOf("已停下") < 0) { report.AppendLine("FAIL 6.5.3 qsig==2 stop reason should explain next-click cap: " + lr.StopReason); failures++; }
    if (lai != 0) { report.AppendLine("FAIL 6.5.3 answer page qsig==2 must never reach AI: " + lai); failures++; }
   }

   return failures;
  }
 }
}
