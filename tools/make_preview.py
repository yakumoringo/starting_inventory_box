# -*- coding: utf-8 -*-
# 用途：生成 starting_inventory_box 的创意工坊封面：A/B/C 三版“圣光托举”构图（1280×720 RGB 像素质感）与占位 preview.png
# 输入：../manifest.xml（版本号）、../assets/物品初始箱子_32.png（32×32 主视觉，10× 最近邻放大，其余贴图不使用）
# 输出：./上传内容/preview_A.png、preview_B.png、preview_C.png、preview.png（当前为 A 的占位副本）

import hashlib
import math
import os
import random
import sys
from pathlib import Path
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")

# ---------------- 路径与常量（全部由 __file__ 推导，不写死盘符） ----------------
HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
TEX_DIR = ROOT / "assets"
BOX_SRC = TEX_DIR / "物品初始箱子_32.png"
OUT_DIR = HERE / "上传内容"
MANIFEST = ROOT / "manifest.xml"

W, H = 1280, 720
FINAL_VARIANT = "A"          # 占位：三模型投票后改这里并重跑
BOX_SRC_PX = 32
BOX_SIZE = 320               # 32 × 10 最近邻
BOX_CENTERS = {"A": (640, 320), "B": (866, 327), "C": (640, 320)}
SAFE_MARGIN = 64

# 取色自制作简报
BG_TOP = (5, 12, 25)         # #050C19
BG_BOTTOM = (10, 15, 26)     # #0A0F1A
BG_ATMOS = (16, 41, 67)      # #102943
IVORY = (255, 242, 207)      # #FFF2CF
GOLD = (255, 216, 137)       # #FFD889
GOLD_PALE = (245, 230, 196)  # #F5E6C4
GOLD_LIGHT = (255, 248, 220)
CYAN = (131, 220, 255)       # #83DCFF
CYAN_PALE = (166, 216, 255)  # #A6D8FF
SUBTITLE = (168, 216, 240)   # #A8D8F0
STROKE = (11, 14, 30)        # #0B0E1E
NAVY_A = (9, 23, 40)         # #091728
NAVY_B = (16, 19, 38)        # #101326

TITLE_TEXT = "初始箱子"
TAGLINE_TEXT = "新存档，从一座圣箱开始"
FEATURE_TEXT = [
    ("开局物品自动归箱", GOLD),
    ("冻结状态 · 蓝色遮罩", CYAN),
    ("取出即解冻 · 取空自毁", GOLD),
]
# 无 CJK 字体时的英文兜底（避免豆腐块）
FALLBACK_TITLE_LINES = ["STARTING", "INVENTORY BOX"]
FALLBACK_SUBTITLE = "A PROBABLY STOLEN MOD"
FALLBACK_TAGLINE = "A new save begins with a sacred box"
FALLBACK_FEATURES = [
    ("Auto-box starting items", GOLD),
    ("Frozen · blue overlay", CYAN),
    ("Unfreeze on take-out", GOLD),
]


# ---------------- 字体 ----------------
def _font_dirs():
    dirs = []
    for var in ("WINDIR", "SystemRoot"):
        v = os.environ.get(var)
        if v:
            dirs.append(Path(v) / "Fonts")
    sd = os.environ.get("SystemDrive")
    if sd:
        dirs.append(Path(sd + os.sep) / "Windows" / "Fonts")
    for p in (
        "/usr/share/fonts/opentype/noto",
        "/usr/share/fonts/truetype/noto",
        "/usr/share/fonts/truetype/wqy",
        "/usr/share/fonts",
    ):
        dirs.append(Path(p))
    out, seen = [], set()
    for d in dirs:
        try:
            key = str(d.resolve())
        except OSError:
            key = str(d)
        if key not in seen and d.is_dir():
            seen.add(key)
            out.append(d)
    return out


def _glyph_bytes(font, ch):
    side = max(int(font.size * 2 + 8), 16)
    im = Image.new("L", (side, side), 0)
    ImageDraw.Draw(im).text((4, 4), ch, font=font, fill=255, anchor="la")
    return im.tobytes()


def _supports_cjk(path):
    try:
        f = ImageFont.truetype(path, 32)
    except Exception:
        return False
    try:
        a = _glyph_bytes(f, "初")
        b = _glyph_bytes(f, "\U0010FFFF")
    except Exception:
        return False
    return any(a) and a != b


class Fonts:
    CANDIDATES = {
        "heavy": [
            "msyhbd.ttc", "msyhbd.ttf", "simhei.ttf",
            "NotoSansCJK-Bold.ttc", "NotoSansCJKsc-Bold.otf",
            "msyh.ttc", "simsun.ttc",
        ],
        "reg": [
            "msyh.ttc", "msyh.ttf", "simhei.ttf", "simsun.ttc",
            "NotoSansCJK-Regular.ttc", "NotoSansCJKsc-Regular.otf",
        ],
        "mono": ["consola.ttf", "DejaVuSansMono.ttf", "NotoSansMono-Regular.ttf"],
        "monob": ["consolab.ttf", "DejaVuSansMono-Bold.ttf", "NotoSansMono-Bold.ttf"],
    }

    def __init__(self):
        dirs = _font_dirs()

        def find(names, need_cjk=False):
            for d in dirs:
                for n in names:
                    p = d / n
                    if not p.is_file():
                        continue
                    if need_cjk and not _supports_cjk(str(p)):
                        continue
                    return str(p)
            return None

        heavy = find(self.CANDIDATES["heavy"], True) or find(self.CANDIDATES["reg"], True)
        reg = find(self.CANDIDATES["reg"], True) or heavy
        self.cjk_ok = bool(heavy and reg)
        mono = find(self.CANDIDATES["mono"])
        monob = find(self.CANDIDATES["monob"]) or mono
        self.paths = {"heavy": heavy, "reg": reg, "mono": mono, "monob": monob}
        self.cache = {}

    def get(self, kind, size):
        key = (kind, int(size))
        if key in self.cache:
            return self.cache[key]
        path = (
            self.paths.get(kind)
            or self.paths.get("mono")
            or self.paths.get("reg")
            or self.paths.get("heavy")
        )
        try:
            f = ImageFont.truetype(path, int(size)) if path else ImageFont.load_default(size=int(size))
        except Exception:
            try:
                f = ImageFont.load_default(size=int(size))
            except TypeError:
                f = ImageFont.load_default()
        self.cache[key] = f
        return f

    def fit(self, kind, text, start, max_w, min_size=16, spacing=0.0, stroke_width=0):
        dummy = Image.new("RGB", (8, 8))
        d = ImageDraw.Draw(dummy)
        size = int(start)
        while size > min_size:
            f = self.get(kind, size)
            bb = d.textbbox((0, 0), text, font=f, anchor="la", stroke_width=stroke_width)
            w = (bb[2] - bb[0]) + max(0, len(text) - 1) * spacing
            if w <= max_w:
                return f, size
            size -= 2
        return self.get(kind, min_size), min_size


