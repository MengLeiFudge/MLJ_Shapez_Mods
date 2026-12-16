#!/usr/bin/env node
/** 只读现行源码，给网页副本加记录点；游戏源码和随机数调用顺序保持原样。 */
import { readFile, writeFile, mkdir } from 'node:fs/promises';
import { resolve, dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createHash } from 'node:crypto';
import { build } from 'esbuild';
import ts from 'typescript';

const directory = dirname(fileURLToPath(import.meta.url));
const project = resolve(directory, '../../..');
const temporary = join(project, 'build/twelvefold-mam-explorer');
const domain = join(project, 'Twelvefold/src/domain');
await mkdir(temporary, { recursive: true });
const [orders, crafting, shapes, template, metadata] = await Promise.all([
    readFile(join(domain, 'orders.ts'), 'utf8'), readFile(join(domain, 'crafting.ts'), 'utf8'),
    readFile(join(project, 'Twelvefold/src/game/shapes.ts'), 'utf8'), readFile(join(directory, 'page.html'), 'utf8'),
    readFile(join(project, 'Twelvefold/mod.json'), 'utf8').then(JSON.parse),
]);
function replaceOnce(source, old, value) {
    if (source.split(old).length !== 2) throw new Error(`现行源码记录点已变化：${old}`);
    return source.replace(old, value);
}
const imports = source => source.replace(/from "\.\/(\w[\w-]*)\.ts"/g, 'from "../../Twelvefold/src/domain/$1.ts"');
let generator = orders;
const changes = [
    ['    let shape = RAW_SHAPES[0];', '    observe?.({ kind: "start", shape: RAW_SHAPES[0] });\n    let shape = RAW_SHAPES[0];'],
    ['        shape = paint(cutTemplate(shape, seamTemplate(geometry, extra)), dyes[k]!);', '        observe?.({ kind: "step", action: "切削＋开缝", shape: cutTemplate(shape, seamTemplate(geometry, extra)) });\n        shape = paint(cutTemplate(shape, seamTemplate(geometry, extra)), dyes[k]!);\n        observe?.({ kind: "step", action: `染${dyes[k]}`, shape });'],
    ['            shape = eraseTemplate(cutTemplate(shape, eraser), eraser);', '            shape = eraseTemplate(cutTemplate(shape, eraser), eraser);\n            observe?.({ kind: "step", action: "补开＋消缝", shape });'],
    ['    return cutTemplate(shape, seamTemplate(final, lateSeams));', '    const finish = cutTemplate(shape, seamTemplate(final, lateSeams));\n    observe?.({ kind: "step", action: "切终形＋补缝", shape: finish });\n    return finish;'],
    ['    const accept = (target: Shape, count: number): boolean =>', '    observe?.({ kind: "settings", tier, colors });\n    const accept = (target: Shape, count: number): boolean =>'],
    ['        if (accept(candidate, colors)) target = candidate;', '        const accepted = accept(candidate, colors);\n        observe?.({ kind: "candidate", source: "forward", shape: candidate, accepted });\n        if (accepted) target = candidate;'],
    ['            if (accept(candidate, count)) target = candidate;\n        }\n        for (const key of seeds)', '            const accepted = accept(candidate, count);\n            observe?.({ kind: "candidate", source: "seed-geometry", before: base, shape: candidate, accepted });\n            if (accepted) target = candidate;\n        }\n        for (const key of seeds)'],
    ['            if (accept(candidate, count)) target = candidate;\n        }\n    }', '            const accepted = accept(candidate, count);\n            observe?.({ kind: "candidate", source: "seed-soften", before: Shape.parse(key), shape: candidate, accepted });\n            if (accepted) target = candidate;\n        }\n    }'],
    ['        if (!target) throw new Error("Twelvefold: invalid single-dye crafting rules");', '$&\n        observe?.({ kind: "candidate", source: "reserve", shape: target, tier, accepted: true });'],
    ['        if (accept(candidate, count)) result = candidate;', '        const accepted = accept(candidate, count);\n        observe?.({ kind: "mutation", action: change ? `切换缝${index}` : `修改角${index}颜色`, shape: candidate, accepted });\n        if (accepted) result = candidate;'],
];
for (const [old, value] of changes) generator = replaceOnce(generator, old, value);
generator += `
export interface GenerationEvent {
    kind: "settings" | "start" | "step" | "candidate" | "mutation";
    shape?: Shape; before?: Shape; action?: string; accepted?: boolean;
    source?: "forward" | "seed-geometry" | "seed-soften" | "reserve"; tier?: Difficulty; colors?: number;
}
let observe: ((event: GenerationEvent) => void) | undefined;
export function generateOrderTrace(seed: number, id: number, route: Route) {
    const events: GenerationEvent[] = [];
    observe = event => events.push(event);
    try { return { order: generateOrder(seed, id, route), events } }
    finally { observe = undefined }
}
export { COLOR_SHARES, TIER_SHARES };
`;
await writeFile(join(temporary, 'generator.ts'), imports(generator));
let planner = replaceOnce(crafting, '    const plan = { steps };', '    const plan = { steps };\n    lastAnalysis = { wanted, gray, cleared, allowed, candidates, first, release, plan };');
planner += `
interface PlanAnalysis {
    wanted: number[]; gray: number; cleared: number[]; allowed: number[]; candidates: number[];
    first: number[]; release: number[]; plan: PaintingPlan;
}
let lastAnalysis: PlanAnalysis | null = null;
export function explainPlan(target: Shape, route: Route, tier: Difficulty, guard: Guard) {
    lastAnalysis = null;
    const result = planForTarget(target, route, tier, dyeOrders(target)[0]!, guard);
    return { valid: result !== null, analysis: lastAnalysis as PlanAnalysis | null };
}
`;
await writeFile(join(temporary, 'planner.ts'), imports(planner));
const parsed = ts.createSourceFile('shapes.ts', shapes, ts.ScriptTarget.Latest, true);
const names = ['radii', 'SHAPE_RADIUS', 'SEAM_RADIUS', 'drawShape'];
const drawing = parsed.statements.filter(statement => names.includes(statement.name?.text) ||
    ts.isVariableStatement(statement) && statement.declarationList.declarations.some(value => names.includes(value.name.getText(parsed))));
