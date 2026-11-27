"""从已提取的原版贴图生成电路标识；只替换指定矩形内的像素。"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[3]
SOURCE = ROOT / '.codex/reference/shapez/sprites'
OUTPUT = Path(__file__).parent / 'twelvefold'
SCALE = 4
FONT = '/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf'


def symbol_patch(base, box, blueprint):
    """按原图背景色绘制局部标识，并保持原图的尺寸、外壳和接口。"""
    x0, y0, x1, y1 = box
    background = base.getpixel((35,85))
    patch = Image.new('RGBA', ((x1-x0)*SCALE, (y1-y0)*SCALE), background)
    draw = ImageDraw.Draw(patch)
    ink = (86, 166, 216, 220) if blueprint else (100, 102, 110, 255)
    fill = (108, 208, 255, 190) if blueprint else (145, 148, 158, 255)

    def coords(points):
        return [((x-x0)*SCALE, (y-y0)*SCALE) for x, y in points]

    def circle(box, color=fill, width=4):
        draw.ellipse(coords([(box[0],box[1]),(box[2],box[3])]), fill=color, outline=ink, width=width*SCALE)

    circle((44,70,90,114), background)
    font = ImageFont.truetype(FONT, 30*SCALE)
    draw.text(coords([(67,92)])[0], 'R', font=font, fill=ink, anchor='mm')
    base.paste(patch.resize((x1-x0,y1-y0), Image.Resampling.LANCZOS), (x0,y0))


for kind, suffix in [('buildings',''),('blueprints','-blueprint')]:
    blueprint = kind == 'blueprints'
    base = Image.open(SOURCE/kind/'constant_signal.png').convert('RGBA')
    box = (38,64,108,117)
    symbol_patch(base, box, blueprint)
    base.save(OUTPUT/('target1'+suffix+'.png'))
    for name, template in [('nand','logic_gate'),('nor','logic_gate-or'),('xnor','logic_gate-xor')]:
        base = Image.open(SOURCE/kind/(template+'.png')).convert('RGBA')
        draw = ImageDraw.Draw(base)
        ink = (86,166,216,220) if blueprint else (100,102,110,255)
        # 反相横线位于原门标识上方；不改变原版接口与外壳。
        draw.rounded_rectangle((60,62,83,66), radius=2, fill=ink)
        base.save(OUTPUT/(name+suffix+'.png'))
        print(name+suffix, 'template='+template, 'added inversion bar')
