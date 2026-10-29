import { Shape, RAW_SHAPES, seam, trim, paint, COLOR_BITS, type Dye, type Piece } from "./shape.ts";
import { ALL_ANGLES, colorMask, seamMask, countMask, adjacentEdges, edgeVertices, geometryTemplate, seamTemplate, cutTemplate, eraseTemplate, safeSeams, coveredAngles } from "./templates.ts";

export const at = (shape: Shape, index: number, change: (shape: Shape) => Shape): Shape => change(shape.rotate(-index)).rotate(index);
export const open = (shape: Shape, ...indices: number[]): Shape => indices.reduce((result, index) => at(result, index, value => seam(value, true)), shape);
export const erase = (shape: Shape, ...indices: number[]): Shape => indices.reduce((result, index) => at(result, index, value => seam(value, false)), shape);
/** 对指定角执行切削；N依次左右切，保留颜色、接缝及已有切削。 */
export function cutCorners(shape: Shape, piece: Exclude<Piece, "E">, ...indices: number[]): Shape {
    for (const index of indices) {
        if (piece !== "D") shape = at(shape, index, value => trim(value, true));
        if (piece !== "A") shape = at(shape, index, value => trim(value, false));
    }
    return shape;
}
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
export type Difficulty = 1 | 2 | 3 | 4 | 5 | 6;
/** 每轮的切削、开缝及清色信号；全部由最终目标直接计算。 */
export interface PaintingStep { dye: Dye; geometry: Shape; desired: number; erase: number; safe: number; retained: number; working: number }
export interface PaintingPlan { steps: readonly PaintingStep[]; difficulty: Difficulty }
/** 先确定首次染色时机，再用安全入口并集构造路线；不枚举任何制作方案。 */
export function planForTarget(target: Shape, difficulty: Difficulty = 6): PaintingPlan | null {
    if (!target.whole) return null;
    const colors = (["r", "g", "b"] as const).map(dye => ({ dye, mask: colorMask(target, dye) }))
        .filter(value => value.mask).sort((a, b) => countMask(a.mask) - countMask(b.mask) || COLOR_BITS[a.dye] - COLOR_BITS[b.dye]);
    if (!colors.length || colors.length > (difficulty === 1 ? 1 : difficulty <= 3 ? 2 : 3)) return null;
    const uncolored = colorMask(target, "u"), finalSeams = seamMask(target);
    let prefix = 0;
    const steps: PaintingStep[] = colors.map(({ dye, mask }) => {
        prefix |= mask;
        const geometry = geometryTemplate(target, uncolored | prefix);
        const erased = difficulty >= 5 ? adjacentEdges(ALL_ANGLES ^ prefix) : difficulty >= 3 ? adjacentEdges(uncolored) : 0;
        const safe = safeSeams(geometry, ALL_ANGLES ^ (mask | edgeVertices(erased)));
        return { dye, geometry, desired: mask, erase: erased, safe, retained: 0, working: 0 };
    });
    let futureSafe = ALL_ANGLES;
    for (let i = steps.length - 1; i >= 0; i--) {
        const step = steps[i]!; futureSafe &= step.safe;
        step.retained = difficulty === 6 ? finalSeams & futureSafe : finalSeams;
    }
    const commonSafe = steps.reduce((mask, step) => mask & step.safe, ALL_ANGLES);
    if (difficulty < 6 && (finalSeams & ~commonSafe)) return null;
    for (const step of steps) {
        step.working = step.retained | (step.erase & (difficulty <= 4 ? commonSafe : step.safe));
        if (step.desired & ~coveredAngles(step.geometry, step.working)) return null;
    }
    return { steps, difficulty };
}
/** 沿实体原语执行已算出的方案；生成器用结果一致性守住出题边界。 */
export function craftPlan(target: Shape, plan: PaintingPlan): Shape {
    let shape = RAW_SHAPES[0];
    for (const step of plan.steps) {
        shape = paint(cutTemplate(shape, seamTemplate(step.geometry, step.working)), step.dye);
        if (plan.difficulty >= 5) {
            const eraser = seamTemplate(RAW_SHAPES[0], step.erase);
            shape = eraseTemplate(cutTemplate(shape, eraser), eraser);
        }
    }
    if (plan.difficulty === 3 || plan.difficulty === 4) {
        const eraser = seamTemplate(RAW_SHAPES[0], plan.steps[plan.steps.length - 1]!.erase);
        shape = eraseTemplate(cutTemplate(shape, eraser), eraser);
    }
    return cutTemplate(shape, seamTemplate(RAW_SHAPES[0], seamMask(target)));
}
