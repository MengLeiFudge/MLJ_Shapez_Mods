import { Shape, BIT_COLORS, COLOR_BITS } from "./shape.ts";
import { planForTarget, craftPlan, type Difficulty } from "./crafting.ts";
export type { Difficulty } from "./crafting.ts";
export const GENERATOR_VERSION = 9;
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
/** 教学之后的 MAM：前五档各十题，第五十题之后永久使用第六档。 */
export function difficultyForLevel(id: number): Difficulty { return Math.min(6, Math.floor((id - 1) / 10) + 1) as Difficulty }
/** 各档的构造种子都超出前一档的固定工艺；变体仍须通过本档直接构造。 */
const SEEDS = [
    "ErardrnrErardrnrErardrnr", "Apdbnbeuaueunudueunbabdp", "AyaynyeueuNydydreudyayny",
    "nwabeueududuaueunbncaudu", "eunuayawdbnunueudrapDwdw", "DuNgayDueuaununparEbDwEc",
] as const;
export function generateOrder(seed: number, id: number): Order {
    if (!Number.isSafeInteger(id) || id < 1) throw new Error("Invalid order id");
    const difficulty = difficultyForLevel(id), random = new Random(`${seed}:${id}:${GENERATOR_VERSION}`);
    // 各档每件N=3；除第五档E=2、A/D=3/4外均各3角。A/D等耗量，奇偶关交换后十题窗口严格均衡。
    const base = Shape.parse(SEEDS[difficulty - 1]!);
    let target = id % 2 ? base : new Shape([base.layers[0]!.map(slot => ({ ...slot!, piece: slot!.piece === "A" ? "D" : slot!.piece === "D" ? "A" : slot!.piece }))]);
    const initial = planForTarget(target, difficulty);
    if (!initial || initial.steps.length !== (difficulty === 1 ? 1 : difficulty <= 3 ? 2 : 3) ||
        (difficulty === 2 && initial.steps[0]!.geometry.key === initial.steps[1]!.geometry.key) ||
        (difficulty > 1 && planForTarget(target, (difficulty - 1) as Difficulty)) || craftPlan(target, initial).key !== target.key) throw new Error("Invalid direct-construction seed");
    for (let attempt = 0; attempt < 64; attempt++) {
        // 出题端从合法目标逐次变形，拒绝的改动不影响已接受目标；玩家不执行这段搜索。
        const index = random.int(12), other = random.int(12), change = random.int(4);
        const permutation = random.pick([[1, 2, 4], [1, 4, 2], [2, 1, 4], [2, 4, 1], [4, 1, 2], [4, 2, 1]]);
        const candidate = new Shape([target.layers[0]!.map((slot, i) => {
            if (change === 3) {
                const bits = COLOR_BITS[slot!.color], swapped = (bits & 1 ? permutation[0]! : 0) | (bits & 2 ? permutation[1]! : 0) | (bits & 4 ? permutation[2]! : 0);
                return { ...slot!, color: BIT_COLORS[swapped]! };
            }
            if (change === 0) {
                // 交换片型而非重新抽取，任意次数的变形都保持整件配额。
                return i === index || i === other ? { ...slot!, piece: target.layers[0]![i === index ? other : index]!.piece } : slot;
            }
            if (i !== index) return slot;
            return { ...slot!, color: change === 1 ? random.pick(BIT_COLORS) : slot!.color, seam: change === 2 ? !slot!.seam : slot!.seam };
        })]);
        const plan = planForTarget(candidate, difficulty);
        if (!plan || plan.steps.length !== (difficulty === 1 ? 1 : difficulty <= 3 ? 2 : 3)) continue;
        if (difficulty === 2 && plan.steps[0]!.geometry.key === plan.steps[1]!.geometry.key) continue;
        if ((difficulty > 1 && planForTarget(candidate, (difficulty - 1) as Difficulty)) || craftPlan(candidate, plan).key !== candidate.key) continue;
        target = candidate;
    }
    return { id, key: target.rotate(random.int(12)).key, delivered: 0, generator: GENERATOR_VERSION, required: TARGET_REQUIRED };
}
