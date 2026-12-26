using System;
using System.Collections.Generic;
using System.Drawing;

namespace Pcs {
 // 5.2.0：找「灰色三角形」播放按钮（DOM 找不到时用）。只在视频区域内找。
 public static class PlayTriangle {
  static bool Grey(Color c) {
   int mx = Math.Max(c.R, Math.Max(c.G, c.B)), mn = Math.Min(c.R, Math.Min(c.G, c.B));
   return mx - mn <= 28 && c.R >= 55 && c.R <= 215;
  }

  public static bool Find(Bitmap shot, Rectangle area, out Point center) {
   center = Point.Empty;
   if (shot == null) return false;
   Rectangle r = Rectangle.Intersect(new Rectangle(0, 0, shot.Width, shot.Height), area);
   if (r.Width < 40 || r.Height < 40) r = new Rectangle(shot.Width / 4, shot.Height / 4, shot.Width / 2, shot.Height / 2);
   int w = r.Width, h = r.Height;
   var seen = new bool[w * h];
   int bestArea = 0; Rectangle best = Rectangle.Empty;
   for (int sy = 0; sy < h; sy++) for (int sx = 0; sx < w; sx++) {
    int idx = sy * w + sx;
    if (seen[idx]) continue;
    seen[idx] = true;
    if (!Grey(shot.GetPixel(r.X + sx, r.Y + sy))) continue;
    var q = new Queue<int>(); q.Enqueue(idx);
    int n = 0, minx = sx, maxx = sx, miny = sy, maxy = sy;
    var rows = new Dictionary<int, int>();
    while (q.Count > 0) {
     int cur = q.Dequeue(); int cy = cur / w, cx = cur % w;
     n++; if (cx < minx) minx = cx; if (cx > maxx) maxx = cx; if (cy < miny) miny = cy; if (cy > maxy) maxy = cy;
     int rc; rows.TryGetValue(cy, out rc); rows[cy] = rc + 1;
     for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) {
      int nx = cx + dx, ny = cy + dy;
      if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
      int ni = ny * w + nx; if (seen[ni]) continue;
      seen[ni] = true;
      if (Grey(shot.GetPixel(r.X + nx, r.Y + ny))) q.Enqueue(ni);
     }
    }
    int bw = maxx - minx + 1, bh = maxy - miny + 1;
    if (n < 60 || n > 30000) continue;
    if (bw < 12 || bh < 12 || bw > 320 || bh > 320) continue;
    double fill = (double)n / (bw * bh);
    if (fill < 0.22 || fill > 0.68) continue;
    // 向右（或左）指的三角形：最宽的一行在中间，上下两头收窄；面积约占外接框一半
    int maxRow = -1, maxW = 0;
    for (int i = 0; i < bh; i++) { int rc; rows.TryGetValue(miny + i, out rc); if (rc > maxW) { maxW = rc; maxRow = i; } }
    if (maxW < 8) continue;
    if (maxRow < bh / 4 || maxRow > bh - bh / 4) continue;
    int topRow, botRow; rows.TryGetValue(miny, out topRow); rows.TryGetValue(maxy, out botRow);
    if (topRow > maxW * 0.45 || botRow > maxW * 0.45) continue;
    if (n > bestArea) { bestArea = n; best = new Rectangle(minx, miny, bw, bh); }
   }
   if (bestArea < 60) return false;
   center = new Point(r.X + best.X + best.Width / 2, r.Y + best.Y + best.Height / 2);
   return true;
  }
 }
}
