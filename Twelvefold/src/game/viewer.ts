import { blocks } from "../domain/shape.ts";
import { text, language } from "../i18n/index.ts";
import { game, patch, type Engine } from "./api.ts";
import { fromDefinition, drawShape } from "./shapes.ts";
/** 单层详情按真实连续块分组，包括跨主轴相连的角。 */
export function installViewer(mod: Engine): void {
    mod.modInterface.registerCss(`
#ingame_HUD_ShapeViewer .dialogInner{max-width:90vw;box-sizing:border-box}
#ingame_HUD_ShapeViewer .title{flex-shrink:0}
#ingame_HUD_ShapeViewer .content[data-layers]{width:auto;max-width:88vw;min-height:0;overflow:hidden}
#ingame_HUD_ShapeViewer .content .infoArea{flex-shrink:0}
#ingame_HUD_ShapeViewer .renderArea.tf-shape{display:flex;flex-direction:column;align-items:center;gap:12px;min-height:0;max-height:65vh;overflow:auto;pointer-events:auto;box-sizing:border-box;padding:12px}
#ingame_HUD_ShapeViewer .tf-shape>*{flex-shrink:0}
#ingame_HUD_ShapeViewer .tf-shape canvas{width:180px;height:180px;flex-shrink:0}
#ingame_HUD_ShapeViewer .tf-shape code{direction:ltr;unicode-bidi:isolate;font:1.2em/1.3 monospace;user-select:text;word-break:break-all;max-width:100%}
#ingame_HUD_ShapeViewer .tf-blocks{display:flex;flex-wrap:wrap;gap:12px;justify-content:center}
#ingame_HUD_ShapeViewer .tf-blocks table{font:inherit;border-collapse:collapse;background:#eee;border:1px solid rgba(0,10,20,.2)}
#ingame_HUD_ShapeViewer .tf-blocks caption{padding:6px;font-weight:bold}
#ingame_HUD_ShapeViewer .tf-blocks th,#ingame_HUD_ShapeViewer .tf-blocks td{padding:4px 8px;text-align:center;border-bottom:1px solid rgba(0,10,20,.2)}
html[data-theme=dark] #ingame_HUD_ShapeViewer .tf-blocks table{background:rgba(0,10,20,.2)}
html[data-theme=dark] #ingame_HUD_ShapeViewer .tf-blocks table,html[data-theme=dark] #ingame_HUD_ShapeViewer .tf-blocks th,html[data-theme=dark] #ingame_HUD_ShapeViewer .tf-blocks td{border-color:rgba(255,255,255,.2)}
`);
    patch(mod, game.HUDShapeViewer, "renderForShape", function (original, args) {
        const shape = fromDefinition(args[0]);
        this.title.replaceChildren(document.createTextNode(shape ? text(this.root, "ui.shapeDetails") : game.T.ingame.shapeViewer.title), this.closeButton);
        if (!shape) { this.renderArea.classList.remove("tf-shape"); return original(...args) }
        this.visible = true; this.root.app.inputMgr.makeSureAttachedAndOnTop(this.inputReciever);
        this.currentShapeKey = shape.key; this.renderArea.replaceChildren(); this.renderArea.classList.add("tf-shape");
        this.contentDiv.setAttribute("data-layers", "1"); this.renderArea.dir = language(this.root) === "he" ? "rtl" : "ltr";
        const canvas = document.createElement("canvas"); canvas.width = canvas.height = 180;
        drawShape(shape, canvas.getContext("2d")!, 180); this.renderArea.appendChild(canvas);
        const code = document.createElement("code"); code.textContent = shape.key; this.renderArea.appendChild(code);
        const groups = document.createElement("div"); groups.className = "tf-blocks";
        blocks(shape.layers[0]!).forEach((indices, group) => {
            const table = document.createElement("table"); table.createCaption().textContent = `${text(this.root, "ui.block")} ${group + 1}`;
            const head = table.createTHead().insertRow();
            for (const key of ["slot", "piece", "color"]) { const cell = document.createElement("th"); cell.textContent = text(this.root, `ui.${key}`); head.appendChild(cell) }
            const body = table.createTBody();
            for (const index of indices) {
                const slot = shape.layers[0]![index]!, row = body.insertRow();
                for (const value of [String(index), slot.piece, text(this.root, `color.${slot.color}`)]) row.insertCell().textContent = value;
            }
            groups.appendChild(table);
        });
        this.renderArea.appendChild(groups);
    });
}
