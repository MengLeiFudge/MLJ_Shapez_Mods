import { Shape, RAW_SHAPES, BASIC_COLORS, colorMode, type Dye, type Piece } from "./shape.ts";
import { operate, type Operation } from "./operations.ts";
export const GENERATOR_VERSION = 6;
export const PAIR_REQUIRED = 1000;
export class Random {
    private state: number;
    constructor(seed: string | number) {
        let hash = 2166136261;
        for (const char of String(seed)) { hash ^= char.charCodeAt(0); hash = Math.imul(hash, 16777619) }
        this.state = hash >>> 0;
    }
    next(): number {
        this.state = (this.state + 0x6d2b79f5) >>> 0;
        let value = this.state; value = Math.imul(value ^ (value >>> 15), value | 1);
        value ^= value + Math.imul(value ^ (value >>> 7), value | 61);
        return ((value ^ (value >>> 14)) >>> 0) / 4294967296;
    }
    int(limit: number): number { return Math.floor(this.next() * limit) }
    pick<T>(values: readonly T[]): T { if (!values.length) throw new Error("Empty random selection"); return values[this.int(values.length)]! }
}
export interface Order {
    id: number; keys: [string, string]; delivered: [number, number]; generator: number;
    /** soloRequired 仅保留旧存档接口，0 表示单目标路线已停用。 */
    soloRequired: number; pairRequired: number;
}
export type Difficulty = 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10;
/** 自由模式的出题阶段；七色跳过两项偏色阶段。 */
export function difficultyForLevel(id: number): Difficulty {
    if (id <= 5) return 1;
    if (id <= 10) return 2;
    if (id <= 15) return 3;
    if (id <= 20) return 4;
    if (id <= 30) return 5;
    if (id <= 40) return 6;
    if (id <= 50) return 7;
    if (colorMode === 13 && id <= 60) return 8;
    if (colorMode === 13 && id <= 70) return 9;
    return 10;
}
const dyes: readonly Dye[] = ["r", "g", "b"];
const process = (shape: Shape, operation: Operation, dye?: Dye, steps?: number): Shape =>
    operate(operation, { shapes: [shape], dye, steps }).products[0]!;
