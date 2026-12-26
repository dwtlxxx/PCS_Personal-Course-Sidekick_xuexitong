using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Web.Script.Serialization;
using CoursePilot;
using CoursePilot.Course;

namespace Pcs {
 // ============ 学习通页面探针（5.1.0）============
 // 所有查询都同时看主文档 + 同源 iframe —— 学习通的视频/题目可能在 iframe 里。
 // 只读 / 只点「章节测验」或「下一节」这类导航入口；不做任何其它点击。
 public static class ChaoXingPage {
  // 5.4.0：递归遍历**所有**同源 iframe（实测：视频在 top>#iframe>video模块 第 2 层；章节测验在 top>#iframe>work模块>doHomeWork 第 3 层）
  const string Docs = "var __ds=[];(function(){var __q=[document];while(__q.length){var __d=__q.shift();if(!__d||__ds.indexOf(__d)>=0)continue;__ds.push(__d);try{var __f=__d.querySelectorAll('iframe');for(var __i=0;__i<__f.length;__i++){try{var __c=__f[__i].contentDocument;if(__c&&__c.documentElement)__q.push(__c);}catch(e){}}}catch(e){}}})();";

  // 视频状态：和 CdpVideoProbe 的 JSON 同形，但会搜同源 iframe
  public const string VideoJs = "(function(){" + Docs + "for(var i=0;i<__ds.length;i++){var v=__ds[i].querySelector('video');if(v){try{return JSON.stringify([{t:v.currentTime,d:(v.duration||0),p:v.paused,e:v.ended,r:v.readyState}]);}catch(e){}}}return '[]';})()";

  public static VideoSample ReadVideo(IHost host) {
   var s = new VideoSample();
   try {
    string json = host.Eval(VideoJs);
    if (string.IsNullOrEmpty(json) || json == "[]") return s;
    if (json[0] != '[') return s;   // FakeHost 之类返回的非 JSON → 当作没有视频
    var raw = new JavaScriptSerializer().DeserializeObject(json) as object[];
    if (raw == null || raw.Length == 0) return s;
    var d = raw[0] as Dictionary<string, object>;
    if (d == null) return s;
    s.HasVideo = true;
    s.Time = Num(d, "t"); s.Duration = Num(d, "d");
    s.Paused = Flag(d, "p"); s.Ended = Flag(d, "e");
    s.ReadyState = (int)Num(d, "r");
    return s;
   } catch (Exception ex) { s.HasVideo = false; s.Error = ex.Message; return s; }
  }

  static double Num(Dictionary<string, object> d, string k) {
   object v; if (!d.TryGetValue(k, out v) || v == null) return 0;
   try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch (Exception) { return 0; }
  }
  static bool Flag(Dictionary<string, object> d, string k) {
   object v; if (!d.TryGetValue(k, out v) || v == null) return false;
   if (v is bool) return (bool)v;
   return string.Equals(Convert.ToString(v), "true", StringComparison.OrdinalIgnoreCase);
  }

  public static string JsStr(string s) {
   if (s == null) return "\"\"";
   var sb = new System.Text.StringBuilder("\"");
   foreach (char c in s) {
    if (c == '\\') sb.Append("\\\\");
    else if (c == '"') sb.Append("\\\"");
    else if (c == '\n') sb.Append("\\n");
    else if (c == '\r') sb.Append("\\r");
    else if (c < ' ') sb.Append(' ');
    else sb.Append(c);
   }
   return sb.Append('"').ToString();
  }

  // 页面可见文本里有没有这一句（主文档 + 同源 iframe）
  public static bool HasText(IHost host, string text) {
   try {
    string js = "(function(){" + Docs + "var t=" + JsStr(text) + ";for(var i=0;i<__ds.length;i++){try{var b=__ds[i].body;if(!b)continue;var s=b.innerText||b.textContent||'';if(s.indexOf(t)>=0)return '1';}catch(e){}}return '0';})()";
    return Trim(host.Eval(js)) == "1";
   } catch (Exception) { return false; }
  }

  // 点一个文字按钮（按最深的那个元素）。返回是否点到了。
  public static bool ClickText(IHost host, string text) {
   try {
    string js = "(function(){" + Docs + "var t=" + JsStr(text) + ";for(var i=0;i<__ds.length;i++){var d=__ds[i];var es=d.querySelectorAll('a,button,span,li,div,label,td,strong,em,p');var best=null;for(var k=0;k<es.length;k++){var e=es[k];var s=(e.innerText||e.textContent||'').replace(/\\s+/g,'');if(s.length===0)continue;if(s===t||(s.length<=t.length+3&&s.indexOf(t)>=0)){var r=e.getBoundingClientRect();if(!r.width||!r.height)continue;if(best===null||best.contains(e))best=e;}}if(best){try{best.scrollIntoView({block:'center'});}catch(e){}try{best.click();}catch(e){}return '1';}}return '0';})()";
    return Trim(host.Eval(js)) == "1";
   } catch (Exception) { return false; }
  }

  // 5.8.0：学习页顶上两个标签 #dct1「视频」/ #dct2「章节测验」——
  // 刷视频前要先点「视频」标签；刷题前要先点「章节测验」标签。两种模式点的不是同一个东西。
  // 返回："active" 已经是这个标签 | "clicked" 刚点了，要等加载 | "" 没找到标签。
  public static string ClickTab(IHost host, bool quiz) {
   try {
    string id = quiz ? "dct2" : "dct1";
    string text = quiz ? "章节测验" : "视频";
    string js = "(function(){" + Docs + "var id=" + JsStr(id) + ",tx=" + JsStr(text) + ";" +
     "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{var el=d.getElementById?d.getElementById(id):null;" +
     "if(!el){var all=d.querySelectorAll('span,a,div,li');for(var k=0;k<all.length;k++){var t=(all[k].innerText||'').trim();if(t===tx&&all[k].children.length<3){el=all[k];break;}}}" +
     "if(!el)continue;var cls=String(el.className||'');if(/current|active|selected/i.test(cls))return 'active';" +
     "try{el.click();}catch(e){}return 'clicked';}catch(e){}}return '';})()";
    return Trim(host.Eval(js));
   } catch (Exception) { return ""; }
  }

