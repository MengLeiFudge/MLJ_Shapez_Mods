import schema from "./schema.json";
import source from "./catalogs.json";
import experience from "./experience.json";
import { game, type Engine } from "../game/api.ts";
import { mamEnglish, mamChinese } from "./mam.ts";
import { progressionEnglish, progressionChinese } from "./progression.ts";
import { COLORS } from "../domain/shape.ts";
import { engineColor } from "../game/colors.ts";
import { teachingEnglish, teachingChinese } from "./teaching.ts";
import { automationEnglish, automationChinese } from "./automation.ts";
import { lettersEnglish, lettersChinese } from "./letters.ts";
import { BUILDINGS, type BuildingEntry } from "../game/catalog.ts";
export const SUPPORTED_LANGUAGES = schema.languages;
export type Catalog = Record<string, string>;
const catalogs: Record<string, Catalog> = {};
const aliases: Record<string, readonly [string, string]> = {
    rotateCCW: ["rotate", "↶30°"], rotate2: ["rotate", "↷60°"], rotateMinus2: ["rotate", "↶60°"], rotate3: ["rotate", "↷90°"], rotateMinus3: ["rotate", "↶90°"],
    rotate4: ["rotate", "↷120°"], rotateMinus4: ["rotate", "↶120°"], rotate5: ["rotate", "↷150°"], rotateMinus5: ["rotate", "↶150°"], rotate6: ["rotate", "180°"],
};
for (const language of SUPPORTED_LANGUAGES) {
    const rows = (source as Record<string, Record<string, string[]>>)[language]!, catalog: Catalog = {};
    for (const [group, keys] of Object.entries(schema.groups)) keys.forEach((key, i) => { catalog[`${group}.${key}`] = rows[group]![i]! });
    const extra = (experience.catalogs as Record<string, Record<string, string[]>>)[language]!;
    for (const [group, keys] of Object.entries(experience.groups)) keys.forEach((key, i) => { catalog[`${group}.${key}`] = extra[group]![i]! });
    for (const entry of BUILDINGS) catalog[entry.tip] = catalog[`tip.${entry.kind === "circuit" ? "circuits" : entry.kind === "machine" ? "machine" : "logistics"}`]!;

    catalog["mod.name"] = language.startsWith("zh") ? "萌泪的不妙工坊" : "Twelvefold";
    Object.assign(catalog, language === "zh-CN" ? mamChinese : mamEnglish, language === "zh-CN" ? teachingChinese : teachingEnglish, language === "zh-CN" ? progressionChinese : progressionEnglish, language === "zh-CN" ? automationChinese : automationEnglish, language === "zh-CN" ? lettersChinese : lettersEnglish);
    for (const [key, [base, detail]] of Object.entries(aliases)) catalog[`machine.${key}`] = `${catalog[`machine.${base}`]} ${detail}`;
    catalogs[language] = catalog;
}
export function language(root: Engine): string {
    const selected = root?.app?.settings?.getLanguage?.();
    if (typeof selected === "string" && catalogs[selected]) return selected;
    const current = game.T.twelvefold;
    return SUPPORTED_LANGUAGES.find(code => catalogs[code]!["ui.main"] === current?.["ui.main"]) ?? "en";
}
export function text(root: Engine, key: string): string {
    const translated = catalogs[language(root)]![key];
    if (translated === undefined) throw new Error(`Missing Twelvefold text key: ${key}`);
    return translated;
}


export function buildingName(root: Engine, entry: BuildingEntry): string {
    return entry.kind === "native" ? (game.T.buildings[entry.metaId]?.[entry.variant]?.name ?? game.T.buildings[entry.metaId]?.default?.name ?? entry.id).replace(/<[^>]*>/g, "") : text(root, entry.key);
}
function describe(catalog: Catalog, entry: BuildingEntry): string {
    if (entry.machine?.operation === "rotate") {
        const steps = entry.machine.steps!;
        return catalog["tip.rotateExact"]!.replace("<direction>", catalog[steps < 0 ? "tip.counterclockwise" : "tip.clockwise"]!).replace("<angle>", String(Math.abs(steps) * 30));
    }
    return catalog[entry.tip]!;
}
export function buildingDescription(root: Engine, entry: BuildingEntry): string {
    if (entry.kind !== "native") return describe(catalogs[language(root)]!, entry).replace(/<[^>]*>/g, "");
    const description = (game.T.buildings[entry.metaId]?.[entry.variant]?.description ?? game.T.buildings[entry.metaId]?.default?.description ?? "").replace(/<[^>]*>/g, "");
    return entry.id === "nativeConstant" ? text(root, "tip.nativeConstant") : description;
}

export function installTranslations(mod: Engine): void {
    for (const code of SUPPORTED_LANGUAGES) {
        const catalog = catalogs[code]!;
        const buildings: Record<string, Engine> = {};
        for (const entry of BUILDINGS.filter(entry => entry.kind !== "native")) {
            const name = catalog[entry.key], description = describe(catalog, entry);
            if (!name || !description) throw new Error(`Missing ${code}: ${entry.key}/${entry.tip}`);
            buildings[entry.metaId] ??= {}; buildings[entry.metaId][entry.variant] = { name, description };
        }
        const nativeTunnels = game.LANGUAGES[code].data?.buildings?.underground_belt ?? game.T.buildings.underground_belt;
        buildings.underground_belt = Object.fromEntries(["twelvefoldSmart", "twelvefoldSmart2"].map((variant, index) => [variant, {
            name: catalog[index ? "machine.smartTunnelTier2" : "machine.smartTunnel"]!,
            description: `${(index ? nativeTunnels.tier2 : nativeTunnels.default)?.description ?? nativeTunnels.default.description}<br><br>${catalog["tip.tunnelRange"]}`,
        }]));
        buildings.wire_tunnel = Object.fromEntries(BUILDINGS.filter(entry => entry.metaId === "wire_tunnel" && entry.variant !== "default").map(entry => [entry.variant, {
            name: catalog[`native.${entry.id}`]!, description: catalog[`tip.${entry.id}`]!,
        }]));
        const mappings: Record<string, string> = { twelvefold_cycle: catalog["toolbar.cycle"]!, twelvefold_flip_h: catalog["toolbar.horizontal"]!, twelvefold_flip_v: catalog["toolbar.vertical"]! };
        for (let digit = 0; digit <= 9; digit++) mappings[`twelvefold_category_${digit}`] = `${catalog["toolbar.shortcut"]} ${digit}`;
        mod.modInterface.registerTranslations(code, { twelvefold: catalog, buildings, keybindings: { mappings },
            ingame: { colors: Object.fromEntries(COLORS.map(color => [engineColor(color), catalog[`color.${color}`]])) } });
    }
    // 原版菜单和存档都读取metadata.name；取当前译文以跟随语言切换。
    Object.defineProperty(mod.metadata, "name", { get: () => game.T.twelvefold["mod.name"] });
}
