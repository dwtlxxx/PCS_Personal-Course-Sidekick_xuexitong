#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""PCS 应用图标生成器（Pillow）。

用法（在项目根目录）：
    <python> tools/Make-Icon.py

产物：
    src/Pcs.App/Assets/pcs.ico          多尺寸图标（16/24/32/48/64/128/256）
    src/Pcs.App/Assets/pcs-<size>.png   每个尺寸的 RGBA PNG
    artifacts/icon-preview.png          预览图（浅色/深色/标题栏/任务栏模拟）

设计（6.5.9）：
    - 取 AppTheme.Accent #0B6BCB 做主色，扁平圆角方块，无渐变无投影（与 AppTheme 的
      「无阴影无渐变」约束一致）。
    - 白色 PCS 字标（Bahnschrift Bold，字距 +2%），对应产品名。
    - 播放三角：对应「课程视频」；>=48px 放在白色圆形按钮里（更像一个可点的播放键），
      16/24/32px 去掉圆底直接画三角，并把 PCS 稍微放大，保证小尺寸下的对比和笔画清晰。
    - 16/24/32 与 >=48 是同一套版式（字标在上、播放三角在下）的两种简化等级。
"""
import io
import os
import struct
import sys

from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "src", "Pcs.App", "Assets")
PREVIEW = os.path.join(ROOT, "artifacts", "icon-preview.png")

# --- AppTheme 令牌（唯一来源：src/Pcs.App/AppTheme.cs） ---
ACCENT = (0x0B, 0x6B, 0xCB, 255)    # Accent #0B6BCB
WHITE = (255, 255, 255, 255)
CANVAS = (0xF1, 0xF3, 0xF6, 255)    # Canvas #F1F3F6
SURFACE = (255, 255, 255, 255)
TEXT_PRIMARY = (0x1F, 0x23, 0x28, 255)
TEXT_SECONDARY = (0x5B, 0x61, 0x69, 255)
BORDER = (0xD0, 0xD5, 0xDA, 255)
DARK_BG = (32, 32, 32, 255)

SIZES = [16, 24, 32, 48, 64, 128, 256]
MASTER = 1024                       # 所有几何都画在 1024 画布上，再按尺寸 LANCZOS 采样
FONT_PATH = r"C:\Windows\Fonts\bahnschrift.ttf"
FONT_FALLBACK = r"C:\Windows\Fonts\segoeuib.ttf"

MARGIN = 36                          # 3.5% 透明留边
RADIUS = 230                         # 22.5% 圆角（圆角方块）
# >=48：PCS + 白色圆底播放键
BIG_TEXT_W = 680
BIG_TEXT_Y = 386
DISC_CX, DISC_CY, DISC_R = 512, 660, 110
BIG_PLAY_W, BIG_PLAY_H = 84, 100
# 16/24/32：PCS + 裸三角（字体更大）
SMALL_SPEC = {
    16: dict(text_w=760, text_y=380, play_w=236, play_h=256, play_cy=674),
    24: dict(text_w=730, text_y=378, play_w=226, play_h=246, play_cy=669),
    32: dict(text_w=700, text_y=377, play_w=220, play_h=240, play_cy=664),
}


# --------------------------------------------------------------------------- #
# 基础矢量绘制（全部在 1024 画布）
# --------------------------------------------------------------------------- #
def _load_font(size_px, bold=True):
    try:
        f = ImageFont.truetype(FONT_PATH, size_px)
        if bold:
            try:
                f.set_variation_by_axes([700, 100])   # Bahnschrift: Weight 300..700, Width 75..100
            except Exception:
                pass
        return f
    except Exception:
        return ImageFont.truetype(FONT_FALLBACK, size_px)


def _text_bbox(draw, text, font, tracking=0):
    if tracking == 0:
        return draw.textbbox((0, 0), text, font=font)
    boxes = [draw.textbbox((0, 0), ch, font=font) for ch in text]
    w = sum(b[2] - b[0] for b in boxes) + tracking * (len(text) - 1)
    return (0, min(b[1] for b in boxes), w, max(b[3] for b in boxes))


def draw_wordmark(im, text, cx, cy, target_w, tracking_ratio=0.02):
    """把 PCS 字标缩放到 ink 宽度 target_w，光学垂直居中于 cy。"""
    d = ImageDraw.Draw(im)
    probe = _load_font(200)
    pb = _text_bbox(d, text, probe, 0)
    fsize = max(4, int(round(200 * target_w / (pb[2] - pb[0]))))
    font = _load_font(fsize)
    tracking = int(round(fsize * tracking_ratio))
    bb = _text_bbox(d, text, font, tracking)
    x = cx - (bb[2] - bb[0]) / 2.0 - bb[0]
    y = cy - (bb[1] + bb[3]) / 2.0
    if tracking == 0:
        d.text((x, y), text, font=font, fill=WHITE)
    else:
        for ch in text:
            cb = d.textbbox((0, 0), ch, font=font)
            d.text((x - cb[0], y), ch, font=font, fill=WHITE)
            x += (cb[2] - cb[0]) + tracking


def rounded_polygon(draw, pts, radius, fill):
    """给凸多边形的每个角做圆角，然后填充。"""
    import math
    n = len(pts)
    out = []
    for i in range(n):
        p0, p1, p2 = pts[(i - 1) % n], pts[i], pts[(i + 1) % n]
        v1 = (p0[0] - p1[0], p0[1] - p1[1])
        v2 = (p2[0] - p1[0], p2[1] - p1[1])
        l1, l2 = math.hypot(*v1), math.hypot(*v2)
        u1 = (v1[0] / l1, v1[1] / l1)
        u2 = (v2[0] / l2, v2[1] / l2)
        dot = max(-1.0, min(1.0, u1[0] * u2[0] + u1[1] * u2[1]))
        ang = math.acos(dot)
        r = min(radius, l1 / 2.0, l2 / 2.0) / max(0.01, math.tan(ang / 2.0))
        # 圆心：沿角平分线（朝多边形内部）距离 r / sin(ang/2)
        bis = (u1[0] + u2[0], u1[1] + u2[1])
        bl = math.hypot(*bis)
        if bl < 1e-6:
            continue
        bis = (bis[0] / bl, bis[1] / bl)
        c = (p1[0] + bis[0] * r / math.sin(ang / 2.0), p1[1] + bis[1] * r / math.sin(ang / 2.0))
        s = (p1[0] + u1[0] * r, p1[1] + u1[1] * r)
        e = (p1[0] + u2[0] * r, p1[1] + u2[1] * r)
        a1 = math.atan2(s[1] - c[1], s[0] - c[0])
        a2 = math.atan2(e[1] - c[1], e[0] - c[0])
        da = (a2 - a1 + math.pi) % (2 * math.pi) - math.pi
        rad = math.hypot(s[0] - c[0], s[1] - c[1])
        for k in range(13):
            a = a1 + da * k / 12.0
            out.append((c[0] + rad * math.cos(a), c[1] + rad * math.sin(a)))
    draw.polygon(out, fill=fill)


def draw_play(im, cx, cy, w, h, fill=WHITE, corner=0.12):
    """圆角播放三角；cx/cy 是外接框中心（水平光学偏右由调用方给）。"""
    d = ImageDraw.Draw(im)
    hw, hh = w / 2.0, h / 2.0
    pts = [(cx - hw * 0.92, cy - hh), (cx + hw * 1.04, cy), (cx - hw * 0.92, cy + hh)]
    rounded_polygon(d, pts, max(1.0, min(w, h) * corner), fill)


# --------------------------------------------------------------------------- #
# 两个尺寸档位的排版
# --------------------------------------------------------------------------- #
def _base_tile():
    im = Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle((MARGIN, MARGIN, MASTER - MARGIN - 1, MASTER - MARGIN - 1),
                        radius=RADIUS, fill=ACCENT)
    return im


def render_icon(size):
    """返回指定尺寸的 RGBA 图标。"""
    im = _base_tile()
    if size >= 48:
        draw_wordmark(im, "PCS", 512, BIG_TEXT_Y, BIG_TEXT_W, tracking_ratio=0.02)
        d = ImageDraw.Draw(im)
        d.ellipse((DISC_CX - DISC_R, DISC_CY - DISC_R, DISC_CX + DISC_R, DISC_CY + DISC_R), fill=WHITE)
        # 播放三角在圆内的光学居中：外接框中心比圆心右移约 8px（指向右边，视觉重量才平衡）
        draw_play(im, DISC_CX + 8, DISC_CY, BIG_PLAY_W, BIG_PLAY_H, ACCENT, 0.10)
    else:
        s = SMALL_SPEC[size]
        draw_wordmark(im, "PCS", 512, s["text_y"], s["text_w"], tracking_ratio=0.015)
        draw_play(im, 512 + round(s["play_w"] * 0.03), s["play_cy"], s["play_w"], s["play_h"], WHITE, 0.12)
    return im.resize((size, size), Image.Resampling.LANCZOS)


# --------------------------------------------------------------------------- #
# ICO：16..128 用 32 位 BMP/DIB 条目、256 用 PNG 条目（最兼容的传统混排）
# --------------------------------------------------------------------------- #
def _dib_entry_blob(frame):
    """用 Pillow 的单尺寸 ICO(BMP) 写出器拿一个 DIB 条目（含 AND mask）。"""
    buf = io.BytesIO()
    frame.save(buf, format="ICO", sizes=[frame.size], bitmap_format="bmp")
    data = buf.getvalue()
    count = struct.unpack_from("<H", data, 4)[0]
    if count != 1:
        raise RuntimeError("unexpected ico frame count")
    wb, hb, cc, rsv, planes, bits, size_bytes, off = struct.unpack_from("<BBBBHHII", data, 6)
    return data[off:off + size_bytes]


def write_ico(path, images):
    """images: list of (size, PIL RGBA). 16..128 -> DIB, 256 -> PNG; 目录按大→小。"""
    by_size = dict(images)
    entries = []
    for size in sorted(by_size, reverse=True):
        frame = by_size[size]
        if size >= 256:
            buf = io.BytesIO()
            frame.save(buf, format="PNG", optimize=True)
            blob = buf.getvalue()
        else:
            blob = _dib_entry_blob(frame)
        wb = 0 if size >= 256 else size
        entries.append((wb, wb, 0, 0, 1, 32, len(blob), blob))
    header = struct.pack("<HHH", 0, 1, len(entries))
    offset = 6 + 16 * len(entries)
    out = bytearray(header)
    body = bytearray()
    for wb, hb, cc, rsv, planes, bits, nbytes, blob in entries:
        out += struct.pack("<BBBBHHII", wb, hb, cc, rsv, planes, bits, nbytes, offset)
        body += blob
        offset += nbytes
    out += body
    with open(path, "wb") as f:
        f.write(out)


# --------------------------------------------------------------------------- #
# 预览图（交付说明用）
# --------------------------------------------------------------------------- #
def _font(path, size):
    return ImageFont.truetype(path, size)


def build_preview(icons):
    W, H = 1240, 820
    bg = Image.new("RGBA", (W, H), CANVAS)
    d = ImageDraw.Draw(bg)
    f_title = _font(r"C:\Windows\Fonts\msyhbd.ttc", 30)
    f_sub = _font(r"C:\Windows\Fonts\msyh.ttc", 16)
    f_cap = _font(r"C:\Windows\Fonts\msyh.ttc", 14)
    f_capb = _font(r"C:\Windows\Fonts\msyhbd.ttc", 14)

    d.text((56, 36), "PCS · 课程自动化  应用图标", font=f_title, fill=TEXT_PRIMARY)
    d.text((56, 78), "Accent #0B6BCB  ·  白色 PCS 字标  ·  圆角方块 + 播放三角  ·  16 / 24 / 32 / 48 / 64 / 128 / 256 px",
           font=f_sub, fill=TEXT_SECONDARY)

    # 大图
    bg.alpha_composite(icons[256], (56, 126))
    d.text((56, 394), "256 × 256（主图）", font=f_cap, fill=TEXT_SECONDARY)

    # 尺寸阶梯（实际像素）
    x = 380; base = 126 + 128
    for s in (128, 64, 48, 32, 24, 16):
        bg.alpha_composite(icons[s], (x, base - s))
        x += s + 26
    d.text((380, 276), "实际尺寸：128 / 64 / 48 / 32 / 24 / 16 px（底边对齐）", font=f_cap, fill=TEXT_SECONDARY)

    # 小尺寸 4× 放大（最近邻，方便看像素）
    x = 380; y = 330; z = 0
    for s in (16, 24, 32):
        big = icons[s].resize((s * 4, s * 4), Image.Resampling.NEAREST)
        bg.alpha_composite(big, (x, y))
        x += s * 4 + 28
    d.text((380, 470), "16 / 24 / 32 px 的 4× 放大（最近邻）", font=f_cap, fill=TEXT_SECONDARY)

    # 深色背景
    d.rounded_rectangle((848, 126, 1184, 300), radius=12, fill=DARK_BG)
    x = 872
    for s in (64, 48, 32, 24, 16):
        bg.alpha_composite(icons[s], (x, 178 - s // 2))
        x += s + 18
    d.text((872, 270), "深色背景（任务栏 / 深色主题）", font=f_cap, fill=(220, 223, 228, 255))

    # 标题栏模拟
    ty = 520
    d.text((56, ty - 28), "标题栏（16 px 图标，100% 缩放）", font=f_capb, fill=TEXT_PRIMARY)
    d.rounded_rectangle((56, ty, 760, ty + 32), radius=6, fill=(255, 255, 255, 255), outline=BORDER, width=1)
    bg.alpha_composite(icons[16], (56 + 9, ty + 8))
    d.text((56 + 32, ty + 6), "PCS 6.5.8 · 课程自动化", font=_font(r"C:\Windows\Fonts\msyh.ttc", 12), fill=TEXT_PRIMARY)
    d.text((686, ty + 5), "—   □   ×", font=_font(r"C:\Windows\Fonts\msyh.ttc", 12), fill=TEXT_SECONDARY)

    # 任务栏模拟
    ty2 = 590
    d.text((56, ty2 - 28), "任务栏（24 px 图标，深色任务栏）", font=f_capb, fill=TEXT_PRIMARY)
    d.rounded_rectangle((56, ty2, 760, ty2 + 48), radius=6, fill=(32, 32, 32, 255))
    bg.alpha_composite(icons[24], (56 + 13, ty2 + 12))
    d.text((56 + 50, ty2 + 16), "PCS 6.5.8 · 课程自动化", font=_font(r"C:\Windows\Fonts\msyh.ttc", 12), fill=(230, 232, 236, 255))
    d.rounded_rectangle((56 + 8, ty2 + 44, 56 + 8 + 24 + 2, ty2 + 46), radius=1, fill=(0x0B, 0x6B, 0xCB, 255))
    d.text((600, ty2 + 16), "屏幕截图 / 任务栏图标来自 exe 的 /win32icon", font=_font(r"C:\Windows\Fonts\msyh.ttc", 12), fill=(150, 155, 160, 255))

    # 底部说明
    d.text((56, 684), "小尺寸档（16 / 24 / 32）：去掉圆底、放大 PCS、裸播放三角，保证 16px 仍可辨；",
           font=f_cap, fill=TEXT_SECONDARY)
    d.text((56, 708), "大尺寸档（48 / 64 / 128 / 256）：PCS + 白色圆形播放按钮，更完整。",
           font=f_cap, fill=TEXT_SECONDARY)
    d.text((56, 752), "源：tools/Make-Icon.py（Pillow）  ·  src/Pcs.App/Assets/pcs.ico  ·  16 / 24 / 32 / 48 / 64 / 128 / 256",
           font=f_cap, fill=TEXT_SECONDARY)

    bg.convert("RGB").save(PREVIEW, format="PNG", optimize=True)


# --------------------------------------------------------------------------- #
def main():
    os.makedirs(ASSETS, exist_ok=True)
    images = {}
    for s in SIZES:
        im = render_icon(s)
        images[s] = im
        im.save(os.path.join(ASSETS, "pcs-%d.png" % s), format="PNG", optimize=True)
    write_ico(os.path.join(ASSETS, "pcs.ico"), [(s, images[s]) for s in SIZES])
    build_preview(images)
    print("icon: " + os.path.join(ASSETS, "pcs.ico"))
    print("png: " + ", ".join("pcs-%d.png" % s for s in SIZES))
    print("preview: " + PREVIEW)


if __name__ == "__main__":
    main()