  // 5.33.0：页面现在显示的是不是「章节测验」内容（.TiMu 等可见 → 在测验标签上）
  public static bool QuizVisible(IHost host) {
   try {
    string js = "(function(){var __quizVisible=1;" + Docs + "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{var es=d.querySelectorAll('.TiMu,.questionLi,.question-item,.mark_item,.q-title,#questionList');for(var k=0;k<es.length;k++){var r=es[k].getBoundingClientRect();if(r.width>8&&r.height>8)return '1';}}catch(e){}}return '0';})()";
    if (Trim(host.Eval(js)) == "1") return true;
   } catch (Exception) { }
   return FrameQuestionCount(host) > 0;   // 6.5.3：跨域 iframe 兜底
  }

  // 章节测验页证据（借鉴 v3.7 脚本：强特征打分，>=2 才算测验页）
  // 6.5.3：同源 __ds 找不到 .TiMu 时，再用 CDP Page.getFrameTree 逐帧 eval 兜底（跨域 iframe）。
  public static int QuizEvidence(IHost host) {
   int v = 0;
   try {
    string js = "(function(){" + Docs + "var s=0;for(var i=0;i<__ds.length;i++){try{var d=__ds[i];if(d.querySelector('#questionList,.questionList,#questionListWrap,.question-list,#questionWrap,.questionWrap'))s+=2;if(d.querySelectorAll('.TiMu,.questionLi,.question-item,.mark_item,.q-title').length>0)s+=2;var tabs=d.querySelectorAll('.on,.active,.current,.selected,[aria-selected=true]');for(var j=0;j<tabs.length;j++){var t=(tabs[j].textContent||'').trim();if(t.length<=12&&/章节测验|测验|考试/.test(t))s+=2;}if(d.querySelector('#submitBtn,.submitBtn,.btnSubmit,#submit,.completeBtn,.submit-btn'))s+=1;var b=d.body?d.body.innerText:'';if(/单选题|多选题|判断题|填空题/.test(b)&&/提交/.test(b))s+=2;}catch(e){}}return String(s);})()";
    int.TryParse(Trim(host.Eval(js)), out v);
   } catch (Exception) { v = 0; }
   if (v < 2) { try { if (FrameQuestionCount(host) > 0) v += 2; } catch (Exception) { } }
   return v;
  }

  // 6.5.3：跨域 iframe —— 同源 __ds 遍历进不去 cross-origin frame 的 document。
  //         用 CDP Page.getFrameTree 逐帧 eval（主 frame + 所有子 frame；见 BrowserHost.EvalAllFrames）。
  //         非浏览器宿主（自测 FakeHost / SimHost）沿用 host.Eval 一次，行为不变。
  public static string[] EvalAllFrames(IHost host, string expression) {
   try { if (host is BrowserHostAdapter) return BrowserHost.Current.EvalAllFrames(expression); } catch (Exception) { }
   try { return new string[] { host.Eval(expression) ?? "" }; } catch (Exception) { return new string[0]; }
  }

  // 6.5.4（终审 F3）：逐帧兜底很贵 —— EvalAllFrames 走 Page.getFrameTree + 每帧 2 次 CDP，还持 BrowserHost 的 gate。
  //          QuizEvidence<2 时原来每 tick 都跑 → UI 卡顿。这里按 host + 标签页缓存 2 秒：QuizEvidence / QuizVisible /
  //          QuizReady / QuizQuestionCount 共用同一份计数；SubmitButtonVisible 的逐帧提交按钮探测单独缓存 2 秒。
  const int FrameProbeTtlMs = 2000;
  static IHost frameCountHost;
  static string frameCountTarget = "";
  static DateTime frameCountAt = DateTime.MinValue;
  static bool frameCountCached;
  static int frameCountValue;
  static IHost frameSubmitHost;
  static string frameSubmitTarget = "";
  static DateTime frameSubmitAt = DateTime.MinValue;
  static bool frameSubmitCached;
  static bool frameSubmitValue;
  static IHost frameQuizDoneHost;
  static string frameQuizDoneTarget = "";
  static DateTime frameQuizDoneAt = DateTime.MinValue;
  static bool frameQuizDoneCached;
  static bool frameQuizDoneValue;

  // 自测用：换了 EvalHook、或页面跳转后清掉缓存。
  public static void ResetFrameProbeCache() {
   frameCountHost = null; frameCountTarget = ""; frameCountAt = DateTime.MinValue; frameCountCached = false; frameCountValue = 0;
   frameSubmitHost = null; frameSubmitTarget = ""; frameSubmitAt = DateTime.MinValue; frameSubmitCached = false; frameSubmitValue = false;
   frameQuizDoneHost = null; frameQuizDoneTarget = ""; frameQuizDoneAt = DateTime.MinValue; frameQuizDoneCached = false; frameQuizDoneValue = false;
  }

  static string ProbeTarget(IHost host) {
   try { if (host is BrowserHostAdapter) return BrowserHost.Current.TargetId ?? ""; } catch (Exception) { }
   return "";
  }

  // 6.5.3：单帧里数 .TiMu 的脚本（跨域 frame 兜底；__pcsFrame 标记供自测/Fake 识别）。
  public const string FrameQuestionCountJs = "(function(){var __pcsFrame=1;return String(document.querySelectorAll('.TiMu').length);})()";

  public static int FrameQuestionCount(IHost host) {
   try {
    string target = ProbeTarget(host);
    if (frameCountCached && ReferenceEquals(frameCountHost, host) && string.Equals(frameCountTarget, target, StringComparison.Ordinal)
      && (DateTime.UtcNow - frameCountAt).TotalMilliseconds < FrameProbeTtlMs) return frameCountValue;
    int sum = 0;
    try {
     string[] vals = EvalAllFrames(host, FrameQuestionCountJs);
     for (int i = 0; i < vals.Length; i++) { int n; if (int.TryParse(Trim(vals[i]), out n) && n > 0) sum += n; }
    } catch (Exception) { }
    frameCountHost = host; frameCountTarget = target; frameCountAt = DateTime.UtcNow; frameCountValue = sum; frameCountCached = true;
    return sum;
   } catch (Exception) { return 0; }
  }

