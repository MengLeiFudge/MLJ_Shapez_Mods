import { game, metadata, patch, type Engine } from "./api.ts";
import { text } from "../i18n/index.ts";
import { colorCode, engineColor } from "./colors.ts";

/** 原版中被十二角加工替代的建筑；保留引擎定义，只排除放置与旧档实体。 */
export const REPLACED_BUILDINGS = [game.MetaCutterBuilding, game.MetaRotaterBuilding, game.MetaStackerBuilding,
    game.MetaPainterBuilding, game.MetaVirtualProcessorBuilding, game.MetaAnalyzerBuilding, game.MetaMixerBuilding];
const retiredIds = [
    "tf_machine_paint", "tf_machine_swap", "tf_node_simulateSwap", "tf_node_target2", "tf_native_mixer_mirror",
    ...["priority", "filter", "smartTunnelIn", "smartTunnelOut"].map(id => `tf_logistics_${id}`),
    ...["shapeConstant", "boolConstant", "compare", "and", "or", "not", "sensor", "display", "integerConstant", "colorConstant", "pieceConstant",
        "layerCount", "takeLayer", "takeSlot", "add", "subtract", "multiply", "divide", "modulo", "less", "greater", "select", "register", "rising", "orderSource", "orderRegister",
        "virtual_rotate", "virtual_paint", "virtual_seamCut", "virtual_seamErase", "virtual_trimLeft", "virtual_trimRight", "virtual_swap"].map(id => `tf_node_${id}`),
];
const retiredCodes = new Set(retiredIds.flatMap(id => [id, `${id}-1`]));

/** 在原版校验 ColorItem 枚举前归并旧色，卸载颜色扩展后也能读取旧物流缓存。 */
function migrateColors(value: Engine): Engine {
    if (!value || typeof value !== "object") return value;
    if (Array.isArray(value)) return value.map(migrateColors);
    if (value.$ === "color" && typeof value.data === "string") {
        const color = colorCode(value.data);
        if (color) return { ...value, data: engineColor(color) };
    }
    return Object.fromEntries(Object.entries(value).map(([key, field]) => [key, migrateColors(field)]));
}

/** 先清除已退出目录的实体，再交给原版验证及载入；原始存档对象和磁盘文件不修改。 */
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
        });
        const cleaned = { ...data, entities };
        const result = original(data.modExtraData[metadata.id].version === 5 ? cleaned : migrateColors(cleaned), root);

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