# ---------------- 文本绘制（按字形墨迹对齐，逐字记录 bbox 供越界/重叠校验） ----------------
def _char_layout(draw, text, font, spacing, stroke_width):
    xs, cur = [], 0.0
    bb_all = None
    for ch in text:
        bb = draw.textbbox((cur, 0), ch, font=font, anchor="la", stroke_width=stroke_width)
        if bb_all is None:
            bb_all = bb
        else:
            bb_all = (
                min(bb_all[0], bb[0]), min(bb_all[1], bb[1]),
                max(bb_all[2], bb[2]), max(bb_all[3], bb[3]),
            )
        xs.append(cur)
        cur += font.getlength(ch) + spacing
    return xs, bb_all


def draw_text(img, name, x, top, text, font, fill, *, spacing=0.0, align="left",
              stroke_width=0, stroke_fill=None, shadow=None, shadow_blur=0.0, boxes=None):
    draw = ImageDraw.Draw(img)
    xs, bb_all = _char_layout(draw, text, font, spacing, stroke_width)
    minx, miny, maxx, maxy = bb_all
    w, h = maxx - minx, maxy - miny
    x0 = x - w / 2 if align == "center" else (x - w if align == "right" else x)
    ox, oy = x0 - minx, top - miny
    if shadow is not None:
        dx, dy, color = shadow
        layer = Image.new("RGBA", img.size, (0, 0, 0, 0))
        ld = ImageDraw.Draw(layer)
        for ch, cx in zip(text, xs):
            ld.text((cx + ox + dx, oy + dy), ch, font=font, fill=color, anchor="la",
                    stroke_width=stroke_width, stroke_fill=color)
        if shadow_blur > 0:
            layer = layer.filter(ImageFilter.GaussianBlur(shadow_blur))
        if img.mode == "RGBA":
            img.alpha_composite(layer)
        else:
            img.paste(layer, (0, 0), layer)
        draw = ImageDraw.Draw(img)
    for ch, cx in zip(text, xs):
        draw.text((cx + ox, oy), ch, font=font, fill=fill, anchor="la",
                  stroke_width=stroke_width, stroke_fill=stroke_fill)
    # bb_all 已含描边外扩；此处只再计入阴影偏移
    sx_pad = abs(shadow[0]) if shadow is not None else 0
    sy_pad = abs(shadow[1]) if shadow is not None else 0
    bbox = (
        int(round(x0)) - sx_pad, int(round(top)) - sy_pad,
        int(round(x0 + w)) + sx_pad, int(round(top + h)) + sy_pad,
    )
    if boxes is not None:
        boxes.append((name, bbox))
    return bbox


def draw_badge(layer, x, y, text, fonts, boxes, name="badge"):
    font = fonts.get("monob", 20)
    tw = font.getlength(text)
    h = 36
    w = int(round(tw)) + 34
    d = ImageDraw.Draw(layer)
    d.rounded_rectangle([x, y, x + w, y + h], radius=h // 2, fill=(9, 18, 34, 255),
                        outline=GOLD + (255,), width=2)
    bb = d.textbbox((0, 0), text, font=font, anchor="la")
    tx = x + (w - (bb[2] - bb[0])) / 2.0 - bb[0]
    ty = y + (h - (bb[3] - bb[1])) / 2.0 - bb[1]
    d.text((tx, ty), text, font=font, fill=GOLD + (255,), anchor="la")
    boxes.append((name, (x - 2, y - 2, x + w + 2, y + h + 2)))
    return x + w


def draw_divider(layer, x, y, width, accent_w=44):
    d = ImageDraw.Draw(layer)
    d.rectangle([x, y, x + width, y + 1], fill=(72, 96, 128, 255))
    d.rectangle([x, y - 2, x + accent_w, y + 1], fill=GOLD + (255,))


def draw_features(layer, x, top, lines, fonts, boxes, font_size, line_gap, max_w=None):
    for i, (text, bcol) in enumerate(lines):
        ty = top + i * line_gap
        if max_w:
            font, fsize = fonts.fit("reg", text, font_size, max_w)
        else:
            font, fsize = fonts.get("reg", font_size), font_size
        d = ImageDraw.Draw(layer)
        cy = ty + fsize // 2
        d.rectangle([x, cy - 6, x + 11, cy + 5], fill=bcol + (255,))
        d.rectangle([x + 3, cy - 3, x + 6, cy], fill=(255, 255, 255, 230))
        draw_text(layer, f"feature{i}", x + 24, ty, text, font, (236, 232, 214), boxes=boxes)


