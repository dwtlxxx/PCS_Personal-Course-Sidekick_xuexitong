using System;
using System.Drawing;

namespace CoursePilot {
 // 宿主能力抽象：Core 不引用 WinForms / WPF 控件类型。
 // Shell（或测试宿主）在启动时注册实现；未注册时给出明确的中文可执行提示。
 public interface IClipboard {
  bool ContainsText();
  string GetText();
  bool ContainsImage();
  Image GetImage();
  void SetText(string text);
  void SetImage(Image image);
  void Restore(string text, Image image);
  void Clear();
 }

 public static class ClipboardHost {
  public static IClipboard Current;
  public static IClipboard Require() {
   if (Current == null) throw new InvalidOperationException("剪贴板不可用：宿主程序尚未注册 IClipboard 实现（网页答题需要剪贴板）。");
   return Current;
  }
 }

 // UI 线程派发抽象（Core 只发布事件，不假设具体 UI 框架）。
 public interface IDispatcher {
  void Post(Action action);
 }
}