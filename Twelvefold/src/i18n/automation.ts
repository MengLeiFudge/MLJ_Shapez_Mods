/** 电路加工器的输入与操作说明；未翻译语言沿用英文。 */
export const automationEnglish = {
    "machine.templateCut": "Template cutter", "machine.templateErase": "Template seam eraser",
    "tip.templateCut": "Shape + shape signal. Apply the signaled cuts and seams; missing signals pause processing.",
    "tip.templateErase": "Shape + shape signal. Erase the seams marked by the signal; missing signals pause processing.",
} as const;
export const automationChinese: Record<keyof typeof automationEnglish, string> = {
    "machine.templateCut": "电路切割机", "machine.templateErase": "电路消缝机",
    "tip.templateCut": "输入图形和图形信号，按信号切削、开缝；缺少信号时暂停。",
    "tip.templateErase": "输入图形和图形信号，消除信号标出的缝；缺少信号时暂停。",
};
