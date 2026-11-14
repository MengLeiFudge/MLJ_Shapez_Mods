"""Extract the two authorized wire-tunnel variants from Wires+ 1.5.3.

Usage: python3 Twelvefold/assets/import-wire-tunnels.py <wires-plus.mod.js>
Reads webpack data literals only; it never executes the source mod.
"""
from base64 import b64decode
from io import BytesIO
import json
from pathlib import Path
import re
import sys

from PIL import Image


def png_module(source: str, module_id: int) -> bytes:
    match = re.search(rf'\b{module_id}:A=>\{{A\.exports="data:image/png;base64,([^"]+)"', source)
    if not match:
        raise ValueError(f"Missing Wires+ 1.5.3 image module {module_id}")
    return b64decode(match.group(1), validate=True)


def main() -> None:
    source = Path(sys.argv[1]).read_text(encoding="utf-8")
    metadata = re.search(r"\b5817:A=>\{A\.exports=JSON\.parse\('(.*?)'\)", source)
    if not metadata:
        raise ValueError("Missing Wires+ 1.5.3 HQ atlas metadata")
    frames = json.loads(metadata.group(1))["frames"]
    atlas = Image.open(BytesIO(png_module(source, 6795))).convert("RGBA")
    output = Path(__file__).parent / "wires-plus"
    output.mkdir(exist_ok=True)
    for variant, original in [("straight", "forward"), ("corner", "turn")]:
        for kind, suffix in [("buildings", ""), ("blueprints", "-blueprint")]:
            frame = frames[f"sprites/{kind}/wire_tunnel-{original}.png"]
            if frame["rotated"]:
                raise ValueError("Unexpected rotated atlas frame")
            rect, offset, size = frame["frame"], frame["spriteSourceSize"], frame["sourceSize"]
            image = Image.new("RGBA", (size["w"], size["h"]))
            image.paste(atlas.crop((rect["x"], rect["y"], rect["x"] + rect["w"], rect["y"] + rect["h"])), (offset["x"], offset["y"]))
            image.save(output / f"{variant}{suffix}.png")
        tutorial_id = 4233 if variant == "straight" else 5785
        (output / f"{variant}-tutorial.png").write_bytes(png_module(source, tutorial_id))
    print(f"Extracted 4 tunnel sprites and 2 usage images to {output}")


if __name__ == "__main__":
    main()
