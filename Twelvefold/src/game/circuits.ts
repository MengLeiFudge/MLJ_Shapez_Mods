import { operate } from "../domain/operations.ts";
import { ring, dyeHue, mod12, type Color } from "../domain/shape.ts";
import { ALL_ANGLES, angleMask, colorMask, seamMask, maskShape, shapeMask, countMask, adjacentEdges, edgeVertices, geometryTemplate, seamTemplate, safeSeams } from "../domain/templates.ts";
import { game, boolItem, inputPin, type Engine } from "./api.ts";
import { registerBuilding } from "./buildings.ts";
import { BUILDINGS, NODES, LEGACY_NODES, LEGACY_CIRCUITS, type NodeSpec } from "./catalog.ts";
import { setRolePorts } from "./components.ts";
import { progress, isBuildingUnlocked } from "./state.ts";
import { shapeItem, itemShape, colorCode } from "./shapes.ts";
import { ScalarItem, signalQuantity, colorSignal } from "./signals.ts";
import { text } from "../i18n/index.ts";
export { NODES } from "./catalog.ts";

/** 虚拟加工仅保存节点类型及旋转角度，不保存电路运行记忆。 */
export class CircuitComponent extends game.Component {
    kind = "simulateRotate";
    steps = 1;
    static getId(): string { return "TwelvefoldCircuit" }
    static getSchema(): Engine { return { kind: game.types.string, steps: game.types.uint } }
    /** 原版先静态校验组件，再调用 deserialize；旧档尚无 steps 字段。 */
    static verify(data: Engine): string | undefined { return super.verify({ ...data, steps: data.steps ?? 1 }) }
    deserialize(data: Engine, root: Engine): string | undefined {
        // 旧旋转角度属于配置，不经过物品解析，避免变成选区数量。
        const old = data.constant?.$ === "twelvefold_scalar" && /^integer:-?\d+$/.test(data.constant.data) ? Number(data.constant.data.slice(8)) : 1;
        const steps = data.steps ?? (Number.isSafeInteger(old) ? mod12(old) : 1);
        if (!Number.isInteger(steps) || steps < 0 || steps > 11) return "Invalid Twelvefold rotation steps";
        return super.deserialize({ kind: data.kind === "integerLess" ? "compareLess" : data.kind, steps }, root);
    }
    /** 同时支持原版组件克隆与 BPStrings 的普通对象探测。 */
    copyAdditionalStateTo(copy: Partial<CircuitComponent>): void { copy.kind = this.kind; copy.steps = this.steps }
}
const byKind = new Map([...NODES, ...LEGACY_NODES].map(spec => [spec.kind, spec]));
export function circuitOf(entity: Engine): CircuitComponent | null { return entity.components.TwelvefoldCircuit ?? null }
/** 当前分析器、虚拟加工及补充逻辑门共用的信号求值系统。 */
export class CircuitSystem extends game.GameSystemWithFilter {
    constructor(root: Engine) { super(root, [CircuitComponent, game.WiredPinsComponent]) }
    update(): void {
        for (const entity of this.allEntities as Engine[]) {
            const circuit = circuitOf(entity)!, spec = byKind.get(circuit.kind); if (!spec) throw new Error("Unknown Twelvefold circuit");
            const outputs = isBuildingUnlocked(this.root, spec.kind) ? this.evaluate(entity, circuit, spec) : spec.outputs.map(() => null);
            const pins = entity.components.WiredPins.slots;
            outputs.forEach((item, i) => { pins[spec.inputs.length + i].value = item });
        }
    }
    private evaluate(entity: Engine, circuit: CircuitComponent, spec: NodeSpec): Engine[] {
        const values = spec.inputs.map((_, i) => inputPin(entity, i)), a = values[0], b = values[1];
        switch (spec.kind) {
            case "simulateRotate": case "simulatePaint": case "simulateSeamCut": case "simulateSeamErase":
            case "simulateTrimLeft": case "simulateTrimRight": case "simulateTemplateCut": case "simulateTemplateErase": {
                const operation = spec.kind === "simulateRotate" ? "rotate" : spec.kind === "simulatePaint" ? "paint" : spec.kind === "simulateSeamCut" ? "seamCut"
                    : spec.kind === "simulateSeamErase" ? "seamErase" : spec.kind === "simulateTrimLeft" ? "trimLeft" : spec.kind === "simulateTrimRight" ? "trimRight"
                    : spec.kind === "simulateTemplateCut" ? "templateCut" : "templateErase";
                const color = b instanceof ScalarItem && b.kind === "color" ? b.value : b?.getItemType() === "color" ? colorCode(b.color) : null;
                const result = operate(operation, { shapes: [itemShape(a)],
                    steps: circuit.steps, dye: dyeHue(color), template: itemShape(b) });
                const product = result.canProcess ? result.products[0] : null;
                return [product ? shapeItem(this.root, product) : null];
            }
            case "analyzePiece": case "analyzeColor": case "analyzeSeam": {
                const slot = itemShape(a)?.layers[0]?.[0];
                if (!slot) return [null];
                return [spec.kind === "analyzePiece" ? shapeItem(this.root, ring(slot.piece)) : spec.kind === "analyzeColor" ? colorSignal(slot.color) : boolItem(slot.seam)];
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
            case "makeSeams": case "safeSeams": case "maskCount": case "maskEdges": case "maskVertices": case "makeGeometry": {
                const shape = itemShape(a); if (!shape?.whole) return [null];
                const selected = shapeMask(shape);
                const outputMask = (mask: number): Engine[] => [shapeItem(this.root, maskShape(mask))];
                if (spec.kind === "maskColor") {
                    const color = b instanceof ScalarItem && b.kind === "color" ? b.value : b?.getItemType() === "color" ? colorCode(b.color) : null;
                    return color === null ? [null] : outputMask(colorMask(shape, color as Color));
                }
                if (spec.kind === "maskSeams") return outputMask(seamMask(shape));
                if (spec.kind === "maskNot") return outputMask(ALL_ANGLES ^ selected);
                if (spec.kind === "maskCount") return outputMask((1 << countMask(selected)) - 1);
                if (spec.kind === "maskEdges") return outputMask(adjacentEdges(selected));
                if (spec.kind === "maskVertices") return outputMask(edgeVertices(selected));
                if (spec.kind === "maskPiece") {
                    const piece = b instanceof ScalarItem && b.kind === "piece" ? b.value : itemShape(b)?.layers[0]?.[0]?.piece;
                    return piece ? outputMask(angleMask(i => shape.layers[0]![i]!.piece === piece)) : [null];
                }
                const template = itemShape(b); if (!template?.whole) return [null];
                const mask = shapeMask(template);
                if (spec.kind === "makeSeams") return [shapeItem(this.root, seamTemplate(shape, mask))];
                if (spec.kind === "makeGeometry") return [shapeItem(this.root, geometryTemplate(shape, mask))];
                if (spec.kind === "safeSeams") return outputMask(safeSeams(shape, mask));
                return outputMask(spec.kind === "maskAnd" ? selected & mask : selected | mask);
            }
            case "target1": return [shapeItem(this.root, progress(this.root).target)];
            case "target2": return [shapeItem(this.root, progress(this.root).secondTarget)];
            default: throw new Error("Unsupported Twelvefold circuit");
        }
    }
}
/** 旋转配置以度数输入，以三十度步数保存。 */
export function setConstant(entity: Engine, kind: string, value: string): boolean {
    const circuit = circuitOf(entity); if (!circuit || circuit.kind !== kind || kind !== "simulateRotate") return false;
    const degrees = Number(value);
    if (!/^\d+$/.test(value) || !Number.isInteger(degrees) || degrees < 0 || degrees >= 360 || degrees % 30 !== 0) return false;
    circuit.steps = degrees / 30; return true;
}
/** 角度属于建筑配置，使用原版选项对话框，不依赖规则页面。 */
function configureRotation(root: Engine, entity: Engine): void {
    const circuit = circuitOf(entity); if (circuit?.kind !== "simulateRotate") return;
    root.hud.parts.dialogs.showOptionChooser(text(root, "ui.rotationAngle"), {
        active: String(circuit.steps * 30),
        options: Array.from({ length: 12 }, (_, index) => ({ value: String(index * 30), text: `${index * 30}°`, desc: null })),
    }).optionSelected.add((degrees: string) => {
        if (entity.registered && setConstant(entity, circuit.kind, degrees)) root.signals.entityChanged.dispatch(entity);
    });
}
/** 当前电路与旧档布局共用求值逻辑；兼容布局不加入菜单。 */
export function installCircuits(mod: Engine): void {
    mod.modInterface.registerComponent(CircuitComponent);
    for (const entry of [...BUILDINGS.filter(entry => entry.kind === "circuit"), ...LEGACY_CIRCUITS]) {
        const spec = entry.node!;
        registerBuilding(mod, entry, entity => {
            entity.addComponent(new CircuitComponent());
            entity.addComponent(new game.WiredPinsComponent({ slots: [] }));
        }, (entity, mirror) => {
            const circuit = circuitOf(entity)!; circuit.kind = spec.kind;
            setRolePorts(entity, entry, mirror);
        });
    }
    mod.modInterface.registerGameSystem({ id: "twelvefoldCircuits", systemClass: CircuitSystem, before: "logicGate" });
    mod.signals.gameInitialized.add((root: Engine) => {
        root.camera.downPreHandler.addToTop((position: Engine, button: Engine) => {
            const parts = root.hud.parts;
            if (button !== game.enumMouseButton.left || root.currentLayer !== "wires" || root.hud.hasBlockingOverlayOpen() || root.camera.getIsMapOverlayActive()
                || root.keyMapper.getBinding(game.KEYMAPPINGS.massSelect.massSelectStart).pressed
                || parts.buildingPlacer.currentMetaBuilding.get() || parts.blueprintPlacer.currentBlueprint.get()
                || parts.massSelector.currentSelectionStartWorld || parts.massSelector.selectedUids.size) return;
            const tile = root.camera.screenToWorld(position).toTileSpace(), entity = root.map.getTileContent(tile, "wires");
            if (entity && circuitOf(entity)?.kind === "simulateRotate") { configureRotation(root, entity); return game.STOP_PROPAGATION }
        });
        root.signals.entityManuallyPlaced.add((entity: Engine) => {
            if (circuitOf(entity)?.kind === "simulateRotate") configureRotation(root, entity);
        });
    });
}
