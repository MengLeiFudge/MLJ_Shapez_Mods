import { campaign } from "../domain/campaign.ts";
import { productionSpeed } from "../domain/speed.ts";
import type { Progress } from "../domain/progress.ts";
import { BUILDING_BY_ID, toolbarEntry } from "./catalog.ts";
import { buildingName, text } from "../i18n/index.ts";
import { game, type Engine } from "./api.ts";
export interface RewardRow { label: string; value: string; prefix?: string }
/** 正反方向共用一个菜单奖励名，实际解锁仍分别记录。 */
function toolNames(root: Engine, ids: readonly string[]): string[] {
    const names = new Map<string, string>();
    for (const id of ids) {
        const entry = BUILDING_BY_ID.get(id); if (!entry) throw new Error(`Unknown reward building: ${id}`);
        const menu = toolbarEntry(entry);
        const steps = menu.machine?.operation === "rotate" ? menu.machine.steps : undefined;
        names.set(menu.id, steps && steps !== 6 ? `${text(root, "machine.rotate")} ±${steps * 30}°` : buildingName(root, menu));
    }
    return [...names.values()];
}
/** completed是即将领取的奖励序号减一，而非目标下标。 */
export function rewardRows(root: Engine, index: number, completed: number): RewardRow[] {
    const milestone = campaign()[index]; if (!milestone) return [];
    const rows = toolNames(root, milestone.rewards[completed] ?? []).map(value => ({ label: text(root, "ui.unlockReward"), value } as RewardRow));
    if (completed + 1 === milestone.goals.length) {
        const before = productionSpeed(index), after = productionSpeed(index + 1);
        if (after !== before) rows.push({ label: text(root, "ui.productionSpeed"), prefix: `${before}x → `, value: `${after}x` });
        if (index === campaign().length - 2) rows.unshift({ label: text(root, "ui.unlockReward"), value: text(root, "campaign.trial.short") });
        if (index === campaign().length - 1) rows.push({ label: text(root, "ui.unlockReward"), value: text(root, "campaign.freeplayReward") });
    }
    return rows;
}
const escape = (value: string): string => value.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
export function showMilestone(root: Engine, state: Progress, rows?: readonly RewardRow[]): void {
    if (state.freeplay) return;
    state.announcedMilestone = state.campaignIndex;
    const initial: readonly RewardRow[] = rows ?? (state.campaignIndex === 0
        ? toolNames(root, ["belt", "miner", "trash", "storage", "reader"]).map(value => ({ label: text(root, "ui.unlockReward"), value }))
        : []);
    const html = initial.map(row => `<div>${escape(row.label)}：${escape((row.prefix ?? "") + row.value)}</div>`).join("");
    root.hud.parts.dialogs.showInfo(text(root, `campaign.${state.milestone!.id}.name`), html);
}
export function announceCompletion(root: Engine, state: Progress, previousIndex: number, previousCompleted: number): void {
    const rows = rewardRows(root, previousIndex, previousCompleted);
    if (state.campaignIndex !== previousIndex && !state.freeplay) { showMilestone(root, state, rows); return }
    if (rows.length) root.hud.signals.notification.dispatch(rows.map(row => escape(`${row.label}：${row.prefix ?? ""}${row.value}`)).join("<br>"), game.enumNotificationType.info);
}
/** 复用中心原图，只替换下部奖励文字；每个奖励独立一行。 */
export function drawRewardRows(context: CanvasRenderingContext2D, rows: readonly RewardRow[], empty: string): void {
    context.save();
    try {
        context.textBaseline = "middle"; context.textAlign = "left";
        if (!rows.length) {
            context.font = "bold 7px GameFont"; context.fillStyle = "#64666e"; context.textAlign = "center";
            context.fillText(empty, 64, 99, 108); return;
        }
        const height = Math.min(11, 39 / rows.length), font = Math.min(8, height - 1);
        rows.forEach((row, index) => {
            const label = `${row.label} `, prefix = row.prefix ?? "";
            context.font = `bold ${font}px GameFont`;
            const width = context.measureText(label + prefix + row.value).width;
            if (width > 108) context.font = `bold ${font * 108 / width}px GameFont`;
            const labelWidth = context.measureText(label + prefix).width;
            const x = (128 - context.measureText(label + prefix + row.value).width) / 2, y = 99 + (index - (rows.length - 1) / 2) * height;
            context.fillStyle = "#64666e"; context.fillText(label + prefix, x, y);
            context.fillStyle = "#fd0752"; context.fillText(row.value, x + labelWidth, y);
        });
    } finally { context.restore() }
}
