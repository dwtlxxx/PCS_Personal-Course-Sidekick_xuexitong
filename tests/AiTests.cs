using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CoursePilot {
 public static class AiTests {
  static int passed;
  static void Check(bool value,string name) { if(!value)throw new Exception("FAILED: "+name);passed++;Console.WriteLine("PASS "+name); }
  static void Fails(Action action,Type kind,string name) {try{action();}catch(Exception ex){Check(kind.IsInstanceOfType(ex),name+" ("+ex.GetType().Name+")");return;}throw new Exception("FAILED expected failure: "+name);}
  const string Valid="{\"question\":\"2+2?\",\"answer\":\"B\",\"explanation\":\"计算为4\",\"confidence\":0.91,\"points\":[{\"label\":\"B\",\"x\":100,\"y\":500,\"text\":\"\"}]}";
  static string Envelope(string answer) {return new JavaScriptSerializer().Serialize(new {choices=new[]{new {finish_reason="stop",message=new {content=answer}}}});}
  static AiSettings Settings() {return new AiSettings {Endpoint="https://offline.example/v1",Model="offline-vision",ApiKey="SECRET-TEST-KEY",TimeoutSeconds=10};}
  [STAThread] public static int Main() {
   try { Run();Console.WriteLine("AI TESTS: "+passed+" passed; no external service or desktop input used.");return 0; }
   catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
  }
  static void Run() {
   AiAnswer a=AiService.Parse(Valid);Check(a.Points.Count==1&&a.Points[0].X==100&&a.Confidence==0.91,"strict valid coordinates and confidence");
   Check(AiService.Parse("说明\n```json\n"+Valid+"\n```\n").Answer=="B","fenced JSON");
   Check(AiService.Parse("{\"answer\":\"B\"}").Confidence==0,"missing confidence is zero");
   Fails(delegate{AiService.Parse(Valid.Replace("\"x\":100","\"x\":1001"));},typeof(InvalidDataException),"out of bounds rejected");
   Fails(delegate{AiService.Parse(Valid.Replace("\"x\":100","\"x\":100.5"));},typeof(InvalidDataException),"fractional coordinate rejected");
   Fails(delegate{AiService.Parse(Valid.Replace("\"x\":100,",""));},typeof(InvalidDataException),"missing coordinate rejected");
   Fails(delegate{AiService.Parse(Valid.Replace("\"x\":100","\"x\":\"100\""));},typeof(InvalidDataException),"string coordinate rejected");
   Fails(delegate{AiService.Parse(Valid.Replace("0.91","91"));},typeof(InvalidDataException),"percentage confidence rejected");
   Fails(delegate{AiService.Parse(Valid.Replace("0.91","\"0.91\""));},typeof(InvalidDataException),"string confidence rejected");
   Fails(delegate{AiService.Parse("{\"points\":[]}");},typeof(InvalidDataException),"missing answer rejected");
   Fails(delegate{AiService.Parse("```json\n"+Valid);},typeof(InvalidDataException),"incomplete fence rejected");
   Fails(delegate{AiService.Parse(new string('x',AiService.MaxResponseBytes+1));},typeof(InvalidDataException),"parser length limit");
   using(var image=new Bitmap(20,10)) {
    string payload="",url="",authorization="";
    AiService.HandlerFactory=delegate {return new StubHandler(delegate(HttpRequestMessage req,CancellationToken t) {payload=req.Content.ReadAsStringAsync().Result;url=req.RequestUri.AbsoluteUri;authorization=req.Headers.Authorization.ToString();return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {Content=new StringContent(Envelope(Valid))});});};
    Check(AiService.Ask(image,Settings(),CancellationToken.None).Answer=="B","API envelope parsed");
    Check(url=="https://offline.example/v1/chat/completions"&&authorization=="Bearer SECRET-TEST-KEY"&&payload.Contains("data:image/png;base64,")&&payload.Contains("\"stream\":false"),"request has image, auth, normalized endpoint and non-stream mode");
    var root=new JavaScriptSerializer().DeserializeObject(payload) as Dictionary<string,object>;var messages=(object[])root["messages"];var content=(object[])((Dictionary<string,object>)messages[0])["content"];var imageUrl=(string)((Dictionary<string,object>)((Dictionary<string,object>)content[1])["image_url"])["url"];
    using(var bytes=new MemoryStream(Convert.FromBase64String(imageUrl.Substring(imageUrl.IndexOf(',')+1))))using(var roundtrip=new Bitmap(bytes))Check(roundtrip.Size==image.Size,"screenshot bytes preserve image dimensions");
    // 6.5.6：DeepSeek 深度思考 thinking:{type:"enabled"} —— 只对官方 api.deepseek.com 加；其它 host 即使 model 含 deepseek 也不加（避免 400）
    Check(AiService.IsDeepSeekRequest(new Uri("https://api.deepseek.com/v1/chat/completions"),"offline-vision"),"official DeepSeek host is detected as DeepSeek request");
    Check(AiService.IsDeepSeekRequest(new Uri("https://api.deepseek.com/v1/chat/completions"),"deepseek-v4-flash-vision-exp"),"official DeepSeek host is detected regardless of model");
    Check(!AiService.IsDeepSeekRequest(new Uri("https://offline.example/v1/chat/completions"),"deepseek-v4-flash-vision-exp"),"DeepSeek model on custom endpoint is not a DeepSeek request");
    Check(!AiService.IsDeepSeekRequest(new Uri("https://openrouter.ai/api/v1/chat/completions"),"deepseek/deepseek-chat-v3"),"OpenRouter DeepSeek model is not a DeepSeek request");
    Check(!AiService.IsDeepSeekRequest(new Uri("https://api-inference.modelscope.cn/v1/chat/completions"),"deepseek-ai/DeepSeek-VL2"),"ModelScope DeepSeek model is not a DeepSeek request");
    Check(!AiService.IsDeepSeekRequest(new Uri("https://api.deepseek.com.evil.example/v1/chat/completions"),"deepseek"),"DeepSeek lookalike host is not a DeepSeek request");
    Check(!AiService.IsDeepSeekRequest(new Uri("https://my-deepseek-proxy.example/v1/chat/completions"),"deepseek"),"deepseek substring host is not a DeepSeek request");
    Check(!AiService.IsDeepSeekRequest(new Uri("https://open.bigmodel.cn/api/paas/v4/chat/completions"),"glm-4.6v-flash"),"GLM request is not DeepSeek");
    Check(!AiService.IsDeepSeekRequest(null,"deepseek"),"null endpoint is not DeepSeek");
    Check(!payload.Contains("\"thinking\""),"non-DeepSeek request must not send thinking parameter");
    string dsPayload="";
    var ds=Settings(); ds.Endpoint="https://api.deepseek.com/v1";
    AiService.HandlerFactory=delegate{return new StubHandler(delegate(HttpRequestMessage req,CancellationToken t){dsPayload=req.Content.ReadAsStringAsync().Result;return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Envelope(Valid))});});};
    Check(AiService.Ask(image,ds,CancellationToken.None).Answer=="B","DeepSeek API request still parses answer");
    var dsRoot=new JavaScriptSerializer().DeserializeObject(dsPayload) as Dictionary<string,object>;
    var dsThink=dsRoot!=null&&dsRoot.ContainsKey("thinking")?dsRoot["thinking"] as Dictionary<string,object>:null;
    Check(dsThink!=null&&Convert.ToString(dsThink["type"])=="enabled"&&Convert.ToString(dsRoot["model"])=="offline-vision","DeepSeek API sends thinking enabled and keeps the vision model");
    string dsModelPayload="";
    var dsm=Settings(); dsm.Model="deepseek-v4-flash-vision-exp";
    AiService.HandlerFactory=delegate{return new StubHandler(delegate(HttpRequestMessage req,CancellationToken t){dsModelPayload=req.Content.ReadAsStringAsync().Result;return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Envelope(Valid))});});};
    Check(AiService.Ask(image,dsm,CancellationToken.None).Answer=="B","DeepSeek model on custom endpoint still parses answer");
    Check(!dsModelPayload.Contains("\"thinking\""),"DeepSeek model on custom endpoint must NOT send thinking parameter");
    string orPayload="";
    var or=Settings(); or.Endpoint="https://openrouter.ai/api/v1"; or.Model="deepseek/deepseek-chat-v3";
    AiService.HandlerFactory=delegate{return new StubHandler(delegate(HttpRequestMessage req,CancellationToken t){orPayload=req.Content.ReadAsStringAsync().Result;return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Envelope(Valid))});});};
    Check(AiService.Ask(image,or,CancellationToken.None).Answer=="B"&&!orPayload.Contains("\"thinking\""),"OpenRouter DeepSeek model request parses answer without thinking parameter");
    // 6.5.0：视觉复核 / 图像识别填写用的自定义提示词通道：原样返回正文，不走答题 JSON 解析
    string visionPayload="";
    AiService.HandlerFactory=delegate{return new StubHandler(delegate(HttpRequestMessage req,CancellationToken t){visionPayload=req.Content.ReadAsStringAsync().Result;return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Envelope("1|B\n2|AC"))});});};
    string visionReply=AiService.AskText(image,Settings(),CancellationToken.None,"视觉复核：逐题回答当前已勾选的选项");
    Check(visionReply=="1|B\n2|AC","AskText returns raw model text without answer-JSON parsing");
    Check(visionPayload.Contains("视觉复核：逐题回答当前已勾选的选项")&&!visionPayload.Contains("question（题目摘要字符串）"),"AskText sends custom prompt, not the default answer prompt");
    Fails(delegate{AiService.AskText(image,Settings(),CancellationToken.None,"");},typeof(ArgumentException),"AskText rejects empty prompt");
    var webMode=new AiSettings {Mode="Web",WebWidth=1280,WebHeight=720};
    Fails(delegate{AiService.AskText(image,webMode,CancellationToken.None,"x");},typeof(InvalidOperationException),"AskText refuses Web mode (web channel uses WebQuizSession)");
    foreach(int status in new[]{400,401,403,404,413,429,500,302}) {
     int saved=status;AiService.HandlerFactory=delegate{return new StubHandler(delegate(HttpRequestMessage r,CancellationToken t){return Task.FromResult(new HttpResponseMessage((HttpStatusCode)saved){Content=new StringContent("SECRET-TEST-KEY leaked by remote")});});};
     try {AiService.Ask(image,Settings(),CancellationToken.None);throw new Exception("no failure");}catch(InvalidOperationException ex){Check(ex.Message.Contains("HTTP "+status)&&!ex.Message.Contains("SECRET"),"HTTP "+status+" is readable and does not echo secret/body");}
    }
    AiService.HandlerFactory=delegate{return new StubHandler(delegate(HttpRequestMessage r,CancellationToken t){return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(new byte[AiService.MaxResponseBytes+1])});});};
    Fails(delegate{AiService.Ask(image,Settings(),CancellationToken.None);},typeof(InvalidDataException),"response content length limit");
    AiService.HandlerFactory=delegate{return new StubHandler(delegate(HttpRequestMessage r,CancellationToken t){throw new HttpRequestException("SECRET-TEST-KEY");});};
    try{AiService.Ask(image,Settings(),CancellationToken.None);}catch(InvalidOperationException ex){Check(!ex.ToString().Contains("SECRET"),"transport failure redacts underlying secret");}
    var cancelled=new CancellationTokenSource();cancelled.Cancel();Fails(delegate{AiService.Ask(image,Settings(),cancelled.Token);},typeof(OperationCanceledException),"pre-request cancellation");cancelled.Dispose();
    AiService.HandlerFactory=delegate{return new StubHandler(async delegate(HttpRequestMessage r,CancellationToken t){await Task.Delay(30000,t);return new HttpResponseMessage(HttpStatusCode.OK);});};
    using(var mid=new CancellationTokenSource()) {mid.CancelAfter(50);Fails(delegate{AiService.Ask(image,Settings(),mid.Token);},typeof(OperationCanceledException),"in-flight cancellation");}
    var timeout=Settings();timeout.TimeoutSeconds=5;Fails(delegate{AiService.Ask(image,timeout,CancellationToken.None);},typeof(TimeoutException),"request timeout");
    var noTls=Settings();noTls.Endpoint="http://remote.example/v1";Fails(delegate{AiService.Ask(image,noTls,CancellationToken.None);},typeof(ArgumentException),"remote plaintext endpoint rejected");
    var spark=Settings();spark.Endpoint="https://spark-api-open.xf-yun.com/v1";spark.Model="lite";Fails(delegate{AiService.Ask(image,spark,CancellationToken.None);},typeof(ArgumentException),"Spark Lite rejected for image input");
    var web=new AiSettings {Mode="Web",WebWindowHandle=123,WebWidth=1280,WebHeight=720,WebInput=new Point(100,100),WebSend=new Point(200,200),WebCopy=new Point(300,300),WebWaitSeconds=3,TimeoutSeconds=9};
    FakeWeb fake=null;AiService.WebSessionFactory=delegate(IntPtr h,CancellationToken t){return fake=new FakeWeb();};
    a=AiService.Ask(image,web,CancellationToken.None);Check(a.Answer=="B"&&fake.Copies==2,"web rejects stale reply and accepts current nonce");Check(fake.Events[0]=="click"&&fake.Events[1]=="image"&&fake.Events[2]=="delay3000"&&fake.Events[3]=="text"&&fake.Disposed,"web image before prompt with upload wait and cleanup");
    AiService.WebSessionFactory=delegate(IntPtr h,CancellationToken t){return fake=new FakeWeb {OldOnly=true};};Fails(delegate{AiService.Ask(image,web,CancellationToken.None);},typeof(InvalidDataException),"web stale replies never accepted");Check(fake.Disposed,"web failure cleanup");
    AiService.WebSessionFactory=delegate(IntPtr h,CancellationToken t){return new FakeWeb {ActualSize=new Size(1400,800)};};Fails(delegate{AiService.Ask(image,web,CancellationToken.None);},typeof(InvalidOperationException),"web resize needs recalibration");
    AiService.WebSessionFactory=delegate(IntPtr h,CancellationToken t){return new FakeWeb {NoCopy=true};};Fails(delegate{AiService.Ask(image,web,CancellationToken.None);},typeof(TimeoutException),"web unchanged clipboard detected");
   }
  }
  sealed class StubHandler:HttpMessageHandler {readonly Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send;public StubHandler(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send){this.send=send;}protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){return send(request,token);} }
  sealed class FakeWeb:IAiWebSession {
   public bool OldOnly,NoCopy,Disposed; public int Copies; public Size ActualSize=new Size(1280,720);public List<string> Events=new List<string>();string clipboard="",nonce="";
   public Size Size {get{return ActualSize;}}
   public void Click(Point p){Events.Add("click");if(p==new Point(300,300)){Copies++;if(!NoCopy)clipboard=Valid.Replace("计算为4",Copies==1||OldOnly?"old reply":"计算为4 "+nonce);}}
   public void PasteImage(Bitmap image){Events.Add("image");}
   public void PasteText(string text){Events.Add("text");nonce=Regex.Match(text,"CP-[0-9a-f]{32}").Value;}
   public void SetClipboardText(string text){clipboard=text;}
   public string GetClipboardText(){return clipboard;}
   public void Delay(int ms){Events.Add("delay"+ms);}
   public void Dispose(){Disposed=true;}
  }
 }
}
