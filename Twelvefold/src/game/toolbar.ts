import { game, patch, type Engine } from "./api.ts";
import { BUILDING_BY_ID, CLASSIC_GROUPS, SHARED_TOOLS, catalogEntry, isCircuitRelated, mirrorChangesPorts, type BuildingEntry, type ToolbarGroup } from "./catalog.ts";
import { toolbarArtwork, hasVariantIcon } from "./artwork.ts";
import { isBuildingUnlocked } from "./state.ts";
import { buildingName, buildingDescription, text } from "../i18n/index.ts";
import { CIRCUIT_BADGE_URI } from "./circuit-badge.ts";
import { syncPlacementPreview } from "./placement.ts";

interface ToolbarVariant { entry: BuildingEntry; mirror: number }

export const TOOLBAR_CSS = `
.twelvefold-toolbar{z-index:330;pointer-events:auto}
.twelvefold-toolbar[hidden],.twelvefold-toolbar .buildings[hidden]{display:none}
.twelvefold-tool{position:relative;appearance:none;border:0;padding:0;background:transparent;color:inherit;font:inherit}
.twelvefold-tool .tf-circuit-badge{position:absolute;top:calc(1px * var(--ui-scale));left:calc(1px * var(--ui-scale));width:calc(13px * var(--ui-scale));height:calc(13px * var(--ui-scale));background:url("${CIRCUIT_BADGE_URI}") center/contain no-repeat;pointer-events:none}
.twelvefold-tool img{width:70%;height:70%;object-fit:contain;pointer-events:none}
.twelvefold-catalog #ingame_HUD_PlacerVariants{max-height:calc(100vh - 290px * var(--ui-scale));max-width:calc(100vw - 20px * var(--ui-scale));overflow:auto;pointer-events:auto}
.twelvefold-catalog #ingame_HUD_PlacerVariants .variant{appearance:none;border:0;font:inherit}
.twelvefold-catalog #ingame_HUD_PlacerVariants .variant .iconWrap{flex-shrink:0;pointer-events:none}
`;
// 沿用已发布的快捷键编号，保留玩家自定义键位。
const keyId = (digit: number): string => `twelvefold_category_${digit}`;
const entryId = (entry: BuildingEntry): string => `${entry.id}/${entry.variant}`;
function metaFor(entry: BuildingEntry): Engine {
    const meta = game.gMetaBuildingRegistry.findById(entry.metaId);
    if (!meta) throw new Error(`Missing catalog registration: ${entry.id}`);
    return meta;
}
/** 底部两行复用原版布局；同组全部变体在右侧列出。 */
export class TwelvefoldToolbar extends game.BaseHUDPart {
    private element!: HTMLElement;
    private primary!: HTMLElement;
    private secondary!: HTMLElement;
    private layout = "";
    private groupButtons = new Map<number, HTMLButtonElement>();
    private sharedButtons = new Map<string, HTMLButtonElement>();
    constructor(root: Engine) { super(root) }
    createElements(parent: DocumentFragment): void {
        document.body.classList.add("twelvefold-catalog");
        this.element = document.createElement("nav"); this.element.className = "twelvefold-toolbar ingame_buildingsToolbar visible"; parent.appendChild(this.element);
        this.primary = document.createElement("div"); this.primary.className = "buildings"; this.element.appendChild(this.primary);
        this.secondary = document.createElement("div"); this.secondary.className = "buildings secondary"; this.element.appendChild(this.secondary);
        for (const name of ["mousedown", "mouseup", "contextmenu", "wheel"]) this.element.addEventListener(name, event => {
            event.stopPropagation();
            if (name === "contextmenu") { event.preventDefault(); this.cancel() }
        });
    }
    initialize(): void {
        this.root.keyMapper.getBinding(game.KEYMAPPINGS.general.back).addToTop(() => this.cancel());
        this.root.keyMapper.getBinding(game.KEYMAPPINGS.placement.cycleBuildings).addToTop(() => this.nextGroup());
        this.root.camera.downPreHandler.addToTop((_position: Engine, button: Engine) => button === game.enumMouseButton.right ? this.cancel() : undefined);
        for (const id of SHARED_TOOLS) {
            const entry = BUILDING_BY_ID.get(id)!;
            this.root.keyMapper.getBinding(game.KEYMAPPINGS.buildings[entry.metaId]).addToTop(() => {
                if (this.blocked()) return;
                if (this.available([id]).length) this.choose(entry);
                return game.STOP_PROPAGATION;
            });
        }
    }
    private blocked(): boolean { return this.root.hud.hasBlockingOverlayOpen() || this.root.camera.getIsMapOverlayActive() }
    private available(ids: readonly string[]): BuildingEntry[] {
        return ids.map(id => BUILDING_BY_ID.get(id)!).filter(entry => {
            const meta = metaFor(entry), variant = entry.id === "miner" ? "chainable" : entry.variant;
            return isBuildingUnlocked(this.root, entry.id) && meta.getIsUnlocked(this.root) && !this.root.gameMode.isBuildingExcluded(meta.constructor) && meta.getAvailableVariants(this.root).includes(variant);
        });
    }
    private current(): BuildingEntry | undefined {
        const placer = this.root.hud.parts.buildingPlacer, meta = placer.currentMetaBuilding?.get();
        return meta ? catalogEntry(meta.getId(), placer.currentVariant.get()) : undefined;
    }
    private currentMirror(entry: BuildingEntry): number { return mirrorChangesPorts(entry) ? this.root.hud.parts.buildingPlacer.twelvefoldMirror ?? 0 : 0 }
    private groups(): readonly ToolbarGroup[] { return CLASSIC_GROUPS[this.root.currentLayer as "regular" | "wires"] }
    private groupFor(entry: BuildingEntry): ToolbarGroup | undefined { return this.groups().find(group => group.buildings.includes(entry.id)) }
    /** 只展开同机实际使用的镜像位；独立正反转及自动邻接外观沿用原目录。 */
    private variants(current: BuildingEntry): ToolbarVariant[] {
        return this.available(this.groupFor(current)?.buildings ?? [current.id]).flatMap(entry => mirrorChangesPorts(entry) ? [{ entry, mirror: 0 }, { entry, mirror: 1 }] : [{ entry, mirror: 0 }]);
    }
    private nextGroup(): Engine {
        if (this.blocked()) return;
        const groups = this.groups().filter(group => this.available(group.buildings).length);
        if (!groups.length) return game.STOP_PROPAGATION;
        const selected = this.current(), index = groups.findIndex(group => selected && group === this.groupFor(selected));
        this.select(this.available(groups[(index + 1) % groups.length]!.buildings)[0]!);
        return game.STOP_PROPAGATION;
    }
    chooseDigit(digit: number): Engine {
        if (this.blocked()) return;
        const group = this.groups().find(group => group.digit === digit), entry = group && this.available(group.buildings)[0];
        if (entry) this.choose(entry);
        return game.STOP_PROPAGATION;
    }
    private choose(entry: BuildingEntry): void {
        const current = this.current();
        if (current && entryId(current) === entryId(entry) && this.currentMirror(current) === 0) this.cancel(); else this.select(entry);
    }
    cycle(): Engine {
        if (this.blocked()) return;
        const current = this.current();
        if (!current) return game.STOP_PROPAGATION;
        const variants = this.variants(current), mirror = this.currentMirror(current);
        if (!variants.length) return game.STOP_PROPAGATION;
        const index = variants.findIndex(option => entryId(option.entry) === entryId(current) && option.mirror === mirror);
        const step = this.root.keyMapper.getBinding(game.KEYMAPPINGS.placement.rotateInverseModifier).pressed ? -1 : 1;
        const next = variants[(index + step + variants.length) % variants.length]!;
        this.select(next.entry, next.mirror);
        return game.STOP_PROPAGATION;
    }
    select(entry: BuildingEntry, mirror = 0): void {
        const placer = this.root.hud.parts.buildingPlacer, meta = metaFor(entry);
        const variant = entry.id === "miner" ? "chainable" : entry.variant;
        placer.twelvefoldMirror = mirror;
        const layer = meta.getLayer();
        if (!(entry.placementLayers?.includes(this.root.currentLayer) ?? this.root.currentLayer === layer)) {
            this.root.currentLayer = layer;
            this.root.signals.editModeChanged.dispatch(layer);
        }
        placer.preferredVariants[entry.metaId] = variant;
        this.root.hud.signals.buildingSelectedForPlacement.dispatch(meta);
        // 相同meta的TrackedState不通知；导线与隧道仍须显式切换。
        if (placer.currentVariant.get() !== variant) { placer.currentVariant.set(variant); placer.onSelectedMetaBuildingChanged(meta) }
        syncPlacementPreview(placer);
        this.layout = "";
    }
    cancel(): Engine {
        const placer = this.root.hud.parts.buildingPlacer;
        if (!placer.currentMetaBuilding?.get() || this.root.hud.hasBlockingOverlayOpen()) return;
        placer.abortPlacement(); this.layout = ""; return game.STOP_PROPAGATION;
    }
    private keyLabel(digit: number): string { return this.root.keyMapper.getBindingById(keyId(digit)).getKeyCodeString() }
    private sharedKey(entry: BuildingEntry): string { return this.root.keyMapper.getBinding(game.KEYMAPPINGS.buildings[entry.metaId]).getKeyCodeString() }
    /** 放置说明使用实际分组键位；旧档专用节点没有新建快捷键。 */
    placementKey(entry: BuildingEntry): string {
        const group = this.groupFor(entry);
        return group ? this.keyLabel(group.digit) : (SHARED_TOOLS as readonly string[]).includes(entry.id) ? this.sharedKey(entry) : "";
    }
    private name(entry: BuildingEntry, mirror = 0): string {
        const name = entry.machine?.operation === "rotate" ? `${text(this.root, "machine.rotate")} ${entry.label}` : buildingName(this.root, entry);
        return mirror ? `${name} · ${text(this.root, "toolbar.mirrored")}` : name;
    }
    private button(parent: HTMLElement, entry: BuildingEntry, key: string, handler: () => void): HTMLButtonElement {
        const label = `${this.name(entry)} [${key}]`;
        const button = document.createElement("button"); button.type = "button"; button.className = "twelvefold-tool building unlocked"; button.title = label; button.setAttribute("aria-label", label);
        const icon = document.createElement("span"); icon.className = "icon"; button.appendChild(icon);
        if (entry.kind === "native" && !hasVariantIcon(entry)) button.dataset.icon = `building_icons/${entry.metaId}.png`;
        else {
            const image = document.createElement("img"); image.src = toolbarArtwork(entry); image.alt = ""; icon.appendChild(image);
        }
        if (isCircuitRelated(entry)) {
            const badge = document.createElement("span"); badge.className = "tf-circuit-badge"; badge.setAttribute("aria-hidden", "true"); button.appendChild(badge);
        }
        const code = document.createElement("code"); code.className = "keybinding"; code.textContent = key; button.appendChild(code);
        button.onclick = handler; parent.appendChild(button); return button;
    }
    renderVariants(): void {
        const placer = this.root.hud.parts.buildingPlacer, container: HTMLElement | undefined = placer.variantsElement;
        if (!container) return;
        container.replaceChildren();
        const selected = this.current(); if (!selected) return;
        const variants = this.variants(selected), selectedMirror = this.currentMirror(selected);
        if (variants.length < 2) return;
        const title = document.createElement("div"); title.className = "explanation";
        const hint = document.createElement("code"); hint.className = "keybinding"; hint.textContent = this.root.keyMapper.getBindingById("twelvefold_cycle").getKeyCodeString();
        title.innerHTML = game.T.ingame.buildingPlacement.cycleBuildingVariants.replace("<key>", hint.outerHTML); container.appendChild(title);
        const list = document.createElement("div"); list.className = "variants"; container.appendChild(list);
        for (const { entry, mirror } of variants) {
            const button = document.createElement("button"); button.type = "button"; button.className = "variant";
            button.classList.toggle("active", entryId(entry) === entryId(selected) && mirror === selectedMirror);
            const name = this.name(entry, mirror);
            button.title = `${name} — ${buildingDescription(this.root, entry)}`; button.setAttribute("aria-label", name);
            const label = document.createElement("span"); label.className = "label"; label.textContent = name; button.appendChild(label);
            const meta = metaFor(entry), size = meta.getDimensions(entry.variant), icon = document.createElement("span"); icon.className = "iconWrap";
            icon.dataset.tileW = String(size.x); icon.dataset.tileH = String(size.y);
            icon.innerHTML = meta.getPreviewSprite(mirror, entry.variant).getAsHTML(64 * size.x, 64 * size.y); button.appendChild(icon);
            button.onclick = () => this.select(entry, mirror);
            for (const event of ["mousedown", "mouseup", "contextmenu"]) button.addEventListener(event, e => { e.stopPropagation(); if (event === "contextmenu") e.preventDefault() });
            list.appendChild(button);
        }
        const stop = (event: Event): void => { event.stopPropagation(); if (event.type === "contextmenu") event.preventDefault() };
        container.onmousedown = stop; container.onmouseup = stop; container.onwheel = stop; container.oncontextmenu = stop;
    }
    update(): void {
        this.element.hidden = this.root.camera.getIsMapOverlayActive();
        const selected = this.current(), groups = this.groups().map(group => ({ group, entries: this.available(group.buildings) })).filter(({ entries }) => entries.length);
        const shared = this.available(SHARED_TOOLS);
        const layout = `${this.root.currentLayer}|${selected ? `${entryId(selected)}/${this.currentMirror(selected)}` : ""}|${groups.map(({ group, entries }) => `${group.digit}:${entries.map(entryId).join(",")}`).join(";")}|${shared.map(entryId).join(",")}`;
        if (layout !== this.layout) {
            this.layout = layout; this.primary.replaceChildren(); this.secondary.replaceChildren(); this.groupButtons.clear(); this.sharedButtons.clear();
            for (const { group, entries } of groups) {
                this.groupButtons.set(group.digit, this.button(this.primary, entries[0]!, this.keyLabel(group.digit), () => this.chooseDigit(group.digit)));
            }
            for (const entry of shared) this.sharedButtons.set(entry.id, this.button(this.secondary, entry, this.sharedKey(entry), () => this.choose(entry)));
            this.primary.hidden = !groups.length; this.secondary.hidden = !shared.length;
            this.renderVariants();
        }
        const currentGroup = selected && this.groupFor(selected);
        for (const [digit, button] of this.groupButtons) button.classList.toggle("selected", digit === currentGroup?.digit);
        for (const [id, button] of this.sharedButtons) button.classList.toggle("selected", selected?.id === id);
    }
    cleanup(): void { this.element.remove(); document.body.classList.remove("twelvefold-catalog") }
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
        root.hud.parts.buildingsToolbar = new TwelvefoldToolbar(root);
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
