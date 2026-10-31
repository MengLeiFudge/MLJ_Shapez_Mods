import { Shape } from "./shape.ts";
import { generateOrder, TARGET_REQUIRED, MANUAL_TARGET_REQUIRED, type Order } from "./orders.ts";
import { campaign, unlockStage, type Milestone } from "./campaign.ts";
import { researchRequirement } from "./research.ts";
export interface ActiveGoal { shape: Shape; required: number; delivered: number }
/** 教学短链与单目标自动化共用进度；科研库存独立。 */
export class Progress {
    order: Order;
    private randomTarget: Shape;
    campaignIndex = 0;
    private campaignCounts: number[] = [];
    private unlockedThrough = 0;
    private legacyResearch = false;
    introductionSeen = false;
    revision = 0;
    readonly seenBuildings = new Set<string>();
    constructor(readonly seed: number) {
        this.order = generateOrder(seed, 1); this.randomTarget = Shape.parse(this.order.key); this.resetCampaignCounts();
    }
    get milestone(): Milestone | undefined { return campaign()[this.campaignIndex] }
    get freeplay(): boolean { return !this.milestone }
    get level(): number { return this.freeplay ? campaign().length + this.order.id : this.campaignIndex + 1 }
    get step(): number { return this.milestone?.goals.findIndex((goal, index) => this.campaignCounts[index]! < goal.required) ?? 0 }
    get goals(): readonly ActiveGoal[] {
        const goal = this.milestone?.goals[this.step];
        return [goal ? { ...goal, delivered: this.campaignCounts[this.step]! } : { shape: this.randomTarget, required: this.order.required, delivered: this.order.delivered }];
    }
    get target(): Shape { return this.goals[0]!.shape }
    isBuildingUnlocked(id: string, researchLevels: Record<string, number>): boolean {
        // 沙盒工具由游戏模式控制可用性，不附加主线或科研门槛。
        if (id === "itemProducer") return true;
        const requirement = researchRequirement(id);
        return requirement ? this.legacyResearch || (researchLevels[requirement.category] ?? 0) >= requirement.tier : this.unlockedThrough >= unlockStage(id);
    }
    private resetCampaignCounts(): void { this.campaignCounts = this.milestone?.goals.map(() => 0) ?? [] }
    selectLevel(id: number): void {
        if (!Number.isSafeInteger(id) || id < 1) throw new Error("Invalid level");
        this.campaignIndex = Math.min(id - 1, campaign().length);
        this.unlockedThrough = Math.max(this.unlockedThrough, this.campaignIndex); this.resetCampaignCounts();
        if (this.freeplay) { this.order = generateOrder(this.seed, id - campaign().length); this.randomTarget = Shape.parse(this.order.key) }
        this.revision++;
    }
    refreshTargets(): void {
        const order = generateOrder(this.seed, this.order.id), target = Shape.parse(order.key);
        // 同一目标的交付量和建造后门槛一起保留，读档不能重新获得免操作优惠。
        if (this.randomTarget.equivalent(target)) { order.delivered = this.order.delivered; order.required = this.order.required }
        this.order = order; this.randomTarget = target; this.revision++;
    }
    /** 原版 MAM 判定中的建造、拆除只提高本题门槛；返回是否需要刷新目标显示。 */
    markManualOperation(): boolean {
        if (!this.freeplay || this.order.required === MANUAL_TARGET_REQUIRED) return false;
        this.order.required = MANUAL_TARGET_REQUIRED; this.revision++; return true;
    }
    markBuildingSeen(id: string): void { this.seenBuildings.add(id) }
    canDeliver(shape: Shape): boolean { return shape.whole }
    deliver(shape: Shape): boolean {
        if (!this.canDeliver(shape)) return false;
        const goal = this.goals[0]!;
        if (!goal.shape.equivalent(shape)) return true;
        if (this.freeplay) {
            if (++this.order.delivered >= this.order.required) { this.order = generateOrder(this.seed, this.order.id + 1); this.randomTarget = Shape.parse(this.order.key) }
        } else {
            this.campaignCounts[this.step]!++;
            if (this.step < 0) { this.campaignIndex++; this.unlockedThrough = Math.max(this.unlockedThrough, this.campaignIndex); this.resetCampaignCounts() }
        }
        this.revision++; return true;
    }
    serialize(): object {
        return { version: 7, seed: this.seed, order: this.order, seenBuildings: [...this.seenBuildings], campaignIndex: this.campaignIndex,
            campaignCounts: this.campaignCounts, unlockedThrough: this.unlockedThrough, introductionSeen: this.introductionSeen, legacyResearch: this.legacyResearch, welcomeVersion: 3 };
    }
    static restore(value: unknown): Progress {
        if (!value || typeof value !== "object") throw new Error("Invalid workshop save");
        const data = value as Record<string, unknown>, order = data.order as Order | undefined;
        const countsValid = (counts: unknown): counts is number[] => Array.isArray(counts) && counts.every(n => Number.isSafeInteger(n) && n >= 0);
        if (![3, 4, 5, 6, 7].includes(data.version as number) || !Number.isSafeInteger(data.seed) || !order || !Number.isSafeInteger(order.id) || order.id < 1 ||
            !Array.isArray(data.seenBuildings) || !data.seenBuildings.every(id => typeof id === "string")) throw new Error("Invalid workshop save fields");
        const state = new Progress(data.seed as number);
        if (data.version !== 7) {
            // 旧教学从新里程碑起步；0.4自由模式保留目标进度，旧工具与科研购买记录继续可用。
            const wasFreeplay = data.version === 3 || (typeof data.campaignIndex === "number" && data.campaignIndex >= (data.version === 4 ? 10 : 11));
            state.campaignIndex = wasFreeplay ? campaign().length : 0;
            state.unlockedThrough = campaign().length; state.legacyResearch = true; state.resetCampaignCounts();
            if (wasFreeplay && data.version === 6) {
                if (!Number.isSafeInteger(order.delivered) || order.delivered < 0 || ![TARGET_REQUIRED, MANUAL_TARGET_REQUIRED].includes(order.required) || order.delivered >= order.required) throw new Error("Invalid previous MAM progress");
                state.order = { ...order }; state.randomTarget = Shape.parse(order.key); state.refreshTargets();
            }
        } else {
            const index = data.campaignIndex as number, unlocked = data.unlockedThrough as number, counts = data.campaignCounts;
            if (!Number.isSafeInteger(index) || index < 0 || index > campaign().length || !Number.isSafeInteger(unlocked) || unlocked < index || unlocked > campaign().length ||
                !countsValid(counts) || counts.length !== (campaign()[index]?.goals.length ?? 0) || typeof data.introductionSeen !== "boolean" || typeof data.legacyResearch !== "boolean" ||
                !Number.isSafeInteger(order.delivered) || order.delivered < 0 || ![TARGET_REQUIRED, MANUAL_TARGET_REQUIRED].includes(order.required) || order.required <= order.delivered) throw new Error("Invalid campaign save");
            if (campaign()[index]?.goals.every((goal, i) => counts[i]! >= goal.required)) throw new Error("Completed campaign stage in save");
            state.campaignIndex = index; state.unlockedThrough = unlocked; state.campaignCounts = [...counts];
            state.introductionSeen = data.introductionSeen && data.welcomeVersion === 3; state.legacyResearch = data.legacyResearch;
            state.order = { ...order }; state.randomTarget = Shape.parse(order.key); state.refreshTargets();
        }
        for (const id of data.seenBuildings as string[]) state.seenBuildings.add(id);
        return state;
    }
}
