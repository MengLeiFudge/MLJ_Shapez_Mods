import { game, patch, direction, type Engine } from "./api.ts";
import straight from "../../assets/wires-plus/straight.png";
import straightBlueprint from "../../assets/wires-plus/straight-blueprint.png";
import straightTutorial from "../../assets/wires-plus/straight-tutorial.png";
import corner from "../../assets/wires-plus/corner.png";
import cornerBlueprint from "../../assets/wires-plus/corner-blueprint.png";
import cornerTutorial from "../../assets/wires-plus/corner-tutorial.png";

const TUNNELS = [
    { variant: "twelvefoldStraight", ports: [direction.top, direction.bottom], matrix: [0, 1, 0, 0, 1, 0, 0, 1, 0], sprite: straight, blueprint: straightBlueprint, tutorial: straightTutorial },
    { variant: "twelvefoldCorner", ports: [direction.right, direction.bottom], matrix: [0, 0, 0, 0, 1, 1, 0, 1, 0], sprite: corner, blueprint: cornerBlueprint, tutorial: cornerTutorial },
].map(spec => ({ ...spec, rotations: game.generateMatrixRotations(spec.matrix) }));

const tunnelFor = (entity: Engine): typeof TUNNELS[number] | undefined => entity?.components.WireTunnel
    ? TUNNELS.find(spec => spec.variant === entity.components.StaticMapEntity.getVariant()) : undefined;

/** incoming 是沿线行进方向，取反后才是进入隧道的端口。原版十字仍直通。 */
function exitDirection(entity: Engine, incoming: Engine): Engine | null {
    const spec = tunnelFor(entity); if (!spec) return incoming;
    const map = entity.components.StaticMapEntity, side = map.worldDirectionToLocal(game.enumInvertedDirections[incoming]);
    const index = spec.ports.indexOf(side);
    return index < 0 ? null : map.localDirectionToWorld(spec.ports[1 - index]);
}

export function installWireTunnels(mod: Engine): void {
    const owner = game.MetaWireTunnelBuilding;
    for (const spec of TUNNELS) mod.modInterface.addVariantToExistingBuilding(owner, spec.variant, {
        regularSpriteBase64: spec.sprite, blueprintSpriteBase64: spec.blueprint, tutorialImageBase64: spec.tutorial,
        isUnlocked: () => true,
    });
    // 原版接口不接收 variant；十字旋转后仍与原形相同，新增两种需要可旋转。
    patch(mod, owner, "getIsRotateable", function () { return true });
    patch(mod, owner, "getSpecialOverlayRenderMatrix", function (original, args) {
        const spec = TUNNELS.find(spec => spec.variant === args[2]);
        return spec ? spec.rotations[args[0]] : original(...args);
    });
    // 沿用原版网络、颜色隔离、引脚和隧道缓存，仅让队列携带转弯后的方向。
    patch(mod, game.WireSystem, "findSurroundingWireTargets", function (_original, args) {
        const [origin, directions, network, variantMask = null] = args;
        const targets: Engine[] = [];
        for (const initialDirection of directions) {
            const visited = new Set<string>(), queue: { entity: Engine; tile: Engine; incoming: Engine }[] = [];
            const enqueue = (tile: Engine, incoming: Engine): void => {
                for (const entity of this.root.map.getLayersContentsMultipleXY(tile.x, tile.y)) queue.push({ entity, tile, incoming });
            };
            enqueue(origin.add(game.enumDirectionToVector[initialDirection]), initialDirection);
            for (let index = 0; index < queue.length; index++) {
                const { entity, tile, incoming } = queue[index]!, wire = entity.components.Wire;
                if (wire && !wire.linkedNetwork && (!variantMask || wire.variant === variantMask)) targets.push({ entity });
                const pins = entity.components.WiredPins, map = entity.components.StaticMapEntity;
                if (pins) {
                    for (const slot of pins.slots) {
                        if (!slot.linkedNetwork && map.localTileToWorld(slot.pos).equals(tile) && map.localDirectionToWorld(slot.direction) === game.enumInvertedDirections[incoming]) targets.push({ entity, slot });
                    }
                } else if (entity.components.WireTunnel) {
                    const key = `${entity.uid}:${incoming}`;
                    if (visited.has(key)) continue;
                    visited.add(key);
                    const outgoing = exitDirection(entity, incoming);
                    if (outgoing === null) continue;
                    enqueue(map.origin.add(game.enumDirectionToVector[outgoing]), outgoing);
                    const tunnel = entity.components.WireTunnel;
                    if (!tunnel.linkedNetworks.includes(network)) tunnel.linkedNetworks.push(network);
                    if (!network.tunnels.includes(entity)) network.tunnels.push(entity);
                }
            }
        }
        return targets;
    });
    patch(mod, game.GameLogic, "computeWireEdgeStatus", function (original, args) {
        const { tile, edge } = args[0], next = tile.add(game.enumDirectionToVector[edge]);
        const neighbor = this.root.map.getTileContent(next, "wires");
        if (!tunnelFor(neighbor) || exitDirection(neighbor, edge) !== null) return original(...args);
        // 封闭面不能接导线，但同格实体层的原版信号口仍可独立连接。
        return this.root.map.getLayersContentsMultipleXY(next.x, next.y).some((entity: Engine) => {
            const map = entity.components.StaticMapEntity;
            return entity.components.WiredPins?.slots.some((slot: Engine) => map.localTileToWorld(slot.pos).equals(next) && map.localDirectionToWorld(slot.direction) === game.enumInvertedDirections[edge]);
        });
    });
}
