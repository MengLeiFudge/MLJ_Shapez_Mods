import { Shape, RAW_SHAPES, DYES, BIT_COLORS, COLOR_BITS, paint, ring } from "./shape.ts";
import { acceptsTarget, type Difficulty, type Route } from "./crafting.ts";
import { ALL_ANGLES, seamTemplate, seamMask, cutTemplate, eraseTemplate, colorMask } from "./templates.ts";
import { ROUTE_SEEDS } from "./route-seeds.ts";
export type { Difficulty, Route } from "./crafting.ts";
export const GENERATOR_VERSION = 10;
export function freeplayRequirement(id: number): number {
    return Math.min(144, Math.ceil(12 * Math.max(1, id / 5)));
}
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
export interface Order { id: number; key: string; delivered: number; generator: number; required: number; edited: boolean }
const COLOR_SHARES = [[1, 0, 0], [.5, .5, 0], [.25, .25, .5], [.2, .2, .6], [.15, .15, .7], [.1, .1, .8]] as const;
const TIER_SHARES = [[1, 0, 0, 0], [.3, .7, 0, 0], [.1, .2, .7, 0], [.05, .1, .15, .7], [.08, .12, .25, .55], [.06, .1, .24, .6]] as const;
/** 每十关开放下一档，第四档以后无限混合出题。 */
export function difficultyForLevel(id: number): Difficulty { return Math.min(4, Math.floor((id - 1) / 10) + 1) as Difficulty }
function weighted(random: Random, weights: readonly number[]): number {
    let value = random.next();
    for (let i = 0; i < weights.length; i++) { value -= weights[i]!; if (value < 0) return i }
    return weights.length - 1;
}
function shuffled<T>(random: Random, source: readonly T[]): T[] {
    const values = [...source];
    for (let i = values.length - 1; i > 0; i--) { const j = random.int(i + 1); [values[i], values[j]] = [values[j]!, values[i]!] }
    return values;
}
/** 对称限定片型，颜色和缝独立；镜像时A/D互换，不能只倒序片型字母。 */
function symmetricGeometry(random: Random): Shape {
    const mode = random.int(4);
    if (mode === 0) return ring(shuffled(random, ["E", "A", "D", "N"]).join(""));
    const half = shuffled(random, ["E", "E", "A", "D", "N", "N"] as const);
    if (mode === 1) return ring(half.join(""));
    if (mode === 2) {
        const mirror = [...half].reverse().map(piece => piece === "A" ? "D" : piece === "D" ? "A" : piece);
        return ring([...half, ...mirror].join(""));
    }
    return ring(random.pick(["EAD", "EN", "EAN", "EDN"]));
}
function dyeCount(shape: Shape): number { return DYES.filter(dye => colorMask(shape, dye)).length }
function selectEdges(random: Random, available: number, count: number): number {
    return shuffled(random, Array.from({ length: 12 }, (_, i) => i).filter(i => available & (1 << i))).slice(0, count).reduce((mask, i) => mask | (1 << i), 0);
}
/** 从整圆按真实原语正向制作对称轮廓；只有固定规则可反推的结果才进入题库。 */
function forwardTarget(random: Random, route: Route, tier: Difficulty, colors: number): Shape {
    const final = symmetricGeometry(random), dyes = shuffled(random, DYES).slice(0, colors);
    const late = tier <= 2 ? 0 : route === "plain" ? .6 : .5;
    const when = final.layers[0]!.map(slot => slot!.piece === "E" || random.next() >= late ? 0 : 1 + random.int(colors));
    const half = final.layers[0]!.map((slot, i) => slot!.piece === "N" && when[i]! > 0 && (route === "erase" || tier === 4) && random.next() < .5);
    let shape = RAW_SHAPES[0];
    for (let k = 0; k < colors; k++) {
        const geometry = new Shape([final.layers[0]!.map((slot, i) => ({ ...slot!, piece: when[i]! <= k ? slot!.piece : half[i] ? "A" : "E" }))]);
        const extra = selectEdges(random, ALL_ANGLES ^ seamMask(shape), route === "plain" && tier === 1 && k ? random.int(2) : 1 + random.int(2));
        shape = paint(cutTemplate(shape, seamTemplate(geometry, extra)), dyes[k]!);
        if (route === "erase" && (tier > 1 || k === colors - 1)) {
            const existing = seamMask(shape);
            const clear = selectEdges(random, existing, 1 + Number(random.next() < .2)) | selectEdges(random, ALL_ANGLES ^ existing, Number(random.next() < .4));
            const eraser = seamTemplate(RAW_SHAPES[0], clear);
            shape = eraseTemplate(cutTemplate(shape, eraser), eraser);
        }
    }
    const lateSeams = route === "plain" && tier === 1 ? 0 : selectEdges(random, ALL_ANGLES ^ seamMask(shape), random.int(3));
    return cutTemplate(shape, seamTemplate(final, lateSeams));
}
function recolor(shape: Shape, random: Random): Shape {
    return permuteColors(shape, shuffled(random, [1, 2, 4])).rotate(random.int(12));
}
function permuteColors(shape: Shape, permutation: readonly number[]): Shape {
    return new Shape([shape.layers[0]!.map(slot => {
        const bits = COLOR_BITS[slot!.color], changed = permutation.reduce((value, bit, i) => value | (bits & (1 << i) ? bit : 0), 0);
        return { ...slot!, color: BIT_COLORS[changed]! };
    })]);
}
/** 保持E/N轮廓；A/D耗量相同，成对朝向可减少连续同向尖齿。 */
function soften(shape: Shape, random: Random): Shape {
    const clockwise = random.int(2);
    return new Shape([shape.layers[0]!.map((slot, i) => ({ ...slot!, piece: slot!.piece === "A" || slot!.piece === "D" ? (i + clockwise) % 2 ? "A" : "D" : slot!.piece }))]);
}
/** 随机候选用尽时逐组查原题及全部原色置换。只在同档没有新题时复用非当前旧题。 */
function reserveTarget(random: Random, route: Route, tier: Difficulty, colors: number, maxColors: number,
    previous: ReadonlySet<string>, current?: string): Shape | undefined {
    const permutations = shuffled(random, [[1, 2, 4], [1, 4, 2], [2, 1, 4], [2, 4, 1], [4, 1, 2], [4, 2, 1]]);
    let repeat: Shape | undefined;
    for (const count of new Set([colors, 1, 2, 3])) {
        if (count > maxColors) continue;
        for (const key of shuffled(random, ROUTE_SEEDS[`${route}:${tier}:${count}`] ?? [])) {
            const base = Shape.parse(key);
            if (dyeCount(base) !== count) continue;
            for (const permutation of permutations) {
                const candidate = permuteColors(base, permutation), canonical = candidate.canonical;
                if (canonical === current) continue;
                const used = previous.has(canonical);
                if (used && repeat) continue;
                if (!acceptsTarget(candidate, route, tier)) break; // 原色重命名保留所有等数染序和挡色判断。
                if (!used) return candidate;
                repeat = candidate;
            }
        }
    }
    return repeat;
}
export function generateOrder(seed: number, id: number, route: Route = "plain", previous: ReadonlySet<string> = new Set(), current?: string): Order {
    if (!Number.isSafeInteger(id) || id < 1) throw new Error("Invalid order id");
    const band = Math.min(5, Math.floor((id - 1) / 10)), random = new Random(`${route}:${seed}:${id}:${GENERATOR_VERSION}`);
    let tier = (weighted(random, TIER_SHARES[band]!.slice(0, difficultyForLevel(id))) + 1) as Difficulty;
    let colors = weighted(random, COLOR_SHARES[band]!) + 1;
    if (id > 40 && tier === 1 && random.next() < .6) colors = 1;
    if (route === "erase" && (tier === 2 || tier === 4) && colors === 1) colors = 2;
    const accept = (target: Shape, count: number): boolean => dyeCount(target) === count && !previous.has(target.canonical) && acceptsTarget(target, route, tier);
    let target: Shape | undefined;
    // 优先生成对称轮廓；改变轮廓后重新核对档位，不能沿用原目标的难度标签。
    for (let attempt = 0; attempt < 128 && !target; attempt++) {
        const candidate = forwardTarget(random, route, tier, colors);
        if (accept(candidate, colors)) target = candidate;
    }
    // 研究数据提供各档后备起点；只改变片型也必须通过同一组制作检查。
    for (const count of colors === 1 && id > 10 ? [1, 2] : [colors]) {
        if (target) break;
        const seeds = shuffled(random, ROUTE_SEEDS[`${route}:${tier}:${count}`] ?? []);
        for (let attempt = 0; attempt < 96 && !target && seeds.length; attempt++) {
            const base = Shape.parse(seeds[attempt % seeds.length]!), geometry = symmetricGeometry(random);
            const candidate = recolor(new Shape([base.layers[0]!.map((slot, i) => ({ ...slot!, piece: geometry.layers[0]![i]!.piece }))]), random);
            if (accept(candidate, count)) target = candidate;
        }
        for (const key of seeds) {
            if (target) break;
            const candidate = recolor(soften(Shape.parse(key), random), random);
            if (accept(candidate, count)) target = candidate;
        }
    }
    if (!target) {
        target = reserveTarget(random, route, tier, colors, Math.min(3, difficultyForLevel(id)), previous, current);
        // 若题库升级后整档都不再符合工艺，回到两路均有固定构造的单色题。
        if (!target) {
            tier = 1;
            const blank = route === "plain" ? RAW_SHAPES[0] : ring("A");
            const opened = seamTemplate(blank, 1);
            for (const dye of shuffled(random, DYES)) {
                const painted = paint(opened, dye);
                const candidate = route === "plain" ? painted : eraseTemplate(painted, opened);
                if (candidate.canonical === current || !acceptsTarget(candidate, route, tier)) continue;
                target = candidate;
                if (!previous.has(candidate.canonical)) break;
            }
        }
        if (!target) throw new Error("Twelvefold: invalid single-dye crafting rules");
    }
    // 在同一轮廓内变换颜色与缝，扩大题池；拒绝的变动不影响已接受目标。
    let result: Shape = target;
    const count = dyeCount(result);
    for (let attempt = 0; attempt < 24; attempt++) {
        const index = random.int(12), change = random.int(2);
        const candidate: Shape = new Shape([result.layers[0]!.map((slot, i) => i === index ? { ...slot!, color: change ? slot!.color : random.pick(BIT_COLORS), seam: change ? !slot!.seam : slot!.seam } : slot)]);
        if (accept(candidate, count)) result = candidate;
    }
    return { id, key: result.rotate(random.int(12)).key, delivered: 0, generator: GENERATOR_VERSION, required: freeplayRequirement(id), edited: false };
}
