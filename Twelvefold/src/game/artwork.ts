import { mirrorPort, type BuildingEntry, type RolePort } from "./catalog.ts";
import { BORROWED, VARIANT_ICONS } from "./borrowed-assets.ts";

const escape = (value: string): string => value.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
const uri = (svg: string): string => `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}`;
const cache = new Map<string, string>();
/** 从原版快捷栏 PNG 取色；建筑机身使用各自的原始配色。 */
export const MENU_ICON_COLORS = { fill: "#8e919b", outline: "#63656b" } as const;

/** 建筑贴图与快捷栏分别取图，快捷栏不以建筑贴图兜底。 */
export function buildingArtwork(entry: BuildingEntry, blueprint = false, mirror = 0): string { return artwork(entry, blueprint, mirror, false) }
export function toolbarArtwork(entry: BuildingEntry): string {
    return BORROWED[entry.id]?.icon ?? artwork(entry, false, 0, true);
}

/** 仅原版缺少独立变体图标时，使用对应功能图标。其余原版图标直接由游戏样式加载。 */
export function hasVariantIcon(entry: BuildingEntry): boolean {
    return ["merger", "splitter", "nativeAnd", "nativeOr", "nativeNot", "nativeXor", "smartTunnel"].includes(entry.id);
}
function artwork(entry: BuildingEntry, blueprint: boolean, mirror: number, icon: boolean): string {
    const key = `${entry.id}:${Number(blueprint)}:${mirror}:${Number(icon)}`, cached = cache.get(key);
    if (cached) return cached;
    const reused = BORROWED[entry.id];
    if (icon && VARIANT_ICONS[entry.id]) return VARIANT_ICONS[entry.id]!;
    if (icon && reused?.icon) return reused.icon;
    if (!icon && reused) {
        const source = blueprint ? reused.blueprint ?? reused.building : reused.building;
        if (!mirror && (!blueprint || reused.blueprint)) { cache.set(key, source); return source }
        const w = entry.width * 192, h = entry.height * 192;
        const value = uri(`<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}"><g ${mirror ? `transform="translate(${w} 0) scale(-1 1)"` : ""} opacity="${blueprint && !reused.blueprint ? .55 : 1}"><image href="${source}" width="${w}" height="${h}"/></g></svg>`);
        cache.set(key, value); return value;
    }
    const w = (icon ? 1 : entry.width) * 192, h = (icon ? 1 : entry.height) * 192, cx = w / 2, cy = h / 2;
    const outline = icon ? MENU_ICON_COLORS.outline : blueprint ? "#bad5ed" : "#66676f", fill = icon ? MENU_ICON_COLORS.fill : blueprint ? "#6489af" : "#dfe0e7", symbol = icon ? MENU_ICON_COLORS.fill : blueprint ? "#d5e6f6" : "#91949d";
    const operation = entry.machine?.operation ?? entry.id;
    const stroke = `fill="none" stroke="${outline}" stroke-width="10" stroke-linecap="square" stroke-linejoin="round"`;
    let glyph: string;
    if (["seamCut", "seamErase", "trimLeft", "trimRight"].includes(operation)) {
        glyph = `<image href="${BORROWED[operation]!.icon!}" x="${cx - 53}" y="${cy - 53}" width="106" height="106"/>`;
    } else if (operation === "rotate") {
        glyph = `<path d="M${cx + 42} ${cy - 15} A45 45 0 1 0 ${cx + 28} ${cy + 37}" ${stroke}/><path d="M${cx + 14} ${cy - 20} L${cx + 44} ${cy - 8} L${cx + 51} ${cy - 40}" ${stroke}/>`;
        if ((entry.machine?.steps ?? 1) < 0) glyph = `<g transform="translate(${w} 0) scale(-1 1)">${glyph}</g>`;
    } else if (operation === "paint") {
        glyph = `<path d="M${cx} ${cy - 52} C${cx - 14} ${cy - 28} ${cx - 42} ${cy - 2} ${cx - 35} ${cy + 24} C${cx - 28} ${cy + 57} ${cx + 29} ${cy + 57} ${cx + 36} ${cy + 24} C${cx + 43} ${cy - 2} ${cx + 14} ${cy - 28} ${cx} ${cy - 52} Z" fill="${blueprint ? symbol : "#8aa8bc"}" stroke="${outline}" stroke-width="8"/>`;
    } else if (operation === "swap") {
        glyph = `<path d="M${cx - 51} ${cy - 18} H${cx + 51} L${cx + 29} ${cy - 40} M${cx + 51} ${cy + 18} H${cx - 51} L${cx - 29} ${cy + 40}" ${stroke}/>`;
    } else if (["hyperIn", "hyperOut"].includes(operation)) {
        glyph = `<path d="M${cx} ${cy - 50} V${cy + 50}" stroke="${symbol}" stroke-width="32"/><rect x="${cx - 40}" y="${cy - 60}" width="80" height="22" rx="5" fill="${symbol}" stroke="${outline}" stroke-width="7"/><rect x="${cx - 40}" y="${cy + 38}" width="80" height="22" rx="5" fill="${symbol}" stroke="${outline}" stroke-width="7"/><path d="M${cx - 15} ${cy + 8} L${cx} ${cy - 10} L${cx + 15} ${cy + 8}" ${stroke}/>`;
        if (operation === "hyperIn") glyph = `<g transform="translate(0 ${h}) scale(1 -1)">${glyph}</g>`;
    } else if (["nativeAnd", "nand"].includes(operation)) {
        glyph = `<path d="M${cx - 44} ${cy + 40} V${cy - 6} A44 44 0 0 1 ${cx + 44} ${cy - 6} V${cy + 40} Z" fill="${symbol}" stroke="${outline}" stroke-width="10"/>`;
        if (operation === "nand") glyph += `<path d="M${cx - 30} ${cy - 60} H${cx + 30}" ${stroke}/>`;
    } else if (["nativeOr", "nativeXor", "nativeNot", "nor", "xnor"].includes(operation)) {
        glyph = operation === "nativeNot"
            ? `<path d="M${cx - 42} ${cy + 40} H${cx + 42} L${cx} ${cy - 34} Z" fill="${symbol}" stroke="${outline}" stroke-width="10"/><circle cx="${cx}" cy="${cy - 46}" r="10" fill="${fill}" stroke="${outline}" stroke-width="8"/>`
            : `<path d="M${cx - 44} ${cy + 40} Q${cx - 42} ${cy - 20} ${cx} ${cy - 50} Q${cx + 42} ${cy - 20} ${cx + 44} ${cy + 40} Q${cx} ${cy + 10} ${cx - 44} ${cy + 40} Z" fill="${symbol}" stroke="${outline}" stroke-width="10"/>${["nativeXor", "xnor"].includes(operation) ? `<path d="M${cx - 44} ${cy + 56} Q${cx} ${cy + 26} ${cx + 44} ${cy + 56}" ${stroke}/>` : ""}`;
        if (["nor", "xnor"].includes(operation)) glyph += `<path d="M${cx - 30} ${cy - 60} H${cx + 30}" ${stroke}/>`;
    } else if (["analyzePiece", "analyzeColor", "analyzeSeam"].includes(operation)) {
        const mark = operation === "analyzePiece" ? `<path d="M${cx - 28} ${cy - 46} V${cy - 4} L${cx + 4} ${cy - 36} Z" fill="${symbol}" stroke="${outline}" stroke-width="6"/>`
            : operation === "analyzeColor" ? `<circle cx="${cx - 13}" cy="${cy - 23}" r="21" fill="${symbol}" stroke="${outline}" stroke-width="8"/>`
            : `<path d="M${cx - 14} ${cy - 50} V${cy + 2}" ${stroke}/>`;
        glyph = `<circle cx="${cx - 14}" cy="${cy - 23}" r="43" fill="${fill}" stroke="${outline}" stroke-width="8"/><path d="M${cx + 18} ${cy + 9} L${cx + 53} ${cy + 47}" stroke="${outline}" stroke-width="15" stroke-linecap="round"/>${mark}`;
    } else {
        const label = escape(operation.startsWith("target") ? "R" : entry.label);
        glyph = `<text x="${cx}" y="${cy + (operation.startsWith("target") ? 26 : 19)}" text-anchor="middle" font-family="sans-serif" font-size="${operation.startsWith("target") ? 76 : label.length > 3 ? 38 : 56}" font-weight="bold" fill="${outline}">${label}</text>`;
        if (operation.startsWith("target")) glyph = `<circle cx="${cx}" cy="${cy}" r="58" fill="${fill}" stroke="${outline}" stroke-width="7"/>${glyph}${icon ? "" : `<text x="${w - 40}" y="${h - 28}" text-anchor="end" font-family="sans-serif" font-size="26" font-weight="bold" fill="${outline}">${operation === "target1" ? "I" : "II"}</text>`}`;
    }
    const ports = (roles: readonly RolePort[], output: boolean, signal = false): string => roles.map((source, index) => {
        const p = mirrorPort(source, entry.width, mirror), x = (p.x + .5) * 192, y = (p.y + .5) * 192;
        const px = p.side === "left" ? p.x * 192 + 18 : p.side === "right" ? (p.x + 1) * 192 - 18 : x;
        const py = p.side === "top" ? p.y * 192 + 18 : p.side === "bottom" ? (p.y + 1) * 192 - 18 : y;
        const angle = { top: 0, right: 90, bottom: 180, left: 270 }[p.side] + (output ? 0 : 180);
        return `<g transform="translate(${px} ${py}) rotate(${angle})">${signal ? `<rect x="-23" y="-20" width="46" height="40" rx="3" fill="${fill}" stroke="${outline}" stroke-width="6"/>` : ""}<path d="M-11 8 L0 -5 L11 8" fill="none" stroke="${outline}" stroke-width="7"/></g>${signal ? `<text x="${x}" y="${p.side === "top" ? 51 : h - 40}" text-anchor="middle" font-family="sans-serif" font-size="14" fill="${outline}">${index + 1}</text>` : ""}`;
    }).join("");
    const circuit = entry.kind === "circuit";
    const inputs = circuit ? entry.signals.slice(0, entry.node!.inputs.length) : entry.inputs;
    const outputs = circuit ? entry.signals.slice(entry.node!.inputs.length) : entry.outputs;
    const pins = icon ? "" : ports(inputs, false, circuit) + ports(outputs, true, circuit) + (circuit ? "" : ports(entry.signals, false, true));
    const rotationLabel = operation === "rotate" ? `<text x="${w - 32}" y="${h - 32}" text-anchor="end" font-family="sans-serif" font-size="23" font-weight="bold" fill="${outline}">${escape(entry.label)}</text>` : "";
    const body = icon ? "" : `<rect x="${circuit ? 32 : 10}" y="20" width="${w - (circuit ? 64 : 20)}" height="${h - 40}" rx="12" fill="${fill}" stroke="${outline}" stroke-width="7"/>`;
    const mirroredGlyph = mirror && ["seamCut", "seamErase", "trimLeft", "trimRight", "rotate", "paint", "swap"].includes(operation);
    const viewBox = icon && ["nativeAnd", "nativeOr", "nativeNot", "nativeXor", "nand", "nor", "xnor"].includes(operation) ? "28 28 136 136"
        : icon && (operation.startsWith("analyze") || operation.startsWith("target")) ? "24 24 144 144" : `0 0 ${w} ${h}`;
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="${viewBox}">${body}<g ${mirroredGlyph ? `transform="translate(${w} 0) scale(-1 1)"` : ""}>${glyph}</g>${pins}${rotationLabel}</svg>`;
    const value = uri(svg); cache.set(key, value); return value;
}
