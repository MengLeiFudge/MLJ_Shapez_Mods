"""在原版旋转器机身上绘制分档弧形箭头，并生成两台定角虚拟旋转机。"""
from math import cos, radians, sin
from pathlib import Path
from PIL import Image, ImageDraw, ImageOps

ASSETS = Path(__file__).resolve().parent
SIZE = 144
SCALE = 4
VARIANTS = [
    ('rotate', 'rotateCCW', 30, (164, 169, 182, 255)),
    ('rotate2', 'rotateMinus2', 60, (120, 184, 248, 255)),
    ('rotate3', 'rotateMinus3', 90, (245, 200, 90, 255)),
    ('rotate4', 'rotateMinus4', 120, (242, 140, 107, 255)),
    ('rotate5', 'rotateMinus5', 150, (186, 148, 244, 255)),
    ('rotate6', None, 180, (126, 224, 180, 255)),
]


def clean_body(suffix):
    with Image.open(ASSETS / 'vanilla' / f'rotater{suffix}.png') as source:
        body = source.convert('RGBA')
    ImageDraw.Draw(body).rectangle((33, 44, 112, 113), fill=body.getpixel((25, 72)))
    return body.resize((SIZE * SCALE, SIZE * SCALE), Image.Resampling.LANCZOS)


def draw_arc_arrow(body, angle, fill, ccw, blueprint):
    cx, cy = 70 * SCALE, 79 * SCALE
    radius = 26.5 * SCALE
    outer = radius + 6.8 * SCALE
    inner = radius - 6.8 * SCALE
    stroke = int(4.2 * SCALE)

    def point(distance, degrees):
        theta = radians(degrees)
        return cx + distance * cos(theta), cy + distance * sin(theta)

    track, tick, outline, shadow = (192, 197, 210, 220), (140, 145, 158, 235), (100, 102, 110, 255), (180, 185, 198, 120)
    if blueprint:
        track, tick, outline, shadow = (85, 169, 214, 220), (64, 152, 201, 235), (46, 128, 178, 255), (61, 139, 190, 120)
        fill = (164, 222, 250, 255)

    overlay = Image.new('RGBA', body.size)
    draw = ImageDraw.Draw(overlay)
    circle = (cx - radius, cy - radius, cx + radius, cy + radius)
    draw.ellipse(circle, outline=track, width=int(3.8 * SCALE))
    start = -90.0
    turn = -1 if ccw else 1
    end = start + turn * angle
    draw.pieslice(circle, *sorted((start, end)), fill=(*fill[:3], 115))
    draw.line([point(inner - 1.5 * SCALE, start), point(outer + 1.5 * SCALE, start)], fill=tick, width=int(2.6 * SCALE))

    # 箭尖落在实际旋转终点，箭身预留箭头宽度。
    body_end = end - turn * min(24.0, angle * 0.65)
    sweep = body_end - start
    steps = max(14, int(abs(sweep) / 2))
    outer_arc = [point(outer, start + sweep * i / steps) for i in range(steps + 1)]
    inner_arc = [point(inner, body_end - sweep * i / steps) for i in range(steps + 1)]
    head_width = 12.2 * SCALE
    head_base = body_end + turn * 2.0
    head = [point(radius + head_width, head_base), point(radius, end), point(radius - head_width, head_base)]
    arrow = outer_arc + head + inner_arc
    offset = int(2.2 * SCALE)
    draw.polygon([(x + offset, y + offset) for x, y in arrow], fill=shadow)
    draw.polygon(arrow, fill=fill)
    draw.line(arrow + arrow[:1], fill=outline, width=stroke, joint='curve')
    for x, y in [outer_arc[0], *head, inner_arc[-1]]:
        r = stroke / 2
        draw.ellipse((x - r, y - r, x + r, y + r), fill=outline)
    pivot = 3.2 * SCALE
    draw.ellipse((cx - pivot, cy - pivot, cx + pivot, cy + pivot), fill=outline)
    return Image.alpha_composite(body, overlay).resize((192, 192), Image.Resampling.LANCZOS)


for suffix in ['', '-blueprint']:
    body = clean_body(suffix)
    for clockwise, counterclockwise, angle, color in VARIANTS:
        for name, ccw in [(clockwise, False), (counterclockwise, True)]:
            if name:
                image = draw_arc_arrow(body, angle, color, ccw, bool(suffix))
                image.save(ASSETS / 'twelvefold' / f'{name}{suffix}.png')

for name, ccw in [('simulateRotateCW', False), ('simulateRotateCCW', True)]:
    for suffix in ['', '-blueprint']:
        with Image.open(ASSETS / 'vanilla' / f'virtual_processor-rotater{suffix}.png') as original:
            image = original.convert('RGBA')
        # 只反转圆形箭头，上下信号口及指示灯沿用原版。
        if ccw:
            box = (54, 84, 90, 119)
            image.paste(ImageOps.mirror(image.crop(box)), box[:2])
        image.save(ASSETS / 'twelvefold' / f'{name}{suffix}.png')
