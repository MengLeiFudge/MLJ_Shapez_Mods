import { CHALLENGES, TRIAL_INDEX } from "../domain/challenges.ts";
import { campaign } from "../domain/campaign.ts";
import { productionSpeed } from "../domain/speed.ts";
import type { Progress } from "../domain/progress.ts";
import { BUILDING_BY_ID } from "./catalog.ts";
import { buildingName, text } from "../i18n/index.ts";
import { game, type Engine } from "./api.ts";
export interface RewardRow { label: string; value: string; prefix?: string }
/** 正反旋转在奖励通知中合并角度，菜单仍分别列出。 */
function toolNames(root: Engine, ids: readonly string[]): string[] {
    const names = new Map<string, string>();
    for (const id of ids) {
        const entry = BUILDING_BY_ID.get(id); if (!entry) throw new Error(`Unknown reward building: ${id}`);
        const steps = entry.machine?.operation === "rotate" ? Math.abs(entry.machine.steps!) : undefined;
        names.set(steps ? `rotate:${steps}` : entry.id, steps && steps !== 6 ? `${text(root, "machine.rotate")} ±${steps * 30}°` : buildingName(root, entry));
    }
    return [...names.values()];
}
/** completed是下一档奖励序号减一；中心只显示整组解锁摘要与速度，通知列出完整名单。 */
export function rewardRows(root: Engine, index: number, completed: number, view: "summary" | "details" = "summary"): RewardRow[] {
    const milestone = campaign()[index]; if (!milestone) return [];
    if (index === TRIAL_INDEX) {
        const tasks = CHALLENGES.filter(task => task.deliveries === completed + 1);
        if (tasks.length) return [{ label: text(root, "lab.title"), value: tasks.map(task => text(root, `lab.${task.id}`)).join(" / ") }];
        return [{ label: text(root, "lab.title"), value: text(root, "lab.finish") }];
    }
    const names = toolNames(root, milestone.rewards[completed] ?? []), last = completed + 1 === milestone.goals.length;
    if (last && index === campaign().length - 2) names.unshift(text(root, "campaign.trial.short"));
    const values = view === "details" ? names : names.length ? [text(root, `campaign.reward.${milestone.id}.${completed + 1}`)] : [];
    const rows: RewardRow[] = values.map(value => ({ label: text(root, "ui.unlockReward"), value }));
    if (last) {
        const before = productionSpeed(index), after = productionSpeed(index + 1);
        if (after !== before) rows.push({ label: text(root, "ui.productionSpeed"), prefix: `${before}x → `, value: `${after}x` });
    }
    return rows;
}
const escape = (value: string): string => value.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
function letterBody(root: Engine, id: string): string {
    const keys: Record<string, Engine> = { cycleKey: root.keyMapper.getBinding(game.KEYMAPPINGS.placement.cycleBuildingVariants),
        flipHKey: root.keyMapper.getBindingById("twelvefold_flip_h"), flipVKey: root.keyMapper.getBindingById("twelvefold_flip_v") };
    const html = text(root, `letter.${id}.body`).split("\n").map(paragraph => {
        const content = escape(paragraph).replace(/\*\*(.+?)\*\*/g, "<strong>$1</strong>").replace(/`([^`]+)`/g, "<code>$1</code>")
            .replace(/&lt;(cycleKey|flipHKey|flipVKey)&gt;/g, (_match, key: string) => escape(keys[key]!.getKeyCodeString()));
        return `<p>${content}</p>`;
    }).join("");
    return `<div class="twelvefold-letter">${html}</div>`;
}
/** 回看按最高解锁进度列信，沙盒退关也保留已解锁的信件。 */
export function showLetterArchive(root: Engine, state: Progress): void {
    const ids = [...campaign().map(stage => stage.id), "freeplay"].slice(0, state.latestLetter + 1);
    const letters = ids.reverse().map(id =>
        `<details><summary>${escape(text(root, `letter.${id}.title`))}</summary>${letterBody(root, id)}</details>`);
    root.hud.parts.dialogs.showInfo(text(root, "letter.archive"), `<div class="twelvefold-archive">${letters.join("")}</div>`);
}
export function showWorkshopLetter(root: Engine, state: Progress): void {
    if (state.announcedMilestone === state.campaignIndex) return;
    const id = state.milestone?.id ?? "freeplay";
    root.hud.parts.dialogs.showInfo(text(root, `letter.${id}.title`), letterBody(root, id));
    state.announcedMilestone = state.campaignIndex;
}
export function announceCompletion(root: Engine, state: Progress, previousIndex: number, previousCompleted: number): void {
    if (state.campaignIndex !== previousIndex) { showWorkshopLetter(root, state); return }
    const rows = rewardRows(root, previousIndex, previousCompleted, "details");
    if (rows.length) root.hud.signals.notification.dispatch(rows.map(row => escape(`${row.label}：${row.prefix ?? ""}${row.value}`)).join("<br>"), game.enumNotificationType.info);
}
export function announceSpeedChange(root: Engine, before: number, after: number): void {
    if (before === after) return;
    root.hud.signals.notification.dispatch(escape(`${text(root, "ui.productionSpeed")} ${before}x → ${after}x`), game.enumNotificationType.info);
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
