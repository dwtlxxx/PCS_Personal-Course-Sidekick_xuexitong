using System;
using System.Security.Cryptography;
using System.Text;
using CoursePilot;

namespace Pcs {
 // 下拉选项表：全部接到真实实现（Core 的 Interaction/Native/WebAnswerFlow），
 // 不再出现“摆了但没接线”的假选项，也不再把已有能力从界面上删掉。
 public static class Options {
  public static readonly string[] CaptureModes = new string[] {
   "浏览器内容（CDP，最稳）",
   "窗口截图（PrintWindow，可后台）",
   "屏幕截图（前台取色）"
  };
  public static readonly string[] InputModes = new string[] {
   "浏览器（CDP）",
   "系统输入（SendInput，前台）",
   "消息投递（PostMessage，后台）",
   "无障碍（UIA，按控件）"
  };
  public static readonly string[] KeepAliveModes = new string[] { "自动阶梯", "只调用 play()", "点播放按钮", "关闭" };
  public static readonly string[] FinishActions = new string[] {
   "停止并通知",
   "仅停止",
   "继续下一门（自动点下一门/下一章）"
  };
  public static readonly string[] AnswerChannels = new string[] {
   "API 直传（推荐）",
   "网页通道（自动填到网页对话框）"
  };
  public static readonly string[] Providers = new string[] { "DeepSeek", "智谱", "魔搭", "OpenRouter", "硅基流动", "自定义" };
  public static readonly string[] SaveModes = new string[] { "步骤 + 锚点图", "仅步骤", "步骤 + 整页截图" };
  public static readonly string[] LogLevels = new string[] { "普通", "详细" };
  public static readonly string[] UiScales = new string[] { "跟随系统", "100%", "125%", "150%", "175%", "200%" };
  public static float UiScaleFactor(string label) {
   if (label == "100%") return 1f;
   if (label == "125%") return 1.25f;
   if (label == "150%") return 1.5f;
   if (label == "175%") return 1.75f;
   if (label == "200%") return 2f;
   return 0f;
  }

  public static string ProviderEndpoint(string provider) {
   if (provider == "DeepSeek") return "https://api.deepseek.com/chat/completions";
   if (provider == "智谱") return "https://open.bigmodel.cn/api/paas/v4/chat/completions";
   if (provider == "魔搭") return "https://api-inference.modelscope.cn/v1/chat/completions";
   if (provider == "OpenRouter") return "https://openrouter.ai/api/v1/chat/completions";
   if (provider == "硅基流动") return "https://api.siliconflow.cn/v1/chat/completions";
   return "https://";
  }

  // 5.6.0：服务商默认模型（选服务商时若模型框为空就填这个，可改）
  public static string ProviderModel(string provider) {
   if (provider == "DeepSeek") return "deepseek-v4-flash-vision-exp";   // 官方多模态（2026-08 上线）
   if (provider == "智谱") return "glm-4.6v-flash";
   if (provider == "魔搭") return "Qwen/Qwen2.5-VL-32B-Instruct";
   return "";
  }

  // 下拉文字 ↔ Core 枚举
  public static CaptureMethod Capture(string mode) {
   if (!string.IsNullOrEmpty(mode) && mode.IndexOf("PrintWindow", StringComparison.OrdinalIgnoreCase) >= 0) return CaptureMethod.PrintWindow;
   if (!string.IsNullOrEmpty(mode) && mode.IndexOf("屏幕", StringComparison.OrdinalIgnoreCase) >= 0) return CaptureMethod.Screen;
   return CaptureMethod.BrowserCdp;
  }
  public static InputMethod Input(string mode) {
   if (string.IsNullOrEmpty(mode)) return InputMethod.BrowserCdp;
   if (mode.IndexOf("SendInput", StringComparison.OrdinalIgnoreCase) >= 0) return InputMethod.SendInput;
   if (mode.IndexOf("PostMessage", StringComparison.OrdinalIgnoreCase) >= 0) return InputMethod.PostMessage;
   if (mode.IndexOf("UIA", StringComparison.OrdinalIgnoreCase) >= 0) return InputMethod.UIAutomation;
   return InputMethod.BrowserCdp;
  }
  public static bool IsBrowserCapture(string mode) { return Capture(mode) == CaptureMethod.BrowserCdp; }
  public static bool IsBrowserInput(string mode) { return Input(mode) == InputMethod.BrowserCdp; }

  // 浏览器截图必须配浏览器点击；Windows 截图必须配 Windows 输入（Core 的 Interaction.Validate 同一规则）
  public static bool PairingOk(string captureMode, string inputMode) {
   return IsBrowserCapture(captureMode) == IsBrowserInput(inputMode);
  }
  public static string PairingText(string captureMode, string inputMode) {
   return PairingOk(captureMode, inputMode)
    ? "配对正确：截图/输入都是" + (IsBrowserCapture(captureMode) ? "浏览器 CDP" : "Windows 桌面")
    : "配对不一致：会整体偏移。浏览器截图要配浏览器输入；Windows 截图要配 SendInput/PostMessage/UIA。";
  }

  // 密钥用 DPAPI 加密后存本机；失败就只存内存，不落明文
  public static string Protect(string secret) {
   if (string.IsNullOrEmpty(secret)) return "";
   try {
    byte[] raw = Encoding.UTF8.GetBytes(secret);
    byte[] enc = ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser);
    return Convert.ToBase64String(enc);
   } catch (Exception) { return ""; }
  }
  public static string Unprotect(string stored) {
   if (string.IsNullOrEmpty(stored)) return "";
   try {
    byte[] raw = Convert.FromBase64String(stored);
    byte[] dec = ProtectedData.Unprotect(raw, null, DataProtectionScope.CurrentUser);
    return Encoding.UTF8.GetString(dec);
   } catch (Exception) { return ""; }
  }

  public static string IniPath { get { return System.IO.Path.Combine(Store.Data, "ui-options.ini"); } }
  public static string Read(string key, string fallback) {
   try { if (!System.IO.File.Exists(IniPath)) return fallback; var d = Store.Read(IniPath); return Store.Get(d, key, fallback); } catch (Exception) { return fallback; }
  }
  public static bool ReadBool(string key, bool fallback) {
   bool b; return bool.TryParse(Read(key, fallback ? "true" : "false"), out b) ? b : fallback;
  }
  public static int ReadInt(string key, int fallback) {
   int v; return int.TryParse(Read(key, fallback.ToString()), out v) ? v : fallback;
  }
  public static void Write(string key, string value) {
   try {
    var d = System.IO.File.Exists(IniPath) ? Store.Read(IniPath) : new System.Collections.Generic.Dictionary<string, string>();
    d[key] = value ?? "";
    var sb = new StringBuilder();
    foreach (var kv in d) sb.AppendLine(kv.Key + "=" + kv.Value);
    Store.Atomic(IniPath, sb.ToString());
   } catch (Exception) { }
  }
 }
}
