import { Shape } from "./shape.ts";
import { generateOrder, GENERATOR_VERSION, TARGET_REQUIRED, MANUAL_TARGET_REQUIRED, type Order } from "./orders.ts";
import { campaign, unlockRequirement, type Milestone } from "./campaign.ts";
import { productionSpeed } from "./speed.ts";
export const SAVE_VERSION = 8;
export interface ActiveGoal { shape: Shape; required: number; delivered: number }
/** 每关目标独立计数，解锁记录保存已到达的（里程碑，完成数量）。 */
export class Progress {
    order: Order;
    private randomTarget: Shape;
    campaignIndex = 0;
    private campaignCounts: number[] = [];
    private unlockedThrough = 0;
    private unlockedCount = 0;
    introductionSeen = false;
    announcedMilestone = -1;
    revision = 0;
    readonly seenBuildings = new Set<string>();
    constructor(readonly seed: number) {
        this.order = generateOrder(seed, 1); this.randomTarget = Shape.parse(this.order.key); this.resetCampaignCounts();
    }
    get milestone(): Milestone | undefined { return campaign()[this.campaignIndex] }
    get freeplay(): boolean { return !this.milestone }
    get level(): number { return this.freeplay ? campaign().length + this.order.id : this.campaignIndex + 1 }
    get step(): number { return this.milestone?.goals.findIndex((goal, index) => this.campaignCounts[index]! < goal.required) ?? 0 }
    get completedCount(): number { return this.milestone?.goals.filter((goal, index) => this.campaignCounts[index]! >= goal.required).length ?? 0 }
    get goals(): readonly ActiveGoal[] {
        return this.milestone ? this.milestone.goals.map((goal, index) => ({ ...goal, delivered: this.campaignCounts[index]! }))
            : [{ shape: this.randomTarget, required: this.order.required, delivered: this.order.delivered }];
    }
    get currentGoal(): ActiveGoal { return this.goals[this.freeplay ? 0 : this.step]! }
    get target(): Shape { return this.currentGoal.shape }
    get speed(): number { return productionSpeed(this.campaignIndex) }
    isBuildingUnlocked(id: string): boolean {
        if (id === "itemProducer") return true;
        const requirement = unlockRequirement(id);
        return !!requirement && (this.unlockedThrough > requirement.milestone ||
            (this.unlockedThrough === requirement.milestone && this.unlockedCount >= requirement.completed));
    }
    private recordUnlocks(): void {
        if (this.campaignIndex > this.unlockedThrough) {
            this.unlockedThrough = this.campaignIndex; this.unlockedCount = this.completedCount;
        } else if (this.campaignIndex === this.unlockedThrough) this.unlockedCount = Math.max(this.unlockedCount, this.completedCount);
    }
    private resetCampaignCounts(): void { this.campaignCounts = this.milestone?.goals.map(() => 0) ?? [] }
    selectLevel(id: number): void {
        if (!Number.isSafeInteger(id) || id < 1) throw new Error("Invalid level");
        this.campaignIndex = Math.min(id - 1, campaign().length); this.resetCampaignCounts(); this.recordUnlocks();
        if (this.freeplay) { this.order = generateOrder(this.seed, id - campaign().length); this.randomTarget = Shape.parse(this.order.key) }
        this.revision++;
    }
    refreshTargets(): void {
        // 题库升级不替换正在交付的旧题；完成后generateOrder才采用新规则。
        if (this.order.generator !== GENERATOR_VERSION) return;
        const order = generateOrder(this.seed, this.order.id), target = Shape.parse(order.key);
        if (this.randomTarget.equivalent(target)) { order.delivered = this.order.delivered; order.required = this.order.required }
        this.order = order; this.randomTarget = target; this.revision++;
    }
    markManualOperation(): boolean {
        if (!this.freeplay || this.order.required === MANUAL_TARGET_REQUIRED) return false;
        this.order.required = MANUAL_TARGET_REQUIRED; this.revision++; return true;
    }
    markBuildingSeen(id: string): void { this.seenBuildings.add(id) }
    canDeliver(shape: Shape): boolean { return shape.whole }
    deliver(shape: Shape): boolean {
        if (!this.canDeliver(shape)) return false;
        if (this.freeplay) {
            if (!this.randomTarget.equivalent(shape)) return true;
            if (++this.order.delivered >= this.order.required) { this.order = generateOrder(this.seed, this.order.id + 1); this.randomTarget = Shape.parse(this.order.key) }
        } else {
            const index = this.milestone!.goals.findIndex(goal => goal.shape.equivalent(shape));
            if (index < 0 || this.campaignCounts[index]! >= this.milestone!.goals[index]!.required) return true;
            this.campaignCounts[index]!++;
            this.recordUnlocks();
            if (this.completedCount === this.milestone!.goals.length) { this.campaignIndex++; this.resetCampaignCounts(); this.recordUnlocks() }
        }
        this.revision++; return true;
    }
    serialize(): object {
        return { version: SAVE_VERSION, seed: this.seed, order: this.order, seenBuildings: [...this.seenBuildings], campaignIndex: this.campaignIndex,
            campaignCounts: this.campaignCounts, unlockedThrough: this.unlockedThrough, unlockedCount: this.unlockedCount,
            introductionSeen: this.introductionSeen, announcedMilestone: this.announcedMilestone, welcomeVersion: 3 };
    }
    static restore(value: unknown): Progress {
        if (!value || typeof value !== "object") throw new Error("Invalid workshop save");
        const data = value as Record<string, unknown>, order = data.order as Order | undefined;
        const countsValid = (counts: unknown): counts is number[] => Array.isArray(counts) && counts.every(n => Number.isSafeInteger(n) && n >= 0);
        if (![3, 4, 5, 6, 7, SAVE_VERSION].includes(data.version as number) || !Number.isSafeInteger(data.seed) || !order || !Number.isSafeInteger(order.id) || order.id < 1 ||
            !Array.isArray(data.seenBuildings) || !data.seenBuildings.every(id => typeof id === "string")) throw new Error("Invalid workshop save fields");
        const state = new Progress(data.seed as number), index = data.campaignIndex as number;
        if ((data.version as number) >= 6 && (!Number.isSafeInteger(order.delivered) || order.delivered < 0 ||
            ![TARGET_REQUIRED, MANUAL_TARGET_REQUIRED].includes(order.required) || order.delivered >= order.required)) throw new Error("Invalid MAM progress");
        if (data.version === SAVE_VERSION) {
            const counts = data.campaignCounts, unlocked = data.unlockedThrough as number, unlockedCount = data.unlockedCount as number;
            if (!Number.isSafeInteger(index) || index < 0 || index > campaign().length || !countsValid(counts) || counts.length !== (campaign()[index]?.goals.length ?? 0) ||
                counts.some((count, i) => count > campaign()[index]!.goals[i]!.required) || campaign()[index]?.goals.every((goal, i) => counts[i]! >= goal.required) ||
                !Number.isSafeInteger(unlocked) || unlocked < index || unlocked > campaign().length || !Number.isSafeInteger(unlockedCount) || unlockedCount < 0 || unlockedCount > (campaign()[unlocked]?.goals.length ?? 0) ||
                typeof data.introductionSeen !== "boolean" || !Number.isSafeInteger(data.announcedMilestone) || (data.announcedMilestone as number) < -1 || (data.announcedMilestone as number) >= campaign().length) throw new Error("Invalid campaign save");
            state.campaignIndex = index; state.campaignCounts = [...counts]; state.unlockedThrough = unlocked; state.unlockedCount = unlockedCount;
            if (unlocked === index && unlockedCount < state.completedCount) throw new Error("Invalid campaign unlock progress");
            state.announcedMilestone = data.announcedMilestone as number;
        } else {
            // v7六里程碑目标已更换；旧主线重置，旧自由模式保持关卡与交付量。
            if (data.version === 7) {
                const requirements = [[20], [30], [30, 40], [30, 40], [40, 50, 50, 60, 80], [60]], counts = data.campaignCounts, unlocked = data.unlockedThrough as number;
                if (!Number.isSafeInteger(index) || index < 0 || index > requirements.length || !countsValid(counts) || counts.length !== (requirements[index]?.length ?? 0) ||
                    requirements[index]?.every((required, i) => counts[i]! >= required) || !Number.isSafeInteger(unlocked) || unlocked < index || unlocked > requirements.length ||
                    typeof data.introductionSeen !== "boolean" || typeof data.legacyResearch !== "boolean") throw new Error("Invalid previous campaign save");
            }
            const wasFreeplay = data.version === 3 || (typeof index === "number" && index >= (data.version === 7 ? 6 : data.version === 4 ? 10 : 11));
            state.campaignIndex = wasFreeplay ? campaign().length : 0;
            state.resetCampaignCounts(); state.recordUnlocks();
        }
        state.introductionSeen = data.introductionSeen === true && data.welcomeVersion === 3;
        if (data.version === SAVE_VERSION || (state.freeplay && (data.version as number) >= 6)) {
            state.order = { ...order }; state.randomTarget = Shape.parse(order.key); state.refreshTargets();
        }
        for (const id of data.seenBuildings as string[]) state.seenBuildings.add(id);
        return state;
    }
}
