import { Shape, colorMode } from "./shape.ts";
import { generateOrder, PAIR_REQUIRED, type Order } from "./orders.ts";
import { campaign, unlockStage, type Milestone } from "./campaign.ts";

export interface ActiveGoal { shape: Shape; required: number; delivered: number }
/** 教学与自由模式共用累计账本；升级库存独立，换关不继承超额交付。 */
export class Progress {
    order: Order;
    private randomTargets: readonly [Shape, Shape];
    campaignIndex = 0;
    private campaignCounts: number[] = [];
    private unlockedThrough = 0;
    introductionSeen = false;
    revision = 0;
    readonly seenBuildings = new Set<string>();
    constructor(readonly seed: number) {
        this.order = generateOrder(seed, 1);
        this.randomTargets = this.parseTargets();
        this.resetCampaignCounts();
    }
    private parseTargets(): [Shape, Shape] { return [Shape.parse(this.order.keys[0]), Shape.parse(this.order.keys[1])] }
    get milestone(): Milestone | undefined { return campaign()[this.campaignIndex] }
    get freeplay(): boolean { return !this.milestone }
    get level(): number { return this.freeplay ? campaign().length + this.order.id : this.campaignIndex + 1 }
    get goals(): readonly ActiveGoal[] {
        return this.milestone ? this.milestone.goals.map((goal, index) => ({ ...goal, delivered: this.campaignCounts[index]! }))
            : this.randomTargets.map((shape, index) => ({ shape, required: PAIR_REQUIRED, delivered: this.order.delivered[index]! }));
    }
    get targets(): readonly [Shape, Shape] {
        const goals = this.milestone?.goals;
        return goals ? [goals[0]!.shape, (goals[1] ?? goals[0])!.shape] : this.randomTargets;
    }
    isBuildingUnlocked(id: string): boolean { return this.unlockedThrough >= unlockStage(id) }
    private resetCampaignCounts(): void { this.campaignCounts = this.milestone?.goals.map(() => 0) ?? [] }
    /** 沙盒选关使用包含教学的全局关号；已经开放的机器不会重新锁定。 */
    selectLevel(id: number): void {
        if (!Number.isSafeInteger(id) || id < 1) throw new Error("Invalid level");
        this.campaignIndex = Math.min(id - 1, campaign().length);
        this.unlockedThrough = Math.max(this.unlockedThrough, this.campaignIndex);
        this.resetCampaignCounts();
        if (this.freeplay) { this.order = generateOrder(this.seed, id - campaign().length); this.randomTargets = this.parseTargets() }
        this.revision++;
    }
    /** 载入刷新随机目标；固定教学题保留自己的交付账本。 */
    refreshTargets(): void {
        const order = generateOrder(this.seed, this.order.id);
        const targets: [Shape, Shape] = [Shape.parse(order.keys[0]), Shape.parse(order.keys[1])];
        order.delivered = [this.randomTargets[0].equivalent(targets[0]) ? this.order.delivered[0] : 0,
            this.randomTargets[1].equivalent(targets[1]) ? this.order.delivered[1] : 0];
        this.order = order; this.randomTargets = targets; this.revision++;
    }
    markBuildingSeen(id: string): void { this.seenBuildings.add(id) }
    canDeliver(shape: Shape): boolean { return shape.whole }
    deliver(shape: Shape): boolean {
        if (!this.canDeliver(shape)) return false;
        const goals = this.goals;
        // 旋转等价的多项目标也逐项填充，每件物料只记入一个配额。
        const index = goals.findIndex(goal => goal.delivered < goal.required && goal.shape.equivalent(shape));
        if (index < 0) return true;
        if (this.freeplay) this.order.delivered[index]!++;
        else this.campaignCounts[index]!++;
        if (this.goals.every(goal => goal.delivered >= goal.required)) {
            if (this.freeplay) { this.order = generateOrder(this.seed, this.order.id + 1); this.randomTargets = this.parseTargets() }
            else { this.campaignIndex++; this.unlockedThrough = Math.max(this.unlockedThrough, this.campaignIndex); this.resetCampaignCounts() }
        }
        this.revision++; return true;
    }
    serialize(): object {
        return { version: 4, colorMode, seed: this.seed, order: this.order, seenBuildings: [...this.seenBuildings],
            campaignIndex: this.campaignIndex, campaignCounts: this.campaignCounts, unlockedThrough: this.unlockedThrough, introductionSeen: this.introductionSeen, welcomeVersion: 1 };
    }
    static restore(value: unknown): Progress {
        if (!value || typeof value !== "object") throw new Error("Invalid workshop save");
        const data = value as Record<string, unknown>, order = data.order as Order | undefined;
        const countsValid = (counts: unknown): counts is number[] => Array.isArray(counts) && counts.every(n => Number.isSafeInteger(n) && n >= 0);
        if ((data.version !== 3 && data.version !== 4) || (data.colorMode !== undefined && data.colorMode !== 7 && data.colorMode !== 13) || !Number.isSafeInteger(data.seed) || !order || !Number.isSafeInteger(order.id) || order.id < 1 ||
            !Number.isSafeInteger(order.generator) || order.generator < 1 || !Array.isArray(order.keys) || order.keys.length !== 2 ||
            !countsValid(order.delivered) || order.delivered.length !== 2 ||
            !Number.isSafeInteger(order.soloRequired) || order.soloRequired < 0 || !Number.isSafeInteger(order.pairRequired) || order.pairRequired <= 0 ||
            !Array.isArray(data.seenBuildings) || !data.seenBuildings.every(id => typeof id === "string")) throw new Error("Invalid workshop save fields");
        const targets: [Shape, Shape] = [Shape.parse(order.keys[0]), Shape.parse(order.keys[1])];
        if (!targets.every(shape => shape.whole) || order.delivered.every(n => n >= PAIR_REQUIRED)) throw new Error("Invalid current MAM order");
        const state = new Progress(data.seed as number);
        state.order = { ...order, keys: [...order.keys], delivered: [...order.delivered], soloRequired: 0, pairRequired: PAIR_REQUIRED };
        state.randomTargets = targets;
        if (data.version === 3) {
            // 老 MAM 档直接迁入自由模式，保留机器开放与原有随机关号。
            state.campaignIndex = campaign().length; state.unlockedThrough = campaign().length; state.resetCampaignCounts();
        } else {
            const index = data.campaignIndex as number, unlocked = data.unlockedThrough as number, counts = data.campaignCounts;
            if (!Number.isSafeInteger(index) || index < 0 || index > campaign().length || !Number.isSafeInteger(unlocked) || unlocked < index || unlocked > campaign().length ||
                !countsValid(counts) || counts.length !== (campaign()[index]?.goals.length ?? 0) || typeof data.introductionSeen !== "boolean") throw new Error("Invalid campaign save");
            if (campaign()[index]?.goals.every((goal, i) => counts[i]! >= goal.required)) throw new Error("Completed campaign stage in save");
            state.campaignIndex = index; state.unlockedThrough = unlocked; state.campaignCounts = [...counts]; state.introductionSeen = data.introductionSeen && data.welcomeVersion === 1;
        }
        for (const id of data.seenBuildings as string[]) state.seenBuildings.add(id);
        state.refreshTargets(); return state;
    }
}
