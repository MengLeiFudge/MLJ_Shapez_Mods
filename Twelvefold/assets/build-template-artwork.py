"""复用原版及既有适配机身，生成实体和虚拟批量切割、消缝机素材。"""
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

# 虚拟加工沿用原版虚拟染色的底入、右入、顶出，只替换中央滚筒标识。
for name in ['simulateTemplateCut', 'simulateTemplateErase']:
    for suffix in ['', '-blueprint']:
        with Image.open(ASSETS / 'vanilla' / ('virtual_processor-painter' + suffix + '.png')) as original:
            image = original.convert('RGBA')
        x0, y0, x1, y1 = 48, 62, 97, 108
        patch = Image.new('RGBA', ((x1 - x0) * SCALE, (y1 - y0) * SCALE), image.getpixel((35, 85)))
        draw = ImageDraw.Draw(patch)
        point = lambda x, y: ((x - x0) * SCALE, (y - y0) * SCALE)
        ink = (86, 166, 216, 220) if suffix else (100, 102, 110, 255)
        fill = (108, 208, 255, 190) if suffix else (145, 148, 158, 255)
        draw.ellipse([point(55, 67), point(89, 101)], fill=fill, outline=ink, width=3 * SCALE)
        if name == 'simulateTemplateCut':
            draw.line([point(72, 68), point(72, 84)], fill=ink, width=3 * SCALE)
            draw.line([point(72, 68), point(88, 84)], fill=ink, width=3 * SCALE)
        else:
            for points in [[(58, 82), (68, 82)], [(64, 78), (68, 82), (64, 86)],
                           [(86, 82), (76, 82)], [(80, 78), (76, 82), (80, 86)]]:
                draw.line([point(x, y) for x, y in points], fill=ink, width=2 * SCALE, joint='curve')
        image.paste(patch.resize((x1 - x0, y1 - y0), Image.Resampling.LANCZOS), (x0, y0))
        image.save(OUTPUT / (name + suffix + '.png'))
