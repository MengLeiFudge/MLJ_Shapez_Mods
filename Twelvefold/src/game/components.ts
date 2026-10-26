import { game, vector, direction, type Engine } from "./api.ts";
import { mirrorPort, type BuildingEntry } from "./catalog.ts";
/** 保存加工物料与物流轮询状态；蓝图复制仅复制配置，不复制库存。 */
export class MachineComponent extends game.Component {
    kind = "seamCut";
    inputs: Engine[] = [];
    outputs: Engine[] = [];
    progress = 0;
    cursor = 0;
    transportCredit = 0;
    channelCredits = [0, 0, 0];
    static getId(): string { return "TwelvefoldMachine" }
    static getSchema(): Engine {
        return { kind: game.types.string, inputs: game.types.array(game.types.nullable(game.typeItemSingleton)), outputs: game.types.array(game.types.nullable(game.typeItemSingleton)),
            progress: game.types.ufloat, cursor: game.types.uint, transportCredit: game.types.ufloat,
            channelCredits: game.types.array(game.types.ufloat) };
    }
    configure(kind: string, inputs: number, outputs: number): void {
        this.kind = kind; this.inputs = Array<null>(inputs).fill(null); this.outputs = Array<null>(outputs).fill(null); this.clear();
    }
    clear(): void {
        this.inputs.fill(null); this.outputs.fill(null); this.progress = 0; this.cursor = 0;
        this.transportCredit = 0; this.channelCredits = [0, 0, 0];
    }
    /** BPStrings 用普通对象探测复制字段；这里不调用接收对象的方法。 */
    copyAdditionalStateTo(copy: Partial<MachineComponent>): void {
        copy.kind = this.kind; copy.inputs = Array<null>(this.inputs.length).fill(null); copy.outputs = Array<null>(this.outputs.length).fill(null);
        copy.progress = 0; copy.cursor = 0;
        copy.transportCredit = 0; copy.channelCredits = [0, 0, 0];
    }
}
export interface Port { x: number; y: number; direction: Engine; filter?: string }
export function setPorts(entity: Engine, inputs: readonly Port[], outputs: readonly Port[], signal = false): void {
    entity.components.ItemAcceptor?.setSlots(inputs.map(port => ({ pos: vector(port.x, port.y), direction: port.direction, filter: port.filter ?? null })));
    entity.components.ItemEjector?.setSlots(outputs.map(port => ({ pos: vector(port.x, port.y), direction: port.direction })));
    const underlays = entity.components.BeltUnderlays;
    if (underlays) {
        // 原版底带按流向检查相邻机器；同格同向的入口、出口共用一条底带。
        const lanes = [...inputs.map(port => ({ ...port, direction: game.enumInvertedDirections[port.direction] })), ...outputs];
        const unique = new Map(lanes.map(port => [`${port.x}:${port.y}:${port.direction}`, { pos: vector(port.x, port.y), direction: port.direction }]));
        underlays.underlays = [...unique.values()];
    }
    if (entity.components.WiredPins) entity.components.WiredPins.setSlots(signal ? [{ pos: vector(0, 0), direction: direction.left, type: game.enumPinSlotType.logicalAcceptor }] : []);
}
/** 物料槽与信号槽保持目录顺序，使加工结果始终从对应角色输出。 */
export function setRolePorts(entity: Engine, entry: BuildingEntry, mirror: number): void {
    const convert = (port: import("./catalog.ts").RolePort): Port => {
        const mapped = mirrorPort(port, entry.width, mirror);
        return { x: mapped.x, y: mapped.y, direction: direction[mapped.side], ...(mapped.filter ? { filter: mapped.filter } : {}) };
    };
    setPorts(entity, entry.inputs.map(convert), entry.outputs.map(convert));
    if (entity.components.WiredPins) entity.components.WiredPins.setSlots(entry.signals.map((port, index) => {
        const mapped = mirrorPort(port, entry.width, mirror);
        // 电路端口按输入、输出顺序排列；输出也可以位于侧面。
        return { pos: vector(mapped.x, mapped.y), direction: direction[mapped.side], type: entry.kind === "circuit" && index >= entry.node!.inputs.length ? game.enumPinSlotType.logicalEjector : game.enumPinSlotType.logicalAcceptor };
    }));
}

export function addMachineComponents(entity: Engine, signal = false): void {
    entity.addComponent(new MachineComponent()); entity.addComponent(new game.ItemAcceptorComponent({ slots: [] })); entity.addComponent(new game.ItemEjectorComponent({ slots: [] }));
    entity.addComponent(new game.BeltUnderlaysComponent({ underlays: [] }));
    if (signal) entity.addComponent(new game.WiredPinsComponent({ slots: [] }));
}
export const machineOf = (entity: Engine): MachineComponent | null => entity.components.TwelvefoldMachine ?? null;
