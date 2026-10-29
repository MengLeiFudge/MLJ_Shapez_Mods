import { paint, RAW_SHAPES, type Shape } from "./shape.ts";
import { open, erase, cutCorners as cut } from "./crafting.ts";
export const RESEARCH_CATEGORIES = ["belt", "miner", "processors", "painting"] as const;
export const RESEARCH_TIERS = 3;
/** 每完成一档支线，全局基准速率前进一档，单位为每秒物品数。 */
export const RESEARCH_SPEEDS = [2.5, 4, 6, 8, 10, 12, 15, 18, 20, 22, 25, 28, 30] as const;
export interface ResearchTier {
    required: { shape: string; amount: number }[];
    improvement: number; excludePrevious: boolean;
    milestone: number; unlocks: readonly string[];
}
let upgrades: Record<string, ResearchTier[]> | undefined;
const buildingUnlocks = new Map<string, { category: string; tier: number }>();
const tier = (milestone: number, unlocks: string[], amount: number, ...shapes: Shape[]): ResearchTier => ({
    required: shapes.map(shape => ({ shape: shape.canonical, amount })), improvement: 0, excludePrevious: true, milestone, unlocks,
});
/** 四条支线各三档；全部作品由RGB实体加工产生，不依赖本档奖励工具。 */
export function researchUpgrades(): Record<string, ResearchTier[]> {
    if (upgrades) return upgrades;
    const circle = RAW_SHAPES[0];
    const splitColors = paint(open(paint(open(circle, 0), "r"), 4, 7), "g");
    const offsetPurple = paint(open(paint(open(circle, 0, 5), "r"), 2, 8), "b");
    const threeColors = paint(open(paint(open(paint(open(circle, 0), "r"), 3), "g"), 7), "b");
    const asymmetric = cut(cut(cut(circle, "A", 0, 5), "D", 2, 8), "N", 10);
    const petals = cut(cut(cut(circle, "N", 0, 3, 7), "A", 1, 8), "D", 5, 10);
    const pinwheel = cut(cut(circle, "A", 0, 3, 6, 9), "N", 2, 7);
    const longShort = cut(cut(cut(circle, "N", 0, 1, 2), "A", 11), "D", 10);
    const twoPaths = cut(cut(cut(circle, "N", 0, 1, 5), "A", 4, 11), "D", 10);
    const twoRounds = paint(cut(paint(open(circle, 0, 6), "r"), "N", 0, 6), "b");
    const threeRounds = paint(cut(twoRounds, "N", 1, 5), "g");
    const shiftedRounds = paint(cut(paint(cut(paint(open(circle, 0, 5, 9), "g"), "N", 0, 5), "r"), "N", 4, 8, 11), "b");
    const cyanBlank = erase(paint(paint(open(cut(circle, "N", 0, 1, 4, 5), 0, 5), "g"), "b"), 0, 5);
    const yellowBlank = erase(paint(paint(open(cut(cut(circle, "N", 0, 4, 7), "A", 1, 9), 0, 4, 8), "r"), "g"), 0, 8);
    const purpleBase = erase(paint(paint(open(cut(circle, "N", 0, 5, 6), 0, 6), "r"), "b"), 0, 6);
    const greenPatch = paint(open(purpleBase, 2), "g");
    const yellowBase = erase(paint(paint(open(cut(circle, "N", 0, 3, 4, 7, 8), 0, 4, 8), "r"), "g"), 0, 4, 8);
    const bluePatch = paint(open(yellowBase, 1, 6), "b");
    let hidden = circle;
    for (const [position, color] of [[0, "r"], [4, "g"], [8, "b"]] as const) {
        hidden = erase(paint(open(cut(hidden, "N", position, position + 1), position), color), position);
    }
    const firstTemporary = erase(paint(open(cut(circle, "N", 0, 1, 6, 7), 0, 6), "r"), 0, 6);
    const hiddenPurple = erase(paint(open(cut(firstTemporary, "N", 2, 8), 3, 9), "b"), 3, 9);
    const deferred = open(hiddenPurple, 5);
    const changed = erase(paint(open(cut(cut(firstTemporary, "A", 3), "N", 4, 5), 4), "g"), 4);
    const finalPattern = open(erase(paint(open(cut(cut(changed, "D", 7), "N", 8, 9), 8), "b"), 8), 2, 6);
    upgrades = {
        belt: [
            tier(1, ["balancer", "tunnel1"], 60, open(circle, 0, 1, 5, 8)),
            tier(3, ["merger", "splitter", "merge", "split"], 100, asymmetric, petals, pinwheel),
            tier(4, ["tunnel2", "crossing"], 140, paint(open(longShort, 0), "r"), paint(open(twoPaths, 0, 5), "b"), twoRounds),
        ],
        miner: [
            tier(2, ["minerChain"], 60, splitColors, offsetPurple, threeColors),
            tier(4, ["rotate2", "rotateMinus2"], 100,
                paint(open(asymmetric, 0, 5), "g"), paint(open(petals, 1, 7), "r"), paint(open(pinwheel, 2, 9), "b")),
            tier(5, ["hyperline", "hyperIn", "hyperOut"], 180, hidden, deferred, finalPattern),
        ],
        processors: [
            tier(4, ["rotate3", "rotateMinus3"], 100, threeRounds, shiftedRounds,
                paint(cut(paint(open(longShort, 0, 7), "g"), "N", 6, 7), "r")),
            tier(5, ["rotate6"], 120, cyanBlank, yellowBlank, erase(threeRounds, 6)),
            tier(6, ["reader", "nativeDisplay", "wireSecond", "wireTunnel"], 200,
                open(hidden, 1, 5, 9), open(cyanBlank, 2, 7), open(erase(shiftedRounds, 0, 5, 9), 3, 7)),
        ],
        painting: [
            tier(5, ["storage"], 100, greenPatch, bluePatch, paint(open(cyanBlank, 2, 8), "r")),
            tier(5, ["smartTunnel"], 140,
                erase(greenPatch, 2), erase(bluePatch, 1), erase(paint(open(hidden, 2, 6), "g"), 2, 6),
                erase(paint(open(yellowBlank, 2), "b"), 2, 4)),
            tier(6, ["nativeFilter", "itemProducer"], 200,
                paint(open(finalPattern, 10), "r"), open(erase(bluePatch, 1, 6), 3, 10),
                open(erase(paint(open(hidden, 2, 6, 10), "r"), 2, 6, 10), 3, 7),
                open(erase(paint(open(hiddenPurple, 0, 6), "g"), 0, 6), 2, 8)),
        ],
    };
    for (const category of RESEARCH_CATEGORIES) upgrades[category]!.forEach((entry, index) => {
        for (const id of entry.unlocks) buildingUnlocks.set(id, { category, tier: index + 1 });
    });
    return upgrades;
}
/** 保留原版四类等级作为唯一购买记录，速率不使用累计百分比。 */
export function completedResearch(levels: Record<string, number>): number {
    return RESEARCH_CATEGORIES.reduce((sum, category) => sum + Math.min(RESEARCH_TIERS, Math.max(0, levels[category] ?? 0)), 0);
}
export function researchSpeed(levels: Record<string, number>): number { return RESEARCH_SPEEDS[completedResearch(levels)]! }
export function researchRequirement(id: string): { category: string; tier: number } | undefined {
    researchUpgrades(); return buildingUnlocks.get(id);
}
