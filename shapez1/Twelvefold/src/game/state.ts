import { Progress } from "../domain/progress.ts";
import { game, patch, type Engine } from "./api.ts";
import { text } from "../i18n/index.ts";
import { toDefinition } from "./shapes.ts";
import { announceSpeedChange, rewardRows, showWorkshopLetter } from "./rewards.ts";
export const MOD_ID = "mlj-twelvefold";
const states = new WeakMap<object, Progress>();
export function progress(root: Engine): Progress {
    let state = states.get(root);
    if (!state) { state = new Progress(root.map?.seed ?? 0); states.set(root, state) }
    return state;
}
/** 只读查看已接管的进度；未接管的地图返回 undefined，不为读取新建状态。 */
export function peekProgress(root: Engine): Progress | undefined {
    return root && typeof root === "object" ? states.get(root) : undefined;
}
/** 沙盒通过游戏模式开放物品生成器；菜单、放置与运行统一服从该能力，不写入主线解锁记录。 */
export function isBuildingUnlocked(root: Engine, id: string): boolean {
    return !root.gameMode.isBuildingExcluded(game.MetaItemProducerBuilding) || progress(root).isBuildingUnlocked(id);
}
/** 中心保持第一个未完成目标；左侧卡片由进度提供全部目标。 */
export function refreshGoal(root: Engine, goals: Engine = root.hubGoals): void {
    if (!goals || !root.shapeDefinitionMgr) return;
    const state = progress(root);
    const goal = state.currentGoal;
    goals.level = state.level;
    const rows = rewardRows(root, state.campaignIndex, state.completedCount);
    game.T.storyRewards.tf_current = { title: rows.map(row => `${row.label} ${row.prefix ?? ""}${row.value}`).join(" · ") || text(root, "ui.noUnlock") };
    goals.currentGoal = { definition: toDefinition(goal.shape), required: goal.required, reward: "tf_current", throughputOnly: false };
    root.hud?.parts?.pinnedShapes?.rerenderFull();
}
export function installPersistence(mod: Engine): void {
    patch(mod, game.GameCore, "initNewGame", function (original, args) {
        const result = original(...args);
        states.set(this.root, new Progress(this.root.map.seed)); refreshGoal(this.root); return result;
    });
    mod.signals.gameSerialized.add((root: Engine, data: Engine) => { data.modExtraData[MOD_ID] = progress(root).serialize() });
    mod.signals.gameDeserialized.add((root: Engine, data: Engine) => {
        const saved = data.modExtraData?.[MOD_ID];
        if (!saved) throw new Error(text(root, "ui.newSave"));
        try { states.set(root, Progress.restore(saved)) }
        catch (error) { throw Object.assign(new Error(text(root, "ui.newSave")), { cause: error }) }
        refreshGoal(root);
    });
    mod.signals.gameStarted.add((root: Engine) => {
        // 原版 AchievementProxy.onMamFailure 只监听实体新增与销毁。开始游玩后再挂接，跳过载入建图。
        const onManualOperation = (): void => {
            const state = progress(root), before = state.speed;
            state.markManualOperation();
            announceSpeedChange(root, before, state.speed);
        };
        root.signals.entityAdded.add(onManualOperation);
        root.signals.entityDestroyed.add(onManualOperation);
        const state = progress(root);
        if (state.announcedMilestone !== state.campaignIndex) showWorkshopLetter(root, state);
    });
    mod.signals.gameInitialized.add((root: Engine) => { progress(root); refreshGoal(root) });
}
