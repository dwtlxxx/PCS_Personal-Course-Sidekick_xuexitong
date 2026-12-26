using System;
using System.Text;

class AiErrorTests {
 static int passed, failed; static readonly StringBuilder report = new StringBuilder();
 static void Check(string name, Action test) { try { test(); passed++; W("PASS " + name); } catch (Exception ex) { failed++; W("FAIL " + name + ": " + ex.Message); } }
 static void W(string t) { Console.WriteLine(t); report.AppendLine(t); }
 static void Assert(bool ok, string msg) { if (!ok) throw new Exception(msg); }

 [STAThread] static int Main(string[] args) {
  W("AI error mapping verification " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

  Check("error body message is surfaced", delegate {
   string msg = CoursePilot.AiService.ExtractErrorMessage("{\"error\":{\"message\":\"model not found: gpt-x\",\"type\":\"invalid_request_error\"}}");
   Assert(msg.Contains("model not found"), msg);
  });

  Check("error body non-json falls back to text", delegate {
   string msg = CoursePilot.AiService.ExtractErrorMessage("upstream connect error or disconnect/reset before headers");
   Assert(msg.Contains("upstream"), msg);
  });

  Check("error body is truncated", delegate {
   string msg = CoursePilot.AiService.ExtractErrorMessage(new string('x', 500));
   Assert(msg.Length <= 202, "len " + msg.Length);
  });

  Check("empty json yields empty detail", delegate {
   string msg = CoursePilot.AiService.ExtractErrorMessage("{}");
   Assert(msg == "", "empty json should yield empty, got " + msg);
  });

  Check("secret is redacted from error detail", delegate {
   string msg = CoursePilot.AiService.ExtractErrorMessage("{\"error\":{\"message\":\"SECRET-TEST-KEY leaked by remote\"}}", "SECRET-TEST-KEY");
   Assert(!msg.Contains("SECRET"), msg);
   Assert(msg.Contains("leaked"), msg);
  });

  Check("sk- and bearer tokens are redacted", delegate {
   string msg = CoursePilot.AiService.ExtractErrorMessage("bad key sk-abcdef123456 and header Bearer abcdef123456");
   Assert(!msg.Contains("sk-abcdef123456"), msg);
   Assert(msg.Contains("[已隐藏]"), msg);
  });

  W("RESULT: " + passed + " passed, " + failed + " failed.");
  return failed == 0 ? 0 : 1;
 }
}