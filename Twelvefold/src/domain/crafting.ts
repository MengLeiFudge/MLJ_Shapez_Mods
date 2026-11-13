import { Shape, RAW_SHAPES, seam, trim, paint, DYES, type Dye, type Piece } from "./shape.ts";
import { ALL_ANGLES, angleMask, colorMask, seamMask, countMask, adjacentEdges, edgeVertices, geometryTemplate, seamTemplate, cutTemplate, eraseTemplate, safeSeams } from "./templates.ts";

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
export type Route = "plain" | "erase";
export type Difficulty = 1 | 2 | 3 | 4;
export type Guard = "A" | "E";
/** 每轮的切削、开缝及清色信号；全部由最终目标直接计算。 */
export interface PaintingStep { dye: Dye; geometry: Shape; desired: number; erase: number; safe: number; working: number }
export interface PaintingPlan { steps: readonly PaintingStep[] }
/** 同数量原色允许任意先后；出题时对所有等数顺序使用同一套固定规则。 */
export function dyeOrders(target: Shape): readonly (readonly Dye[])[] {
    const masks = DYES.map(dye => colorMask(target, dye)), used = DYES.filter((_, i) => masks[i]);
    const permutations = (rest: readonly Dye[]): Dye[][] => rest.length ? rest.flatMap(dye => permutations(rest.filter(value => value !== dye)).map(tail => [dye, ...tail])) : [[]];
    return permutations(used).filter(order => order.every((dye, i) => !i || countMask(colorMask(target, order[i - 1]!)) <= countMask(colorMask(target, dye))));
}
/** 固定轮次、固定局部判断，不尝试缝组合、角序列或染色方案。 */
export function planForTarget(target: Shape, route: Route, difficulty: Difficulty, order = dyeOrders(target)[0]!, guard: Guard = "A"): PaintingPlan | null {
    if (!target.whole || !order.length) return null;
    const wanted = order.map(dye => colorMask(target, dye)), gray = colorMask(target, "u"), finalSeams = seamMask(target);
    let retained = 0, futureClear = 0;
    const cleared = wanted.map((mask, k) => {
        retained |= mask;
        return route === "plain" || (difficulty === 1 && k !== order.length - 1) ? 0 : adjacentEdges(difficulty === 4 ? ALL_ANGLES ^ retained : gray);
    });
    const allowed = wanted.map(() => 0), candidates = wanted.map(() => 0);
    let futureEdges = 0;
    for (let k = order.length - 1; k >= 0; k--) {
        futureEdges |= cleared[k]!; futureClear |= edgeVertices(cleared[k]!);
        allowed[k] = wanted[k]! | futureClear; candidates[k] = finalSeams | futureEdges;
    }
    const first = Array.from({ length: 12 }, (_, i) => { const k = wanted.findIndex(mask => !!(mask & (1 << i))); return k < 0 ? order.length : k });
    const release = Array.from({ length: 12 }, (_, i) => allowed.reduce((last, mask, k) => mask & (1 << i) ? last : k + 1, 0));
    let previous = RAW_SHAPES[0];
    const steps: PaintingStep[] = order.map((dye, k) => {
        const geometry = new Shape([target.layers[0]!.map((slot, i) => {
            let piece = slot!.piece;
            const prev = previous.layers[0]![i]!.piece;
            if (difficulty >= 3) {
                if (k < Math.min(first[i]!, release[i]!)) piece = prev;
                else if ((route === "erase" || difficulty === 4) && piece === "N" && (prev === "E" || prev === "A")) {
                    const blocked = ((candidates[k]! & (1 << i)) && !(allowed[k]! & (1 << ((i + 1) % 12)))) ||
                        ((candidates[k]! & (1 << ((i + 1) % 12))) && !(allowed[k]! & (1 << ((i + 11) % 12))));
                    if (blocked) piece = guard === "E" && prev === "E" ? "E" : "A";
                }
            }
            return { piece, color: "u", seam: false };
        })]);
        previous = geometry;
        return { dye, geometry, desired: wanted[k]!, erase: cleared[k]!, safe: safeSeams(geometry, ALL_ANGLES ^ allowed[k]!), working: 0 };
    });
    for (let k = 0; k < steps.length; k++) {
        const step = steps[k]!;
        step.working = route === "plain" && difficulty === 1 ? finalSeams : angleMask(edge => {
            const nextClear = steps.findIndex((value, j) => j >= k && !!(value.erase & (1 << edge)));
            if (nextClear < 0 && !(finalSeams & (1 << edge))) return false;
            const end = nextClear < 0 ? steps.length - 1 : nextClear;
            return steps.every((value, j) => j < k || j > end || !!(value.safe & (1 << edge)));
        });
    }
    const plan = { steps };
    return craftPlan(target, plan).key === target.key ? plan : null;
}
/** 按真实加工原语重放；补开消色缝与收尾切终形不能省略。 */
export function craftPlan(target: Shape, plan: PaintingPlan): Shape {
    let shape = RAW_SHAPES[0];
    for (const step of plan.steps) {
        shape = paint(cutTemplate(shape, seamTemplate(step.geometry, step.working)), step.dye);
        if (step.erase) {
            const eraser = seamTemplate(RAW_SHAPES[0], step.erase);
            shape = eraseTemplate(cutTemplate(shape, eraser), eraser);
        }
    }
    return cutTemplate(shape, seamTemplate(geometryTemplate(target, ALL_ANGLES), seamMask(target)));
}
/** 无消色时覆盖只会扩大，且每种成分必有一条最终缝的两端保留它；违反任一条件即可排除所有无消色路线。 */
export function requiresErasure(target: Shape): boolean {
    const masks = DYES.map(dye => colorMask(target, dye)).filter(Boolean);
    return masks.some(a => masks.some(b => !!(a & ~b) && !!(b & ~a))) || masks.some(mask => !(adjacentEdges(mask) & seamMask(target)));
}
/** 只接纳本档必需、后续各档都能制作的题；两种挡色办法与等数原色排序都须兼容。 */
export function acceptsTarget(target: Shape, route: Route, difficulty: Difficulty): boolean {
    if (!target.whole || (route === "erase" && !requiresErasure(target))) return false;
    const orders = dyeOrders(target);
    const supports = (tier: Difficulty, guard: Guard = "A"): boolean => orders.every(order => !!planForTarget(target, route, tier, order, guard));
    if (!supports(difficulty)) return false;
    for (let tier = 1; tier < difficulty; tier++) if (orders.some(order => !!planForTarget(target, route, tier as Difficulty, order))) return false;
    for (let tier = difficulty; tier <= 4; tier++) {
        if (tier > difficulty && !supports(tier as Difficulty)) return false;
        if (tier >= 3 && (route === "erase" || tier === 4) && !supports(tier as Difficulty, "E")) return false;
    }
    return true;
}