# ---------------- 几何/像素工具 ----------------
def _beam_polygon(origin, ang_deg, half_deg, radius=1900):
    ox, oy = origin

    def pt(a):
        r = math.radians(a)
        return (ox + math.sin(r) * radius, oy + math.cos(r) * radius)

    return [(ox, oy), pt(ang_deg - half_deg), pt(ang_deg + half_deg)]


def add_rays(img, origin, rays, cone_pts=None, cone_color=GOLD_LIGHT, cone_alpha=10, blur=0.7):
    low = (320, 180)
    layer = Image.new("RGBA", low, (0, 0, 0, 0))
    if cone_pts:
        tmp = Image.new("RGBA", low, (0, 0, 0, 0))
        pts = [(x / 4.0, y / 4.0) for x, y in [origin] + list(cone_pts)]
        ImageDraw.Draw(tmp).polygon(pts, fill=tuple(cone_color) + (cone_alpha,))
        layer = Image.alpha_composite(layer, tmp)
    for ang, half, alpha, color in rays:
        tmp = Image.new("RGBA", low, (0, 0, 0, 0))
        pts = [(x / 4.0, y / 4.0) for x, y in _beam_polygon(origin, ang, half)]
        ImageDraw.Draw(tmp).polygon(pts, fill=tuple(color) + (alpha,))
        layer = Image.alpha_composite(layer, tmp)
    if blur > 0:
        layer = layer.filter(ImageFilter.GaussianBlur(blur))
    layer = layer.resize((W, H), Image.NEAREST)
    img.paste(layer, (0, 0), layer)


def add_halo(img, center, glows, rings):
    low = (320, 180)
    layer = Image.new("RGBA", low, (0, 0, 0, 0))
    cx, cy = center[0] / 4.0, center[1] / 4.0
    for rx, ry, color, alpha in glows:
        tmp = Image.new("RGBA", low, (0, 0, 0, 0))
        ImageDraw.Draw(tmp).ellipse(
            [cx - rx / 4.0, cy - ry / 4.0, cx + rx / 4.0, cy + ry / 4.0],
            fill=tuple(color) + (alpha,),
        )
        layer = Image.alpha_composite(layer, tmp)
    for rx, ry, color, alpha, wpx in rings:
        tmp = Image.new("RGBA", low, (0, 0, 0, 0))
        ImageDraw.Draw(tmp).ellipse(
            [cx - rx / 4.0, cy - ry / 4.0, cx + rx / 4.0, cy + ry / 4.0],
            outline=tuple(color) + (alpha,), width=max(1, wpx // 4),
        )
        layer = Image.alpha_composite(layer, tmp)
    layer = layer.resize((W, H), Image.NEAREST)
    img.paste(layer, (0, 0), layer)


def add_eclipse(img, center):
    """C 版：暗月盘 + 金色日冕环，挡在光束前形成最高对比的“圣蚀”轮廓。"""
    low = (320, 180)
    layer = Image.new("RGBA", low, (0, 0, 0, 0))
    cx, cy = center[0] / 4.0, center[1] / 4.0
    d = ImageDraw.Draw(layer)

    def disc(radius_px, color, alpha):
        r = radius_px / 4.0
        d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=tuple(color) + (alpha,))

    disc(286, GOLD, 10)
    disc(262, GOLD, 16)
    disc(240, GOLD, 26)
    disc(224, GOLD, 95)
    disc(217, GOLD, 205)
    disc(211, (255, 240, 190), 250)
    disc(205, GOLD_LIGHT, 255)
    disc(199, (4, 8, 16), 255)       # 暗月盘：遮住中心光，形成蚀环
    layer = layer.filter(ImageFilter.GaussianBlur(0.35))
    layer = layer.resize((W, H), Image.NEAREST)
    img.paste(layer, (0, 0), layer)


def apply_vignette(img, strength):
    arr = np.array(img).astype(np.float32)
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    nx = (xx - W / 2.0) / (W / 2.0)
    ny = (yy - H / 2.0) / (H / 2.0)
    r = np.sqrt(nx * nx * 0.92 + ny * ny * 0.98)
    v = 1.0 - strength * np.clip((r - 0.52) / 0.78, 0.0, 1.0) ** 1.5
    arr *= v[..., None]
    return Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGB")


def _shift(mask, dx, dy):
    out = np.zeros_like(mask)
    h, w = mask.shape
    sx0, sx1 = max(0, -dx), min(w, w - dx)
    sy0, sy1 = max(0, -dy), min(h, h - dy)
    dx0, dx1 = max(0, dx), min(w, w + dx)
    dy0, dy1 = max(0, dy), min(h, h + dy)
    if sx1 > sx0 and sy1 > sy0:
        out[dy0:dy1, dx0:dx1] = mask[sy0:sy1, sx0:sx1]
    return out


def _blend(arr, mask, color, amount):
    arr[mask, :3] = arr[mask, :3] * (1.0 - amount) + np.array(color, np.float32) * amount
    arr[mask, 3] = np.maximum(arr[mask, 3], 255.0)


# ---------------- 背景 / 空间站剪影 ----------------
def apply_bottom_fade(img, start=520, strength=0.45):
    """底边压暗，让手套袖口渐隐进黑暗。"""
    arr = np.array(img).astype(np.float32)
    yy = np.arange(H, dtype=np.float32)[:, None]
    f = 1.0 - strength * np.clip((yy - start) / float(H - start), 0.0, 1.0) ** 1.4
    arr *= f[..., None]
    return Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGB")


