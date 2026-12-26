using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace CoursePilot.Course {
 public sealed class VideoSample {
  public bool HasVideo; public double Time; public double Duration;
  public bool Paused; public bool Ended; public int ReadyState;
  public string Error = "";
  public override string ToString() { return (HasVideo ? Time.ToString("0.0") + "/" + Duration.ToString("0.0") : "无视频") + (Paused ? " 暂停" : "") + (Ended ? " 结束" : ""); }
 }

 public interface IVideoProbe { VideoSample Sample(); }

 public sealed class FakeVideoProbe : IVideoProbe {
  public VideoSample Current = new VideoSample();
  public int Calls;
  public VideoSample Sample() { Calls++; return Current; }
 }

 // 通过 CDP 只读读取 video 状态（REQ-024）；解析失败不抛，转为 HasVideo=false + Error
 public sealed class CdpVideoProbe : IVideoProbe {
  public const string Script = "(function(){var v=document.querySelectorAll('video');if(!v||v.length===0)return '[]';var a=[];for(var i=0;i<v.length;i++){a.push({t:v[i].currentTime,d:v[i].duration,p:v[i].paused,e:v[i].ended,r:v[i].readyState})}return JSON.stringify(a)})()";
  readonly Func<string, string> evaluate;
  public CdpVideoProbe(Func<string, string> evaluator) { evaluate = evaluator; }
  public CdpVideoProbe() : this(delegate(string js) { return BrowserHost.Current.EvalText(js); }) { }

  public VideoSample Sample() {
   var sample = new VideoSample();
   try {
    string json = evaluate(Script);
    var list = Parse(json);
    if (list.Count == 0) { sample.HasVideo = false; return sample; }
    var first = list[0];
    sample.HasVideo = true;
    sample.Time = Number(first, "t"); sample.Duration = Number(first, "d");
    sample.Paused = Flag(first, "p"); sample.Ended = Flag(first, "e");
    sample.ReadyState = (int)Number(first, "r");
    return sample;
   } catch (Exception ex) {
    sample.HasVideo = false; sample.Error = ex.Message;
    return sample;
   }
  }

  static List<Dictionary<string, object>> Parse(string json) {
   var result = new List<Dictionary<string, object>>();
   if (string.IsNullOrEmpty(json) || json.Trim() == "[]") return result;
   var ser = new JavaScriptSerializer();
   var raw = ser.DeserializeObject(json) as object[];
   if (raw == null) return result;
   foreach (var item in raw) { var d = item as Dictionary<string, object>; if (d != null) result.Add(d); }
   return result;
  }
  static double Number(Dictionary<string, object> d, string key) {
   object v; if (!d.TryGetValue(key, out v) || v == null) return 0;
   try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch (Exception) { return 0; }
  }
  static bool Flag(Dictionary<string, object> d, string key) {
   object v; if (!d.TryGetValue(key, out v) || v == null) return false;
   if (v is bool) return (bool)v;
   return string.Equals(Convert.ToString(v), "true", StringComparison.OrdinalIgnoreCase);
  }
 }
}