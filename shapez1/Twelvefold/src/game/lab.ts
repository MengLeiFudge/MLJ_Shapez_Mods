import { CHALLENGES, type Challenge, type Sample, type Signal } from "../domain/challenges.ts";
import { boolItem, game, inputPin, patch, vector, type Engine } from "./api.ts";
import { BUILDING_BY_ID, catalogEntry } from "./catalog.ts";
import { progress, refreshGoal } from "./state.ts";
import { shapeItem } from "./shapes.ts";
import { showWorkshopLetter } from "./rewards.ts";
import { buildingName, text } from "../i18n/index.ts";

const FIRST_X = 720000, STRIDE = 64, SAVE_KEY = "mlj-twelvefold-lab";
const HALF_WIDTH = 16, HALF_HEIGHT = 7;
type Mode = "bits" | "shapes";
interface Room { task: Challenge; mode: Mode; x: number; y: number; samples: Sample[] }
interface Attempt { room: Room; sources: Engine[]; output: Engine; index: number; status: "ready" | "running" | "failed" | "passed" | "changed" | "invalid"; actual?: Engine }
const roomKey = (task: Challenge, mode: Mode): string => `${task.id}-${mode}`;
const sourceX = (room: Room, i: number): number => room.x + 4 * i - 2 * (room.samples[0]!.inputs.length - 1);
const inside = (room: Room, x: number, y: number): boolean => Math.abs(x - room.x) <= HALF_WIDTH && Math.abs(y - room.y) <= HALF_HEIGHT;
const item = (root: Engine, value: Signal): Engine => typeof value === "boolean" ? boolItem(value) : shapeItem(root, value);
export const lab = (root: Engine): LabSystem => root.systemMgr.systems.twelvefoldLab;

/** 原版导线每拍先汇总上拍的门输出。按实际输入依赖计算等待时间，拒绝反馈环和跨区输入。 */
function settlingTicks(attempt: Attempt): number {
    const depths = new Map<Engine, number>();
    function depth(entity: Engine): number {
        if (depths.has(entity)) return depths.get(entity)!;
        const { origin } = entity.components.StaticMapEntity;
        if (!inside(attempt.room, origin.x, origin.y) && !attempt.sources.includes(entity) && entity !== attempt.output) return Infinity;
        depths.set(entity, Infinity);
        let ticks = 1;
        for (const pin of entity.components.WiredPins.slots) {
            if (pin.type !== game.enumPinSlotType.logicalAcceptor) continue;
            for (const provider of pin.linkedNetwork?.providers ?? []) ticks = Math.max(ticks, 1 + depth(provider.entity));
        }
        depths.set(entity, ticks);
        return ticks;
    }
    return depth(attempt.output) + 1;
}

