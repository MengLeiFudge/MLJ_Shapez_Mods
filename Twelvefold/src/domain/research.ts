import { paint, RAW_SHAPES, type Dye, type Shape } from "./shape.ts";
import { open, erase, sculpt } from "./crafting.ts";
export const RESEARCH_CATEGORIES = ["belt", "miner", "processors", "painting"] as const;
export const RESEARCH_TIERS = 3;
export const RESEARCH_BONUS = .1;
interface ResearchTier { required: { shape: string; amount: number }[]; improvement: number; excludePrevious: boolean }
let upgrades: Record<string, ResearchTier[]> | undefined;
/** 支线可使用多色与消缝后重染；所有作品仍由实际加工规则产生。 */
function artwork(period: string, first: Dye, second: Dye, tier: number, offset: number): Shape {
    const raw = open(RAW_SHAPES[0], offset, offset + 6);
    let shape = paint(raw, first);
    if (tier > 0) shape = paint(open(shape, offset + 3), first);
    shape = sculpt(period, shape);
    shape = paint(open(shape, offset + 3, offset + 9), second);
    if (tier === 2) {
        shape = erase(shape, offset, offset + 6);
        shape = paint(shape, second);
    }
    return shape;
}
export function researchUpgrades(): Record<string, ResearchTier[]> {
    if (upgrades) return upgrades;
    const families = [["DA", "r", "b"], ["DNA", "g", "y"], ["EDA", "c", "p"], ["EEDA", "w", "b"]] as const;
    upgrades = Object.fromEntries(RESEARCH_CATEGORIES.map((category, index) => [category, Array.from({ length: RESEARCH_TIERS }, (_, tier) => {
        const [period, first, second] = families[index]!;
        return { required: [{ shape: artwork(period, first, second, tier, index).canonical, amount: [300, 600, 1000][tier]! }], improvement: RESEARCH_BONUS, excludePrevious: true };
    })]));
    return upgrades;
}
export function researchMultiplier(levels: Record<string, number>): number {
    return 1 + RESEARCH_BONUS * RESEARCH_CATEGORIES.reduce((sum, category) => sum + Math.min(RESEARCH_TIERS, Math.max(0, levels[category] ?? 0)), 0);
}
