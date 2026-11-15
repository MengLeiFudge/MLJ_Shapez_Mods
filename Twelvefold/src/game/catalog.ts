import { MACHINES, type MachineSpec } from "../domain/content.ts";
import { OPERATION_ARITY } from "../domain/operations.ts";

export type Side = "top" | "right" | "bottom" | "left";
/** 顺序就是加工/信号索引；镜像只移动坐标和方向，不重排角色。 */
export interface RolePort { role: string; x: number; y: number; side: Side; filter?: string }
export interface NodeSpec { kind: string; inputs: readonly string[]; outputs: readonly string[]; label: string }
export interface LogisticsSpec { kind: string; inputs: readonly RolePort[]; outputs: readonly RolePort[]; height?: number; signal?: boolean; label: string }
export interface BuildingEntry {
    id: string; metaId: string; variant: string; layer: "regular" | "wires";
    kind: "native" | "machine" | "logistics" | "circuit"; key: string; tip: string; label: string;
    width: number; height: number;
    placementLayers?: readonly ("regular" | "wires")[];
    inputs: readonly RolePort[]; outputs: readonly RolePort[]; signals: readonly RolePort[];
    machine?: MachineSpec; logistics?: LogisticsSpec; node?: NodeSpec;
}

const port = (role: string, side: Side, x = 0, y = 0, filter?: string): RolePort => ({ role, side, x, y, ...(filter ? { filter } : {}) });
export const LOGISTICS: readonly LogisticsSpec[] = [
    { kind: "merge", inputs: [port("main", "bottom"), port("sideA", "left"), port("sideB", "right")], outputs: [port("product", "top")], label: "3→1" },
    { kind: "split", inputs: [port("main", "bottom")], outputs: [port("straight", "top"), port("sideA", "left"), port("sideB", "right")], label: "1→3" },
    { kind: "crossing", inputs: [port("A", "bottom"), port("B", "left")], outputs: [port("A", "top"), port("B", "right")], label: "╳" },
    { kind: "hyperline", inputs: [], outputs: [], label: "⇔" },
    { kind: "hyperIn", inputs: [port("main", "bottom", 0, 1), port("sideA", "left", 0, 1), port("sideB", "right", 0, 1)], outputs: [], height: 2, label: "3⇒" },
    { kind: "hyperOut", inputs: [], outputs: [port("straight", "top"), port("sideA", "left"), port("sideB", "right")], height: 2, label: "⇒3" },
];
export const NODES: readonly NodeSpec[] = [
    { kind: "target1", inputs: [], outputs: ["shape"], label: "R" },
    { kind: "target2", inputs: [], outputs: ["shape"], label: "RⅡ" },
    { kind: "analyzePiece", inputs: ["shape"], outputs: ["shape"], label: "◇" },
    { kind: "analyzeColor", inputs: ["shape"], outputs: ["color"], label: "●" },
    { kind: "analyzeSeam", inputs: ["shape"], outputs: ["boolean"], label: "│" },
    { kind: "simulateRotate", inputs: ["shape"], outputs: ["shape"], label: "↷" },
    { kind: "simulatePaint", inputs: ["shape", "color"], outputs: ["shape"], label: "RGB" },
    { kind: "simulateTemplateCut", inputs: ["shape", "template"], outputs: ["shape"], label: "Q+│" },
    { kind: "simulateTemplateErase", inputs: ["shape", "template"], outputs: ["shape"], label: "│−◇" },
    { kind: "simulateSeamCut", inputs: ["shape"], outputs: ["shape"], label: "│+" },
    { kind: "simulateSeamErase", inputs: ["shape"], outputs: ["shape"], label: "│−" },
    { kind: "nand", inputs: ["boolean", "boolean"], outputs: ["boolean"], label: "NAND" },
    { kind: "nor", inputs: ["boolean", "boolean"], outputs: ["boolean"], label: "NOR" },
    { kind: "xnor", inputs: ["boolean", "boolean"], outputs: ["boolean"], label: "XNOR" },
    { kind: "simulateTrimLeft", inputs: ["shape"], outputs: ["shape"], label: "◩ L" },
    { kind: "simulateTrimRight", inputs: ["shape"], outputs: ["shape"], label: "R ◪" },
    { kind: "maskColor", inputs: ["shape", "color"], outputs: ["shape"], label: "●" },
    { kind: "maskPiece", inputs: ["shape", "shape"], outputs: ["shape"], label: "◇" },
    { kind: "maskSeams", inputs: ["shape"], outputs: ["shape"], label: "│" },
    { kind: "maskAnd", inputs: ["shape", "shape"], outputs: ["shape"], label: "∩" },
    { kind: "maskOr", inputs: ["shape", "shape"], outputs: ["shape"], label: "∪" },
    { kind: "maskNot", inputs: ["shape"], outputs: ["shape"], label: "¬" },
    { kind: "makeSeams", inputs: ["shape", "shape"], outputs: ["shape"], label: "◇│" },
    { kind: "safeSeams", inputs: ["shape", "shape"], outputs: ["shape"], label: "≤8" },
    { kind: "makeTrimLeft", inputs: ["shape", "shape"], outputs: ["shape"], label: "◇◩L" },
    { kind: "makeTrimRight", inputs: ["shape", "shape"], outputs: ["shape"], label: "R◪◇" },
    { kind: "restoreCorners", inputs: ["shape", "shape"], outputs: ["shape"], label: "◇→E" },
    { kind: "compareGreater", inputs: ["quantity", "quantity"], outputs: ["boolean"], label: ">" },
    { kind: "compareLess", inputs: ["quantity", "quantity"], outputs: ["boolean"], label: "<" },
];

