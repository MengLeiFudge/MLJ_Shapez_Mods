"""从已提取的原版贴图生成电路标识；只替换指定矩形内的像素。"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / '.codex/reference/shapez/sprites'
OUTPUT = Path(__file__).parent / 'twelvefold'
SCALE = 4
FONT = '/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf'


def symbol_patch(base, box, name, blueprint):
    """按原图背景色绘制局部标识，并保持原图的尺寸、外壳和接口。"""
    x0, y0, x1, y1 = box
    background = base.getpixel((110,85) if name == 'simulateSwap' else (55,85) if name.startswith(('analyze','simulate')) else (35,85))
    patch = Image.new('RGBA', ((x1-x0)*SCALE, (y1-y0)*SCALE), background)
    draw = ImageDraw.Draw(patch)
    ink = (86, 166, 216, 220) if blueprint else (100, 102, 110, 255)
    fill = (108, 208, 255, 190) if blueprint else (145, 148, 158, 255)

    def coords(points):
        return [((x-x0)*SCALE, (y-y0)*SCALE) for x, y in points]

    def line(points, width=4):
        draw.line(coords(points), fill=ink, width=width*SCALE, joint='curve')

    def circle(box, color=fill, width=4):
        draw.ellipse(coords([(box[0],box[1]),(box[2],box[3])]), fill=color, outline=ink, width=width*SCALE)

    if name.startswith('target'):
        circle((44,70,90,114), background)
        font = ImageFont.truetype(FONT, 30*SCALE)
        draw.text(coords([(67,92)])[0], 'R', font=font, fill=ink, anchor='mm')
        small = ImageFont.truetype(FONT, 11*SCALE)
        draw.text(coords([(98,104)])[0], 'I' if name == 'target1' else 'II', font=small, fill=ink, anchor='mm')
    elif name in ('analyzePiece', 'simulateTrimLeft', 'simulateTrimRight'):
        # 顶部右侧 30° 扇形及其两种单侧切削，方向与实体加工一致。
        if name == 'simulateTrimLeft':
            points = [(60,113),(60,91),(82,75)]
        elif name == 'simulateTrimRight':
            points = [(60,113),(60,69),(71,94)]
        else:
            points = [(60,113),(60,69),(66,69),(72,71),(77,73),(82,75)]
        draw.polygon(coords(points), fill=fill)
        line(points+[points[0]])
    elif name == 'analyzeColor':
        points = [(72,75),(59,96),(60,103),(66,109),(78,109),(84,103),(85,96)]
        draw.polygon(coords(points), fill=fill)
        line(points+[points[0]])
    elif name == 'simulateSwap':
        line([(72,77),(105,77),(98,70)])
        line([(105,94),(72,94),(79,101)])
    else:
        circle((55,76,89,110), background)
        if name in ('analyzeSeam', 'simulateSeamCut'):
            line([(72,77),(72,94)])
        else:
            line([(59,91),(68,91),(64,86)])
            line([(85,91),(76,91),(80,86)])
    patch = patch.resize((x1-x0,y1-y0), Image.Resampling.LANCZOS)
    if name.startswith(('analyze', 'simulate')) and name != 'simulateSwap':
        # 只覆盖原机身内侧；底部圆角和描边不能被矩形背景填平。
        mask = Image.new('L', (x1-x0,y1-y0), 0)
        inner = [(51,61),(92,61),(92,113),(91,115),(90,118),(89,119),(88,120),(87,121),
                 (56,121),(55,120),(54,119),(53,118),(52,115),(51,113)]
        ImageDraw.Draw(mask).polygon([(x-x0,y-y0) for x,y in inner], fill=255)
        base.paste(patch, (x0,y0), mask)
    else:
        base.paste(patch, (x0,y0))


for kind, suffix in [('buildings',''),('blueprints','-blueprint')]:
    blueprint = kind == 'blueprints'
    for name in ['analyzePiece','analyzeColor','analyzeSeam','simulateSeamCut','simulateSeamErase',
                 'simulateTrimLeft','simulateTrimRight','simulateSwap','target1','target2']:
        target = name.startswith('target')
        template = 'constant_signal' if target else 'virtual_processor-painter' if name == 'simulateSwap' else 'virtual_processor-rotater'
        base = Image.open(SOURCE/kind/(template+'.png')).convert('RGBA')
        box = (38,64,108,117) if target else (62,61,114,106) if name == 'simulateSwap' else (51,61,93,122)
        if name == 'simulateSwap':
            # 将原版顶部输出框转到左侧，保留原有下／右输入和顶部输出。
            output = base.transpose(Image.Transpose.ROTATE_90).crop((0,45,61,99))
            base.paste(output, (0,45))
        symbol_patch(base, box, name, blueprint)
        base.save(OUTPUT/(name+suffix+'.png'))
        print(name+suffix, 'template='+template, 'changed region='+str(box))
    for name, template in [('nand','logic_gate'),('nor','logic_gate-or'),('xnor','logic_gate-xor')]:
        base = Image.open(SOURCE/kind/(template+'.png')).convert('RGBA')
        draw = ImageDraw.Draw(base)
        ink = (86,166,216,220) if blueprint else (100,102,110,255)
        # 反相横线位于原门标识上方；不改变原版接口与外壳。
        draw.rounded_rectangle((60,62,83,66), radius=2, fill=ink)
        base.save(OUTPUT/(name+suffix+'.png'))
        print(name+suffix, 'template='+template, 'added inversion bar')
