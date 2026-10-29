import { game, patch, type Engine } from "./api.ts";
import { BUILDING_BY_ID, CATEGORIES, CLASSIC_GROUPS, SHARED_TOOLS, catalogEntry, toolbarEntry, isCircuitRelated, type BuildingEntry, type BuildingCategory, type ToolbarGroup } from "./catalog.ts";
import { toolbarArtwork, hasVariantIcon } from "./artwork.ts";
import { progress } from "./state.ts";
import { buildingName, buildingDescription, text } from "../i18n/index.ts";
import { CIRCUIT_BADGE_URI } from "./circuit-badge.ts";

import type { ToolbarMode } from "./settings.ts";
export const TOOLBAR_CSS = `
.twelvefold-toolbar{z-index:330;pointer-events:auto}
 .twelvefold-toolbar[hidden],.twelvefold-subtoolbar[hidden]{display:none}
 .twelvefold-toolbar .twelvefold-subtoolbar{position:absolute;bottom:calc(52px * var(--ui-scale));transform:translateX(-50%);grid-auto-flow:row;max-width:94vw;max-height:50vh;overflow-y:auto}
 .twelvefold-tool{position:relative;appearance:none;border:0;padding:0;background:transparent;color:inherit;font:inherit}
 .twelvefold-tool .tf-circuit-badge{position:absolute;top:calc(1px * var(--ui-scale));left:calc(1px * var(--ui-scale));width:calc(13px * var(--ui-scale));height:calc(13px * var(--ui-scale));background:url("${CIRCUIT_BADGE_URI}") center/contain no-repeat;pointer-events:none}
 .twelvefold-tool img{width:70%;height:70%;object-fit:contain;pointer-events:none}
 .twelvefold-tool .tf-variant{pointer-events:none}
body.twelvefold-catalog:not([data-twelvefold-toolbar=classic]) #ingame_HUD_PlacerVariants{display:none!important}
body[data-twelvefold-toolbar=classic] #ingame_HUD_PlacerVariants{max-height:calc(100vh - 290px * var(--ui-scale));overflow-y:auto;pointer-events:auto;max-width:calc(290px * var(--ui-scale))}
body[data-twelvefold-toolbar=classic] #ingame_HUD_PlacerVariants .variants{grid-template-columns:repeat(2,minmax(0,1fr));align-self:stretch}
body[data-twelvefold-toolbar=classic] #ingame_HUD_PlacerVariants .variant{grid-row:auto;appearance:none;border:0;font:inherit;text-align:left}
body[data-twelvefold-toolbar=classic] #ingame_HUD_PlacerVariants .variant .iconWrap{flex-shrink:0;pointer-events:none}
body[data-twelvefold-toolbar=classic] #ingame_HUD_PlacerVariants .variant .label{display:block;max-width:calc(85px * var(--ui-scale));overflow-wrap:anywhere;pointer-events:none}
`;
const keyId = (digit: number): string => `twelvefold_category_${digit}`;
function metaFor(entry: BuildingEntry): Engine {
    const meta = game.gMetaBuildingRegistry.findById(entry.metaId);
    if (!meta) throw new Error(`Missing catalog registration: ${entry.id}`);
    return meta;
}
/** 两种快捷栏共用建筑选择与解锁；右侧变体复用原版放置 HUD 的容器和样式。 */
export class TwelvefoldToolbar extends game.BaseHUDPart {
    private element!: HTMLElement;
    private categories!: HTMLElement;
    private sub!: HTMLElement;
    private active: string | null = null;
    private last = new Map<string, string>();
    private layout = "";
    private buttons = new Map<string, HTMLButtonElement>();
    private categoryButtons = new Map<string, HTMLButtonElement>();
    constructor(root: Engine, private mod: Engine) { super(root) }
    get mode(): ToolbarMode { return this.mod.settings.toolbarMode }
    createElements(parent: DocumentFragment): void {
        document.body.classList.add("twelvefold-catalog");
        document.body.dataset.twelvefoldToolbar = this.mode;
        this.element = document.createElement("nav"); this.element.className = "twelvefold-toolbar ingame_buildingsToolbar visible"; parent.appendChild(this.element);
        this.categories = document.createElement("div"); this.categories.className = "twelvefold-categories buildings"; this.element.appendChild(this.categories);
        this.sub = document.createElement("div"); this.sub.className = "twelvefold-subtoolbar buildings"; this.element.appendChild(this.sub); this.sub.hidden = true;
        for (const name of ["mousedown", "mouseup", "contextmenu", "wheel"]) this.element.addEventListener(name, event => {
            event.stopPropagation();
            if (name === "contextmenu") { event.preventDefault(); this.cancel() }
        });
    }
    initialize(): void {
        this.root.keyMapper.getBinding(game.KEYMAPPINGS.general.back).addToTop(() => this.cancel());
        this.root.keyMapper.getBinding(game.KEYMAPPINGS.placement.cycleBuildings).addToTop(() => this.nextCategory());
        this.root.camera.downPreHandler.addToTop((_position: Engine, button: Engine) => button === game.enumMouseButton.right ? this.cancel() : undefined);
        for (const id of SHARED_TOOLS) {
            const entry = BUILDING_BY_ID.get(id)!;
            this.root.keyMapper.getBinding(game.KEYMAPPINGS.buildings[entry.metaId]).addToTop(() => {
                if (this.mode !== "classic" || this.blocked()) return;
                if (this.available([id]).length) this.chooseClassic(entry);
                return game.STOP_PROPAGATION;
            });
        }
    }
    private blocked(): boolean { return this.root.hud.hasBlockingOverlayOpen() || this.root.camera.getIsMapOverlayActive() }
    private available(ids: readonly string[]): BuildingEntry[] {
        const state = progress(this.root);
        return ids.map(id => BUILDING_BY_ID.get(id)!).filter(entry => {
            const meta = metaFor(entry);
            // 沙盒模式+通过游戏的排除规则开放原版生成器；无需依赖模组加载顺序。
            return state.isBuildingUnlocked(entry.id, this.root.hubGoals.upgradeLevels) && meta.getIsUnlocked(this.root) && !this.root.gameMode.isBuildingExcluded(meta.constructor);
        });
    }
    private current(): BuildingEntry | undefined {
        const placer = this.root.hud.parts.buildingPlacer, meta = placer.currentMetaBuilding?.get();
        return meta ? catalogEntry(meta.getId(), placer.currentVariant.get()) : undefined;
    }
    private classicGroups(): readonly ToolbarGroup[] { return CLASSIC_GROUPS[this.root.currentLayer as "regular" | "wires"] }
    private classicGroup(entry: BuildingEntry): ToolbarGroup | undefined { return this.classicGroups().find(group => group.buildings.includes(toolbarEntry(entry).id)) }
    private nextCategory(): Engine {
        if (this.blocked()) return;
        if (this.mode === "classic") {
            const groups = this.classicGroups().filter(group => this.available(group.buildings).length);
            if (!groups.length) return game.STOP_PROPAGATION;
            const selected = this.current(), index = groups.findIndex(group => selected && group === this.classicGroup(selected));
            this.select(this.available(groups[(index + 1) % groups.length]!.buildings)[0]!);
            return game.STOP_PROPAGATION;
        }
        const categories = CATEGORIES.filter(category => this.available(category.buildings).length);
        if (!categories.length) return;
        const index = categories.findIndex(category => category.id === (this.current()?.category ?? this.active));
        return this.chooseDigit(categories[(index + 1) % categories.length]!.digit);
    }
    chooseDigit(digit: number): Engine {
        if (this.blocked()) return;
        if (this.mode === "classic") {
            const group = this.classicGroups().find(group => group.digit === digit), entry = group && this.available(group.buildings)[0];
            if (entry) this.chooseClassic(entry);
            return game.STOP_PROPAGATION;
        }
        const category = CATEGORIES.find(category => category.digit === digit);
        if (!category || !this.available(category.buildings).length) return game.STOP_PROPAGATION;
        if (this.active === category.id && this.current()?.category === category.id) return this.cycle();
        this.active = category.id;
        const entries = this.available(category.buildings), remembered = BUILDING_BY_ID.get(this.last.get(category.id) ?? "");
        const selected = remembered && entries.some(entry => entry.id === toolbarEntry(remembered).id) ? remembered : entries[0]!;
        this.select(selected); return game.STOP_PROPAGATION;
    }
    private chooseClassic(entry: BuildingEntry): void {
        // 与原版一致：再次选择同一建筑取消放置，不改选另一个变体。
        if (this.current()?.id === entry.id) this.cancel(); else this.select(entry);
    }
    cycle(): Engine {
        if (this.blocked()) return;
        const current = this.current();
        if (this.mode === "classic") {
            if (!current) return game.STOP_PROPAGATION;
            const group = this.classicGroup(current), entries = this.available(group?.buildings ?? [toolbarEntry(current).id]);
            if (!entries.length) return game.STOP_PROPAGATION;
            const index = entries.findIndex(entry => entry.id === toolbarEntry(current).id);
            const step = this.root.keyMapper.getBinding(game.KEYMAPPINGS.placement.rotateInverseModifier).pressed ? -1 : 1;
            this.select(entries[(index + step + entries.length) % entries.length]!);
            return game.STOP_PROPAGATION;
        }
        const category = CATEGORIES.find(category => category.id === (current?.category ?? this.active));
        if (!category) return;
        const entries = this.available(category.buildings); if (!entries.length) return;
        const index = entries.findIndex(entry => entry.id === (current && toolbarEntry(current).id));
        this.active = category.id; this.select(entries[(index + 1) % entries.length]!); return game.STOP_PROPAGATION;
    }
    select(entry: BuildingEntry): void {
        const placer = this.root.hud.parts.buildingPlacer, meta = metaFor(entry);
        const variant = entry.id === "miner" ? "chainable" : entry.variant;
        const layer = meta.getLayer();
        if (!(entry.placementLayers?.includes(this.root.currentLayer) ?? this.root.currentLayer === layer)) {
            this.root.currentLayer = layer;
            this.root.signals.editModeChanged.dispatch(layer);
        }
        placer.preferredVariants[entry.metaId] = variant;
        this.active = entry.category; this.last.set(entry.category, entry.id);
        this.root.hud.signals.buildingSelectedForPlacement.dispatch(meta);
        // 原版 TrackedState 在 meta 相同时不通知；同一 meta 的隧道/平衡器仍须显式切换 variant。
        if (placer.currentVariant.get() !== variant) { placer.currentVariant.set(variant); placer.onSelectedMetaBuildingChanged(meta) }
        this.layout = "";
    }
    cancel(): Engine {
        const placer = this.root.hud.parts.buildingPlacer;
        if (!this.active && !placer.currentMetaBuilding?.get()) return;
        if (this.root.hud.hasBlockingOverlayOpen()) return;
        placer.abortPlacement(); this.active = null; this.sub.hidden = true; this.layout = ""; return game.STOP_PROPAGATION;
    }
    private keyLabel(digit: number): string { return this.root.keyMapper.getBindingById(keyId(digit)).getKeyCodeString() }
    private sharedKey(entry: BuildingEntry): string { return this.root.keyMapper.getBinding(game.KEYMAPPINGS.buildings[entry.metaId]).getKeyCodeString() }
    /** 放置说明和菜单使用同一个当前模式键位，避免提示已被接管的原版数字键。 */
    placementKey(entry: BuildingEntry): string {
        if (this.mode === "categorized") return this.keyLabel(CATEGORIES.find(category => category.id === entry.category)!.digit);
        const group = this.classicGroup(entry);
        return group ? this.keyLabel(group.digit) : this.sharedKey(entry);
    }
    private button(parent: HTMLElement, entry: BuildingEntry, label: string, handler: () => void, category?: BuildingCategory): HTMLButtonElement {
        const button = document.createElement("button"); button.type = "button"; button.className = "twelvefold-tool building unlocked"; button.title = label; button.setAttribute("aria-label", label);
        const icon = document.createElement("span"); icon.className = "icon"; button.appendChild(icon);
        if (category?.icon) {
            button.dataset.icon = `building_icons/${category.icon}.png`;
        } else if (entry.kind === "native" && !hasVariantIcon(entry)) {
            button.dataset.icon = `building_icons/${entry.metaId}.png`;
        } else {
            const image = document.createElement("img"); image.src = toolbarArtwork(entry); image.alt = ""; icon.appendChild(image);
        }
        if (isCircuitRelated(entry)) {
            const badge = document.createElement("span"); badge.className = "tf-circuit-badge"; badge.setAttribute("aria-hidden", "true"); button.appendChild(badge);
        }
        const variantLabel = parent === this.categories ? "" : entry.id === "wire" ? "I" : ["tunnel2", "wireSecond"].includes(entry.id) ? "II" : entry.machine?.operation === "rotate" ? `${Math.abs(entry.machine.steps ?? 1) * 30}°` : "";
        if (variantLabel) {
            const badge = document.createElement("span"); badge.className = "keybinding tf-variant"; badge.textContent = variantLabel; button.appendChild(badge);
        }
        button.onclick = handler; parent.appendChild(button); return button;
    }
    /** 原版右侧按相关变体／共用工具分区，单项也显示；建筑预览沿用原版机身。 */
    renderVariants(): void {
        const placer = this.root.hud.parts.buildingPlacer, container: HTMLElement | undefined = placer.variantsElement;
        if (!container) return;
        container.replaceChildren();
        if (this.mode !== "classic") return;
        const selected = this.current(); if (!selected) return;
        const group = this.classicGroup(selected), entries = this.available(group?.buildings ?? [toolbarEntry(selected).id]);
        const sections = [["toolbar.related", entries], ["toolbar.shared", this.available(SHARED_TOOLS).filter(entry => !entries.some(item => item.id === entry.id))]] as const;
        for (const [key, items] of sections) {
            if (!items.length) continue;
            const title = document.createElement("div"); title.className = "explanation"; title.textContent = text(this.root, key); container.appendChild(title);
            const list = document.createElement("div"); list.className = "variants"; container.appendChild(list);
            for (const canonical of items) {
                const entry = canonical.id === toolbarEntry(selected).id ? selected : canonical;
                const button = document.createElement("button"); button.type = "button"; button.className = "variant"; button.classList.toggle("active", entry.id === selected.id);
                button.title = `${buildingName(this.root, entry)} — ${buildingDescription(this.root, entry)}`;
                const label = document.createElement("span"); label.className = "label";
                const hint = (SHARED_TOOLS as readonly string[]).includes(entry.id) ? this.sharedKey(entry) : this.root.keyMapper.getBindingById("twelvefold_cycle").getKeyCodeString();
                label.textContent = `${buildingName(this.root, entry)} [${hint}]`;
                if (entry.machine?.operation === "rotate") label.textContent += ` ${Math.abs(entry.machine.steps!) * 30}°`;
                button.appendChild(label);
                const meta = metaFor(entry), size = meta.getDimensions(entry.variant), icon = document.createElement("span"); icon.className = "iconWrap";
                icon.dataset.tileW = String(size.x); icon.dataset.tileH = String(size.y);
                icon.innerHTML = meta.getPreviewSprite(0, entry.variant).getAsHTML(64 * size.x, 64 * size.y); button.appendChild(icon);
                button.onclick = () => this.select(entry);
                for (const event of ["mousedown", "mouseup", "contextmenu"]) button.addEventListener(event, e => { e.stopPropagation(); if (event === "contextmenu") e.preventDefault() });
                list.appendChild(button);
            }
        }
        const stop = (event: Event): void => { event.stopPropagation(); if (event.type === "contextmenu") event.preventDefault() };
        container.onmousedown = stop; container.onmouseup = stop; container.onwheel = stop; container.oncontextmenu = stop;
    }
    update(): void {
        this.element.hidden = this.root.camera.getIsMapOverlayActive();
        document.body.dataset.twelvefoldToolbar = this.mode;
        const selected = this.current(), canonical = selected && toolbarEntry(selected);
        if (selected) { this.active = selected.category; this.last.set(selected.category, selected.id) }
        else this.active = null;
        const byCategory = new Map(CATEGORIES.map(category => [category.id, this.available(category.buildings)]));
        const categories = CATEGORIES.filter(category => byCategory.get(category.id)!.length);
        const groups = this.classicGroups().filter(group => this.available(group.buildings).length);
        const shared = this.available(SHARED_TOOLS);
        const layout = `${this.mode}|${this.root.currentLayer}|${selected?.id}|${categories.map(category => `${category.id}:${byCategory.get(category.id)!.map(entry => entry.id).join(",")}`).join(";")}|${shared.map(entry => entry.id).join(",")}`;
        if (layout !== this.layout) {
            this.layout = layout; this.categories.replaceChildren(); this.sub.replaceChildren(); this.buttons.clear(); this.categoryButtons.clear();
            if (this.mode === "classic") {
                for (const group of groups) {
                    const entry = this.available(group.buildings)[0]!, key = this.keyLabel(group.digit);
                    const button = this.button(this.categories, entry, `${buildingName(this.root, entry)} [${key}]`, () => this.chooseDigit(group.digit));
                    const code = document.createElement("code"); code.className = "keybinding"; code.textContent = key; button.appendChild(code);
                    this.categoryButtons.set(entry.id, button);
                }
                this.sub.hidden = true;
            } else {
                for (const category of categories) {
                    const entries = byCategory.get(category.id)!, entry = entries[0]!;
                    const label = text(this.root, `toolbar.${category.id}`);
                    const button = this.button(this.categories, entry, `${label} [${this.keyLabel(category.digit)}]`, () => this.chooseDigit(category.digit), category);
                    const key = document.createElement("code"); key.className = "keybinding"; key.textContent = this.keyLabel(category.digit); button.appendChild(key); this.categoryButtons.set(category.id, button);
                }
                const category = categories.find(category => category.id === this.active), entries = category ? byCategory.get(category.id)! : [];
                this.sub.hidden = entries.length === 0;
                this.sub.style.gridTemplateColumns = `repeat(${Math.min(6, entries.length)},calc(40px * var(--ui-scale)))`;
                if (category) for (const canonical of entries) {
                    const entry = selected && canonical.id === toolbarEntry(selected).id ? selected : canonical;
                    this.buttons.set(canonical.id, this.button(this.sub, entry, `${buildingName(this.root, entry)} [${this.keyLabel(category.digit)} / ${this.root.keyMapper.getBindingById("twelvefold_cycle").getKeyCodeString()}] — ${buildingDescription(this.root, entry)}`, () => this.select(entry)));
                }
            }
            this.renderVariants();
        }
        if (this.mode === "classic") {
            const currentGroup = selected && this.classicGroup(selected);
            for (const group of groups) this.categoryButtons.get(this.available(group.buildings)[0]!.id)!.classList.toggle("selected", group === currentGroup);
        } else {
            for (const category of categories) this.categoryButtons.get(category.id)!.classList.toggle("selected", category.id === selected?.category);
            for (const [id, button] of this.buttons) button.classList.toggle("selected", canonical?.id === id);
            if (!this.sub.hidden) {
                const bounds = this.categoryButtons.get(this.active!)!.getBoundingClientRect(), half = this.sub.offsetWidth / 2;
                const toolbar = this.element.getBoundingClientRect();
                this.sub.style.left = `${Math.max(half + 8, Math.min(window.innerWidth - half - 8, bounds.left + bounds.width / 2)) - toolbar.left}px`;
            }
        }
    }
    cleanup(): void { this.element.remove(); document.body.classList.remove("twelvefold-catalog"); delete document.body.dataset.twelvefoldToolbar }
}
export function installToolbar(mod: Engine): void {
    mod.modInterface.registerCss(TOOLBAR_CSS);
    for (let digit = 0; digit <= 9; digit++) mod.modInterface.registerIngameKeybinding({ id: keyId(digit), keyCode: 48 + digit, translation: `Twelvefold ${digit}`, handler: (root: Engine) => root.hud.parts.buildingsToolbar instanceof TwelvefoldToolbar ? root.hud.parts.buildingsToolbar.chooseDigit(digit) : undefined });
    mod.modInterface.registerIngameKeybinding({ id: "twelvefold_cycle", keyCode: 84, translation: text(null, "toolbar.cycle"), handler: (root: Engine) => root.hud.parts.buildingsToolbar instanceof TwelvefoldToolbar ? root.hud.parts.buildingsToolbar.cycle() : undefined });
    mod.signals.gameStarted.add((root: Engine) => {
        const bindings = root.keyMapper.keybindings, own = Object.fromEntries(Object.entries(bindings).filter(([id]) => id.startsWith("twelvefold_")));
        root.keyMapper.keybindings = { ...own, ...bindings };
    });
    mod.signals.hudInitializer.add((root: Engine) => {
        if (!(root.gameMode instanceof game.RegularGameMode)) return;
        root.hud.parts.buildingsToolbar = new TwelvefoldToolbar(root, mod);
        delete root.hud.parts.wiresToolbar;
    });
    patch(mod, game.HUDBuildingPlacerLogic, "cycleVariants", function (original, args) {
        return this.root.hud.parts.buildingsToolbar instanceof TwelvefoldToolbar ? this.root.hud.parts.buildingsToolbar.cycle() : original(...args);
    });
    patch(mod, game.HUDBuildingPlacer, "rerenderVariants", function (original, args) {
        const toolbar = this.root.hud.parts.buildingsToolbar;
        if (!(toolbar instanceof TwelvefoldToolbar)) return original(...args);
        this.cleanupVariantClickDetectors(); this.rerenderInfoDialog(); toolbar.renderVariants();
    });
    patch(mod, game.HUDBuildingPlacer, "rerenderInfoDialog", function (original, args) {
        const result = original(...args), toolbar = this.root.hud.parts.buildingsToolbar, meta = this.currentMetaBuilding.get();
        const entry = meta && catalogEntry(meta.getId(), this.currentVariant.get());
        if (entry && toolbar instanceof TwelvefoldToolbar) {
            const label = this.buildingInfoElements.hotkey; label.replaceChildren();
            const key = document.createElement("code"); key.className = "keybinding"; key.textContent = toolbar.placementKey(entry); label.appendChild(key);
        }
        return result;
    });
}
