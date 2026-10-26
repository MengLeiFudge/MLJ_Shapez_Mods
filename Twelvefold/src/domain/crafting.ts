import { Shape, RAW_SHAPES, seam, trim, paint, dyeHue, type Dye, type Piece } from "./shape.ts";

export const at = (shape: Shape, index: number, change: (shape: Shape) => Shape): Shape => change(shape.rotate(-index)).rotate(index);
export const open = (shape: Shape, ...indices: number[]): Shape => indices.reduce((result, index) => at(result, index, value => seam(value, true)), shape);
export const erase = (shape: Shape, ...indices: number[]): Shape => indices.reduce((result, index) => at(result, index, value => seam(value, false)), shape);
/** 只用实体切角操作塑形，保留已有颜色与接缝。 */
export function sculpt(period: string, source: Shape = RAW_SHAPES[0]): Shape {
    let shape = source;
    for (let index = 0; index < 12; index++) {
        const piece = period[index % period.length] as Piece;
        if (piece === "A" || piece === "N") shape = at(shape, index, value => trim(value, true));
        if (piece === "D" || piece === "N") shape = at(shape, index, value => trim(value, false));
    }
    return shape;
}
export interface PaintingPlan { hue: Dye; seams: number[]; erased: number[]; coloring: "light" | "deep" | "penetrate" }
/** 每条边只看相邻无色角；三种固定日程共用同一组入口，无制作历史搜索。 */
export function planForTarget(target: Shape): PaintingPlan | null {
    if (!target.whole) return null;
    const layer = target.layers[0]!, hues = new Set(layer.flatMap(slot => dyeHue(slot!.color) ?? []));
    if (hues.size !== 1) return null;
    const hue = [...hues][0]!;
    const erased = layer.flatMap((slot, index) => !slot!.seam && slot!.color === "u" && layer[(index + 11) % 12]!.color === "u" ? [index] : []);
    const seams = layer.flatMap((slot, index) => slot!.seam || erased.includes(index) ? [index] : []);
    for (const coloring of ["light", "deep", "penetrate"] as const) {
        const plan = { hue, seams, erased, coloring };
        if (craftPlan(target, plan).key === target.key) return plan;
    }
    return null;
}
export function craftPlan(target: Shape, plan: PaintingPlan): Shape {
    const period = target.layers[0]!.map(slot => slot!.piece).join("");
    const raw = open(RAW_SHAPES[0], ...plan.seams);
    let shape = plan.coloring === "penetrate" ? sculpt(period, paint(raw, plan.hue)) : sculpt(period, raw);
    shape = paint(shape, plan.hue);
    if (plan.coloring === "deep") shape = paint(shape, plan.hue);
    return erase(shape, ...plan.erased);
}
