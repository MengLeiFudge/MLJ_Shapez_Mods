import { CHALLENGES, challengeForTool, TRIAL_INDEX, type Challenge } from "./challenges.ts";
import { Shape } from "./shape.ts";
import { generateOrder, GENERATOR_VERSION, freeplayRequirement, type Order, type Route } from "./orders.ts";
import { campaign, unlockRequirement, type Milestone } from "./campaign.ts";
import { FREEPLAY_BOOST_SPEED, productionSpeed } from "./speed.ts";
export const SAVE_VERSION = 9;
// 格式 9 旧档按订单数领取的器件继续可用，保留解锁与实际通过挑战分别记录。
const legacyReward = new Map([
    ["maskColor", "maskPiece", "maskSeams", "safeSeams"],
    ["maskAnd", "maskOr", "maskNot", "geometryTemplate", "makeSeams", "makeTrimLeft", "makeTrimRight"],
    ["simulatePaint", "simulateTemplateCut", "simulateTemplateErase"], ["nand", "nor", "xnor"],
    ["maskContains", "compareGreater", "compareLess"],
].flatMap((ids, index) => ids.map(id => [id, index + 1] as const)));
export interface ActiveGoal { shape: Shape; required: number; delivered: number; route?: Route; level?: number }
/** 里程碑独立计数；两条自由模式路线各自保存目标、关号及已出现的旋转等价码。 */
export class Progress {
    order: Order;
    eraseOrder: Order;
    private randomTarget: Shape;
    private eraseTarget: Shape;
    private readonly targetHistory: Record<Route, Set<string>> = { plain: new Set(), erase: new Set() };
    private freeplayBoosted = false;
    targetRevision = 0;
    campaignIndex = 0;
    private campaignCounts: number[] = [];
    private unlockedThrough = 0;
    private unlockedCount = 0;
    private readonly solved = new Set<string>();
    private legacyTrialRewards = 0;
    /** 已展示的里程碑来信索引；campaign().length表示自由模式贺信，-1表示尚未展示。 */
    announcedMilestone = -1;
    constructor(readonly seed: number, order?: Order, eraseOrder?: Order) {
        this.order = order ?? generateOrder(seed, 1, "plain"); this.randomTarget = Shape.parse(this.order.key);
        this.eraseOrder = eraseOrder ?? generateOrder(seed, 1, "erase"); this.eraseTarget = Shape.parse(this.eraseOrder.key);
        this.targetHistory.plain.add(this.randomTarget.canonical); this.targetHistory.erase.add(this.eraseTarget.canonical);
        this.resetCampaignCounts();
    }
    get latestLetter(): number { return this.unlockedThrough }
    get milestone(): Milestone | undefined { return campaign()[this.campaignIndex] }
    get freeplay(): boolean { return !this.milestone }
    get level(): number { return this.freeplay ? campaign().length + this.order.id : this.campaignIndex + 1 }
    get step(): number { return Math.max(0, this.milestone?.goals.findIndex((goal, index) => this.campaignCounts[index]! < goal.required) ?? 0) }
    get completedCount(): number { return this.milestone?.goals.filter((goal, index) => this.campaignCounts[index]! >= goal.required).length ?? 0 }
    get goals(): readonly ActiveGoal[] {
        return this.milestone ? this.milestone.goals.map((goal, index) => ({ ...goal, delivered: this.campaignCounts[index]! }))
            : [{ shape: this.randomTarget, required: this.order.required, delivered: this.order.delivered, route: "plain", level: this.order.id },
                { shape: this.eraseTarget, required: this.eraseOrder.required, delivered: this.eraseOrder.delivered, route: "erase", level: this.eraseOrder.id }];
    }
    get currentGoal(): ActiveGoal { return this.goals[this.freeplay ? 0 : this.step]! }
    get target(): Shape { return this.currentGoal.shape }
    get secondTarget(): Shape { return this.freeplay ? this.eraseTarget : this.target }
    get speed(): number { return this.freeplay && this.freeplayBoosted ? FREEPLAY_BOOST_SPEED : productionSpeed(this.campaignIndex) }
    get trialDeliveries(): number { return this.unlockedThrough > TRIAL_INDEX ? campaign()[TRIAL_INDEX]!.goals.length : this.unlockedThrough === TRIAL_INDEX ? this.unlockedCount : 0 }
    get solvedCount(): number { return this.solved.size }
    hasSolved(id: string): boolean { return this.solved.has(id) }
    canAttempt(task: Challenge): boolean {
        return this.trialDeliveries >= task.deliveries && task.needs.every(id => this.solved.has(id));
    }
    solve(task: Challenge): boolean {
        if (!this.canAttempt(task) || this.solved.has(task.id)) return false;
        this.solved.add(task.id);
        this.finishMilestone();
        return true;
    }
    private finishMilestone(): void {
        if (!this.milestone || this.completedCount !== this.milestone.goals.length) return;
        if (this.campaignIndex === TRIAL_INDEX && this.solved.size < CHALLENGES.length && this.unlockedThrough <= TRIAL_INDEX) return;
        this.campaignIndex++; this.resetCampaignCounts(); this.recordUnlocks();
    }
    isBuildingUnlocked(id: string): boolean {
        const task = challengeForTool.get(id);
        if (task) return this.unlockedThrough > TRIAL_INDEX || this.solved.has(task) || (legacyReward.get(id) ?? Infinity) <= this.legacyTrialRewards;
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
        this.freeplayBoosted = false;
        this.campaignIndex = Math.min(id - 1, campaign().length); this.resetCampaignCounts(); this.recordUnlocks();
        if (this.freeplay) {
            this.order = generateOrder(this.seed, id - campaign().length, "plain"); this.randomTarget = Shape.parse(this.order.key);
            this.eraseOrder = generateOrder(this.seed, id - campaign().length, "erase"); this.eraseTarget = Shape.parse(this.eraseOrder.key);
            this.targetHistory.plain.add(this.randomTarget.canonical); this.targetHistory.erase.add(this.eraseTarget.canonical);
        }
        this.targetRevision++;
    }
    private advanceRoute(route: Route): void {
        const current = route === "plain" ? this.order : this.eraseOrder;
        const active = route === "plain" ? this.randomTarget : this.eraseTarget;
        const order = generateOrder(this.seed, current.id + 1, route, this.targetHistory[route], active.canonical), target = Shape.parse(order.key);
        if (route === "plain") { this.order = order; this.randomTarget = target }
        else { this.eraseOrder = order; this.eraseTarget = target }
        this.targetHistory[route].add(target.canonical); this.targetRevision++;
    }
    markManualOperation(): void {
        if (!this.freeplay || (this.order.edited && this.eraseOrder.edited)) return;
        this.freeplayBoosted = false;
        this.order.edited = this.eraseOrder.edited = true;
    }
    canDeliver(shape: Shape): boolean { return shape.whole }
    deliver(shape: Shape): boolean {
        if (!this.canDeliver(shape)) return false;
        if (this.freeplay) {
            for (const route of ["plain", "erase"] as const) {
                const target = route === "plain" ? this.randomTarget : this.eraseTarget, order = route === "plain" ? this.order : this.eraseOrder;
                if (!target.equivalent(shape)) continue;
                if (order.delivered + 1 < order.required) order.delivered++;
                else {
                    this.advanceRoute(route);
                    if (!order.edited) this.freeplayBoosted = true;
                }
            }
        } else {
            const index = this.milestone!.goals.findIndex(goal => goal.shape.equivalent(shape));
            if (index < 0 || this.campaignCounts[index]! >= this.milestone!.goals[index]!.required) return true;
            this.campaignCounts[index]!++;
            this.recordUnlocks();
            this.finishMilestone();
        }
        return true;
    }
    serialize(): object {
        return { version: SAVE_VERSION, seed: this.seed, order: this.order, eraseOrder: this.eraseOrder,
            targetHistory: { plain: [...this.targetHistory.plain], erase: [...this.targetHistory.erase] },
            campaignIndex: this.campaignIndex, campaignCounts: this.campaignCounts, freeplayBoosted: this.freeplayBoosted,
            solved: [...this.solved], legacyTrialRewards: this.legacyTrialRewards,
            unlockedThrough: this.unlockedThrough, unlockedCount: this.unlockedCount, announcedMilestone: this.announcedMilestone };
    }
    static restore(value: unknown): Progress {
        if (!value || typeof value !== "object") throw new Error("Invalid workshop save");
        const data = value as Record<string, unknown>, order = data.order as Order | undefined, eraseOrder = data.eraseOrder as Order | undefined;
        if (data.version !== SAVE_VERSION || !Number.isSafeInteger(data.seed)) throw new Error("Unsupported workshop save version");
        const boosted = data.freeplayBoosted, previousQuantities = boosted === undefined;
        if (!previousQuantities && typeof boosted !== "boolean") throw new Error("Invalid MAM speed");
        const validOrder = (entry: Order | undefined): entry is Order => !!entry && Number.isSafeInteger(entry.id) && entry.id >= 1 && entry.generator === GENERATOR_VERSION &&
            Number.isSafeInteger(entry.delivered) && entry.delivered >= 0 && entry.delivered < entry.required && Shape.parse(entry.key).whole &&
            (previousQuantities ? [100, 1000].includes(entry.required) : entry.required === freeplayRequirement(entry.id) && typeof entry.edited === "boolean");
        if (!validOrder(order) || !validOrder(eraseOrder)) throw new Error("Invalid MAM progress");
        const index = data.campaignIndex as number, counts = data.campaignCounts, unlocked = data.unlockedThrough as number, unlockedCount = data.unlockedCount as number;
        if (!Number.isSafeInteger(index) || index < 0 || index > campaign().length || !Array.isArray(counts) || !counts.every(n => Number.isSafeInteger(n) && n >= 0) ||
            counts.length !== (campaign()[index]?.goals.length ?? 0) || (!previousQuantities && (counts.some((count, i) => count > campaign()[index]!.goals[i]!.required) ||
            (index !== TRIAL_INDEX && campaign()[index]?.goals.every((goal, i) => counts[i]! >= goal.required)))) || !Number.isSafeInteger(unlocked) || unlocked < index || unlocked > campaign().length ||
            !Number.isSafeInteger(unlockedCount) || unlockedCount < 0 || unlockedCount > (campaign()[unlocked]?.goals.length ?? 0) ||
            !Number.isSafeInteger(data.announcedMilestone) || (data.announcedMilestone as number) < -1 || (data.announcedMilestone as number) > campaign().length) throw new Error("Invalid campaign save");
        const restoreOrder = (entry: Order): Order => previousQuantities
            ? { ...entry, edited: entry.required === 1000, required: freeplayRequirement(entry.id) } : { ...entry };
        const state = new Progress(data.seed as number, restoreOrder(order), restoreOrder(eraseOrder));
        state.campaignIndex = index; state.campaignCounts = [...counts]; state.unlockedThrough = unlocked; state.unlockedCount = unlockedCount;
        state.freeplayBoosted = boosted === true;
        const legacy = data.solved === undefined ? (unlocked === TRIAL_INDEX ? unlockedCount : 0) : data.legacyTrialRewards;
        if (typeof legacy !== "number" || !Number.isInteger(legacy) || legacy < 0 || legacy > state.trialDeliveries) throw new Error("Invalid trial rewards");
        state.legacyTrialRewards = legacy;
        if (data.solved !== undefined) {
            if (!Array.isArray(data.solved)) throw new Error("Invalid circuit challenges");
            for (const id of data.solved) {
                const task = CHALLENGES.find(value => value.id === id);
                if (!task || !state.canAttempt(task) || state.solved.has(id)) throw new Error("Invalid circuit challenge progress");
                state.solved.add(id);
            }
        }
        if (!previousQuantities && unlocked === index && unlockedCount < state.completedCount) throw new Error("Invalid campaign unlock progress");
        state.announcedMilestone = data.announcedMilestone as number;
        const history = data.targetHistory as Record<Route, unknown> | undefined;
        for (const route of ["plain", "erase"] as const) {
            const keys = history?.[route];
            if (!Array.isArray(keys) || !keys.every(key => typeof key === "string" && Shape.parse(key).whole && Shape.parse(key).canonical === key)) throw new Error("Invalid MAM target history");
            for (const key of keys) state.targetHistory[route].add(key);
        }
        if (previousQuantities) {
            // 已交足新数量的目标直接完成，旧档没有全图提速记录。
            if (state.milestone) {
                state.campaignCounts = state.milestone.goals.map((goal, i) => Math.min(counts[i]!, goal.required));
                if (state.completedCount === state.milestone.goals.length) { state.campaignIndex++; state.resetCampaignCounts() }
                state.recordUnlocks();
            }
            if (state.freeplay) {
                if (state.order.delivered >= state.order.required) state.advanceRoute("plain");
                if (state.eraseOrder.delivered >= state.eraseOrder.required) state.advanceRoute("erase");
            }
        }
        return state;
    }
}
