export const FREEPLAY_BOOST_SPEED = 24;
/** 基准带速按已完成里程碑计算，单位为件/秒；自由模式未提速时沿用 8。 */
export const MILESTONE_SPEEDS = [2, 3, 4, 5, 6, 8, 8, 8] as const;
export function productionSpeed(completedMilestones: number): number {
    return MILESTONE_SPEEDS[Math.min(completedMilestones, MILESTONE_SPEEDS.length - 1)]!;
}
