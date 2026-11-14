#!/usr/bin/env python3
"""保留SI六种智能端口，在机身填色区域使用原版两级隧道配色。"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ASSETS = Path(__file__).resolve().parents[1] / 'assets'
DESTINATION = ASSETS / 'smart-tunnel'
DESTINATION.mkdir(exist_ok=True)
BASE = (211, 215, 223)
PALETTES = {1: (121, 122, 128), 2: (240, 244, 253)}
# 机身外轮廓、蓝/绿口、箭头和投影均保留；只替换占主体的浅灰底色。
for variant in range(6):
    for tier, color in PALETTES.items():
        source = Image.open(ASSETS / f'industries/smart-tunnel-{variant}.png').convert('RGBA')
        pixels = source.load()
        for y in range(source.height):
            for x in range(source.width):
                r, g, b, alpha = pixels[x, y]
                if alpha and max(abs(a - b) for a, b in zip((r, g, b), BASE)) <= 3:
                    pixels[x, y] = (*color, alpha)
        if tier == 2:
            draw = ImageDraw.Draw(source)
            font = ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf', 28)
            draw.text((160, 164), 'II', font=font, anchor='rs', fill=(100, 102, 110), stroke_width=2, stroke_fill=color)
        source.save(DESTINATION / f'tier{tier}-{variant}.png')
