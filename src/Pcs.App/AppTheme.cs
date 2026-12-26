using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Pcs {
 // ============ 设计系统令牌（唯一来源） ============
 // 规则：
 //  1. 颜色/字号/间距/圆角只在这里定义，视图不得写死数值；
 //  2. 字体用磅（系统负责字形缩放），所有像素尺寸过 Px()（DPI/96），两者同比；
 //  3. 圆角 ≤6px、无阴影无渐变无动效（历史决策 DEC-037 / v1.1.2「取消装饰性圆角与动效」）。
 public static class AppTheme {
  public const string FontName = "Microsoft YaHei UI";
  public const string MonoName = "Consolas";

  // ---------- 颜色 ----------
  public static readonly Color Canvas = Color.FromArgb(0xF1, 0xF3, 0xF6);   // 页面底色（浅灰）
  public static readonly Color Surface = Color.White;                        // 卡片/导航面
  public static readonly Color SurfaceAlt = Color.FromArgb(0xF7, 0xF9, 0xFC); // 次级面（内嵌区/状态条）
  public static readonly Color Border = Color.FromArgb(0xE3, 0xE6, 0xE9);    // 卡片边框
  public static readonly Color Divider = Color.FromArgb(0xEE, 0xF0, 0xF2);   // 分隔线
  public static readonly Color BorderStrong = Color.FromArgb(0xD0, 0xD5, 0xDA); // 输入框边框

  public static readonly Color TextPrimary = Color.FromArgb(0x1F, 0x23, 0x28);
  public static readonly Color TextSecondary = Color.FromArgb(0x5B, 0x61, 0x69);
  public static readonly Color TextTertiary = Color.FromArgb(0x6B, 0x72, 0x80);   // 说明文字（对比度 ≥4.8:1）
  public static readonly Color TextDisabled = Color.FromArgb(0x8A, 0x90, 0x98);

  public static readonly Color Accent = Color.FromArgb(0x0B, 0x6B, 0xCB);       // 主色
  public static readonly Color AccentHover = Color.FromArgb(0x0A, 0x5E, 0xB4);
  public static readonly Color AccentSoft = Color.FromArgb(0xE8, 0xF1, 0xFC);   // 选中底
  public static readonly Color AccentText = Color.FromArgb(0x0A, 0x58, 0xA8);

  public static readonly Color Success = Color.FromArgb(0x1A, 0x7F, 0x37);
  public static readonly Color Warn = Color.FromArgb(0x9A, 0x67, 0x00);
  public static readonly Color Danger = Color.FromArgb(0xCF, 0x22, 0x2E);

  // 兼容旧调用名
  public static readonly Color Bg = Surface;
  public static readonly Color Fg = TextPrimary;
  public static readonly Color Muted = TextSecondary;
  public static readonly Color Soft = SurfaceAlt;

  // ---------- 圆角与间距 ----------
  public const int RadiusCard = 6;
  public const int RadiusControl = 4;

  public static int S2 { get { return Px(2); } }
  public static int S4 { get { return Px(4); } }
  public static int S6 { get { return Px(6); } }
  public static int S10 { get { return Px(10); } }
  public static int S8 { get { return Px(8); } }
  public static int S12 { get { return Px(12); } }
  public static int S16 { get { return Px(16); } }
  public static int S20 { get { return Px(20); } }
  public static int S24 { get { return Px(24); } }
  public static int S32 { get { return Px(32); } }

  public static int ControlHeight { get { return Px(32); } }
  public static int ButtonHeight { get { return Px(34); } }
  public static int NavWidth { get { return Px(190); } }
  public static int NavItemHeight { get { return Px(44); } }

  // ---------- 字体（磅） ----------
  static readonly Dictionary<string, Font> cache = new Dictionary<string, Font>();

  public static Font Font(float pt) { return Font(pt, FontStyle.Regular); }
  public static Font Font(float pt, FontStyle style) {
   // 5.13.0：窗口按 100%（DpiScale=1）画时，字体是「磅」会按系统 150% 放大 → 相对控件大一圈。
   // 字体跟着 DpiScale 同比缩：eff = pt * DpiScale / 系统DPI。
   float eff = pt * (DpiScale / SystemDpiScale) * 1.5f;   // 6.0.0：字号从 1.2 倍提到 1.5 倍
   string key = eff.ToString("0.##") + "/" + (int)style;
   lock (cache) {
    Font f;
    if (cache.TryGetValue(key, out f)) return f;
    f = new Font(FontName, eff, style, GraphicsUnit.Point);
    cache[key] = f;
    return f;
   }
  }
  public static Font Mono(float pt) {
   float eff = pt * (DpiScale / SystemDpiScale) * 0.85f;
   string key = "mono/" + eff.ToString("0.##");
   lock (cache) {
    Font f;
    if (cache.TryGetValue(key, out f)) return f;
    f = new Font(MonoName, eff, FontStyle.Regular, GraphicsUnit.Point);
    cache[key] = f;
    return f;
   }
  }

  public static Font H1 { get { return Font(17f, FontStyle.Bold); } }        // 页面标题
  public static Font H2 { get { return Font(12.5f, FontStyle.Bold); } }      // 卡片标题
  public static Font H3 { get { return Font(11f, FontStyle.Bold); } }        // 小节/字段名
  public static Font Title { get { return H1; } }
  public static Font Body { get { return Font(11f); } }
  public static Font Small { get { return Font(9.5f); } }
  public static Font Label { get { return Font(10.5f); } }                   // 表单标签
  public static Font ButtonFont { get { return Font(10.5f); } }
  public static Font Metric { get { return Font(20f, FontStyle.Bold); } }    // 大数字
  public static Font MonoFont { get { return Mono(9.5f); } }                 // 日志

  // ---------- DPI ----------
  static float dpiScale;
  static float scaleOverride;
  static float systemScale;
  public static float SystemDpiScale { get { if (systemScale <= 0f) systemScale = DetectScale(); return systemScale; } }

  public static float DpiScale {
   get {
    if (scaleOverride > 0f) return scaleOverride;
    if (dpiScale <= 0f) dpiScale = DetectScale();
    return dpiScale;
   }
  }
  static float DetectScale() {
   try {
    using (var g = Graphics.FromHwnd(IntPtr.Zero)) {
     float s = g.DpiX / 96f;
     if (s < 0.75f) s = 0.75f;
     if (s > 3f) s = 3f;
     return s;
    }
   } catch (Exception) { return 1f; }
  }
  public static void SetScaleOverride(float scale) { scaleOverride = scale > 0f ? scale : 0f; }

  public static int Px(int value) { return (int)Math.Round(value * DpiScale); }
  public static float Pxf(float value) { return value * DpiScale; }

  // WinForms 自带的自动缩放实测在本机不生效（150% 下缩放因子恒为 1），统一关掉，由 Px() 负责。
  public static void Apply(Form form) {
   form.BackColor = Canvas;
   form.Font = Body;
   form.ForeColor = TextPrimary;
   form.AutoScaleMode = AutoScaleMode.None;
  }

  public static void ApplyPage(Control c) {
   c.BackColor = Canvas;
   c.Font = Body;
   c.ForeColor = TextPrimary;
  }
 }
}
