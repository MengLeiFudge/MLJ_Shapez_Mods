import { Shape, RAW_SHAPES, COLOR_HEX, ring, seam, trim, paint, type Color } from "../domain/shape.ts";
import { operate, type Operation } from "../domain/operations.ts";
import { campaign } from "../domain/campaign.ts";
import { BUILDINGS, type BuildingEntry } from "./catalog.ts";
import { buildingArtwork } from "./artwork.ts";
import { drawShape } from "./shapes.ts";
import type { Engine } from "./api.ts";

type Example = Shape | Color | boolean;
const cache = new Map<string, string>();
const virtual: Record<string, Operation> = { simulateRotate: "rotate", simulateSeamCut: "seamCut", simulateSeamErase: "seamErase", simulateTrimLeft: "trimLeft", simulateTrimRight: "trimRight", simulatePaint: "paint", simulateTemplateCut: "templateCut", simulateTemplateErase: "templateErase" };
function examples(entry: BuildingEntry): { inputs: Example[]; outputs: Example[] } | null {
    const circle = RAW_SHAPES[0], colored = paint(seam(circle, true), "r"), asymmetric = trim(colored, true);
    const operation = entry.machine?.operation ?? virtual[entry.id];
    if (operation) {
        const templated = operation === "templateCut" || operation === "templateErase";
        const shapes = [operation === "seamErase" || operation === "templateErase" ? colored : operation === "rotate" ? asymmetric : operation === "paint" ? seam(circle, true) : circle];
        const template = trim(seam(circle, true), true);
        const products = operate(operation, { shapes, dye: "b", steps: entry.machine?.steps ?? 1, template }).products;
        return { inputs: operation === "paint" ? [...shapes, "b"] : templated ? [...shapes, template] : shapes, outputs: products.filter((shape): shape is Shape => shape !== null) };
    }
    if (entry.id === "analyzePiece") return { inputs: [asymmetric], outputs: [ring(asymmetric.layers[0]![0]!.piece)] };
    if (entry.id === "analyzeColor") return { inputs: [asymmetric], outputs: [asymmetric.layers[0]![0]!.color] };
    if (entry.id === "analyzeSeam") return { inputs: [asymmetric], outputs: [asymmetric.layers[0]![0]!.seam] };
    if (entry.id === "target1" || entry.id === "target2") return { inputs: [], outputs: [campaign()[5]!.goals[0]!.shape] };
    if (["nand", "nor", "xnor"].includes(entry.id)) return { inputs: [true, false], outputs: [entry.id === "nand"] };
    return null;
}
function picture(value: Example): string {
    if (value instanceof Shape) {
        const canvas = document.createElement("canvas"); canvas.width = canvas.height = 96;
        const context = canvas.getContext("2d"); if (!context) throw new Error("Twelvefold: tutorial canvas unavailable");
        drawShape(value, context, 96);
        return `<image href="${canvas.toDataURL("image/png")}" width="80" height="80"/>`;
    }
    if (typeof value === "string") return `<circle cx="40" cy="40" r="27" fill="${COLOR_HEX[value]}" stroke="#63656b" stroke-width="4"/>`;
    return `<rect x="15" y="15" width="50" height="50" rx="7" fill="#dfe0e7" stroke="#63656b" stroke-width="4"/><text x="40" y="51" text-anchor="middle" font-family="sans-serif" font-weight="bold" font-size="30" fill="#63656b">${value ? "1" : "0"}</text>`;
}
/** 用途示意复用实际建筑图和领域运算，箭头表示加工关系，不替换建筑端口图。 */
export function tutorialArtwork(entry: BuildingEntry): string | null {
    const cached = cache.get(entry.id); if (cached) return cached;
    const example = examples(entry); if (!example) return null;
    const height = Math.max(1, example.inputs.length, example.outputs.length) * 98 + 24;
    const rows = (values: Example[], x: number): string => values.map((value, index) => {
        const y = (height - values.length * 98) / 2 + index * 98;
        return `<g transform="translate(${x} ${y})">${picture(value)}${values.length > 1 ? `<text x="40" y="94" text-anchor="middle" font-family="sans-serif" font-weight="bold" font-size="15" fill="#63656b">${index ? "B" : "A"}</text>` : ""}</g>`;
    }).join("");
    const w = entry.width * 60, h = entry.height * 60, mid = height / 2;
    const arrow = (x: number): string => `<path d="M${x} ${mid} h42 m-13 -12 l13 12 -13 12" fill="none" stroke="#819b91" stroke-width="7" stroke-linejoin="round"/>`;
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="440" height="${height}" viewBox="0 0 440 ${height}"><rect width="440" height="${height}" rx="7" fill="#edf1f1"/>${rows(example.inputs, 12)}${example.inputs.length ? arrow(108) : ""}<image href="${buildingArtwork(entry)}" x="${220 - w / 2}" y="${mid - h / 2}" width="${w}" height="${h}"/>${arrow(290)}${rows(example.outputs, 348)}</svg>`;
    const image = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}`; cache.set(entry.id, image); return image;
}
export function installTutorials(mod: Engine): void {
    for (const entry of BUILDINGS.filter(entry => entry.kind === "machine" || entry.kind === "circuit")) {
        const image = tutorialArtwork(entry);
        if (image) mod.modInterface.setBuildingTutorialImage(entry.metaId, entry.variant, image);
    }
}
