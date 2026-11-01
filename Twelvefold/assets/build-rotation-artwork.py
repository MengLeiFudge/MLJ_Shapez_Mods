"""沿用既有旋转器的原版素材和角标样式，补齐 ±120°、±150° 图片。"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ASSETS = Path(__file__).resolve().parent
SCALE = 4
FONT = ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf', 26 * SCALE)
VARIANTS = [('rotate4', 4), ('rotateMinus4', -4), ('rotate5', 5), ('rotateMinus5', -5)]

for name, steps in VARIANTS:
    source = 'rotater-ccw' if steps < 0 else 'rotater'
    for suffix in ['', '-blueprint']:
        with Image.open(ASSETS / 'vanilla' / (source + suffix + '.png')) as original:
            image = original.convert('RGBA').resize((192 * SCALE, 192 * SCALE), Image.Resampling.LANCZOS)
        # 只叠加角标，保留原机身、阴影、旋转标识和上下物料接口。
        ImageDraw.Draw(image).text(
            (177 * SCALE, 178 * SCALE), str(abs(steps) * 30) + '°', font=FONT, anchor='rs',
            fill=(46, 145, 192, 255) if suffix else (100, 102, 110, 255),
        )
        image.resize((192, 192), Image.Resampling.LANCZOS).save(ASSETS / 'twelvefold' / (name + suffix + '.png'))
