using System.Text.RegularExpressions;

namespace Pcs {
 // 6.0.0：日志行改成自然的中文：少括号、少斜杠、少破折号、少箭头，数字前后不留空格。
 public static class HumanText {
  public static string Clean(string s) {
   if (string.IsNullOrEmpty(s)) return s;
   s = s.Replace(" → ", "，然后 ").Replace("→", "，");
   s = s.Replace("——", "，").Replace("—", "，").Replace("–", "，");
   s = s.Replace("（", "，").Replace("）", "");
   s = s.Replace(" / ", "、").Replace("/", "、");
   s = Regex.Replace(s, @"(\d) +", "$1");
   s = Regex.Replace(s, @" +(\d)", "$1");
   s = Regex.Replace(s, @" +", " ");
   s = s.Replace("，然后 ，", "，然后").Replace("，，", "，");
   return s.Trim();
  }
 }
}
