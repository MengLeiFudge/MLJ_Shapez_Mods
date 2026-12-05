import { metadata, type Engine } from "./api.ts";
import type { Progress } from "../domain/progress.ts";
import { GENERATOR_VERSION } from "../domain/orders.ts";
import { FREEPLAY_BOOST_SPEED } from "../domain/speed.ts";
import { BUILDINGS, type BuildingEntry } from "./catalog.ts";
import { MOD_ID, isBuildingUnlocked, peekProgress } from "./state.ts";
import { buildingNameZh } from "../i18n/index.ts";
import { operate, OPERATION_ARITY, type Operation } from "../domain/operations.ts";
import { Shape, dyeHue, type Dye } from "../domain/shape.ts";
import { machineOf } from "./components.ts";
import { colorCode } from "./shapes.ts";

/**
 * MCP 桥读取用的只读适配器：只在安装时写一次全局注册表，读取概览不改动游戏状态，也不订阅信号或加载资源。
 * 字段与 `Shapez1-MCP` 的适配器合同对齐，改协议时两边同步。
 */
export const ADAPTER_API_VERSION = 1;
export const PREDICT_API_VERSION = 1;

export interface OverviewGoal {
    /** 稳定目标 ID：主线 `campaign.<里程碑>.<序号>`，自由模式按生成器版本、路线与订单号标识。 */
    goalId: string;
    shape: string;
    required: number;
    delivered: number;
    completed: boolean;
}

export interface OverviewRateEntry {
    buildingId: string;
    variant: string;
    nameZh: string | null;
    itemsPerSecond: number | null;
    /** 一条基准带能供满的机器数；运输建筑不按此口径记。 */
    machinesPerBelt: number | null;
    source: string;
}

export interface Overview {
    goals: {
        coverage: "milestone";
        /** 目标表身份；目标定义变化时同步变化。 */
        milestoneVersion: string;
        goals: OverviewGoal[];
    };
    rates: {
        unit: "items/game_second";
        beltItemsPerSecond: number | null;
        source: string;
        entries: OverviewRateEntry[];
    };
}

export interface McpAdapter {
    apiVersion: number;
    modVersion: string;
    predictApiVersion: number;
    evaluateApiVersion: number;
    getOverview(root: Engine): Overview | null;
    describeMachine(root: Engine, entity: Engine): MachineDescriptor | null;
    /** 不依赖游戏状态的配方描述；主会话据此补齐染料与模板后再调用 `evaluate`。 */
    describeRecipeMachine(buildingId: string, variant?: string): RecipeDescriptor | null;
    evaluate(spec: EvaluateSpec, inputs: readonly (EvaluateItem | null)[], signals?: EvaluateSignals | null): EvaluateResult;
}

/** MCP 描述的机器配置：只读快照，速率口径与 `MachineSystem` 相同（带速 × MachineSpec.ratio）。 */
export interface MachineDescriptor {
    buildingId: string;
    variant: string;
    operation: Operation;
    steps?: number;
    batchesPerSecond: number;
    inputs: { slot: number; role: "shape" | "color"; count: number }[];
    outputs: { slot: number; count: number }[];
    signalSlots?: { slot: number; role: "template" }[];
}

export type EvaluateKind = "shape" | "color";
export interface EvaluateItem { kind: EvaluateKind; key: string }
export interface EvaluateSignals { template?: string }
/** 无 root 的机器配方：每个输入槽的角色，以及是否需要 `signals.template`。 */
export interface RecipeDescriptor {
    inputs: { slot: number; role: EvaluateKind }[];
    template?: boolean;
}
export interface EvaluateOutput { slot: number; kind: EvaluateKind; key: string; count: number }
export interface EvaluateError { code: string; message: string; slot?: number }
export interface EvaluateResult { outputs: EvaluateOutput[]; error?: EvaluateError }

/** 与 `describeMachine` 输出的字段同形；`buildingId` 也可传目录 `id` 或 `key`，`variant` 严格匹配目录变体。 */
export interface EvaluateSpec { buildingId?: string; variant?: string; operation?: string; steps?: number }

const round = (value: number): number => Math.round(value * 1e6) / 1e6;

const NO_THROUGHPUT = "no item throughput";
const BELT_SOURCE = `belt speed: Progress.speed (domain/speed.ts#productionSpeed, freeplay boost ${FREEPLAY_BOOST_SPEED})`;

