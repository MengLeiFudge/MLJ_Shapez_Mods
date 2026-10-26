export const SLOT_COUNT = 12;
export const PIECES = ["E", "N", "D", "A"] as const;
export type Piece = (typeof PIECES)[number];
export const COLORS = ["r", "o", "y", "l", "g", "m", "c", "h", "b", "z", "p", "i", "w", "u"] as const;
export type Color = (typeof COLORS)[number];
export type Dye = "r" | "g" | "b";
/** seam 是本角与逆时针前角间的缝；空角仅用于分析信号。 */
export interface Slot { readonly piece: Piece; readonly color: Color; readonly seam: boolean }
export type Layer = readonly (Slot | null)[];
export const COLOR_HEX: Record<Color, string> = {
    r: "#f34d55", o: "#ed923c", y: "#eee052", l: "#a5d64b", g: "#57c75b", m: "#46cf9d", c: "#46cbd3",
    h: "#60a9e8", b: "#527de4", z: "#815ad7", p: "#ba5dcf", i: "#e76b9c", w: "#f2f0e7", u: "#aaaeb9",
};
export const mod12 = (n: number): number => ((n % SLOT_COUNT) + SLOT_COUNT) % SLOT_COUNT;
const isPiece = (value: string): value is Piece => (PIECES as readonly string[]).includes(value);
export const isColor = (value: unknown): value is Color => typeof value === "string" && (COLORS as readonly string[]).includes(value);
export const isDye = (value: unknown): value is Dye => value === "r" || value === "g" || value === "b";

/** 不可变单层图形；加工保留绝对朝向，交付使用旋转等价码。 */
export class Shape {
    readonly layers: readonly Layer[];
    readonly key: string;
    private canonicalKey?: string;
    constructor(layers: readonly Layer[]) {
        if (layers.length !== 1) throw new Error("Expected one layer");
        this.layers = Object.freeze(layers.map(layer => {
            if (layer.length !== SLOT_COUNT || !layer.some(Boolean)) throw new Error("Invalid twelve-slot layer");
            return Object.freeze(layer.map((slot, i) => {
                if (!slot) return null;
                if (!isPiece(slot.piece) || !isColor(slot.color) || typeof slot.seam !== "boolean") throw new Error("Invalid material");
                if (!slot.seam && !layer[mod12(i - 1)]) throw new Error("Connection to an empty slot");
                return Object.freeze({ ...slot });
            }));
        }));
        this.key = this.layers[0]!.map(slot => slot ? (slot.seam ? slot.piece : slot.piece.toLowerCase()) + slot.color : "--").join("");
    }
    static parse(key: string): Shape {
        if (typeof key !== "string" || key.length !== 24) throw new Error("Expected twelve slots in one layer");
        return new Shape([Array.from({ length: SLOT_COUNT }, (_, i): Slot | null => {
            const code = key.slice(i * 2, i * 2 + 2);
            if (code === "--") return null;
            const letter = code[0]!, piece = letter.toUpperCase(), color = code[1]!;
            if (!isPiece(piece) || !isColor(color) || !/[ENDAenda]/.test(letter)) throw new Error("Invalid shape code");
            return { piece, color, seam: letter === piece };
        })]);
    }
    get whole(): boolean { return this.layers[0]!.every(Boolean) }
    rotate(steps: number): Shape {
        if (!Number.isSafeInteger(steps)) throw new Error("Rotation must be an integer");
        const shift = mod12(steps);
        return shift ? new Shape([Array.from({ length: SLOT_COUNT }, (_, i) => this.layers[0]![mod12(i - shift)]!)]) : this;
    }
    get canonical(): string { return this.canonicalKey ??= Array.from({ length: SLOT_COUNT }, (_, i) => this.rotate(i).key).sort()[0]! }
    equivalent(other: Shape): boolean { return this.canonical === other.canonical }
}

