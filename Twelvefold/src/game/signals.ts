import { isColor, decodeColor, PIECES, COLORS, COLOR_HEX, type Color, type Piece } from "../domain/shape.ts";
import { maskShape, countMask, shapeMask } from "../domain/templates.ts";
import { game, patch, boolItem, inputPin, type Engine } from "./api.ts";
import { colorCode, engineColor, itemShape, shapeItem } from "./shapes.ts";
export type ScalarKind = "color" | "piece";
/** 仅保留旧颜色、片型标量的兼容；整数存档在读取时转换为图形。 */
export class ScalarItem extends game.BaseItem {
    kind: ScalarKind;
    value: Color | Piece;
    constructor(kind: ScalarKind = "color", value: Color | Piece = "u") {
        super(); this.kind = kind; this.value = value; this._type = this.getItemType(); this.validate();
    }
    static getId(): string { return "twelvefold_scalar" }
    static getSchema(): Engine { return game.types.string }
    private validate(): void {
        const valid = this.kind === "color" ? isColor(this.value) : this.kind === "piece" && (PIECES as readonly unknown[]).includes(this.value);
        if (!valid) throw new Error("Invalid Twelvefold scalar signal");
    }
    getItemType(): string { return `tf_${this.kind}` }
    getAsCopyableKey(): string { return `${this.kind}:${this.value}` }
    equalsImpl(other: ScalarItem): boolean { return this.kind === other.kind && this.value === other.value }
    serialize(): string { return this.getAsCopyableKey() }
    deserialize(data: string): string | undefined {
        try {
            const parts = data.split(":");
            if (parts.length !== 2) throw new Error("Invalid serialized scalar");
            const [kind, text] = parts;
            this.kind = kind as ScalarKind; this.value = kind === "color" ? (decodeColor(text!) ?? text) as Color : text as Piece; this.validate(); this._type = this.getItemType();
        } catch (error) { return String(error) }
    }
    drawFullSizeOnCanvas(context: CanvasRenderingContext2D, size: number): void {
        context.save(); context.fillStyle = this.kind === "color" ? COLOR_HEX[this.value as Color] : "#364959";
        context.beginPath(); context.arc(size / 2, size / 2, size * .4, 0, Math.PI * 2); context.fill();
        context.fillStyle = this.kind === "color" ? "#212939" : "#f5f2df"; context.font = `${Math.max(8, size / Math.max(3, String(this.value).length))}px sans-serif`;
        context.textAlign = "center"; context.textBaseline = "middle"; context.fillText(String(this.value), size / 2, size / 2); context.restore();
    }
    drawItemCenteredImpl(x: number, y: number, parameters: Engine, size: number): void {
        const diameter = this.kind === "color" ? size * .6 : size;
        parameters.context.save(); parameters.context.translate(x - diameter / 2, y - diameter / 2); this.drawFullSizeOnCanvas(parameters.context, diameter); parameters.context.restore();
    }
    getBackgroundColorAsResource(): string { return "#364959" }
}
export function scalar(kind: ScalarKind, value: Color | Piece | null): ScalarItem | null { return value === null ? null : new ScalarItem(kind, value) }
/** 比较器只读取布尔值或完整图形的有色角数；无信号、冲突和其他类型均无结果。 */
export function signalQuantity(item: Engine): number | null {
    if (item?.getItemType() === "boolean") return item.value ? 1 : 0;
    const shape = itemShape(item);
    return shape?.whole ? countMask(shapeMask(shape)) : null;
}
/** 颜色共用游戏物品身份，使过滤、比较、显示与生成器一致；缺失的扩展色保留旧标量。 */
export function colorSignal(color: Color): Engine { return game.COLOR_ITEM_SINGLETONS[engineColor(color)] ?? scalar("color", color) }
export function installScalars(mod: Engine): void {
    mod.modInterface.registerItem(ScalarItem, (data: string, root: Engine) => {
        if (/^integer:(0|[1-9][0-9]*)$/.test(data)) {
            const count = Number(data.slice(8));
            if (count <= 12) return shapeItem(root, maskShape((1 << count) - 1));
        }
        const item = new ScalarItem(), error = item.deserialize(data); if (error) throw new Error(error);
        return item.kind === "color" ? colorSignal(item.value as Color) : item;
    });
    const colorOrder = new Map(COLORS.map((color, index) => [engineColor(color), index]));
    // 旧颜色别名共用同一物品；选择器去重后按八态顺序显示。
    patch(mod, game.FormElementItemChooser, "bindEvents", function (original, args) {
        if (this.id === "signalItem") {
            const seen = new Set<string>();
            this.items = (this.items as Engine[]).filter(item => {
                if (item.getItemType() !== "color") return true;
                if (seen.has(item.color)) return false;
                seen.add(item.color); return true;
            });
            const colors = (this.items as Engine[]).filter(item => item.getItemType() === "color")
                .sort((a, b) => (colorOrder.get(a.color) ?? COLORS.length) - (colorOrder.get(b.color) ?? COLORS.length));
            let index = 0;
            this.items = (this.items as Engine[]).map(item => item.getItemType() === "color" ? colors[index++]! : item);
        }
        return original(...args);
    });
    // 原版编辑器处理布尔、原色和图形；整数短码不再是可输入的信号。
    patch(mod, game.HUDConstantSignalEdit, "parseSignalCode", function (original, args) {
        const code = String(args[1]).trim();
        if (code.startsWith("integer:")) return null;
        if (!/^(color|piece):/.test(code)) return original(...args);
        const item = new ScalarItem();
        if (item.deserialize(code)) return null;
        return item.kind === "color" ? colorSignal(item.value as Color) : item;
    });
    patch(mod, game.LogicGateSystem, "compute_COMPARE", function (original, args) {
        const [a, b] = args[0];
        if (!(a instanceof ScalarItem) && !(b instanceof ScalarItem)) return original(...args);
        if (!a || !b) return null;
        const leftColor = a instanceof ScalarItem && a.kind === "color" ? a.value : a.getItemType() === "color" ? colorCode(a.color) : null;
        const rightColor = b instanceof ScalarItem && b.kind === "color" ? b.value : b.getItemType() === "color" ? colorCode(b.color) : null;
        return boolItem(leftColor !== null && rightColor !== null ? leftColor === rightColor : a instanceof ScalarItem && b instanceof ScalarItem && a.equals(b));
    });
    // 原版显示器保留自身贴图和普通信号显示；标量在同一显示器上绘制。
    patch(mod, game.DisplaySystem, "getDisplayItem", function (original, args) { return args[0] instanceof ScalarItem ? null : original(...args) });
    patch(mod, game.DisplaySystem, "drawChunk", function (original, args) {
        const result = original(...args), [parameters, chunk] = args;
        for (const entity of chunk.containedEntitiesByLayer.regular as Engine[]) {
            if (!entity.components.Display) continue;
            const item = inputPin(entity, 0);
            if (!(item instanceof ScalarItem)) continue;
            const pos = entity.components.StaticMapEntity.origin;
            item.drawItemCenteredClipped((pos.x + .5) * 32, (pos.y + .5) * 32, parameters, 26);
        }
        return result;
    });
}
