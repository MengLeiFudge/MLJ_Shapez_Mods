import { game, vector, type Engine } from "./api.ts";
import { addMachineComponents, setRolePorts } from "./components.ts";
import { BUILDINGS, mirrorChangesPorts, type BuildingEntry } from "./catalog.ts";
import { buildingArtwork, toolbarArtwork } from "./artwork.ts";
import { BORROWED } from "./borrowed-assets.ts";
import { isBuildingUnlocked } from "./state.ts";

export function spritePath(entry: BuildingEntry, mirror = 0, blueprint = false): string {
    return `sprites/${blueprint ? "blueprints" : "buildings"}/${entry.metaId}${mirror ? "-1" : ""}.png`;
}
/** 每个目录建筑独立注册，镜像只占 code 中的 rotationVariant，不占工具栏格子。 */
export function registerBuilding(mod: Engine, entry: BuildingEntry, setup: (entity: Engine) => void, update: (entity: Engine, mirror: number, variant: string) => void): void {
    const variants = ["merge", "split"].includes(entry.id) ? ["default", "twoPorts"] : ["default"];
    const legacySprite = (method: string, mirror: number): Engine => game.gMetaBuildingRegistry.findById("balancer")[method](mirror, entry.id === "merge" ? "merger" : "splitter");
    class MetaCatalogBuilding extends game.ModMetaBuilding {
        constructor() { super(entry.metaId) }
        static getAllVariantCombinations(): Engine[] {
            return variants.flatMap(variant => [0, 1].map(rotationVariant => ({ variant, rotationVariant, name: entry.key, description: entry.tip })));
        }
        getLayer(): string { return entry.layer }
        getDimensions(): Engine { return vector(entry.width, entry.height) }
        getIsUnlocked(root: Engine): boolean { return isBuildingUnlocked(root, entry.id) }
        getRenderPins(): boolean { return !(entry.kind === "circuit" && BORROWED[entry.id]) }
        getAvailableVariants(root: Engine): string[] { return this.getIsUnlocked(root) ? variants : [] }
        getSilhouetteColor(): string { return entry.layer === "wires" ? "#81aac8" : "#b6c4df" }
        getSprite(mirror = 0, variant = "default"): Engine { return variant === "twoPorts" ? legacySprite("getSprite", mirror) : game.Loader.getSprite(spritePath(entry, mirror)) }
        getPreviewSprite(mirror = 0, variant = "default"): Engine { return this.getSprite(mirror, variant) }
        getBlueprintSprite(mirror = 0, variant = "default"): Engine { return variant === "twoPorts" ? legacySprite("getBlueprintSprite", mirror) : game.Loader.getSprite(spritePath(entry, mirror, true)) }
        computeOptimalDirectionAndRotationVariantAtTile({ root, rotation }: Engine): Engine {
            return { rotation, rotationVariant: mirrorChangesPorts(entry) ? root.hud.parts.buildingPlacer.twelvefoldMirror ?? 0 : 0 };
        }
        setupEntityComponents(entity: Engine): void { setup(entity) }
        updateVariants(entity: Engine, mirror: number, variant: string): void { update(entity, mirror, variant) }
    }
    mod.modInterface.registerNewBuilding({ metaClass: MetaCatalogBuilding, buildingIconBase64: toolbarArtwork(entry) });
    for (const mirror of [0, 1]) {
        mod.modInterface.registerSprite(spritePath(entry, mirror), buildingArtwork(entry, false, mirror));
        mod.modInterface.registerSprite(spritePath(entry, mirror, true), buildingArtwork(entry, true, mirror));
    }
}
export function installMachines(mod: Engine): void {
    for (const entry of BUILDINGS.filter(entry => entry.kind === "machine")) {
        registerBuilding(mod, entry, entity => addMachineComponents(entity, entry.signals.length > 0), (entity, mirror) => {
            entity.components.TwelvefoldMachine.configure(entry.id, entry.inputs.length, entry.outputs.length);
            setRolePorts(entity, entry, mirror);
        });
    }
}