  // 6.5.3：测验页上有没有「可见的提交按钮」——成绩/查看答案页也含 .TiMu（QuizEvidence≥2），
  //         只看证据会把查看答案页误当新测验去重答重交。匹配逻辑同 ClickSubmit（提交 / 提交答案 / 提交测验 / 交卷 / 提交作业），
  //         另要求真的可见（宽高 > 0；display / visibility / opacity / pointer-events 不是隐藏）。
  //         __pcsSubVis 标记供自测/Fake 识别；必须放在 ClickSubmit 的「提交答案」分支之前判断。
  public const string SubmitVisibleJs = "(function(){var __pcsSubVis=1;" + Docs + "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{var all=d.querySelectorAll('a,button,div,span,input');for(var j=0;j<all.length;j++){var e=all[j];if(e.disabled)continue;var t=((e.innerText||e.value||'')+'').replace(/\\s+/g,'');if(t.length>10)continue;if(!(t.indexOf('提交答案')>=0||t==='提交'||t.indexOf('提交测验')>=0||t==='交卷'||t.indexOf('提交作业')>=0))continue;var r=e.getBoundingClientRect();if(r.width<=0||r.height<=0)continue;var w=e.ownerDocument.defaultView||window;var st=w.getComputedStyle?w.getComputedStyle(e):null;if(st&&(st.display==='none'||st.visibility==='hidden'||st.visibility==='collapse'||st.pointerEvents==='none'||st.opacity==='0'))continue;return '1';}}catch(e){}}return '0';})()";

  // 6.5.3 终审 F2：跨域 iframe 里就算有可见的「提交」按钮，同源 __ds 也扫不到 → QuizEvidence 逐帧 ≥2 但
  //          SubmitButtonVisible 恒 false → qsig 恒 2，永远进不了 QuizPage。这里在同源扫不到时，再用同一条逐帧兜底
  //          （EvalAllFrames + 单帧版 SubmitVisibleFrameJs）找一个可见的「提交」按钮；结果也缓存 2 秒，避免每 tick 跑 CDP。
  //          __pcsSubFrame 标记供自测/Fake 识别（不能与 __pcsSubVis 撞名）。
  public const string SubmitVisibleFrameJs = "(function(){var __pcsSubFrame=1;var d=document;try{var all=d.querySelectorAll('a,button,div,span,input');for(var j=0;j<all.length;j++){var e=all[j];if(e.disabled)continue;var t=((e.innerText||e.value||'')+'').replace(/\\s+/g,'');if(t.length>10)continue;if(!(t.indexOf('提交答案')>=0||t==='提交'||t.indexOf('提交测验')>=0||t==='交卷'||t.indexOf('提交作业')>=0))continue;var r=e.getBoundingClientRect();if(r.width<=0||r.height<=0)continue;var w=e.ownerDocument.defaultView||window;var st=w.getComputedStyle?w.getComputedStyle(e):null;if(st&&(st.display==='none'||st.visibility==='hidden'||st.visibility==='collapse'||st.pointerEvents==='none'||st.opacity==='0'))continue;return '1';}}catch(e){}return '0';})()";

  public static bool SubmitButtonVisible(IHost host) {
   try { if (Trim(host.Eval(SubmitVisibleJs)) == "1") return true; } catch (Exception) { }
   try {
    string target = ProbeTarget(host);
    if (frameSubmitCached && ReferenceEquals(frameSubmitHost, host) && string.Equals(frameSubmitTarget, target, StringComparison.Ordinal)
      && (DateTime.UtcNow - frameSubmitAt).TotalMilliseconds < FrameProbeTtlMs) return frameSubmitValue;
    bool any = false;
    string[] vals = EvalAllFrames(host, SubmitVisibleFrameJs);
    for (int i = 0; i < vals.Length; i++) { if (Trim(vals[i]) == "1") { any = true; break; } }
    frameSubmitHost = host; frameSubmitTarget = target; frameSubmitAt = DateTime.UtcNow; frameSubmitValue = any; frameSubmitCached = true;
    return any;
   } catch (Exception) { return false; }
  }

  // 点「下一节」：先用旧脚本验证过的选择器，找不到再按文字找。
  public static string ClickNext(IHost host) {
   try {
    string js = "(function(){var sels=['#right2','[onclick*=\"PCount.next\"]','[onclick*=\"next\"]','.orientationright','.nextChapter','.nextbutton','#prevNextFocusNext','.prev_next'];for(var i=0;i<sels.length;i++){try{var es=document.querySelectorAll(sels[i]);for(var j=0;j<es.length;j++){var e=es[j];var r=e.getBoundingClientRect();if(r.width>0&&r.height>0){try{e.scrollIntoView({block:'center'});}catch(x){}try{e.click();}catch(x){}return 'selector:'+sels[i];}}}catch(x){}}return '';})()";
    string hit = Trim(host.Eval(js));
    if (hit.Length > 0) return hit;
    if (HasText(host, "下一节") && ClickText(host, "下一节")) return "text:下一节";
    return "";
   } catch (Exception) { return ""; }
  }

  // 5.9.0：学习通点「下一节」以后，屏幕中央还会再弹一个「下一节」确认框 —— 不点它页面不会走。
  // 只认屏幕中间（离视口中心近）且可点的文字元素，避免又点到页面底下原来那个「下一节」。
  public static string ClickNextConfirm(IHost host) { return NextConfirm(host, true); }

  // 6.5.2：只看「下一节」确认弹窗还在不在，不点击（QuizFlow 判「点了 3 次还在」时用，不能靠再点一次来探测）。
  public static bool NextConfirmVisible(IHost host) { return NextConfirm(host, false).Length > 0; }

