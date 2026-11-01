/** 电路加工器的输入与操作说明；未翻译语言沿用英文。 */
export const automationEnglish = {
    "machine.templateCut": "Template cutter", "machine.templateErase": "Template seam eraser",
    "tip.templateCut": "Shape + shape signal. Apply the signaled cuts and seams; missing signals pause processing.",
    "tip.templateErase": "Shape + shape signal. Erase the seams marked by the signal; missing signals pause processing.",
    "node.simulateTemplateCut": "Virtual template cutter", "node.simulateTemplateErase": "Virtual template seam eraser",
    "tip.simulateTemplateCut": "Shape signal + template signal → cut and seamed shape signal.",
    "tip.simulateTemplateErase": "Shape signal + template signal → seam-erased shape signal.",
} as const;
export const automationChinese: Record<keyof typeof automationEnglish, string> = {
    "machine.templateCut": "电路切割机", "machine.templateErase": "电路消缝机",
    "tip.templateCut": "输入图形和图形信号，按信号切削、开缝；缺少信号时暂停。",
    "tip.templateErase": "输入图形和图形信号，消除信号标出的缝；缺少信号时暂停。",
    "node.simulateTemplateCut": "虚拟批量切割机", "node.simulateTemplateErase": "虚拟批量消缝机",
    "tip.simulateTemplateCut": "图形信号＋模板信号 → 切削、开缝后的图形信号。",
    "tip.simulateTemplateErase": "图形信号＋模板信号 → 消缝后的图形信号。",
};