/** 速率口径与 `game/buildings.ts#getAdditionalStatistics` 相同：带速 × 目录比例；运输建筑按实际通道数。 */
function buildingRate(entry: BuildingEntry, beltSpeed: number): Omit<OverviewRateEntry, "buildingId" | "variant" | "nameZh"> {
    if (entry.machine) {
        const ratio = entry.machine.ratio;
        return {
            itemsPerSecond: round(beltSpeed * ratio),
            machinesPerBelt: round(1 / ratio),
            source: `catalog MachineSpec.ratio ${ratio} × belt speed (game/buildings.ts#getAdditionalStatistics, game/machine-system.ts)`,
        };
    }
    switch (entry.id) {
        case "belt": case "tunnel1": case "tunnel2":
            return { itemsPerSecond: round(beltSpeed), machinesPerBelt: null, source: BELT_SOURCE };
        case "miner":
            return { itemsPerSecond: round(beltSpeed / 5), machinesPerBelt: 5, source: "HubGoals.getMinerBaseSpeed = belt speed / 5 (game/integration.ts)" };
        case "balancer":
            return { itemsPerSecond: round(2 * beltSpeed), machinesPerBelt: null, source: "HubGoals.getProcessorBaseSpeed(balancer) = 2 × belt speed (game/integration.ts)" };
        case "crossing":
            return { itemsPerSecond: round(2 * beltSpeed), machinesPerBelt: null, source: "lanes 2 × belt speed (game/buildings.ts#getAdditionalStatistics)" };
        case "hyperline": case "hyperIn": case "hyperOut":
            return { itemsPerSecond: round(3 * beltSpeed), machinesPerBelt: null, source: "lanes 3 × belt speed (game/buildings.ts#getAdditionalStatistics)" };
        case "merge": case "split":
            return { itemsPerSecond: round(beltSpeed), machinesPerBelt: null, source: "one belt in total across all ports (NEW-MOD-DESIGN throughput ratio)" };
        default:
            return { itemsPerSecond: null, machinesPerBelt: null, source: `${NO_THROUGHPUT} (${entry.kind})` };
    }
}

/** 主线返回当前里程碑的全部目标；目标 ID 只由里程碑与序号组成。 */
function campaignGoals(state: Progress): Overview["goals"] {
    const milestone = state.milestone!;
    return {
        coverage: "milestone",
        milestoneVersion: `campaign:${milestone.id}`,
        goals: state.goals.map((goal, index) => ({
            goalId: `campaign.${milestone.id}.${index}`,
            shape: goal.shape.canonical,
            required: goal.required,
            delivered: goal.delivered,
            completed: goal.delivered >= goal.required,
        })),
    };
}

/** 两条路线独立换单，未换单的路线保留目标 ID。 */
function freeplayGoals(state: Progress): Overview["goals"] {
    return {
        coverage: "milestone",
        milestoneVersion: `freeplay:${GENERATOR_VERSION}:${state.order.id}:${state.eraseOrder.id}`,
        goals: state.goals.map(goal => ({
            goalId: `freeplay.${GENERATOR_VERSION}.${goal.route}.${goal.level}`,
            shape: goal.shape.canonical,
            required: goal.required,
            delivered: goal.delivered,
            completed: goal.delivered >= goal.required,
        })),
    };
}

function overview(state: Progress): Overview {
    const beltSpeed = state.speed;
    return {
        goals: state.freeplay ? freeplayGoals(state) : campaignGoals(state),
        rates: {
            unit: "items/game_second",
            beltItemsPerSecond: beltSpeed,
            source: `${BELT_SOURCE}; game/integration.ts#getBeltBaseSpeed returns it`,
            entries: BUILDINGS.map(entry => ({ buildingId: entry.metaId, variant: entry.variant, nameZh: buildingNameZh(entry), ...buildingRate(entry, beltSpeed) })),
        },
    };
}

const parseWhole = (key: unknown): Shape | null => {
    if (typeof key !== "string") return null;
    try { const shape = Shape.parse(key); return shape.whole ? shape : null } catch { return null }
};

