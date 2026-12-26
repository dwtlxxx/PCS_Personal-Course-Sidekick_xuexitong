using System;
using System.Collections.Generic;
using System.Text;
using System.Web.Script.Serialization;

namespace Pcs {
 // ============ 5.5.0：自动答题（识别 ABCD → 自动勾选）============
 // 解析在 QuizAnswerParser；这里只负责「解析 → 填页面 → 回读校验」。
 // 6.5.0：题号一律按 .TiMu 的 DOM 顺序 i+1 对齐（和 AI「题号从 1 连续编号」的提示一致），
 //        不再用 .Zy_TItle>i.fl 显示的题号去索引 opts/sel/missing；页面显示的题号只写进 nums 供日志诊断。
 public static class QuizAutoFill {
  // 兼容旧入口（Program.cs 自测还在用）：宽松解析返回 题号 → 答案。
  public static Dictionary<int, string> ParseAnswerMap(string text) {
   return QuizAnswerParser.LooseMap(text);
  }

  // 新入口：解析 → 填 → 回读校验，返回 QuizFillResult。
  public static QuizFillResult Fill(IHost host, string answerText) { return Fill(host, QuizAnswerParser.Parse(answerText, 0)); }

  // 6.4.2：Fill 直接吃 QuizFlow 已经校验过的 Parse 结果，不再自己重新解析一遍
  public static QuizFillResult Fill(IHost host, QuizParseResult parse) {
   if (parse == null) parse = new QuizParseResult { Questions = new List<QuizQuestion>() };
   return Apply(host, parse, true);
  }

  // 6.5.0：只读回读页面当前的 input:checked（不点任何东西）—— 视觉复核 / 图像识别填写后的确认用。
  public static QuizFillResult ReadBack(IHost host) {
   return Apply(host, new QuizParseResult { Questions = new List<QuizQuestion>() }, false);
  }

  // 6.5.0：AI 答案的题号必须正好覆盖 1..total（多出来的题号忽略；缺号 / 错位都算没对齐）。
  public static bool CoversAllPositions(QuizParseResult parse, int total) {
   if (parse == null || parse.Questions == null || total <= 0) return false;
   bool[] seen = new bool[total + 1];
   int hit = 0;
   foreach (QuizQuestion q in parse.Questions) {
    if (q.Number >= 1 && q.Number <= total && !seen[q.Number]) { seen[q.Number] = true; hit++; }
   }
   return hit == total;
  }

  static QuizFillResult Apply(IHost host, QuizParseResult parse, bool click) {
   QuizFillResult result = new QuizFillResult();
   result.Total = 0;
   result.Filled = 0;
   result.Missing = new List<int>();
   result.Questions = parse.Questions ?? new List<QuizQuestion>();
   result.Slots = new List<QuizQuestion>();
   result.Aligned = false;

   Dictionary<int, string> map = new Dictionary<int, string>();
   foreach (QuizQuestion q in result.Questions) if (!map.ContainsKey(q.Number)) map[q.Number] = q.Answer ?? "";
   string js = FillJs(click ? map : new Dictionary<int, string>());
   string raw = host.Eval(js);
   try {
    Dictionary<string, object> d = new JavaScriptSerializer().DeserializeObject(raw) as Dictionary<string, object>;
    if (d != null && d.ContainsKey("n")) {
     int n = Convert.ToInt32(d["n"]);
     result.Total = n;
     result.Filled = Convert.ToInt32(d["filled"]);
     object[] missing = d.ContainsKey("missing") ? d["missing"] as object[] : null;
     if (missing != null) foreach (object m in missing) { try { result.Missing.Add(Convert.ToInt32(m)); } catch (Exception) { } }
     object[] parts = d.ContainsKey("parts") ? d["parts"] as object[] : null;
     string partsText = "";
     if (parts != null) foreach (object x in parts) partsText += (partsText.Length > 0 ? " " : "") + Convert.ToString(x);
     object[] opts = d.ContainsKey("opts") ? d["opts"] as object[] : null;
     object[] sel = d.ContainsKey("sel") ? d["sel"] as object[] : null;
     object[] nums = d.ContainsKey("nums") ? d["nums"] as object[] : null;
     object[] jmaps = d.ContainsKey("jmaps") ? d["jmaps"] as object[] : null;

     // 先给每一道 DOM 题建一份回读快照（按 DOM 顺序 1..n）
     for (int i = 0; i < n; i++) {
      QuizQuestion s = new QuizQuestion();
      s.Number = i + 1;
      s.Answer = map.ContainsKey(i + 1) ? map[i + 1] : "";
      s.Options = Split(At(opts, i));
      s.Readback = At(sel, i);
      s.Selected = Split(s.Readback);
      s.JudgeMap = At(jmaps, i);
      s.DisplayNumber = At(nums, i);
      s.Filled = click && !result.Missing.Contains(i + 1) && s.Readback.Length > 0;
      result.Slots.Add(s);
     }

     // 解析出的题按题号 1:1 对到 DOM 位置（C# 只认 q.Number - 1，跟 JS 的 i+1 是同一套序号）
     foreach (QuizQuestion q in result.Questions) {
      int idx = q.Number - 1;
      if (idx >= 0 && idx < result.Slots.Count) {
       QuizQuestion s = result.Slots[idx];
       q.Options = s.Options;
       q.Selected = s.Selected;
       q.Readback = s.Readback;
       q.JudgeMap = s.JudgeMap;
       q.DisplayNumber = s.DisplayNumber;
       q.Filled = s.Filled;
      } else {
       q.Options = new List<string>();
       q.Selected = new List<string>();
       q.Readback = "";
       q.JudgeMap = "";
       q.DisplayNumber = "";
       q.Filled = false;
      }
     }

     result.Aligned = CoversAllPositions(parse, n);
     string numNote = NumberNote(result.Slots);
     result.Message = "已自动勾选 " + result.Filled + "/" + result.Total + " 题"
       + (partsText.Length > 0 ? "（" + partsText + "）" : "")
       + (result.Missing.Count > 0 ? "；没填上：第 " + Join(result.Missing) + " 题" : "")
       + (numNote.Length > 0 ? "；" + numNote : "");
     return result;
    }
   } catch (Exception) { }
   string r = raw == null ? "" : raw;
   result.Message = "自动填写没成功：" + (r.Length > 120 ? r.Substring(0, 120) : r);
   return result;
  }

