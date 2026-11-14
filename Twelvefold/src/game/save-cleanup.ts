import { game, metadata, patch, type Engine } from "./api.ts";
import { text } from "../i18n/index.ts";
import { colorCode, engineColor } from "./colors.ts";

/** 原版中被十二角加工替代的建筑；保留引擎定义，只排除放置与旧档实体。 */
export const REPLACED_BUILDINGS = [game.MetaCutterBuilding, game.MetaRotaterBuilding, game.MetaStackerBuilding,
    game.MetaPainterBuilding, game.MetaVirtualProcessorBuilding, game.MetaAnalyzerBuilding, game.MetaMixerBuilding];
const retiredIds = [
    "tf_machine_paint", "tf_machine_swap", "tf_node_simulateSwap", "tf_native_mixer_mirror",
    ...["priority", "filter", "smartTunnelIn", "smartTunnelOut"].map(id => `tf_logistics_${id}`),
    ...["shapeConstant", "boolConstant", "compare", "and", "or", "not", "sensor", "display", "integerConstant", "colorConstant", "pieceConstant",
        "layerCount", "takeLayer", "takeSlot", "add", "subtract", "multiply", "divide", "modulo", "less", "greater", "select", "register", "rising", "orderSource", "orderRegister",
        "virtual_rotate", "virtual_paint", "virtual_seamCut", "virtual_seamErase", "virtual_trimLeft", "virtual_trimRight", "virtual_swap"].map(id => `tf_node_${id}`),
];
const retiredCodes = new Set(retiredIds.flatMap(id => [id, `${id}-1`]));

/** 在原版校验 ColorItem 枚举前归并旧色，卸载颜色扩展后也能读取旧物流缓存。 */
function migrateColors(value: Engine, foldColors: boolean): Engine {
    if (!value || typeof value !== "object") return value;
    if (Array.isArray(value)) return value.map(field => migrateColors(field, foldColors));
    if (foldColors && value.$ === "color" && typeof value.data === "string") {
        const color = colorCode(value.data);
        if (color) return { ...value, data: engineColor(color) };
    }
    // 旧计数范围为0–12；范围外手输整数不再作为信号进入游戏。
    if (value.$ === "twelvefold_scalar" && typeof value.data === "string" && value.data.startsWith("integer:")) {
        const count = Number(value.data.slice(8));
        if (!Number.isInteger(count) || count < 0 || count > 12) return null;
    }
    return Object.fromEntries(Object.entries(value).map(([key, field]) => [key, key === "TwelvefoldCircuit" ? field : migrateColors(field, foldColors)]));
}

/** 载入时将旧物流转为当前机器，保留位置、镜像和已有物料；新增端口从空槽开始。 */
function migrateLogistics(entity: Engine): Engine {
    const map = entity.components.StaticMapEntity, data = game.getBuildingDataFromCode(map.code);
    if (!data) return entity;
    let code = map.code, kind: "merge" | "split" | undefined;
    if (data.metaClass === game.MetaBalancerBuilding && ["merger", "splitter"].includes(data.variant)) kind = data.variant === "merger" ? "merge" : "split";
    else if (["tf_logistics_merge", "tf_logistics_split"].includes(data.metaInstance.getId()) && data.variant === "twoPorts") kind = data.metaInstance.getId() === "tf_logistics_merge" ? "merge" : "split";
    if (kind) code = game.getCodeFromBuildingData(game.gMetaBuildingRegistry.findById(`tf_logistics_${kind}`), "default", (data.rotationVariant ?? 0) % 2);
    else if (data.metaClass === game.MetaUndergroundBeltBuilding && ["default", "tier2"].includes(data.variant)) {
        code = game.getCodeFromBuildingData(data.metaInstance, data.variant === "tier2" ? "twelvefoldSmart2" : "twelvefoldSmart", data.rotationVariant);
    } else if (data.metaClass === game.MetaMinerBuilding && data.variant !== "chainable") {
        code = game.getCodeFromBuildingData(data.metaInstance, "chainable", 0);
    }
    if (code === map.code) return entity;
    const components = { ...entity.components, StaticMapEntity: { ...map, code } };
    if (kind) {
        const inputs = kind === "merge" ? 3 : 1, outputs = kind === "split" ? 3 : 1, machine = components.TwelvefoldMachine;
        if (machine) components.TwelvefoldMachine = { ...machine,
            inputs: Array.from({ length: inputs }, (_, index) => machine.inputs[index] ?? null),
            outputs: Array.from({ length: outputs }, (_, index) => machine.outputs[index] ?? null) };
        const ejector = components.ItemEjector;
        if (ejector) components.ItemEjector = { ...ejector, slots: Array.from({ length: outputs }, (_, index) => ejector.slots[index] ?? { item: null, progress: 0 }) };
    }
    return { ...entity, components };
}

/** 先迁移物流并清除已退出目录的实体，再交给原版载入；原存档对象和磁盘文件不修改。 */
export function installSaveCleanup(mod: Engine): void {
    const removed = new WeakMap<object, number>();
    patch(mod, game.SavegameSerializer, "deserialize", function (original, args) {
        const [data, root] = args;
        if (!data?.modExtraData?.[metadata.id] || !Array.isArray(data.entities)) return original(...args);
        const entities = data.entities.filter((entity: Engine) => {
            const code = entity.components?.StaticMapEntity?.code;
            if (retiredCodes.has(code)) return false;
            const building = game.getBuildingDataFromCode(code);
            return !building || !REPLACED_BUILDINGS.includes(building.metaClass);
        }).map(migrateLogistics);
        const cleaned = { ...data, entities };
        const result = original(migrateColors(cleaned, data.modExtraData[metadata.id].version !== 5), root);

        if (result.result && entities.length !== data.entities.length) removed.set(root, data.entities.length - entities.length);
        return result;
    });
    mod.signals.gameStarted.add((root: Engine) => {
        const count = removed.get(root);
        if (!count) return;
        removed.delete(root);
        root.hud.signals.notification.dispatch(text(root, "ui.legacyRemoved").replace("<count>", String(count)), game.enumNotificationType.info);
    });
}
