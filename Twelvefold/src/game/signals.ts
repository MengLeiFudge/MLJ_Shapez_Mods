import { isColor, COLORS, type Color } from "../domain/shape.ts";
import { countMask, shapeMask } from "../domain/templates.ts";
import { game, patch, type Engine } from "./api.ts";
import { engineColor, itemShape, shapeItem } from "./shapes.ts";
import { progress } from "./state.ts";
/** 比较器只读取布尔值或完整图形的有色角数；无信号、冲突和其他类型均无结果。 */
export function signalQuantity(item: Engine): number | null {
    if (item?.getItemType() === "boolean") return item.value ? 1 : 0;
    const shape = itemShape(item);
    return shape?.whole ? countMask(shapeMask(shape)) : null;
}
/** 颜色共用原版物品身份，使过滤、比较、显示与生成器一致。 */
export function colorSignal(color: Color): Engine { return game.COLOR_ITEM_SINGLETONS[engineColor(color)] }
export function installSignals(mod: Engine): void {
    const colorOrder = new Map(COLORS.map((color, index) => [engineColor(color), index]));
    // 原版只加入中心目标；补齐本关目标后，再由原版生成图标和选择事件。
    patch(mod, game.HUDModalDialogs, "internalShowDialog", function (original, args) {
        const elements = args[0].formElements as Engine[] | undefined;
        const chooser = elements?.find(element => element.id === "signalItem");
        if (chooser && elements?.some(element => element.id === "signalValue") && this.root?.gameMode instanceof game.RegularGameMode) {
            const keys = new Set((chooser.items as Engine[]).filter(item => item.getItemType() === "shape").map(item => item.definition.getHash()));
            for (const { shape } of progress(this.root).goals) {
                if (keys.has(shape.key)) continue;
                chooser.items.push(shapeItem(this.root, shape)); keys.add(shape.key);
            }
        }
        return original(...args);
    });
    patch(mod, game.FormElementItemChooser, "bindEvents", function (original, args) {
        if (this.id === "signalItem") {
            const colors = (this.items as Engine[]).filter(item => item.getItemType() === "color")
                .sort((a, b) => (colorOrder.get(a.color) ?? COLORS.length) - (colorOrder.get(b.color) ?? COLORS.length));
            let index = 0;
            this.items = (this.items as Engine[]).map(item => item.getItemType() === "color" ? colors[index++]! : item);
        }
        return original(...args);
    });
    // 原版解析布尔值、颜色名和图形；另支持本模组八种颜色的短码。
    patch(mod, game.HUDConstantSignalEdit, "parseSignalCode", function (original, args) {
        const code = String(args[1]).trim();
        if (!code.startsWith("color:")) return original(...args);
        const color = code.slice(6);
        return isColor(color) ? colorSignal(color) : null;
    });
}
