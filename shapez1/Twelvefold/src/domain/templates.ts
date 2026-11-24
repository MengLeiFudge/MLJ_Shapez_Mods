import { Shape, RAW_SHAPES, COLOR_BITS, DYE_COST, DYE_CAPACITY, mod12, type Color, type Piece } from "./shape.ts";
export const ALL_ANGLES = (1 << 12) - 1;
const CUT_BITS: Record<Piece, number> = { E: 0, A: 1, D: 2, N: 3 };
const CUT_PIECES: readonly Piece[] = ["E", "A", "D", "N"];
/** 十二位选区只表示位置；每个角的颜色与实际接缝仍由 Shape 保存。 */
export function angleMask(select: (index: number) => boolean): number {
    let mask = 0;
    for (let i = 0; i < 12; i++) if (select(i)) mask |= 1 << i;
    return mask;
}
/** 无色精确匹配；有色选中含有该颜色全部 RGB 成分的角。 */
export function colorMask(shape: Shape, color: Color): number {
    const bits = COLOR_BITS[color];
    return angleMask(i => { const slot = shape.layers[0]![i]; return !!slot && (bits === 0 ? slot.color === "u" : (COLOR_BITS[slot.color] & bits) === bits) });
}
/** 返回图形已有缝的边选区。 */
export function seamMask(shape: Shape): number { return angleMask(i => !!shape.layers[0]![i]?.seam) }
/** 掩码以完整无缝圆显示：白角选中、灰角未选中，空选区仍有合法信号。 */
export function maskShape(mask: number): Shape {
    return new Shape([RAW_SHAPES[0].layers[0]!.map((slot, i) => ({ ...slot!, color: mask & (1 << i) ? "w" : "u" }))]);
}
/** 将有色角读为选中；颜色种类与片型不参与选区逻辑。 */
export function shapeMask(shape: Shape): number { return angleMask(i => !!shape.layers[0]![i] && shape.layers[0]![i]!.color !== "u") }
/** 统计合法十二位选区中的选中位置数。 */
export function countMask(mask: number): number { let count = 0; for (let bits = mask; bits; bits &= bits - 1) count++; return count }
/** seam i 位于角 i 与逆时针前角之间。 */
export function adjacentEdges(mask: number): number { return mask & (((mask << 1) & ALL_ANGLES) | (mask >> 11)) }
/** 边选区转换为两侧相邻角的并集，包含 11/0 环绕。 */
export function edgeVertices(mask: number): number { return mask | (mask >> 1) | ((mask & 1) << 11) }
/** 选中角取目标片型，其余保留圆扇；模板不携带原有颜色或缝。 */
export function geometryTemplate(target: Shape, selected: number): Shape {
    return new Shape([target.layers[0]!.map((slot, i) => ({ piece: selected & (1 << i) ? slot!.piece : "E", color: "u", seam: false }))]);
}
/** 只替换信号模板上的缝；实体开缝由 cutTemplate 的并集规则执行。 */
export function seamTemplate(shape: Shape, mask: number): Shape {
    return new Shape([shape.layers[0]!.map((slot, i) => slot && { ...slot, seam: !!(mask & (1 << i)) })]);
}
/** 实体按模板加切角、加缝，保持颜色；不补材料、不消已有缝。 */
export function cutTemplate(shape: Shape, template: Shape): Shape {
    return new Shape([shape.layers[0]!.map((slot, i) => ({ ...slot!,
        piece: CUT_PIECES[CUT_BITS[slot!.piece] | CUT_BITS[template.layers[0]![i]!.piece]]!,
        seam: slot!.seam || template.layers[0]![i]!.seam,
    }))]);
}
/** 选中角增加一侧切削，保留颜色、接缝与未选中角。 */
export function trimCorners(shape: Shape, selected: number, side: "left" | "right"): Shape {
    const cuts = side === "left" ? 1 : 2;
    return new Shape([shape.layers[0]!.map((slot, i) => ({ ...slot!,
        piece: selected & (1 << i) ? CUT_PIECES[CUT_BITS[slot!.piece] | cuts]! : slot!.piece,
    }))]);
}
/** 仅修改图形信号的片型；不向实体加工提供补材料操作。 */
export function restoreCorners(shape: Shape, selected: number): Shape {
    return new Shape([shape.layers[0]!.map((slot, i) => ({ ...slot!, piece: selected & (1 << i) ? "E" : slot!.piece }))]);
}
/** 仅消除实体确实存在且模板选中的缝，同时清空相邻角；未开缝不会凭空清色。 */
export function eraseTemplate(shape: Shape, template: Shape): Shape {
    const removed = seamMask(shape) & seamMask(template), cleared = edgeVertices(removed);
    return new Shape([shape.layers[0]!.map((slot, i) => ({ ...slot!, seam: slot!.seam && !(removed & (1 << i)), color: cleared & (1 << i) ? "u" : slot!.color }))]);
}
/** 每条缝两侧固定至多四角；累计耗量不超过容量的角组成覆盖选区。 */
export function seamReach(shape: Shape, edge: number): number {
    let result = 0;
    for (const direction of [-1, 1]) {
        let capacity = DYE_CAPACITY;
        for (let offset = 0; offset < 4; offset++) {
            const i = mod12(edge + (direction < 0 ? -1 - offset : offset));
            capacity -= DYE_COST[shape.layers[0]![i]!.piece];
            if (capacity < 0) break;
            result |= 1 << i;
        }
    }
    return result;
}
/** 固定局部几何判断，不尝试缝组合或加工方案；所有安全入口可以同时使用。 */
export function safeSeams(shape: Shape, forbidden: number): number { return angleMask(i => !(seamReach(shape, i) & forbidden)) }
/** 多个入口的染色覆盖取并集；不重复计算叠色次数。 */
export function coveredAngles(shape: Shape, seams: number): number {
    let covered = 0;
    for (let i = 0; i < 12; i++) if (seams & (1 << i)) covered |= seamReach(shape, i);
    return covered;
}
