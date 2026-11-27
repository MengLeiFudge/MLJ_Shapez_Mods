import { Shape } from "./shape.ts";
import { productionSpeed } from "./speed.ts";
export interface CampaignGoal { shape: Shape; required: number }
export interface Milestone { id: string; goals: readonly CampaignGoal[]; rewards: readonly (readonly string[])[] }
export interface UnlockRequirement { milestone: number; completed: number }
const startingTools = new Set(["belt", "miner", "minerChain", "trash", "storage", "reader"]);
const unlocks = new Map<string, UnlockRequirement>();
const stage = (id: string, keys: readonly string[], rewards: Milestone["rewards"]) => ({ id, keys, rewards });
/** 定稿图册的19个目标；图形名与制作步骤不进入玩家界面。 */
const milestones: readonly Milestone[] = [
    stage("supply", ["eueueueueueueueueueueueu"], [["seamCut", "rotate4", "rotateMinus4"]]),
    stage("seams", ["EueueueuEueueueuEueueueu"], [["seepPaint", "balancer", "merge", "split", "tunnel1"]]),
    stage("dye", ["EbeueuecEceueuewEweueueb"], [["trimLeft", "trimRight", "rotate2", "rotateMinus2", "crossing", "tunnel2"]]),
    stage("corners", ["aueudueuaueudueuaueudueu", "nueunueunueunueunueunueu"], [
        ["rotate", "rotateCCW"], ["rotate3", "rotateMinus3"],
    ]),
    stage("penetrate", ["Ararauauauauauauauauarar", "Ngngngngnunununungngngng", "EbnbeuabnbdbEbnbeuabnbdb", "NyaynrdyNyaynrdyNyaynrdy"], [
        ["rotate6"], ["rotate5", "rotateMinus5"], [], ["seamErase", "hyperline", "hyperIn", "hyperOut"],
    ]),
    stage("erase", ["Nbepeueueueueueueueuepnb", "NgnunungeueuNgnunungeueu", "NuauernyNuauernyNuauerny", "EgnceunueunuEgnceunueunu"], [
        [], [], [], ["templateCut", "templateErase", "wire", "wireSecond", "wireTunnel", "wireTunnelStraight", "wireTunnelCorner", "lever", "nativeConstant"],
    ]),
    stage("trial", ["NpaparNrdpdpNpaparNrdpdp", "nrawNydrnrawNydrnrawNydr", "NgdwacDcawdgNgdwacDcawdg", "ngagdyNyeyeungagdyNyeyeu", "nbabNcebnbabNcebnbabNceb", "nbNwnpnpNwnbnbNwnpnpNwnb"], [
        ["target1", "target2", "analyzePiece", "analyzeColor", "analyzeSeam"],
        ["simulateRotate", "simulateTrimLeft", "simulateTrimRight", "simulatePaint", "simulateSeamCut", "simulateSeamErase", "simulateTemplateCut", "simulateTemplateErase"],
        ["nativeAnd", "nand", "nativeOr", "nor", "nativeNot", "nativeXor", "xnor"],
        ["maskColor", "maskPiece", "maskSeams", "maskAnd", "maskOr", "maskNot", "makeSeams", "safeSeams", "makeTrimLeft", "makeTrimRight", "restoreCorners"],
        ["nativeCompare", "compareGreater", "compareLess", "nativeTransistor", "nativeDisplay", "nativeFilter"], [],
    ]),
].map(({ id, keys, rewards }, index) => {
    const seconds = 12 + 8 * index;
    const required = 12 * Math.ceil(productionSpeed(index) * seconds / 12);
    return { id, goals: keys.map(key => ({ shape: Shape.parse(key), required })), rewards };
});
milestones.forEach((milestone, index) => milestone.rewards.forEach((ids, completed) => {
    ids.forEach(id => unlocks.set(id, { milestone: index, completed: completed + 1 }));
}));
export function campaign(): readonly Milestone[] { return milestones }
/** 同一里程碑按已完成目标数量发奖，不绑定完成的是哪张图形。 */
export function unlockRequirement(id: string): UnlockRequirement | undefined {
    return startingTools.has(id) ? { milestone: 0, completed: 0 } : unlocks.get(id);
}