/** 目录里能唯一还原机器配置的条目；不猜未注册的操作组合。 */
function pickMachine(buildingId: string, variant: string | undefined): { entry: BuildingEntry } | { error: EvaluateError } {
    const candidates = BUILDINGS.filter(candidate => candidate.machine && (candidate.id === buildingId || candidate.metaId === buildingId || candidate.key === buildingId));
    if (!candidates.length) return { error: { code: "unknown_machine", message: `Unknown Twelvefold machine: ${buildingId}` } };
    const entry = variant === undefined ? candidates[0] : candidates.find(candidate => candidate.variant === variant);
    if (!entry) return { error: { code: "spec_mismatch", message: `${buildingId} has no variant ${variant}; variants: ${candidates.map(candidate => candidate.variant).join(", ")}` } };
    return { entry };
}

/** 模板机需要 `signals.template`，与目录信号端口同源。 */
const needsTemplate = (operation: Operation): boolean => operation === "templateCut" || operation === "templateErase";

/** 由 spec 还原机器；`variant` 只接受目录里实际存在的变体。 */
function resolveMachine(spec: EvaluateSpec | null | undefined): { entry: BuildingEntry } | { error: EvaluateError } {
    if (!spec || typeof spec !== "object") return { error: { code: "unknown_machine", message: "Missing machine spec" } };
    const variant = typeof spec.variant === "string" ? spec.variant : undefined;
    const id = typeof spec.buildingId === "string" ? spec.buildingId : null;
    if (id) {
        const resolved = pickMachine(id, variant);
        if ("error" in resolved) return resolved;
        const { entry } = resolved, machine = entry.machine!;
        if (spec.operation !== undefined && spec.operation !== machine.operation) return { error: { code: "spec_mismatch", message: `${entry.metaId} operates ${machine.operation}, not ${spec.operation}` } };
        if (spec.steps !== undefined && spec.steps !== machine.steps) return { error: { code: "spec_mismatch", message: `${entry.metaId} uses steps ${String(machine.steps)}, not ${spec.steps}` } };
        return { entry };
    }
    if (typeof spec.operation !== "string") return { error: { code: "unknown_machine", message: "Machine spec needs buildingId or operation" } };
    const entry = BUILDINGS.find(candidate => candidate.machine && candidate.machine.operation === spec.operation && candidate.machine.steps === spec.steps && (variant === undefined || candidate.variant === variant));
    return entry ? { entry } : { error: { code: "unknown_machine", message: `No Twelvefold machine matches operation ${spec.operation}${spec.steps === undefined ? "" : ` with steps ${spec.steps}`}` } };
}

const fail = (code: string, message: string, slot?: number): EvaluateResult => ({ outputs: [], error: { code, message, ...(slot === undefined ? {} : { slot }) } });

/** 只读描述地图实体上的机器；未接管的地图、非机器实体或配置不完整时返回 null。 */
export function describeMachine(root: Engine, entity: Engine): MachineDescriptor | null {
    const machine = entity && typeof entity === "object" ? machineOf(entity) : null;
    if (!machine) return null;
    const entry = BUILDINGS.find(candidate => candidate.machine?.id === machine.kind);
    if (!entry) return null;
    const spec = entry.machine!;
    const state = peekProgress(root);
    if (!state) return null;
    const arity = OPERATION_ARITY[spec.operation];
    if (!arity || machine.inputs.length < arity[0] || machine.outputs.length < arity[1]) return null;
    return {
        buildingId: entry.metaId,
        variant: entry.variant,
        operation: spec.operation,
        ...(spec.steps === undefined ? {} : { steps: spec.steps }),
        batchesPerSecond: isBuildingUnlocked(root, spec.id) ? state.speed * spec.ratio : 0,
        inputs: entry.inputs.map((port, slot) => ({ slot, role: port.filter === "color" ? "color" as const : "shape" as const, count: 1 })),
        outputs: entry.outputs.map((_, slot) => ({ slot, count: 1 })),
        ...(entry.signals.length ? { signalSlots: entry.signals.map((_, slot) => ({ slot, role: "template" as const })) } : {}),
    };
}

/** 不读游戏状态地描述机器配方；未知建筑或变体不存在时返回 null。 */
export function describeRecipeMachine(buildingId: string, variant?: string): RecipeDescriptor | null {
    if (typeof buildingId !== "string") return null;
    const resolved = pickMachine(buildingId, typeof variant === "string" ? variant : undefined);
    if ("error" in resolved) return null;
    const { entry } = resolved;
    return {
        inputs: entry.inputs.map((port, slot) => ({ slot, role: port.filter === "color" ? "color" as const : "shape" as const })),
        ...(needsTemplate(entry.machine!.operation) ? { template: true } : {}),
    };
}

