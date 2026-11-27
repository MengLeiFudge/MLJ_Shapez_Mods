"""整图电路沿用原版外壳与接口，只替换当前建筑的功能标识。"""
from pathlib import Path
import sys
from PIL import Image, ImageDraw, ImageFont, ImageOps

if len(sys.argv) < 2:
    raise SystemExit('Usage: build-selection-artwork.py <extracted-sprites> [building ...]')
SOURCE = Path(sys.argv[1])
OUTPUT = Path(__file__).parent / 'twelvefold'
FONT = '/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf'
SCALE = 4
# 原图、允许替换的局部区域、取背景色的位置、功能符号。
TOOLS = {
    'maskColor': ('virtual_processor-painter', (48, 62, 97, 108), (35, 85), 'color'),
    'maskPiece': ('virtual_processor-stacker', (48, 76, 96, 113), (35, 85), 'piece'),
    'maskSeams': ('virtual_processor-rotater', (51, 61, 93, 122), (55, 85), 'seams'),
    'maskAnd': ('logic_gate', (51, 64, 94, 108), (42, 91), '∩'),
    'maskOr': ('logic_gate-or', (51, 64, 94, 98), (42, 91), '∪'),
    'maskNot': ('logic_gate-not', (50, 83, 94, 119), (72, 80), '¬'),
    'makeSeams': ('virtual_processor-stacker', (48, 76, 96, 113), (35, 85), 'seams'),
    'safeSeams': ('virtual_processor-painter', (48, 62, 97, 108), (35, 85), 'safe'),
    'compareGreater': ('comparator', (49, 83, 97, 120), (35, 102), '>'),
    'compareLess': ('comparator', (49, 83, 97, 120), (35, 102), '<'),
    'maskContains': ('comparator', (48, 83, 96, 120), (35, 102), '⊇'),
}
SELECTED = set(sys.argv[2:]) or set(TOOLS)
if not SELECTED <= TOOLS.keys():
    raise SystemExit(f'Unknown buildings: {sorted(SELECTED - TOOLS.keys())}')



def glyph(size, symbol, blueprint=False, background=(0, 0, 0, 0)):
    image = Image.new('RGBA', (size[0] * SCALE, size[1] * SCALE), background)
    draw = ImageDraw.Draw(image)
    ink = (86, 166, 216, 220) if blueprint else (100, 102, 110, 255)
    fill = (108, 208, 255, 190) if blueprint else (145, 148, 158, 255)
    cx, cy = image.width / 2, image.height / 2
    r = min(image.size) * .34
    width = max(1, round(min(image.size) * .075))
    if symbol in ('color', 'safe'):
        points = [(cx, cy-r), (cx-r*.7, cy+r*.25), (cx-r*.65, cy+r*.65),
                  (cx, cy+r), (cx+r*.65, cy+r*.65), (cx+r*.7, cy+r*.25)]
        draw.polygon(points, fill=fill)
        draw.line(points + [points[0]], fill=ink, width=width, joint='curve')
        if symbol == 'safe':
            draw.line([(cx-r*.4, cy+r*.25), (cx-r*.1, cy+r*.55), (cx+r*.4, cy-r*.05)],
                      fill=ink, width=width, joint='curve')
    elif symbol == 'piece':
        points = [(cx-r*.7, cy+r), (cx-r*.7, cy-r), (cx+r, cy+r*.1)]
        draw.polygon(points, fill=fill)
        draw.line(points + [points[0]], fill=ink, width=width, joint='curve')
    elif symbol == 'seams':
        draw.ellipse((cx-r, cy-r, cx+r, cy+r), outline=ink, width=width)
        for endpoint in [(cx, cy-r), (cx+r*.87, cy+r*.5), (cx-r*.87, cy+r*.5)]:
            draw.line([(cx, cy), endpoint], fill=ink, width=width)
    elif symbol in ('∩', '∪', '¬'):
        menu = min(size) >= 100
        paired_gate = not menu and symbol in ('∩', '∪')
        text = Image.new('RGBA', (128 * SCALE, 128 * SCALE))
        font = ImageFont.truetype(FONT, 64 * SCALE)
        ImageDraw.Draw(text).text((16 * SCALE, 16 * SCALE), '∩' if paired_gate else symbol, font=font, fill=fill,
                                  stroke_width=4 * SCALE, stroke_fill=ink)
        text = text.crop(text.getbbox())
        extent = (min(size) * .8 if menu else 32) * SCALE
        ratio = extent / max(text.size)
        text = text.resize((round(text.width * ratio), round(text.height * ratio)), Image.Resampling.LANCZOS)
        if paired_gate:
            # 两台机身的替换区域都从 y=64 开始，符号共用 y=81 的中心。
            cy = 17 * SCALE
            if symbol == '∪':
                text = ImageOps.flip(text)
        image.alpha_composite(text, ((image.width - text.width) // 2, int(cy - text.height / 2)))
    else:
        font = ImageFont.truetype(FONT, round(min(image.size) * .95))
        draw.text((cx, cy), symbol, font=font, fill=fill, stroke_width=max(1, width//3), stroke_fill=ink, anchor='mm')
    return image.resize(size, Image.Resampling.LANCZOS)


for kind, suffix in [('buildings', ''), ('blueprints', '-blueprint')]:
    for name, (template, box, sample, symbol) in TOOLS.items():
        if name not in SELECTED:
            continue
        base = Image.open(SOURCE / kind / (template+'.png')).convert('RGBA')
        x0, y0, x1, y1 = box
        patch = glyph((x1-x0, y1-y0), symbol, kind == 'blueprints', base.getpixel(sample))
        if name == 'maskSeams':
            mask = Image.new('L', patch.size, 0)
            inner = [(51,61),(92,61),(92,113),(91,115),(90,118),(89,119),(88,120),(87,121),
                     (56,121),(55,120),(54,119),(53,118),(52,115),(51,113)]
            ImageDraw.Draw(mask).polygon([(x-x0,y-y0) for x,y in inner], fill=255)
            base.paste(patch, (x0, y0), mask)
        else:
            base.paste(patch, (x0, y0))
        base.save(OUTPUT / (name+suffix+'.png'))

for name, (_, _, _, symbol) in TOOLS.items():
    if name in SELECTED:
        glyph((128, 128), symbol).save(OUTPUT / (name+'-icon.png'))
print(f'Generated {len(SELECTED)} buildings, blueprints and icons.')
