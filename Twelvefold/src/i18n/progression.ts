export const progressionEnglish = {
    "ui.target": "Target", "ui.block": "Block", "ui.level": "Level", "ui.milestone": "Milestone", "ui.freeplayLevel": "Freeplay · Level <level>",
    "ui.speedReward": "<tools> · <speed>/s", "ui.milestoneProgress": "<name> (<current>/<total>)",
    "tip.tunnelRange": "Automatically selects straight or side ports. Range: <range> tiles.",
    "tip.mergeTwo": "Merge two inputs into one output.", "tip.splitTwo": "Split one input between two outputs.",
    "mam.migrated": "Progress restored. Production speed follows milestones and MAM levels; research purchases no longer affect it.",
    "campaign.freeplayReward": "Automation",
    "campaign.reward.supply": "Seams / rotation", "campaign.reward.seams": "Painter", "campaign.reward.dye": "Corner cutters",
    "campaign.reward.corners": "Seepage range", "campaign.reward.penetrate": "Seam eraser", "campaign.reward.erase": "Automation",
    "color.u": "Uncolored", "color.r": "Red", "color.g": "Green", "color.b": "Blue",
    "color.y": "Yellow", "color.c": "Cyan", "color.p": "Purple", "color.w": "White",
} as const;
export const progressionChinese: Record<keyof typeof progressionEnglish, string> = {
    "ui.target": "当前目标", "ui.block": "连续块", "ui.level": "关卡", "ui.milestone": "里程碑", "ui.freeplayLevel": "自由模式 · 关卡 <level>",
    "ui.speedReward": "<tools> · <speed>/s", "ui.milestoneProgress": "<name>（<current>/<total>）",
    "tip.tunnelRange": "自动选择直连接口或侧接口。射程 <range> 格。",
    "tip.mergeTwo": "将两路来料合流到一个出口。", "tip.splitTwo": "将一路来料分配到两个出口。",
    "mam.migrated": "已恢复进度。生产速率随里程碑与MAM关卡提升，不再受科研购买次数影响。",
    "campaign.freeplayReward": "自动化",
    "campaign.reward.supply": "开缝与旋转", "campaign.reward.seams": "渗染机", "campaign.reward.dye": "左右切削",
    "campaign.reward.corners": "渗透范围", "campaign.reward.penetrate": "消缝机", "campaign.reward.erase": "自动化",
    "color.u": "无色", "color.r": "红色", "color.g": "绿色", "color.b": "蓝色",
    "color.y": "黄色", "color.c": "青色", "color.p": "紫色", "color.w": "白色",
};
