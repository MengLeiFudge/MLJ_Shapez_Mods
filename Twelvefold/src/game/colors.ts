import { COLORS, COLOR_HEX, dyeHue, type Color } from "../domain/shape.ts";
import { game, type Engine } from "./api.ts";
import lightWhite from "../../assets/vanilla/light-white.png";
import displayLightWhite from "../../assets/vanilla/display-light-white.png";
import red from "../../assets/vanilla/deep-red.png";
import green from "../../assets/vanilla/deep-green.png";
import blue from "../../assets/vanilla/deep-blue.png";
import yellow from "../../assets/vanilla/deep-yellow.png";
import cyan from "../../assets/vanilla/deep-cyan.png";
import purple from "../../assets/vanilla/deep-purple.png";
import white from "../../assets/vanilla/deep-white.png";
import displayRed from "../../assets/vanilla/display-deep-red.png";
import displayGreen from "../../assets/vanilla/display-deep-green.png";
import displayBlue from "../../assets/vanilla/display-deep-blue.png";
import displayYellow from "../../assets/vanilla/display-deep-yellow.png";
import displayCyan from "../../assets/vanilla/display-deep-cyan.png";
import displayPurple from "../../assets/vanilla/display-deep-purple.png";
import displayWhite from "../../assets/vanilla/display-deep-white.png";
const names: Record<Color, string> = { u: "uncolored", r: "red", g: "green", b: "blue", y: "yellow", c: "cyan", p: "purple", w: "white",
    R: "tf_deep_red", G: "tf_deep_green", B: "tf_deep_blue", Y: "tf_deep_yellow", C: "tf_deep_cyan", P: "tf_deep_purple", W: "tf_deep_white" };
const legacy: Record<string, Color> = { orange: "y", light_green: "g", mint: "c", light_blue: "b", dark_purple: "p", pink: "r",
    tf_o: "y", tf_l: "g", tf_m: "c", tf_h: "b", tf_z: "p", tf_i: "r" };
export const engineColor = (color: Color): string => names[color];
export const colorCode = (name: string): Color | null => COLORS.find(code => names[code] === name || `tf_${code}` === name) ?? legacy[name] ?? null;
/** 深色是独立可比较、可保存的颜色信号；染料不携带染色轮数。 */
export function installColors(mod: Engine): void {
    mod.modInterface.registerSprite("sprites/colors/white.png", lightWhite);
    mod.modInterface.registerSprite("sprites/wires/display/white.png", displayLightWhite);
    for (const [code, [sprite, display]] of Object.entries({ R: [red, displayRed], G: [green, displayGreen], B: [blue, displayBlue], Y: [yellow, displayYellow], C: [cyan, displayCyan], P: [purple, displayPurple], W: [white, displayWhite] })) {
        mod.modInterface.registerSprite(`sprites/colors/${engineColor(code as Color)}.png`, sprite);
        mod.modInterface.registerSprite(`sprites/wires/display/${engineColor(code as Color)}.png`, display);
    }
    const configure = (): void => {
        for (const color of COLORS) {
            const name = engineColor(color);
            game.enumColors[name] = name;
            game.enumColorsToHexCode[name] ??= COLOR_HEX[color];
            game.enumColorToShortcode[name] = color; game.enumShortcodeToColor[color] = name;
            game.COLOR_ITEM_SINGLETONS[name] ??= new game.ColorItem(name);
            for (const theme of Object.values(game.THEMES) as Engine[]) theme.map.resources[name] ??= COLOR_HEX[color];
        }
        const bits: Record<string, number> = { u: 0, r: 1, g: 2, b: 4, y: 3, p: 5, c: 6, w: 7 };
        const result: Color[] = ["u", "r", "g", "y", "b", "p", "c", "w"];
        const known = Object.values(game.enumColors).filter((name): name is string => typeof name === "string" && colorCode(name) !== null);
        for (const a of known) for (const b of known) {
            const x = dyeHue(colorCode(a)) ?? "u", y = dyeHue(colorCode(b)) ?? "u";
            game.enumColorMixingResults[a] ??= {};
            game.enumColorMixingResults[a][b] = engineColor(result[bits[x]! | bits[y]!]!);
        }
    };
    configure();
    // Lots of Colors 还会在 gameInitialized 改混色表；全部模组 init 完成后再追加监听，保持执行顺序。
    mod.signals.appBooted.add(() => { configure(); mod.signals.gameInitialized.add(configure) });
}