const COMPACT_NODES = ["maskColor", "maskAnd", "maskOr", "makeSeams", "safeSeams", "makeTrimLeft", "makeTrimRight", "restoreCorners"];
const labels: Record<string, string> = { templateCut: "Q+│", templateErase: "│−◇", seamCut: "│+", seamErase: "│−", trimLeft: "◩ L", trimRight: "R ◪", rotate: "+30°", rotateCCW: "−30°", rotate2: "+60°", rotateMinus2: "−60°", rotate3: "+90°", rotateMinus3: "−90°", rotate4: "+120°", rotateMinus4: "−120°", rotate5: "+150°", rotateMinus5: "−150°", rotate6: "180°", paint: "8" };
const OPPOSITE_IDS: Record<string, string> = { trimLeft: "trimRight", trimRight: "trimLeft", simulateTrimLeft: "simulateTrimRight", simulateTrimRight: "simulateTrimLeft", makeTrimLeft: "makeTrimRight", makeTrimRight: "makeTrimLeft", compareGreater: "compareLess", compareLess: "compareGreater", rotate: "rotateCCW", rotateCCW: "rotate", rotate2: "rotateMinus2", rotateMinus2: "rotate2", rotate3: "rotateMinus3", rotateMinus3: "rotate3", rotate4: "rotateMinus4", rotateMinus4: "rotate4", rotate5: "rotateMinus5", rotateMinus5: "rotate5" };
/** 每个数字键固定选择首项，其余项使用原版的切换变体按键。 */
export interface ToolbarGroup { digit: number; buildings: readonly string[] }
export const CLASSIC_GROUPS: Record<"regular" | "wires", readonly ToolbarGroup[]> = {
    regular: [
        { digit: 1, buildings: ["belt", "crossing"] },
        { digit: 2, buildings: ["balancer", "merge", "split"] },
        { digit: 3, buildings: ["tunnel1", "tunnel2"] },
        { digit: 4, buildings: ["miner"] },
        { digit: 5, buildings: ["trimLeft", "trimRight", "templateCut"] },
        { digit: 6, buildings: ["rotate", "rotateCCW", "rotate2", "rotateMinus2", "rotate3", "rotateMinus3", "rotate4", "rotateMinus4", "rotate5", "rotateMinus5", "rotate6"] },
        { digit: 7, buildings: ["seamCut", "seamErase", "templateErase"] },
        { digit: 8, buildings: ["hyperline", "hyperIn", "hyperOut"] },
        { digit: 9, buildings: ["seepPaint"] },
        { digit: 0, buildings: ["trash"] },
    ],
    wires: [
        { digit: 1, buildings: ["wire", "wireSecond"] },
        { digit: 2, buildings: ["wireTunnel", "wireTunnelStraight", "wireTunnelCorner"] },
        { digit: 3, buildings: ["nativeConstant", "target1", "target2"] },
        { digit: 4, buildings: ["nativeAnd", "nand", "nativeOr", "nor", "nativeNot", "nativeXor", "xnor"] },
        { digit: 5, buildings: ["simulateRotate", "simulateSeamCut", "simulateSeamErase", "simulateTrimLeft", "simulateTrimRight", "simulatePaint", "simulateTemplateCut", "simulateTemplateErase"] },
        { digit: 6, buildings: ["analyzePiece", "analyzeColor", "analyzeSeam", "maskColor", "maskPiece", "maskSeams"] },
        { digit: 7, buildings: ["maskAnd", "maskOr", "maskNot", "makeSeams", "safeSeams", "makeTrimLeft", "makeTrimRight", "restoreCorners"] },
        { digit: 8, buildings: ["nativeCompare", "compareGreater", "compareLess"] },
        { digit: 9, buildings: ["nativeTransistor"] },
    ],
};
export const SHARED_TOOLS = ["storage", "reader", "lever", "nativeFilter", "nativeDisplay", "itemProducer"] as const;
const native = (id: string, metaId: string, variant = "default", width = 1): BuildingEntry => ({
    id, metaId, variant, width, height: 1, kind: "native",
    layer: ["wire", "wire_tunnel", "logic_gate", "comparator", "constant_signal", "transistor"].includes(metaId) ? "wires" : "regular",
    // 原版共享栏建筑可在两个视图放置；实体仍保存在 meta.getLayer() 指定的层。
    ...(["storage", "reader", "lever", "filter", "display", "item_producer"].includes(metaId) ? { placementLayers: ["regular", "wires"] as const } : {}),
    key: `native.${id}`, tip: "tip.native", label: "",
    inputs: id === "balancer" ? [port("A", "bottom"), port("B", "bottom", 1)] : [],
    outputs: id === "balancer" ? [port("A", "top"), port("B", "top", 1)] : [], signals: [],
});
const machine = (spec: MachineSpec): BuildingEntry => {
    const [count, outputs] = OPERATION_ARITY[spec.operation], dye = spec.operation === "paint";
    const inputRoles = count > 1 ? ["A", "B"] : ["main"];
    const outputRoles = outputs > 1 ? ["A", "B"] : ["product"];
    return { id: spec.id, metaId: `tf_machine_${spec.id}`, variant: "default", kind: "machine", machine: spec, layer: "regular", key: `machine.${spec.id}`, tip: `tip.${spec.operation}`, label: labels[spec.id] ?? labels[spec.operation]!, width: spec.width, height: 1,
        inputs: spec.id === "seepPaint" ? [port("main", "left", 0, 0, "shape"), port("dye", "top", 1, 0, "color")] : [...Array.from({ length: count }, (_, i) => port(inputRoles[i]!, "bottom", i, 0, "shape")), ...(dye ? [port("dye", "bottom", count, 0, "color")] : [])],
        outputs: spec.id === "seepPaint" ? [port("product", "right", 1)] : Array.from({ length: outputs }, (_, i) => port(outputRoles[i]!, "top", i)),
        signals: spec.operation === "templateCut" || spec.operation === "templateErase" ? [port("template", "bottom")] : [] };
};
/** 工具栏、注册、端口、解锁和资源均只消费这份目录。原版建筑的实际组件仍归游戏所有。 */
export const BUILDINGS: readonly BuildingEntry[] = [
    native("belt", "belt"), native("balancer", "balancer", "default", 2),
    native("tunnel1", "underground_belt", "twelvefoldSmart"), native("tunnel2", "underground_belt", "twelvefoldSmart2"), { ...native("storage", "storage", "default", 2), height: 2 }, native("miner", "miner", "chainable"),
    native("itemProducer", "item_producer"),
    { ...native("trash", "trash"), outputs: [], label: "×" },
    native("wire", "wire", "default"), native("wireSecond", "wire", "second"), native("wireTunnel", "wire_tunnel", "default"),
    native("wireTunnelStraight", "wire_tunnel", "twelvefoldStraight"), native("wireTunnelCorner", "wire_tunnel", "twelvefoldCorner"),
    native("nativeFilter", "filter", "default", 2), native("reader", "reader"), native("nativeDisplay", "display"), native("lever", "lever"),
    native("nativeConstant", "constant_signal"), native("nativeCompare", "comparator"), native("nativeTransistor", "transistor"),
    native("nativeAnd", "logic_gate"), native("nativeOr", "logic_gate", "or"), native("nativeNot", "logic_gate", "not"), native("nativeXor", "logic_gate", "xor"),
    ...MACHINES.map(machine),
    ...LOGISTICS.map(spec => ({ id: spec.kind, metaId: `tf_logistics_${spec.kind}`, variant: "default", kind: "logistics" as const, logistics: spec, layer: "regular" as const, key: `machine.${spec.kind}`, tip: `tip.${spec.kind}`, label: spec.label, width: 1, height: spec.height ?? 1, inputs: spec.inputs, outputs: spec.outputs, signals: spec.signal ? [port("template", "left")] : [] })),
    ...NODES.map(spec => {
        const gate = ["nand", "nor", "xnor", "maskAnd", "maskOr", "compareGreater", "compareLess"].includes(spec.kind);
        const sideInput = spec.inputs.length === 2 && !gate;
        return { id: spec.kind, metaId: `tf_node_${spec.kind}${COMPACT_NODES.includes(spec.kind) ? "_compact" : ""}`, variant: "default", kind: "circuit" as const, node: spec, layer: "wires" as const, key: `node.${spec.kind}`,
            tip: `tip.${spec.kind}`, label: spec.label,
            width: sideInput || gate ? 1 : Math.max(1, spec.inputs.length, spec.outputs.length), height: 1, inputs: [], outputs: [],
            signals: gate ? [port(spec.inputs[0]!, "left"), port(spec.inputs[1]!, "right"), port(spec.outputs[0]!, "top")] : sideInput ? [port(spec.inputs[0]!, "bottom"), port(spec.inputs[1]!, "right"), port(spec.outputs[0]!, "top")] : [...spec.inputs.map((role, i) => port(role, "bottom", i)), ...spec.outputs.map((role, i) => port(role, "top", i))] };
    }),
];
export const BUILDING_BY_ID = new Map(BUILDINGS.map(entry => [entry.id, entry]));
export function catalogEntry(metaId: string, variant: string): BuildingEntry | undefined {
    if (metaId === "transistor" && variant === "mirrored") variant = "default";
    return BUILDINGS.find(entry => entry.metaId === metaId && entry.variant === variant);
}

