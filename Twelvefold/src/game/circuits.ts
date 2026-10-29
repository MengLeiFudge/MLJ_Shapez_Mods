import { operate } from "../domain/operations.ts";
import { ring, dyeHue, type Color } from "../domain/shape.ts";
import { ALL_ANGLES, colorMask, seamMask, maskShape, shapeMask, countMask, adjacentEdges, edgeVertices, geometryTemplate, seamTemplate, safeSeams } from "../domain/templates.ts";
import { game, boolItem, inputPin, type Engine } from "./api.ts";
import { registerBuilding } from "./buildings.ts";
import { BUILDINGS, NODES, type NodeSpec } from "./catalog.ts";
import { setRolePorts } from "./components.ts";
import { progress } from "./state.ts";
import { shapeItem, itemShape, colorCode } from "./shapes.ts";
import { ScalarItem, scalar, integerValue, colorSignal } from "./signals.ts";
import { text } from "../i18n/index.ts";
export { NODES } from "./catalog.ts";

/** 虚拟加工仅保存节点类型及旋转角度，不保存电路运行记忆。 */
export class CircuitComponent extends game.Component {
    kind = "simulateRotate";
    constant: Engine = null;
    static getId(): string { return "TwelvefoldCircuit" }
    static getSchema(): Engine { return { kind: game.types.string, constant: game.types.nullable(game.typeItemSingleton) } }
    /** 同时支持原版组件克隆与 BPStrings 的普通对象探测。 */
    copyAdditionalStateTo(copy: Partial<CircuitComponent>): void { copy.kind = this.kind; copy.constant = this.constant }
}
const byKind = new Map(NODES.map(spec => [spec.kind, spec]));
export function circuitOf(entity: Engine): CircuitComponent | null { return entity.components.TwelvefoldCircuit ?? null }
/** 当前分析器、虚拟加工及补充逻辑门共用的信号求值系统。 */
export class CircuitSystem extends game.GameSystemWithFilter {
    constructor(root: Engine) { super(root, [CircuitComponent, game.WiredPinsComponent]) }
    update(): void {
        for (const entity of this.allEntities as Engine[]) {
            const circuit = circuitOf(entity)!, spec = byKind.get(circuit.kind); if (!spec) throw new Error("Unknown Twelvefold circuit");
            const outputs = progress(this.root).isBuildingUnlocked(spec.kind, this.root.hubGoals.upgradeLevels) ? this.evaluate(entity, circuit, spec) : spec.outputs.map(() => null);
            const pins = entity.components.WiredPins.slots;
            outputs.forEach((item, i) => { pins[spec.inputs.length + i].value = item });
        }
    }
    private evaluate(entity: Engine, circuit: CircuitComponent, spec: NodeSpec): Engine[] {
        const values = spec.inputs.map((_, i) => inputPin(entity, i)), a = values[0], b = values[1];
        switch (spec.kind) {
            case "simulateRotate": case "simulatePaint": case "simulateSeamCut": case "simulateSeamErase":
            case "simulateTrimLeft": case "simulateTrimRight": {
                const operation = spec.kind === "simulateRotate" ? "rotate" : spec.kind === "simulatePaint" ? "paint" : spec.kind === "simulateSeamCut" ? "seamCut"
                    : spec.kind === "simulateSeamErase" ? "seamErase" : spec.kind === "simulateTrimLeft" ? "trimLeft" : "trimRight";
                const color = b instanceof ScalarItem && b.kind === "color" ? b.value : b?.getItemType() === "color" ? colorCode(b.color) : null;
                const result = operate(operation, { shapes: [itemShape(a)],
                    steps: integerValue(circuit.constant), dye: dyeHue(color) });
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
            case "integerLess": {
                const x = integerValue(a), y = integerValue(b);
                return [x === null || y === null ? null : boolItem(x < y)];
            }
            case "maskColor": case "maskSeams": case "maskAnd": case "maskOr": case "maskNot": case "maskCount":
            case "maskEdges": case "maskVertices": case "makeGeometry": case "makeSeams": case "safeSeams": {
                const shape = itemShape(a); if (!shape?.whole) return [null];
                const selected = shapeMask(shape);
                if (spec.kind === "maskCount") return [scalar("integer", countMask(selected))];
                let mask: number;
                if (spec.kind === "maskColor") {
                    const color = b instanceof ScalarItem && b.kind === "color" ? b.value as Color : b?.getItemType() === "color" ? colorCode(b.color) : null;
                    if (color === null) return [null];
                    mask = colorMask(shape, color);
                } else if (spec.kind === "maskSeams") mask = seamMask(shape);
                else if (spec.kind === "maskNot") mask = ALL_ANGLES ^ selected;
                else if (spec.kind === "maskEdges") mask = adjacentEdges(selected);
                else if (spec.kind === "maskVertices") mask = edgeVertices(selected);
                else {
                    const other = itemShape(b); if (!other?.whole) return [null];
                    const selection = shapeMask(other);
                    if (spec.kind === "makeGeometry") return [shapeItem(this.root, geometryTemplate(shape, selection))];
                    if (spec.kind === "makeSeams") return [shapeItem(this.root, seamTemplate(shape, selection))];
                    mask = spec.kind === "maskAnd" ? selected & selection : spec.kind === "maskOr" ? selected | selection : safeSeams(shape, selection);
                }
                return [shapeItem(this.root, maskShape(mask))];
            }
            case "target1": return [shapeItem(this.root, progress(this.root).target)];
            default: throw new Error("Unsupported Twelvefold circuit");
        }
    }
}
/** 旋转配置以度数输入，以三十度步数保存。 */
export function setConstant(entity: Engine, kind: string, value: string): boolean {
    const circuit = circuitOf(entity); if (!circuit || circuit.kind !== kind || kind !== "simulateRotate") return false;
    const degrees = Number(value);
    if (!/^\d+$/.test(value) || !Number.isInteger(degrees) || degrees < 0 || degrees >= 360 || degrees % 30 !== 0) return false;
    circuit.constant = scalar("integer", degrees / 30); return true;
}
/** 角度属于建筑配置，使用原版选项对话框，不依赖规则页面。 */
function configureRotation(root: Engine, entity: Engine): void {
    const circuit = circuitOf(entity); if (circuit?.kind !== "simulateRotate") return;
    root.hud.parts.dialogs.showOptionChooser(text(root, "ui.rotationAngle"), {
        active: String((integerValue(circuit.constant) ?? 1) * 30),
        options: Array.from({ length: 12 }, (_, index) => ({ value: String(index * 30), text: `${index * 30}°`, desc: null })),
    }).optionSelected.add((degrees: string) => {
        if (entity.registered && setConstant(entity, circuit.kind, degrees)) root.signals.entityChanged.dispatch(entity);
    });
}
/** 只注册当前工具栏中的电路建筑；虚拟旋转可在放置或空闲点击时设置。 */
export function installCircuits(mod: Engine): void {
    mod.modInterface.registerComponent(CircuitComponent);
    for (const entry of BUILDINGS.filter(entry => entry.kind === "circuit")) {
        const spec = entry.node!;
        registerBuilding(mod, entry, entity => {
            entity.addComponent(new CircuitComponent());
            entity.addComponent(new game.WiredPinsComponent({ slots: [] }));
        }, (entity, mirror) => {
            const circuit = circuitOf(entity)!; circuit.kind = spec.kind;
            setRolePorts(entity, entry, mirror);
            if (spec.kind === "simulateRotate" && circuit.constant === null) circuit.constant = scalar("integer", 1);
        });
    }
    mod.modInterface.registerGameSystem({ id: "twelvefoldCircuits", systemClass: CircuitSystem, before: "logicGate" });
    mod.signals.gameInitialized.add((root: Engine) => {
        root.camera.downPreHandler.addToTop((position: Engine, button: Engine) => {
            const parts = root.hud.parts;
            if (button !== game.enumMouseButton.left || root.currentLayer !== "wires" || root.hud.hasBlockingOverlayOpen() || root.camera.getIsMapOverlayActive()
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
