import { paint, ring, type Shape } from "./shape.ts";
import { adjacentEdges, ALL_ANGLES, colorMask, countMask, geometryTemplate, maskShape, safeSeams, seamTemplate } from "./templates.ts";

export type Signal = boolean | Shape;
export interface Sample { inputs: Signal[]; expected: Signal }
export interface Challenge {
    id: string; deliveries: number; needs: string[]; rewards: string[];
    bits: Sample[]; shapes?: Sample[];
}
/** 基础门路线逐项覆盖局部真值表。整图路线由同一批已开放的工具完成。 */
function truth(count: number, expected: (...bits: boolean[]) => boolean): Sample[] {
    return Array.from({ length: 1 << count }, (_, value) => {
        const inputs = Array.from({ length: count }, (_, i) => !!(value & (1 << i)));
        return { inputs, expected: expected(...inputs) };
    });
}
const masks = [0, 1, 2, 3, 0x801, 0xaaa, 0x555, 0x73c, 0xf81, ALL_ANGLES];
const pairs = [[0, 0], [1, 0], [0, 1], [1, 2], [3, 1], [1, 3], [0x801, 0x800], [0xaaa, 0x555],
    [0x555, 0x555], [0xfff, 0xaaa], [0xf81, 0x73c], [0xaaa, 0xfff], [0x73c, 0xf81], [0xfff, 0xfff]] as const;
const blanks = [ring("E"), ring("EAND"), ring("N"), ring("DANEAN")];
const painted = blanks.flatMap((blank, i) => [0, 3, 7].map(edge => {
    const red = paint(seamTemplate(blank, 1 << edge), "r");
    return paint(seamTemplate(red, 1 << ((edge + i * 2 + 1) % 12)), "b");
}));
export const CHALLENGES: readonly Challenge[] = [
    { id: "mask", deliveries: 1, needs: [], rewards: ["maskAnd", "maskOr", "maskNot", "nand", "nor", "xnor"],
        bits: truth(3, (a, b, forbidden) => (a || b) && !forbidden) },
    { id: "rgb", deliveries: 1, needs: [], rewards: ["maskColor", "maskPiece", "maskSeams"],
        bits: truth(4, (r, g, b, cyan) => cyan ? g && b : !r && !g && !b) },
    { id: "edge", deliveries: 2, needs: ["mask"], rewards: ["makeSeams", "geometryTemplate"],
        bits: truth(3, (a, previous, blocked) => a && previous && !blocked),
        shapes: masks.flatMap(a => [0, 0x101, 0x800].map(blocked => ({
            inputs: [maskShape(a), maskShape(blocked)], expected: maskShape(adjacentEdges(a) & ~blocked),
        }))) },
    { id: "clear", deliveries: 2, needs: ["rgb"], rewards: ["simulateTemplateErase"],
        bits: truth(4, (a, b, c, d) => !(a && b || c && d)) },
    { id: "contains", deliveries: 3, needs: ["mask"], rewards: ["maskContains", "compareGreater", "compareLess"],
        bits: truth(4, (a, b, c, d) => (a || !c) && (b || !d)),
        shapes: pairs.map(([a, b]) => ({ inputs: [maskShape(a), maskShape(b)], expected: (a & b) === b })) },
    { id: "cut", deliveries: 3, needs: ["edge", "rgb"], rewards: ["makeTrimLeft", "makeTrimRight", "simulateTemplateCut"],
        bits: truth(4, (red, blue, left, requested) => red && !blue && left && requested),
        shapes: [...painted, ring("EAND", "r"), ring("DNA", "p")].flatMap(shape => [ALL_ANGLES, 0x555, 0x801].map(requested => {
            const selected = colorMask(shape, "r") & ~colorMask(shape, "b") & requested;
            return { inputs: [shape, maskShape(requested)], expected: geometryTemplate(shape, selected) };
        })) },
    { id: "priority", deliveries: 4, needs: ["contains", "rgb"], rewards: ["simulatePaint"],
        bits: truth(4, (a, b, c, d) => Number(a) + Number(b) <= Number(c) + Number(d)),
        shapes: pairs.map(([a, b]) => ({ inputs: [maskShape(a), maskShape(b)], expected: countMask(a) <= countMask(b) })) },
    { id: "safe", deliveries: 5, needs: ["cut", "priority", "clear"], rewards: ["safeSeams"],
        bits: truth(5, (a, b, c, d, e) => !a && !(b && c) && !(d && e)),
        shapes: blanks.flatMap(blank => [0, 5, 11].flatMap(edge => [0, 1, 2, 3, 4, 7, 9, 10, 11].map(distance => {
            const forbidden = 1 << ((edge + distance) % 12);
            return { inputs: [seamTemplate(blank, 1 << edge), maskShape(forbidden)], expected: !!(safeSeams(blank, forbidden) & (1 << edge)) };
        }))) },
];
export const TRIAL_INDEX = 6;
export const challengeForTool = new Map(CHALLENGES.flatMap(task => task.rewards.map(id => [id, task.id] as const)));
