import { Progress, SAVE_VERSION } from "../domain/progress.ts";
import { MILESTONE_SPEEDS } from "../domain/speed.ts";
import type { SpeedCategory } from "../domain/content.ts";
import { installSaveCleanup } from "./save-cleanup.ts";
import { game, patch, type Engine } from "./api.ts";
import { text } from "../i18n/index.ts";
import { toDefinition } from "./shapes.ts";
import { LEGACY_NODES } from "./catalog.ts";
import { rewardRows, showMilestone } from "./rewards.ts";
export const MOD_ID = "mlj-twelvefold";
const states = new WeakMap<object, Progress>();
export function progress(root: Engine): Progress {
    let state = states.get(root);
    if (!state) { state = new Progress(root.map?.seed ?? 0); states.set(root, state) }
    return state;
}
/** 沙盒通过游戏模式开放物品生成器；菜单、放置与运行统一服从该能力，不写入主线解锁记录。 */
export function isBuildingUnlocked(root: Engine, id: string): boolean {
    return LEGACY_NODES.some(node => node.kind === id) || !root.gameMode.isBuildingExcluded(game.MetaItemProducerBuilding) || progress(root).isBuildingUnlocked(id);
}
/** 领域层保存绝对速率；这里换算为既有加工调度需要的相对系数。 */
export function upgradeMultiplier(root: Engine, _category: SpeedCategory): number {
    return progress(root).speed / MILESTONE_SPEEDS[0];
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
    installSaveCleanup(mod);
    const migrated = new WeakSet<object>();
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
        if (saved.version !== SAVE_VERSION && !progress(root).freeplay) migrated.add(root);
        refreshGoal(root);
    });
    mod.signals.gameStarted.add((root: Engine) => {
        // 原版 AchievementProxy.onMamFailure 只监听实体新增与销毁。开始游玩后再挂接，跳过载入建图。
        const onManualOperation = (): void => { if (progress(root).markManualOperation()) refreshGoal(root) };
        root.signals.entityAdded.add(onManualOperation);
        root.signals.entityDestroyed.add(onManualOperation);
        if (migrated.delete(root)) root.hud.signals.notification.dispatch(text(root, "mam.migrated"), game.enumNotificationType.info);
        const state = progress(root);
        if (!state.introductionSeen) {
            const escape = (value: string): string => value.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
            const paragraphs = [["salutation"], ["welcome"], ["mirror", "settings", "compatibility"], ["enjoy", "feedback"], ["signature"]];
            const html = paragraphs.map(lines => `<p>${lines.map(key => escape(text(root, `intro.${key}`))).join("<br>")}</p>`).join("");
            root.hud.parts.dialogs.showInfo("", html).ok.add(() => {
                state.introductionSeen = true;
                if (!state.freeplay && state.announcedMilestone !== state.campaignIndex) showMilestone(root, state);
            });
        } else if (!state.freeplay && state.announcedMilestone !== state.campaignIndex) showMilestone(root, state);
    });
    mod.signals.gameInitialized.add((root: Engine) => { progress(root); refreshGoal(root) });
}
