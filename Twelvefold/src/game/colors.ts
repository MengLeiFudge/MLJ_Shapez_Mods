import { COLORS, COLOR_HEX, COLOR_BITS, BIT_COLORS, decodeColor, type Color } from "../domain/shape.ts";
import { game, type Engine } from "./api.ts";
const names: Record<Color, string> = { u: "uncolored", r: "red", g: "green", b: "blue", y: "yellow", c: "cyan", p: "purple", w: "white" };
/** 旧物料与颜色信号折叠到八态；建筑、传送带和仓库存量仍保留。 */
const legacy: Record<string, Color> = { orange: "y", light_green: "g", mint: "c", light_blue: "b", dark_purple: "p", pink: "r",
    tf_o: "y", tf_l: "g", tf_m: "c", tf_h: "b", tf_z: "p", tf_i: "r",
    tf_deep_red: "r", tf_deep_green: "g", tf_deep_blue: "b", tf_deep_yellow: "y", tf_deep_cyan: "c", tf_deep_purple: "p", tf_deep_white: "w" };
export const engineColor = (color: Color): string => names[color];
export const colorCode = (name: string): Color | null => COLORS.find(code => names[code] === name) ?? legacy[name] ?? (typeof name === "string" && /^tf_.$/.test(name) ? decodeColor(name.slice(3)) : null);
/** 颜色信号保留全部RGB组合；旧颜色名称只作为反序列化别名，染料入口另限三原色。 */
export function installColors(mod: Engine): void {
    const configure = (): void => {
        for (const color of COLORS) {
            const name = engineColor(color);
            game.enumColors[name] = name;
            game.enumColorsToHexCode[name] = COLOR_HEX[color];
            game.enumColorToShortcode[name] = color; game.enumShortcodeToColor[color] = name;
            game.COLOR_ITEM_SINGLETONS[name] ??= new game.ColorItem(name);
            for (const theme of Object.values(game.THEMES) as Engine[]) theme.map.resources[name] = COLOR_HEX[color];
        }
        for (const [name, color] of Object.entries(legacy)) {
            game.enumColors[name] = name;
            game.COLOR_ITEM_SINGLETONS[name] = game.COLOR_ITEM_SINGLETONS[engineColor(color)];
            game.enumColorsToHexCode[name] = COLOR_HEX[color];
        }
        const known = Object.values(game.enumColors).filter((name): name is string => typeof name === "string" && colorCode(name) !== null);
        for (const a of known) for (const b of known) {
            game.enumColorMixingResults[a] ??= {};
            game.enumColorMixingResults[a][b] = engineColor(BIT_COLORS[COLOR_BITS[colorCode(a)!] | COLOR_BITS[colorCode(b)!]]!);
        }
    };
    configure();
    // Lots of Colors 会在 gameInitialized 修改混色表；所有模组初始化之后重新应用 RGB 规则。
    mod.signals.appBooted.add(() => { configure(); mod.signals.gameInitialized.add(configure) });
}
