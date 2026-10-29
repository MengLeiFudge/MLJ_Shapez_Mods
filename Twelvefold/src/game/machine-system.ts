import { dyeHue } from "../domain/shape.ts";
import { MACHINES } from "../domain/content.ts";
import { RESEARCH_SPEEDS } from "../domain/research.ts";
import { operate, OPERATION_ARITY } from "../domain/operations.ts";
import { game, inputPin, type Engine } from "./api.ts";
import { MachineComponent, machineOf } from "./components.ts";
import { itemShape, shapeItem, colorCode } from "./shapes.ts";
import { progress, upgradeMultiplier } from "./state.ts";
export const BASE_BELT_SPEED = RESEARCH_SPEEDS[0];
/** 待发产物交给原版出口后即可加工下一批；出料动画并行推进，堵塞时最多保留一批待发产物。 */
export class MachineSystem extends game.GameSystemWithFilter {
    constructor(root: Engine) { super(root, [MachineComponent]) }
    update(): void {
        const state = progress(this.root), delta = this.root.dynamicTickrate.deltaSeconds;
        for (const entity of this.allEntities as Engine[]) {
            const machine = machineOf(entity)!, spec = MACHINES.find(item => item.id === machine.kind);
            if (!spec || !state.isBuildingUnlocked(spec.id, this.root.hubGoals.upgradeLevels)) continue;
            const ejector = entity.components.ItemEjector;
            if (!machine.outputs.some(Boolean)) {
                const [shapeCount] = OPERATION_ARITY[spec.operation];
                const color = spec.category === "painting" ? colorCode(machine.inputs[shapeCount]?.color) : null;
                const result = operate(spec.operation, { shapes: machine.inputs.slice(0, shapeCount).map(itemShape), dye: dyeHue(color), steps: spec.steps,
                    template: itemShape(inputPin(entity, 0)) });
                if (!result.canProcess) { machine.progress = 0; continue }
                machine.inputs.fill(null); machine.outputs = result.products.map(product => product ? shapeItem(this.root, product) : null);
                machine.progress = Math.max(0, machine.progress - 1);
            }
            if (machine.progress < 1) machine.progress += delta * BASE_BELT_SPEED * spec.ratio * upgradeMultiplier(this.root, spec.category);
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
        if (!spec || !progress(this.root).isBuildingUnlocked(spec.id, this.root.hubGoals.upgradeLevels)) return false;
        const [shapes] = OPERATION_ARITY[spec.operation];
        if (index < shapes) return itemShape(item)?.whole === true;
        const color = item?.getItemType() === "color" ? colorCode(item.color) : null;
        return dyeHue(color) !== null;
    }
}
export function installMachineSystem(mod: Engine): void {
    mod.modInterface.registerComponent(MachineComponent);
    mod.modInterface.registerGameSystem({ id: "twelvefoldMachines", systemClass: MachineSystem, before: "belt" });
}
