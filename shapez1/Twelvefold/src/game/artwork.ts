import { type BuildingEntry } from "./catalog.ts";
import { BORROWED } from "./borrowed-assets.ts";
import { CATALOG_ICONS } from "./catalog-icons.ts";

const cache = new Map<string, string>();

/** 只使用已登记素材；专用镜像优先，功能区域保留原方向，接口反射。 */
export function buildingArtwork(entry: BuildingEntry, blueprint = false, mirror = 0): string {
    const assets = BORROWED[entry.id], source = blueprint ? assets?.blueprint : assets?.building;
    if (!source) throw new Error(`Twelvefold: missing ${blueprint ? "blueprint" : "building"} artwork for ${entry.id}`);
    if (!mirror) return source;
    const mirrored = blueprint ? assets?.mirroredBlueprint : assets?.mirroredBuilding;
    if (mirrored) return mirrored;
    const key = `${entry.id}:${Number(blueprint)}:${mirror}`, cached = cache.get(key);
    if (cached) return cached;
    const w = entry.width * 192, h = entry.height * 192;
    const box = assets?.symbolBox;
    const region = box ? `shape-rendering="crispEdges" x="${box[0] * w / 144}" y="${box[1] * h / 144}" width="${(box[2] - box[0]) * w / 144}" height="${(box[3] - box[1]) * h / 144}"` : "";
    // 先移除反射图里的旧符号区域，再贴回原图，避免半透明蓝图叠加变深。
    const definitions = box ? `<defs><clipPath id="symbol"><rect ${region}/></clipPath><mask id="body" maskUnits="userSpaceOnUse" x="0" y="0" width="${w}" height="${h}"><rect width="${w}" height="${h}" fill="white"/><rect ${region} fill="black"/></mask></defs>` : "";
    const reflected = `<g transform="translate(${w} 0) scale(-1 1)"><image href="${source}" width="${w}" height="${h}"/></g>`;
    const image = box ? `<g mask="url(#body)">${reflected}</g><image href="${source}" width="${w}" height="${h}" clip-path="url(#symbol)"/>` : reflected;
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
