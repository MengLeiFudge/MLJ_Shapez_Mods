"""以既有原版适配机身生成电路切割、消缝机，只加切角标识和左侧信号口。"""
from pathlib import Path
from PIL import Image, ImageDraw

ASSETS = Path(__file__).resolve().parent
OUTPUT = ASSETS / 'twelvefold'
SCALE = 4


def add_cut(image, points, width, ink):
    overlay = Image.new('RGBA', (192 * SCALE, 192 * SCALE))
    ImageDraw.Draw(overlay).line([(x * SCALE, y * SCALE) for x, y in points], fill=ink, width=width * SCALE)
    image.alpha_composite(overlay.resize((192, 192), Image.Resampling.LANCZOS))


for name, source in [('templateCut', 'seamCut'), ('templateErase', 'seamErase')]:
    for suffix in ['', '-blueprint']:
        with Image.open(OUTPUT / (source + suffix + '.png')) as original:
            image = original.convert('RGBA')
        if name == 'templateCut':
            ink = image.getpixel((96, 80))
            add_cut(image, [(96, 69), (128, 101)], 4, ink)
        # 复用原版晶体管向右的信号入口，位置对应本机左侧端口。
        with Image.open(ASSETS / 'vanilla' / ('transistor' + suffix + '.png')) as transistor:
            inlet = transistor.convert('RGBA').crop((0, 57, 28, 88)).resize((37, 41), Image.Resampling.LANCZOS)
        image.alpha_composite(inlet, (0, 76))
        image.save(OUTPUT / (name + suffix + '.png'))

with Image.open(OUTPUT / 'seamCut-icon.png') as original:
    icon = original.convert('RGBA')
add_cut(icon, [(96, 24), (168, 96)], 9, (100, 102, 110, 255))
icon.save(OUTPUT / 'templateCut-icon.png')
