import { BUILDINGS, type BuildingEntry } from "./catalog.ts";
import { USAGE_IMAGES } from "../../assets/tutorials/index.ts";
import type { Engine } from "./api.ts";

/** 图片由原版引擎和当前模组的实际场景离线导出；游戏内只注册成品PNG。 */
export function tutorialArtwork(entry: BuildingEntry): string {
    const image = USAGE_IMAGES[entry.id];
    if (!image) throw new Error(`Missing Twelvefold usage scene: ${entry.id}`);
    return image;
}
export function installTutorials(mod: Engine): void {
    for (const entry of BUILDINGS.filter(entry => entry.kind !== "native" || entry.id === "tunnel1" || entry.id === "tunnel2")) {
        mod.modInterface.setBuildingTutorialImage(entry.metaId, entry.variant, tutorialArtwork(entry));
    }
}
