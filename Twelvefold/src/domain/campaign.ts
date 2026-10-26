import { Shape, RAW_SHAPES, seam, trim, paint, swap, type Piece } from "./shape.ts";

export interface CampaignGoal { shape: Shape; required: number }
export interface Milestone { id: string; goals: readonly CampaignGoal[]; unlocks: readonly string[]; exam?: boolean }
const at = (shape: Shape, index: number, change: (shape: Shape) => Shape): Shape => change(shape.rotate(-index)).rotate(index);
const open = (shape: Shape, ...indices: number[]): Shape => indices.reduce((result, index) => at(result, index, value => seam(value, true)), shape);
const erase = (shape: Shape, index: number): Shape => at(shape, index, value => seam(value, false));
/** 固定目标也从地图灰圆正向加工；不会直接指定不能制作的颜色。 */
function sculpt(period: string): Shape {
    let shape: Shape = RAW_SHAPES[0];
    for (let index = 0; index < 12; index++) {
        const piece = period[index % period.length] as Piece;
        if (piece === "A" || piece === "N") shape = at(shape, index, value => trim(value, true));
        if (piece === "D" || piece === "N") shape = at(shape, index, value => trim(value, false));
    }
    return shape;
}
const goal = (shape: Shape, required = 80): CampaignGoal => ({ shape, required });
let milestones: readonly Milestone[] | undefined;
const unlocks = new Map<string, number>();
/** 教学只用一次／两次不同原色，七色和十三色共用同一组目标。最终目标排第一。 */
export function campaign(): readonly Milestone[] {
    if (milestones) return milestones;
    const circle = RAW_SHAPES[0], slit = open(circle, 0), quarters = open(circle, 0, 3, 6, 9);
    const left = at(circle, 0, shape => trim(shape, true)), point = at(left, 0, shape => trim(shape, false));
    const star = sculpt("DA"), badge = sculpt("EDA"), rotor = sculpt("EEDA");
    const redCircle = paint(slit, "r"), redStar = paint(open(star, 0, 4, 8), "r");
    const purpleStar = paint(redStar, "b"), purpleBadge = paint(paint(open(badge, 0, 3, 6, 9), "r"), "b");
    const cleared = erase(purpleStar, 0), pair = swap(cleared, paint(open(badge, 0, 3, 6, 9), "g"));
    const blueRotor = paint(open(rotor, 0, 4, 8), "b");
    const starExam = erase(paint(open(paint(open(star, 0, 6), "r"), 3, 9), "b"), 6);
    const badgeExam = erase(paint(open(paint(open(badge, 0, 6), "g"), 3, 9), "b"), 3);
    milestones = [
        { id: "supply", goals: [goal(circle, 120)], unlocks: ["belt", "miner", "trash", "balancer", "merger", "splitter", "merge", "split", "tunnel1", "storage", "itemProducer"] },
        { id: "seams", goals: [goal(quarters, 160), goal(slit), goal(open(circle, 0, 6))], unlocks: ["seamCut", "rotate", "rotateCCW", "rotate2", "rotateMinus2", "rotate3", "rotateMinus3", "rotate6"] },
        { id: "corners", goals: [goal(star, 160), goal(left), goal(point), goal(badge)], unlocks: ["trimLeft", "trimRight", "tunnel2", "smartTunnel", "crossing"] },
        { id: "dye", goals: [goal(purpleStar, 200), goal(redCircle), goal(redStar), goal(purpleBadge)], unlocks: ["seepPaint"] },
        { id: "erase", goals: [goal(cleared, 200), goal(erase(redCircle, 0)), goal(erase(purpleBadge, 3))], unlocks: ["seamErase"] },
        { id: "swap", goals: [goal(pair[0], 200), goal(pair[1], 200)], unlocks: ["swap", "hyperline", "hyperIn", "hyperOut"] },
        { id: "signals", goals: [goal(purpleStar.rotate(1), 160), goal(blueRotor, 160)], unlocks: ["wire", "wireSecond", "wireTunnel", "nativeConstant", "lever", "nativeTransistor", "nativeDisplay", "nativeCompare", "nativeFilter", "reader", "nativeAnd", "nativeOr", "nativeNot", "nativeXor", "nand", "nor", "xnor", "analyzePiece", "analyzeColor", "analyzeSeam", "target1", "target2", "simulateRotate", "simulateSeamCut", "simulateSeamErase", "simulateTrimLeft", "simulateTrimRight", "simulateSwap", "simulatePaint"] },
        { id: "star", exam: true, goals: [goal(starExam, 300)], unlocks: [] },
        { id: "badge", exam: true, goals: [goal(badgeExam, 300)], unlocks: [] },
        { id: "rotor", exam: true, goals: swap(blueRotor.rotate(2), paint(open(sculpt("EEEDNA"), 0, 3, 6, 9), "r")).map(shape => goal(shape, 300)), unlocks: [] },
    ];
    milestones.forEach((stage, index) => stage.unlocks.forEach(id => unlocks.set(id, index)));
    return milestones;
}
export function unlockStage(id: string): number {
    const stages = campaign();
    // 未列入活动目录的建筑不从教学流程意外开放。
    return unlocks.get(id) ?? stages.length;
}
