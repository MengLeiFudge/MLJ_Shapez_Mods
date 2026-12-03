import { type BuildingEntry } from "./catalog.ts";
import { BORROWED } from "./borrowed-assets.ts";
import { CATALOG_ICONS } from "./catalog-icons.ts";

const cache = new Map<string, string>();

/** 专用镜像优先；登记了功能区域的贴图在机身反射后保留原符号。 */
export function buildingArtwork(entry: BuildingEntry, blueprint = false, mirror = 0): string {
    const assets = BORROWED[entry.id], source = blueprint ? assets?.blueprint : assets?.building;
    if (!source) throw new Error(`Twelvefold: missing ${blueprint ? "blueprint" : "building"} artwork for ${entry.id}`);
    if (!mirror) return source;
    const mirrored = blueprint ? assets?.mirroredBlueprint : assets?.mirroredBuilding;
    if (mirrored) return mirrored;
    const key = `${entry.id}:${Number(blueprint)}:${mirror}`, cached = cache.get(key);
    if (cached) return cached;
    const box = assets?.symbolBox, tileSize = box ? 144 : 192;
    const w = entry.width * tileSize, h = entry.height * tileSize;
    const original = `<image href="${source}" width="${w}" height="${h}"/>`;
    let image = `<g transform="translate(${w} 0) scale(-1 1)">${original}</g>`;
    let definitions = "";
    if (box) {
        const [left, top, right, bottom] = box;
        const region = `shape-rendering="crispEdges" x="${left}" y="${top}" width="${right - left}" height="${bottom - top}"`;
        let mask = "";
        // 只有半透明蓝图需要移除旧符号，避免叠加时变深。
        if (blueprint) {
            mask = `<mask id="body" maskUnits="userSpaceOnUse" x="0" y="0" width="${w}" height="${h}"><rect width="${w}" height="${h}" fill="white"/><rect ${region} fill="black"/></mask>`;
            image = `<g mask="url(#body)">${image}</g>`;
        }
        definitions = `<defs><clipPath id="symbol"><rect ${region}/></clipPath>${mask}</defs>`;
        image += `<g clip-path="url(#symbol)">${original}</g>`;
    }
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}">${definitions}${image}</svg>`;
    const value = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}`;
    cache.set(key, value); return value;
}

/** 快捷栏只取明确登记的独立图标，不用建筑图片或通用绘图兜底。 */
export function toolbarArtwork(entry: BuildingEntry): string {
    const source = BORROWED[entry.id]?.icon ?? CATALOG_ICONS[entry.id];
    if (!source) throw new Error(`Twelvefold: missing toolbar artwork for ${entry.id}`);
    return source;
}

/** 其余原版图标直接由游戏样式加载。 */
export function hasVariantIcon(entry: BuildingEntry): boolean {
    return ["nativeAnd", "nativeOr", "nativeNot", "nativeXor"].includes(entry.id);
}
