import { type Difficulty, type Guard, type Route } from '../../src/domain/crafting.ts';
export type Rule = 'order' | 'wanted' | 'clear' | 'allowed' | 'geometry' | 'safe' | 'working' | 'paint' | 'finish';
export function explanation(rule: Rule, route: Route, tier: Difficulty, guard: Guard): { title: string; code: string; devices: string } {
    const clear = route === 'plain' ? '每轮清色缝 = 空' : tier === 1 ?
        '非最后有效染色轮：清色缝 = 空\n最后有效染色轮：清色缝 = 两端均为最终灰角的边' : tier < 4 ?
        '每轮清色缝 = 两端均为最终灰角的边' :
        '已保留 = 第1轮需求 ∪ … ∪ 本轮需求\n可清角 = 全部角 − 已保留\n本轮清色缝 = 两端均在可清角内的边';
    const values: Record<Rule, { title: string; code: string; devices: string }> = {
        order: { title: '分色并按需求数量排序', code: '红需求 = 含红成分的角\n绿需求 = 含绿成分的角\n蓝需求 = 含蓝成分的角\n删去空需求，按选中角数量从少到多排列\n数量相同时，本页固定按红、绿、蓝先后\n每种原色只使用一次；不足三轮的槽位旁路', devices: '颜色选区 → 大于／小于比较器 → 逻辑门、三极管。数量由图形选区承载，不输出整数信号。' },
        wanted: { title: '本轮原色需求', code: '本轮需求 = 成品中含本轮原色的全部角\n例如黄色角同时属于红需求与绿需求', devices: '信号接收器 → 颜色选区' },
        clear: { title: '本轮补开并消除哪些缝', code: route === 'plain' ? clear : `${clear}\n\n两端选中边 = 选区 ∩ 顺时针旋转一角(选区)\n先补开这些边，再消除它们\n只有实际消除的缝会清空相邻两角颜色`, devices: route === 'plain' ? '本路线不使用消缝' : '选区与、模拟旋转、生成缝 → 电路切割机 → 电路消缝机' },
        allowed: { title: '本轮允许暂时染到哪些角', code: '未来清色缝 = 本轮清色缝 ∪ … ∪ 最后有效轮清色缝\n可清角 = 这些缝两侧相邻角的并集\n本轮允许 = 本轮需求 ∪ 可清角\n\n不能仅因某角以后会变色，就把它视为可清', devices: '模拟旋转、选区或、选区非；边的两端用“边选区 ∪ 逆时针旋转一角(边选区)”得到。' },
        geometry: { title: '本轮每个角切到什么片型', code: tier <= 2 ? '所有角直接取成品片型F' :
            `首染[i] = 第一次需要给角i染色的轮次；没有则为收尾\n解禁[i] = 最后一次“不在允许区”的轮次 + 1；一直允许则为第一轮\n\n若 本轮 < min(首染[i], 解禁[i])：\n  保留上轮片型\n否则：\n  先取成品片型F[i]${route === 'erase' || tier === 4 ? `\n  若 F[i]=N 且上轮为E或A：\n    候选入口 = 成品缝 ∪ 本轮及未来清色缝\n    若“候选有边i 且 角i+1禁染”\n      或“候选有边i+1 且 角i−1禁染”：\n      ${guard === 'A' ? '先停A' : '上轮为E则留E，否则停A'}\n    否则切N` : ''}\n\n角与边的相邻索引按12环绕；收尾统一切到成品片型`, devices: tier <= 2 ? '信号接收器 → 电路切割机：直接以目标片型为模板。' : '颜色／片型选区、模拟旋转、交并补、选区切角模板、选区左切／右切、逻辑门；按固定条件合成本轮图形模板。' },
        safe: { title: '哪些入口不会染到禁区', code: '禁染 = 全部角 − 本轮允许\n对每条边：\n  按本轮片型，分别向两侧累计耗量\n  每侧容量8；E耗6，A/D耗3，N耗2\n  余量不够整角时停止\n  若覆盖角与禁染没有交集：标为安全入口', devices: '本轮片型＋禁染选区 → 安全染色入口' },
        working: { title: '这一轮实际打开哪些安全缝', code: route === 'plain' && tier === 1 ? '本轮工作缝 = 全部成品缝' :
            '对每条边e：\n  d = 本轮或未来第一次要消除e的轮次\n  若没有d且e不是成品缝：不开\n  否则检查本轮到d；无d则检查到最后有效染色轮\n  期间每轮e都安全：打开e\n  否则：本轮不开\n\n所有满足条件的入口一起使用，不挑最小缝组合', devices: route === 'plain' && tier === 1 ? '信号接收器 → 电路切割机：成品缝一次开齐。' : '各轮安全入口选区 → 选区与／或、逻辑门 → 生成缝 → 本轮切割模板' },
        paint: { title: '染色', code: '实体先按本轮模板切削、开缝\n将本轮原色从全部现有缝渗入\n每条缝两侧各有容量8；余量不够整角则停止\n角的新颜色 = 已有RGB成分 ∪ 本轮原色\n不需要的原色槽位旁路', devices: '电路切割机 → 渗染机；染料使用对应红／绿／蓝原色。' },
        finish: { title: '收尾', code: '以成品图形作为模板\n把所有角切到最终片型，并补齐成品缝\n保留已有颜色\n最终片型、颜色、缝必须与目标全部一致', devices: '信号接收器 → 电路切割机' },
    };
    return values[rule];
}