  static string NextConfirm(IHost host, bool click) {
   try {
    string js = "(function(){var __pcsClick=" + (click ? "1" : "0") + ";" + Docs +
     "var __nextConfirm=1;var vw=innerWidth,vh=innerHeight;" +
     "function __vis(e){var r=e.getBoundingClientRect();if(r.width<8||r.height<8)return false;var w=e.ownerDocument.defaultView||window;var st=w.getComputedStyle(e);if(!st)return true;return st.display!=='none'&&st.visibility!=='hidden'&&st.pointerEvents!=='none';}" +
     // 5.10.0：实测学习通这个弹窗就是 #jobFinishTip（WAY.box.show）：“当前章节还有任务点未完成，是否去完成？”第三个按钮是「去学习」，
     // 「下一节」是 <a class="bluebtn02 prebutton nextChapter" onclick="WAY.box.hide();PCount.next('2',...,'')">。
     // 直接找这个弹窗里的 nextChapter → 点了就真的走。
     "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{var tip=d.getElementById('jobFinishTip');if(tip&&__vis(tip)){var a=tip.querySelector('a.nextChapter');if(a&&__vis(a)){if(__pcsClick){try{a.click();}catch(e){}}return 'jobFinishTip:'+((a.innerText||'').replace(/\\s+/g,''));}}}" +
     "catch(e){}}" +
     "var best=null,bd=99,bt='';" +
     "var ok={'下一节':1,'下一章':1,'进入下一节':1,'进入下一章':1};" +
     "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{" +
     "var es=d.querySelectorAll('a,button,span,div,li,strong,em,p,label,td,h2,h3');" +
     "for(var k=0;k<es.length;k++){var e=es[k];var t=(e.innerText||'').replace(/\\s+/g,'');if(!t||t.length>8||!ok[t])continue;" +
     "if(!__vis(e))continue;" +
     "var r=e.getBoundingClientRect();" +
     "var st=(e.ownerDocument.defaultView||window).getComputedStyle(e);" +
     "var clicky=(e.tagName==='A'||e.tagName==='BUTTON'||e.onclick||e.getAttribute('onclick')||(st&&st.cursor==='pointer'));if(!clicky)continue;" +
     "var cx=r.left+r.width/2,cy=r.top+r.height/2;var dd=Math.abs(cx-vw/2)/vw+Math.abs(cy-vh/2)/vh;if(dd>0.55)continue;" +
     "if(dd<bd){bd=dd;best=e;bt=t;}}}" +
     "catch(e){}}" +
     "if(!best)return '';if(__pcsClick){try{best.click();}catch(e){}}return bt+'@'+Math.round(bd*100);})()";
    return Trim(host.Eval(js));
   } catch (Exception) { return ""; }
  }

  // 5.10.0：找到视频后把视频滚到视口中间。
  // 5.8 起刷视频先点「视频」标签 → video 元素在 DOM 里立刻就有 → SearchVideo 的 ScrollBy 循环不跑了 → 页面停在上面看不到视频。
  // 这里补回“下滑”：找到视频后 scrollIntoView。
  public static bool ScrollToVideo(IHost host) {
   try {
    string js = "(function(){" + Docs + "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{var v=d.querySelector('video');if(v){try{v.scrollIntoView({block:'center',inline:'nearest'});}catch(e){}return '1';}}catch(e){}}return '0';})()";
    return Trim(host.Eval(js)) == "1";
   } catch (Exception) { return false; }
  }

  // 5.31.0：把「下一节」滚到视口中间。
  // 场景：从学习页切到「章节测验」页后，下一节按钮在屏幕下面 —— 得先往下滑一段才看见。
  // 做法：所有同源文档里找「文字正好是 下一节/下一章/进入下一节/进入下一章」的可见元素 → scrollIntoView({block:'center'})；
  // 找不到文字就 ScrollBy 500 往下滚一屏。
  public static bool ScrollNextIntoView(IHost host) {
   try {
    string js = "(function(){var __scrollNext=1;" + Docs + "var ok={'下一节':1,'下一章':1,'进入下一节':1,'进入下一章':1};for(var i=0;i<__ds.length;i++){var d=__ds[i];try{var es=d.querySelectorAll('a,button,span,div,li,p,strong');for(var k=0;k<es.length;k++){var e=es[k];var t=(e.innerText||e.textContent||'').replace(/\\s+/g,'');if(!ok[t])continue;var r=e.getBoundingClientRect();if(!r.width||!r.height)continue;try{e.scrollIntoView({block:'center'});}catch(x){}return '1';}}catch(e){}}return '0';})()";
    if (Trim(host.Eval(js)) == "1") return true;
    return ScrollBy(host, 500) > 0;
   } catch (Exception) { return false; }
  }

  // 把页面往下翻 dy 像素（主文档 + 同源 iframe 的滚动容器都试一下）。返回实际滚动的像素总量。
  public static int ScrollBy(IHost host, int dy) {
   try {
    // 5.12.0：用 Docs 递归所有同源 iframe（原来只 document + 一层 iframe → 章节测验在第 3 层 iframe 里的滚动条根本滚不到）
    string js = "(function(dy){" + Docs + "var moved=0;for(var i=0;i<__ds.length;i++){try{var se=__ds[i].scrollingElement||__ds[i].documentElement;if(se){var b=se.scrollTop;se.scrollTop=b+dy;moved+=Math.abs(se.scrollTop-b);}}catch(e){}}if(moved===0){for(var i=0;i<__ds.length;i++){try{var els=__ds[i].querySelectorAll('div,section,main');for(var k=0;k<els.length;k++){var e=els[k];if(e.scrollHeight>e.clientHeight+20){var st=__ds[i].defaultView?__ds[i].defaultView.getComputedStyle(e):null;if(st&&(st.overflowY==='auto'||st.overflowY==='scroll')){var b2=e.scrollTop;e.scrollTop=b2+dy;moved+=Math.abs(e.scrollTop-b2);break;}}}}catch(e){}}}return String(moved);})(" + dy + ")";
   int v; return int.TryParse(Trim(host.Eval(js)), out v) ? v : 0;
  } catch (Exception) { return 0; }
 }

  // 6.5.1：当前视口里看得见的题号（DOM 顺序 1..N，逗号分隔）。"" = 判断不了（无测验 / 自测替身）；"0" = 一题都看不到。
  // 图像识别填写只拿 CDP 视口截图去问 AI，看不到的题不能瞎要坐标。
  public static string VisibleQuestions(IHost host) {
   try {
    string js = "(function(){var __pcsVQ='?';" + Docs + "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{var qs=d.querySelectorAll('.TiMu');if(!qs.length)continue;var vw=window.innerWidth||document.documentElement.clientWidth||0;var vh=window.innerHeight||document.documentElement.clientHeight||0;var out=[];for(var k=0;k<qs.length;k++){var r=qs[k].getBoundingClientRect();var own=(d.defaultView&&d.defaultView.innerHeight)||vh;if(r.bottom<=0||r.top>=own)continue;var x=r.left,y=r.top;var w=d.defaultView;while(w&&w.frameElement){var fe=w.frameElement;var fr=fe.getBoundingClientRect();x+=fr.left+fe.clientLeft;y+=fr.top+fe.clientTop;w=w.parent;}if(x+r.width>0&&x<vw&&y+r.height>0&&y<vh)out.push(k+1);}__pcsVQ=out.length?out.join(','):'0';break;}catch(e){}}return __pcsVQ;})()";
    string s = Trim(host.Eval(js));
    if (s.Length == 0 || s == "?") return "";
    return s;
   } catch (Exception) { return ""; }
  }

