import { MACHINES } from "../domain/content.ts";
import { game, patch, type Engine } from "./api.ts";
import { machineOf } from "./components.ts";
import type { MachineSystem } from "./machine-system.ts";
import type { LogisticsSystem } from "./logistics.ts";

/** 所有物料入口共用按实体类型接收的规则；返回 false 时物料继续留在上游。 */
function acceptItem(root: Engine, entity: Engine, index: number, item: Engine): boolean {
    // 中心入口同步判定并记账，拒收的物料不进入原版加工队列。
    if (entity.components.Hub) return item?.getItemType() === "shape" && !!root.hubGoals.handleDefinitionDelivered(item.definition);
    const machine = machineOf(entity)!;
    if (entity.components.Miner) {
        const slot = entity.components.ItemAcceptor.slots[index], map = entity.components.StaticMapEntity;
        if (!entity.components.Miner.chainable || !slot || machine.inputs[0]) return false;
        const tile = map.origin, sourceTile = map.localTileToWorld(slot.pos).add(game.enumDirectionToVector[map.localDirectionToWorld(slot.direction)]);
        const source = root.map.getTileContent(sourceTile, "regular");
        // 原版串联要求两端都在矿区，且只接收相邻链式开采器的来料。
        if (!root.map.getLowerLayerContentXY(tile.x, tile.y) || !source?.components.Miner?.chainable || !root.map.getLowerLayerContentXY(sourceTile.x, sourceTile.y)) return false;
        machine.inputs[0] = item; return true;
    }
    if (MACHINES.some(spec => spec.id === machine.kind)) {
        const system: MachineSystem = root.systemMgr.systems.twelvefoldMachines;
        if (!system.canAccept(entity, index, item)) return false;
        machine.inputs[index] = item; return true;
    }
    return (root.systemMgr.systems.twelvefoldLogistics as LogisticsSystem).accept(entity, index, item);
}

/** 传送带末端独立于 ItemEjector，两个入口均保留原版端口过滤和接收动画。 */
export function installItemTransfer(mod: Engine): void {
    patch(mod, game.BeltPath, "computePassOverFunctionWithoutBelts", function (original, args) {
        const [entity, index] = args;
        if (!entity.components.Hub && (entity.components.ItemProcessor || !machineOf(entity))) return original(...args);
        return (item: Engine): boolean => acceptItem(this.root, entity, index, item);
    });
    patch(mod, game.ItemEjectorSystem, "tryPassOverItem", function (original, args) {
        const [item, entity, index] = args;
        return entity.components.Hub || machineOf(entity) && !entity.components.ItemProcessor ? acceptItem(this.root, entity, index, item) : original(...args);
    });
}
