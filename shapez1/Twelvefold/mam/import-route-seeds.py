"""从已交付的双路线研究数据导入目标码；不运行研究求解器或游戏逻辑。"""
import json
from pathlib import Path
import sys

source = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parents[3] / ".codex/drafts/twelvefold-mam-chain"
target = Path(__file__).resolve().parents[1] / "src/domain/route-seeds.ts"
lines = [
    '// 由 mam/import-route-seeds.py 从 routes-plain.json / routes-erase.json 导入。',
    '// 保存几何、颜色和缝的候选，不携带研究求解过程；实际出题仍核对固定规则。',
    'export const ROUTE_SEEDS: Readonly<Record<string, readonly string[]>> = {',
]
for route in ("plain", "erase"):
    rows = json.loads((source / f"routes-{route}.json").read_text(encoding="utf-8"))
    groups = {}
    for row in rows:
        key, tier, dyes = row["key"], row["tier"], row["dyes"]
        if len(key) != 24 or tier not in (1, 2, 3, 4) or dyes not in (1, 2, 3):
            raise ValueError("Invalid route seed")
        group = groups.setdefault((tier, dyes), [])
        if key not in group:
            group.append(key)
    for (tier, dyes), keys in sorted(groups.items()):
        lines.append(f'    "{route}:{tier}:{dyes}": [')
        for start in range(0, len(keys), 4):
            lines.append("        " + ", ".join(json.dumps(key) for key in keys[start:start + 4]) + ",")
        lines.append("    ],")
lines.append("};")
target.write_text("\n".join(lines) + "\n", encoding="utf-8")
print(f"Imported route candidates: {target}")
