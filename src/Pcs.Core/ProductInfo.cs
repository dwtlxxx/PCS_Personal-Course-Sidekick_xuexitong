using System;
namespace CoursePilot {
 public static class ProductInfo {
  public const string Version = "6.6.2";
  public const string BuildDate = "1114";
  public const string Name = "PCS-" + Version;
  public static string Title(string platform) { return Name + "#" + BuildDate + "-" + (string.IsNullOrWhiteSpace(platform) ? "未选择平台" : platform); }
 }
}
