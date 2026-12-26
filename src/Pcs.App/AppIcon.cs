using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Pcs {
 // 6.5.9 应用图标。
 // pcs.ico 由 tools\Build.ps1 用 /win32icon 写进 exe（资源管理器/任务栏从 exe 取图），
 // 同时用 /resource 编成程序集资源 Pcs.App.pcs.ico，窗体不依赖磁盘文件。
 // 句柄创建后按系统图标尺寸分别给 ICON_SMALL / ICON_BIG：标题栏用 16(24)px 的独立优化帧，
 // 大图标（Alt+Tab）用 32(48)px，而不是让 Windows 拿一个尺寸去缩。
 internal static class AppIcon {
  public const string ResourceName = "Pcs.App.pcs.ico";
  const int WM_SETICON = 0x0080;
  const int ICON_SMALL = 0;
  const int ICON_BIG = 1;

  [DllImport("user32.dll", CharSet = CharSet.Auto)]
  static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

  static byte[] bytes;
  static bool tried;
  static Icon smallIco, bigIco;   // 静态保活：HICON 随 Icon 对象释放，窗口还要用

  static byte[] Bytes() {
   if (tried) return bytes;
   tried = true;
   try {
    using (Stream s = typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName)) {
     if (s == null) return null;
     using (var ms = new MemoryStream()) {
      byte[] buf = new byte[16384];
      int n;
      while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
      bytes = ms.ToArray();
     }
    }
   } catch (Exception) { bytes = null; }
   return bytes;
  }

  static Icon FromIco(int size) {
   byte[] b = Bytes();
   if (b == null) return null;
   try { return new Icon(new MemoryStream(b), size, size); } catch (Exception) { return null; }
  }

  // 在 MainForm 构造里调一次：显式设 Icon 属性，并在句柄建好后按尺寸设 small / big。
  public static void Apply(Form form) {
   if (form == null) return;
   try {
    Icon ico = FromIco(32);
    if (ico == null) {
     try { ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
    }
    if (ico != null) form.Icon = ico;
   } catch (Exception) { }
   form.HandleCreated += delegate { SetNative(form); };
   if (form.IsHandleCreated) SetNative(form);
  }

  static void SetNative(Form form) {
   try {
    if (form == null || !form.IsHandleCreated) return;
    Icon small = FromIco(SystemInformation.SmallIconSize.Width);
    Icon big = FromIco(SystemInformation.IconSize.Width);
    if (small != null) { smallIco = small; SendMessage(form.Handle, WM_SETICON, new IntPtr(ICON_SMALL), small.Handle); }
    if (big != null) { bigIco = big; SendMessage(form.Handle, WM_SETICON, new IntPtr(ICON_BIG), big.Handle); }
   } catch (Exception) { }
  }
 }
}
