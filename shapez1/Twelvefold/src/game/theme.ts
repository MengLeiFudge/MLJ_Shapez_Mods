import type { Engine } from "./api.ts";

/** 原版在 html 上维护主题；自有 HUD 共用同一套有明确对比度的前景色。 */
export function installTheme(mod: Engine): void {
    mod.modInterface.registerCss(`
html{--tf-fg:#243743}
html[data-theme=dark]{--tf-fg:#f0f5f7}
.ingameDialog .twelvefold-letter{line-height:1.6}
.ingameDialog .twelvefold-letter>p{margin:0 0 1.6em;text-indent:2em}
.ingameDialog .twelvefold-letter>p:first-child{text-indent:0}
.ingameDialog .twelvefold-letter>p:last-child{margin-bottom:0;text-indent:0;text-align:right}
`);
}