/** 用游戏内同一套 `operate` 与入口校验评估一批输入；不写实体、库存或进度。 */
export function evaluate(spec: EvaluateSpec | null | undefined, inputs: readonly (EvaluateItem | null | undefined)[] | null | undefined, signals?: EvaluateSignals | null): EvaluateResult {
    const resolved = resolveMachine(spec);
    if ("error" in resolved) return { outputs: [], error: resolved.error };
    const { entry } = resolved, machine = entry.machine!;
    const listed = Array.isArray(inputs) ? inputs : [];
    for (let slot = entry.inputs.length; slot < listed.length; slot++) {
        if (listed[slot]) return fail("invalid_slot", `${entry.metaId} has no input slot ${slot}`, slot);
    }
    const shapes: Shape[] = [];
    let dye: Dye | null = null;
    for (let slot = 0; slot < entry.inputs.length; slot++) {
        const role: EvaluateKind = entry.inputs[slot]!.filter === "color" ? "color" : "shape";
        const item = listed[slot] ?? null;
        if (!item) return fail("missing_input", `Missing ${role} input for slot ${slot}`, slot);
        if (item.kind !== role) return fail("wrong_kind", `Slot ${slot} expects ${role}, got ${String(item.kind)}`, slot);
        if (role === "shape") {
            const shape = parseWhole(item.key);
            if (!shape) return fail("invalid_shape", `Slot ${slot} is not a whole Twelvefold shape key: ${item.key}`, slot);
            shapes.push(shape);
        } else {
            const code = dyeHue(colorCode(item.key) ?? item.key);
            if (!code) return fail("invalid_color", `Slot ${slot} needs red, green or blue, got ${item.key}`, slot);
            dye = code;
        }
    }
    let template: Shape | null = null;
    if (needsTemplate(machine.operation)) {
        const key = signals?.template;
        if (typeof key !== "string") return fail("missing_template", `${entry.metaId} needs signals.template`);
        template = parseWhole(key);
        if (!template) return fail("invalid_template", `signals.template is not a whole Twelvefold shape key: ${key}`);
    }
    let result;
    try { result = operate(machine.operation, { shapes, dye, steps: machine.steps ?? null, template }) }
    catch (error) { return fail("cannot_process", String((error as Error)?.message ?? error)) }
    if (!result.valid || !result.canProcess) return fail("cannot_process", `${entry.metaId} cannot process these inputs`);
    return { outputs: result.products.flatMap((product, slot) => product ? [{ slot, kind: "shape" as const, key: product.key, count: 1 }] : []) };
}

/** 注册到 `window.__SHAPEZ_MCP_ADAPTERS__`；未接管的地图返回 null。 */
export function installMcpAdapter(): void {
    const registry: Record<string, McpAdapter> = ((globalThis as Engine).__SHAPEZ_MCP_ADAPTERS__ ??= {});
    let reported = false;
    const adapter: McpAdapter = {
        apiVersion: ADAPTER_API_VERSION,
        modVersion: String(metadata.version ?? ""),
        predictApiVersion: PREDICT_API_VERSION,
        evaluateApiVersion: PREDICT_API_VERSION,
        getOverview(root: Engine): Overview | null {
            const state = peekProgress(root);
            if (!state) return null;
            try { return overview(state) }
            catch (error) {
                if (!reported) { reported = true; console.warn("Twelvefold: MCP overview unavailable", error) }
                return null;
            }
        },
        describeMachine(root: Engine, entity: Engine): MachineDescriptor | null { return describeMachine(root, entity) },
        describeRecipeMachine(buildingId: string, variant?: string): RecipeDescriptor | null { return describeRecipeMachine(buildingId, variant) },
        evaluate(spec: EvaluateSpec, inputs: readonly (EvaluateItem | null)[], signals?: EvaluateSignals | null): EvaluateResult { return evaluate(spec, inputs, signals) },
    };
    registry[String(metadata.id ?? MOD_ID)] = adapter;
    // P0 客户端仍以 mod id 枚举适配器；短名可直接读取同一个对象。
    if (!Object.prototype.hasOwnProperty.call(registry, "twelvefold")) Object.defineProperty(registry, "twelvefold", { value: adapter, configurable: true });
}
