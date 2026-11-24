"""按原版图集静态生成深色信号、显示器与混色机镜像素材，不执行游戏。"""
from io import BytesIO
import json
from pathlib import Path
import struct
from PIL import Image, ImageOps

ROOT = Path(__file__).resolve().parents[3]
ATLAS = json.loads((ROOT / '.codex/reference/shapez/atlas.json').read_text())
OUTPUT = Path(__file__).parent / 'vanilla'
ARCHIVE = Path('/mnt/d/Steam/steamapps/common/shapez.io/resources/app.asar')
COLORS = dict(red='c73546', green='388c4a', blue='3b61bd', yellow='d4b735', cyan='289ba5', purple='9751b0', white='ffffff')


def entries(node):
    for name, entry in node.get('files', {}).items():
        if 'files' in entry:
            yield from entries(entry)
        elif name == 'atlas0_hq.png':
            yield entry


with ARCHIVE.open('rb') as stream:
    sizes = struct.unpack('<4I', stream.read(16))
    info = next(entries(json.loads(stream.read(sizes[3]))))
    stream.seek(8 + sizes[1] + int(info['offset']))
    atlas_image = Image.open(BytesIO(stream.read(info['size']))).convert('RGBA')


def crop(name):
    entry = ATLAS['frames'][name]
    frame = entry['frame']
    image = atlas_image.crop((frame['x'], frame['y'], frame['x'] + frame['w'], frame['y'] + frame['h']))
    if entry.get('rotated'):
        image = image.transpose(Image.Transpose.ROTATE_90)
    result = Image.new('RGBA', (entry['sourceSize']['w'], entry['sourceSize']['h']))
    result.paste(image, (entry['spriteSourceSize']['x'], entry['spriteSourceSize']['y']))
    return result


for folder, suffix in [('buildings', ''), ('blueprints', '-blueprint')]:
    ImageOps.mirror(crop(f'sprites/{folder}/mixer.png')).save(OUTPUT / f'mixer-mirrored{suffix}.png')
for folder, prefix in [('colors', 'deep'), ('wires/display', 'display-deep')]:
    source = crop(f'sprites/{folder}/white.png')
    for name, color in (COLORS | {'light-white': 'd9d5c8'}).items():
        rgb = tuple(int(color[i:i+2], 16) for i in (0, 2, 4))
        image = source.copy()
        image.putdata([tuple(round(c * max(r, g, b) / 255) for c in rgb) + (a,)
                       for r, g, b, a in source.get_flattened_data()])
        filename = f'{prefix}-{name}' if name != 'light-white' else f'{prefix.replace("deep", "light")}-white'
        image.save(OUTPUT / f'{filename}.png')
print('Generated depth signals, distinct light white, display sprites and mirrored mixer artwork.')
