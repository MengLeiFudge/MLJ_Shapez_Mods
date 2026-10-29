import { RAW_SHAPES } from "../domain/shape.ts";
import { Random } from "../domain/orders.ts";
import { game, patch, vector, direction, type Engine } from "./api.ts";
import { MachineComponent, machineOf } from "./components.ts";
import { shapeItem } from "./shapes.ts";
import { progress } from "./state.ts";
/** 串联支线完成后为已有开采器补齐四向入口，保留转运缓存。 */
function prepareMiner(entity: Engine, root: Engine): void {
    if (!machineOf(entity)) {
        const machine = new MachineComponent(); machine.configure("miner", 1, 0);
        if (root && entity.registered) machine.progress = Math.min(1, Math.max(0, root.time.now() - entity.components.Miner.lastMiningTime) * root.hubGoals.getMinerBaseSpeed());
        entity.addComponent(machine);
    }
    if (!entity.components.ItemAcceptor) entity.addComponent(new game.ItemAcceptorComponent({ slots: [] }));
    if (!root) return;
    // 原版串联不要求接收方朝向一致；四个方向共用同一个转运缓冲。
    const chained = !!root.hubGoals && progress(root).isBuildingUnlocked("minerChain", root.hubGoals.upgradeLevels);
    const entrances = chained ? [direction.bottom, direction.left, direction.right, direction.top] : [];
    if (entity.components.Miner.chainable !== chained || entity.components.ItemAcceptor.slots.length !== entrances.length) {
        entity.components.Miner.chainable = chained;
        entity.components.ItemAcceptor.setSlots(entrances.map(side => ({ pos: vector(0, 0), direction: side, filter: null })));
        const staticMap = entity.components.StaticMapEntity;
        if (staticMap) {
            const meta = game.gMetaBuildingRegistry.findByClass(game.MetaMinerBuilding);
            staticMap.code = game.getCodeFromBuildingData(meta, chained ? "chainable" : "default", 0);
        }
        if (entity.registered) root.signals.entityChanged.dispatch(entity);
    }
}
export function installWorld(mod: Engine): void {
    patch(mod, game.MapChunk, "generateLowerLayer", function () {
        const random = new Random(`${this.root.map.seed}|${this.x}|${this.y}|twelvefold-mam-2`), size = game.globalConfig.mapChunkSize;
        const guarantees: Record<string, Engine> = {
            "1,0": shapeItem(this.root, RAW_SHAPES[0]), "-1,0": shapeItem(this.root, RAW_SHAPES[0]),
            "0,1": game.COLOR_ITEM_SINGLETONS.red, "0,-1": game.COLOR_ITEM_SINGLETONS.green, "1,1": game.COLOR_ITEM_SINGLETONS.blue,
        };
        const forced = guarantees[`${this.x},${this.y}`];
        if (this.x === 0 && this.y === 0) return;
        const item = forced ?? (random.next() < .35 ? game.COLOR_ITEM_SINGLETONS[random.pick(["red", "green", "blue"])] : shapeItem(this.root, RAW_SHAPES[0]));
        if (!forced && random.next() > .48) return;
        const rng = new game.RandomNumberGenerator(`${this.root.map.seed}|${this.x}|${this.y}|patch`);
        this.internalGeneratePatch(rng, forced ? 3 : 2 + random.int(3), item, forced ? Math.floor(size / 2) : null, forced ? Math.floor(size / 2) : null);
    });
    patch(mod, game.MetaMinerBuilding, "setupEntityComponents", function (original, args) { original(...args); prepareMiner(args[0], args[0].root) });
    patch(mod, game.MetaMinerBuilding, "updateVariants", function (original, args) { original(...args); prepareMiner(args[0], args[0].root) });
    patch(mod, game.MinerSystem, "update", function () {
        const delta = this.root.dynamicTickrate.deltaSeconds, rate = this.root.hubGoals.getBeltBaseSpeed();
        for (const entity of this.allEntities as Engine[]) {
            prepareMiner(entity, this.root);
            const machine = machineOf(entity)!, miner = entity.components.Miner, ejector = entity.components.ItemEjector;
            const tile = entity.components.StaticMapEntity.origin;
            miner.cachedMinedItem ??= this.root.map.getLowerLayerContentXY(tile.x, tile.y);
            const ore = miner.cachedMinedItem;
            // 转运与出口背压不暂停开采计时；完成一轮后等待，避免堵塞期间积累多轮产量。
            if (ore && machine.progress < 1) machine.progress += delta * this.root.hubGoals.getMinerBaseSpeed();
            // 保留本帧越过一个传送带周期的余量，串联转运不因逐帧截断而降速。
            machine.transportCredit = Math.min(1, machine.transportCredit) + delta * rate;
            if (ejector.slots[0].item) continue;
            const transit = machine.inputs[0] ?? miner.itemChainBuffer[0];
            if (transit) {
                if (machine.transportCredit >= 1 && ejector.tryEject(0, transit)) { if (machine.inputs[0]) machine.inputs[0] = null; else miner.itemChainBuffer.shift(); machine.transportCredit-- }
                continue;
            }
            if (!ore) continue;
            if (machine.progress >= 1 && (!miner.chainable || machine.transportCredit >= 1) && ejector.tryEject(0, ore)) {
                machine.progress -= 1; if (miner.chainable) machine.transportCredit--; miner.lastMiningTime = this.root.time.now(); this.root.signals.itemProduced.dispatch(ore);
            }
        }
    });
}
