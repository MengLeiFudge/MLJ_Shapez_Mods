import { Shape, RAW_SHAPES, paint, type Dye } from '../../src/domain/shape.ts';
import { type Difficulty, type Guard, type Route } from '../../src/domain/crafting.ts';
import { ALL_ANGLES, countMask, seamMask, geometryTemplate, seamTemplate, maskShape, cutTemplate, eraseTemplate } from '../../src/domain/templates.ts';
import { generateOrderTrace, COLOR_SHARES, TIER_SHARES, GENERATOR_VERSION, type GenerationEvent } from '../../../build/twelvefold-mam-explorer/generator.ts';
import { explainPlan } from '../../../build/twelvefold-mam-explorer/planner.ts';

export interface State { key: string; label: string }
export interface Action { label: string; machine: string; bypass: boolean }
export interface Chain { states: State[]; actions: Action[] }
export interface Round {
    dye: Dye | null; signals: Record<'wanted' | 'clear' | 'allowed' | 'geometry' | 'safe' | 'working', string>;
    chain: Chain;
    angles: { index: number; final: string; previous: string; first: number; release: number; result: string; blocked: boolean }[];
    edges: { index: number; final: boolean; clearAt: number; safe: boolean[]; open: boolean }[];
}
export interface Plan {
    tier: Difficulty; guard: Guard; valid: boolean; order: { dye: Dye; count: number }[];
    rounds: Round[]; finish: Chain;
}
export interface Report {
    route: Route; seed: number; level: number; tier: Difficulty; colors: number; selectedColors: number; target: string; generator: number;
    generation: {
        source: 'forward' | 'seed-geometry' | 'seed-soften' | 'reserve'; attempts: number; candidate: string;
        original: Chain; updates: Chain; acceptedUpdates: number;
    };
    plans: Plan[]; colorShares: readonly (readonly number[])[]; tierShares: readonly (readonly number[])[];
}
export interface Request { seed: number; level: number }
export type Response = { kind: 'report'; report: Report } | { kind: 'error'; route: Route; message: string } | { kind: 'done' };

