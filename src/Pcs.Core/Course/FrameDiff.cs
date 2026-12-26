using System;
using System.Collections.Generic;
using System.Drawing;

namespace CoursePilot.Course {
 // 灰度缩略帧：帧差比较的载体（320×180）
 public sealed class GrayFrame {
  public readonly int Width; public readonly int Height;
  public readonly byte[,] Pixels;
  public GrayFrame(int width, int height) { Width = width; Height = height; Pixels = new byte[width, height]; }
  public static GrayFrame From(Bitmap source, int width, int height) {
   if (source == null) throw new ArgumentNullException("source");
   var frame = new GrayFrame(width, height);
   using (var tmp = new Bitmap(width, height)) {
    using (var g = Graphics.FromImage(tmp)) {
     g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
     g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
     g.DrawImage(source, new Rectangle(0, 0, width, height));
    }
    for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) {
     Color c = tmp.GetPixel(x, y);
     frame.Pixels[x, y] = (byte)((c.R * 30 + c.G * 59 + c.B * 11) / 100);
    }
   }
   return frame;
  }
 }

 // 帧差能量：判「画面在动 / 静止」，不依赖任何图标（REQ-024）
 public static class FrameDiff {
  public const int ScaleWidth = 320;
  public const int ScaleHeight = 180;
  public const double PlayingThreshold = 2.5;
  public const double StaticThreshold = 1.0;

  public static GrayFrame Snapshot(Bitmap image) { return GrayFrame.From(image, ScaleWidth, ScaleHeight); }

  // 只统计指定行带（0..1 归一化）内的变化：用于区分「视频在动」与「页面真的换了」
  public static double RegionEnergy(Bitmap before, Bitmap after, double topRatio, double bottomRatio) {
   if (before == null) throw new ArgumentNullException("before");
   if (after == null) throw new ArgumentNullException("after");
   if (before.Size != after.Size) throw new InvalidOperationException("两张截图的尺寸不一致，无法比较。");
   return RegionEnergy(Snapshot(before), Snapshot(after), topRatio, bottomRatio);
  }

  public static double RegionEnergy(GrayFrame before, GrayFrame after, double topRatio, double bottomRatio) {
   if (before == null) throw new ArgumentNullException("before");
   if (after == null) throw new ArgumentNullException("after");
   int top = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, topRatio)) * before.Height);
   int bottom = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, bottomRatio)) * before.Height);
   if (bottom <= top) return 0.0;
   double total = 0; int count = 0;
   for (int y = top; y < bottom; y++) for (int x = 0; x < before.Width; x++) {
    total += Math.Abs(before.Pixels[x, y] - after.Pixels[x, y]);
    count++;
   }
   return count == 0 ? 0.0 : total / count;
  }

  public static double Energy(Bitmap before, Bitmap after) {
   if (before == null) throw new ArgumentNullException("before");
   if (after == null) throw new ArgumentNullException("after");
   if (before.Size != after.Size) throw new InvalidOperationException("两张截图的尺寸不一致，无法比较（" + before.Size + " vs " + after.Size + "）。");
   return Energy(Snapshot(before), Snapshot(after));
  }

  public static double Energy(GrayFrame before, GrayFrame after) {
   if (before == null) throw new ArgumentNullException("before");
   if (after == null) throw new ArgumentNullException("after");
   if (before.Width != after.Width || before.Height != after.Height) throw new InvalidOperationException("两帧尺寸不一致，无法比较。");
   int x0 = before.Width / 10, x1 = before.Width - x0;
   int y0 = before.Height / 10, y1 = before.Height - y0;
   long sum = 0; int count = 0;
   for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) { sum += Math.Abs(before.Pixels[x, y] - after.Pixels[x, y]); count++; }
   return count == 0 ? 0 : (double)sum / count;
  }

  public static bool IsPlaying(double energy) { return energy >= PlayingThreshold; }
  public static bool IsStatic(double energy) { return energy < StaticThreshold; }

  public static double Average(IList<double> values, int window) {
   if (values == null || values.Count == 0) return 0;
   if (window < 1) window = 1;
   int start = Math.Max(0, values.Count - window);
   double sum = 0; int n = 0;
   for (int i = start; i < values.Count; i++) { sum += values[i]; n++; }
   return n == 0 ? 0 : sum / n;
  }
 }
}