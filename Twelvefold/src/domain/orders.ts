import { Shape, HUES, RAW_SHAPES, paint, type Dye } from "./shape.ts";
import { open, erase, sculpt, planForTarget } from "./crafting.ts";
export const GENERATOR_VERSION = 7;
export const TARGET_REQUIRED = 100;
export const MANUAL_TARGET_REQUIRED = 1000;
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
export interface Order { id: number; key: string; delivered: number; generator: number; required: number }
export type Difficulty = 1 | 2 | 3 | 4;
/** 随机序号独立于教学关数；后期也不增加颜色历史或加工轮数。 */
export function difficultyForLevel(id: number): Difficulty { return id <= 10 ? 1 : id <= 25 ? 2 : id <= 50 ? 3 : 4 }
export function generateOrder(seed: number, id: number): Order {
    if (!Number.isSafeInteger(id) || id < 1) throw new Error("Invalid order id");
    const stage = difficultyForLevel(id), random = new Random(`${seed}:${id}:${GENERATOR_VERSION}`);
    const hue = random.pick<Dye>(stage === 1 ? ["r", "g", "b"] : stage === 2 ? HUES.filter(color => color !== "w") : HUES);
    const make = (shape: Shape): Order => ({ id, key: shape.rotate(random.int(12)).key, delivered: 0, generator: GENERATOR_VERSION, required: TARGET_REQUIRED });
    for (let attempt = 0; attempt < 48; attempt++) {
        // 成组的圆弧、三角与尖角组成连续轮廓，不独立随机每个角。
        const period = random.pick(["DA", "DNA", "EDA", "EEDA", "EEEDNA"]);
        const offset = random.int(3), working = random.pick([[0, 3, 6, 9], [0, 4, 8], [0, 2, 6, 8]]).map(i => (i + offset) % 12);
        const raw = open(RAW_SHAPES[0], ...working);
        let shape = stage >= 3 ? sculpt(period, paint(raw, hue)) : sculpt(period, raw);
        shape = paint(shape, hue);
        if (stage === 2 && random.int(2)) shape = paint(shape, hue);
        if (stage === 4) shape = erase(shape, ...random.pick([[working[0]!], [working[0]!, working[2]!]]));
        const colors = shape.layers[0]!.map(slot => slot!.color);
        if (colors.filter(color => color !== "u").length < 6 || !planForTarget(shape)) continue;
        if (stage >= 3 && (!colors.includes(hue) || !colors.includes(hue.toUpperCase() as typeof colors[number]))) continue;
        return make(shape);
    }
    // 六角块的两端深、中间浅，临时中缝消除后留下相邻无色角。
    const raw = open(RAW_SHAPES[0], 0, 3, 6, 9);
    let fallback = paint(sculpt("DA", stage >= 3 ? paint(raw, hue) : raw), hue);
    if (stage === 2) fallback = paint(fallback, hue);
    if (stage === 4) fallback = erase(fallback, 3, 9);
    if (!planForTarget(fallback)) throw new Error("Invalid fixed-route fallback");
    return make(fallback);
}