def make_bg(light_xy, atm_strength, top=BG_TOP, bot=BG_BOTTOM, seed=20261217):
    rng = random.Random(seed)
    y = np.linspace(0, 1, H, dtype=np.float32)[:, None]
    arr = np.zeros((H, W, 3), np.float32)
    for c in range(3):
        arr[..., c] = top[c] * (1 - y) + bot[c] * y
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    lx, ly = light_xy
    d = np.sqrt(((xx - lx) / (W * 0.52)) ** 2 + ((yy - ly) / (H * 0.62)) ** 2)
    atm = np.clip(1.0 - d, 0.0, 1.0) ** 1.7 * atm_strength
    arr += atm[..., None] * np.array(BG_ATMOS, np.float32)
    for _ in range(44):
        sx, sy = rng.randrange(W), rng.randrange(H)
        a = rng.uniform(0.10, 0.38)
        arr[sy, sx] = arr[sy, sx] * (1 - a) + np.array((190, 215, 255), np.float32) * a
    return Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGB")


def add_station(img, variant):
    """5–8% 不透明度的空间站/教堂结构剪影，低位分辨率绘制后最近邻放大。"""
    low = (320, 180)
    layer = Image.new("RGBA", low, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    col = (36, 78, 124, 19)       # ~7.5%
    dim = (120, 170, 220, 34)     # 窗灯

    if variant == "A":
        d.rectangle([4, 62, 26, 179], fill=col)
        d.rectangle([12, 38, 18, 62], fill=col)
        d.rectangle([8, 30, 10, 38], fill=col)
        d.rectangle([20, 46, 22, 62], fill=col)
        d.rectangle([27, 82, 40, 84], fill=col)
        d.ellipse([38, 70, 52, 84], outline=col, width=2)
        d.rectangle([294, 74, 316, 179], fill=col)
        d.rectangle([300, 54, 306, 74], fill=col)
        d.rectangle([278, 92, 294, 94], fill=col)
        d.arc([70, 10, 250, 90], 200, 340, fill=col, width=2)
        d.rectangle([150, 18, 170, 21], fill=col)
        d.rectangle([158, 8, 162, 18], fill=col)
        for wx, wy in ((10, 90), (14, 110), (10, 132), (20, 152), (300, 100),
                       (306, 122), (300, 144), (310, 164), (100, 62), (205, 62)):
            d.rectangle([wx, wy, wx + 1, wy + 1], fill=dim)
    elif variant == "B":
        d.rectangle([0, 156, 96, 179], fill=col)
        d.rectangle([0, 150, 60, 156], fill=col)
        d.rectangle([20, 104, 30, 156], fill=col)
        d.rectangle([24, 82, 26, 104], fill=col)
        d.rectangle([14, 94, 38, 96], fill=col)
        d.ellipse([40, 118, 58, 136], outline=col, width=2)
        d.rectangle([70, 130, 74, 156], fill=col)
        d.rectangle([84, 142, 90, 156], fill=col)
        d.rectangle([286, 16, 290, 60], fill=col)
        d.rectangle([272, 34, 304, 36], fill=col)
        d.rectangle([270, 22, 276, 36], fill=col)
        d.rectangle([300, 22, 306, 36], fill=col)
        d.line([(96, 140), (270, 42)], fill=col, width=2)
        for wx, wy in ((22, 112), (22, 128), (22, 144), (72, 138), (88, 148), (50, 122)):
            d.rectangle([wx, wy, wx + 1, wy + 1], fill=dim)
    else:
        d.rectangle([0, 40, 18, 179], fill=col)
        d.rectangle([10, 20, 14, 40], fill=col)
        d.rectangle([302, 30, 320, 179], fill=col)
        d.rectangle([306, 8, 310, 30], fill=col)
        d.arc([40, 26, 280, 180], 200, 340, fill=col, width=2)
        d.rectangle([150, 6, 170, 9], fill=col)
        for wx, wy in ((4, 60), (8, 84), (4, 108), (10, 134), (306, 50), (312, 76),
                       (306, 102), (312, 128)):
            d.rectangle([wx, wy, wx + 1, wy + 1], fill=dim)

    layer = layer.resize((W, H), Image.NEAREST)
    img.paste(layer, (0, 0), layer)


# ---------------- 主视觉：物品初始箱子（10× NEAREST + 金/青轮廓光） ----------------
def make_hero_box():
    src = Image.open(BOX_SRC).convert("RGBA")
    if src.size != (BOX_SRC_PX, BOX_SRC_PX):
        raise ValueError(f"物品初始箱子_32.png 尺寸应为 32x32，实际 {src.size}")
    if src.getchannel("A").getextrema()[1] == 0:
        raise ValueError("物品初始箱子_32.png 全透明")
    big = src.resize((BOX_SIZE, BOX_SIZE), Image.NEAREST)
    arr = np.array(big).astype(np.float32)
    alpha = arr[..., 3] > 8

    top4 = alpha & ~_shift(alpha, 0, 4)
    top2 = alpha & ~_shift(alpha, 0, 2)
    bottom4 = alpha & ~_shift(alpha, 0, -4)
    bottom2 = alpha & ~_shift(alpha, 0, -2)
    side2 = (alpha & ~_shift(alpha, 2, 0)) | (alpha & ~_shift(alpha, -2, 0))

    _blend(arr, bottom4, CYAN, 0.85)          # 下缘 4px 冻结青光
    _blend(arr, bottom2, CYAN_PALE, 0.55)
    _blend(arr, side2, GOLD, 0.35)            # 侧缘 2px 金色轮廓
    _blend(arr, top4, GOLD, 0.82)             # 上缘 4px 金色高光
    _blend(arr, top2, GOLD_PALE, 0.88)
    return Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA")


# ---------------- 宇航手套剪影（低分辨率像素块 + 全分辨率 3px 轮廓光） ----------------
def build_glove(cell=8, mirror=False, shear=0.0, fade=True):
    """掌心朝上托举的宇航手套：四指在外侧、拇指在内侧，袖口向下渐隐。"""
    base_w, base_h = 38, 26
    pad = 8
    mask = Image.new("L", (base_w, base_h), 0)
    md = ImageDraw.Draw(mask)
    md.rectangle([10, 14, 28, 25], fill=255)           # 袖口/前臂
    md.ellipse([4, 9, 32, 21], fill=255)               # 掌心
    for cx, top in ((5, 3), (9, 1), (13, 2), (17, 5)):  # 四指
        md.rounded_rectangle([cx - 1, top, cx + 1, 15], radius=1, fill=255)
    md.rounded_rectangle([26, 6, 30, 14], radius=1, fill=255)  # 拇指

    low = Image.new("RGBA", (base_w, base_h), (0, 0, 0, 0))
    mp, lp = mask.load(), low.load()
    for y in range(base_h):
        for x in range(base_w):
            if mp[x, y] == 0:
                continue
            if y <= 5:
                col = (22, 38, 66)
            elif y <= 12:
                col = (14, 27, 50)
            elif y <= 18:
                col = (10, 20, 40)
            else:
                col = (8, 15, 30)
            a = 255.0
            if fade and y >= 19:
                a *= max(0.0, 1.0 - (y - 18) / 7.0)
            lp[x, y] = col + (int(round(a)),)

    if mirror:
        low = low.transpose(Image.FLIP_LEFT_RIGHT)

    new_w = base_w + pad
    sheared = Image.new("RGBA", (new_w, base_h), (0, 0, 0, 0))
    for y in range(base_h):
        sx = int(round((y - 15) * shear)) if (shear and y > 15) else 0
        row = low.crop((0, y, base_w, y + 1))
        sheared.paste(row, (sx, y))

    full = sheared.resize((new_w * cell, base_h * cell), Image.NEAREST)
    arr = np.array(full).astype(np.float32)
    alpha = arr[..., 3] > 8
    strong = arr[..., 3] > 110
    top3 = alpha & ~_shift(alpha, 0, 3)
    bottom3 = alpha & ~_shift(alpha, 0, -3)
    side2 = ((alpha & ~_shift(alpha, 2, 0)) | (alpha & ~_shift(alpha, -2, 0))) & strong

    _blend(arr, side2, CYAN, 0.55)
    _blend(arr, bottom3 & strong, CYAN, 0.78)
    _blend(arr, top3 & strong, GOLD, 0.86)
    return Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA")


def paste_glove(layer, glove, x, y):
    layer.paste(glove, (int(x), int(y)), glove)
    a = np.array(glove)[..., 3] > 8
    ys, xs = np.where(a)
    return (int(x + xs.min()), int(y + ys.min()), int(x + xs.max() + 1), int(y + ys.max() + 1))


# ---------------- 悬浮缝隙辉光 / 粒子 ----------------
def add_gap_glow(img, center_x, gap_y):
    low = (320, 180)
    layer = Image.new("RGBA", low, (0, 0, 0, 0))
    cx, cy = center_x / 4.0, gap_y / 4.0
    for rx, ry, color, alpha in (
        (190, 24, CYAN_PALE, 26),
        (160, 15, GOLD, 70),
        (118, 9, GOLD_LIGHT, 80),
    ):
        tmp = Image.new("RGBA", low, (0, 0, 0, 0))
        ImageDraw.Draw(tmp).ellipse(
            [cx - rx / 4.0, cy - ry / 4.0, cx + rx / 4.0, cy + ry / 4.0],
            fill=tuple(color) + (alpha,),
        )
        layer = Image.alpha_composite(layer, tmp)
    layer = layer.resize((W, H), Image.NEAREST)
    img.paste(layer, (0, 0), layer)


def _overlap(a, b):
    return not (a[2] <= b[0] or b[2] <= a[0] or a[3] <= b[1] or b[3] <= a[1])


def add_particles(img, region_fn, rng, count, stars, avoid_rects):
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)

    def ok(x, y):
        return not any(ax0 - 8 <= x <= ax1 + 8 and ay0 - 8 <= y <= ay1 + 8
                       for ax0, ay0, ax1, ay1 in avoid_rects)

    placed, guard = 0, 0
    while placed < count and guard < count * 40:
        guard += 1
        x, y = region_fn(rng)
        if not ok(x, y):
            continue
        size = rng.choice([2, 2, 2, 3, 3, 4])
        roll = rng.random()
        if roll < 0.35:
            col = CYAN_PALE + (rng.randint(70, 150),)
        elif roll < 0.72:
            col = GOLD + (rng.randint(80, 170),)
        else:
            col = IVORY + (rng.randint(70, 150),)
        d.rectangle([x, y, x + size - 1, y + size - 1], fill=col)
        placed += 1

    drawn_stars = 0
    tries = 0
    while drawn_stars < stars and tries < stars * 120:
        tries += 1
        x, y = region_fn(rng)
        if not ok(x, y):
            continue
        L = rng.choice([6, 8, 10])
        col = rng.choice([IVORY, GOLD_LIGHT, CYAN_PALE])
        d.rectangle([x - L, y, x + L, y + 1], fill=col + (205,))
        d.rectangle([x, y - L, x + 1, y + L], fill=col + (205,))
        d.rectangle([x - 2, y - 2, x + 2, y + 2], fill=(255, 255, 255, 240))
        drawn_stars += 1
    img.paste(layer, (0, 0), layer)
    return placed, drawn_stars