/** 对准单角工位再恢复朝向，生成器不具有实体机器之外的变换能力。 */
function at(shape: Shape, index: number, operation: Operation): Shape {
    return process(process(process(shape, "rotate", undefined, -index), operation), "rotate", undefined, index);
}
/** 三角成组形成外缘，小尖和圆弧分散在组间，不要求对称。 */
function outline(random: Random): Piece[] {
    const count = 3 + random.int(2), points = count === 3 ? 1 + random.int(2) : random.int(3);
    const available = Array.from({ length: count }, (_, i) => i), pointed = new Set<number>();
    for (let i = 0; i < points; i++) pointed.add(available.splice(random.int(available.length), 1)[0]!);
    const arcs = Array<number>(count).fill(0);
    for (let i = 0; i < 12 - count * 2 - points; i++) arcs[random.int(count)]!++;
    const pieces: Piece[] = [];
    for (let i = 0; i < count; i++) pieces.push("D", ...(pointed.has(i) ? ["N" as const] : []), "A", ...Array<Piece>(arcs[i]!).fill("E"));
    const offset = random.int(12);
    return [...pieces.slice(offset), ...pieces.slice(0, offset)];
}
/** 从完整灰圆切削出指定片型，保留合法加工路径。 */
function cutPieces(pieces: readonly Piece[]): Shape {
    let shape = RAW_SHAPES[0];
    pieces.forEach((piece, index) => {
        if (piece === "A" || piece === "N") shape = at(shape, index, "trimLeft");
        if (piece === "D" || piece === "N") shape = at(shape, index, "trimRight");
    });
    return shape;
}
/** 两路使用同一染料日程；即使换料、消缝，也不重新获得染色轮次。 */
type Palette = readonly [Dye, Dye, Dye];
function preform(random: Random, pieces: readonly Piece[], stage: Difficulty, palette: Palette, recipe?: "fallback"): Shape | null {
    let shape = cutPieces(pieces);
    const offset = random.int(12), count = 3 + random.int(2);
    const seams = recipe ? [0, 4, 8] : Array.from({ length: count }, (_, i) => (offset + Math.floor(i * 12 / count) + random.int(2)) % 12);
    for (const index of seams) shape = at(shape, index, "seamCut");
    const [first, second] = palette;
    shape = process(shape, "paint", first);
    if (stage === 1) return shape;
    if (stage <= 3) {
        shape = process(shape, "paint", second);
        return stage === 3 ? at(shape, recipe ? 0 : random.pick(seams), "seamErase") : shape;
    }
    if (stage === 8) {
        shape = at(shape, recipe ? 0 : random.pick(seams), "seamErase");
        shape = process(process(shape, "paint", second), "paint", second);
        return shape.layers[0]!.some(slot => !BASIC_COLORS.includes(slot!.color)) ? shape : null;
    }
    const closed = shape.layers[0]!.flatMap((slot, i) => slot!.seam ? [] : [i]);
    const before = shape;
    shape = process(at(shape, recipe ? 10 : random.pick(closed), "seamCut"), "paint", second);
    if (stage === 9) {
        shape = at(shape, recipe ? 0 : random.pick(seams), "seamErase");
        shape = process(shape, "paint", second);
        return shape.layers[0]!.some(slot => !BASIC_COLORS.includes(slot!.color)) ? shape : null;
    }
    return before.layers[0]!.some((slot, i) => slot!.color === "u" && shape.layers[0]![i]!.color === second) ? shape : null;
}
/** 最多在第一次交换后引入剩余原色；其余交换只消缝和旋转。 */
function afterSwap(random: Random, shape: Shape, stage: Difficulty, dye?: Dye, recipe?: "fallback"): Shape | null {
    if (stage < 6) return shape;
    shape = at(shape, recipe ? 0 : random.pick([0, 6]), "seamErase");
    shape = process(shape, "rotate", undefined, recipe ? 3 : 1 + random.int(5));
    if (!dye) return shape;
    const painted = process(shape, "paint", dye);
    return stage === 7 && painted.key === shape.key ? null : painted;
}
function exchange(a: Shape, b: Shape): [Shape, Shape] {
    const result = operate("swap", { shapes: [a, b] }).products;
    return [result[0]!, result[1]!];
}
/** 轮廓与着色质量独立检查，约束交换后的最终产物。 */
function readable(shape: Shape): boolean {
    const layer = shape.layers[0]!;
    if (layer.filter(slot => slot?.piece === "E").length > 5 || layer.filter(slot => slot?.piece === "N").length > 3) return false;
    if (layer.filter(slot => slot?.color !== "u").length < 8) return false;
    let jumps = 0;
    for (let i = 0; i < 12; i++) {
        const piece = layer[i]!.piece, previous = layer[(i + 11) % 12]!.piece;
        if (piece === "N" && previous === "N" && layer[(i + 1) % 12]!.piece === "N") return false;
        const start = piece === "E" || piece === "D" ? 1 : .5, end = previous === "E" || previous === "A" ? 1 : .5;
        if (start !== end) jumps++;
    }
    return jumps <= 4;
}
export function pairIdentity(shapes: readonly Shape[]): string { return shapes.map(shape => shape.canonical).sort().join("/") }
/** 同一地图、关号、色数与生成器版本得到同一题目，正常换关与载入刷新共用。 */
export function generateOrder(seed: number, id: number): Order {
    if (!Number.isSafeInteger(id) || id < 1) throw new Error("Invalid order id");
    const stage = difficultyForLevel(id), random = new Random(`${seed}:${id}:${colorMode}:${GENERATOR_VERSION}`);
    const first = random.pick(dyes), second = random.pick(dyes.filter(dye => dye !== first));
    const palette: Palette = [first, second, dyes.find(dye => dye !== first && dye !== second)!];
    // 十三色综合题也只用三轮染色，每种原色至多出现两次。
    const coloring: Difficulty = stage === 10 && colorMode === 13 ? random.pick([4, 8, 9] as const) : stage;
    const repaint = (stage === 7 || stage === 10) && coloring !== 8 && coloring !== 9 ? palette[2] : undefined;
    const make = (pair: readonly [Shape, Shape]): Order | null => {
        if (!pair.every(readable) || (stage >= 5 && pair[0].equivalent(pair[1]))) return null;
        const colors = pair.flatMap(shape => shape.layers[0]!.map(slot => slot!.color));
        if (stage <= 7 && colors.some(color => !BASIC_COLORS.includes(color))) return null;
        if (stage === 8 && colors.every(color => BASIC_COLORS.includes(color))) return null;
        if (stage === 9 && colors.every(color => BASIC_COLORS.includes(color))) return null;
        const rotation = random.int(12), shapes = pair.map(shape => process(shape, "rotate", undefined, rotation));
        return { id, keys: [shapes[0]!.key, shapes[1]!.key], delivered: [0, 0], generator: GENERATOR_VERSION, soloRequired: 0, pairRequired: PAIR_REQUIRED };
    };
    for (let attempt = 0; attempt < 64; attempt++) {
        let a = preform(random, outline(random), coloring, palette), b = stage <= 4 ? a : preform(random, outline(random), coloring, palette);
        if (!a || !b) continue;
        if (stage <= 4) { const order = make([a, b]); if (order) return order; continue }
        const swaps = stage === 10 ? 2 + random.int(2) : 1;
        const seen = new Set([pairIdentity([a, b])]);
        for (let step = 0; step < swaps; step++) {
            const before = pairIdentity([a, b]);
            [a, b] = exchange(a, b);
            const identity = pairIdentity([a, b]);
            if (identity === before || seen.has(identity)) { a = null; break }
            seen.add(identity);
            a = afterSwap(random, a, stage, step === 0 ? repaint : undefined); b = afterSwap(random, b, stage, step === 0 ? repaint : undefined);
            if (!a || !b) break;
            seen.add(pairIdentity([a, b]));
        }
        if (a && b) { const order = make([a, b]); if (order) return order }
    }
    // 综合题保底用双色备料＋一次第三原色，避免偏色备料在连续消缝后低于八角有色。
    // 仅第二份备料含 N，交换和旋转不会让双目标等价。
    const fallbackColoring = stage === 10 ? 4 : coloring;
    const fallbackDye = stage === 7 || stage === 10 ? palette[2] : undefined;
    let a = preform(random, ["D", "A", "D", "A", "D", "A", "D", "A", "D", "A", "E", "E"], fallbackColoring, palette, "fallback");
    let b = stage <= 4 ? a : preform(random, ["D", "A", "D", "A", "D", "N", "A", "D", "A", "D", "A", "E"], fallbackColoring, palette, "fallback");
    if (a && b && stage >= 5) {
        for (let step = 0; step < (stage === 10 ? 2 : 1); step++) {
            const pair = exchange(a, b);
            a = afterSwap(random, pair[0], stage, step === 0 ? fallbackDye : undefined, "fallback"); b = afterSwap(random, pair[1], stage, step === 0 ? fallbackDye : undefined, "fallback");
            if (!a || !b) break;
        }
    }
    if (a && b) { const order = make([a, b]); if (order) return order }
    throw new Error("Unable to construct staged targets");
}
