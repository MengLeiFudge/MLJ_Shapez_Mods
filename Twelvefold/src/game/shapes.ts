import { Shape, COLOR_HEX, blocks, paint, dyeHue, type Piece, type Slot } from "../domain/shape.ts";
import { game, patch, type Engine } from "./api.ts";
import { engineColor, colorCode, installColors } from "./colors.ts";
export { engineColor, colorCode } from "./colors.ts";
const definitions = new WeakMap<object, Shape>();
export function fromDefinition(definition: Engine): Shape | null {
    if (!definition || !Array.isArray(definition.layers) || definition.layers[0]?.length !== 12) return null;
    const cached = definitions.get(definition); if (cached) return cached;
    let shape: Shape;
    try {
        shape = new Shape(definition.layers.map((layer: Engine[]) => layer.map((slot: Engine): Slot | null => slot ? {
            piece: String(slot.subShape).slice(-1) as Piece, color: colorCode(slot.color)!, seam: slot.seam,
        } : null)));
    } catch { return null }
    definitions.set(definition, shape); return shape;
}
export function toDefinition(shape: Shape): Engine {
    const definition = new game.ShapeDefinition({ layers: shape.layers.map(layer => layer.map(slot => slot && { subShape: `tf${slot.piece}`, color: engineColor(slot.color), seam: slot.seam })) });
    definition.cachedHash = shape.key; definitions.set(definition, shape); return definition;
}
export function shapeItem(root: Engine, shape: Shape): Engine { return root.shapeDefinitionMgr.getShapeItemFromDefinition(toDefinition(shape)) }
export function itemShape(item: Engine): Shape | null { return item?.getItemType() === "shape" ? fromDefinition(item.definition) : null }
const radii = (piece: Piece): readonly [number, number] => {
    const low = .5;
    return piece === "E" ? [1, 1] : piece === "N" ? [low, low] : piece === "D" ? [1, low] : [low, 1];
};
/** 以背景圆半径为1，图形沿用原版9/11.5的显示比例。 */
const SHAPE_RADIUS = 9 / 11.5;
/** 接缝端点保留既有显示半径，独立于图形轮廓大小。 */
const SEAM_RADIUS = .9 * 1.06;
/** 几何轮廓与切缝分开绘制；显示缩放不改变领域模型的片型。 */
export function drawShape(shape: Shape, context: CanvasRenderingContext2D, width: number, height = width, dpi = 1, displayLevel = 0): void {
    context.save(); context.translate(width * dpi / 2, height * dpi / 2); context.scale(width * dpi / 2, height * dpi / 2);
    context.beginPath(); context.arc(0, 0, 1, 0, Math.PI * 2); context.fillStyle = game.THEME.items.circleBackground; context.fill();
    shape.layers.forEach((layer, level) => {
        const scale = SHAPE_RADIUS * [1, .75, .5][level + displayLevel]!; context.save(); context.scale(scale, scale);
        const point = (angle: number, radius: number): [number, number] => [Math.sin(angle) * radius, -Math.cos(angle) * radius];
        const boundary = (i: number, slot: Slot, fill = false): void => {
            const [start, end] = radii(slot.piece), a = i * Math.PI / 6, b = (i + 1) * Math.PI / 6;
            if (fill) context.lineTo(...point(a, start)); else context.moveTo(...point(a, start));
            if (slot.piece === "E") context.arc(0, 0, start, a - Math.PI / 2, b - Math.PI / 2);
            else if (slot.piece === "N") {
                context.lineTo(...point((a + b) / 2, 2 * Math.cos(Math.PI / 12) / 3));
                context.lineTo(...point(b, end));
            }
            else context.lineTo(...point(b, end));
        };
        // 连续块的同色段共用外轮廓；跨第 11/0 槽继续递增角度，整环从颜色变化处起笔。
        for (const block of blocks(layer)) {
            let start = block[0]!;
            if (block.length === 12 && !layer[start]!.seam) start = block.find(i => layer[i]!.color !== layer[(i + 11) % 12]!.color) ?? start;
            let offset = 0;
            while (offset < block.length) {
                const color = layer[(start + offset) % 12]!.color;
                let end = offset + 1;
                while (end < block.length && layer[(start + end) % 12]!.color === color) end++;
                context.beginPath(); context.moveTo(0, 0);
                for (let n = offset; n < end; n++) boundary(start + n, layer[(start + n) % 12]!, true);
                context.closePath(); context.fillStyle = COLOR_HEX[color]; context.fill();
                // 同色细描边覆盖不同色段共边处的抗锯齿空隙，随后用原有黑线标示真实轮廓与切缝。
                context.strokeStyle = COLOR_HEX[color]; context.lineWidth = .025 / scale; context.lineJoin = "round"; context.stroke();
                offset = end;
            }
        }
        // 分段轮廓用圆头覆盖尖角处的同色补边，避免平头端点露色。
        context.strokeStyle = "#383c50"; context.lineWidth = .025 / scale; context.lineJoin = "round"; context.lineCap = "round";
        layer.forEach((slot, i) => {
            if (!slot) return;
            context.beginPath(); boundary(i, slot);
            const angle = i * Math.PI / 6, nextAngle = (i + 1) * Math.PI / 6, [start, end] = radii(slot.piece);
            const previous = layer[(i + 11) % 12], next = layer[(i + 1) % 12];
            if (!previous) { context.moveTo(0, 0); context.lineTo(...point(angle, start)) }
            else if (radii(previous.piece)[1] !== start) { context.moveTo(...point(angle, radii(previous.piece)[1])); context.lineTo(...point(angle, start)) }
            if (!next) { context.moveTo(0, 0); context.lineTo(...point(nextAngle, end)) }
            context.stroke();
        });
        // 接缝端点使用固定显示半径；线宽抵消当前缩放，图形缩小时仍保留原样。
        context.beginPath();
        layer.forEach((slot, i) => {
            if (!slot?.seam) return;
            context.moveTo(0, 0); context.lineTo(...point(i * Math.PI / 6, SEAM_RADIUS / SHAPE_RADIUS));
        });
        context.lineCap = "round"; context.lineJoin = "round";
        context.strokeStyle = "#eef1f5"; context.lineWidth = .075 / scale; context.stroke();
        context.strokeStyle = "#252936"; context.lineWidth = .04 / scale; context.stroke();
        context.restore();
    });
    context.restore();
}
export function installShapes(mod: Engine): void {
    installColors(mod);
    for (const piece of ["E", "N", "D", "A"]) {
        game.enumSubShapeToShortcode[`tf${piece}`] = piece; game.enumShortcodeToSubShape[piece] = `tf${piece}`;
    }
    const oldParser = game.ShapeDefinition.fromShortKey.bind(game.ShapeDefinition);
    game.ShapeDefinition.fromShortKey = (key: string): Engine => key.split(":")[0]?.length === 24 ? toDefinition(Shape.parse(key)) : oldParser(key);
    const oldValidator = game.ShapeDefinition.isValidShortKey.bind(game.ShapeDefinition);
    game.ShapeDefinition.isValidShortKey = (key: string): boolean => {
        if (typeof key !== "string") return false;
        if (key.split(":")[0]?.length !== 24) return oldValidator(key);
        try { Shape.parse(key); return true } catch { return false }
    };
    patch(mod, game.ShapeDefinition, "getHash", function (original, args) { return fromDefinition(this)?.key ?? original(...args) });
    patch(mod, game.ShapeDefinition, "internalGenerateShapeBuffer", function (original, args) {
        const shape = fromDefinition(this); if (!shape) return original(...args);
        drawShape(shape, args[1], args[2], args[3], args[4]);
    });
    patch(mod, game.ShapeDefinition, "deserialize", function (original, args) {
        if (typeof args[0] !== "string" || args[0].split(":")[0]?.length !== 24) return original(...args);
        try { const shape = Shape.parse(args[0]); this.layers = toDefinition(shape).layers; this.cachedHash = shape.key; definitions.set(this, shape) } catch (error) { return String(error) }
    });
    const unary: Record<string, (shape: Shape) => Shape> = { cloneRotateCW: shape => shape.rotate(1), cloneRotateCCW: shape => shape.rotate(-1), cloneRotate180: shape => shape.rotate(6) };
    for (const [method, action] of Object.entries(unary)) patch(mod, game.ShapeDefinition, method, function (original, args) { const shape = fromDefinition(this); return shape ? toDefinition(action(shape)) : original(...args) });
    patch(mod, game.ShapeDefinition, "cloneAndPaintWith", function (original, args) {
        const shape = fromDefinition(this), dye = dyeHue(colorCode(args[0]));
        return shape ? toDefinition(dye ? paint(shape, dye) : shape) : original(...args);
    });
}