if (drawing.length !== names.length) throw new Error('现行图形绘制入口已变化，请核对drawShape');
await writeFile(join(temporary, 'drawing.ts'), `import { Shape, COLOR_HEX, blocks, type Piece, type Slot } from "../../Twelvefold/src/domain/shape.ts";\nconst game = { THEME: { items: { circleBackground: "#eef1f5" } } };\n${drawing.map(value => value.getText(parsed)).join('\n')}\n`);
const program = ts.createProgram([join(directory, 'app.ts'), join(directory, 'model.ts')], {
    noEmit: true, strict: true, noUncheckedIndexedAccess: true, target: ts.ScriptTarget.ES2022,
    module: ts.ModuleKind.ESNext, moduleResolution: ts.ModuleResolutionKind.Bundler,
    allowImportingTsExtensions: true, skipLibCheck: true, types: [],
});
const diagnostics = ts.getPreEmitDiagnostics(program);
if (diagnostics.length) throw new Error(ts.formatDiagnosticsWithColorAndContext(diagnostics, {
    getCanonicalFileName: value => value, getCurrentDirectory: () => project, getNewLine: () => '\n',
}));
const common = { bundle: true, write: false, format: 'iife', target: 'es2022', minify: true };
const worker = await build({ ...common, entryPoints: [join(directory, 'model.ts')] });
const dependencies = await Promise.all(['shape.ts', 'templates.ts', 'route-seeds.ts'].map(name => readFile(join(domain, name), 'utf8')));
const hash = [orders, crafting, shapes, ...dependencies].reduce((value, text) => value.update(text), createHash('sha256')).digest('hex').slice(0, 12);
const application = await build({ ...common, entryPoints: [join(directory, 'app.ts')], define: {
    __WORKER_SOURCE__: JSON.stringify(worker.outputFiles[0].text), __VERSION__: JSON.stringify(metadata.version),
    __SOURCE_HASH__: JSON.stringify(hash),
} });
if (template.split('<!-- APPLICATION -->').length !== 2) throw new Error('网页脚本入口缺失或重复');
const html = template.replace('<!-- APPLICATION -->', `<script>${application.outputFiles[0].text.replace(/<\/script/gi, '<\\/script')}</script>`);
await writeFile(join(directory, 'index.html'), html);
console.log(`已生成离线网页：${join(directory, 'index.html')}（${Buffer.byteLength(html)}字节；源码${hash}）`);
