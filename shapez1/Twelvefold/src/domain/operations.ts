import { Shape, paint, seam, trim, isDye, type Dye } from "./shape.ts";
import { cutTemplate, eraseTemplate } from "./templates.ts";
export type Operation = "seamCut" | "seamErase" | "trimLeft" | "trimRight" | "rotate" | "paint" | "templateCut" | "templateErase";
export interface OperationInputs { shapes: readonly (Shape | null)[]; dye?: Dye | null; steps?: number | null; template?: Shape | null }
export interface OperationResult { valid: boolean; canProcess: boolean; products: readonly (Shape | null)[] }
export const OPERATION_ARITY: Record<Operation, readonly [number, number]> = {
    seamCut: [1, 1], seamErase: [1, 1], trimLeft: [1, 1], trimRight: [1, 1], rotate: [1, 1], paint: [1, 1], templateCut: [1, 1], templateErase: [1, 1],
};
/** 实体、虚拟加工和订单生成共同使用；完整物料无变化时仍输出原件。 */
export function operate(operation: Operation, input: OperationInputs): OperationResult {
    const [count, outputs] = OPERATION_ARITY[operation];
    const invalid = (): OperationResult => ({ valid: false, canProcess: false, products: Array<null>(outputs).fill(null) });
    if (input.shapes.length < count || input.shapes.slice(0, count).some(shape => !(shape instanceof Shape) || !shape.whole)) return invalid();
    if (operation === "paint" && !isDye(input.dye)) return invalid();
    if (operation === "rotate" && !Number.isSafeInteger(input.steps)) return invalid();
    if ((operation === "templateCut" || operation === "templateErase") && !input.template?.whole) return invalid();
    const a = input.shapes[0]!;
    let products: Shape[];
    switch (operation) {
        case "seamCut": products = [seam(a, true)]; break;
        case "seamErase": products = [seam(a, false)]; break;
        case "trimLeft": products = [trim(a, true)]; break;
        case "trimRight": products = [trim(a, false)]; break;
        case "rotate": products = [a.rotate(input.steps!)]; break;
        case "paint": products = [paint(a, input.dye!)]; break;
        case "templateCut": products = [cutTemplate(a, input.template!)]; break;
        case "templateErase": products = [eraseTemplate(a, input.template!)]; break;
    }
    return { valid: true, canProcess: true, products };
}
