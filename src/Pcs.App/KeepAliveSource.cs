using System;
using System.Diagnostics;
using System.IO;

namespace Pcs {
 // 6.0.0：用户给的保活源代码（学习通自动播放 + 自动下一节脚本）。放在软件目录的 保活代码\ 里，用户可自行修改。
 public static class KeepAliveSource {
  public const string FileName = "chaoxing-v3-auto-next_v3.7-safe.user.js";

  public static string PathOf {
   get {
    string baseDir = AppDomain.CurrentDomain.BaseDirectory;
    string p = Path.Combine(baseDir, "保活代码", FileName);
    if (File.Exists(p)) return p;
    string up = Path.GetFullPath(Path.Combine(baseDir, "..\\..\\distfiles", "保活代码", FileName));
    if (File.Exists(up)) return up;
    return p;
   }
  }

  public static void Open() {
   string p = PathOf;
   if (!File.Exists(p)) throw new FileNotFoundException("没找到保活代码文件：" + p);
   Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
  }
 }
}
