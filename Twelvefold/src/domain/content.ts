import type { Operation } from "./operations.ts";
export type SpeedCategory = "belt" | "mining" | "processing" | "painting";
/** ratio 按一次完整加工相对基础带速计算；教学解锁由 campaign 定义。 */
export interface MachineSpec { id: string; operation: Operation; stage: number; research?: string; width: number; ratio: number; category: SpeedCategory; steps?: number }
const machine = (id: string, operation: Operation, width = 1, steps?: number): MachineSpec => ({
    id, operation, stage: 1, width, ratio: operation === "paint" ? 1 / 6 : operation === "templateCut" || operation === "templateErase" ? 1 / 4 : 1,
    category: operation === "paint" ? "painting" : "processing",
    ...(steps !== undefined ? { steps } : {}),
});
export const MACHINES: readonly MachineSpec[] = [
    machine("seamCut", "seamCut"), machine("seamErase", "seamErase"), machine("trimLeft", "trimLeft"), machine("trimRight", "trimRight"),
    machine("rotate", "rotate", 1, 1), machine("rotateCCW", "rotate", 1, -1), machine("rotate2", "rotate", 1, 2), machine("rotateMinus2", "rotate", 1, -2),
    machine("rotate3", "rotate", 1, 3), machine("rotateMinus3", "rotate", 1, -3), machine("rotate4", "rotate", 1, 4), machine("rotateMinus4", "rotate", 1, -4),
    machine("rotate5", "rotate", 1, 5), machine("rotateMinus5", "rotate", 1, -5), machine("rotate6", "rotate", 1, 6),
    machine("seepPaint", "paint", 2), machine("templateCut", "templateCut"), machine("templateErase", "templateErase"),
];
