import { game, patch, vector, type Engine } from "./api.ts";
import { BUILDINGS, catalogEntry, type BuildingEntry } from "./catalog.ts";
import { addMachineComponents, machineOf, setRolePorts } from "./components.ts";
import { toolbarArtwork } from "./artwork.ts";
import { isBuildingUnlocked } from "./state.ts";
import { SMART_BALANCER_SPRITES, SMART_BALANCER_BLUEPRINTS } from "./smart-balancer-assets.ts";

type Kind = "merge" | "split";
const states = ["center", "left", "right", "all", "both"] as const;
const spritePath = (kind: Kind, state: number, blueprint = false): string => `sprites/${blueprint ? "blueprints" : "buildings"}/tf_smart_${kind}_${states[state]}.png`;
const stateOf = (rotationVariant: number): number => Math.floor(rotationVariant / 2);
const matrices = {
    merge: [[0, 1, 0, 0, 1, 0, 0, 1, 0], [0, 1, 0, 1, 1, 0, 0, 1, 0], [0, 1, 0, 0, 1, 1, 0, 1, 0], [0, 1, 0, 1, 1, 1, 0, 1, 0], [0, 1, 0, 1, 1, 1, 0, 0, 0]].map(matrix => game.generateMatrixRotations(matrix)),
    split: [[0, 1, 0, 0, 1, 0, 0, 1, 0], [0, 1, 0, 1, 1, 0, 0, 1, 0], [0, 1, 0, 0, 1, 1, 0, 1, 0], [0, 1, 0, 1, 1, 1, 0, 1, 0], [0, 0, 0, 1, 1, 1, 0, 1, 0]].map(matrix => game.generateMatrixRotations(matrix)),
};

/** SI 使用原版加工队列；补存原版未持久化的队列，保留本模组已有的库存语义。 */
class SmartBalancerComponent extends game.Component {
    variant?: string;
    mirror = 0;
    processor: Engine;
    static getId(): string { return "TwelvefoldSmartBalancer" }
    static getSchema(): Engine {
        const output = game.types.structured({ item: game.typeItemSingleton, preferredSlot: game.types.uint });
        return { inputs: game.types.array(game.types.nullable(game.typeItemSingleton)),
            charges: game.types.array(game.types.structured({ items: game.types.array(output), remainingTime: game.types.float })),
            queued: game.types.array(output), bonusTime: game.types.ufloat };
    }
    serialize(): Engine {
        const processor = this.processor;
        const inputs = Array.from({ length: 3 }, (_, index) => processor.inputSlots.get(index) ?? null);
        return game.serializeSchema({ inputs, charges: processor.ongoingCharges, queued: processor.queuedEjects, bonusTime: processor.bonusTime }, SmartBalancerComponent.getCachedSchema());
    }
    deserialize(data: Engine, root: Engine): string | undefined {
        const saved: Engine = {};
        const error = game.deserializeSchema(saved, SmartBalancerComponent.getCachedSchema(), data, null, root);
        if (error) return error;
        const processor = this.processor;
        processor.inputSlots = new Map(saved.inputs.flatMap((item: Engine, index: number) => item ? [[index, item]] : []));
        processor.inputCount = processor.inputSlots.size;
        processor.ongoingCharges = saved.charges;
        processor.queuedEjects = saved.queued;
        processor.bonusTime = saved.bonusTime;
    }
    clear(): void { this.processor?.clear() }
}

/** 按 SI 的邻接口规则选外观，合并器朝向固定，分离器只汇总能接收的下游。 */
function connectedState(root: Engine, tile: Engine, rotation: number, kind: Kind): number {
    const top = game.enumAngleToDirection[rotation], right = game.enumAngleToDirection[(rotation + 90) % 360];
    const bottom = game.enumAngleToDirection[(rotation + 180) % 360], left = game.enumAngleToDirection[(rotation + 270) % 360];
    const { ejectors, acceptors } = root.logic.getEjectorsAndAcceptorsAtTile(tile);
    let hasLeft = false, hasRight = false, hasCenter = false;
    if (kind === "merge") {
        for (const ejector of ejectors) {
            if (ejector.toDirection === left) hasRight = true;
            else if (ejector.toDirection === right) hasLeft = true;
            else if (ejector.toDirection === top) hasCenter = true;
        }
    } else {
        for (const acceptor of acceptors) {
            if (acceptor.fromDirection === right) hasLeft = true;
            else if (acceptor.fromDirection === left) hasRight = true;
            else if (acceptor.fromDirection === bottom) hasCenter = true;
        }
    }
    if (hasRight) return hasLeft ? (hasCenter ? 3 : 4) : 2;
    return hasLeft ? 1 : 0;
}

