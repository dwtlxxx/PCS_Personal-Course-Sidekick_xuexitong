using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace CoursePilot.Storage {
 // 任务包：.csp-task = zip{ recipe.xml + assets/N.png }
 // 兼容：recipe.xml 的 CSP.RECIPE.2；以及 v1.1.0 的 task.ini（.coursepack）
 public static class RecipePackage {
  public const int MaxEntries = 605;
  public const long MaxEntryBytes = 15L * 1024 * 1024;
  public const long MaxTotalBytes = 50L * 1024 * 1024;
  public const long MaxPackageBytes = 30L * 1024 * 1024;

  public static void Save(TaskProfile p, string path) {
   if (string.IsNullOrEmpty(path)) throw new ArgumentException("任务包路径不能为空。");
   var assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
   Func<string, string> map = delegate(string x) {
    if (string.IsNullOrEmpty(x)) return "";
    if (!File.Exists(x)) throw new FileNotFoundException("模板图片不存在，请重新示范该步骤。", x);
    string value;
    if (!assets.TryGetValue(x, out value)) { value = "assets/" + assets.Count.ToString() + ".png"; assets[x] = value; }
    return value;
   };
   var doc = RecipeCodec.FromProfile(p, map);
   var xml = RecipeCodec.ToXml(doc).ToString(SaveOptions.None);
   Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
   string tmp = path + ".tmp";
   if (File.Exists(tmp)) File.Delete(tmp);
   using (var f = new FileStream(tmp, FileMode.CreateNew))
   using (var zip = new ZipArchive(f, ZipArchiveMode.Create)) {
    var e = zip.CreateEntry("recipe.xml", CompressionLevel.Optimal);
    using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(xml);
    foreach (var a in assets) {
     var item = zip.CreateEntry(a.Value, CompressionLevel.Optimal);
     using (var src = File.OpenRead(a.Key)) using (var dst = item.Open()) src.CopyTo(dst);
    }
   }
   if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
  }

  public static TaskProfile Load(string path) {
   if (!File.Exists(path)) throw new FileNotFoundException("任务包不存在。", path);
   if (new FileInfo(path).Length > MaxPackageBytes) throw new InvalidDataException("任务包大于 30 MB，请缩小模板图片后重新导出。");
   string dest = Path.Combine(Store.Data, "task-temp", "csp-task-" + Guid.NewGuid().ToString("N"));
   Directory.CreateDirectory(dest);
   string recipePath = null; string legacyIni = null;
   long total = 0;
   using (var zip = ZipFile.OpenRead(path)) {
    if (zip.Entries.Count > MaxEntries) throw new InvalidDataException("任务包文件数量超出限制。");
    foreach (var e in zip.Entries) {
     string n = e.FullName.Replace('\\', '/');
     if (n.EndsWith("/")) continue;
     bool isRecipe = n == "recipe.xml";
     bool isLegacy = n == "task.ini";
     bool isAsset = n.StartsWith("assets/") && n.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
     if (!isRecipe && !isLegacy && !isAsset) throw new InvalidDataException("任务包包含不支持的文件（" + n + "），仅接受 recipe.xml、task.ini 与 PNG 模板。");
     if (e.Length > MaxEntryBytes) throw new InvalidDataException("任务包内单个文件过大。");
     total += e.Length;
     if (total > MaxTotalBytes) throw new InvalidDataException("任务包解压后过大。");
     string full = Path.GetFullPath(Path.Combine(dest, n));
     if (!full.StartsWith(dest + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("任务包包含越界路径，已拒绝导入。");
     Directory.CreateDirectory(Path.GetDirectoryName(full));
     using (var src = e.Open()) using (var dst = new FileStream(full, FileMode.CreateNew)) {
      byte[] buf = new byte[8192]; long written = 0; int read;
      while ((read = src.Read(buf, 0, buf.Length)) > 0) { written += read; if (written > e.Length) throw new InvalidDataException("压缩数据大小异常。"); dst.Write(buf, 0, read); }
     }
     if (isRecipe) recipePath = full;
     if (isLegacy) legacyIni = full;
    }
   }
   Func<string, string> assetPath = delegate(string rel) {
    if (string.IsNullOrEmpty(rel)) return "";
    string full = Path.GetFullPath(Path.Combine(dest, rel.Replace('/', Path.DirectorySeparatorChar)));
    if (!full.StartsWith(dest + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) throw new InvalidDataException("任务包引用的模板文件缺失：" + rel);
    return full;
   };
   if (recipePath != null) {
    string xml = File.ReadAllText(recipePath, Encoding.UTF8);
    var doc = RecipeCodec.FromXml(xml);
    var profile = RecipeCodec.ToProfile(doc, assetPath);
    profile.Calibrated = false;
    return profile;
   }
   if (legacyIni != null) {
    var profile = Store.LoadProfile(legacyIni, assetPath);
    profile.Calibrated = false;
    return profile;
   }
   throw new InvalidDataException("任务包内没有 recipe.xml 或 task.ini。");
  }

  // v1.1.0 的 data\tasks.ini + task-N.ini 迁移；绝对路径在缺失时降级为工程内 assets 查找
  public static List<TaskProfile> LoadLegacyFolder(string dataDir, List<string> warnings) {
   var result = new List<TaskProfile>();
   string index = Path.Combine(dataDir, "tasks.ini");
   int count = Store.Num(Store.Read(index), "count", 0);
   string assetsRoot = Path.GetFullPath(Path.Combine(dataDir, "..", "assets"));
   for (int i = 0; i < Math.Min(count, 100); i++) {
    string ini = Path.Combine(dataDir, "task-" + i.ToString() + ".ini");
    if (!File.Exists(ini)) { if (warnings != null) warnings.Add("缺少任务文件：" + Path.GetFileName(ini)); continue; }
    TaskProfile profile = Store.LoadProfile(ini, delegate(string x) { return NormalizeAsset(x, assetsRoot, warnings); });
    profile.Calibrated = false;
    if (string.IsNullOrEmpty(profile.Id)) profile.Id = "legacy-" + i.ToString();
    result.Add(profile);
   }
   return result;
  }

  static string NormalizeAsset(string raw, string assetsRoot, List<string> warnings) {
   if (string.IsNullOrEmpty(raw)) return "";
   if (File.Exists(raw)) return raw;
   string name = Path.GetFileName(raw);
   string[] candidates = new string[] { Path.Combine(assetsRoot, name), Path.Combine(assetsRoot, "chaoxing", name), Path.Combine(assetsRoot, "demo", name) };
   foreach (var c in candidates) if (File.Exists(c)) return c;
   if (warnings != null) warnings.Add("模板缺失，已清空该步骤模板：" + raw);
   return "";
  }
 }
}