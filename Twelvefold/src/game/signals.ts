import { isColor, COLORS, type Color } from "../domain/shape.ts";
import { countMask, shapeMask } from "../domain/templates.ts";
import { game, patch, type Engine } from "./api.ts";
import { engineColor, itemShape } from "./shapes.ts";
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
