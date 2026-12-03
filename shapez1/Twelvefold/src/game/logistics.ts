import { game, type Engine } from "./api.ts";
import { addMachineComponents, MachineComponent, machineOf, setRolePorts } from "./components.ts";
import { BUILDINGS, LOGISTICS as specs, catalogEntry } from "./catalog.ts";
import { registerBuilding } from "./buildings.ts";
import { nextHyperlink, registerHyperline, updateSurroundingHyperlines } from "./hyperline.ts";
import { progress, isBuildingUnlocked } from "./state.ts";
import { itemShape } from "./shapes.ts";
import { installSmartBalancers } from "./smart-balancer.ts";

const byKind = new Map(specs.filter(spec => spec.kind !== "merge" && spec.kind !== "split").map(spec => [spec.kind, spec]));
const hyper = (kind: string): boolean => kind.startsWith("hyper");
/** 先填充空闲出口，出料动画与下游腾位并行；实际交接由原版出口检查背压。 */
export function canOutput(root: Engine, entity: Engine, index: number, item: Engine): boolean {
    const slot = entity.components.ItemEjector?.slots[index];
    if (!slot || slot.item) return false;
    if (slot.cachedBeltPath) return true;
    const target = slot.cachedTargetEntity, dest = slot.cachedDestSlot;
    if (!target || !dest || !target.components.ItemAcceptor.canAcceptItem(dest.index, item)) return false;
    if (target.components.Hub) { const shape = itemShape(item); return item.getItemType() === "shape" && (!shape || progress(root).canDeliver(shape)) }
    return true;
}
export class LogisticsSystem extends game.GameSystemWithFilter {
    private graph = new Map<number, Engine>();
    private dirty = true;
    constructor(root: Engine) {
        super(root, [MachineComponent]);
        const invalidate = (): void => { this.dirty = true };
        const updateNeighbors = (entity: Engine): void => {
            invalidate();
            if (hyper(machineOf(entity)?.kind ?? "")) updateSurroundingHyperlines(root, entity);
        };
        root.signals.entityAdded.add(updateNeighbors);
        root.signals.entityDestroyed.add(updateNeighbors);
        root.signals.entityChanged.add(invalidate);
        root.signals.postLoadHook.add(invalidate);
    }
    update(): void {
        const rate = this.root.hubGoals.getBeltBaseSpeed(), delta = this.root.dynamicTickrate.deltaSeconds;
        const entities = (this.allEntities as Engine[]).filter(entity => byKind.has(machineOf(entity)!.kind));
        for (const entity of entities) {
            const machine = machineOf(entity)!, spec = byKind.get(machine.kind)!;
            const lanes = hyper(machine.kind) ? 3 : 1;
            // 先限制积存额度，再加入本帧时间，保留跨越发货时刻的零头。
            machine.transportCredit = Math.min(lanes, machine.transportCredit) + delta * rate * lanes;
            machine.channelCredits = machine.channelCredits.map(value => Math.min(1, value) + delta * rate);
            if (!isBuildingUnlocked(this.root, spec.kind)) continue;
            if (machine.kind === "hyperline" || machine.kind === "hyperIn") continue;
            if (machine.kind === "crossing") {
                for (let i = 0; i < 2; i++) if (machine.channelCredits[i]! >= 1 && machine.inputs[i] && canOutput(this.root, entity, i, machine.inputs[i]) && entity.components.ItemEjector.tryEject(i, machine.inputs[i])) {
                    machine.inputs[i] = null; machine.channelCredits[i]!--;
                }
                continue;
            }
            for (let attempt = 0; attempt < (machine.kind === "hyperOut" ? 3 : 1); attempt++) this.route(entity);
        }
        if (this.dirty) this.rebuildGraph(entities);
        this.moveHyperlinks(entities);
    }
    private route(entity: Engine): void {
        const machine = machineOf(entity)!;
        if (machine.transportCredit < 1) return;
        const indices = Array.from({ length: machine.inputs.length }, (_, i) => (machine.cursor + i) % machine.inputs.length);
        for (const input of indices) {
            const item = machine.inputs[input]; if (!item) continue;
            const count = entity.components.ItemEjector.slots.length;
            const outputs = Array.from({ length: count }, (_, i) => (machine.cursor + i) % count);
            const output = outputs.find(index => index >= 0 && (!hyper(machine.kind) || machine.channelCredits[index]! >= 1) && canOutput(this.root, entity, index, item));
            if (output === undefined || !entity.components.ItemEjector.tryEject(output, item)) continue;
            machine.inputs[input] = null; machine.transportCredit--;
            if (hyper(machine.kind)) machine.channelCredits[output]!--;
            machine.cursor = machine.kind === "merge" ? (input + 1) % machine.inputs.length : (output + 1) % Math.max(1, count);
            return;
        }
    }
    canAccept(entity: Engine, index: number): boolean {
        const machine = machineOf(entity), spec = machine && byKind.get(machine.kind);
        if (!machine || !spec || !isBuildingUnlocked(this.root, spec.kind) || index < 0 || index >= entity.components.ItemAcceptor.slots.length) return false;
        if (machine.kind === "hyperIn") return machine.channelCredits[index]! >= 1 && machine.inputs.some(value => !value);
        return !machine.inputs[index];
    }
    accept(entity: Engine, index: number, item: Engine): boolean {
        if (!this.canAccept(entity, index)) return false;
        const machine = machineOf(entity)!;
        if (machine.kind === "hyperIn") {
            machine.inputs[machine.inputs.findIndex(value => !value)] = item; machine.channelCredits[index]!--;
        } else machine.inputs[index] = item;
        return true;
    }
    private rebuildGraph(entities: Engine[]): void {
        this.graph.clear();
        for (const entity of entities) {
            const target = nextHyperlink(this.root, entity);
            if (target) this.graph.set(entity.uid, target);
        }
        this.dirty = false;
    }
    private path(source: Engine): Engine[] | null {
        const route = [source], visited = new Set<number>([source.uid]);
        let next = this.graph.get(source.uid);
        while (next && !visited.has(next.uid)) {
            route.push(next);
            if (machineOf(next)!.kind === "hyperOut") return route;
            visited.add(next.uid);
            next = this.graph.get(next.uid);
        }
        return null;
    }
    /** 有向线路只有一个下游，整条路径有空位和吞吐额度时才交接物品。 */
    private moveHyperlinks(entities: Engine[]): void {
        for (const source of entities) {
            const machine = machineOf(source)!;
            if (machine.kind !== "hyperIn" || machine.transportCredit < 1 || !machine.inputs.some(item => item)) continue;
            const route = this.path(source);
            if (!route) continue;
            const dest = machineOf(route[route.length - 1]!)!;
            const segments = route.slice(0, -1).map(node => machineOf(node)!);
            const start = machine.cursor;
            for (let offset = 0; offset < machine.inputs.length; offset++) {
                const index = (start + offset) % machine.inputs.length, item = machine.inputs[index];
                if (!item) continue;
                const free = dest.inputs.findIndex(value => !value);
                if (free < 0 || segments.some(segment => segment.transportCredit < 1)) break;
                for (const segment of segments) segment.transportCredit--;
                dest.inputs[free] = item;
                machine.inputs[index] = null;
                machine.cursor = (index + 1) % machine.inputs.length;
            }
        }
    }
}
export function installLogistics(mod: Engine): void {
    installSmartBalancers(mod);
    registerHyperline(mod);
    for (const entry of BUILDINGS.filter(entry => entry.kind === "logistics" && byKind.has(entry.id) && entry.id !== "hyperline")) {
        const spec = entry.logistics!;
        registerBuilding(mod, entry, entity => addMachineComponents(entity, !!spec.signal), (entity, mirror, variant) => {
            const ports = catalogEntry(entry.metaId, variant)!;
            entity.components.TwelvefoldMachine.configure(spec.kind, hyper(spec.kind) ? 6 : ports.inputs.length, ports.outputs.length);
            setRolePorts(entity, ports, mirror);
        });
    }
    mod.modInterface.registerGameSystem({ id: "twelvefoldLogistics", systemClass: LogisticsSystem, before: "itemEjector" });
}
