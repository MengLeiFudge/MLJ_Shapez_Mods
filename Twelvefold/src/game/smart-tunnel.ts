import { game, patch, vector, direction, type Engine } from "./api.ts";
import { SMART_TUNNEL_SPRITES, SMART_TUNNEL_BLUEPRINTS } from "./borrowed-assets.ts";

const VARIANTS = ["twelvefoldSmart", "twelvefoldSmart2"] as const;
const RANGES = [5, 9] as const;
const tierFor = (variant: string): number => VARIANTS.indexOf(variant as typeof VARIANTS[number]) + 2;
// SI 的六种贴图：直入、直出、左入、左出、右入、右出。
const sides = [direction.bottom, direction.top, direction.left, direction.left, direction.right, direction.right];
const matrices = [
    [1, 1, 1, 0, 1, 0, 0, 1, 0], [0, 1, 0, 0, 1, 0, 1, 1, 1],
    [1, 1, 1, 1, 1, 0, 0, 0, 0], [0, 0, 0, 1, 1, 0, 1, 1, 1],
    [1, 1, 1, 0, 1, 1, 0, 0, 0], [0, 0, 0, 0, 1, 1, 1, 1, 1],
].map(matrix => game.generateMatrixRotations(matrix));
const spritePath = (rotation: number, blueprint = false, tier = 2): string => `sprites/${blueprint ? "blueprints" : "buildings"}/tf_smart_tunnel_${tier}_${rotation}.png`;
const isSmart = (entity: Engine): boolean => [2, 3].includes(entity?.components.UndergroundBelt?.tier);

/** 以地下运输的实际朝向判断地面端口；已有有效连接优先，背压不触发改道。 */
function selectPort(root: Engine, tile: Engine, rotation: number, receiver: boolean, current?: number): number {
    const neighbors = root.logic.getEjectorsAndAcceptorsAtTile(tile);
    const candidates = receiver ? [1, 5, 3] : [0, 2, 4];
    const connected = (variant: number): boolean => {
        const world = game.enumDirectionToAngle[sides[variant]];
        const facing = game.enumAngleToDirection[(world + rotation) % 360];
        const opposite = game.enumInvertedDirections[facing];
        return receiver
            ? neighbors.acceptors.some((port: Engine) => port.fromDirection === opposite)
            : neighbors.ejectors.some((port: Engine) => port.toDirection === opposite);
    };
    if (current !== undefined && candidates.includes(current) && connected(current)) return current;
    return candidates.find(connected) ?? candidates[0]!;
}

function placement({ root, tile, rotation, variant }: Engine): Engine {
    const tier = tierFor(variant), range = RANGES[tier - 2]!;
    const receiverMode = game.enumUndergroundBeltMode.receiver;
    const existing = root.map.getTileContent(tile, "regular");
    const mode = isSmart(existing) && existing.components.UndergroundBelt.tier === tier ? existing.components.UndergroundBelt.mode : null;
    const step = game.enumDirectionToVector[game.enumAngleToDirection[rotation]];
    let position = tile;
    for (let distance = 1; distance <= range; distance++) {
        position = position.add(step);
        const other = root.map.getTileContent(position, "regular");
        if (!isSmart(other) || other.components.UndergroundBelt.tier !== tier) continue;
        const otherRotation = other.components.StaticMapEntity.rotation;
        const otherReceiver = other.components.UndergroundBelt.mode === receiverMode;
        if (otherRotation === (rotation + 180) % 360 && mode !== receiverMode) {
            if (otherReceiver) break;
            return { rotation: otherRotation, rotationVariant: selectPort(root, tile, otherRotation, true), connectedEntities: [other] };
        }
        if (otherRotation === rotation && mode !== game.enumUndergroundBeltMode.sender) {
            if (!otherReceiver) break;
            return { rotation, rotationVariant: selectPort(root, tile, rotation, false), connectedEntities: [other] };
        }
    }
    return { rotation, rotationVariant: selectPort(root, tile, rotation, mode === receiverMode) };
}

/** 动态选口只改变接口方向，保留正在输出的物料及地下队列。 */
function configure(entity: Engine, rotationVariant: number, variant: string): void {
    const receiver = rotationVariant % 2 === 1, tunnel = entity.components.UndergroundBelt;
    tunnel.tier = tierFor(variant);
    tunnel.mode = receiver ? game.enumUndergroundBeltMode.receiver : game.enumUndergroundBeltMode.sender;
    const acceptor = entity.components.ItemAcceptor, ejector = entity.components.ItemEjector;
    const side = sides[rotationVariant];
    if (receiver) {
        acceptor.setSlots([]);
        if (ejector.slots.length === 1) {
            Object.assign(ejector.slots[0], { direction: side, cachedDestSlot: null, cachedTargetEntity: null, cachedBeltPath: null });
        } else ejector.setSlots([{ pos: vector(0, 0), direction: side }]);
    } else {
        ejector.setSlots([]);
        acceptor.setSlots([{ pos: vector(0, 0), direction: side }]);
    }
}

function setPort(root: Engine, entity: Engine, selected: number): void {
    const map = entity.components.StaticMapEntity, variant = VARIANTS[entity.components.UndergroundBelt.tier - 2]!;
    configure(entity, selected, variant);
    map.code = game.getCodeFromBuildingData(game.gMetaBuildingRegistry.findById("underground_belt"), variant, selected);
    root.signals.entityChanged.dispatch(entity);
}

