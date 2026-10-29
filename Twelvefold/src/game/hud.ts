import { game, type Engine } from "./api.ts";
import { progress } from "./state.ts";
import { text } from "../i18n/index.ts";
import { difficultyForLevel } from "../domain/orders.ts";
const element = <K extends keyof HTMLElementTagNameMap>(tag: K, parent: Node, label?: string, className?: string): HTMLElementTagNameMap[K] => {
    const node = document.createElement(tag); if (label !== undefined) node.textContent = label; if (className) node.className = className; parent.appendChild(node); return node;
};
export const CSS = `.tf-milestone-heading{font:inherit;max-width:calc(140px * var(--ui-scale));margin-bottom:calc(8px * var(--ui-scale));color:var(--tf-fg);white-space:pre-line}#ingame_HUD_Shop .content .upgrade{height:auto;min-height:calc(110px * var(--ui-scale));grid-template-rows:auto auto auto;grid-row-gap:calc(6px * var(--ui-scale))}#ingame_HUD_Shop .content .upgrade .description{white-space:pre-line;grid-column:1/4;grid-row:2/3;justify-self:start}`;
/** 沿用原版卡片显示教学目标或随机单目标，手动固定的图形照常保留。 */
export class WorkshopGoalsHUD extends game.HUDPinnedShapes {
    private heading?: HTMLElement;
    constructor(root: Engine) { super(root) }
    findGoalValueForShape(key: string): number | null {
        return progress(this.root).goals.find(goal => goal.shape.key === key)?.required ?? super.findGoalValueForShape(key);
    }
    isShapePinned(key: string): boolean { return progress(this.root).goals.some(goal => goal.shape.key === key) || super.isShapePinned(key) }
    pinNewShape(definition: Engine): void {
        if (!progress(this.root).goals.some(goal => goal.shape.key === definition.getHash())) super.pinNewShape(definition);
    }
    rerenderFull(): void {
        this.heading?.remove();
        for (const handle of this.handles as Engine[]) { handle.element.remove(); handle.detector?.cleanup(); handle.infoDetector?.cleanup() }
        this.handles = [];
        const state = progress(this.root), goals = state.goals;
        if (state.milestone) {
            this.heading = element("span", this.element, text(this.root, `campaign.${state.milestone.id}.name`), "tf-milestone-heading");
            this.heading.title = text(this.root, `campaign.hint.${state.milestone.id}.${state.step}`);
        } else {
            const difficulty = difficultyForLevel(state.order.id);
            const step = difficulty === 6 ? text(this.root, "difficulty.endless") : text(this.root, "difficulty.step").replace("<step>", String((state.order.id - 1) % 10 + 1));
            this.heading = element("span", this.element, `${text(this.root, "ui.freeplayLevel").replace("<level>", String(state.order.id))}\n${text(this.root, `difficulty.${difficulty}`)} · ${step}`, "tf-milestone-heading");
            this.heading.title = text(this.root, "help.automation");
        }
        goals.forEach(goal => {
            this.internalPinShape({ key: goal.shape.key, canUnpin: false, className: "goal", throughputOnly: false });
            const handle = this.handles[this.handles.length - 1];
            const label = state.freeplay ? text(this.root, "ui.target") : `${state.step + 1}/${state.milestone!.goals.length}`;
            handle.element.title = state.freeplay ? text(this.root, "ui.freeplayLevel").replace("<level>", String(state.order.id)) : text(this.root, `campaign.hint.${state.milestone!.id}.${state.step}`);
            const quota = handle.element.querySelector(".goalLabel");
            if (quota) quota.textContent = `${label} / ${game.formatBigNumber(goal.required)}`;
        });
        for (const key of this.pinnedShapes as string[]) if (!goals.some(goal => goal.shape.key === key)) this.internalPinShape({ key });
    }
    update(): void {
        const goals = progress(this.root).goals;
        for (let index = 0; index < this.handles.length; index++) {
            const handle = this.handles[index], goal = goals[index];
            const count = goal ? goal.delivered : this.root.hubGoals.getShapesStoredByKey(handle.key);
            const value = game.formatBigNumber(count);
            if (value !== handle.lastRenderedValue) { handle.lastRenderedValue = value; handle.amountLabel.innerText = value }
            const required = goal?.required ?? this.findGoalValueForShape(handle.key);
            handle.element.classList.toggle("completed", required !== null && count >= required);
        }
    }
}
