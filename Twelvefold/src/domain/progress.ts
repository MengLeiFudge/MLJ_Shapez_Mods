import { Shape } from "./shape.ts";
import { generateOrder, GENERATOR_VERSION, TARGET_REQUIRED, MANUAL_TARGET_REQUIRED, type Order, type Route } from "./orders.ts";
import { campaign, unlockRequirement, type Milestone } from "./campaign.ts";
import { productionSpeed } from "./speed.ts";
export const SAVE_VERSION = 9;
export interface ActiveGoal { shape: Shape; required: number; delivered: number; route?: Route; level?: number; legacy?: boolean }
/** 里程碑独立计数；两条自由模式路线各自保存目标、关号及已出现的旋转等价码。 */
export class Progress {
    order: Order;
    eraseOrder: Order;
    private randomTarget: Shape;
    private eraseTarget: Shape;
    private readonly targetHistory: Record<Route, Set<string>> = { plain: new Set(), erase: new Set() };
    targetRevision = 0;
    campaignIndex = 0;
    private campaignCounts: number[] = [];
    private unlockedThrough = 0;
    private unlockedCount = 0;
    introductionSeen = false;
    /** 已展示的里程碑来信索引；campaign().length表示自由模式贺信，-1表示尚未展示。 */
    announcedMilestone = -1;
    revision = 0;
    readonly seenBuildings = new Set<string>();
    constructor(readonly seed: number, order?: Order, eraseOrder?: Order) {
        this.order = order ?? generateOrder(seed, 1, "plain"); this.randomTarget = Shape.parse(this.order.key);
        this.eraseOrder = eraseOrder ?? generateOrder(seed, 1, "erase"); this.eraseTarget = Shape.parse(this.eraseOrder.key);
        this.targetHistory.plain.add(this.randomTarget.canonical); this.targetHistory.erase.add(this.eraseTarget.canonical);
        this.resetCampaignCounts();
    }
    get milestone(): Milestone | undefined { return campaign()[this.campaignIndex] }
    get freeplay(): boolean { return !this.milestone }
    get level(): number { return this.freeplay ? campaign().length + this.order.id : this.campaignIndex + 1 }
    get step(): number { return this.milestone?.goals.findIndex((goal, index) => this.campaignCounts[index]! < goal.required) ?? 0 }
    get completedCount(): number { return this.milestone?.goals.filter((goal, index) => this.campaignCounts[index]! >= goal.required).length ?? 0 }
    get goals(): readonly ActiveGoal[] {
        return this.milestone ? this.milestone.goals.map((goal, index) => ({ ...goal, delivered: this.campaignCounts[index]! }))
            : [{ shape: this.randomTarget, required: this.order.required, delivered: this.order.delivered, route: "plain", level: this.order.id, legacy: this.order.generator !== GENERATOR_VERSION },
                { shape: this.eraseTarget, required: this.eraseOrder.required, delivered: this.eraseOrder.delivered, route: "erase", level: this.eraseOrder.id }];
    }
    get currentGoal(): ActiveGoal { return this.goals[this.freeplay ? 0 : this.step]! }
    get target(): Shape { return this.currentGoal.shape }
    get secondTarget(): Shape { return this.freeplay ? this.eraseTarget : this.target }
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
        if (this.freeplay) {
            this.order = generateOrder(this.seed, id - campaign().length, "plain"); this.randomTarget = Shape.parse(this.order.key);
            this.eraseOrder = generateOrder(this.seed, id - campaign().length, "erase"); this.eraseTarget = Shape.parse(this.eraseOrder.key);
            this.targetHistory.plain.add(this.randomTarget.canonical); this.targetHistory.erase.add(this.eraseTarget.canonical);
        }
        this.targetRevision++; this.revision++;
    }
    private advanceRoute(route: Route): void {
        const current = route === "plain" ? this.order : this.eraseOrder;
        const order = generateOrder(this.seed, current.id + 1, route, this.targetHistory[route]), target = Shape.parse(order.key);
        if (route === "plain") { this.order = order; this.randomTarget = target }
        else { this.eraseOrder = order; this.eraseTarget = target }
        this.targetHistory[route].add(target.canonical); this.targetRevision++;
    }
    markManualOperation(): boolean {
        if (!this.freeplay) return false;
        let changed = false;
        for (const order of [this.order, this.eraseOrder]) if (order.required !== MANUAL_TARGET_REQUIRED) { order.required = MANUAL_TARGET_REQUIRED; changed = true }
        if (changed) this.revision++;
        return changed;
    }
    markBuildingSeen(id: string): void { this.seenBuildings.add(id) }
    canDeliver(shape: Shape): boolean { return shape.whole }
    deliver(shape: Shape): boolean {
        if (!this.canDeliver(shape)) return false;
        if (this.freeplay) {
            let matched = false;
            for (const route of ["plain", "erase"] as const) {
                const target = route === "plain" ? this.randomTarget : this.eraseTarget, order = route === "plain" ? this.order : this.eraseOrder;
                if (!target.equivalent(shape)) continue;
                matched = true;
                if (++order.delivered >= order.required) this.advanceRoute(route);
            }
            if (!matched) return true;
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
        return { version: SAVE_VERSION, seed: this.seed, order: this.order, eraseOrder: this.eraseOrder,
            targetHistory: { plain: [...this.targetHistory.plain], erase: [...this.targetHistory.erase] },
            seenBuildings: [...this.seenBuildings], campaignIndex: this.campaignIndex, campaignCounts: this.campaignCounts,
            unlockedThrough: this.unlockedThrough, unlockedCount: this.unlockedCount,
            introductionSeen: this.introductionSeen, announcedMilestone: this.announcedMilestone, welcomeVersion: 3 };
    }
    static restore(value: unknown): Progress {
        if (!value || typeof value !== "object") throw new Error("Invalid workshop save");
        const data = value as Record<string, unknown>, order = data.order as Order | undefined, eraseOrder = data.eraseOrder as Order | undefined;
        const countsValid = (counts: unknown): counts is number[] => Array.isArray(counts) && counts.every(n => Number.isSafeInteger(n) && n >= 0);
        if (![3, 4, 5, 6, 7, 8, SAVE_VERSION].includes(data.version as number) || !Number.isSafeInteger(data.seed) || !order || !Number.isSafeInteger(order.id) || order.id < 1 ||
            !Array.isArray(data.seenBuildings) || !data.seenBuildings.every(id => typeof id === "string")) throw new Error("Invalid workshop save fields");
        const validOrder = (entry: Order | undefined): boolean => !!entry && Number.isSafeInteger(entry.id) && entry.id >= 1 && Number.isSafeInteger(entry.generator) && entry.generator >= 0 &&
            Number.isSafeInteger(entry.delivered) && entry.delivered >= 0 && [TARGET_REQUIRED, MANUAL_TARGET_REQUIRED].includes(entry.required) && entry.delivered < entry.required && Shape.parse(entry.key).whole;
        if ((data.version as number) >= 6 && !validOrder(order)) throw new Error("Invalid MAM progress");
        if (data.version === SAVE_VERSION && !validOrder(eraseOrder)) throw new Error("Invalid erasure MAM progress");
        const index = data.campaignIndex as number;
        const wasFreeplay = data.version === 3 || (typeof index === "number" && index >= (data.version === 7 ? 6 : data.version === 4 ? 10 : data.version === 8 || data.version === SAVE_VERSION ? campaign().length : 11));
        const preserve = (data.version as number) >= 8 || (wasFreeplay && (data.version as number) >= 6);
        // v8主线与旧MAM当前题原样保留；新增路线从第1关开始。
        const state = new Progress(data.seed as number, preserve ? { ...order } : undefined, data.version === SAVE_VERSION ? { ...eraseOrder! } : undefined);
        if ((data.version as number) >= 8) {
            const counts = data.campaignCounts, unlocked = data.unlockedThrough as number, unlockedCount = data.unlockedCount as number;
            if (!Number.isSafeInteger(index) || index < 0 || index > campaign().length || !countsValid(counts) || counts.length !== (campaign()[index]?.goals.length ?? 0) ||
                counts.some((count, i) => count > campaign()[index]!.goals[i]!.required) || campaign()[index]?.goals.every((goal, i) => counts[i]! >= goal.required) ||
                !Number.isSafeInteger(unlocked) || unlocked < index || unlocked > campaign().length || !Number.isSafeInteger(unlockedCount) || unlockedCount < 0 || unlockedCount > (campaign()[unlocked]?.goals.length ?? 0) ||
                typeof data.introductionSeen !== "boolean" || !Number.isSafeInteger(data.announcedMilestone) || (data.announcedMilestone as number) < -1 || (data.announcedMilestone as number) > campaign().length) throw new Error("Invalid campaign save");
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
            // 更早的主线仍沿用原有重启规则。
            state.campaignIndex = wasFreeplay ? campaign().length : 0;
            state.resetCampaignCounts(); state.recordUnlocks();
        }
        state.introductionSeen = data.introductionSeen === true && data.welcomeVersion === 3;
        if (data.version === SAVE_VERSION) {
            const history = data.targetHistory as Record<Route, unknown> | undefined;
            for (const route of ["plain", "erase"] as const) {
                const keys = history?.[route];
                if (!Array.isArray(keys) || !keys.every(key => typeof key === "string" && Shape.parse(key).whole && Shape.parse(key).canonical === key)) throw new Error("Invalid MAM target history");
                for (const key of keys) state.targetHistory[route].add(key);
            }
        }
        for (const id of data.seenBuildings as string[]) state.seenBuildings.add(id);
        return state;
    }
}