export class LabSystem extends game.GameSystem {
    private rooms = new Map<string, Room>();
    private home?: { center: Engine; zoom: number; layer: string };
    private installing = false;
    private ticks = 0;
    private delay = 0;
    private constants = new Map<Engine, Engine>();
    active?: Attempt;
    constructor(root: Engine) {
        super(root);
        const changed = (entity: Engine): void => {
            const current = this.active, tile = entity.components.StaticMapEntity?.origin;
            if (current && tile && inside(current.room, tile.x, tile.y) && ((current.status === "running" && this.delay > 0) || current.status === "passed")) current.status = "changed";
        };
        root.signals.entityAdded.add(changed);
        root.signals.entityDestroyed.add(changed);
        root.signals.entityChanged.add(changed);
        root.signals.prePlacementCheck.add((entity: Engine, offset: Engine) => {
            if (this.installing || !this.rooms.size) return;
            const map = entity.components.StaticMapEntity, bounds = map.getTileSpaceBounds();
            const x = bounds.x + (offset?.x ?? 0), y = bounds.y + (offset?.y ?? 0);
            if (x + bounds.w < FIRST_X - HALF_WIDTH - 2) return;
            for (const room of this.rooms.values()) {
                if (x > room.x + HALF_WIDTH + 2 || x + bounds.w <= room.x - HALF_WIDTH - 2 || y > room.y + HALF_HEIGHT + 2 || y + bounds.h <= room.y - HALF_HEIGHT - 2) continue;
                const entry = catalogEntry(map.getMetaBuilding().getId(), map.getVariant());
                if (!entry || !inside(room, x, y) || !inside(room, x + bounds.w - 1, y + bounds.h - 1) ||
                    (entry.layer !== "wires" && entry.id !== "nativeDisplay") || entry.id === "target1" || entry.id === "target2") return game.STOP_PROPAGATION;
            }
        });
    }
    serialize(): object[] {
        return [...this.rooms.values()].map(room => ({ id: room.task.id, mode: room.mode, y: room.y,
            ...(this.active?.room === room ? { sample: this.active.index } : {}) }));
    }
    restore(data: unknown): void {
        if (!Array.isArray(data)) return;
        for (const row of data) {
            const task = CHALLENGES.find(value => value.id === row?.id);
            if (!task || (row.mode !== "bits" && row.mode !== "shapes") || !Number.isSafeInteger(row.y) || row.y < 0 || row.y % STRIDE) continue;
            const samples = row.mode === "bits" ? task.bits : task.shapes;
            if (!samples) continue;
            const room = { task, mode: row.mode, x: this.column(task, row.mode), y: row.y, samples };
            this.rooms.set(roomKey(task, row.mode), room);
            // 读档只接回已存在的端口，验收一律等玩家再次手动启动。
            if (!Number.isInteger(row.sample) || !samples[row.sample] || !progress(this.root).canAttempt(task)) continue;
            const sources = samples[0]!.inputs.map((_, i) => this.root.map.getLayerContentXY(sourceX(room, i), room.y + HALF_HEIGHT + 1, "wires"));
            const output = this.root.map.getLayerContentXY(room.x, room.y - HALF_HEIGHT - 1, "regular");
            if (output?.components.Display && sources.every(source => source?.components.ConstantSignal)) {
                this.active = { room, sources, output, index: row.sample, status: "ready" };
                this.applySample(this.active);
            }
        }
    }
    private column(task: Challenge, mode: Mode): number { return FIRST_X + STRIDE * (CHALLENGES.indexOf(task) * 2 + Number(mode === "shapes")) }
    protectedPort(entity: Engine): boolean {
        const tile = entity?.components.StaticMapEntity?.origin;
        if (!tile || tile.x < FIRST_X - HALF_WIDTH) return false;
        for (const room of this.rooms.values()) {
            if (tile.y === room.y - HALF_HEIGHT - 1 && tile.x === room.x && entity.components.Display) return true;
            if (tile.y === room.y + HALF_HEIGHT + 1 && entity.components.ConstantSignal && room.samples[0]!.inputs.some((_, i) => sourceX(room, i) === tile.x)) return true;
        }
        return false;
    }
    private occupied(room: Room): boolean {
        for (let x = room.x - HALF_WIDTH - 2; x <= room.x + HALF_WIDTH + 2; x++)
            for (let y = room.y - HALF_HEIGHT - 2; y <= room.y + HALF_HEIGHT + 2; y++)
                if (this.root.map.getLayersContentsMultipleXY(x, y).length) return true;
        return false;
    }
    private terminal(x: number, y: number, output: boolean): Engine {
        const origin = vector(x, y), layer = output ? "regular" : "wires";
        const existing = this.root.map.getTileContent(origin, layer);
        if (existing) return existing.components[output ? "Display" : "ConstantSignal"] ? existing : null;
        const building = game.gMetaBuildingRegistry.findById(output ? "display" : "constant_signal");
        return this.root.logic.tryPlaceBuilding({ origin, rotation: 0, originalRotation: 0, rotationVariant: 0, variant: "default", building });
    }
    visit(task: Challenge, mode: Mode): void {
        const root = this.root, samples = task[mode];
        if (!samples || !progress(root).canAttempt(task)) return;
        const key = roomKey(task, mode);
        let room = this.rooms.get(key);
        if (!room) {
            room = { task, mode, samples, x: this.column(task, mode), y: 0 };
            // 旧地图先查整块空地，保留已有设施，实际选址随存档保存。
            while (this.occupied(room)) room.y += STRIDE;
            this.rooms.set(key, room);
        }
        this.installing = true;
        try {
            const sources = samples[0]!.inputs.map((_, i) => this.terminal(sourceX(room, i), room.y + HALF_HEIGHT + 1, false));
            const output = this.terminal(room.x, room.y - HALF_HEIGHT - 1, true);
            if (!output || sources.some(source => !source)) {
                root.hud.parts.dialogs.showInfo(text(root, "lab.title"), text(root, "lab.portError")); return;
            }
            this.constants.clear();
            if (!this.home && !this.active) this.home = { center: root.camera.center.copy(), zoom: root.camera.zoomLevel, layer: root.currentLayer };
            this.active = { room, sources, output, index: 0, status: "ready" };
            this.applySample(this.active);
            this.center();
        } finally { this.installing = false }
    }
    private jump(center: Engine, zoom: number, layer: string): void {
        const root = this.root;
        const { buildingPlacer, blueprintPlacer, massSelector } = root.hud.parts;
        buildingPlacer.abortDragging(); buildingPlacer.abortPlacement(); blueprintPlacer.abortPlacement();
        if (massSelector) {
            massSelector.currentSelectionStartWorld = massSelector.currentSelectionEnd = null;
            massSelector.clearSelection();
        }
        root.camera.clearAnimations(); root.camera.center = center; root.camera.zoomLevel = zoom; root.camera.clampZoomLevel();
        if (root.currentLayer !== layer) { root.currentLayer = layer; root.signals.editModeChanged.dispatch(layer) }
        root.queue.requireRedraw = true;
    }
    center(): void {
        const room = this.active?.room; if (!room) return;
        const zoom = Math.max(.93, Math.min(this.root.gameHeight / 870, this.root.gameWidth / 1550));
        this.jump(vector((room.x + 3.5) * 32, (room.y + 1) * 32), zoom, "wires");
    }
    leave(): void {
        const home = this.home;
        this.active = undefined; this.home = undefined; this.constants.clear();
        this.jump(home?.center ?? vector(0, 0), home?.zoom ?? 1.5, home?.layer ?? "regular");
    }
    private applySample(attempt: Attempt): void {
        const sample = attempt.room.samples[attempt.index]!;
        attempt.sources.forEach((source, i) => { source.components.ConstantSignal.signal = item(this.root, sample.inputs[i]!) });
        attempt.actual = undefined;
        this.ticks = 0;
    }
    start(): void {
        const a = this.active; if (!a) return;
        if (a.status === "running") { a.status = "ready"; return }
        a.index = 0; a.status = "running"; this.delay = 0;
        this.applySample(a);
    }
    update(): void {
        const a = this.active;
        if (!a || a.status !== "running") return;
        if (!this.delay) {
            // 原版编辑常量只改 signal 字段，不派发 entityChanged。
            this.constants.clear();
            for (let x = a.room.x - HALF_WIDTH; x <= a.room.x + HALF_WIDTH; x++) {
                for (let y = a.room.y - HALF_HEIGHT; y <= a.room.y + HALF_HEIGHT; y++) {
                    const constant = this.root.map.getLayerContentXY(x, y, "wires")?.components.ConstantSignal;
                    if (constant) this.constants.set(constant, constant.signal);
                }
            }
            this.delay = settlingTicks(a);
            if (!Number.isFinite(this.delay)) { a.status = "invalid"; return }
        }
        for (const [constant, value] of this.constants) if (constant.signal !== value) { a.status = "changed"; return }
        if (++this.ticks < this.delay) return;
        const actual = inputPin(a.output, 0), expected = item(this.root, a.room.samples[a.index]!.expected);
        a.actual = actual;
        if (!actual?.equals(expected)) { a.status = "failed"; return }
        if (this.ticks < this.delay + 2) return;
        if (a.index + 1 < a.room.samples.length) { a.index++; this.applySample(a); return }
        a.status = "passed";
        const state = progress(this.root), before = state.campaignIndex;
        if (!state.solve(a.room.task)) return;
        refreshGoal(this.root);
        const names = a.room.task.rewards.map(id => buildingName(this.root, BUILDING_BY_ID.get(id)!));
        this.root.hud.signals.notification.dispatch(`${text(this.root, "ui.unlockReward")} · ${names.join(" / ")}`, game.enumNotificationType.info);
        if (before !== state.campaignIndex) showWorkshopLetter(this.root, state);
    }
    drawRoom(context: CanvasRenderingContext2D): void {
        const a = this.active; if (!a) return;
        const { room } = a;
        context.save(); context.translate(room.x * 32, room.y * 32);
        context.strokeStyle = "#46a8bc"; context.lineWidth = 3;
        context.strokeRect(-HALF_WIDTH * 32, -HALF_HEIGHT * 32, (2 * HALF_WIDTH + 1) * 32, (2 * HALF_HEIGHT + 1) * 32);
        context.font = "bold 18px GameFont"; context.textAlign = "center";
        const label = (x: number, y: number, value: string, color = "#356377"): void => {
            context.fillStyle = color; context.fillRect(x - 16, y - 20, 32, 26);
            context.fillStyle = "white"; context.fillText(value, x, y);
        };
        a.sources.forEach((_, i) => label((sourceX(room, i) - room.x) * 32 + 16, (HALF_HEIGHT + 2) * 32 + 23, String.fromCharCode(65 + i)));
        if (a.status === "passed") {
            context.fillStyle = "#42d87b"; context.fillRect(3, -(HALF_HEIGHT + 1) * 32 + 3, 26, 26);
        }
        label(16, -(HALF_HEIGHT + 1) * 32 - 11, "Y", a.status === "passed" ? "#237e46" : a.status === "failed" ? "#b73f42" : undefined);
        context.restore();
    }
}
export function installLab(mod: Engine): void {
    // 原版将同一拍的改线合并成一个矩形。远端改线单独刷新，避免扫描工厂到试验场之间的空地。
    const remote = new WeakMap<object, Engine>();
    patch(mod, game.StaleAreaDetector, "invalidate", function (original, args) {
        const area = args[0];
        if (this.name !== "wires" || area.x < FIRST_X - STRIDE || area.x > FIRST_X + STRIDE * CHALLENGES.length * 2) return original(...args);
        const pending = remote.get(this);
        remote.set(this, pending ? pending.getUnion(area) : area.clone());
    });
    patch(mod, game.StaleAreaDetector, "update", function (original, args) {
        original(...args);
        const pending = remote.get(this);
        if (pending) { remote.delete(this); this.recomputeMethod(pending) }
    });
    mod.modInterface.registerGameSystem({ id: "twelvefoldLab", systemClass: LabSystem, before: "end" });
    mod.signals.gameSerialized.add((root: Engine, data: Engine) => { data.modExtraData[SAVE_KEY] = lab(root).serialize() });
    mod.signals.gameDeserialized.add((root: Engine, data: Engine) => lab(root).restore(data.modExtraData?.[SAVE_KEY]));
    patch(mod, game.GameLogic, "canDeleteBuilding", function (original, args) { return !lab(this.root)?.protectedPort(args[0]) && original(...args) });
    patch(mod, game.HUDConstantSignalEdit, "editConstantSignal", function (original, args) {
        if (!lab(this.root)?.protectedPort(args[0])) return original(...args);
    });
    patch(mod, game.MapView, "drawWiresForegroundLayer", function (original, args) {
        const result = original(...args); lab(this.root)?.drawRoom(args[0].context); return result;
    });
}
