import { game, patch, vector, type Engine } from "./api.ts";
import mixer from "../../assets/vanilla/mixer-mirrored.png";
import mixerBlueprint from "../../assets/vanilla/mixer-mirrored-blueprint.png";
import filter from "../../assets/vanilla/filter-mirrored.png";
import filterBlueprint from "../../assets/vanilla/filter-mirrored-blueprint.png";
import storage from "../../assets/vanilla/storage-mirrored.png";
import storageBlueprint from "../../assets/vanilla/storage-mirrored-blueprint.png";
import reader from "../../assets/vanilla/reader-mirrored.png";
import readerBlueprint from "../../assets/vanilla/reader-mirrored-blueprint.png";

/** 原版固定接口建筑共用镜像态；槽位顺序保留，读带／存储信号和过滤出口不交换用途。 */
export function installNativeMirrors(mod: Engine): void {
    for (const [owner, image, blueprint] of [[game.MetaMixerBuilding, mixer, mixerBlueprint], [game.MetaFilterBuilding, filter, filterBlueprint], [game.MetaStorageBuilding, storage, storageBlueprint], [game.MetaReaderBuilding, reader, readerBlueprint]]) {
        const meta = game.gMetaBuildingRegistry.findByClass(owner), id = meta.getId(), width = meta.getDimensions("default").x;
        const slots = new WeakMap<object, Record<string, Engine[]>>();
        const sprite = `sprites/buildings/tf_mirrored_${id}.png`, plan = `sprites/blueprints/tf_mirrored_${id}.png`;
        mod.modInterface.registerSprite(sprite, image); mod.modInterface.registerSprite(plan, blueprint);
        game.registerBuildingVariant(`tf_native_${id}_mirror`, owner, "default", 1);
        patch(mod, owner, "updateVariants", function (original, args) {
            const [entity, mirror] = args; original(entity, 0, args[2]);
            let base = slots.get(entity);
            if (!base) {
                base = {};
                for (const name of ["ItemAcceptor", "ItemEjector", "WiredPins"]) {
                    const component = entity.components[name];
                    if (component) base[name] = component.slots.map((slot: Engine) => ({ ...slot, pos: vector(slot.pos.x, slot.pos.y) }));
                }
                if (entity.components.BeltUnderlays) base.BeltUnderlays = entity.components.BeltUnderlays.underlays.map((slot: Engine) => ({ ...slot, pos: vector(slot.pos.x, slot.pos.y) }));
                slots.set(entity, base);
            }
            for (const [name, ports] of Object.entries(base)) {
                const mapped = ports.map(port => ({ ...port, pos: vector(mirror ? width - 1 - port.pos.x : port.pos.x, port.pos.y),
                    direction: mirror && port.direction === game.enumDirection.left ? game.enumDirection.right : mirror && port.direction === game.enumDirection.right ? game.enumDirection.left : port.direction }));
                if (name === "BeltUnderlays") entity.components[name].underlays = mapped;
                else entity.components[name].setSlots(mapped);
            }
        });
        for (const method of ["getSprite", "getPreviewSprite", "getBlueprintSprite"]) patch(mod, owner, method, function (original, args) {
            return args[0] === 1 ? game.Loader.getSprite(method === "getBlueprintSprite" ? plan : sprite) : original(...args);
        });
        patch(mod, owner, "computeOptimalDirectionAndRotationVariantAtTile", function (original, args) {
            return { ...original(...args), rotationVariant: args[0].root.hud.parts.buildingPlacer.twelvefoldMirror ?? 0 };
        });
    }
}
