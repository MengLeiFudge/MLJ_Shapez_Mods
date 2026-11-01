import { RAW_SHAPES, paint, type Shape } from "./shape.ts";
import { open, erase, cutCorners } from "./crafting.ts";
export interface CampaignGoal { shape: Shape; required: number }
export interface Milestone { id: string; goals: readonly CampaignGoal[]; unlocks: readonly string[] }
const goal = (shape: Shape, required: number): CampaignGoal => ({ shape, required });
let milestones: readonly Milestone[] | undefined;
const unlocks = new Map<string, number>();
/** 物流开局开放；加工按里程碑引入，电路在主线结束后开放。 */
const logistics = ["belt", "miner", "minerChain", "trash", "balancer", "merge", "split", "crossing", "tunnel1", "tunnel2", "storage", "hyperline", "hyperIn", "hyperOut", "reader", "nativeFilter"];
const automation = [
    "wire", "wireSecond", "wireTunnel", "nativeConstant", "lever", "nativeTransistor", "nativeCompare", "nativeDisplay",
    "nativeAnd", "nativeOr", "nativeNot", "nativeXor", "nand", "nor", "xnor", "analyzePiece", "analyzeColor", "analyzeSeam", "target1",
    "simulateRotate", "simulateSeamCut", "simulateSeamErase", "simulateTrimLeft", "simulateTrimRight", "simulatePaint", "simulateTemplateCut", "simulateTemplateErase",
    "templateCut", "templateErase", "maskColor", "maskPiece", "maskSeams", "maskAnd", "maskOr", "maskNot", "makeSeams", "compareGreater", "compareLess",
    "maskCount", "maskEdges", "maskVertices", "makeGeometry",
];
/** 主线只引导必要机制；相邻目标优先复用已有作品和生产线。 */
export function campaign(): readonly Milestone[] {
    if (milestones) return milestones;
    const circle = RAW_SHAPES[0], opposed = open(circle, 0, 6), red = paint(opposed, "r");
    const leftRight = cutCorners(cutCorners(circle, "A", 0), "D", 6);
    const halves = paint(open(cutCorners(circle, "A", 0, 1, 10, 11), 0), "r");
    const points = paint(open(cutCorners(circle, "N", 0, 1, 2, 3, 8, 9, 10, 11), 0), "r");
    // 缝两侧分别为6+2与2+6，明确展示大小片型的次序不改变总耗量。
    const mixed = paint(open(cutCorners(circle, "N", 1, 11), 0), "r");
    const first = paint(open(circle, 0), "r"), second = paint(cutCorners(first, "N", 0), "b");
    const third = paint(cutCorners(second, "N", 11), "g");
    milestones = [
        { id: "supply", goals: [goal(circle, 20)], unlocks: logistics },
        { id: "seams", goals: [goal(opposed, 30)], unlocks: ["seamCut", "rotate", "rotateCCW", "rotate2", "rotateMinus2", "rotate3", "rotateMinus3", "rotate4", "rotateMinus4", "rotate5", "rotateMinus5", "rotate6"] },
        { id: "dye", goals: [goal(red, 30), goal(paint(red, "b"), 40)], unlocks: ["seepPaint"] },
        { id: "corners", goals: [goal(leftRight, 30), goal(cutCorners(leftRight, "N", 0, 6), 40)], unlocks: ["trimLeft", "trimRight"] },
        { id: "penetrate", goals: [goal(halves, 40), goal(points, 50), goal(mixed, 50), goal(second, 60), goal(third, 80)], unlocks: [] },
        { id: "erase", goals: [goal(erase(third, 0), 60)], unlocks: ["seamErase"] },
    ];
    milestones.forEach((stage, index) => stage.unlocks.forEach(id => unlocks.set(id, index)));
    automation.forEach(id => unlocks.set(id, milestones!.length));
    return milestones;
}
/** 未在主线注册的建筑不能因进入自由模式而自动解锁。 */
export function unlockStage(id: string): number { campaign(); return unlocks.get(id) ?? Infinity }