class SmartTunnelSystem extends game.GameSystem {
    private pending = new Set<Engine>();
    constructor(root: Engine) {
        super(root);
        const invalidate = (entity: Engine): void => {
            if (isSmart(entity)) this.pending.add(entity);
            const bounds = entity.components.StaticMapEntity?.getTileSpaceBounds().expandedInAllDirections(1);
            if (!bounds) return;
            for (let x = bounds.x; x < bounds.right(); x++) for (let y = bounds.y; y < bounds.bottom(); y++) {
                const neighbor = root.map.getTileContent(vector(x, y), "regular");
                if (isSmart(neighbor)) this.pending.add(neighbor);
            }
        };
        for (const signal of [root.signals.entityAdded, root.signals.entityDestroyed, root.signals.entityChanged]) signal.add(invalidate);
        root.signals.postLoadHook.add(() => {
            for (const entity of root.entityMgr.entities) if (isSmart(entity)) this.pending.add(entity);
        });
    }
    update(): void {
        const pending = [...this.pending]; this.pending.clear();
        for (const entity of pending) {
            if (!entity.registered || entity.queuedForDestroy || entity.destroyed) continue;
            if (!isSmart(entity)) continue;
            const map = entity.components.StaticMapEntity;
            const current = game.getBuildingDataFromCode(map.code).rotationVariant;
            const selected = selectPort(this.root, map.origin, map.rotation, entity.components.UndergroundBelt.mode === game.enumUndergroundBeltMode.receiver, current);
            if (selected === current) continue;
            setPort(this.root, entity, selected);
        }
    }
}

export function installSmartTunnel(mod: Engine): void {
    const owner = game.MetaUndergroundBeltBuilding;
    for (const [index, variant] of VARIANTS.entries()) {
        const tier = index + 2;
        game.globalConfig.undergroundBeltMaxTilesByTier[tier] = RANGES[index];
        game.enumUndergroundBeltVariantToTier[variant] = tier;
        mod.modInterface.addVariantToExistingBuilding(owner, variant, {
            rotationVariants: [0, 1, 2, 3, 4, 5], dimensions: vector(1, 1), isUnlocked: () => true,
        });
    }
    for (const tier of [2, 3]) for (let rotation = 0; rotation < 6; rotation++) {
        for (const blueprint of [false, true]) {
            const source = blueprint ? SMART_TUNNEL_BLUEPRINTS[rotation]! : SMART_TUNNEL_SPRITES[tier - 2]![rotation]!;
            mod.modInterface.registerSprite(spritePath(rotation, blueprint, tier), source);
        }
    }
    for (const method of ["getSprite", "getPreviewSprite", "getBlueprintSprite"]) patch(mod, owner, method, function (original, args) {
        return VARIANTS.includes(args[1]) ? game.Loader.getSprite(spritePath(args[0], method === "getBlueprintSprite", tierFor(args[1]))) : original(...args);
    });
    patch(mod, owner, "getSilhouetteColor", function (original, args) {
        return VARIANTS.includes(args[0]) ? ["#6d9dff", "#71ff9c"][args[1] % 2] : original(...args);
    });
    patch(mod, owner, "getSpecialOverlayRenderMatrix", function (original, args) {
        return VARIANTS.includes(args[2]) ? matrices[args[1]][args[0]] : original(...args);
    });
    patch(mod, owner, "updateVariants", function (original, args) {
        return VARIANTS.includes(args[2]) ? configure(args[0], args[1], args[2]) : original(...args);
    });
    patch(mod, owner, "computeOptimalDirectionAndRotationVariantAtTile", function (original, args) {
        return VARIANTS.includes(args[0].variant) ? placement(args[0]) : original(...args);
    });
    // 从隧道口拖出传送带时，显式拖拽方向优先于原有地面连接。
    patch(mod, game.HUDBuildingPlacerLogic, "tryPlaceCurrentBuildingAt", function (original, args) {
        if (this.root.currentLayer !== "regular" || this.currentMetaBuilding.get()?.getId() !== "belt" || !this.currentlyDragging || this.currentlyDeleting || !this.lastDragTile || this.root.camera.getIsMapOverlayActive()) return original(...args);
        const entity = this.root.map.getTileContent(args[0], "regular");
        if (!isSmart(entity)) return original(...args);
        const map = entity.components.StaticMapEntity, receiver = entity.components.UndergroundBelt.mode === game.enumUndergroundBeltMode.receiver;
        const facing = (this.currentBaseRotation + (receiver ? 0 : 180) - map.rotation + 360) % 360;
        const selected = (receiver ? [1, 5, 3] : [0, 2, 4]).find(index => game.enumDirectionToAngle[sides[index]] === facing);
        if (selected === undefined || selected === game.getBuildingDataFromCode(map.code).rotationVariant) return false;
        setPort(this.root, entity, selected);
        return true;
    });
    // 按所有隧道的最大射程刷新连接缓存。
    patch(mod, game.StaleAreaDetector, "recomputeOnComponentsChanged", function (original, args) {
        if (this.name === "underground-belt") args[1] = Math.max(...game.globalConfig.undergroundBeltMaxTilesByTier);
        return original(...args);
    });
    mod.modInterface.registerGameSystem({ id: "twelvefoldSmartTunnel", systemClass: SmartTunnelSystem, before: "undergroundBelt" });
}
