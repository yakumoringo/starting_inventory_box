# 用途：把「物品初始箱子」原图处理成游戏贴图（32×32，2×2 格），并生成带像素齿轮的「机器初始箱子」贴图。
# 输入：同目录 物品初始箱子.png（2048×2048 RGBA 原图）。
# 输出：同目录 物品初始箱子_32.png、机器初始箱子_32.png、机器初始箱子_512预览.png；以及 artifacts/current/Textures/Items 下的游戏贴图副本。

import os
import math
import shutil
from PIL import Image, ImageEnhance

HERE = os.path.dirname(os.path.abspath(__file__))
OUT_SIZE = 32
SRC_ITEM = os.path.join(HERE, "物品初始箱子.png")
OUT_ITEM = os.path.join(HERE, "物品初始箱子_32.png")
OUT_MACHINE = os.path.join(HERE, "机器初始箱子_32.png")
OUT_MACHINE_PREVIEW = os.path.join(HERE, "机器初始箱子_512预览.png")
GAME_ITEMS_DIR = os.path.join(os.path.dirname(HERE), "artifacts", "current", "Textures", "Items")
ITEM_KEY = "starting_inventory_box_items.png"
MACHINE_KEY = "starting_inventory_box_machines.png"


def load_source():
    """裁到不透明包围盒、居中成正方形，再缩到 32×32 并保持硬边像素风。"""
    image = Image.open(SRC_ITEM).convert("RGBA")
    bbox = image.getbbox()
    if bbox is None:
        raise SystemExit("原图为空（没有不透明像素）")
    crop = image.crop(bbox)
    side = max(crop.size)
    square = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    square.paste(crop, ((side - crop.width) // 2, (side - crop.height) // 2))
    small = square.resize((OUT_SIZE, OUT_SIZE), Image.Resampling.LANCZOS)
    rgb = ImageEnhance.Contrast(small.convert("RGB")).enhance(1.12)
    rgb = ImageEnhance.Color(rgb).enhance(1.10)
    alpha = small.getchannel("A").point(lambda value: 255 if value >= 128 else 0)
    result = rgb.convert("RGBA")
    result.putalpha(alpha)
    return result


def draw_gear(base):
    """在箱子正中央叠一个 8 齿像素齿轮（无抗锯齿，深色描边，左上高光右下阴影）。"""
    cx = cy = OUT_SIZE / 2.0
    mask = {}
    for y in range(OUT_SIZE):
        for x in range(OUT_SIZE):
            dx = (x + 0.5) - cx
            dy = (y + 0.5) - cy
            radius = math.hypot(dx, dy)
            angle = math.atan2(dy, dx)
            in_root = radius <= 5.2
            in_tooth = radius <= 7.8 and math.cos(8.0 * angle) > 0.05
            in_hole = radius <= 1.9
            if (in_root or in_tooth) and not in_hole:
                mask[(x, y)] = (dx, dy, radius)

    outline = set()
    for x, y in mask:
        for ox in (-1, 0, 1):
            for oy in (-1, 0, 1):
                px, py = x + ox, y + oy
                if (px, py) not in mask and 0 <= px < OUT_SIZE and 0 <= py < OUT_SIZE:
                    outline.add((px, py))

    result = base.copy()
    pixels = result.load()
    for x, y in outline:
        pixels[x, y] = (35, 36, 44, 255)
    for (x, y), (dx, dy, radius) in mask.items():
        if dx + dy < -3.0:
            color = (215, 220, 228, 255)
        elif dx + dy > 3.0:
            color = (104, 109, 120, 255)
        else:
            color = (166, 172, 184, 255)
        if radius > 7.1:
            color = (70, 73, 84, 255)
        pixels[x, y] = color
    for y in range(OUT_SIZE):
        for x in range(OUT_SIZE):
            dx = (x + 0.5) - cx
            dy = (y + 0.5) - cy
            if math.hypot(dx, dy) <= 1.9:
                pixels[x, y] = (32, 33, 40, 255)
    return result


def main():
    if not os.path.isfile(SRC_ITEM):
        raise SystemExit("缺少原图：" + SRC_ITEM)
    item = load_source()
    machine = draw_gear(item)
    item.save(OUT_ITEM)
    machine.save(OUT_MACHINE)
    machine.resize((512, 512), Image.Resampling.NEAREST).save(OUT_MACHINE_PREVIEW)

    os.makedirs(GAME_ITEMS_DIR, exist_ok=True)
    shutil.copyfile(OUT_ITEM, os.path.join(GAME_ITEMS_DIR, ITEM_KEY))
    shutil.copyfile(OUT_MACHINE, os.path.join(GAME_ITEMS_DIR, MACHINE_KEY))
    print("已生成：" + OUT_ITEM)
    print("已生成：" + OUT_MACHINE)
    print("已生成：" + OUT_MACHINE_PREVIEW)
    print("已同步游戏贴图：" + GAME_ITEMS_DIR)


if __name__ == "__main__":
    main()
