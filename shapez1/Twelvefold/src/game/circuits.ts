import { operate } from "../domain/operations.ts";
import { dyeHue, type Color } from "../domain/shape.ts";
import { ALL_ANGLES, angleMask, colorMask, seamMask, maskShape, shapeMask, seamTemplate, safeSeams, trimCorners, geometryTemplate } from "../domain/templates.ts";
import { game, boolItem, inputPin, type Engine } from "./api.ts";
import { registerBuilding } from "./buildings.ts";
import { BUILDINGS, NODES, type NodeSpec } from "./catalog.ts";
import { setRolePorts } from "./components.ts";
import { progress, isBuildingUnlocked } from "./state.ts";
import { shapeItem, itemShape, colorCode } from "./shapes.ts";
import { signalQuantity } from "./signals.ts";

/** 电路仅保存节点类型。旋转方向由建筑类型决定。 */
export class CircuitComponent extends game.Component {
    kind = "";
    static getId(): string { return "TwelvefoldCircuit" }
    static getSchema(): Engine { return { kind: game.types.string } }
    deserialize(data: Engine, root: Engine): string | undefined {
        if (!byKind.has(data.kind)) return "Invalid Twelvefold circuit kind";
        return super.deserialize(data, root);
    }
    /** 同时支持原版组件克隆与 BPStrings 的普通对象探测。 */
    copyAdditionalStateTo(copy: Partial<CircuitComponent>): void { copy.kind = this.kind }
}
const byKind = new Map(NODES.map(spec => [spec.kind, spec]));
/** 求值并更新当前电路建筑的输出引脚。 */
export class CircuitSystem extends game.GameSystemWithFilter {
    constructor(root: Engine) { super(root, [CircuitComponent, game.WiredPinsComponent]) }
    update(): void {
        for (const entity of this.allEntities as Engine[]) {
            const circuit: CircuitComponent = entity.components.TwelvefoldCircuit, spec = byKind.get(circuit.kind);
            if (!spec) throw new Error("Unknown Twelvefold circuit");
            const outputs = isBuildingUnlocked(this.root, spec.kind) ? this.evaluate(entity, spec) : spec.outputs.map(() => null);
            const pins = entity.components.WiredPins.slots;
            outputs.forEach((item, i) => { pins[spec.inputs.length + i].value = item });
        }
    }
    private evaluate(entity: Engine, spec: NodeSpec): Engine[] {
        const values = spec.inputs.map((_, i) => inputPin(entity, i)), a = values[0], b = values[1];
        switch (spec.kind) {
            case "simulateRotateCW": case "simulateRotateCCW": case "simulatePaint": case "simulateTemplateCut": case "simulateTemplateErase": {
                const rotating = spec.kind === "simulateRotateCW" || spec.kind === "simulateRotateCCW";
                const operation = rotating ? "rotate" : spec.kind === "simulatePaint" ? "paint" : spec.kind === "simulateTemplateCut" ? "templateCut" : "templateErase";
                const color = b?.getItemType() === "color" ? colorCode(b.color) : null;
                const result = operate(operation, { shapes: [itemShape(a)],
                    steps: spec.kind === "simulateRotateCCW" ? -1 : 1, dye: dyeHue(color), template: itemShape(b) });
                const product = result.canProcess ? result.products[0] : null;
                return [product ? shapeItem(this.root, product) : null];
            }
            case "nand": case "nor": case "xnor": {
                // 与原版门一致：无信号和布尔 false 为假，其他物品信号为真。
                const x = game.isTruthyItem(a), y = game.isTruthyItem(b);
                return [boolItem(spec.kind === "nand" ? !(x && y) : spec.kind === "nor" ? !(x || y) : x === y)];
            }
            case "compareGreater": case "compareLess": {
                const left = signalQuantity(a), right = signalQuantity(b);
                return [left === null || right === null ? null : boolItem(spec.kind === "compareGreater" ? left > right : left < right)];
            }
            case "maskColor": case "maskPiece": case "maskSeams": case "maskAnd": case "maskOr": case "maskNot":
            case "makeSeams": case "safeSeams": case "makeTrimLeft": case "makeTrimRight": case "geometryTemplate": case "maskContains": {
                const shape = itemShape(a); if (!shape?.whole) return [null];
                const selected = shapeMask(shape);
                const outputMask = (mask: number): Engine[] => [shapeItem(this.root, maskShape(mask))];
                if (spec.kind === "maskColor") {
                    const color = b?.getItemType() === "color" ? colorCode(b.color) : null;
                    return color === null ? [null] : outputMask(colorMask(shape, color as Color));
                }
                if (spec.kind === "maskSeams") return outputMask(seamMask(shape));
                if (spec.kind === "maskNot") return outputMask(ALL_ANGLES ^ selected);
                if (spec.kind === "maskPiece") {
                    const piece = itemShape(b)?.layers[0]?.[0]?.piece;
                    return piece ? outputMask(angleMask(i => shape.layers[0]![i]!.piece === piece)) : [null];
                }
                const template = itemShape(b); if (!template?.whole) return [null];
                const mask = shapeMask(template);
                if (spec.kind === "makeSeams") return [shapeItem(this.root, seamTemplate(shape, mask))];
                if (spec.kind === "safeSeams") return outputMask(safeSeams(shape, mask));
                if (spec.kind === "makeTrimLeft" || spec.kind === "makeTrimRight") return [shapeItem(this.root, trimCorners(shape, mask, spec.kind === "makeTrimLeft" ? "left" : "right"))];
                if (spec.kind === "geometryTemplate") return [shapeItem(this.root, geometryTemplate(shape, mask))];
                if (spec.kind === "maskContains") return [boolItem((selected & mask) === mask)];
                return outputMask(spec.kind === "maskAnd" ? selected & mask : selected | mask);
            }
            case "target1": return [shapeItem(this.root, progress(this.root).target)];
            case "target2": return [shapeItem(this.root, progress(this.root).secondTarget)];
            default: throw new Error("Unsupported Twelvefold circuit");
        }
    }
}
/** 注册当前目录中的电路建筑。 */
export function installCircuits(mod: Engine): void {
    mod.modInterface.registerComponent(CircuitComponent);
    for (const entry of BUILDINGS.filter(entry => entry.kind === "circuit")) {
        registerBuilding(mod, entry, entity => {
            const circuit = new CircuitComponent();
            circuit.kind = entry.id;
            entity.addComponent(circuit);
            entity.addComponent(new game.WiredPinsComponent({ slots: [] }));
        }, (entity, mirror) => setRolePorts(entity, entry, mirror));
    }
    mod.modInterface.registerGameSystem({ id: "twelvefoldCircuits", systemClass: CircuitSystem, before: "logicGate" });
}