/** 接口相同的左右操作通过 H/V 切换，保留当前建筑朝向。 */
export function oppositeBuilding(entry: BuildingEntry): BuildingEntry | undefined { return BUILDING_BY_ID.get(OPPOSITE_IDS[entry.id] ?? "") }
export function mirrorPort(port: RolePort, entry: BuildingEntry, mirror: number): RolePort {
    if (!mirror) return port;
    // 原版染色器镜像保留物料流向，只把染料入口从上侧换到下侧。
    if (entry.id === "seepPaint") return { ...port, side: port.side === "top" ? "bottom" : port.side === "bottom" ? "top" : port.side };
    return { ...port, x: entry.width - 1 - port.x, side: port.side === "left" ? "right" : port.side === "right" ? "left" : port.side };
}
/** 电路层建筑和带信号接口的实体共用角标，与菜单归属无关。 */
export function isCircuitRelated(entry: BuildingEntry): boolean {
    return entry.layer === "wires" || entry.kind === "circuit" || entry.signals.length > 0 || !!entry.placementLayers?.includes("wires");
}
/** 其余原版建筑的水平接口对称，反射可由朝向表示；这些建筑另需独立镜像态。 */
const NATIVE_MIRRORS = ["nativeTransistor", "nativeFilter", "storage", "reader"];
export function hasMirror(entry: BuildingEntry): boolean { return entry.kind !== "native" || NATIVE_MIRRORS.includes(entry.id) }
export function mirrorChangesPorts(entry: BuildingEntry): boolean {
    // 按接口和运算判定；反射与原态或旋转态等价、或已有独立相反机型时不重复列出。
    if (["merge", "split", "crossing", "hyperIn", "hyperOut", "reader", "nand", "nor", "xnor", "maskAnd", "maskOr", "compareGreater", "compareLess"].includes(entry.id)) return false;
    if (entry.kind === "native") return NATIVE_MIRRORS.includes(entry.id);
    return [...entry.inputs, ...entry.outputs, ...entry.signals].some(port => { const mapped = mirrorPort(port, entry, 1); return mapped.x !== port.x || mapped.y !== port.y || mapped.side !== port.side });
}