function configure(entity: Engine, entry: BuildingEntry, rotationVariant: number, variant: string): void {
    const smart = entity.components.TwelvefoldSmartBalancer as SmartBalancerComponent, mirror = rotationVariant % 2;
    if (smart.variant === variant && smart.mirror === mirror) return;
    const ports = catalogEntry(entry.metaId, variant)!, machine = machineOf(entity)!;
    if (!smart.variant) machine.configure(entry.id, ports.inputs.length, ports.outputs.length);
    // 邻接外观更新不重建实际端口；镜像时保留原槽位上的物品和出料进度。
    const pending = entity.components.ItemEjector.slots.map((slot: Engine) => ({ item: slot.item, lastItem: slot.lastItem, progress: slot.progress }));
    setRolePorts(entity, ports, mirror);
    entity.components.ItemEjector.slots.forEach((slot: Engine, index: number) => { if (pending[index]) Object.assign(slot, pending[index]) });
    entity.components.BeltUnderlays.underlays = [{ pos: vector(0, 0), direction: game.enumDirection.top }];
    smart.variant = variant; smart.mirror = mirror;
}

function registerSmartBalancer(mod: Engine, entry: BuildingEntry): void {
    const kind = entry.id as Kind;
    const legacySprite = (method: string, mirror: number): Engine => game.gMetaBuildingRegistry.findById("balancer")[method](mirror, kind === "merge" ? "merger" : "splitter");
    class MetaSmartBalancer extends game.ModMetaBuilding {
        constructor() { super(entry.metaId) }
        static getAllVariantCombinations(): Engine[] {
            // 最低位保留旧镜像编号，其余位记录 SI 外观，不改变旧档的槽位索引。
            return ["default", "twoPorts"].flatMap(variant => Array.from({ length: variant === "default" ? 10 : 2 }, (_, rotationVariant) => ({ variant, rotationVariant, name: entry.key, description: entry.tip })));
        }
        getLayer(): string { return "regular" }
        getDimensions(): Engine { return vector(1, 1) }
        getIsUnlocked(root: Engine): boolean { return isBuildingUnlocked(root, kind) }
        getAvailableVariants(root: Engine): string[] { return this.getIsUnlocked(root) ? ["default", "twoPorts"] : [] }
        getAdditionalStatistics(root: Engine): string[][] {
            return game.gMetaBuildingRegistry.findById("balancer").getAdditionalStatistics(root, kind === "merge" ? "merger" : "splitter");
        }
        getSilhouetteColor(): string { return "#b6c4df" }
        getSpecialOverlayRenderMatrix(rotation: number, rotationVariant: number, variant: string, entity: Engine): Engine {
            if (variant === "twoPorts") return game.gMetaBuildingRegistry.findById("balancer").getSpecialOverlayRenderMatrix(rotation, rotationVariant, kind === "merge" ? "merger" : "splitter", entity);
            return matrices[kind][stateOf(rotationVariant)]![rotation];
        }
        getSprite(rotationVariant = 0, variant = "default"): Engine {
            return variant === "twoPorts" ? legacySprite("getSprite", rotationVariant) : game.Loader.getSprite(spritePath(kind, stateOf(rotationVariant)));
        }
        getPreviewSprite(rotationVariant = 0, variant = "default"): Engine { return this.getSprite(rotationVariant, variant) }
        getBlueprintSprite(rotationVariant = 0, variant = "default"): Engine {
            return variant === "twoPorts" ? legacySprite("getBlueprintSprite", rotationVariant) : game.Loader.getSprite(spritePath(kind, stateOf(rotationVariant), true));
        }
        computeOptimalDirectionAndRotationVariantAtTile({ root, tile, rotation, variant }: Engine): Engine {
            const mirror = root.hud.parts.buildingPlacer.twelvefoldMirror ?? 0;
            return { rotation, rotationVariant: (variant === "default" ? 2 * connectedState(root, tile, rotation, kind) : 0) + mirror };
        }
        setupEntityComponents(entity: Engine): void {
            addMachineComponents(entity);
            entity.components.ItemEjector.renderFloatingItems = false;
            const processor = new game.ItemProcessorComponent({ inputsPerCharge: 1, processorType: game.enumItemProcessorTypes.balancer });
            entity.addComponent(processor);
            const smart = new SmartBalancerComponent(); smart.processor = processor; entity.addComponent(smart);
        }
        updateVariants(entity: Engine, rotationVariant: number, variant: string): void { configure(entity, entry, rotationVariant, variant) }
    }
    mod.modInterface.registerNewBuilding({ metaClass: MetaSmartBalancer, buildingIconBase64: toolbarArtwork(entry) });
    for (let state = 0; state < states.length; state++) {
        mod.modInterface.registerSprite(spritePath(kind, state), SMART_BALANCER_SPRITES[kind][state]!);
        mod.modInterface.registerSprite(spritePath(kind, state, true), SMART_BALANCER_BLUEPRINTS[kind][state]!);
    }
}

