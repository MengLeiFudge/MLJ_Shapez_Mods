"""选区切角与片型模板复用原版虚拟染色机身，只替换中央功能符号。"""
from math import sin, cos, pi
from pathlib import Path
from PIL import Image, ImageDraw

ASSETS = Path(__file__).resolve().parent
OUTPUT = ASSETS / 'twelvefold'
SCALE = 4
NODES = {'makeTrimLeft': 'left', 'makeTrimRight': 'right', 'geometryTemplate': 'template'}


def glyph(size, mode, blueprint=False, background=(0, 0, 0, 0)):
    image = Image.new('RGBA', (size[0] * SCALE, size[1] * SCALE), background)
    draw = ImageDraw.Draw(image)
    # 30°圆扇及半径1/2切线，与游戏的E/A/D片型一致。
    scale = min(image.size) / 128
    offset = ((image.width - 80 * scale) / 2, (image.height - 96 * scale) / 2)
    point = lambda x, y: (offset[0] + x * scale, offset[1] + y * scale)
    ink = (86, 166, 216, 220) if blueprint else (100, 102, 110, 255)
    fill = (108, 208, 255, 190) if blueprint else (145, 148, 158, 255)
    light = (176, 231, 255, 150) if blueprint else (222, 226, 236, 255)
    width = max(1, round(4 * scale))
    apex = point(0, 96)
    arc = [point(96 * sin(i * pi / 180), 96 - 96 * cos(i * pi / 180)) for i in range(31)]
    outline = [apex, *arc, apex]
    draw.polygon(outline, fill=light)
    if mode in ('left', 'right'):
        endpoints = [point(0, 48), arc[-1]] if mode == 'left' else [arc[0], point(24, 96 - 48 * cos(pi / 6))]
        draw.polygon([apex, *endpoints], fill=fill)
        draw.line(endpoints, fill=ink, width=width)
    else:
        # 原片型图案旁用选区中的有色角和无色角表示筛选。
        draw.polygon([apex, point(0, 48), point(24, 96 - 48 * cos(pi / 6))], fill=fill)
        for y, color in [(31, fill), (63, light)]:
            draw.rounded_rectangle([point(57, y), point(79, y + 22)], radius=4 * scale, fill=color, outline=ink, width=width)
    draw.line(outline, fill=ink, width=width, joint='curve')
    return image.resize(size, Image.Resampling.LANCZOS)


for name, mode in NODES.items():
    for suffix in ['', '-blueprint']:
        with Image.open(ASSETS / 'vanilla' / f'virtual_processor-painter{suffix}.png') as source:
            image = source.convert('RGBA')
        box = (48, 62, 97, 108)
        patch = glyph((box[2] - box[0], box[3] - box[1]), mode, bool(suffix), image.getpixel((35, 85)))
        image.paste(patch, box[:2])
        image.save(OUTPUT / f'{name}{suffix}.png')
    glyph((128, 128), mode).save(OUTPUT / f'{name}-icon.png')
