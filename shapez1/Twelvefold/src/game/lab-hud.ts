import { CHALLENGES, TRIAL_INDEX, type Signal } from "../domain/challenges.ts";
import { Shape } from "../domain/shape.ts";
import { buildingName, text } from "../i18n/index.ts";
import { game, type Engine } from "./api.ts";
import { BUILDING_BY_ID } from "./catalog.ts";
import { lab } from "./lab.ts";
import { drawShape, itemShape, toDefinition } from "./shapes.ts";
import { progress } from "./state.ts";

const css = `
.tf-lab{position:absolute;top:14%;right:1%;z-index:325;width:min(30vw,calc(300px * var(--ui-scale)));max-height:61vh;overflow:auto;box-sizing:border-box;padding:1em;border-radius:8px;background:#edf1f4;color:var(--tf-fg);box-shadow:0 3px 16px #0004;pointer-events:auto;font:calc(13px * var(--ui-scale))/1.4 GameFont,sans-serif}
html[data-theme=dark] .tf-lab{background:#293844}
.tf-lab[hidden],.uiHidden .tf-lab{display:none}
.tf-lab h3{font:inherit;font-size:1.16em;font-weight:bold;margin:0 0 .35em}
.tf-lab p{margin:.4em 0;line-height:1.4}
.tf-lab section{border-top:1px solid #8699aa70;margin-top:.6em;padding-top:.6em}
.tf-lab small{display:block;font-size:.9em;opacity:.88}
.tf-lab button{appearance:none;background:#708ea622;border:1px solid #819bad;border-radius:4px;padding:.35em .55em;margin:.3em .35em 0 0;color:inherit;cursor:pointer;font:inherit}
.tf-lab button:hover{background:#70a3c74a}
.tf-lab button:disabled{opacity:.45;cursor:default}
.tf-lab .tf-check,.tf-lab .passed,.tf-lab .failed{display:block;background:#326e93;color:white;border:0;border-radius:5px;padding:.45em .65em}
.tf-lab .passed{background:#23804e}.tf-lab .failed{background:#b74242}
.tf-lab .tf-readings{display:flex;flex-wrap:wrap;gap:.6em;align-items:flex-start;margin:.6em 0}
.tf-lab .tf-reading{text-align:center;min-width:2em}
.tf-lab canvas{display:block;width:3.6em;height:3.6em;cursor:zoom-in;margin:auto}
.tf-lab .tf-reading b{font-size:1.2em}
`;
function add<K extends keyof HTMLElementTagNameMap>(parent: Node, tag: K, label = "", name = ""): HTMLElementTagNameMap[K] {
    const node = document.createElement(tag);
    node.textContent = label; node.className = name; parent.appendChild(node); return node;
}
function button(parent: Node, label: string, click: () => void): HTMLButtonElement {
    const node = add(parent, "button", label); node.type = "button"; node.onclick = click; return node;
}
export class LabHUD extends game.BaseHUDPart {
    private panel!: HTMLElement;
    private listing = false;
    private rendered = "";
    constructor(root: Engine) { super(root) }
    createElements(parent: DocumentFragment): void {
        this.panel = add(parent, "aside", "", "tf-lab"); this.panel.hidden = true;
        for (const event of ["mousedown", "mouseup", "click", "wheel", "contextmenu"]) this.panel.addEventListener(event, e => {
            e.stopPropagation(); if (event === "contextmenu") e.preventDefault();
        });
    }
    initialize(): void {}
    cleanup(): void { this.panel.remove(); super.cleanup() }
    toggle(): void {
        if (this.root.hud.hasBlockingOverlayOpen()) return;
        if (!this.listing) this.root.hud.parts.buildingPlacer.abortPlacement();
        this.listing = !this.listing; this.rendered = ""; this.update();
    }
    private label(key: string): string { return text(this.root, `lab.${key}`) }
    private reading(parent: Node, name: string, value: Signal | null): void {
        const cell = add(parent, "div", "", "tf-reading"); add(cell, "small", name);
        if (value instanceof Shape) {
            const canvas = add(cell, "canvas"); canvas.width = canvas.height = 128;
            drawShape(value, canvas.getContext("2d")!, 128);
            canvas.title = value.key;
            canvas.onclick = () => this.root.hud.signals.viewShapeDetailsRequested.dispatch(toDefinition(value));
        } else add(cell, "b", value === null ? this.label("empty") : value ? "1" : "0");
    }
    private list(): void {
        const state = progress(this.root), system = lab(this.root);
        add(this.panel, "h3", `${this.label("title")} · ${state.solvedCount}/${CHALLENGES.length}`);
        button(this.panel, this.label("close"), () => this.toggle());
        add(this.panel, "p", this.label("intro"));
        if (system.active || this.root.camera.center.x > 700000 * 32) button(this.panel, this.label("home"), () => { this.listing = false; system.leave() });
        for (const [i, task] of CHALLENGES.entries()) {
            const row = add(this.panel, "section"), done = state.hasSolved(task.id);
            add(row, "strong", `${done ? "✓" : i + 1} · ${this.label(task.id)}`);
            const missing = task.needs.filter(id => !state.hasSolved(id));
            if (task.deliveries > state.trialDeliveries) add(row, "small", `${this.label("orders")} ${state.trialDeliveries}/${task.deliveries}`);
            if (missing.length) add(row, "small", `${this.label("needs")} · ${missing.map(id => this.label(id)).join(" / ")}`);
            add(row, "small", `${this.label("reward")} · ${task.rewards.map(id => buildingName(this.root, BUILDING_BY_ID.get(id)!)).join(" / ")}`);
            for (const mode of ["shapes", "bits"] as const) {
                if (!task[mode]) continue;
                button(row, this.label(mode), () => {
                    system.visit(task, mode); this.listing = false; this.rendered = "";
                }).disabled = !state.canAttempt(task);
            }
        }
    }
    update(): void {
        const system = lab(this.root), a = system.active, state = progress(this.root);
        this.panel.hidden = state.latestLetter < TRIAL_INDEX || (!this.listing && !a) || this.root.hud.hasBlockingOverlayOpen();
        if (this.panel.hidden) return;
        const key = this.listing ? `list/${state.trialDeliveries}/${state.solvedCount}` : `${a!.room.x}/${a!.index}/${a!.status}`;
        if (key === this.rendered) return;
        if (this.listing || !this.rendered || this.rendered.startsWith("list/")) this.panel.scrollTop = 0;
        this.rendered = key; this.panel.replaceChildren();
        if (this.listing) {
            this.list();
            button(this.panel, this.label("close"), () => this.toggle());
            return;
        }
        if (!a) return;
        const { task, mode, samples } = a.room, sample = samples[a.index]!;
        add(this.panel, "h3", `${this.label(task.id)} · ${this.label(mode)}`);
        add(this.panel, "p", this.label(`${task.id}.${mode}`)); add(this.panel, "small", this.label("wiring"));
        const inputs = add(this.panel, "div", "", "tf-readings");
        sample.inputs.forEach((value, i) => this.reading(inputs, String.fromCharCode(65 + i), value));
        const outputs = add(this.panel, "div", "", "tf-readings");
        this.reading(outputs, this.label("expected"), sample.expected);
        if (a.status === "failed" || a.status === "passed") {
            const type = a.actual?.getItemType();
            if (type === "color") add(outputs, "b", `${this.label("actual")} · ${a.actual.color}`);
            else this.reading(outputs, this.label("actual"), type === "boolean" ? !!a.actual.value : itemShape(a.actual));
        }
        add(this.panel, "p", `${this.label(a.status)} · ${a.index + 1}/${samples.length}`, a.status);
        button(this.panel, this.label(a.status === "running" ? "stop" : "start"), () => system.start()).className = "tf-check";
        button(this.panel, this.label("center"), () => system.center());
        button(this.panel, this.label("list"), () => this.toggle());
        button(this.panel, this.label("home"), () => system.leave());
    }
}
export function installLabHUD(mod: Engine): void {
    mod.modInterface.registerCss(css);
    mod.signals.hudInitializer.add((root: Engine) => {
        if (root.gameMode instanceof game.RegularGameMode) root.hud.parts.twelvefoldLab = new LabHUD(root);
    });
}