  // 6.5.1：把第 number 道题（DOM 顺序 1..N）滚到视口中间（主文档 + 同源 iframe 都找）。
  public static bool ScrollToQuestion(IHost host, int number) {
   try {
    if (number < 1) return false;
    string js = "(function(n){var __pcsSQ=0;" + Docs + "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{var qs=d.querySelectorAll('.TiMu');if(qs.length<n)continue;var e=qs[n-1];try{e.scrollIntoView({block:'center',inline:'nearest'});}catch(x){}__pcsSQ=1;break;}catch(e){}}return __pcsSQ?'1':'0';})(" + number + ")";
    return Trim(host.Eval(js)) == "1";
   } catch (Exception) { return false; }
  }

  // 保活播放（会搜同源 iframe 里的 video）。mute=true 时先静音再 play()。
  public static string PlayVideo(IHost host, bool mute) {
   try {
    string js = "(function(){" + Docs + "for(var i=0;i<__ds.length;i++){var v=__ds[i].querySelector('video');if(v){try{if(" + (mute ? "true" : "false") + ")v.muted=true;var p=v.play();if(p&&p.catch)p.catch(function(){});return 'ok';}catch(e){return 'err:'+e.message;}}}return 'none';})()";
    return Trim(host.Eval(js));
   } catch (Exception ex) { return "err:" + ex.Message; }
  }

  public static string ClickPlayButton(IHost host) {
   try {
    string js = "(function(){" + Docs + "for(var i=0;i<__ds.length;i++){var d=__ds[i];var v=d.querySelector('video');if(v){try{v.click();}catch(e){}return 'video';}var s=d.querySelector('.vjs-big-play-button,.prism-big-play-btn,.xgplayer-start,[class*=play]');if(s){try{s.click();}catch(e){}return 'button';}}return '';})()";
    return Trim(host.Eval(js));
   } catch (Exception) { return ""; }
  }

  // ===== 5.2.0 起播：DOM 播放按钮 → 页面播放接口 → 灰色三角形（视觉）→ 视频中心 =====
  public static string ClickPlayDom(IHost host) {
   try {
    string js = "(function(){" + Docs + "var sels=['.vjs-big-play-button','.prism-big-play-btn','.xgplayer-start','.vjs-play-control','[class*=big-play]','[class*=play-btn]','[class*=playBtn]','[aria-label*=播放]','[title*=播放]','button[class*=play]','.play-btn','.playButton','#play','.video-play','.pv-play','.video-play-btn'];for(var i=0;i<__ds.length;i++){var d=__ds[i];for(var k=0;k<sels.length;k++){var es=d.querySelectorAll(sels[k]);for(var j=0;j<es.length;j++){var e=es[j];var r=e.getBoundingClientRect();if(r.width<=0||r.height<=0)continue;try{e.click();}catch(x){}return sels[k];}}}return '';})()";
    return Trim(host.Eval(js));
   } catch (Exception) { return ""; }
  }

  public static string TryPlayerApi(IHost host) {
   try {
    string js = "(function(){var out=[];try{for(var k in window){try{if(!/player|video|ananas/i.test(k))continue;var o=window[k];if(!o)continue;if(o.nodeType)continue;if(typeof o.play==='function'){try{o.play();out.push(k);}catch(e){}}}catch(e){}}}catch(e){}return out.join(',');})()";
    return Trim(host.Eval(js));
   } catch (Exception) { return ""; }
  }