# ---------------- 版本号 ----------------
def read_manifest():
    version, game = "0.2.0", "0.46D"
    if MANIFEST.is_file():
        try:
            root = ET.parse(MANIFEST).getroot()
            v = (root.findtext("ModVersion") or "").strip()
            g = (root.findtext("GameVersions/Version") or "").strip()
            if v:
                version = v
            if g:
                game = g
        except Exception:
            pass
    return version, game


# ---------------- 文本排版（每版） ----------------
def build_text_layer(variant, fonts, version):
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    boxes = []
    cjk = fonts.cjk_ok
    badge_text = "v" + version
    X = 80

    if variant == "A":
        max_title_w = 396
        draw_badge(layer, X, 66, badge_text, fonts, boxes)
        top = 116
        if cjk:
            ft, size = fonts.fit("heavy", TITLE_TEXT, 112, max_title_w, stroke_width=5)
            bb = draw_text(layer, "title", X, top, TITLE_TEXT, ft, IVORY, stroke_width=5,
                           stroke_fill=STROKE, shadow=(5, 6, (5, 8, 18, 200)), shadow_blur=4.0, boxes=boxes)
            top = bb[3] + 20
        else:
            ft, size = fonts.fit("heavy", FALLBACK_TITLE_LINES[1], 112, max_title_w, stroke_width=5)
            bb = draw_text(layer, "title0", X, top, FALLBACK_TITLE_LINES[0], ft, IVORY, stroke_width=5,
                           stroke_fill=STROKE, shadow=(5, 6, (5, 8, 18, 200)), shadow_blur=4.0, boxes=boxes)
            bb = draw_text(layer, "title1", X, bb[3] - 6, FALLBACK_TITLE_LINES[1], ft, IVORY, stroke_width=5,
                           stroke_fill=STROKE, shadow=(5, 6, (5, 8, 18, 200)), shadow_blur=4.0, boxes=boxes)
            top = bb[3] + 14
        sub_text = "STARTING INVENTORY BOX" if cjk else FALLBACK_SUBTITLE
        fs, _ = fonts.fit("heavy", sub_text, 24, 396, spacing=2)
        bb = draw_text(layer, "subtitle", X + 2, top, sub_text, fs, SUBTITLE, spacing=2,
                       shadow=(2, 2, (4, 7, 15, 190)))
        boxes.append(("subtitle", (bb[0] - 2, bb[1] - 2, bb[2] + 2, bb[3] + 2)))
        div_y = bb[3] + 20
        draw_divider(layer, X, div_y, 320)
        tag = TAGLINE_TEXT if cjk else FALLBACK_TAGLINE
        ftg, _ = fonts.fit("reg", tag, 24, 396)
        bb = draw_text(layer, "tagline", X, div_y + 22, tag, ftg, (196, 206, 220),
                       shadow=(2, 2, (4, 7, 15, 170)))
        boxes.append(("tagline", (bb[0] - 2, bb[1] - 2, bb[2] + 2, bb[3] + 2)))
        feats = FEATURE_TEXT if cjk else FALLBACK_FEATURES
        draw_features(layer, X, 532, feats, fonts, boxes, 22, 36, max_w=262)

    elif variant == "B":
        max_title_w = 458
        draw_badge(layer, X, 66, badge_text, fonts, boxes)
        top = 116
        if cjk:
            ft, size = fonts.fit("heavy", TITLE_TEXT, 112, max_title_w, stroke_width=5)
            bb = draw_text(layer, "title", X, top, TITLE_TEXT, ft, IVORY, stroke_width=5,
                           stroke_fill=STROKE, shadow=(5, 6, (5, 8, 18, 200)), shadow_blur=4.0, boxes=boxes)
            top = bb[3] + 20
        else:
            ft, size = fonts.fit("heavy", FALLBACK_TITLE_LINES[1], 112, max_title_w, stroke_width=5)
            bb = draw_text(layer, "title0", X, top, FALLBACK_TITLE_LINES[0], ft, IVORY, stroke_width=5,
                           stroke_fill=STROKE, shadow=(5, 6, (5, 8, 18, 200)), shadow_blur=4.0, boxes=boxes)
            bb = draw_text(layer, "title1", X, bb[3] - 6, FALLBACK_TITLE_LINES[1], ft, IVORY, stroke_width=5,
                           stroke_fill=STROKE, shadow=(5, 6, (5, 8, 18, 200)), shadow_blur=4.0, boxes=boxes)
            top = bb[3] + 14
        sub_text = "STARTING INVENTORY BOX" if cjk else FALLBACK_SUBTITLE
        fs, _ = fonts.fit("heavy", sub_text, 26, 458, spacing=3)
        bb = draw_text(layer, "subtitle", X + 2, top, sub_text, fs, SUBTITLE, spacing=3,
                       shadow=(2, 2, (4, 7, 15, 190)))
        boxes.append(("subtitle", (bb[0] - 2, bb[1] - 2, bb[2] + 2, bb[3] + 2)))
        div_y = bb[3] + 18
        draw_divider(layer, X, div_y, 400)
        tag = TAGLINE_TEXT if cjk else FALLBACK_TAGLINE
        ftg, _ = fonts.fit("reg", tag, 24, 420)
        bb = draw_text(layer, "tagline", X, div_y + 20, tag, ftg, (196, 206, 220),
                       shadow=(2, 2, (4, 7, 15, 170)))
        boxes.append(("tagline", (bb[0] - 2, bb[1] - 2, bb[2] + 2, bb[3] + 2)))
        feats = FEATURE_TEXT if cjk else FALLBACK_FEATURES
        draw_features(layer, X, 428, feats, fonts, boxes, 26, 46, max_w=436)

    else:  # C：极简文字
        max_title_w = 396
        draw_badge(layer, X, 66, badge_text, fonts, boxes)
        top = 116
        if cjk:
            ft, size = fonts.fit("heavy", TITLE_TEXT, 112, max_title_w, stroke_width=6)
            bb = draw_text(layer, "title", X, top, TITLE_TEXT, ft, IVORY, stroke_width=6,
                           stroke_fill=STROKE, shadow=(4, 5, (3, 5, 12, 220)), shadow_blur=4.0, boxes=boxes)
            top = bb[3] + 20
        else:
            ft, size = fonts.fit("heavy", FALLBACK_TITLE_LINES[1], 112, max_title_w, stroke_width=6)
            bb = draw_text(layer, "title0", X, top, FALLBACK_TITLE_LINES[0], ft, IVORY, stroke_width=6,
                           stroke_fill=STROKE, shadow=(4, 5, (3, 5, 12, 220)), shadow_blur=4.0, boxes=boxes)
            bb = draw_text(layer, "title1", X, bb[3] - 6, FALLBACK_TITLE_LINES[1], ft, IVORY, stroke_width=6,
                           stroke_fill=STROKE, shadow=(4, 5, (3, 5, 12, 220)), shadow_blur=4.0, boxes=boxes)
            top = bb[3] + 14
        sub_text = "STARTING INVENTORY BOX" if cjk else FALLBACK_SUBTITLE
        fs, _ = fonts.fit("heavy", sub_text, 24, 396, spacing=2)
        bb = draw_text(layer, "subtitle", X + 2, top, sub_text, fs, SUBTITLE, spacing=2,
                       shadow=(2, 2, (4, 7, 15, 190)))
        boxes.append(("subtitle", (bb[0] - 2, bb[1] - 2, bb[2] + 2, bb[3] + 2)))

    return layer, boxes


