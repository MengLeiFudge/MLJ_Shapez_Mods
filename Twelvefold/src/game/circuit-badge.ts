import { MENU_ICON_COLORS } from "./artwork.ts";

/** 仅供快捷栏动态叠加的闪电；与原版菜单图标共用灰蓝填充和厚深灰边框。 */
export const CIRCUIT_BADGE_URI = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="20" height="20" viewBox="0 0 20 20"><path d="M11 2 L3 11 H8 L6 18 L17 7 H11 Z" fill="${MENU_ICON_COLORS.fill}" stroke="${MENU_ICON_COLORS.outline}" stroke-width="2.4" stroke-linejoin="round"/></svg>`)}`;
