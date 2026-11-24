// 专用菜单符号沿用既有原版灰蓝配色；仅按明确的建筑ID登记。
export const MENU_ICON_COLORS = { fill: "#8e919b", outline: "#63656b" } as const;
const { fill, outline } = MENU_ICON_COLORS;
const stroke = `fill="none" stroke="${outline}" stroke-width="10" stroke-linecap="square" stroke-linejoin="round"`;
const icon = (glyph: string, viewBox: string): string => `data:image/svg+xml;charset=utf-8,${encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="192" height="192" viewBox="${viewBox}">${glyph}</svg>`)}`;
const and = `<path d="M52 136 V90 A44 44 0 0 1 140 90 V136 Z" fill="${fill}" stroke="${outline}" stroke-width="10"/>`;
const or = `<path d="M52 136 Q54 76 96 46 Q138 76 140 136 Q96 106 52 136 Z" fill="${fill}" stroke="${outline}" stroke-width="10"/>`;
const xor = or + `<path d="M52 152 Q96 122 140 152" ${stroke}/>`;
const not = `<path d="M54 136 H138 L96 62 Z" fill="${fill}" stroke="${outline}" stroke-width="10"/><circle cx="96" cy="50" r="10" fill="${fill}" stroke="${outline}" stroke-width="8"/>`;
const inverse = `<path d="M66 36 H126" ${stroke}/>`;
const analyzer = `<circle cx="82" cy="73" r="43" fill="${fill}" stroke="${outline}" stroke-width="7"/><path d="M114 105 L149 143" stroke="${outline}" stroke-width="15" stroke-linecap="round"/>`;
const gateBox = "28 28 136 136", analyzerBox = "24 24 144 144";

export const CATALOG_ICONS: Readonly<Record<string, string>> = {
    nativeAnd: icon(and, gateBox), nativeOr: icon(or, gateBox), nativeNot: icon(not, gateBox), nativeXor: icon(xor, gateBox),
    nand: icon(and + inverse, gateBox), nor: icon(or + inverse, gateBox), xnor: icon(xor + inverse, gateBox),
    analyzePiece: icon(analyzer + `<path d="M68 50 V92 L100 60 Z" fill="${fill}" stroke="${outline}" stroke-width="6"/>`, analyzerBox),
    analyzeColor: icon(analyzer + `<circle cx="83" cy="73" r="21" fill="${fill}" stroke="${outline}" stroke-width="8"/>`, analyzerBox),
    analyzeSeam: icon(analyzer + `<path d="M82 46 V98" ${stroke}/>`, analyzerBox),
    target1: icon(`<circle cx="96" cy="96" r="58" fill="${fill}" stroke="${outline}" stroke-width="7"/><text x="96" y="122" text-anchor="middle" font-family="sans-serif" font-size="76" font-weight="bold" fill="${outline}">R</text>`, analyzerBox),
    target2: icon(`<circle cx="96" cy="96" r="58" fill="${fill}" stroke="${outline}" stroke-width="7"/><text x="78" y="115" text-anchor="middle" font-family="sans-serif" font-size="64" font-weight="bold" fill="${outline}">R</text><text x="119" y="131" text-anchor="middle" font-family="sans-serif" font-size="30" font-weight="bold" fill="${outline}">Ⅱ</text>`, analyzerBox),
};