# ---------------- 单版渲染 ----------------
def render_variant(variant, fonts, version, box_img):
    rng = random.Random({"A": 1101, "B": 2207, "C": 3313}[variant])
    cx, cy = BOX_CENTERS[variant]
    box_x, box_y = cx - BOX_SIZE // 2, cy - BOX_SIZE // 2
    box_bottom = box_y + BOX_SIZE
    box_rect = (box_x, box_y, box_x + BOX_SIZE, box_bottom)
    gap = 14
    glove_cell = 8
    glove_y = box_bottom + gap - glove_cell      # 指尖行 row=1 → 距箱底 14px

    # 1) 背景与空间站剪影
    if variant == "C":
        bg = make_bg((640, 330), 0.55, top=(3, 8, 17), bot=(6, 11, 20), seed=3313)
        vignette = 0.74
    elif variant == "A":
        bg = make_bg((640, 330), 0.95, seed=1101)
        vignette = 0.62
    else:
        bg = make_bg((866, 360), 0.92, seed=2207)
        vignette = 0.62
    add_station(bg, variant)

    # 2) 圣光：9–13 道不规则光柱（单层 8–15% 不透明度）+ 淡光锥
    if variant == "A":
        origin = (640, -80)
        rays = [
            (-24, 2.0, 22, IVORY), (-19, 3.2, 28, GOLD), (-15, 1.6, 24, IVORY),
            (-11, 2.6, 30, GOLD), (-7, 1.4, 26, IVORY), (-4, 2.2, 34, GOLD),
            (0, 3.4, 38, IVORY), (3, 1.7, 30, GOLD), (7, 2.6, 26, IVORY),
            (11, 1.5, 32, GOLD), (15, 3.0, 24, IVORY), (19, 1.8, 28, GOLD),
            (24, 2.4, 22, IVORY),
        ]
        cone = [(640 - math.tan(math.radians(24)) * 840, 760),
                (640 + math.tan(math.radians(24)) * 840, 760)]
        add_rays(bg, origin, rays, cone_pts=cone, cone_alpha=12)
    elif variant == "B":
        origin = (900, -90)
        rays = [
            (-33, 2.4, 24, IVORY), (-27, 1.8, 28, GOLD), (-21, 3.0, 26, IVORY),
            (-16, 2.0, 32, GOLD), (-11, 1.5, 30, IVORY), (-7, 2.6, 36, GOLD),
            (-3, 3.2, 38, IVORY), (1, 1.8, 30, GOLD), (6, 2.8, 34, IVORY),
            (12, 1.6, 26, GOLD), (19, 2.4, 22, IVORY),
        ]
        cone = [(900 - math.tan(math.radians(33)) * 900, 780),
                (900 + math.tan(math.radians(19)) * 900, 780)]
        add_rays(bg, origin, rays, cone_pts=cone, cone_alpha=10)
    else:
        origin = (640, -90)
        rays = [
            (-22, 2.2, 26, IVORY), (-17, 3.0, 32, GOLD), (-12, 1.8, 28, IVORY),
            (-8, 2.6, 34, GOLD), (-4, 1.5, 30, IVORY), (0, 3.2, 38, GOLD_LIGHT),
            (4, 1.5, 30, IVORY), (8, 2.6, 34, GOLD), (12, 1.8, 28, IVORY),
            (17, 3.0, 32, GOLD), (22, 2.2, 26, IVORY),
        ]
        cone = [(640 - math.tan(math.radians(22)) * 830, 760),
                (640 + math.tan(math.radians(22)) * 830, 760)]
        add_rays(bg, origin, rays, cone_pts=cone, cone_alpha=10)

    # 3) 光晕 / 蚀环
    if variant == "A":
        add_halo(bg, (640, 320),
                 glows=[(260, 205, GOLD, 10), (215, 170, GOLD, 12),
                        (170, 135, GOLD_LIGHT, 12), (120, 95, GOLD, 10)],
                 rings=[(214, 176, GOLD, 110, 4), (190, 156, CYAN_PALE, 75, 4)])
    elif variant == "B":
        add_halo(bg, (866, 327),
                 glows=[(245, 195, GOLD, 10), (200, 160, GOLD, 12),
                        (160, 128, GOLD_LIGHT, 12), (110, 88, GOLD, 10)],
                 rings=[(206, 166, GOLD, 110, 4), (182, 146, CYAN_PALE, 70, 4)])
    else:
        add_eclipse(bg, (640, 320))

    bg = apply_vignette(bg, vignette)
    bg = apply_bottom_fade(bg)
    img = bg.copy()

    # 4) 悬浮缝隙辉光（箱底与指尖之间 14px）
    add_gap_glow(img, cx, box_bottom + gap // 2)

    # 5) 主视觉箱子
    img.paste(box_img, (box_x, box_y), box_img)

    # 6) 手套
    if variant == "A":
        g_left = build_glove(glove_cell, mirror=False, shear=0.0)
        g_right = build_glove(glove_cell, mirror=True, shear=0.0)
        gb1 = paste_glove(img, g_left, cx - 144 - 18 * glove_cell, glove_y)
        gb2 = paste_glove(img, g_right, cx + 144 - 18 * glove_cell, glove_y)
    elif variant == "B":
        g_left = build_glove(glove_cell, mirror=False, shear=0.55)
        g_right = build_glove(glove_cell, mirror=True, shear=0.55)
        gb1 = paste_glove(img, g_left, cx - 144 - 18 * glove_cell, glove_y)
        gb2 = paste_glove(img, g_right, cx + 144 - 18 * glove_cell, glove_y)
    else:
        g_left = build_glove(glove_cell, mirror=False, shear=0.0)
        g_right = build_glove(glove_cell, mirror=True, shear=0.0)
        gb1 = paste_glove(img, g_left, cx - 144 - 18 * glove_cell, glove_y)
        gb2 = paste_glove(img, g_right, cx + 144 - 18 * glove_cell, glove_y)
    glove_boxes = [gb1, gb2]

    # 7) 文字层（先画到透明层，校验后再叠到粒子上方）
    text_layer, boxes = build_text_layer(variant, fonts, version)

    # 8) 粒子：~40–55 尘粒 + 5 颗四芒星，避开文字/箱子/手套
    avoid = [box_rect] + glove_boxes + [bb for _, bb in boxes]
    if variant == "A":
        def region(r):
            y = r.uniform(44, 640)
            spread = 70 + (y + 80) * 0.34
            return int(640 + r.uniform(-spread, spread)), int(y)
        motes = 50
    elif variant == "B":
        def region(r):
            t = r.uniform(0, 1)
            x = 900 - 360 * t + r.uniform(-170 - 40 * t, 170 + 40 * t)
            return int(max(560, min(1240, x))), int(-20 + 690 * t)
        motes = 48
    else:
        def region(r):
            y = r.uniform(44, 640)
            spread = 64 + (y + 90) * 0.32
            return int(640 + r.uniform(-spread, spread)), int(y)
        motes = 46
    n_motes, n_stars = add_particles(img, region, rng, motes, 5, avoid)

    img.paste(text_layer, (0, 0), text_layer)

    # 9) 校验
    problems = []
    for name, bb in boxes:
        if bb[0] < SAFE_MARGIN or bb[1] < SAFE_MARGIN or bb[2] > W - SAFE_MARGIN or bb[3] > H - SAFE_MARGIN:
            problems.append(f"text '{name}' outside {SAFE_MARGIN}px safe area: {bb}")
        if _overlap(bb, box_rect):
            problems.append(f"text '{name}' overlaps box rect {box_rect}: {bb}")
        for gi, gb in enumerate(glove_boxes):
            if _overlap(bb, gb):
                problems.append(f"text '{name}' overlaps glove{gi} {gb}: {bb}")
    if not (box_rect[0] >= 0 and box_rect[2] <= W and box_rect[1] >= 0 and box_rect[3] <= H):
        problems.append(f"box rect out of canvas: {box_rect}")
    if gap < 10 or gap > 16:
        problems.append(f"levitation gap {gap}px not in 10-16px")
    if problems:
        raise AssertionError(f"[{variant}] " + "; ".join(problems))

    info = {
        "variant": variant,
        "box_rect": box_rect,
        "glove_boxes": glove_boxes,
        "gap": gap,
        "motes": n_motes,
        "stars": n_stars,
        "boxes": boxes,
    }
    return img, info


def verify_png(path):
    im = Image.open(path)
    im.load()
    info = {
        "path": str(path),
        "size": im.size,
        "mode": im.mode,
        "format": im.format,
        "bytes": path.stat().st_size,
        "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
    }
    if im.size != (W, H) or im.mode != "RGB" or im.format != "PNG":
        raise AssertionError(f"输出不合规: {info}")
    return info


def main():
    fonts = Fonts()
    version, game = read_manifest()
    box_img = make_hero_box()
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    print(f"fonts: cjk_ok={fonts.cjk_ok} heavy={fonts.paths['heavy']} reg={fonts.paths['reg']} "
          f"mono={fonts.paths['mono']} monob={fonts.paths['monob']}")
    print(f"manifest: version={version} game={game}  hero=物品初始箱子_32.png -> {BOX_SIZE}px NEAREST(10x)")

    outputs = {}
    for variant in ("A", "B", "C"):
        img, info = render_variant(variant, fonts, version, box_img)
        out_path = OUT_DIR / f"preview_{variant}.png"
        img.convert("RGB").save(out_path, "PNG", optimize=True)
        outputs[variant] = out_path
        vi = verify_png(out_path)
        print(f"\n[{variant}] {vi['path']}")
        print(f"  {vi['size'][0]}x{vi['size'][1]} {vi['mode']} {vi['format']} {vi['bytes']} bytes sha256={vi['sha256'][:16]}")
        print(f"  box={info['box_rect']} gap={info['gap']}px gloves={info['glove_boxes']}")
        print(f"  motes={info['motes']} stars={info['stars']}")
        for name, bb in info["boxes"]:
            print(f"  text {name:9s} bbox={bb}")

    final_src = outputs[FINAL_VARIANT]
    final_path = OUT_DIR / "preview.png"
    final_path.write_bytes(final_src.read_bytes())
    vi = verify_png(final_path)
    print(f"\n[placeholder] preview.png <- preview_{FINAL_VARIANT}.png  {vi['bytes']} bytes sha256={vi['sha256'][:16]}")
    assert vi["sha256"] == hashlib.sha256(final_src.read_bytes()).hexdigest()


if __name__ == "__main__":
    main()
