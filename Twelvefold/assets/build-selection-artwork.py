"""整图电路沿用原版外壳与接口，只替换功能标识；旧档两格布局单独生成。"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / '.codex/reference/shapez/sprites'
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
}
LEGACY = {
    'maskColor': ('color', 2), 'maskAnd': ('∩', 2), 'maskOr': ('∪', 2),
    'makeSeams': ('seams', 2), 'safeSeams': ('safe', 2), 'integerLess': ('<', 2),
    'maskCount': ('#', 1), 'maskEdges': ('∩', 1),
    'maskVertices': ('∪', 1), 'makeGeometry': ('piece', 2),
}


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
    else:
        font = ImageFont.truetype(FONT, round(min(image.size) * .95))
        draw.text((cx, cy), symbol, font=font, fill=fill, stroke_width=max(1, width//3), stroke_fill=ink, anchor='mm')
    return image.resize(size, Image.Resampling.LANCZOS)


def legacy_body(kind, width, symbol):
    # 延长原版比较器的机身中段，保留左格显示窗；两个输入移动到旧档的两格底部。
    base = Image.open(SOURCE / kind / 'comparator.png').convert('RGBA')
    base.paste((0, 0, 0, 0), (0, 0, 16, 144))
    base.paste((0, 0, 0, 0), (128, 0, 144, 144))
    for x in (16, 120):
        strip = base.crop((x, 48, x+8, 49)).resize((8, 33))
        base.paste(strip, (x, 57))
    result = Image.new('RGBA', (144 * width, 144))
    result.paste(base.crop((0, 0, 100, 144)), (0, 0))
    result.paste(base.crop((100, 0, 101, 144)).resize((144*(width-1)+1, 144)), (100, 0))
    result.paste(base.crop((101, 0, 144, 144)), (101+144*(width-1), 0))
    background = base.getpixel((35, 102))
    result.paste(glyph((48, 30), symbol, kind == 'blueprints', background), (49, 83))
    result.paste(background, (49, 113, 97, 120))
    input_base = Image.open(SOURCE / kind / 'virtual_processor-painter.png').convert('RGBA')
    pin = input_base.crop((56, 109, 88, 144))
    for index in range(width):
        result.paste(pin, (56+144*index, 109), pin)
    return result


for kind, suffix in [('buildings', ''), ('blueprints', '-blueprint')]:
    for name, (template, box, sample, symbol) in TOOLS.items():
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
    for name, (symbol, width) in LEGACY.items():
        legacy_body(kind, width, symbol).save(OUTPUT / ('legacy_'+name+suffix+'.png'))
for name, (_, _, _, symbol) in TOOLS.items():
    glyph((128, 128), symbol).save(OUTPUT / (name+'-icon.png'))
glyph((128, 128), '#').save(OUTPUT / 'legacy_maskCount-icon.png')
print('Generated 20 buildings, 20 blueprints and 11 icons; other legacy icons reuse current tools.')
