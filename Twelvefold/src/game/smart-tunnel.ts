import { game, patch, vector, direction, type Engine } from "./api.ts";
import { SMART_TUNNEL_SPRITES, SMART_TUNNEL_BLUEPRINTS } from "./borrowed-assets.ts";

const VARIANT = "twelvefoldSmart";
const TIER = 2;
const RANGE = 7;
// SI 的六种贴图：直入、直出、左入、左出、右入、右出。
const sides = [direction.bottom, direction.top, direction.left, direction.left, direction.right, direction.right];
const matrices = [
    [1, 1, 1, 0, 1, 0, 0, 1, 0], [0, 1, 0, 0, 1, 0, 1, 1, 1],
    [1, 1, 1, 1, 1, 0, 0, 0, 0], [0, 0, 0, 1, 1, 0, 1, 1, 1],
    [1, 1, 1, 0, 1, 1, 0, 0, 0], [0, 0, 0, 0, 1, 1, 1, 1, 1],
].map(matrix => game.generateMatrixRotations(matrix));
const spritePath = (variant: number, blueprint = false): string => `sprites/${blueprint ? "blueprints" : "buildings"}/tf_smart_tunnel_${variant}.png`;
const isSmart = (entity: Engine): boolean => entity?.components.UndergroundBelt?.tier === TIER;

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

function placement({ root, tile, rotation }: Engine): Engine {
    const receiverMode = game.enumUndergroundBeltMode.receiver;
    const existing = root.map.getTileContent(tile, "regular");
    const mode = isSmart(existing) ? existing.components.UndergroundBelt.mode : null;
    const step = game.enumDirectionToVector[game.enumAngleToDirection[rotation]];
    let position = tile;
    for (let distance = 1; distance <= RANGE; distance++) {
        position = position.add(step);
        const other = root.map.getTileContent(position, "regular");
        if (!isSmart(other)) continue;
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
function configure(entity: Engine, rotationVariant: number): void {
    const receiver = rotationVariant % 2 === 1, tunnel = entity.components.UndergroundBelt;
    tunnel.tier = TIER;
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
        const meta = game.gMetaBuildingRegistry.findById("underground_belt");
        for (const entity of pending) {
            if (!entity.registered || entity.queuedForDestroy || entity.destroyed) continue;
            if (!isSmart(entity)) continue;
            const map = entity.components.StaticMapEntity;
            const current = game.getBuildingDataFromCode(map.code).rotationVariant;
            const selected = selectPort(this.root, map.origin, map.rotation, entity.components.UndergroundBelt.mode === game.enumUndergroundBeltMode.receiver, current);
            if (selected === current) continue;
            configure(entity, selected);
            map.code = game.getCodeFromBuildingData(meta, VARIANT, selected);
            this.root.signals.entityChanged.dispatch(entity);
        }
    }
}

export function installSmartTunnel(mod: Engine): void {
    game.globalConfig.undergroundBeltMaxTilesByTier[TIER] = RANGE;
    game.enumUndergroundBeltVariantToTier[VARIANT] = TIER;
    const owner = game.MetaUndergroundBeltBuilding;
    mod.modInterface.addVariantToExistingBuilding(owner, VARIANT, {
        name: "Smart tunnel", description: "Automatically chooses one straight or side connection at each end. Range: 7 tiles.",
        rotationVariants: [0, 1, 2, 3, 4, 5], dimensions: vector(1, 1), isUnlocked: () => true,
    });
    for (let variant = 0; variant < 6; variant++) {
        mod.modInterface.registerSprite(spritePath(variant), SMART_TUNNEL_SPRITES[variant]);
        mod.modInterface.registerSprite(spritePath(variant, true), SMART_TUNNEL_BLUEPRINTS[variant]);
    }
    for (const method of ["getSprite", "getPreviewSprite", "getBlueprintSprite"]) patch(mod, owner, method, function (original, args) {
        return args[1] === VARIANT ? game.Loader.getSprite(spritePath(args[0], method === "getBlueprintSprite")) : original(...args);
    });
    patch(mod, owner, "getSilhouetteColor", function (original, args) {
        return args[0] === VARIANT ? ["#6d9dff", "#71ff9c"][args[1] % 2] : original(...args);
    });
    patch(mod, owner, "getSpecialOverlayRenderMatrix", function (original, args) {
        return args[2] === VARIANT ? matrices[args[1]][args[0]] : original(...args);
    });
    patch(mod, owner, "updateVariants", function (original, args) {
        return args[2] === VARIANT ? configure(args[0], args[1]) : original(...args);
    });
    patch(mod, owner, "computeOptimalDirectionAndRotationVariantAtTile", function (original, args) {
        return args[0].variant === VARIANT ? placement(args[0]) : original(...args);
    });
    // 原版取最后一档作为失效半径；SI 的 7 格小于二级的 9 格，仍需覆盖最长一档。
    patch(mod, game.StaleAreaDetector, "recomputeOnComponentsChanged", function (original, args) {
        if (this.name === "underground-belt") args[1] = Math.max(...game.globalConfig.undergroundBeltMaxTilesByTier);
        return original(...args);
    });
    mod.modInterface.registerGameSystem({ id: "twelvefoldSmartTunnel", systemClass: SmartTunnelSystem, before: "undergroundBelt" });
}