  static string At(object[] arr, int idx) {
   if (arr == null || idx < 0 || idx >= arr.Length || arr[idx] == null) return "";
   return Convert.ToString(arr[idx]);
  }

  static string Join(List<int> xs) {
   string s = "";
   for (int i = 0; i < xs.Count; i++) s += (i > 0 ? "," : "") + xs[i];
   return s;
  }

  // 页面显示题号如果不是 1..n（题号异常），只写日志说明；对位已经按 DOM 顺序，不靠它。
  static string NumberNote(List<QuizQuestion> slots) {
   bool abnormal = false;
   for (int i = 0; i < slots.Count; i++) {
    string shown = slots[i].DisplayNumber ?? "";
    if (shown != (i + 1).ToString()) { abnormal = true; break; }
   }
   if (!abnormal) return "";
   string s = "页面显示的题号不是 1.." + slots.Count + "（";
   for (int i = 0; i < slots.Count; i++) s += (i > 0 ? "," : "") + (slots[i].DisplayNumber.Length > 0 ? slots[i].DisplayNumber : "?");
   return s + "），已按从上到下的顺序 i+1 对齐";
  }

  static List<string> Split(string tokens) {
   List<string> list = new List<string>();
   if (string.IsNullOrEmpty(tokens)) return list;
   for (int i = 0; i < tokens.Length; i++) { string t = tokens.Substring(i, 1); if (!list.Contains(t)) list.Add(t); }
   return list;
  }

