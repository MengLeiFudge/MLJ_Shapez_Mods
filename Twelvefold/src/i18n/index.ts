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
import { BUILDINGS, LEGACY_CIRCUITS, type BuildingEntry } from "../game/catalog.ts";
export const SUPPORTED_LANGUAGES = schema.languages;
export type Catalog = Record<string, string>;
const catalogs: Record<string, Catalog> = {};
const aliases: Record<string, readonly [string, string]> = {
    rotateCCW: ["rotate", "↶30°"], rotate2: ["rotate", "↷60°"], rotateMinus2: ["rotate", "↶60°"], rotate3: ["rotate", "↷90°"], rotateMinus3: ["rotate", "↶90°"],
    rotate4: ["rotate", "↷120°"], rotateMinus4: ["rotate", "↶120°"], rotate5: ["rotate", "↷150°"], rotateMinus5: ["rotate", "↶150°"], rotate6: ["rotate", "180°"],
    sector1: ["cut", "30°"], sector2: ["cut", "60°"], sector3: ["cut", "90°"], cut3: ["cut", "×3"], cut4: ["cut", "×4"], cutSignal: ["cut", "◇"], swapMirror: ["swap", "⇄"], stack3: ["stack", "×3"],
    smartTunnelIn: ["smartTunnel", "↓"], smartTunnelOut: ["smartTunnel", "↑"], hyperlink: ["hyperline", "⇔"],
};
const helpKeys: Record<string, string> = { virtual: "circuits", cut: "processing", sector1: "processing", sector2: "processing", sector3: "processing", cut3: "processing", cut4: "processing", cutSignal: "circuits", rotate: "processing", swap: "processing", swapMirror: "processing", stack: "processing", stack3: "processing", delayer: "processing", paint: "processing", paint2: "processing", smelt: "processing", flipBlock: "geometry", mirror: "geometry", chainMiner: "processing", merge: "center", split: "center", priority: "center", filter: "center", crossing: "center", smartTunnel: "center" };
for (const language of SUPPORTED_LANGUAGES) {
    const rows = (source as Record<string, Record<string, string[]>>)[language]!, catalog: Catalog = {};
    for (const [group, keys] of Object.entries(schema.groups)) keys.forEach((key, i) => { catalog[`${group}.${key}`] = rows[group]![i]! });
    const extra = (experience.catalogs as Record<string, Record<string, string[]>>)[language]!;
    for (const [group, keys] of Object.entries(experience.groups)) keys.forEach((key, i) => { catalog[`${group}.${key}`] = extra[group]![i]! });
    for (const entry of BUILDINGS) catalog[entry.tip] = catalog[`tip.${entry.kind === "circuit" ? "circuits" : entry.kind === "machine" ? "machine" : "logistics"}`]!;
    // 原帮助第一句使用固定方位；只保留之后的玩法说明，并用角色语义替换该句。
    for (const [help, tip] of [["processing", "machine"], ["circuits", "circuits"]]) {
        const value = catalog[`help.${help}`]!, sentence = value.search(/[。.]/);
        if (sentence < 0) throw new Error(`Missing help sentence: ${language}.${help}`);
        catalog[`help.${help}`] = `${catalog[`tip.${tip}`]} ${value.slice(sentence + 1).trim()}`;
    }
    catalog["ui.ports"] = catalog["tip.circuits"]!;
    catalog["mod.name"] = language.startsWith("zh") ? "萌泪的不妙工坊" : "Twelvefold";
    for (const [key, base] of Object.entries(helpKeys)) catalog[`help.${key}`] = catalog[`help.${base}`]!;
    Object.assign(catalog, language === "zh-CN" ? mamChinese : mamEnglish, language === "zh-CN" ? teachingChinese : teachingEnglish, language === "zh-CN" ? progressionChinese : progressionEnglish, language === "zh-CN" ? automationChinese : automationEnglish, language === "zh-CN" ? lettersChinese : lettersEnglish);
    // 旧几何帮助含完整分块规则，界面仅保留详情入口名称。
    catalog["help.geometry"] = catalog["ui.shapeDetails"]!;
    for (const [key, [base, detail]] of Object.entries(aliases)) catalog[`machine.${key}`] = `${catalog[`machine.${base}`]} ${detail}`;
    catalog["help.circuits"] = catalog["tip.circuits"]!;
    for (const operation of ["seamCut", "seamErase", "trimLeft", "trimRight", "paint", "swap", "rotate", "templateCut", "templateErase"]) catalog[`help.${operation}`] = catalog[`tip.${operation}`]!;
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
        for (const entry of [...BUILDINGS, ...LEGACY_CIRCUITS].filter(entry => entry.kind !== "native")) {
            const name = catalog[entry.key], description = describe(catalog, entry);
            if (!name || !description) throw new Error(`Missing ${code}: ${entry.key}/${entry.tip}`);
            buildings[entry.metaId] ??= {}; buildings[entry.metaId][entry.variant] = { name, description };
            if (["merge", "split"].includes(entry.id)) {
                const ports = entry.id === "merge" ? "2 → 1" : "1 → 2";
                buildings[entry.metaId].twoPorts = { name: `${name} · ${ports}`, description: catalog[`tip.${entry.id}Two`]! };
            }
        }
        buildings.underground_belt = Object.fromEntries(["twelvefoldSmart", "twelvefoldSmart2"].map((variant, index) => [variant, {
            name: `${catalog["machine.smartTunnel"]} ${index + 1}`, description: catalog["tip.tunnelRange"]!.replace("<range>", String(index ? 9 : 5)),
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
