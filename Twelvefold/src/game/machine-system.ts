import { dyeHue } from "../domain/shape.ts";
import { MACHINES } from "../domain/content.ts";
import { operate, OPERATION_ARITY } from "../domain/operations.ts";
import { game, inputPin, patch, type Engine } from "./api.ts";
import { MachineComponent, machineOf } from "./components.ts";
import { itemShape, shapeItem, colorCode } from "./shapes.ts";
import { isBuildingUnlocked, progress } from "./state.ts";
/** 待发产物交给原版出口后即可加工下一批；出料动画并行推进，堵塞时最多保留一批待发产物。 */
export class MachineSystem extends game.GameSystemWithFilter {
    constructor(root: Engine) { super(root, [MachineComponent]) }
    update(): void {
        const delta = this.root.dynamicTickrate.deltaSeconds;
        for (const entity of this.allEntities as Engine[]) {
            const machine = machineOf(entity)!, spec = MACHINES.find(item => item.id === machine.kind);
            if (!spec || !isBuildingUnlocked(this.root, spec.id)) continue;
            const ejector = entity.components.ItemEjector;
            if (!machine.outputs.some(Boolean)) {
                const [shapeCount] = OPERATION_ARITY[spec.operation];
                const color = spec.operation === "paint" ? colorCode(machine.inputs[shapeCount]?.color) : null;
                const result = operate(spec.operation, { shapes: machine.inputs.slice(0, shapeCount).map(itemShape), dye: dyeHue(color), steps: spec.steps,
                    template: itemShape(inputPin(entity, 0)) });
                if (!result.canProcess) continue;
                machine.inputs.fill(null); machine.outputs = result.products.map(product => product ? shapeItem(this.root, product) : null);
                machine.progress = Math.max(0, machine.progress - 1);
            }
            if (machine.progress < 1) machine.progress += delta * progress(this.root).speed * spec.ratio;
            if (machine.progress >= 1) machine.outputs.forEach((item, i) => {
                if (item && ejector.tryEject(i, item)) {
                    machine.outputs[i] = null; this.root.signals.itemProduced.dispatch(item);
                }
            });
        }
    }
    canAccept(entity: Engine, index: number, item: Engine): boolean {
        const machine = machineOf(entity); if (!machine || index < 0 || index >= machine.inputs.length || machine.inputs[index]) return false;
        const spec = MACHINES.find(value => value.id === machine.kind);
        if (!spec || !isBuildingUnlocked(this.root, spec.id)) return false;
        const [shapes] = OPERATION_ARITY[spec.operation];
        if (index < shapes) return itemShape(item)?.whole === true;
        const color = item?.getItemType() === "color" ? colorCode(item.color) : null;
        return dyeHue(color) !== null;
    }
}
export function installMachineSystem(mod: Engine): void {
    mod.modInterface.registerComponent(MachineComponent);
    mod.modInterface.registerGameSystem({ id: "twelvefoldMachines", systemClass: MachineSystem, before: "belt" });
    // 电路实体使用与原版四染、过滤器相同的缺信号图标与闪烁方式。
    patch(mod, game.ItemProcessorOverlaysSystem, "drawChunk", function (original, args) {
        const result = original(...args), [parameters, chunk] = args;
        for (const entity of chunk.containedEntitiesByLayer.regular) {
            if (!["templateCut", "templateErase"].includes(machineOf(entity)?.kind ?? "") || this.drawnUids.has(entity.uid)) continue;
            this.drawnUids.add(entity.uid);
            this.drawConnectedSlotRequirement(parameters, entity, { drawIfFalse: true });
        }
        return result;
    });
}