  // 视频元素在视口里的矩形（找不到 = 空）
  public static Rectangle VideoRect(IHost host) {
   try {
    // 5.4.0：video 在 iframe 里时，getBoundingClientRect 是 iframe 内部坐标 → 逐层加上 frameElement 的绝对位置
    string js = "(function(){" + Docs + "for(var i=0;i<__ds.length;i++){var v=__ds[i].querySelector('video');if(v){var r=v.getBoundingClientRect();if(r.width>0&&r.height>0){var x=r.left,y=r.top;var w=v.ownerDocument.defaultView;while(w&&w.frameElement){var fe=w.frameElement;var fr=fe.getBoundingClientRect();x+=fr.left+fe.clientLeft;y+=fr.top+fe.clientTop;w=w.parent;}return Math.round(x)+','+Math.round(y)+','+Math.round(r.width)+','+Math.round(r.height);}}}return '';})()";
    string s = Trim(host.Eval(js));
    if (s.Length == 0) return Rectangle.Empty;
    var p = s.Split(',');
    if (p.Length != 4) return Rectangle.Empty;
    return new Rectangle(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]));
   } catch (Exception) { return Rectangle.Empty; }
  }

  // 找不到播放按钮时：截图找「灰色三角形」→ 点它中心 → 不行再点视频画面中心
  // 6.0.1：后台识别。截图类识别优先用 CDP 截图（浏览器内容），不要求课程窗口在前台、不被遮挡。
  // 只有宿主不是浏览器适配器（比如自测的 FakeHost）时，才用调用方给的截图方式。
  public static string BgCaptureMode(IHost host, string captureMode) {
   try { if (host is BrowserHostAdapter) return Options.CaptureModes[0]; } catch (Exception) { }
   return captureMode;
  }

  public static string TryClickPlay(IHost host, string captureMode, string inputMode) {
   string cap = BgCaptureMode(host, captureMode);   // 6.0.1：识别用后台截图，不跟当前截图方式绑死
   string dom = ClickPlayDom(host);
   if (dom.Length > 0) return "点到了页面播放按钮（" + dom + "）";
   string api = TryPlayerApi(host);
   if (api.Length > 0) return "调用了页面的播放接口（" + api + "）";
   // 5.6.0：DOM / 接口都不行 → 用「示范一次 → ① 播放按钮」的模板兜底
   Point calPoint; double calScore;
   if (CalibrationUse.Find(host, cap, inputMode, Calibration.RolePlay, out calPoint, out calScore)) {
    host.ClickAt(calPoint.X, calPoint.Y);
    return "用示范模板「播放按钮」(" + calScore.ToString("0.00") + ") 点了 (" + calPoint.X + "," + calPoint.Y + ")";
   }
   Rectangle vr = VideoRect(host);
   Bitmap shot = null;
   try {
    shot = host.Capture(cap);
    Point tc;
    if (PlayTriangle.Find(shot, vr, out tc)) {
     host.ClickAt(tc.X, tc.Y);
     return "识别到灰色三角形播放按钮，点了 (" + tc.X + "," + tc.Y + ")";
    }
    if (!vr.IsEmpty) {
     int cx = vr.X + vr.Width / 2, cy = vr.Y + vr.Height / 2;
     host.ClickAt(cx, cy);
     return "没找到播放按钮，点了视频画面中心 (" + cx + "," + cy + ")";
    }
   } catch (Exception ex) { return "找播放按钮失败：" + ex.Message; }
   finally { if (shot != null) shot.Dispose(); }
   return "没找到播放按钮（DOM / 页面接口 / 灰色三角 / 画面中心 都试过了）";
  }

  // 6.3.0：把测验页所有同源 iframe 的完整 HTML 存下来，下一次实测直接看真实页面结构
  // 6.3.1：数一数测验页有几道题（.TiMu 数量，递归 iframe）—— 用来校验答案是否题题有
  public static int QuizQuestionCount(IHost host) {
   try {
    string js = "(function(){" + Docs + "for(var i=0;i<__ds.length;i++){try{var n=__ds[i].querySelectorAll('.TiMu').length;if(n>0)return String(n);}catch(e){}}return '0';})()";
    int n; if (int.TryParse((host.Eval(js) ?? "").Trim(), out n) && n > 0) return n;
   } catch (Exception) { }
   return FrameQuestionCount(host);   // 6.5.3：同源没有 → 跨域 iframe 逐帧数 .TiMu
  }

  // ============ 6.5.3：填空 / 简答等不支持的题型 ============
  // 旧版只会在「勾不上」后重试 3 次才停，日志也不说原因。这里看 .Zy_TItle 的题型字（【填空题】【简答题】…）
  // 和 hidden answertype；题块里有文本输入框也按不支持。返回 "" = 支持（或判断不了）；否则返回一句原因。
  // __pcsQType 标记供自测/Fake 识别。
  public const string QuestionTypesJs = "(function(){var __pcsQType=1;" + Docs + "var out=[];for(var i=0;i<__ds.length;i++){var d=__ds[i];try{var qs=d.querySelectorAll('.TiMu');for(var k=0;k<qs.length;k++){var q=qs[k];var tt='';var te=q.querySelector('.Zy_TItle');if(te)tt=(te.innerText||te.textContent||'').replace(/\\s+/g,' ');var ty='';var ti=tt.indexOf('【');var tj=tt.indexOf('】',ti+1);if(ti>=0&&tj>ti)ty=tt.substring(ti+1,tj).replace(/\\s+/g,'');else{ti=tt.indexOf('[');tj=tt.indexOf(']',ti+1);if(ti>=0&&tj>ti)ty=tt.substring(ti+1,tj).replace(/\\s+/g,'');}var hi=q.querySelector('input[type=hidden][name^=answertype],input[type=hidden][id^=answertype]');var at=hi?((hi.value||'')+'').replace(/\\s+/g,''):'';var ht=q.querySelector('textarea,input[type=text],input:not([type]),[contenteditable=true]')?1:0;out.push([out.length+1,ty,at,ht]);}}catch(e){}}return JSON.stringify(out);})()";

  // 纯函数：titleType = .Zy_TItle 里【…】的题型字；answerType = hidden answertype 的 value；hasTextInput = 题块有文本框。
  // 返回 "" = 支持（或判断不了）；否则返回不支持的题型名（如「填空题」「简答题」）。
  public static string UnsupportedTypeName(string titleType, string answerType, bool hasTextInput) {
   string tt = titleType == null ? "" : titleType.Replace(" ", "").Replace("\u3000", "");
   string at = answerType == null ? "" : answerType.Trim();
   if (tt.Length > 0) {
    // 6.5.3 终审：.Zy_TItle 的题型字认得出是单选/多选/判断/不定项 → 直接判支持，别再用 answertype 反判成填空（单选题 + at=2 曾误报）。
    if (tt.IndexOf("单选", StringComparison.Ordinal) >= 0 || tt.IndexOf("多选", StringComparison.Ordinal) >= 0
      || tt.IndexOf("判断", StringComparison.Ordinal) >= 0 || tt.IndexOf("不定项", StringComparison.Ordinal) >= 0) return "";
    else if (tt.IndexOf("填空", StringComparison.Ordinal) >= 0) return "填空题";
    else if (tt.IndexOf("简答", StringComparison.Ordinal) >= 0) return "简答题";
    else if (tt.IndexOf("论述", StringComparison.Ordinal) >= 0) return "论述题";
    else if (tt.IndexOf("名词解释", StringComparison.Ordinal) >= 0) return "名词解释题";
    else if (tt.IndexOf("计算", StringComparison.Ordinal) >= 0) return "计算题";
    else if (tt.IndexOf("材料", StringComparison.Ordinal) >= 0) return "材料题";
    // 认不出的题型字不原样当真（会误停）：落到 hidden answertype / 文本框再判。
   }
   if (at.Length > 0) {
    if (at == "0" || at == "1" || at == "3") return "";
    else if (at == "2") return "填空题";
    else if (at == "4") return "简答题";
    else if (at == "5") return "论述题";
    else if (at == "6") return "名词解释题";
    else return "其他题型(answertype=" + at + ")";
   }
   if (hasTextInput) return "填空题/简答题";
   return "";
  }

  // 6.5.3：返回 "" = 没发现不支持的题型；否则返回「第 N 题 填空题（.Zy_TItle【填空题】）；…」。
  // 同源 __ds 里没有 .TiMu 时，再用跨域 frame 的题型结果兜底。
  public static string UnsupportedQuestionType(IHost host) {
   try {
    string raw = Trim(host.Eval(QuestionTypesJs));
    if (raw.Length == 0 || raw == "[]") {
     string[] frames = EvalAllFrames(host, QuestionTypesJs);
     for (int i = 0; i < frames.Length; i++) {
      string s = Trim(frames[i]);
      if (s.Length > 0 && s != "[]") { raw = s; break; }
     }
    }
    if (raw.Length == 0 || raw[0] != '[') return "";
    object[] arr = new JavaScriptSerializer().DeserializeObject(raw) as object[];
    if (arr == null) return "";
    StringBuilder sb = new StringBuilder();
    int bad = 0;
    for (int i = 0; i < arr.Length; i++) {
     object[] row = arr[i] as object[];
     if (row == null || row.Length < 4) continue;
     int n = 0; int.TryParse(Convert.ToString(row[0]), out n);
     string ty = row[1] == null ? "" : Convert.ToString(row[1]);
     string at = row[2] == null ? "" : Convert.ToString(row[2]);
     bool ht = Convert.ToString(row[3]) == "1";
     string name = UnsupportedTypeName(ty, at, ht);
     if (name.Length == 0) continue;
     bad++;
     if (bad > 4) continue;
     if (sb.Length > 0) sb.Append("；");
     sb.Append("第 ").Append(n > 0 ? n : i + 1).Append(" 题 ").Append(name);
     if (ty.Length > 0) sb.Append("（.Zy_TItle【").Append(ty).Append("】）");
     else if (at.Length > 0) sb.Append("（answertype=").Append(at).Append("）");
     else sb.Append("（题块里有文本输入框）");
    }
    if (bad == 0) return "";
    if (bad > 4) sb.Append(" 等 ").Append(bad).Append(" 题");
    return sb.ToString();
   } catch (Exception) { return ""; }
  }

  public static string DumpQuizDom(IHost host) {
   try {
    string js = "(function(){" + Docs + "var out='';for(var i=0;i<__ds.length;i++){try{var d=__ds[i];out+='\\n<!-- FRAME '+i+' '+(d.location?d.location.href:'')+' -->\\n'+(d.documentElement?d.documentElement.outerHTML:'')+'\\n';}catch(e){}}return out;})()";
    return host.Eval(js) ?? "";
   } catch (Exception) { return ""; }
  }

  public static string Trim(string s) { return s == null ? "" : s.Trim(); }

  // 6.1.1：答题模式机器自动提交，找「提交」按钮点掉，稍后自动点确认弹窗
  // 6.2.0：自动提交 —— 提交按钮在深层 iframe 里，必须递归 __ds；旧版只查 top document 永远找不到
  public static string ClickSubmit(IHost host) {
   try {
    string js = "(function(){window.__pcsC=window.confirm;window.__pcsA=window.alert;try{window.confirm=function(){return true;};window.alert=function(){};}catch(e){}setTimeout(function(){try{window.confirm=window.__pcsC;window.alert=window.__pcsA;}catch(e){}},3000);" + Docs +
     "var hit='';for(var i=0;i<__ds.length&&!hit;i++){var d=__ds[i];try{var all=d.querySelectorAll('a,button,div,span,input');for(var j=0;j<all.length;j++){var e=all[j];var t=((e.innerText||e.value||'')+'').replace(/\\s+/g,'');if(e.disabled)continue;if(t.length<=10&&(t.indexOf('提交答案')>=0||t==='提交'||t.indexOf('提交测验')>=0||t==='交卷'||t.indexOf('提交作业')>=0)){var r=e.getBoundingClientRect();if(r.width>0&&r.height>0){e.click();hit=t;break;}}}}catch(e){}}" +
     "return hit;})()";
    return host.Eval(js) ?? "";
   } catch (Exception) { return ""; }
  }

  // 6.4.2：提交次数超限时页面会弹验证码窗口 #verifyCodeWin（需要人工输入）
  public static bool VerifyCodeVisible(IHost host) {
   try {
    string js = "(function(){" + Docs +
     "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{var w=d.getElementById?d.getElementById('verifyCodeWin'):d.querySelector('#verifyCodeWin');if(!w)continue;var r=w.getBoundingClientRect();if(r.width>0&&r.height>0)return '1';var st=(w.ownerDocument.defaultView||window).getComputedStyle(w);if(st&&st.display!=='none'&&st.visibility!=='hidden')return '1';}catch(e){}}return '0';})()";
    return Trim(host.Eval(js)) == "1";
   } catch (Exception) { return false; }
  }

  // 6.2.0：点提交后弹出的确认框（确定 / 确认 / 是），也递归 iframe 找
  public static string ClickSubmitConfirm(IHost host) {
   try {
    string js = "(function(){" + Docs +
     "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{var win=d.getElementById?d.getElementById('confirmSubWin'):d.querySelector('#confirmSubWin');if(win){var wr=win.getBoundingClientRect();if(wr.width>0&&wr.height>0){var bs=win.querySelectorAll('a,button,div,span');for(var j=0;j<bs.length;j++){var q=bs[j];var u=((q.innerText||'')+'').trim();if(u==='确定'||u==='确认'||u==='是'){var rr=q.getBoundingClientRect();if(rr.width>0&&rr.height>0){q.click();return 'confirmSubWin:'+u;}}}}}}catch(e){}}" + // 6.4.2：优先 #confirmSubWin 里的可见按钮
     "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{var b=d.querySelectorAll('a,button,div,span');for(var j=0;j<b.length;j++){var q=b[j];var u=((q.innerText||'')+'').replace(/\\s+/g,'');if(u==='确定'||u==='确认'||u==='是'){var rr=q.getBoundingClientRect();if(rr.width>0&&rr.height>0){q.click();return u;}}}}catch(e){}}" +
     "return '';})()";
    return host.Eval(js) ?? "";
   } catch (Exception) { return ""; }
  }

  // 5.4.0：实测「任务点已完成」不是 innerText，而是 <div class="ans-job-icon ... " aria-label="任务点已完成">
  // 外层容器还有 class ans-job-finished。innerText 只做兜底。
  public static bool TaskDone(IHost host) {
   try {
    // 5.7.0：**不要用 innerText 兜底**。实测测验页/其它页面正文里也会出现「任务点已完成」几个字，
    // 拿它当完成证据 → 一开始就判定已完成 → 直接去点「下一节」（用户看到的第一步就切下一节）。
    // 只认任务点图标上的 aria-label 和外层 .ans-job-finished。
    string js = "(function(){" + Docs + "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{if(d.querySelector('[aria-label*=\"任务点已完成\"]'))return '1';if(d.querySelector('.ans-job-finished'))return '1';}catch(e){}}return '0';})()";
    return Trim(host.Eval(js)) == "1";
   } catch (Exception) { return false; }
  }

  // 5.4.0：测验页面（实测 title=做作业，.TiMu 4 个）。ready = 题目已经渲染出来（有选项 input）。
  public static bool QuizReady(IHost host) {
   try {
    string js = "(function(){var __quizReady=0;" + Docs + "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{if(d.querySelectorAll('.TiMu').length>0)__quizReady=1;}catch(e){}}return __quizReady?'1':'0';})()";
    if (Trim(host.Eval(js)) == "1") return true;
   } catch (Exception) { }
   return FrameQuestionCount(host) > 0;   // 6.5.3：跨域 iframe 里 .TiMu 也算题目已出来
  }

  // 6.6.1：测验「已完成」的完成标记只认**与题目同一个文档**的 —— 切到「章节测验」标签后，隐藏的视频 iframe
  //         还在 DOM 里，它自己的 aria-label / .ans-job-finished 不能算测验完成（TaskDone 扫全部 frame，会误判）。
  //         同源 __ds 能看到 .TiMu：返回 '1'（题目同文档有完成标记）/ '0'（有题目但没完成标记）/ ''（同源没看到题目）。
  //         只有 '' 才用跨域逐帧兜底 FrameQuizDoneJs（要求同一帧内同时有 .TiMu 和完成标记）。
  //         TaskDone 的旧语义（任意 frame、视频任务点）保持不变，给 VideoFlow 用。
  public const string QuizCompletedJs = "(function(){var __pcsQuizDone=1;" + Docs + "var saw=0;for(var i=0;i<__ds.length;i++){var d=__ds[i];try{if(d.querySelectorAll('.TiMu').length>0){saw=1;if(d.querySelector('[aria-label*=\"任务点已完成\"]')||d.querySelector('.ans-job-finished'))return '1';}}catch(e){}}return saw?'0':'';})()";
  public const string FrameQuizDoneJs = "(function(){var __pcsFrameQuizDone=1;try{if(document.querySelectorAll('.TiMu').length>0&&(document.querySelector('[aria-label*=\"任务点已完成\"]')||document.querySelector('.ans-job-finished')))return '1';}catch(e){}return '0';})()";

  public static bool QuizCompleted(IHost host) {
   bool sawSameOriginQuiz = false;
   try {
    string v = Trim(host.Eval(QuizCompletedJs));
    if (v == "1") return true;
    sawSameOriginQuiz = v == "0";
   } catch (Exception) { }
   if (sawSameOriginQuiz) return false;
   try {
    // 6.6.1：跨域逐帧兜底也很贵（EvalAllFrames 走 CDP）—— 和 FrameQuestionCount / SubmitButtonVisible 一样按 host 缓存 2 秒。
    string target = ProbeTarget(host);
    if (frameQuizDoneCached && ReferenceEquals(frameQuizDoneHost, host) && string.Equals(frameQuizDoneTarget, target, StringComparison.Ordinal)
      && (DateTime.UtcNow - frameQuizDoneAt).TotalMilliseconds < FrameProbeTtlMs) return frameQuizDoneValue;
    bool any = false;
    string[] vals = EvalAllFrames(host, FrameQuizDoneJs);
    for (int i = 0; i < vals.Length; i++) { if (Trim(vals[i]) == "1") { any = true; break; } }
    frameQuizDoneHost = host; frameQuizDoneTarget = target; frameQuizDoneAt = DateTime.UtcNow; frameQuizDoneValue = any; frameQuizDoneCached = true;
    return any;
   } catch (Exception) { return false; }
  }

  // 5.4.0：整块测验内容的绝对位置（页面坐标，含滚动偏移）。用来一次性截完所有题（clip + captureBeyondViewport）
  public static Rectangle QuizRect(IHost host) {
   try {
    string js = "(function(){var __quizRect='';" + Docs + "for(var i=0;i<__ds.length;i++){var d=__ds[i];try{if(!__quizRect&&d.querySelectorAll('.TiMu').length>0){var de=d.documentElement;var r=de.getBoundingClientRect();var x=r.left,y=r.top;var w=d.defaultView;while(w&&w.frameElement){var fe=w.frameElement;var fr=fe.getBoundingClientRect();x+=fr.left+fe.clientLeft;y+=fr.top+fe.clientTop;w=w.parent;}x+=window.scrollX;y+=window.scrollY;__quizRect=Math.round(x)+','+Math.round(y)+','+Math.round(r.width)+','+Math.round(r.height);}}catch(e){}}return __quizRect;})()";
    string s = Trim(host.Eval(js));
    if (s.Length == 0) return Rectangle.Empty;
    var p = s.Split(',');
    if (p.Length != 4) return Rectangle.Empty;
    return new Rectangle(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]));
   } catch (Exception) { return Rectangle.Empty; }
  }

  // 诊断用：页面结构摘要（写日志，出问题时一眼看出在哪层 iframe）
  public static string Describe(IHost host) {
   try {
    string js = "(function(){" + Docs + "var v=0,q=0,t=0;for(var i=0;i<__ds.length;i++){var d=__ds[i];try{v+=d.querySelectorAll('video').length;q+=d.querySelectorAll('.TiMu').length;if(d.querySelector('[aria-label*=\"任务点已完成\"],.ans-job-finished'))t=1;}catch(e){}}return __ds.length+' 层文档, 视频 '+v+', 题目 '+q+', 已完成 '+t;})()";
    return Trim(host.Eval(js));
   } catch (Exception) { return ""; }
  }

  // 5.7.0：「任务点已完成」只认 aria-label / .ans-job-finished（不能用 innerText，会在别的页面误报）

 }
}