class SmartBalancerSystem extends game.GameSystemWithFilter {
    private pending = new Set<Engine>();
    constructor(root: Engine) {
        super(root, [SmartBalancerComponent]);
        const invalidate = (entity: Engine): void => {
            const bounds = entity.components.StaticMapEntity?.getTileSpaceBounds().expandedInAllDirections(1);
            if (!bounds) return;
            for (let x = bounds.x; x < bounds.right(); x++) for (let y = bounds.y; y < bounds.bottom(); y++) {
                for (const neighbor of root.map.getLayersContentsMultipleXY(x, y)) if (neighbor.components.TwelvefoldSmartBalancer) this.pending.add(neighbor);
            }
        };
        for (const signal of [root.signals.entityAdded, root.signals.entityDestroyed, root.signals.entityChanged]) signal.add(invalidate);
        root.signals.postLoadHook.add(() => { for (const entity of this.allEntities as Engine[]) this.pending.add(entity) });
    }
    update(): void {
        const pending = [...this.pending]; this.pending.clear();
        for (const entity of pending) {
            if (!entity.registered || entity.queuedForDestroy || entity.destroyed) continue;
            const smart = entity.components.TwelvefoldSmartBalancer as SmartBalancerComponent;
            if (smart.variant !== "default") continue;
            const map = entity.components.StaticMapEntity, kind = machineOf(entity)!.kind as Kind;
            const rotationVariant = 2 * connectedState(this.root, map.origin, map.originalRotation, kind) + smart.mirror;
            const meta = game.gMetaBuildingRegistry.findById(`tf_logistics_${kind}`);
            const code = game.getCodeFromBuildingData(meta, "default", rotationVariant);
            if (code === map.code) continue;
            map.code = code;
            this.root.signals.entityChanged.dispatch(entity);
        }
        // 旧自定义队列逐槽交给原版处理器，已存在的物品不丢弃或复制。
        for (const entity of this.allEntities as Engine[]) {
            const machine = machineOf(entity)!, processor = entity.components.ItemProcessor;
            for (let index = 0; index < machine.inputs.length; index++) {
                const item = machine.inputs[index];
                if (item && processor.tryTakeItem(item, index)) machine.inputs[index] = null;
            }
        }
    }
}

export function installSmartBalancers(mod: Engine): void {
    mod.modInterface.registerComponent(SmartBalancerComponent);
    for (const entry of BUILDINGS.filter(entry => entry.id === "merge" || entry.id === "split")) registerSmartBalancer(mod, entry);
    // SI 的三入口轮询与优先连接出口；其余原版平衡器仍由原版处理。
    patch(mod, game.ItemProcessorSystem, "process_BALANCER", function (original, args) {
        const payload = args[0], entity = payload.entity;
        if (!entity.components.TwelvefoldSmartBalancer) return original(...args);
        const ejector = entity.components.ItemEjector, processor = entity.components.ItemProcessor;
        const available = ejector.slots.flatMap((slot: Engine, index: number) => slot.cachedTargetEntity ? [index] : []);
        for (let input = 0; input < 3; input++) {
            const item = payload.items.get(input); if (!item) continue;
            let preferredSlot = processor.nextOutputSlot++ % ejector.slots.length;
            for (let attempt = 0; attempt < ejector.slots.length; attempt++) {
                if (!available.includes(preferredSlot)) preferredSlot = processor.nextOutputSlot++ % ejector.slots.length;
            }
            payload.outItems.push({ item, preferredSlot, doNotTrack: true });
        }
        return true;
    });
    // 与 SI 一样只隐藏预览箭头，实际端口始终保留；绘制后恢复，避免影响下一帧邻接判断。
    patch(mod, game.HUDBuildingPlacer, "drawMatchingAcceptorsAndEjectors", function (original, args) {
        const entity = this.fakeEntity, smart = entity?.components.TwelvefoldSmartBalancer as SmartBalancerComponent | undefined;
        if (!smart || smart.variant !== "default") return original(...args);
        const map = entity.components.StaticMapEntity, data = game.getBuildingDataFromCode(map.code), state = stateOf(data.rotationVariant);
        const component = entity.components[machineOf(entity)!.kind === "merge" ? "ItemAcceptor" : "ItemEjector"], slots = component.slots;
        component.slots = slots.filter((slot: Engine) => {
            if (slot.direction === game.enumDirection.left) return [1, 3, 4].includes(state);
            if (slot.direction === game.enumDirection.right) return [2, 3, 4].includes(state);
            return state !== 4;
        });
        try { return original(...args) } finally { component.slots = slots }
    });
    mod.modInterface.registerGameSystem({ id: "twelvefoldSmartBalancer", systemClass: SmartBalancerSystem, before: "itemProcessor" });
}
