/** 基准带速只随已完成里程碑变化，单位为件/秒；最终试炼与自由模式固定8。 */
export const MILESTONE_SPEEDS = [2, 3, 4, 5, 6, 8, 8, 8] as const;
export function productionSpeed(completedMilestones: number): number {
    return MILESTONE_SPEEDS[Math.min(completedMilestones, MILESTONE_SPEEDS.length - 1)]!;
}
