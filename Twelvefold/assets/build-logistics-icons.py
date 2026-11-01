"""按原版平衡器菜单的曲线、箭头和灰色描边生成三路合并／分离图标。"""
from collections import Counter
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

ASSETS = Path(__file__).resolve().parent
SCALE = 4
SIZE = 128
with Image.open(ASSETS / "vanilla/balancer-icon.png") as source:
    colors = Counter(color for color in source.convert("RGBA").get_flattened_data() if color[3] == 255)
FILL, OUTLINE = [color for color, _ in colors.most_common(2)]


def curve(draw, points):
    """三次曲线连续接入主干；各通路先合并遮罩，再统一描边。"""
    samples = []
    for index in range(65):
        t = index / 64
        weights = [(1 - t) ** 3, 3 * (1 - t) ** 2 * t, 3 * (1 - t) * t ** 2, t ** 3]
        samples.append(tuple(round(sum(weight * point[axis] for weight, point in zip(weights, points)) * SCALE) for axis in range(2)))
    draw.line(samples, fill=255, width=14 * SCALE, joint="curve")


def arrow(draw, x):
    draw.polygon([(x * SCALE, 12 * SCALE), ((x - 16) * SCALE, 32 * SCALE), ((x + 16) * SCALE, 32 * SCALE)], fill=255)


for name in ["merge", "split"]:
    mask = Image.new("L", (SIZE * SCALE, SIZE * SCALE))
    draw = ImageDraw.Draw(mask)
    draw.line([(64 * SCALE, 27 * SCALE), (64 * SCALE, 116 * SCALE)], fill=255, width=14 * SCALE)
    arrow(draw, 64)
    for x in [24, 104]:
        if name == "merge":
            curve(draw, [(x, 116), (x, 66), (64, 80), (64, 43)])
        else:
            curve(draw, [(64, 94), (64, 57), (x, 72), (x, 27)])
            arrow(draw, x)
    # 与原版相同的深灰外框；交汇处没有相互覆盖的内边框。
    outline = mask.filter(ImageFilter.MaxFilter(2 * 3 * SCALE + 1))
    image = Image.new("RGBA", mask.size)
    image.paste(OUTLINE, mask=outline)
    image.paste(FILL, mask=mask)
    image.resize((192, 192), Image.Resampling.LANCZOS).save(ASSETS / "twelvefold" / f"{name}-icon.png")
