"""保留SI超链接线路轮廓与配色，将半透明主体恢复为实色。"""
from pathlib import Path
from PIL import Image

ASSETS = Path(__file__).resolve().parent
with Image.open(ASSETS / 'industries' / 'hyperline.png') as source:
    image = source.convert('RGBA')
# 原图主体alpha为130；同倍率调整抗锯齿边缘，透明画布保持透明。
image.putalpha(image.getchannel('A').point(lambda alpha: min(255, round(alpha * 255 / 130))))
image.save(ASSETS / 'twelvefold' / 'hyperline.png')
