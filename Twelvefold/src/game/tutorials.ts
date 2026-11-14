import { BUILDINGS, BUILDING_BY_ID, catalogEntry, type BuildingEntry, type RolePort, type Side } from "./catalog.ts";
import { buildingArtwork } from "./artwork.ts";
import { SMART_TUNNEL_SPRITES } from "./borrowed-assets.ts";
import type { Engine } from "./api.ts";
import belt from "../../assets/vanilla/belt.png";
import merger from "../../assets/vanilla/balancer-merger.png";
import splitter from "../../assets/vanilla/balancer-splitter.png";

const TILE = 48;
const directions: Record<Side, readonly [number, number, number]> = { top: [0, -1, 0], right: [1, 0, 90], bottom: [0, 1, 180], left: [-1, 0, 270] };
const cache = new Map<string, string>();

/** 用真实机身和端口摆接法；导线与传送带各自连接，不展示整条解题工艺。 */
class UsageScene {
    private parts: string[] = [];
    constructor(private columns: number, private rows: number) {}
    image(source: string, x: number, y: number, width = 1, height = 1, rotation = 0): void {
        this.parts.push(`<image href="${source}" x="${x * TILE}" y="${y * TILE}" width="${width * TILE}" height="${height * TILE}" transform="rotate(${rotation} ${(x + width / 2) * TILE} ${(y + height / 2) * TILE})"/>`);
    }
    connect(port: RolePort, x: number, y: number, output: boolean, signal = false): void {
        const [dx, dy, angle] = directions[port.side], column = x + port.x, row = y + port.y;
        if (signal) {
            const cx = (column + .5) * TILE, cy = (row + .5) * TILE;
            this.parts.push(`<path d="M${cx + dx * TILE / 2} ${cy + dy * TILE / 2} L${cx + dx * TILE * 2} ${cy + dy * TILE * 2}" stroke="#5a9c99" stroke-width="5" fill="none"/><circle cx="${cx + dx * TILE * 2}" cy="${cy + dy * TILE * 2}" r="5" fill="#5a9c99"/>`);
        } else {
            for (let distance = 1; distance <= 2; distance++) this.image(belt, column + dx * distance, row + dy * distance, 1, 1, output ? angle : (angle + 180) % 360);
        }
    }
    building(entry: BuildingEntry, x: number, y: number): void {
        entry.inputs.forEach(port => this.connect(port, x, y, false));
        entry.outputs.forEach(port => this.connect(port, x, y, true));
        entry.signals.forEach(port => this.connect(port, x, y, false, true));
        const source = entry.variant === "twoPorts" ? entry.id === "merge" ? merger : splitter : buildingArtwork(entry);
        this.image(source, x, y, entry.width, entry.height);
    }
    tunnels(secondTier: boolean): void {
        this.parts.push(`<path d="M${2.5 * TILE} ${3 * TILE} V${6 * TILE}" stroke="#8a9ba7" stroke-width="5" stroke-dasharray="8 8" fill="none"/>`);
        for (const [index, row] of [[1, 2], [0, 6]] as const) {
            this.image(SMART_TUNNEL_SPRITES[index]!, 2, row);
            if (secondTier) this.parts.push(`<text x="${(2 + 160 / 192) * TILE}" y="${(row + 164 / 192) * TILE}" text-anchor="end" font-family="sans-serif" font-size="${32 / 192 * TILE}" font-weight="bold" stroke="#edf1f1" stroke-width="${5 / 192 * TILE}" paint-order="stroke" fill="#363b47">II</text>`);
        }
        this.connect({ role: "main", side: "bottom", x: 0, y: 0 }, 2, 6, false);
        this.connect({ role: "product", side: "top", x: 0, y: 0 }, 2, 2, true);
    }
    render(): string {
        const width = this.columns * TILE, height = this.rows * TILE;
        const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}"><defs><pattern id="grid" width="${TILE}" height="${TILE}" patternUnits="userSpaceOnUse"><rect width="${TILE}" height="${TILE}" fill="#f7f8fa"/><path d="M0 ${TILE} V0 H${TILE}" stroke="#e7e9ed" stroke-width="1" fill="none"/></pattern></defs><rect width="${width}" height="${height}" rx="8" fill="url(#grid)"/>${this.parts.join("")}</svg>`;
        return `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}`;
    }
}

export function tutorialArtwork(entry: BuildingEntry): string {
    const key = `${entry.metaId}:${entry.variant}`, cached = cache.get(key); if (cached) return cached;
    let scene: UsageScene;
    if (entry.id.startsWith("hyper")) {
        scene = new UsageScene(7, 9);
        scene.building(BUILDING_BY_ID.get("hyperOut")!, 3, 2);
        scene.building(BUILDING_BY_ID.get("hyperline")!, 3, 4);
        scene.building(BUILDING_BY_ID.get("hyperIn")!, 3, 5);
    } else if (entry.id === "tunnel1" || entry.id === "tunnel2") {
        scene = new UsageScene(5, 9); scene.tunnels(entry.id === "tunnel2");
    } else {
        scene = new UsageScene(entry.width + 4, entry.height + 4); scene.building(entry, 2, 2);
    }
    const image = scene.render(); cache.set(key, image); return image;
}
export function installTutorials(mod: Engine): void {
    for (const entry of BUILDINGS.filter(entry => entry.kind !== "native" || entry.id === "tunnel1" || entry.id === "tunnel2")) {
        mod.modInterface.setBuildingTutorialImage(entry.metaId, entry.variant, tutorialArtwork(entry));
        if (entry.id === "merge" || entry.id === "split") {
            const compatible = catalogEntry(entry.metaId, "twoPorts")!;
            mod.modInterface.setBuildingTutorialImage(compatible.metaId, compatible.variant, tutorialArtwork(compatible));
        }
    }
}
