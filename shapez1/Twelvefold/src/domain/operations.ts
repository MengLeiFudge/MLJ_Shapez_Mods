import { Shape, paint, seam, trim, isDye, type Dye } from "./shape.ts";
import { cutTemplate, eraseTemplate } from "./templates.ts";
export type Operation = "seamCut" | "seamErase" | "trimLeft" | "trimRight" | "rotate" | "paint" | "templateCut" | "templateErase";
interface OperationInputs { shape: Shape | null; dye?: Dye | null; steps?: number; template?: Shape | null }
/** 实体和虚拟加工共用。缺少有效输入时暂停，合法的无变化加工仍输出原件。 */
export function operate(operation: Operation, { shape, dye, steps, template }: OperationInputs): Shape | null {
    if (!(shape instanceof Shape) || !shape.whole) return null;
    switch (operation) {
        case "seamCut": return seam(shape, true);
        case "seamErase": return seam(shape, false);
        case "trimLeft": return trim(shape, true);
        case "trimRight": return trim(shape, false);
        case "rotate": return Number.isSafeInteger(steps) ? shape.rotate(steps!) : null;
        case "paint": return isDye(dye) ? paint(shape, dye) : null;
        case "templateCut": return template?.whole ? cutTemplate(shape, template) : null;
        case "templateErase": return template?.whole ? eraseTemplate(shape, template) : null;
    }
}
