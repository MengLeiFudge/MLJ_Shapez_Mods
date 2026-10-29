import { MACHINES, type MachineSpec } from "../domain/content.ts";
import { OPERATION_ARITY } from "../domain/operations.ts";

export type Side = "top" | "right" | "bottom" | "left";
/** 顺序就是加工/信号索引；镜像只移动坐标和方向，不重排角色。 */
export interface RolePort { role: string; x: number; y: number; side: Side; filter?: string }
export interface NodeSpec { kind: string; stage: number; inputs: readonly string[]; outputs: readonly string[]; label: string; research?: string }
export interface LogisticsSpec { kind: string; research: string; stage: number; inputs: readonly RolePort[]; outputs: readonly RolePort[]; height?: number; signal?: boolean; label: string }
export interface BuildingEntry {
    id: string; metaId: string; variant: string; layer: "regular" | "wires"; category: string;
    kind: "native" | "machine" | "logistics" | "circuit"; key: string; tip: string; label: string;
    width: number; height: number; stage: number; research?: string;
    placementLayers?: readonly ("regular" | "wires")[];
    inputs: readonly RolePort[]; outputs: readonly RolePort[]; signals: readonly RolePort[];
    machine?: MachineSpec; logistics?: LogisticsSpec; node?: NodeSpec;
}
export interface BuildingCategory { id: string; digit: number; accent: string; buildings: readonly string[]; icon?: string }
const port = (role: string, side: Side, x = 0, y = 0, filter?: string): RolePort => ({ role, side, x, y, ...(filter ? { filter } : {}) });
export const LOGISTICS: readonly LogisticsSpec[] = [
    { kind: "merge", research: "merge", stage: 2, inputs: [port("main", "bottom"), port("sideA", "left"), port("sideB", "right")], outputs: [port("product", "top")], label: "3→1" },
    { kind: "split", research: "split", stage: 2, inputs: [port("main", "bottom")], outputs: [port("straight", "top"), port("sideA", "left"), port("sideB", "right")], label: "1→3" },
    { kind: "crossing", research: "crossing", stage: 6, inputs: [port("A", "bottom"), port("B", "left")], outputs: [port("A", "top"), port("B", "right")], label: "╳" },
    { kind: "hyperline", research: "hyperlink", stage: 6, inputs: [], outputs: [], label: "⇔" },
    { kind: "hyperIn", research: "hyperlink", stage: 6, inputs: [port("main", "bottom", 0, 1), port("sideA", "left", 0, 1), port("sideB", "right", 0, 1)], outputs: [], height: 2, label: "3⇒" },
    { kind: "hyperOut", research: "hyperlink", stage: 6, inputs: [], outputs: [port("straight", "top"), port("sideA", "left"), port("sideB", "right")], height: 2, label: "⇒3" },
];
export const NODES: readonly NodeSpec[] = [
    { kind: "target1", stage: 1, inputs: [], outputs: ["shape"], label: "R" },
    { kind: "analyzePiece", stage: 1, inputs: ["shape"], outputs: ["shape"], label: "◇" },
    { kind: "analyzeColor", stage: 1, inputs: ["shape"], outputs: ["color"], label: "●" },
    { kind: "analyzeSeam", stage: 1, inputs: ["shape"], outputs: ["boolean"], label: "│" },
    { kind: "simulateRotate", stage: 1, inputs: ["shape"], outputs: ["shape"], label: "↷" },
    { kind: "simulatePaint", stage: 1, inputs: ["shape", "color"], outputs: ["shape"], label: "RGB" },
    { kind: "simulateSeamCut", stage: 1, inputs: ["shape"], outputs: ["shape"], label: "│+" },
    { kind: "simulateSeamErase", stage: 1, inputs: ["shape"], outputs: ["shape"], label: "│−" },
    { kind: "nand", stage: 1, inputs: ["boolean", "boolean"], outputs: ["boolean"], label: "NAND" },
    { kind: "nor", stage: 1, inputs: ["boolean", "boolean"], outputs: ["boolean"], label: "NOR" },
    { kind: "xnor", stage: 1, inputs: ["boolean", "boolean"], outputs: ["boolean"], label: "XNOR" },
    { kind: "simulateTrimLeft", stage: 1, inputs: ["shape"], outputs: ["shape"], label: "◩ L" },
    { kind: "simulateTrimRight", stage: 1, inputs: ["shape"], outputs: ["shape"], label: "R ◪" },
    { kind: "maskColor", stage: 1, inputs: ["shape", "color"], outputs: ["shape"], label: "RGB∈" },
    { kind: "maskSeams", stage: 1, inputs: ["shape"], outputs: ["shape"], label: "│?" },
    { kind: "maskAnd", stage: 1, inputs: ["shape", "shape"], outputs: ["shape"], label: "∩" },
    { kind: "maskOr", stage: 1, inputs: ["shape", "shape"], outputs: ["shape"], label: "∪" },
    { kind: "maskNot", stage: 1, inputs: ["shape"], outputs: ["shape"], label: "¬◇" },
    { kind: "maskCount", stage: 1, inputs: ["shape"], outputs: ["integer"], label: "#" },
    { kind: "integerLess", stage: 1, inputs: ["integer", "integer"], outputs: ["boolean"], label: "<" },
    { kind: "maskEdges", stage: 1, inputs: ["shape"], outputs: ["shape"], label: "◇→│" },
    { kind: "maskVertices", stage: 1, inputs: ["shape"], outputs: ["shape"], label: "│→◇" },
    { kind: "makeGeometry", stage: 1, inputs: ["shape", "shape"], outputs: ["shape"], label: "Q" },
    { kind: "makeSeams", stage: 1, inputs: ["shape", "shape"], outputs: ["shape"], label: "W" },
    { kind: "safeSeams", stage: 1, inputs: ["shape", "shape"], outputs: ["shape"], label: "≤8" },
];
export const CATEGORIES: readonly BuildingCategory[] = [
    { id: "mining", digit: 1, accent: "#c6a569", buildings: ["miner", "itemProducer", "trash"] },
    { id: "transport", digit: 2, accent: "#659fa6", buildings: ["belt", "balancer", "merger", "splitter", "merge", "split", "crossing", "tunnel1", "tunnel2", "smartTunnel", "hyperline", "hyperIn", "hyperOut", "storage", "nativeFilter", "reader"] },
    { id: "cutting", digit: 3, accent: "#c38578", buildings: ["templateCut", "templateErase", "seamCut", "seamErase", "trimLeft"] },
    { id: "rotation", digit: 4, accent: "#c38578", buildings: ["rotate", "rotate2", "rotate3", "rotate6"] },
    { id: "coloring", digit: 5, accent: "#c68da4", buildings: ["mixer", "seepPaint"] },
    { id: "wiring", digit: 6, accent: "#60ac95", buildings: ["wire", "wireSecond", "wireTunnel"] },
    { id: "control", digit: 7, accent: "#c6a569", buildings: ["nativeConstant", "lever", "nativeTransistor", "nativeDisplay", "nativeCompare"] },
    { id: "logic", digit: 8, accent: "#60ac95", icon: "logic_gate", buildings: ["nativeAnd", "nativeOr", "nativeNot", "nativeXor", "nand", "nor", "xnor", "maskAnd", "maskOr", "maskNot", "integerLess"] },
    { id: "analysis", digit: 9, accent: "#ba8baf", icon: "analyzer", buildings: ["maskColor", "maskSeams", "maskCount", "maskEdges", "maskVertices", "makeGeometry", "makeSeams", "safeSeams", "analyzePiece", "analyzeColor", "analyzeSeam", "target1", "simulateRotate", "simulateSeamCut", "simulateSeamErase", "simulateTrimLeft", "simulatePaint"] },
];
const labels: Record<string, string> = { templateCut: "Q+│", templateErase: "│−◇", seamCut: "│+", seamErase: "│−", trimLeft: "◩ L", trimRight: "R ◪", rotate: "+30°", rotateCCW: "−30°", rotate2: "+60°", rotateMinus2: "−60°", rotate3: "+90°", rotateMinus3: "−90°", rotate6: "180°", paint: "8" };
/** 两个方向共用菜单入口；加工与旧档仍使用各自的建筑编号。 */
const MENU_ALIASES: Record<string, string> = { trimRight: "trimLeft", simulateTrimRight: "simulateTrimLeft", rotateCCW: "rotate", rotateMinus2: "rotate2", rotateMinus3: "rotate3" };
const OPPOSITE_IDS: Record<string, string> = { trimLeft: "trimRight", trimRight: "trimLeft", simulateTrimLeft: "simulateTrimRight", simulateTrimRight: "simulateTrimLeft", rotate: "rotateCCW", rotateCCW: "rotate", rotate2: "rotateMinus2", rotateMinus2: "rotate2", rotate3: "rotateMinus3", rotateMinus3: "rotate3" };
/** 原版模式每个数字键固定选择首项，其余项在右侧或通过 T 选择。 */
export interface ToolbarGroup { digit: number; buildings: readonly string[] }
export const CLASSIC_GROUPS: Record<"regular" | "wires", readonly ToolbarGroup[]> = {
    regular: [
        { digit: 1, buildings: ["belt", "crossing", "hyperline", "hyperIn", "hyperOut"] },
        { digit: 2, buildings: ["balancer", "merger", "splitter", "merge", "split"] },
        { digit: 3, buildings: ["tunnel1", "tunnel2", "smartTunnel"] },
        { digit: 4, buildings: ["miner"] },
        { digit: 5, buildings: ["templateCut", "templateErase", "seamCut", "seamErase"] },
        { digit: 6, buildings: ["rotate", "rotate2", "rotate3", "rotate6"] },
        { digit: 7, buildings: ["mixer"] },
        { digit: 8, buildings: ["trimLeft"] },
        { digit: 9, buildings: ["seepPaint"] },
        { digit: 0, buildings: ["trash"] },
    ],
    wires: [
        { digit: 1, buildings: ["wire", "wireSecond"] },
        { digit: 2, buildings: ["wireTunnel"] },
        { digit: 3, buildings: ["nativeConstant"] },
        { digit: 4, buildings: ["nativeAnd", "nativeOr", "nativeNot", "nativeXor", "nand", "nor", "xnor", "maskAnd", "maskOr", "maskNot", "integerLess"] },
        { digit: 5, buildings: ["simulateRotate", "simulateSeamCut", "simulateSeamErase", "simulateTrimLeft", "simulatePaint"] },
        { digit: 6, buildings: ["maskColor", "maskSeams", "maskCount", "maskEdges", "maskVertices", "makeGeometry", "makeSeams", "safeSeams", "analyzePiece", "analyzeColor", "analyzeSeam", "target1"] },
        { digit: 7, buildings: ["nativeCompare"] },
        { digit: 8, buildings: ["nativeTransistor"] },
    ],
};
export const SHARED_TOOLS = ["storage", "reader", "lever", "nativeFilter", "nativeDisplay", "itemProducer"] as const;
const categoryOf = (id: string): string => {
    const category = CATEGORIES.find(category => category.buildings.includes(MENU_ALIASES[id] ?? id));
    if (!category) throw new Error(`Uncategorized building: ${id}`);
    return category.id;
};
const native = (id: string, metaId: string, variant = "default", width = 1, stage = 1): BuildingEntry => ({
    id, metaId, variant, width, height: 1, stage, category: categoryOf(id), kind: "native",
    layer: ["wire", "wire_tunnel", "logic_gate", "comparator", "constant_signal", "transistor"].includes(metaId) ? "wires" : "regular",
    // 原版共享栏建筑可在两个视图放置；实体仍保存在 meta.getLayer() 指定的层。
    ...(["storage", "reader", "lever", "filter", "display", "item_producer"].includes(metaId) ? { placementLayers: ["regular", "wires"] as const } : {}),
    key: `native.${id}`, tip: "tip.native", label: "",
    inputs: id === "balancer" ? [port("A", "bottom"), port("B", "bottom", 1)] : id === "merger" ? [port("main", "bottom"), port("sideA", "right")] : id === "splitter" ? [port("main", "bottom")] : [],
    outputs: id === "balancer" ? [port("A", "top"), port("B", "top", 1)] : id === "splitter" ? [port("straight", "top"), port("sideA", "right")] : id === "merger" ? [port("product", "top")] : [], signals: [],
});
const machine = (spec: MachineSpec): BuildingEntry => {
    const [count, outputs] = OPERATION_ARITY[spec.operation], dye = spec.category === "painting";
    const inputRoles = count > 1 ? ["A", "B"] : ["main"];
    const outputRoles = outputs > 1 ? ["A", "B"] : ["product"];
    return { id: spec.id, metaId: `tf_machine_${spec.id}`, variant: "default", kind: "machine", machine: spec, layer: "regular", category: categoryOf(spec.id), key: `machine.${spec.id}`, tip: `tip.${spec.operation}`, label: labels[spec.id] ?? labels[spec.operation]!, width: spec.width, height: 1, stage: spec.stage, ...(spec.research ? { research: spec.research } : {}),
        inputs: spec.id === "seepPaint" ? [port("main", "left", 0, 0, "shape"), port("dye", "top", 1, 0, "color")] : [...Array.from({ length: count }, (_, i) => port(inputRoles[i]!, "bottom", i, 0, "shape")), ...(dye ? [port("dye", "bottom", count, 0, "color")] : [])],
        outputs: spec.id === "seepPaint" ? [port("product", "right", 1)] : Array.from({ length: outputs }, (_, i) => port(outputRoles[i]!, "top", i)),
        signals: spec.operation === "templateCut" || spec.operation === "templateErase" ? [port("template", "left")] : [] };
};
/** 工具栏、注册、端口、解锁和资源均只消费这份目录。原版建筑的实际组件仍归游戏所有。 */
export const BUILDINGS: readonly BuildingEntry[] = [
    native("belt", "belt"), native("balancer", "balancer", "default", 2), native("merger", "balancer", "merger"), native("splitter", "balancer", "splitter"),
    native("tunnel1", "underground_belt"), native("tunnel2", "underground_belt", "tier2"), { ...native("storage", "storage", "default", 2), height: 2 }, native("miner", "miner"),
    native("mixer", "mixer", "default", 2), native("itemProducer", "item_producer"), native("smartTunnel", "underground_belt", "twelvefoldSmart"),
    { ...native("trash", "trash"), outputs: [], label: "×" },
    native("wire", "wire", "default", 1, 3), native("wireSecond", "wire", "second", 1, 3), native("wireTunnel", "wire_tunnel", "default", 1, 3),
    native("nativeFilter", "filter", "default", 2), native("reader", "reader"), native("nativeDisplay", "display"), native("lever", "lever"),
    native("nativeConstant", "constant_signal"), native("nativeCompare", "comparator"), native("nativeTransistor", "transistor"),
    native("nativeAnd", "logic_gate"), native("nativeOr", "logic_gate", "or"), native("nativeNot", "logic_gate", "not"), native("nativeXor", "logic_gate", "xor"),
    ...MACHINES.map(machine),
    ...LOGISTICS.map(spec => ({ id: spec.kind, metaId: `tf_logistics_${spec.kind}`, variant: "default", kind: "logistics" as const, logistics: spec, layer: "regular" as const, category: categoryOf(spec.kind), key: `machine.${spec.kind}`, tip: `tip.${spec.kind}`, label: spec.label, width: 1, height: spec.height ?? 1, stage: spec.stage, research: spec.research, inputs: spec.inputs, outputs: spec.outputs, signals: spec.signal ? [port("template", "left")] : [] })),
    ...NODES.map(spec => {
        const painter = spec.kind === "simulatePaint", gate = ["nand", "nor", "xnor"].includes(spec.kind);
        return { id: spec.kind, metaId: `tf_node_${spec.kind}`, variant: "default", kind: "circuit" as const, node: spec, layer: "wires" as const, category: categoryOf(spec.kind), key: `node.${spec.kind}`,
            tip: `tip.${spec.kind}`, label: spec.label,
            width: painter || gate ? 1 : Math.max(1, spec.inputs.length, spec.outputs.length), height: 1, stage: spec.stage, ...(spec.research ? { research: spec.research } : {}), inputs: [], outputs: [],
            signals: gate ? [port("boolean", "left"), port("boolean", "right"), port("boolean", "top")] : painter ? [port("shape", "bottom"), port("color", "right"), port("shape", "top")] : [...spec.inputs.map((role, i) => port(role, "bottom", i)), ...spec.outputs.map((role, i) => port(role, "top", i))] };
    }),
];
export const BUILDING_BY_ID = new Map(BUILDINGS.map(entry => [entry.id, entry]));
export function catalogEntry(metaId: string, variant: string): BuildingEntry | undefined {
    if (metaId === "miner") variant = "default";
    if (metaId === "balancer") variant = variant.replace("-inverse", "");
    if (metaId === "transistor" && variant === "mirrored") variant = "default";
    return BUILDINGS.find(entry => entry.metaId === metaId && entry.variant === variant);
}
/** 把吸管或 H/V 选中的反向操作定位到它的菜单入口。 */
export function toolbarEntry(entry: BuildingEntry): BuildingEntry { return BUILDING_BY_ID.get(MENU_ALIASES[entry.id] ?? entry.id)! }
/** 接口相同的左右操作通过 H/V 切换，保留当前建筑朝向。 */
export function oppositeBuilding(entry: BuildingEntry): BuildingEntry | undefined { return BUILDING_BY_ID.get(OPPOSITE_IDS[entry.id] ?? "") }
export function mirrorPort(port: RolePort, width: number, mirror: number): RolePort {
    return mirror ? { ...port, x: width - 1 - port.x, side: port.side === "left" ? "right" : port.side === "right" ? "left" : port.side } : port;
}
/** 电路层建筑和带信号接口的实体共用角标，与菜单归属无关。 */
export function isCircuitRelated(entry: BuildingEntry): boolean {
    return entry.layer === "wires" || entry.kind === "circuit" || entry.signals.length > 0 || !!entry.placementLayers?.includes("wires");
}
/** 其余原版建筑的水平接口对称，反射可由朝向表示；这些建筑另需独立镜像态。 */
const NATIVE_MIRRORS = ["merger", "splitter", "nativeTransistor", "nativeFilter", "storage", "reader", "mixer"];
export function hasMirror(entry: BuildingEntry): boolean { return entry.kind !== "native" || NATIVE_MIRRORS.includes(entry.id) }
export function mirrorChangesPorts(entry: BuildingEntry): boolean {
    if (entry.kind === "native") return NATIVE_MIRRORS.includes(entry.id);
    return [...entry.inputs, ...entry.outputs, ...entry.signals].some(port => { const mapped = mirrorPort(port, entry.width, 1); return mapped.x !== port.x || mapped.side !== port.side });
}
