"""保留SI超链接线路轮廓与配色，将半透明主体恢复为实色。"""
from pathlib import Path
from PIL import Image

ASSETS = Path(__file__).resolve().parent
# top 使用 SI 的 hyperlink-default_top，left／right 使用同名朝向原图。
VARIANTS = ('hyperline', 'hyperline-left', 'hyperline-right')
for name in VARIANTS:
    with Image.open(ASSETS / 'industries' / f'{name}.png') as source:
        image = source.convert('RGBA')
    # 原图主体alpha为130；同倍率调整抗锯齿边缘，透明画布保持透明。
    image.putalpha(image.getchannel('A').point(lambda alpha: min(255, round(alpha * 255 / 130))))
    image.save(ASSETS / 'twelvefold' / f'{name}.png')
