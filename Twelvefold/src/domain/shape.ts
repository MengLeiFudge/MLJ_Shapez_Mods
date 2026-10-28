export const SLOT_COUNT = 12;
export const PIECES = ["E", "N", "D", "A"] as const;
export type Piece = (typeof PIECES)[number];
export const HUES = ["r", "g", "b", "y", "c", "p", "w"] as const;
export type Dye = (typeof HUES)[number];
export const COLORS = ["u", "r", "R", "g", "G", "b", "B", "c", "C", "p", "P", "y", "Y", "w", "W"] as const;
export type Color = (typeof COLORS)[number];

/** seam 是本角与逆时针前角间的缝；空角仅用于分析信号。 */
export interface Slot { readonly piece: Piece; readonly color: Color; readonly seam: boolean }
export type Layer = readonly (Slot | null)[];
export const COLOR_HEX: Record<Color, string> = {
    r: "#f39a9f", R: "#c73546", g: "#a2d69c", G: "#388c4a", b: "#9db9ed", B: "#3b61bd",
    y: "#f5eaa0", Y: "#d4b735", c: "#9edfe0", C: "#289ba5", p: "#d4a7e3", P: "#9751b0",
    w: "#d9d5c8", W: "#ffffff", u: "#858996",
};
export const mod12 = (n: number): number => ((n % SLOT_COUNT) + SLOT_COUNT) % SLOT_COUNT;
const isPiece = (value: string): value is Piece => (PIECES as readonly string[]).includes(value);
export const isColor = (value: unknown): value is Color => typeof value === "string" && (COLORS as readonly string[]).includes(value);
export const isDye = (value: unknown): value is Dye => typeof value === "string" && (HUES as readonly string[]).includes(value);
export const dyeHue = (color: unknown): Dye | null => typeof color === "string" && isDye(color.toLowerCase()) ? color.toLowerCase() as Dye : null;
/** 0.2 偏色按最近的基础色迁移；新短码用大小写区分深浅。 */
export function decodeColor(code: string): Color | null {
    return isColor(code) ? code : ({ o: "y", l: "g", m: "c", h: "b", z: "p", i: "r" } as Record<string, Color>)[code] ?? null;
}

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
            const letter = code[0]!, piece = letter.toUpperCase(), color = decodeColor(code[1]!);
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
/** 染料在混色机混合；图形只接受同色加深，异色不改变状态。 */
export function mix(color: Color, dye: Dye): Color {
    if (color === "u") return dye;
    return dyeHue(color) === dye ? dye.toUpperCase() as Color : color;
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
