import { difficultyForLevel } from "./orders.ts";
/** 基准带速随已完成里程碑和自由模式难度提升，单位为件/秒。 */
export const MILESTONE_SPEEDS = [3, 4, 6, 9, 12, 16, 20] as const;
export const MAM_SPEEDS = [20, 22, 24, 26, 28, 30] as const;
export function productionSpeed(completedMilestones: number, order: number): number {
    return completedMilestones < MILESTONE_SPEEDS.length - 1 ? MILESTONE_SPEEDS[completedMilestones]!
        : MAM_SPEEDS[difficultyForLevel(order) - 1]!;
}
