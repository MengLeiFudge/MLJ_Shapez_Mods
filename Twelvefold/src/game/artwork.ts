import { type BuildingEntry } from "./catalog.ts";
import { BORROWED, VARIANT_ICONS } from "./borrowed-assets.ts";
import { CATALOG_ICONS } from "./catalog-icons.ts";
export { MENU_ICON_COLORS } from "./catalog-icons.ts";

const cache = new Map<string, string>();

/** 只使用已登记的建筑和蓝图素材；镜像只水平翻转原图。 */
export function buildingArtwork(entry: BuildingEntry, blueprint = false, mirror = 0): string {
    const assets = BORROWED[entry.artwork ?? entry.id], source = blueprint ? assets?.blueprint : assets?.building;
    if (!source) throw new Error(`Twelvefold: missing ${blueprint ? "blueprint" : "building"} artwork for ${entry.id}`);
    if (!mirror) return source;
    const key = `${entry.artwork ?? entry.id}:${Number(blueprint)}:${mirror}`, cached = cache.get(key);
    if (cached) return cached;
    const w = entry.width * 192, h = entry.height * 192;
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}"><g transform="translate(${w} 0) scale(-1 1)"><image href="${source}" width="${w}" height="${h}"/></g></svg>`;
    const value = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}`;
    cache.set(key, value); return value;
}

/** 快捷栏只取明确登记的独立图标，不用建筑图片或通用绘图兜底。 */
export function toolbarArtwork(entry: BuildingEntry): string {
    const source = VARIANT_ICONS[entry.id] ?? BORROWED[entry.artwork ?? entry.id]?.icon ?? CATALOG_ICONS[entry.id];
    if (!source) throw new Error(`Twelvefold: missing toolbar artwork for ${entry.id}`);
    return source;
}

/** 其余原版图标直接由游戏样式加载。 */
export function hasVariantIcon(entry: BuildingEntry): boolean {
    return ["merger", "splitter", "nativeAnd", "nativeOr", "nativeNot", "nativeXor", "smartTunnel"].includes(entry.id);
}
