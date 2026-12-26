using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace CoursePilot.Answering {
 public sealed class PreparedImage {
  public byte[] Bytes; public string MediaType = "image/png"; public string DataUrl = "";
  public int Width; public int Height; public int OriginalWidth; public int OriginalHeight;
  public override string ToString() { return Width + "x" + Height + " " + MediaType + " " + (Bytes == null ? 0 : Bytes.Length) + "B"; }
 }

 // 图片预处理：长边压到 1600、PNG 优先、超限改 JPEG（REQ-004 的工程前提）
 public static class ImagePrep {
  public const int DefaultMaxLongEdge = 1600;
  public const long DefaultMaxBytes = 12L * 1024 * 1024;

  public static PreparedImage Prepare(Bitmap source) { return Prepare(source, DefaultMaxLongEdge, DefaultMaxBytes); }

  public static PreparedImage Prepare(Bitmap source, int maxLongEdge, long maxBytes) {
   if (source == null) throw new ArgumentNullException("source");
   if (maxLongEdge < 64) throw new ArgumentOutOfRangeException("maxLongEdge");
   var result = new PreparedImage();
   result.OriginalWidth = source.Width; result.OriginalHeight = source.Height;
   int longEdge = Math.Max(source.Width, source.Height);
   double scale = longEdge > maxLongEdge ? (double)maxLongEdge / longEdge : 1.0;
   int w = Math.Max(1, (int)Math.Round(source.Width * scale));
   int h = Math.Max(1, (int)Math.Round(source.Height * scale));
   result.Width = w; result.Height = h;
   using (var bmp = new Bitmap(w, h)) {
    using (var g = Graphics.FromImage(bmp)) {
     g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
     g.DrawImage(source, new Rectangle(0, 0, w, h));
    }
    byte[] png = Encode(bmp, ImageFormat.Png);
    if (png.Length <= maxBytes) { result.Bytes = png; result.MediaType = "image/png"; }
    else {
     byte[] jpg = EncodeJpeg(bmp, 85L);
     if (jpg.Length > maxBytes) throw new InvalidOperationException("题目图片过大（" + png.Length + " 字节），已尝试压缩仍超过上限。请缩小选区后重试。");
     result.Bytes = jpg; result.MediaType = "image/jpeg";
    }
   }
   result.DataUrl = "data:" + result.MediaType + ";base64," + Convert.ToBase64String(result.Bytes);
   return result;
  }

  static byte[] Encode(Bitmap bmp, ImageFormat format) {
   using (var ms = new MemoryStream()) { bmp.Save(ms, format); return ms.ToArray(); }
  }
  static byte[] EncodeJpeg(Bitmap bmp, long quality) {
   ImageCodecInfo codec = null;
   foreach (var c in ImageCodecInfo.GetImageEncoders()) if (c.FormatID == ImageFormat.Jpeg.Guid) { codec = c; break; }
   using (var parameters = new EncoderParameters(1)) {
    parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
    using (var ms = new MemoryStream()) { bmp.Save(ms, codec, parameters); return ms.ToArray(); }
   }
  }
 }
}