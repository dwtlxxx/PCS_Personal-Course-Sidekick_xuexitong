using System;
using System.Collections.Generic;
using System.Text;

namespace Pcs {
 // 6.5.1：图像识别双校验纯函数（Canon / ParseObserved / Compare / 填写提示词 / 防反选 / 坐标换算）的自测断言。
 // 单独成文件，避免继续撑大 Program.cs；Program.SelfTest 里用 checks += QuizVisualSelfTest.Checks 计入。
 public static class QuizVisualSelfTest {
  public const int Checks = 79;

  public static int Run(StringBuilder report) {
   int failures = 0;
    // ---- Canon：先剥「（正确）/√/最佳答案/已勾选」等修饰，再判字母或对错（B（正确）不能变 对） ----
    if (QuizVisual.Canon("CA", "") != "AC") { report.AppendLine("FAIL canon sort letters"); failures++; }
    if (QuizVisual.Canon("a,c", "") != "AC") { report.AppendLine("FAIL canon separators/lowercase"); failures++; }
    if (QuizVisual.Canon("B（正确）", "") != "B") { report.AppendLine("FAIL canon B（正确） should be B"); failures++; }
    if (QuizVisual.Canon("AC√", "") != "AC") { report.AppendLine("FAIL canon AC√ should be AC"); failures++; }
    if (QuizVisual.Canon("B（最佳答案）", "") != "B") { report.AppendLine("FAIL canon 最佳答案 annotation"); failures++; }
    if (QuizVisual.Canon("B（已勾选）", "") != "B") { report.AppendLine("FAIL canon 已勾选 annotation"); failures++; }
    if (QuizVisual.Canon("答案：B", "") != "B") { report.AppendLine("FAIL canon 答案 prefix"); failures++; }
    if (QuizVisual.Canon("正确答案：AC（正确）", "") != "AC") { report.AppendLine("FAIL canon 正确答案 prefix + （正确）"); failures++; }
    if (QuizVisual.Canon("对", "") != "对" || QuizVisual.Canon("正确", "") != "对" || QuizVisual.Canon("错误", "") != "错") { report.AppendLine("FAIL canon judge tokens"); failures++; }
    if (QuizVisual.Canon("√", "") != "对" || QuizVisual.Canon("×", "") != "错") { report.AppendLine("FAIL canon √/× judge marks"); failures++; }
    if (QuizVisual.Canon("对（正确）", "") != "对" || QuizVisual.Canon("错（错误）", "") != "错") { report.AppendLine("FAIL canon judge token with （正确）"); failures++; }
    if (QuizVisual.Canon("对", "A=对;B=错") != "A" || QuizVisual.Canon("正确", "A=对;B=错") != "A" || QuizVisual.Canon("错", "A=对;B=错") != "B") { report.AppendLine("FAIL canon judge -> letter via judgeMap"); failures++; }
    if (QuizVisual.Canon("B（正确）", "A=对;B=错") != "B" || QuizVisual.Canon("A（正确）", "A=对;B=错") != "A") { report.AppendLine("FAIL canon letter annotation with judgeMap"); failures++; }
    if (QuizVisual.Canon("看不清", "") != "" || QuizVisual.Canon("无", "") != "" || QuizVisual.Canon("看不到任何勾选", "") != "" || QuizVisual.Canon("未勾选", "") != "") { report.AppendLine("FAIL canon unclear/none -> empty"); failures++; }
    if (QuizVisual.Canon("F", "") != "F") { report.AppendLine("FAIL canon F should stay option F without judgeMap"); failures++; }
    if (QuizVisual.Canon("F", "A=对;B=错") != "B") { report.AppendLine("FAIL canon F -> 错 -> B with judgeMap"); failures++; }
    if (QuizVisual.Canon("T", "A=对;B=错") != "A") { report.AppendLine("FAIL canon T -> 对 -> A with judgeMap"); failures++; }
    // ---- ParseObserved：B（正确）/AC√ 不再把整串误归成 对 ----
    var cv1 = QuizVisual.ParseObserved("1|B（正确）\n2|AC√\n3|对（正确）\n4|错（错误）");
    if (cv1.Count != 4 || cv1[1] != "B" || cv1[2] != "AC" || cv1[3] != "对" || cv1[4] != "错") { report.AppendLine("FAIL ParseObserved annotations 2"); failures++; }
    var cv2 = QuizVisual.ParseObserved("1|B 2|AC√ 3|对");
    if (cv2.Count != 3 || cv2[1] != "B" || cv2[2] != "AC" || cv2[3] != "对") { report.AppendLine("FAIL ParseObserved single-line annotations"); failures++; }
    var cv3 = QuizVisual.ParseObserved("- 1|B\n* 2：AC\n第3题、对\n4. 无");
    if (cv3.Count != 4 || cv3[1] != "B" || cv3[2] != "AC" || cv3[3] != "对" || cv3[4] != "") { report.AppendLine("FAIL ParseObserved bullets/colon"); failures++; }
    if (QuizVisual.ParseObserved("看不到任何勾选").Count != 0) { report.AppendLine("FAIL ParseObserved should ignore prose"); failures++; }
    // ---- Compare：三方一致才通过；带修饰的观察不再假阴，真不一致仍然失败 ----
    var cp = QuizAnswerParser.Parse("1|B\n2|AC\n3|对", 3);
    var cb = new QuizFillResult(); cb.Total = 3; cb.Filled = 3; cb.Slots = new List<QuizQuestion>();
    string[] csel = new string[] { "B", "AC", "A" }; string[] cjm = new string[] { "", "", "A=对;B=错" };
    for (int i = 0; i < 3; i++) { var s = new QuizQuestion(); s.Number = i + 1; s.Readback = csel[i]; s.JudgeMap = cjm[i]; cb.Slots.Add(s); }
    var cob = new Dictionary<int, string>(); cob[1] = "B（正确）"; cob[2] = "AC√"; cob[3] = "对（正确）";
    var cvr = QuizVisual.Compare(cp, cb, cob, 3);
    if (!cvr.Passed || cvr.Rows.Count != 3 || cvr.Rows[0].Observed != "B" || cvr.Rows[1].Observed != "AC" || cvr.Rows[2].Observed != "A") { report.AppendLine("FAIL Compare accepts annotated observations: " + cvr.Message); failures++; }
    cob[2] = "A";
    var cbad = QuizVisual.Compare(cp, cb, cob, 3);
    if (cbad.Passed || cbad.Rows[1].Agree || cbad.Rows[1].Expected != "AC" || cbad.Rows[1].Observed != "A") { report.AppendLine("FAIL Compare still fails on real mismatch: " + cbad.Message); failures++; }
    if (QuizVisual.DescribeDiff(cbad).IndexOf("第2题") < 0) { report.AppendLine("FAIL Compare diff should name question 2"); failures++; }
    cob[2] = "AC";
    cb.Slots[1].Readback = "A";
    if (QuizVisual.Compare(cp, cb, cob, 3).Passed) { report.AppendLine("FAIL Compare must fail when readback differs"); failures++; }
    cb.Slots[1].Readback = "AC";
    var fobs = new Dictionary<int, string>(); fobs[1] = "B"; fobs[2] = "C"; fobs[3] = "对";
    var cfill = QuizVisual.CompareFill(cp, cb, fobs, 3);
    if (!cfill.Passed || cfill.Kind != "fill") { report.AppendLine("FAIL CompareFill passes with subset answer: " + cfill.Message); failures++; }
    // ---- 填写提示词：只列 missing 题 + 还缺的选项；空 targets 不再是全部题 ----
    var rb = new QuizFillResult(); rb.Total = 3; rb.Slots = new List<QuizQuestion>();
    for (int i = 0; i < 3; i++) { var s = new QuizQuestion(); s.Number = i + 1; s.JudgeMap = ""; s.Readback = i == 1 ? "A" : (i == 0 ? "B" : "A"); rb.Slots.Add(s); }
    var tgt = new List<int>(); tgt.Add(2); tgt.Add(3);
    string fprompt = QuizVisual.BuildFillPrompt(cp, rb, 3, tgt);
    string fhead = fprompt.Length > 0 && fprompt.IndexOf("请找出每题") > 0 ? fprompt.Substring(0, fprompt.IndexOf("请找出每题")) : "";
    if (fhead.Length == 0 || fhead.IndexOf("\n2|C\n") < 0) { report.AppendLine("FAIL BuildFillPrompt should list only missing option C for q2: " + fprompt); failures++; }
    if (fhead.IndexOf("2|AC") >= 0) { report.AppendLine("FAIL BuildFillPrompt must not list already-checked A"); failures++; }
    if (fhead.IndexOf("\n1|") >= 0) { report.AppendLine("FAIL BuildFillPrompt must not list non-missing q1"); failures++; }
    if (fhead.IndexOf("\n3|对\n") < 0 && fhead.IndexOf("\n3|A\n") < 0) { report.AppendLine("FAIL BuildFillPrompt should list missing judge q3"); failures++; }
    if (QuizVisual.BuildFillPrompt(cp, rb, 3, new List<int>()).Length != 0) { report.AppendLine("FAIL BuildFillPrompt empty targets must be empty (not all questions)"); failures++; }
    if (QuizVisual.BuildFillPrompt(cp, null, 3, new List<int>()).Length != 0) { report.AppendLine("FAIL BuildFillPrompt legacy overload empty targets must be empty"); failures++; }
    string fprompt12 = QuizVisual.BuildFillPrompt(cp, rb, 3, new List<int> { 1, 2 });
    string fhead12 = fprompt12.Length > 0 && fprompt12.IndexOf("请找出每题") > 0 ? fprompt12.Substring(0, fprompt12.IndexOf("请找出每题")) : "";
    if (fhead12.IndexOf("\n1|") >= 0) { report.AppendLine("FAIL BuildFillPrompt should skip questions already fully checked"); failures++; }
    // ---- 点击前防反选：回读已勾的 A 不再点，还缺的 C 才点 ----
    if (QuizVisual.ShouldClickPoint("AC", "A", "AC", "", 0, 2)) { report.AppendLine("FAIL ShouldClickPoint should skip checked A"); failures++; }
    if (!QuizVisual.ShouldClickPoint("AC", "A", "AC", "", 1, 2)) { report.AppendLine("FAIL ShouldClickPoint should click missing C"); failures++; }
    if (!QuizVisual.ShouldClickPoint("AC", "A", "C", "", 0, 1)) { report.AppendLine("FAIL ShouldClickPoint single missing C"); failures++; }
    if (QuizVisual.ShouldClickPoint("AC", "AC", "AC", "", 0, 2)) { report.AppendLine("FAIL ShouldClickPoint should skip when already complete"); failures++; }
    if (!QuizVisual.ShouldClickPoint("AC", "A", "AC", "", 0, 1)) { report.AppendLine("FAIL ShouldClickPoint legacy full-answer single point should still click missing C"); failures++; }
    if (!QuizVisual.ShouldClickPoint("B", "A", "B", "A=对;B=错", 0, 1)) { report.AppendLine("FAIL ShouldClickPoint should click missing judge B"); failures++; }
    if (QuizVisual.ShouldClickPoint("B", "B", "B", "A=对;B=错", 0, 1)) { report.AppendLine("FAIL ShouldClickPoint should skip checked judge B"); failures++; }
    // ---- 百分比 → 像素按实际截图尺寸换算（不写死 1280×800），越界夹紧 ----
    if (QuizVisual.MapPercent(367, 1280) != 470 || QuizVisual.MapPercent(400, 800) != 320) { report.AppendLine("FAIL MapPercent 1280x800"); failures++; }
    if (QuizVisual.MapPercent(500, 1920) != 960 || QuizVisual.MapPercent(500, 1080) != 540) { report.AppendLine("FAIL MapPercent 1920x1080"); failures++; }
    if (QuizVisual.MapPercent(1000, 1280) != 1279 || QuizVisual.MapPercent(-5, 800) != 0) { report.AppendLine("FAIL MapPercent clamp"); failures++; }
    // ---- 网页通道：视觉提示词自己约定结束标记，AskDirect 不再追加 nonce 指令；复核明确只看截图 ----
    if (WebQuizSession.EndMarker(QuizVisual.ReviewPrompt) != QuizVisual.ReviewDone || WebQuizSession.EndMarker(QuizVisual.BuildFillPrompt(cp, rb, 3, new List<int> { 2 })) != QuizVisual.FillDone) { report.AppendLine("FAIL ReviewPrompt/FillPrompt end marker"); failures++; }
    if (WebQuizSession.EndMarker(QuizVisual.ReviewPrompt.Replace(QuizVisual.ReviewDone, "复核结束")) != "复核结束") { report.AppendLine("FAIL EndMarker reads prompt-defined marker"); failures++; }
    if (QuizVisual.ReviewPrompt.IndexOf("不要复述") < 0 || QuizVisual.ReviewPrompt.IndexOf("只看这张截图") < 0) { report.AppendLine("FAIL ReviewPrompt must forbid repeating prior answers"); failures++; }
    if (QuizVisual.ReviewPrompt.IndexOf("编号 N") >= 0) { report.AppendLine("FAIL ReviewPrompt should not contain nonce instruction"); failures++; }
    if (QuizVisual.ReviewPrompt.IndexOf("只做视觉核对") < 0) { report.AppendLine("FAIL ReviewPrompt lost review marker text"); failures++; }

    // ---- 6.5.2：Canon 否定/或/混合断言必须判为不匹配（不能变成 对 / A / AB） ----
    if (QuizVisual.Canon("不对", "") != "" || QuizVisual.Canon("不正确", "") != "") { report.AppendLine("FAIL canon 不对/不正确 must not become 对"); failures++; }
    if (QuizVisual.Canon("不是A", "") != "" || QuizVisual.Canon("不是A", "A=对;B=错") != "") { report.AppendLine("FAIL canon 不是A must not become A"); failures++; }
    if (QuizVisual.Canon("A或B", "") != "" || QuizVisual.Canon("A或者B", "") != "" || QuizVisual.Canon("A OR B", "") != "") { report.AppendLine("FAIL canon 或/OR must not become AB"); failures++; }
    if (QuizVisual.Canon("A错误，B正确", "") != "" || QuizVisual.Canon("A错误", "") != "" || QuizVisual.Canon("B（错误）", "") != "") { report.AppendLine("FAIL canon mixed negation assertion must stay empty"); failures++; }
    if (QuizVisual.Canon("A错误，B正确", "A=对;B=错") != "") { report.AppendLine("FAIL canon mixed assertion with judgeMap must stay empty"); failures++; }
    if (QuizVisual.Canon("请选A", "") != "" || QuizVisual.Canon("可能是A", "") != "" || QuizVisual.Canon("我没选A", "") != "" || QuizVisual.Canon("A还是B", "") != "" || QuizVisual.Canon("A/B", "") != "") { report.AppendLine("FAIL canon must not extract A-F from prose or 还是 / slash alternatives"); failures++; }
    // ---- 6.5.2 终审：判 对/错 也走同一道白名单 —— 剥完修饰还剩字（「可能是对的」「应该正确」）→ 归空 ----
    if (QuizVisual.Canon("可能是对的", "") != "" || QuizVisual.Canon("可能是对", "") != "" || QuizVisual.Canon("可能是错的", "") != "") { report.AppendLine("FAIL canon prose around judge word must be empty, got [" + QuizVisual.Canon("可能是对的", "") + "]"); failures++; }
    if (QuizVisual.Canon("应该正确", "") != "" || QuizVisual.Canon("完全正确", "") != "" || QuizVisual.Canon("肯定对", "") != "" || QuizVisual.Canon("是对的", "") != "") { report.AppendLine("FAIL canon leftover around 正确/对 must be empty"); failures++; }
    if (QuizVisual.Canon("可能是对的", "A=对;B=错") != "" || QuizVisual.Canon("应该正确", "A=对;B=错") != "") { report.AppendLine("FAIL canon prose judge with judgeMap must stay empty"); failures++; }
    if (QuizVisual.Canon("YES", "") != "对" || QuizVisual.Canon("NO", "") != "错" || QuizVisual.Canon("TRUE", "") != "对" || QuizVisual.Canon("FALSE", "") != "错" || QuizVisual.Canon("是", "") != "对" || QuizVisual.Canon("否", "") != "错") { report.AppendLine("FAIL canon plain judge words YES/NO/TRUE/FALSE/是/否 must stay valid"); failures++; }
    // ---- 6.5.3 终审 F4：中文句末标点/引号只是修饰，不能把「对。」「A。」判空（视觉复核假阴）；混着对+错仍归空 ----
    if (QuizVisual.Canon("对。", "") != "对" || QuizVisual.Canon("错！", "") != "错" || QuizVisual.Canon("正确。", "") != "对") { report.AppendLine("FAIL canon Chinese sentence punctuation must not empty judge answer: 对。=" + QuizVisual.Canon("对。", "") + " 错！=" + QuizVisual.Canon("错！", "")); failures++; }
    if (QuizVisual.Canon("A。", "") != "A" || QuizVisual.Canon("AC！", "") != "AC" || QuizVisual.Canon("B（正确）。", "") != "B") { report.AppendLine("FAIL canon sentence punctuation after letter answer"); failures++; }
    if (QuizVisual.Canon("对。", "A=对;B=错") != "A" || QuizVisual.Canon("错。", "A=对;B=错") != "B") { report.AppendLine("FAIL canon sentence punctuation with judgeMap"); failures++; }
    if (QuizVisual.Canon("对。错。", "") != "" || QuizVisual.Canon("对！错？", "") != "" || QuizVisual.Canon("A。错误。", "") != "") { report.AppendLine("FAIL canon punctuation mixed yes/no must stay empty"); failures++; }
    var pqobs = new Dictionary<int, string>(); pqobs[1] = "B"; pqobs[2] = "AC"; pqobs[3] = "可能是对的";
    var pqcmp = QuizVisual.Compare(cp, cb, pqobs, 3);
    if (pqcmp.Passed || pqcmp.Rows[2].Agree || pqcmp.Rows[2].Observed != "") { report.AppendLine("FAIL Compare must fail when observation is 可能是对的: " + pqcmp.Message); failures++; }
    // 6.5.3 终审 F4：复核看到「对。」（带句号）不能再假阴 → Compare 必须通过
    var pdot = new Dictionary<int, string>(); pdot[1] = "B"; pdot[2] = "AC"; pdot[3] = "对。";
    var pdotcmp = QuizVisual.Compare(cp, cb, pdot, 3);
    if (!pdotcmp.Passed || pdotcmp.Rows[2].Observed != "A") { report.AppendLine("FAIL Compare must accept observation 对。: " + pdotcmp.Message); failures++; }
    var nobs = new Dictionary<int, string>(); nobs[1] = "B"; nobs[2] = "AC"; nobs[3] = "对";
    nobs[2] = "A错误，B正确";
    var ncmp = QuizVisual.Compare(cp, cb, nobs, 3);
    if (ncmp.Passed || ncmp.Rows[1].Agree || ncmp.Rows[1].Observed != "") { report.AppendLine("FAIL Compare must fail on ambiguous negation observation: " + ncmp.Message); failures++; }
    var jp = new QuizParseResult(); jp.Questions = new List<QuizQuestion>();
    var jq = new QuizQuestion(); jq.Number = 1; jq.Answer = "不对"; jp.Questions.Add(jq);
    var jr = new QuizFillResult(); jr.Total = 1; jr.Slots = new List<QuizQuestion>();
    var js = new QuizQuestion(); js.Number = 1; js.Readback = "A"; js.JudgeMap = "A=对;B=错"; jr.Slots.Add(js);
    var jobs = new Dictionary<int, string>(); jobs[1] = "对";
    var jcmp = QuizVisual.Compare(jp, jr, jobs, 1);
    if (jcmp.Passed || jcmp.Rows[0].Expected != "") { report.AppendLine("FAIL Compare must reject negated judge expectation"); failures++; }
    // ---- 6.5.2：还缺题号（逐屏图像填写用） ----
    var uq = QuizAnswerParser.Parse("1|B\n2|AC\n3|对", 3);
    var urb = new QuizFillResult(); urb.Total = 3; urb.Slots = new List<QuizQuestion>();
    string[] usel = new string[] { "B", "A", "A" }; string[] ujm = new string[] { "", "", "A=对;B=错" };
    for (int i = 0; i < 3; i++) { var us = new QuizQuestion(); us.Number = i + 1; us.Readback = usel[i]; us.JudgeMap = ujm[i]; urb.Slots.Add(us); }
    var uleft = QuizVisual.UnfilledQuestions(uq, urb, 3);
    if (uleft.Count != 1 || uleft[0] != 2) { report.AppendLine("FAIL UnfilledQuestions should report only q2"); failures++; }
    // ---- 6.5.2：AskDirect 每次唯一 token、只认最后一行、旧通用词不算 ----
    string t1 = WebQuizSession.NewEndToken(); string t2 = WebQuizSession.NewEndToken();
    if (t1.Length < 8 || t2.Length < 8 || t1 == t2) { report.AppendLine("FAIL NewEndToken must be non-empty and unique"); failures++; }
    string ap = WebQuizSession.WithEndToken(QuizVisual.ReviewPrompt, t1);
    if (ap.IndexOf("复核完毕 " + t1) < 0 || ap.IndexOf(t1) < 0 || ap == QuizVisual.ReviewPrompt) { report.AppendLine("FAIL WithEndToken must put token in prompt end line/example"); failures++; }
    string el1 = "复核完毕 " + t1;
    if (!WebQuizSession.HasEndMarkerLine("1|B\n2|AC\n复核完毕 " + t1 + "\n\n", el1)) { report.AppendLine("FAIL HasEndMarkerLine should accept last-line token"); failures++; }
    if (WebQuizSession.HasEndMarkerLine("思考里提到复核完毕 " + t1 + " 但还没完\n1|B\n2|AC", el1)) { report.AppendLine("FAIL HasEndMarkerLine must ignore token in thinking/earlier lines"); failures++; }
    if (WebQuizSession.HasEndMarkerLine("1|B\n复核完毕", el1)) { report.AppendLine("FAIL HasEndMarkerLine must reject old generic marker without token"); failures++; }
    if (WebQuizSession.HasEndMarkerLine("1|B\n最后另起一行只写：复核完毕 " + t1, el1)) { report.AppendLine("FAIL HasEndMarkerLine must not accept quoted prompt line as standalone marker"); failures++; }
    string ap2 = WebQuizSession.WithEndToken("请只回复收到", t1);
    if (ap2.IndexOf("最后另起一行只写") < 0 || ap2.IndexOf(t1) < 0) { report.AppendLine("FAIL WithEndToken must add a unique end line when prompt has none"); failures++; }
    // ---- 6.5.2：VisibleQuestions '' 是未知、不能 fail-open；按屏取可见/屏外题 ----
    var vs = new List<int>(); vs.Add(2); vs.Add(4);
    var v1 = QuizFlow.VisibleTargets(vs, "1,2,3");
    if (v1.Count != 1 || v1[0] != 2) { report.AppendLine("FAIL VisibleTargets picks visible missing questions"); failures++; }
    if (QuizFlow.VisibleTargets(vs, "").Count != 0) { report.AppendLine("FAIL VisibleTargets '' must not claim visible"); failures++; }
    var o1 = QuizFlow.OffscreenTargets(vs, "1,2,3");
    if (o1.Count != 1 || o1[0] != 4) { report.AppendLine("FAIL OffscreenTargets picks offscreen missing questions"); failures++; }
    var o2 = QuizFlow.OffscreenTargets(vs, "");
    if (o2.Count != 2) { report.AppendLine("FAIL OffscreenTargets '' must treat all as offscreen (not fail-open)"); failures++; }
    if (QuizFlow.VisibleTargets(vs, "0").Count != 0 || QuizFlow.OffscreenTargets(vs, "0").Count != 2) { report.AppendLine("FAIL VisibleQuestions 0 means none visible"); failures++; }
   return failures;
  }
 }
}
