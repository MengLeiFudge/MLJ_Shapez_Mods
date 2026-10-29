import { RAW_SHAPES, paint, trim } from "./shape.ts";
import { at, open, erase, sculpt } from "./crafting.ts";
import type { Shape } from "./shape.ts";
export interface CampaignGoal { shape: Shape; required: number }
export interface Milestone { id: string; goals: readonly CampaignGoal[]; unlocks: readonly string[]; exam?: boolean }
const goal = (shape: Shape, required = 80): CampaignGoal => ({ shape, required });
let milestones: readonly Milestone[] | undefined;
const unlocks = new Map<string, number>();
/** 目标按加工学习顺序逐个交付；进入本阶段时开放所需机器。 */
export function campaign(): readonly Milestone[] {
    if (milestones) return milestones;
    const circle = RAW_SHAPES[0], slit = open(circle, 0), quarters = open(circle, 0, 3, 6, 9);
    const left = at(circle, 0, shape => trim(shape, true)), point = at(left, 0, shape => trim(shape, false));
    const star = sculpt("DA"), badge = sculpt("EDA"), rotor = sculpt("EEDA");
    const red = paint(slit, "r"), yellow = paint(red, "g");
    const penetrated = paint(sculpt("DA", paint(quarters, "b")), "r");
    const white = paint(sculpt("EDA", paint(quarters, "w")), "w");
    milestones = [
        { id: "supply", goals: [goal(circle, 80)], unlocks: ["belt", "miner", "trash", "balancer", "merger", "splitter", "merge", "split", "tunnel1", "storage", "itemProducer"] },
        { id: "seams", goals: [goal(slit, 40), goal(open(circle, 0, 6), 60), goal(quarters, 80)], unlocks: ["seamCut", "rotate", "rotateCCW", "rotate2", "rotateMinus2", "rotate3", "rotateMinus3", "rotate6"] },
        { id: "dye", goals: [goal(red, 60), goal(paint(quarters, "g"), 80), goal(yellow, 100)], unlocks: ["seepPaint"] },
        { id: "corners", goals: [goal(left, 40), goal(point, 40), goal(star, 80), goal(badge, 100)], unlocks: ["trimLeft", "trimRight", "tunnel2", "smartTunnel", "crossing"] },
        { id: "mixing", goals: [goal(paint(open(star, 0, 4, 8), "y"), 100), goal(paint(open(badge, 0, 3, 6, 9), "p"), 120), goal(paint(open(rotor, 0, 4, 8), "w"), 120)], unlocks: ["mixer"] },
        { id: "penetrate", goals: [goal(paint(open(star, 0, 3, 6, 9), "b"), 100), goal(penetrated, 150)], unlocks: [] },
        { id: "erase", goals: [goal(erase(yellow, 0), 60), goal(erase(penetrated, 3), 120), goal(erase(penetrated, 3, 9), 160)], unlocks: ["seamErase", "hyperline", "hyperIn", "hyperOut"] },
        { id: "signals", goals: [goal(white, 160), goal(erase(white, 3, 9), 200)], unlocks: [
            "wire", "wireSecond", "wireTunnel", "nativeConstant", "lever", "nativeTransistor", "nativeDisplay", "nativeCompare", "nativeFilter", "reader",
            "nativeAnd", "nativeOr", "nativeNot", "nativeXor", "nand", "nor", "xnor", "analyzePiece", "analyzeColor", "analyzeSeam", "target1",
            "simulateRotate", "simulateSeamCut", "simulateSeamErase", "simulateTrimLeft", "simulateTrimRight", "simulatePaint",
            "templateCut", "templateErase", "maskColor", "maskSeams", "maskAnd", "maskOr", "maskNot", "maskCount", "integerLess",
            "maskEdges", "maskVertices", "makeGeometry", "makeSeams", "safeSeams",
        ] },
        { id: "star", exam: true, goals: [goal(erase(paint(sculpt("DA", paint(quarters, "y")), "y"), 3, 9), 300)], unlocks: [] },
        { id: "badge", exam: true, goals: [goal(erase(paint(sculpt("EDA", paint(quarters, "c")), "c"), 3), 300)], unlocks: [] },
        { id: "rotor", exam: true, goals: [goal(erase(paint(sculpt("EEEDNA", paint(quarters, "p")), "p"), 3, 9), 300)], unlocks: [] },
    ];
    milestones.forEach((stage, index) => stage.unlocks.forEach(id => unlocks.set(id, index)));
    return milestones;
}
export function unlockStage(id: string): number { const stages = campaign(); return unlocks.get(id) ?? stages.length }
