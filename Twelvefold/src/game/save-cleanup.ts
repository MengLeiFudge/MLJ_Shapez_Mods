import { game, metadata, patch, type Engine } from "./api.ts";
import { text } from "../i18n/index.ts";

/** 原版中被十二角加工替代的建筑；保留引擎定义，只排除放置与旧档实体。 */
export const REPLACED_BUILDINGS = [game.MetaCutterBuilding, game.MetaRotaterBuilding, game.MetaStackerBuilding,
    game.MetaPainterBuilding, game.MetaMixerBuilding, game.MetaVirtualProcessorBuilding, game.MetaAnalyzerBuilding];
const retiredIds = [
    "tf_machine_paint",
    ...["priority", "filter", "smartTunnelIn", "smartTunnelOut"].map(id => `tf_logistics_${id}`),
    ...["shapeConstant", "boolConstant", "compare", "and", "or", "not", "sensor", "display", "integerConstant", "colorConstant", "pieceConstant",
        "layerCount", "takeLayer", "takeSlot", "add", "subtract", "multiply", "divide", "modulo", "less", "greater", "select", "register", "rising", "orderSource", "orderRegister",
        "virtual_rotate", "virtual_paint", "virtual_seamCut", "virtual_seamErase", "virtual_trimLeft", "virtual_trimRight", "virtual_swap"].map(id => `tf_node_${id}`),
];
const retiredCodes = new Set(retiredIds.flatMap(id => [id, `${id}-1`]));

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
        const result = original({ ...data, entities }, root);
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
