import { Shape } from '../../src/domain/shape.ts';
import { type Difficulty, type Guard, type Route } from '../../src/domain/crafting.ts';
import { type Chain, type Report, type Plan, type Response } from './model.ts';
import { explanation, type Rule } from './rules.ts';
import { drawShape } from '../../../build/twelvefold-mam-explorer/drawing.ts';

declare const __WORKER_SOURCE__: string;
declare const __VERSION__: string;
declare const __SOURCE_HASH__: string;
const dyeNames = { r: '红', g: '绿', b: '蓝' } as const;
const titles = {
    plain: ['全提前切、成品缝齐开', '安全缝分轮开', '灰角留E、有色角分轮切', 'N角先停A或留E'],
    erase: ['只在末轮消灰', '每轮消灰', '动态挡色＋每轮消灰', '每轮消未保留区域'],
};
const state: Record<Route, { report?: Report; tier: Difficulty; guard: Guard }> = {
    plain: { tier: 1, guard: 'A' }, erase: { tier: 1, guard: 'A' },
};
const dialog = document.querySelector<HTMLDialogElement>('#inspect')!;
const dialogBody = document.querySelector<HTMLDivElement>('#inspect-body')!;
const form = document.querySelector<HTMLFormElement>('#controls')!;
const seedInput = document.querySelector<HTMLInputElement>('#seed')!;
const levelInput = document.querySelector<HTMLInputElement>('#level')!;
const status = document.querySelector<HTMLOutputElement>('#status')!;
let errors = 0;
function element<K extends keyof HTMLElementTagNameMap>(tag: K, className = '', text = ''): HTMLElementTagNameMap[K] {
    const node = document.createElement(tag); node.className = className; node.textContent = text; return node;
}
function label(action: string): string { return action.replace(/^染([rgb])$/, (_, dye: keyof typeof dyeNames) => `染${dyeNames[dye]}`) }
function shape(key: string, caption = '', onClick?: () => void): HTMLElement {
    const figure = element('figure', 'state'), button = element('button', 'shape');
    button.type = 'button'; button.setAttribute('aria-label', caption ? `放大：${caption}` : '放大图形');
    const canvas = element('canvas'); canvas.width = canvas.height = 256;
    const context = canvas.getContext('2d')!; drawShape(Shape.parse(key), context, 128, 128, 2);
    button.append(canvas); button.onclick = onClick ?? (() => zoom(key)); figure.append(button);
    if (caption) figure.append(element('figcaption', '', caption));
    return figure;
}
function zoom(key: string, target?: string): void {
    document.querySelector('#inspect-title')!.textContent = '图形对照'; dialogBody.replaceChildren();
    const pair = element('div', 'zoom-pair');
    const first = element('div'); first.append(shape(key, '当前图形', () => {}), element('code', 'shape-code', key)); pair.append(first);
    if (target) { const second = element('div'); second.append(shape(target, '目标', () => {}), element('code', 'shape-code', target)); pair.append(second) }
    dialogBody.append(pair); if (!dialog.open) dialog.showModal();
}
function selected(route: Route): Plan {
    const current = state[route]; return current.report!.plans.find(plan => plan.tier === current.tier && plan.guard === current.guard)!;
}
function inspect(route: Route, rule: Rule, roundIndex = 0): void {
    const report = state[route].report!, plan = selected(route), round = plan.rounds[roundIndex]!;
    const ruleText = explanation(rule, route, plan.tier, plan.guard);
    document.querySelector('#inspect-title')!.textContent = ruleText.title; dialogBody.replaceChildren();
    const pair = element('div', 'zoom-pair');
    const key = rule === 'order' || rule === 'finish' || rule === 'paint' ? report.target : round.signals[rule];
    pair.append(shape(key, ruleText.title, () => zoom(key, report.target)), shape(report.target, '目标', () => zoom(report.target)));
    dialogBody.append(pair, element('pre', 'pseudocode', ruleText.code), element('p', 'devices', ruleText.devices));
    if (round.dye && rule === 'geometry') {
        const table = element('table');
        table.append(tableHeader(['角', '成品', '上轮', '首染', '解禁', '邻禁条件', '本轮']));
        const body = element('tbody');
        for (const angle of round.angles) {
            const row = element('tr');
            const time = (value: number): string => value < plan.order.length ? `第${value + 1}轮` : '收尾';
            for (const value of [angle.index, angle.final, angle.previous, time(angle.first), time(angle.release), angle.blocked ? '是' : '否', angle.result]) row.append(element('td', '', String(value)));
            body.append(row);
        }
        table.append(body); dialogBody.append(element('h3', '', '本题逐角判断'), table);
    }
    if (round.dye && rule === 'working') {
        const table = element('table'); table.append(tableHeader(['边', '成品缝', '下次消除', '轮1安全', '轮2安全', '轮3安全', '本轮打开']));
        const body = element('tbody');
        for (const edge of round.edges) {
            const row = element('tr');
            const values = [String(edge.index), edge.final ? '是' : '否', edge.clearAt < 0 ? '无' : `第${edge.clearAt + 1}轮`,
                ...Array.from({ length: 3 }, (_, i) => edge.safe[i] === undefined ? '—' : edge.safe[i] ? '是' : '否'), edge.open ? '是' : '否'];
            for (const value of values) row.append(element('td', '', value)); body.append(row);
        }
        table.append(body); dialogBody.append(element('h3', '', '本题逐缝判断'), table);
    }
    if (!dialog.open) dialog.showModal();
}
function tableHeader(labels: readonly string[]): HTMLTableSectionElement {
    const head = element('thead'), row = element('tr'); for (const text of labels) row.append(element('th', '', text)); head.append(row); return head;
}
function flow(chain: Chain, target: string, route?: Route, roundIndex = 0): HTMLElement {
    const result = element('div', 'flow');
    chain.states.forEach((node, index) => {
        if (index) {
            const action = chain.actions[index - 1]!, arrow = element('button', `arrow${action.bypass ? ' bypass' : ''}`);
            arrow.type = 'button'; arrow.append(element('span', '', label(action.label)), element('b', '', '→'));
            if (action.bypass) arrow.append(element('small', '', '无变化'));
            arrow.title = action.machine || action.label;
            if (route) arrow.onclick = () => inspect(route, action.label.startsWith('染') ? 'paint' : action.label.includes('消缝') ? 'clear' : action.label.includes('终形') ? 'finish' : 'geometry', roundIndex);
            else arrow.onclick = () => zoom(node.key, target);
            result.append(arrow);
        }
        result.append(shape(node.key, node.label, () => zoom(node.key, target)));
    });
    return result;
}
function heading(parent: HTMLElement, title: string, note = ''): void {
    const row = element('div', 'part-heading'); row.append(element('h3', '', title)); if (note) row.append(element('span', 'muted', note)); parent.append(row);
}
function generation(parent: HTMLElement, report: Report): void {
    heading(parent, '01 · 模组出题', report.generation.source === 'forward' ? '整圆正向候选' : '后备题库候选');
    const summary: Chain = { states: [{ key: report.generation.candidate, label: '接纳候选' },
        { key: report.generation.updates.states.at(-2)?.key ?? report.generation.candidate, label: '微调后' },
        { key: report.target, label: '本题目标' }], actions: [
        { label: '颜色／缝微调', machine: '', bypass: report.generation.candidate === (report.generation.updates.states.at(-2)?.key ?? report.generation.candidate) },
        { label: '最终旋转', machine: '', bypass: report.target === report.generation.updates.states.at(-2)?.key },
    ] };
    parent.append(flow(summary, report.target));
    const details = element('details'); details.append(element('summary', '', `查看候选过程 · 记录${report.generation.attempts}个候选，微调接纳${report.generation.acceptedUpdates}/24次`));
    details.append(element('p', 'muted', report.generation.source === 'reserve' ? '常规候选用尽，下面展示通过工艺检查的补充候选。' : report.generation.source === 'forward' ? '以下是被接纳候选真正经过的随机加工。' : '以下是题库起点的图形变换，属于出题编辑，不是玩家的实体加工。'));
    details.append(flow(report.generation.original, report.target), element('h4', '', '接纳后的图形微调'), flow(report.generation.updates, report.target));
    parent.append(details);
    const filter = element('details'); filter.append(element('summary', '', '生成器接纳什么图形'));
    filter.append(element('pre', 'pseudocode', '抽取颜色数与能力档位\n优先随机加工周期／镜像片型\n不足时从后备题库换轮廓，或柔化A/D\n再查同档原题和六种原色置换，优先选新题\n\n接纳候选，当且仅当：\n  原色数符合要求，同档后备也用尽后才允许复用非当前旧题\n  本档固定规则能做\n  更低档的所有等数染序都失败，动态挡色同时查停A和留E\n  本档和后续档兼容全部等数量原色排序\n  需要动态挡色时，停A和留E都能做\n\n有消色题还须至少命中一项：\n  两个原色需求互不包含\n  某种原色没有“两端都含它”的成品缝\n\n最后尝试24次颜色／缝微调，每次仍通过相同检查\n随机旋转后出题'));
    filter.append(element('p', 'muted', '生成器检查候选；玩家制作只按固定规则计算，不试探缝组合或制作路径。')); parent.append(filter);
}
function reverse(parent: HTMLElement, route: Route, plan: Plan, report: Report): void {
    heading(parent, '02 · 反向思考', '点选区查看固定规则');
    const sort = element('div', 'sort'); sort.append(shape(report.target, '目标', () => zoom(report.target)));
    const arrow = element('button', 'arrow'); arrow.type = 'button'; arrow.append(element('span', '', '分色＋按数量排序'), element('b', '', '→')); arrow.onclick = () => inspect(route, 'order'); sort.append(arrow);
    for (const [index, order] of plan.order.entries()) sort.append(shape(plan.rounds[index]!.signals.wanted, `${dyeNames[order.dye]} · ${order.count}角`, () => inspect(route, 'order')));
    parent.append(sort);
    const container = element('div', 'table-scroll'), table = element('table', 'signals');
    const columns = [['wanted', '本轮需求'], ['clear', '清色缝'], ['allowed', '允许暂染'], ['geometry', '本轮片型'], ['safe', '安全入口'], ['working', '实际开缝']] as const;
    table.append(tableHeader(['轮次', ...columns.map(([, title]) => title)])); const body = element('tbody');
    plan.rounds.forEach((round, k) => {
        const row = element('tr'); row.append(element('th', round.dye ? '' : 'muted', `第${k + 1}轮${round.dye ? ` · ${dyeNames[round.dye]}` : ' · 旁路'}`));
        for (const [key, title] of columns) {
            const cell = element('td'); cell.append(shape(round.signals[key], '', () => inspect(route, key, k))); cell.title = title; row.append(cell);
        }
        body.append(row);
    });
    table.append(body); container.append(table); parent.append(container);
}
function forward(parent: HTMLElement, route: Route, plan: Plan, report: Report): void {
    heading(parent, '03 · 正向制作', '点箭头查看判断与对应机器');
    plan.rounds.forEach((round, k) => {
        const row = element('div', `round${round.dye ? '' : ' unused'}`);
        row.append(element('h4', '', `第${k + 1}轮${round.dye ? ` · ${dyeNames[round.dye]}` : ' · 无需原色，整轮旁路'}`), flow(round.chain, report.target, route, k)); parent.append(row);
    });
    const finish = element('div', 'round'); finish.append(element('h4', '', '收尾'), flow(plan.finish, report.target, route)); parent.append(finish);
    const outcome = element('div', `outcome ${plan.valid ? 'yes' : 'no'}`);
    outcome.append(element('strong', '', plan.valid ? '制作结果与目标完全一致' : '这台机器的制作结果与目标不同'));
    const pair = element('div', 'result-pair'); pair.append(shape(plan.finish.states.at(-1)!.key, '实际结果', () => zoom(plan.finish.states.at(-1)!.key, report.target)), shape(report.target, '目标', () => zoom(report.target))); outcome.append(pair); parent.append(outcome);
}
function render(route: Route): void {
    const current = state[route], report = current.report!, plan = selected(route), prefix = route === 'plain' ? 'P' : 'E';
    const parent = document.querySelector<HTMLElement>(`#${route}-body`)!; parent.replaceChildren();
    const head = element('div', 'target-heading'); head.append(shape(report.target, '本题目标', () => zoom(report.target)));
    const information = element('div'); information.append(element('h3', '', `关卡${report.level} · 本题${prefix}${report.tier}`), element('p', 'muted', `种子${report.seed} · ${report.colors}种原色${report.selectedColors === report.colors ? '' : `（初选${report.selectedColors}种）`} · 生成器${report.generator}`));
    head.append(information); parent.append(head);
    const choices = element('div', 'strategies');
    for (const tier of [1, 2, 3, 4] as const) {
        const available = report.plans.find(value => value.tier === tier && value.guard === current.guard)!;
        const button = element('button', 'strategy'); button.type = 'button'; button.setAttribute('aria-pressed', String(tier === current.tier));
        button.append(element('strong', '', `${prefix}${tier}`), element('span', '', titles[route][tier - 1]!), element('b', available.valid ? 'yes' : 'no', available.valid ? '能做' : '不能做'));
        button.onclick = () => { current.tier = tier; render(route) }; choices.append(button);
    }
    parent.append(choices);
    if (route === 'plain' && current.tier === 4 || route === 'erase' && current.tier >= 3) {
        const guards = element('div', 'guards'); guards.append(element('span', 'muted', '挡色方式'));
        for (const guard of ['A', 'E'] as const) { const button = element('button', '', guard === 'A' ? '先停A' : '尽量留E'); button.type = 'button'; button.setAttribute('aria-pressed', String(guard === current.guard)); button.onclick = () => { current.guard = guard; render(route) }; guards.append(button) }
        parent.append(guards);
    }
    generation(parent, report); reverse(parent, route, plan, report); forward(parent, route, plan, report);
}
function schedule(report: Report): void {
    const table = document.querySelector<HTMLTableElement>('#schedule')!; if (table.childElementCount) return;
    table.append(tableHeader(['关号', '单／双／三原色抽取权重', '第1／2／3／4档抽取权重']));
    const body = element('tbody');
    ['1–10', '11–20', '21–30', '31–40', '41–50', '51起'].forEach((band, i) => {
        const row = element('tr'); for (const text of [band, report.colorShares[i]!.map(value => `${Math.round(value * 100)}%`).join('／'), report.tierShares[i]!.map(value => `${Math.round(value * 100)}%`).join('／')]) row.append(element('td', '', text)); body.append(row);
    });
    table.append(body);
}
const blobURL = URL.createObjectURL(new Blob([__WORKER_SOURCE__], { type: 'text/javascript' }));
let worker: Worker;
function busy(value: boolean): void { for (const input of form.querySelectorAll<HTMLInputElement | HTMLButtonElement>('input,button')) input.disabled = value }
function generate(): void {
    if (!form.reportValidity() || !worker) return;
    errors = 0; busy(true); status.textContent = '正在计算无消色与有消色目标…';
    for (const route of ['plain', 'erase'] as const) { state[route].report = undefined; document.querySelector(`#${route}-body`)!.replaceChildren(element('p', 'loading', '正在出题并计算固定制作链…')) }
    worker.postMessage({ seed: Number(seedInput.value), level: Number(levelInput.value) });
}
try {
    worker = new Worker(blobURL);
    worker.onmessage = ({ data }: MessageEvent<Response>) => {
        URL.revokeObjectURL(blobURL);
        if (data.kind === 'report') {
            state[data.report.route] = { report: data.report, tier: data.report.tier, guard: 'A' };
            render(data.report.route); schedule(data.report); status.textContent = `${data.report.route === 'plain' ? '无消色已生成，正在计算有消色…' : '两条路线已生成'}`;
        } else if (data.kind === 'error') {
            errors++; document.querySelector(`#${data.route}-body`)!.replaceChildren(element('p', 'error', data.message));
        } else { busy(false); status.textContent = errors ? '生成未全部成功，请查看对应区域的错误。' : '两条路线已生成；可切换四档机器查看结果。' }
    };
    worker.onerror = event => { URL.revokeObjectURL(blobURL); busy(false); status.textContent = `计算失败：${event.message || '浏览器未能启动离线计算。请使用Edge或Chrome打开本文件。'}` };
    window.addEventListener('pagehide', event => { if (!event.persisted) { worker.terminate(); URL.revokeObjectURL(blobURL) } });
} catch (error) { status.textContent = `无法启动离线计算：${error instanceof Error ? error.message : String(error)}` }
form.onsubmit = event => { event.preventDefault(); generate() };
document.querySelector<HTMLButtonElement>('#next')!.onclick = () => { levelInput.value = String(Math.min(1_000_000, Number(levelInput.value) + 1)); generate() };
document.querySelector<HTMLButtonElement>('#new-seed')!.onclick = () => { seedInput.value = String(crypto.getRandomValues(new Uint32Array(1))[0]); generate() };
for (const button of document.querySelectorAll<HTMLButtonElement>('[data-level]')) button.onclick = () => { levelInput.value = button.dataset.level!; generate() };
document.querySelector<HTMLButtonElement>('#inspect-close')!.onclick = () => dialog.close();
dialog.addEventListener('click', event => { if (event.target === dialog) dialog.close() });
document.querySelector('#version')!.textContent = `Twelvefold ${__VERSION__} · 源码 ${__SOURCE_HASH__}`;
generate();