  // 6.5.0：按 DOM 顺序 i+1 读写。opts[i] / sel[i] / missing（题号=slot）/ nums[i] / jmaps[i] 全用同一套序号。
  // sel 是点击后 input:checked 的真实回读（没有 input 的题才退回 clicked 结果）；filled 只在回读与应选一致时 +1。
  static string FillJs(Dictionary<int, string> map) {
   StringBuilder sb = new StringBuilder();
   sb.Append("(function(map){");
   sb.Append("var __ds=[];(function(){var q=[document];while(q.length){var d=q.shift();if(!d||__ds.indexOf(d)>=0)continue;__ds.push(d);try{var f=d.querySelectorAll('iframe');for(var i=0;i<f.length;i++){try{var c=f[i].contentDocument;if(c&&c.documentElement)q.push(c);}catch(e){}}}catch(e){}}})();");
   sb.Append("var quiz=null;for(var i=0;i<__ds.length;i++){try{if(__ds[i].querySelectorAll('.TiMu').length>0){quiz=__ds[i];break;}}catch(e){}}");
   sb.Append("if(!quiz)return '{\"error\":\"NOQUIZ\"}';");
   sb.Append("function checkedTokens(ms){var out=[];for(var j=0;j<ms.length;j++){var m=ms[j];if(m.inp&&m.inp.checked){var t=m.letter||m.jt||'?';if(out.indexOf(t)<0)out.push(t);}}return out.join('');}");
   sb.Append("var qs=quiz.querySelectorAll('.TiMu');var filled=0;var chk=0;var parts=[];var missing=[];var opts=[];var sel=[];var nums=[];var jmaps=[];");
   sb.Append("for(var i=0;i<qs.length;i++){");
   sb.Append("var slot=i+1;");
   sb.Append("var numEl=qs[i].querySelector('.Zy_TItle > i.fl');var shown=numEl?String(numEl.innerText||numEl.textContent||'').replace(/[^0-9]/g,'').slice(0,4):'';nums[i]=shown;");
   sb.Append("var lis=qs[i].querySelectorAll('li');var metas=[];var ol=[];var jm=[];");
   sb.Append("for(var j=0;j<lis.length;j++){");
   sb.Append("var li=lis[j];var inp=li.querySelector('input');var key=inp?String(inp.value||'').trim().toUpperCase():'';var al=String(li.getAttribute('aria-label')||'');var raw=String(li.innerText||'')+' '+al;var body=raw.replace(/\\s+/g,'');");
   sb.Append("var letter='';if(/^[A-F]$/.test(key))letter=key;else if(/^[A-F]/.test(al))letter=al.charAt(0).toUpperCase();else if(/^[A-F]/.test(body))letter=body.charAt(0);else{var mm=body.match(/[A-F][\\.、:：\\)]/);if(mm)letter=mm[0].charAt(0);}");
   sb.Append("var textOnly=body.replace(/^[A-F][\\.、:：\\)）]?/,'');var jt=/^(对|正确|√|是)/.test(textOnly)?'对':(/^(错|错误|×|否)/.test(textOnly)?'错':'');");
   sb.Append("if(letter&&ol.indexOf(letter)<0)ol.push(letter);if(letter&&jt)jm.push(letter+'='+jt);metas.push({li:li,inp:inp,letter:letter,jt:jt});");
   sb.Append("}");
   sb.Append("opts[i]=ol.join('');jmaps[i]=jm.join(';');");
   sb.Append("var one=qs[i].querySelector('input[type=radio]')!=null;var hadInp=qs[i].querySelector('input')!=null;var want=String(map[String(slot)]||'').toUpperCase();");
   sb.Append("if(!want){missing.push(slot);sel[i]=checkedTokens(metas);continue;}");
   sb.Append("var wl=want.replace(/[^A-F]/g,'');var wd=want.indexOf('对')>=0?1:(want.indexOf('错')>=0?2:0);var picked=[];");
   sb.Append("for(var j=0;j<metas.length;j++){var m=metas[j];var match=false;if(m.letter&&wl.indexOf(m.letter)>=0)match=true;if(!match&&wd===1&&m.jt==='对')match=true;if(!match&&wd===2&&m.jt==='错')match=true;");
   sb.Append("if(match){if(!(m.inp&&m.inp.checked)){try{if(m.inp){m.inp.click();}else{var lab=m.li.querySelector('label');if(lab){lab.click();}else{m.li.click();}}}catch(e){}}picked.push(m.letter||m.jt);if(one)break;}}");
   sb.Append("if(hadInp&&!one){for(var j=0;j<metas.length;j++){var m2=metas[j];if(m2.inp&&m2.inp.checked&&picked.indexOf(m2.letter||m2.jt)<0){try{m2.inp.click();}catch(e){}}}}");
   sb.Append("var rb=checkedTokens(metas);sel[i]=hadInp?rb:picked.join('');var qok=false;for(var j=0;j<metas.length;j++){if(metas[j].inp&&metas[j].inp.checked)qok=true;}if(qok)chk++;");
   sb.Append("var need=wd>0?1:wl.length;var ok=false;if(picked.length>0&&(hadInp?qok:true)){ok=true;if(picked.length<need)ok=false;if(ok&&hadInp){for(var j=0;j<picked.length;j++){if(rb.indexOf(picked[j])<0){ok=false;break;}}if(ok){if(one){if(rb.length!==1)ok=false;}else{for(var j=0;j<rb.length;j++){if(picked.indexOf(rb.charAt(j))<0){ok=false;break;}}}}}}");
   sb.Append("if(ok){filled++;parts.push(slot+':'+(hadInp?rb:picked.join('')));}else missing.push(slot);}");
   sb.Append("return JSON.stringify({n:qs.length,filled:filled,parts:parts,missing:missing,chk:chk,opts:opts,sel:sel,nums:nums,jmaps:jmaps});");
   sb.Append("})(");
   sb.Append(MapJson(map));
   sb.Append(")");
   return sb.ToString();
  }

  static string MapJson(Dictionary<int, string> map) {
   var sb = new StringBuilder("{");
   foreach (var kv in map) {
    if (sb.Length > 1) sb.Append(',');
    sb.Append('"').Append(kv.Key).Append("\":\"").Append((kv.Value ?? "").Replace("\\", "").Replace("\"", "").Replace("\r", "").Replace("\n", "")).Append('"');
   }
   return sb.Append('}').ToString();
  }
 }
}
