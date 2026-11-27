"""沿用原版旋转机身，添加实体角标及两台定角虚拟旋转机。"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont, ImageOps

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


for name, ccw in [('simulateRotateCW', False), ('simulateRotateCCW', True)]:
    for suffix in ['', '-blueprint']:
        with Image.open(ASSETS / 'vanilla' / f'virtual_processor-rotater{suffix}.png') as original:
            image = original.convert('RGBA')
        # 只反转圆形箭头，上下信号口及指示灯沿用原版。
        if ccw:
            box = (54, 84, 90, 119)
            image.paste(ImageOps.mirror(image.crop(box)), box[:2])
        image.save(ASSETS / 'twelvefold' / f'{name}{suffix}.png')
