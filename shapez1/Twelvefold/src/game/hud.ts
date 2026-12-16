import { game, type Engine } from "./api.ts";
import { progress } from "./state.ts";
import { text } from "../i18n/index.ts";
import { drawShape } from "./shapes.ts";
import { CHALLENGES, TRIAL_INDEX } from "../domain/challenges.ts";
import { showLetterArchive } from "./rewards.ts";

const element = <K extends keyof HTMLElementTagNameMap>(tag: K, parent: Node, label?: string, className?: string): HTMLElementTagNameMap[K] => {
    const node = document.createElement(tag); if (label !== undefined) node.textContent = label; if (className) node.className = className; parent.appendChild(node); return node;
};
export const CSS = `
.tf-milestone-heading{font:inherit;max-width:calc(240px * var(--ui-scale));margin-bottom:calc(8px * var(--ui-scale));color:var(--tf-fg)}
#ingame_HUD_PinnedShapes>.shape.goal>.tf-route-label{grid-column:3;grid-row:1/3;margin-left:calc(8px * var(--ui-scale));font-size:calc(9px * var(--ui-scale));white-space:nowrap;color:var(--tf-fg)}
.tf-milestone-heading>.tf-letters{display:block;pointer-events:auto;cursor:pointer;font:inherit;color:inherit;background:transparent;border:1px solid currentColor;border-radius:4px;margin-top:calc(5px * var(--ui-scale));padding:.25em .6em}
.tf-milestone-heading>.tf-letters:hover{text-decoration:underline}
#ingame_HUD_GameMenu .shop{display:none!important}
`;
/** 原版卡片列出本关全部目标，完成后沿用原版变暗样式；手动固定图形照常保留。 */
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
            const title = text(this.root, "ui.milestoneProgress").replace("<name>", text(this.root, `campaign.${state.milestone.id}.name`))
                .replace("<current>", String(state.completedCount)).replace("<total>", String(state.milestone.goals.length));
            this.heading = element("span", this.element, title, "tf-milestone-heading");
        } else {
            this.heading = element("span", this.element, text(this.root, "campaign.freeplay"), "tf-milestone-heading");
        }
        const archive = element("button", this.heading, text(this.root, "letter.archive"), "tf-letters");
        archive.type = "button";
        archive.onmousedown = archive.onmouseup = event => event.stopPropagation();
        archive.onclick = event => {
            event.stopPropagation();
            if (!this.root.hud.hasBlockingOverlayOpen()) showLetterArchive(this.root, progress(this.root));
        };
        if (state.latestLetter >= TRIAL_INDEX && this.root.hud.parts.twelvefoldLab) {
            const label = `${text(this.root, "lab.title")} · ${state.solvedCount}/${CHALLENGES.length}`;
            const challenges = element("button", this.heading, label, "tf-letters");
            challenges.type = "button";
            challenges.onmousedown = challenges.onmouseup = event => event.stopPropagation();
            challenges.onclick = event => { event.stopPropagation(); this.root.hud.parts.twelvefoldLab.toggle() };
        }
        goals.forEach(goal => {
            this.internalPinShape({ key: goal.shape.key, canUnpin: false, className: "goal", throughputOnly: false });
            const card = this.handles[this.handles.length - 1].element;
            const quota = card.querySelector(".goalLabel");
            if (quota) quota.textContent = `/ ${game.formatBigNumber(goal.required)}`;
            if (goal.route) element("span", card, text(this.root, `mam.route.${goal.route}`), "tf-route-label");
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

/** 在原版中心机身上绘制两条自由模式路线。坐标沿用原版 128×128 纹理。 */
export function drawFreeplayHub(root: Engine, sprite: Engine, context: CanvasRenderingContext2D, width: number, height: number, dpi: number): void {
    const state = progress(root);
    context.save();
    try {
        context.scale(dpi, dpi);
        context.clearRect(0, 0, width, height);
        sprite.draw(context, 0, 0, width, height);

        // 按中心线翻转原版关号牌所在区域，复用红底和边框。
        context.save();
        context.beginPath(); context.rect(91, 15, 21, 22); context.clip();
        context.translate(width, 0); context.scale(-1, 1);
        sprite.draw(context, 0, 0, width, height);
        context.restore();

        context.fillStyle = "#a4a6b0";
        context.fillRect(63.625, 36, .75, 68);
        context.textAlign = "center"; context.textBaseline = "alphabetic";
        context.font = "bold 10px GameFont"; context.fillStyle = "#64666e";
        context.fillText(text(root, "campaign.freeplay"), 64, 29, 52);

        const size = 34;
        for (const [index, goal] of state.goals.entries()) {
            const x = index === 0 ? 43 : 85, badgeX = index === 0 ? 27 : 101;
            context.fillStyle = "#fff"; context.font = "bold 6px GameFont";
            context.fillText(text(root, "ui.level"), badgeX, 22, 16);
            context.font = "bold 10px GameFont";
            context.fillText(game.formatBigNumber(goal.level), badgeX, 32, 16);

            context.fillStyle = "#64666e"; context.font = "bold 7px GameFont";
            context.fillText(text(root, `mam.route.${goal.route}`), x, 45, 44);
            context.save();
            context.translate(x - size / 2, 64 - size / 2);
            drawShape(goal.shape, context, size);
            context.restore();

            context.fillStyle = "#64666e"; context.font = "bold 20px GameFont";
            context.fillText(game.formatBigNumber(goal.delivered), x, 96, 44);
            context.fillStyle = "#a4a6b0"; context.font = "9px GameFont";
            context.fillText(`/ ${game.formatBigNumber(goal.required)}`, x, 104, 44);
        }
    } finally { context.restore() }
}