function add(chain: Chain, shape: Shape, label: string, machine = '', caption = ''): void {
    const previous = chain.states.at(-1)!;
    chain.actions.push({ label, machine, bypass: previous.key === shape.key });
    chain.states.push({ key: shape.key, label: caption });
}
function generationTrace(events: GenerationEvent[], target: Shape): Report['generation'] {
    let pending: Chain = { states: [], actions: [] }, accepted: Chain | undefined;
    let source: Report['generation']['source'] | undefined, candidate: Shape | undefined;
    let attempts = 0, acceptedUpdates = 0;
    const updates: Chain = { states: [], actions: [] };
    for (const event of events) {
        if (event.kind === 'start') pending = { states: [{ key: event.shape!.key, label: '整圆' }], actions: [] };
        if (event.kind === 'step') add(pending, event.shape!, event.action!);
        if (event.kind === 'candidate') {
            attempts++;
            if (!event.accepted) continue;
            source = event.source!; candidate = event.shape!;
            if (source === 'forward') accepted = pending;
            else if (source === 'reserve') accepted = { states: [{ key: candidate.key, label: '补充候选' }], actions: [] };
            else {
                accepted = { states: [{ key: event.before!.key, label: '后备题库起点' }], actions: [] };
                add(accepted, candidate, source === 'seed-geometry' ? '换轮廓、换色及旋转' : '柔化A/D、换色及旋转', '', '候选');
            }
            updates.states.push({ key: candidate.key, label: '候选' });
        }
        if (event.kind === 'mutation' && event.accepted) {
            acceptedUpdates++;
            if (event.shape!.key !== updates.states.at(-1)!.key) add(updates, event.shape!, event.action!);
        }
    }
    if (!source || !candidate || !accepted) throw new Error('出题记录缺少被接纳的候选');
    add(updates, target, '最终旋转', '', '本题目标');
    return { source, attempts, candidate: candidate.key, original: accepted, updates, acceptedUpdates };
}
function describePlan(target: Shape, route: Route, tier: Difficulty, guard: Guard): Plan {
    const inspected = explainPlan(target, route, tier, guard), data = inspected.analysis;
    if (!data) throw new Error('当前目标没有有效的原色需求');
    const steps = data.plan.steps, rounds: Round[] = [];
    let shape = RAW_SHAPES[0];
    for (let k = 0; k < 3; k++) {
        const step = steps[k];
        const chain: Chain = { states: [{ key: shape.key, label: '' }], actions: [] };
        if (!step) {
            add(chain, shape, '切削＋开缝', '电路切割机'); add(chain, shape, '染色', '渗染机');
            if (route === 'erase') add(chain, shape, '补开＋消缝', '电路切割机 → 电路消缝机');
            rounds.push({ dye: null, signals: { wanted: maskShape(0).key, clear: RAW_SHAPES[0].key, allowed: maskShape(0).key,
                geometry: geometryTemplate(shape, ALL_ANGLES).key, safe: RAW_SHAPES[0].key, working: RAW_SHAPES[0].key }, chain, angles: [], edges: [] });
            continue;
        }
        shape = cutTemplate(shape, seamTemplate(step.geometry, step.working));
        add(chain, shape, '切削＋开缝', '电路切割机');
        shape = paint(shape, step.dye); add(chain, shape, `染${step.dye}`, '渗染机');
        if (route === 'erase') {
            const eraser = seamTemplate(RAW_SHAPES[0], step.erase);
            shape = eraseTemplate(cutTemplate(shape, eraser), eraser);
            add(chain, shape, '补开＋消缝', '电路切割机 → 电路消缝机');
        }
        const previous = k ? steps[k - 1]!.geometry : RAW_SHAPES[0];
        rounds.push({ dye: step.dye, chain,
            signals: { wanted: maskShape(step.desired).key, clear: seamTemplate(RAW_SHAPES[0], step.erase).key,
                allowed: maskShape(data.allowed[k]!).key, geometry: step.geometry.key,
                safe: seamTemplate(RAW_SHAPES[0], step.safe).key, working: seamTemplate(RAW_SHAPES[0], step.working).key },
            angles: target.layers[0]!.map((slot, i) => ({ index: i, final: slot!.piece, previous: previous.layers[0]![i]!.piece,
                first: data.first[i]!, release: data.release[i]!, result: step.geometry.layers[0]![i]!.piece,
                blocked: tier >= 3 && (route === 'erase' || tier === 4) && slot!.piece === 'N' && ['E', 'A'].includes(previous.layers[0]![i]!.piece) &&
                    (!!(data.candidates[k]! & (1 << i)) && !(data.allowed[k]! & (1 << ((i + 1) % 12))) ||
                     !!(data.candidates[k]! & (1 << ((i + 1) % 12))) && !(data.allowed[k]! & (1 << ((i + 11) % 12)))) })),
            edges: Array.from({ length: 12 }, (_, i) => ({ index: i, final: !!(seamMask(target) & (1 << i)),
                clearAt: steps.findIndex((value, j) => j >= k && !!(value.erase & (1 << i))),
                safe: steps.map(value => !!(value.safe & (1 << i))), open: !!(step.working & (1 << i)) })),
        });
    }
    const finish: Chain = { states: [{ key: shape.key, label: '' }], actions: [] };
    shape = cutTemplate(shape, seamTemplate(geometryTemplate(target, ALL_ANGLES), seamMask(target)));
    add(finish, shape, '切终形＋补齐成品缝', '电路切割机', inspected.valid ? '与目标一致' : '与目标不同');
    if (inspected.valid && shape.key !== target.key) throw new Error('制作链与现行固定规则结果不一致');
    return { tier, guard, valid: inspected.valid, rounds, finish,
        order: steps.map(step => ({ dye: step.dye, count: countMask(step.desired) })) };
}
function makeReport(seed: number, level: number, route: Route): Report {
    const generated = generateOrderTrace(seed, level, route), target = Shape.parse(generated.order.key);
    const settings = generated.events.find(event => event.kind === 'settings');
    if (!settings?.tier) throw new Error('出题记录缺少档位');
    const plans = ([1, 2, 3, 4] as const).flatMap(tier => (['A', 'E'] as const).map(guard => describePlan(target, route, tier, guard)));
    return { route, seed, level, tier: generated.events.find(event => event.source === 'reserve')?.tier ?? settings.tier, colors: plans[0]!.order.length, selectedColors: settings.colors!, target: target.key, generator: GENERATOR_VERSION,
        generation: generationTrace(generated.events, target), colorShares: COLOR_SHARES, tierShares: TIER_SHARES, plans };
}
const worker = globalThis as unknown as { onmessage: (event: MessageEvent<Request>) => void; postMessage: (response: Response) => void };
worker.onmessage = ({ data }) => {
    if (!Number.isSafeInteger(data.seed) || data.seed < 0 || data.seed > 0xffffffff || !Number.isSafeInteger(data.level) || data.level < 1 || data.level > 1_000_000) {
        for (const route of ['plain', 'erase'] as const) worker.postMessage({ kind: 'error', route, message: '种子须为0至4294967295的整数，关号须为1至1000000的整数。' });
        worker.postMessage({ kind: 'done' }); return;
    }
    for (const route of ['plain', 'erase'] as const) {
        try { worker.postMessage({ kind: 'report', report: makeReport(data.seed, data.level, route) }) }
        catch (error) { worker.postMessage({ kind: 'error', route, message: error instanceof Error ? error.message : String(error) }) }
    }
    worker.postMessage({ kind: 'done' });
};
