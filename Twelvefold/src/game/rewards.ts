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
/** completed是下一档奖励序号减一；中心只显示整组解锁摘要与速度，通知列出完整名单。 */
export function rewardRows(root: Engine, index: number, completed: number, view: "summary" | "details" = "summary"): RewardRow[] {
    const milestone = campaign()[index]; if (!milestone) return [];
    const names = toolNames(root, milestone.rewards[completed] ?? []), last = completed + 1 === milestone.goals.length;
    if (last && index === campaign().length - 2) names.unshift(text(root, "campaign.trial.short"));
    if (last && index === campaign().length - 1) names.push(text(root, "campaign.freeplayReward"));
    const values = view === "details" ? names : names.length ? [text(root, `campaign.reward.${milestone.id}.${completed + 1}`)] : [];
    const rows: RewardRow[] = values.map(value => ({ label: text(root, "ui.unlockReward"), value }));
    if (last) {
        const before = productionSpeed(index), after = productionSpeed(index + 1);
        if (after !== before) rows.push({ label: text(root, "ui.productionSpeed"), prefix: `${before}x → `, value: `${after}x` });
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
    const rows = rewardRows(root, previousIndex, previousCompleted, "details");
    if (state.campaignIndex !== previousIndex && !state.freeplay) { showMilestone(root, state, rows); return }
    if (rows.length) root.hud.signals.notification.dispatch(rows.map(row => escape(`${row.label}：${row.prefix ?? ""}${row.value}`)).join("<br>"), game.enumNotificationType.info);
}
/** 中心最多两行：整组解锁与建筑速度；单行居中，双行围绕同一中心对称。 */
export function drawRewardRows(context: CanvasRenderingContext2D, rows: readonly RewardRow[], empty: string): void {
    const centerY = 92, font = 8;
    context.save();
    try {
        context.textBaseline = "middle"; context.textAlign = "left";
        if (!rows.length) {
            context.font = `bold ${font}px GameFont`; context.fillStyle = "#64666e"; context.textAlign = "center";
            context.fillText(empty, 64, centerY, 108); return;
        }
        const height = 11;
        rows.forEach((row, index) => {
            const label = `${row.label} `, prefix = row.prefix ?? "";
            context.font = `bold ${font}px GameFont`;
            const width = context.measureText(label + prefix + row.value).width;
            if (width > 108) context.font = `bold ${font * 108 / width}px GameFont`;
            const labelWidth = context.measureText(label + prefix).width;
            const x = (128 - context.measureText(label + prefix + row.value).width) / 2, y = centerY + (index - (rows.length - 1) / 2) * height;
            context.fillStyle = "#64666e"; context.fillText(label + prefix, x, y);
            context.fillStyle = "#fd0752"; context.fillText(row.value, x + labelWidth, y);
        });
    } finally { context.restore() }
}
