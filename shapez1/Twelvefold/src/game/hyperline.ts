import { direction, game, vector, type Engine } from "./api.ts";
import { toolbarArtwork } from "./artwork.ts";
import { HYPERLINE_ARTWORK } from "./borrowed-assets.ts";
import { spritePath } from "./buildings.ts";
import { BUILDING_BY_ID } from "./catalog.ts";
import { addMachineComponents, machineOf } from "./components.ts";
import { isBuildingUnlocked } from "./state.ts";

type PortKind = "input" | "output";
const outputSides = [direction.top, direction.left, direction.right];
const overlayMatrices = [
    [0, 1, 0, 0, 1, 0, 0, 1, 0],
    [0, 0, 0, 1, 1, 0, 0, 1, 0],
    [0, 0, 0, 0, 1, 1, 0, 1, 0],
].map(matrix => game.generateMatrixRotations(matrix));

/** 超链接接口独立于实体物品槽。选弯角和实际运输都按同一个世界端口匹配。 */
function hyperlinkPort(entity: Engine, port: PortKind): { tile: Engine; side: Engine } | null {
    const kind = machineOf(entity)?.kind, map = entity.components.StaticMapEntity;
    if (port === "input" && (kind === "hyperOut" || kind === "hyperline")) {
        return { tile: map.localTileToWorld(vector(0, kind === "hyperOut" ? 1 : 0)), side: map.localDirectionToWorld(direction.bottom) };
    }
    if (port === "output" && (kind === "hyperIn" || kind === "hyperline")) {
        const side = kind === "hyperIn" ? direction.top : (outputSides[game.getBuildingDataFromCode(map.code).rotationVariant] ?? direction.top);
        return { tile: map.localTileToWorld(vector(0, 0)), side: map.localDirectionToWorld(side) };
    }
    return null;
}

function matchingNeighbor(root: Engine, tile: Engine, side: Engine, port: PortKind): Engine {
    const adjacent = tile.add(game.enumDirectionToVector[side]);
    const neighbor = root.map.getTileContent(adjacent, "regular");
    if (!neighbor || neighbor.queuedForDestroy || neighbor.destroyed) return null;
    const facing = hyperlinkPort(neighbor, port);
    return facing && facing.tile.equals(adjacent) && facing.side === game.enumInvertedDirections[side] ? neighbor : null;
}

export function nextHyperlink(root: Engine, entity: Engine): Engine {
    const output = hyperlinkPort(entity, "output");
    return output ? matchingNeighbor(root, output.tile, output.side, "input") : null;
}

function computePlacement(root: Engine, tile: Engine, rotation: number): { rotation: number; rotationVariant: number } {
    const top = game.enumAngleToDirection[rotation], right = game.enumAngleToDirection[(rotation + 90) % 360];
    const bottom = game.enumAngleToDirection[(rotation + 180) % 360], left = game.enumAngleToDirection[(rotation + 270) % 360];
    // 沿用 SI 的优先顺序：下方进料优先，只有单侧进料时才转入口；随后判断出口。
    if (!matchingNeighbor(root, tile, bottom, "output")) {
        const leftOutput = matchingNeighbor(root, tile, left, "output"), rightOutput = matchingNeighbor(root, tile, right, "output");
        if (rightOutput && !leftOutput) return { rotation: (rotation + 270) % 360, rotationVariant: 2 };
        if (leftOutput && !rightOutput) return { rotation: (rotation + 90) % 360, rotationVariant: 1 };
    }
    if (!matchingNeighbor(root, tile, top, "input")) {
        const leftInput = matchingNeighbor(root, tile, left, "input"), rightInput = matchingNeighbor(root, tile, right, "input");
        if (rightInput && !leftInput) return { rotation, rotationVariant: 2 };
        if (leftInput && !rightInput) return { rotation, rotationVariant: 1 };
    }
    return { rotation, rotationVariant: 0 };
}

export function updateSurroundingHyperlines(root: Engine, entity: Engine): void {
    if (!root.gameInitialized || entity.layer !== "regular") return;
    const bounds = entity.components.StaticMapEntity.getTileSpaceBounds().expandedInAllDirections(1);
    for (let x = bounds.x; x < bounds.right(); x++) for (let y = bounds.y; y < bounds.bottom(); y++) {
        const neighbor = root.map.getLayerContentXY(x, y, "regular");
        if (!neighbor || neighbor.queuedForDestroy || neighbor.destroyed || machineOf(neighbor)?.kind !== "hyperline") continue;
        const map = neighbor.components.StaticMapEntity;
        const { rotation, rotationVariant } = computePlacement(root, map.origin, map.originalRotation);
        const currentVariant = game.getBuildingDataFromCode(map.code).rotationVariant;
        if (map.rotation === rotation && currentVariant === rotationVariant) continue;
        map.rotation = rotation;
        map.code = game.getCodeFromBuildingData(map.getMetaBuilding(), "default", rotationVariant);
        root.signals.entityChanged.dispatch(neighbor);
    }
}

export function registerHyperline(mod: Engine): void {
    const entry = BUILDING_BY_ID.get("hyperline")!;
    class MetaHyperline extends game.ModMetaBuilding {
        constructor() { super(entry.metaId) }
        static getAllVariantCombinations(): Engine[] {
            return HYPERLINE_ARTWORK.map((_, rotationVariant) => ({
                variant: "default", rotationVariant, name: entry.key, description: entry.tip,
            }));
        }
        getDimensions(): Engine { return vector(1, 1) }
        getIsUnlocked(root: Engine): boolean { return isBuildingUnlocked(root, entry.id) }
        getAvailableVariants(root: Engine): string[] { return this.getIsUnlocked(root) ? ["default"] : [] }
        getRotateAutomaticallyWhilePlacing(): boolean { return true }
        getStayInPlacementMode(): boolean { return true }
        getIsReplaceable(): boolean { return true }
        getHasDirectionLockAvailable(): boolean { return true }
        getPlacementSound(): Engine { return game.SOUNDS.placeBelt }
        getSilhouetteColor(): string { return "#b6c4df" }
        getAdditionalStatistics(root: Engine): string[][] {
            if (root.gameMode.throughputDoesNotMatter()) return [];
            return [[game.T.ingame.buildingPlacement.infoTexts.speed, game.formatItemsPerSecond(root.hubGoals.getBeltBaseSpeed() * 3)]];
        }
        getSprite(rotationVariant = 0): Engine { return game.Loader.getSprite(spritePath(entry, rotationVariant)) }
        getPreviewSprite(rotationVariant = 0): Engine { return this.getSprite(rotationVariant) }
        getBlueprintSprite(rotationVariant = 0): Engine { return game.Loader.getSprite(spritePath(entry, rotationVariant, true)) }
        getSpecialOverlayRenderMatrix(rotation: number, rotationVariant: number): Engine { return overlayMatrices[rotationVariant][rotation] }
        computeOptimalDirectionAndRotationVariantAtTile({ root, tile, rotation }: Engine): Engine { return computePlacement(root, tile, rotation) }
        setupEntityComponents(entity: Engine): void {
            addMachineComponents(entity);
            machineOf(entity)!.configure(entry.id, 6, 0);
        }
    }
    mod.modInterface.registerNewBuilding({ metaClass: MetaHyperline, buildingIconBase64: toolbarArtwork(entry) });
    HYPERLINE_ARTWORK.forEach(({ building, blueprint }, rotationVariant) => {
        mod.modInterface.registerSprite(spritePath(entry, rotationVariant), building);
        mod.modInterface.registerSprite(spritePath(entry, rotationVariant, true), blueprint);
    });
}