export function blocks(layer: Layer): number[][] {
    const starts = layer.flatMap((slot, i) => slot && (slot.seam || !layer[mod12(i - 1)]) ? [i] : []);
    if (!starts.length) return [Array.from({ length: SLOT_COUNT }, (_, i) => i)];
    return starts.map(start => {
        const result = [start];
        for (let n = 1; n < SLOT_COUNT; n++) {
            const next = mod12(start + n);
            if (!layer[next] || layer[next]!.seam) break;
            result.push(next);
        }
        return result;
    });
}
export function seam(shape: Shape, open: boolean): Shape {
    const layer = shape.layers[0]!;
    if (!layer[0] || !layer[11] || layer[0].seam === open) return shape;
    return new Shape([layer.map((slot, i) => slot && { ...slot,
        seam: i === 0 ? open : slot.seam, color: !open && (i === 0 || i === 11) ? "u" : slot.color,
    })]);
}
export function trim(shape: Shape, left: boolean): Shape {
    const changes: Record<Piece, Piece> = left ? { E: "A", D: "N", A: "A", N: "N" } : { E: "D", A: "N", D: "D", N: "N" };
    return new Shape([shape.layers[0]!.map((slot, i) => slot && i === 0 ? { ...slot, piece: changes[slot.piece] } : slot)]);
}
export function swap(a: Shape, b: Shape): [Shape, Shape] {
    const join = (right: Shape, left: Shape): Shape => new Shape([Array.from({ length: SLOT_COUNT }, (_, i) => {
        const slot = (i < 6 ? right : left).layers[0]![i];
        return slot ? { ...slot, seam: i === 0 || i === 6 || slot.seam } : null;
    })]);
    return [join(a, b), join(b, a)];
}
/** 色数在应用启动后按扩展安装情况配置；一次游戏进程内不切换规则。 */
export type ColorMode = 7 | 13;
export let colorMode: ColorMode = 7;
export function configureColors(mode: ColorMode): void { colorMode = mode }
export const BASIC_COLORS: readonly Color[] = ["r", "y", "g", "c", "b", "p", "w", "u"];
/** 旧偏色仍可解码；七色模式再次染到它时，按其两种原色成分归并。 */
const COLOR_BITS: Record<Color, number> = { u: 0, r: 1, g: 2, b: 4, o: 3, y: 3, l: 3, m: 6, c: 6, h: 6, z: 5, p: 5, i: 5, w: 7 };
const BITS_COLOR: readonly Color[] = ["u", "r", "g", "y", "b", "p", "c", "w"];

/** 色阶只表示可见状态；重复加色向该原色移动一档，第三原色使双色态变白。 */
const COLOR_PAIRS: readonly (readonly [Dye, Color, Color, Color, Dye])[] = [
    ["r", "o", "y", "l", "g"], ["g", "m", "c", "h", "b"], ["b", "z", "p", "i", "r"],
];
export function mix(color: Color, dye: Dye): Color {
    if (colorMode === 7) return BITS_COLOR[COLOR_BITS[color] | COLOR_BITS[dye]]!;
    if (color === "u") return dye;
    if (color === "w" || color === dye) return color;
    for (const pair of COLOR_PAIRS) {
        const index = pair.indexOf(color);
        if (index < 0) continue;
        const direction = dye === pair[0] ? -1 : dye === pair[4] ? 1 : 0;
        if (!direction) { if (index > 0 && index < 4) return "w"; continue }
        if (index === 0 || index === 4) return pair[2];
        return pair[index + direction]!;
    }
    return "w";
}
export const DYE_CAPACITY = 8;
export const DYE_COST: Record<Piece, number> = { E: 6, D: 3, A: 3, N: 2 };
export function paint(shape: Shape, dye: Dye): Shape {
    const layer = shape.layers[0]!;
    if (!layer.some(slot => slot?.seam)) return shape;
    const covered = new Set<number>();
    for (const block of blocks(layer)) {
        for (const path of [block, [...block].reverse()]) {
            let remaining = DYE_CAPACITY;
            for (const index of path) {
                const cost = DYE_COST[layer[index]!.piece];
                if (remaining < cost) break;
                remaining -= cost; covered.add(index);
            }
        }
    }
    return new Shape([layer.map((slot, i) => slot && covered.has(i) ? { ...slot, color: mix(slot.color, dye) } : slot)]);
}
export function ring(period: string, color: Color = "u"): Shape {
    if (!period.length || SLOT_COUNT % period.length !== 0 || ![...period].every(isPiece)) throw new Error("Invalid raw period");
    return new Shape([Array.from({ length: SLOT_COUNT }, (_, i) => ({ piece: period[i % period.length] as Piece, color, seam: false }))]);
}
export const RAW_SHAPES = [ring("E")] as const;
