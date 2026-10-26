import { Progress } from "../domain/progress.ts";
import { colorMode } from "../domain/shape.ts";
import type { SpeedCategory } from "../domain/content.ts";
import { installSaveCleanup } from "./save-cleanup.ts";
import { game, patch, type Engine } from "./api.ts";
import { text } from "../i18n/index.ts";
import { toDefinition } from "./shapes.ts";
export const MOD_ID = "mlj-twelvefold";
const states = new WeakMap<object, Progress>();
export function progress(root: Engine): Progress {
    let state = states.get(root);
    if (!state) { state = new Progress(root.map?.seed ?? 0); states.set(root, state) }
    return state;
}
/** 原版 HubGoals 持有升级等级及倍率，实体加工与物流直接读取同一份状态。 */
export function upgradeMultiplier(root: Engine, category: SpeedCategory): number {
    const upgrade = category === "mining" ? "miner" : category === "processing" ? "processors" : category;
    return root.hubGoals.upgradeImprovements[upgrade];
}
/** 中心显示第一项目标；左侧教学／双目标卡片与结算共用 Progress。 */
export function refreshGoal(root: Engine, goals: Engine = root.hubGoals): void {
    if (!goals || !root.shapeDefinitionMgr) return;
    const state = progress(root);
    const goal = state.goals[0]!;
    goals.level = state.level;
    goals.currentGoal = { definition: toDefinition(goal.shape), required: goal.required, reward: game.enumHubGoalRewards.no_reward, throughputOnly: false };
    root.hud?.parts?.pinnedShapes?.rerenderFull();
}
export function installPersistence(mod: Engine): void {
    installSaveCleanup(mod);
    const changedModes = new WeakSet<object>();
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
        if ((saved.colorMode ?? 13) !== colorMode) changedModes.add(root);
        refreshGoal(root);
    });
    mod.signals.gameStarted.add((root: Engine) => {
        if (changedModes.delete(root)) root.hud.signals.notification.dispatch(text(root, `mam.modeChanged.${colorMode}`), game.enumNotificationType.info);
        const state = progress(root);
        if (!state.introductionSeen) {
            const escape = (value: string): string => value.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
            const paragraphs = [["salutation"], ["welcome"], ["about", "journey", "mirror", "settings", "compatibility", "colors"], ["enjoy", "feedback"], ["signature"]];
            const html = paragraphs.map(lines => `<p>${lines.map(key => escape(text(root, `intro.${key}`))).join("<br>")}</p>`).join("");
            root.hud.parts.dialogs.showInfo("", html).ok.add(() => { state.introductionSeen = true });
        }
    });
    mod.signals.gameInitialized.add((root: Engine) => { progress(root); refreshGoal(root) });
}
