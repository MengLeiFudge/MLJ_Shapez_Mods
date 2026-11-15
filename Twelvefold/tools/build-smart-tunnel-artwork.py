#!/usr/bin/env python3
"""保留SI六种智能端口，在机身填色区域使用原版两级隧道配色。"""
from pathlib import Path
from typing import cast
from PIL import Image, ImageFilter

ASSETS = Path(__file__).resolve().parents[1] / 'assets'
DESTINATION = ASSETS / 'smart-tunnel'
DESTINATION.mkdir(exist_ok=True)
BASE = (211, 215, 223)
OUTLINE = (100, 102, 110)
PALETTES = {1: (121, 122, 128), 2: (240, 244, 253)}
for variant in range(6):
    original = Image.open(ASSETS / f'industries/smart-tunnel-{variant}.png').convert('RGBA')
    # 包含底色边缘与轮廓混合的抗锯齿像素，避免只替换纯色留下亮边。
    body = Image.new('L', original.size)
    rgba = cast(list[tuple[int, int, int, int]], original.get_flattened_data())
    body.putdata([255 if pixel[:3] == BASE and pixel[3] else 0 for pixel in rgba])
    body = body.filter(ImageFilter.MaxFilter(3))
    for tier, color in PALETTES.items():
        source = original.copy()
        pixels = source.load()
        assert pixels is not None
        for y in range(source.height):
            for x in range(source.width):
                r, g, b, alpha = cast(tuple[int, int, int, int], pixels[x, y])
                if not alpha or not body.getpixel((x, y)):
                    continue
                fraction = (r - OUTLINE[0]) / (BASE[0] - OUTLINE[0])
                expected = tuple(a + fraction * (b - a) for a, b in zip(OUTLINE, BASE))
                if 0 <= fraction <= 1 and max(abs(a - b) for a, b in zip((r, g, b), expected)) <= 1.5:
                    pixels[x, y] = (*tuple(round(a + fraction * (b - a)) for a, b in zip(OUTLINE, color)), alpha)
        source.save(DESTINATION / f'tier{tier}-{variant}.png')
