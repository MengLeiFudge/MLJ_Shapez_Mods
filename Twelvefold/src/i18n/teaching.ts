export const teachingEnglish = {
    "campaign.freeplay": "Freeplay", "campaign.final": "Final", "campaign.intermediate": "Intermediate",
    "campaign.supply.name": "Milestone 1 · Mining and transport", "campaign.seams.name": "Milestone 2 · Seams and rotation",
    "campaign.dye.name": "Milestone 3 · Dyeing and overdyeing", "campaign.corners.name": "Milestone 4 · Corner cutting",
    "campaign.penetrate.name": "Milestone 5 · Seepage range", "campaign.erase.name": "Milestone 6 · Seam erasing",

    "tip.rotateExact": "Rotate the shape <strong><direction> by <angle>°</strong>.",
    "tip.clockwise": "clockwise", "tip.counterclockwise": "counterclockwise",
    "ui.rotatorName": "<name> (<direction> <angle>°)",
    "tip.merge": "Merge <strong>three incoming belts into one output</strong>.",
    "tip.split": "Distribute <strong>one incoming belt between three outputs</strong>.",
    "tip.crossing": "Cross <strong>two belts</strong> without mixing their items.",
    "tip.hyperline": "Connect <strong>hyperlink entrances and exits</strong> to transport items.",
    "tip.hyperIn": "Send belt items <strong>into the connected hyperlink network</strong>.",
    "tip.hyperOut": "Return items <strong>from the connected hyperlink network to belts</strong>.",
} as const;
export const teachingChinese: Record<keyof typeof teachingEnglish, string> = {
    "campaign.freeplay": "自由模式", "campaign.final": "最终", "campaign.intermediate": "中间",
    "campaign.supply.name": "里程碑 1 · 开采与运输", "campaign.seams.name": "里程碑 2 · 开缝与旋转",
    "campaign.dye.name": "里程碑 3 · 染色与复染", "campaign.corners.name": "里程碑 4 · 切削",
    "campaign.penetrate.name": "里程碑 5 · 渗透范围", "campaign.erase.name": "里程碑 6 · 消缝",

    "tip.rotateExact": "将图形<strong><direction>旋转 <angle>°</strong>。",
    "tip.clockwise": "顺时针", "tip.counterclockwise": "逆时针",
    "ui.rotatorName": "<name>（<direction><angle>°）",
    "tip.merge": "将<strong>三路来料合流到一个出口</strong>。",
    "tip.split": "将<strong>一路来料分配到三个出口</strong>。",
    "tip.crossing": "让<strong>两条传送带交叉通过</strong>，物料互不混合。",
    "tip.hyperline": "连接<strong>超链接入口与出口</strong>，运输物品。",
    "tip.hyperIn": "将传送带来料<strong>送入相连的超链接网络</strong>。",
    "tip.hyperOut": "将相连的超链接网络中的物品<strong>送回传送带</strong>。",
};
