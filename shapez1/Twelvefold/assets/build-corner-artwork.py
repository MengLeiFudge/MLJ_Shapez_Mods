"""选区切角与补角器复用原版虚拟染色机身，只替换中央功能符号。"""
from math import sin, cos, pi
from pathlib import Path
from PIL import Image, ImageDraw

ASSETS = Path(__file__).resolve().parent
OUTPUT = ASSETS / 'twelvefold'
SCALE = 4
NODES = {'makeTrimLeft': 'left', 'makeTrimRight': 'right', 'restoreCorners': 'restore'}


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
    draw.polygon(outline, fill=fill if mode == 'restore' else light)
    if mode in ('left', 'right'):
        endpoints = [point(0, 48), arc[-1]] if mode == 'left' else [arc[0], point(24, 96 - 48 * cos(pi / 6))]
        draw.polygon([apex, *endpoints], fill=fill)
        draw.line(endpoints, fill=ink, width=width)
    else:
        draw.line([point(57, 67), point(79, 67)], fill=ink, width=width)
        draw.line([point(68, 56), point(68, 78)], fill=ink, width=width)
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
