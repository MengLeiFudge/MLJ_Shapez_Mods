#!/usr/bin/env node
/** 原版引擎场景导出服务；只读取本地游戏资源，不启动游戏入口或读取玩家存档。 */
import { readFile, writeFile, mkdir } from 'node:fs/promises';
import { createServer } from 'node:http';
import { resolve, dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { build } from 'esbuild';
import ts from 'typescript';

const project = resolve(dirname(fileURLToPath(import.meta.url)), '../..');
const output = join(project, 'build/twelvefold-scenes');
const assets = join(project, 'Twelvefold/assets/tutorials');
const archivePath = process.env.SHAPEZ_ARCHIVE ?? '/mnt/d/Steam/steamapps/common/shapez.io/resources/app.asar';
const bundlePath = process.env.SHAPEZ_SOURCE ?? join(project, '.codex/reference/shapez/bundle.js');
await mkdir(output, { recursive: true });
await mkdir(assets, { recursive: true });
const archive = await readFile(archivePath);
const header = JSON.parse(archive.subarray(16, 16 + archive.readUInt32LE(12)).toString());
function archiveFile(path) {
    let entry = header;
    for (const part of path.split('/')) entry = entry.files[part];
    const start = 8 + archive.readUInt32LE(4) + Number(entry.offset);
    return archive.subarray(start, start + entry.size);
}
const source = await readFile(bundlePath, 'utf8');
const marker = '__webpack_require__((__webpack_require__.s = 455))';
if (source.split(marker).length !== 2) throw new Error('Unrecognized shapez 1.5.6 bootstrap');
const ast = ts.createSourceFile('engine.js', source, ts.ScriptTarget.Latest, true);
let factories;
function visit(node) {
    if (ts.isCallExpression(node) && node.arguments.length && ts.isArrayLiteralExpression(node.arguments[0]) && node.arguments[0].elements.length > 500) factories = node.arguments[0];
    if (!factories) ts.forEachChild(node, visit);
}
visit(ast);
const loaderId = factories?.elements.findIndex(node => /\.d\(\w+, "MODS"/.test(node.getText(ast)));
if (!(loaderId >= 0)) throw new Error('Missing native ModLoader export');
await writeFile(join(output, 'engine.js'), source.replace(marker, 'window.__shapezRequire = __webpack_require__'));
await writeFile(join(output, 'atlas.png'), archiveFile('res/atlas0_hq.png'));
await writeFile(join(output, 'atlas.json'), await readFile(join(project, '.codex/reference/shapez/atlas.json')));
const metadata = JSON.parse(await readFile(join(project, 'Twelvefold/mod.json'), 'utf8'));
await build({ entryPoints: [join(project, 'Twelvefold/tools/scene-renderer.ts')], outfile: join(output, 'scenes.js'), bundle: true, format: 'iife', target: 'chrome110', loader: { '.png': 'dataurl' }, define: { __MOD_METADATA__: JSON.stringify(metadata) } });
await writeFile(join(output, 'index.html'), `<!doctype html><meta charset="utf-8"><title>shapez 场景导出</title><button id="export" disabled>生成用途图</button><pre id="status">初始化引擎</pre><div id="images"></div><script>window.assert=(ok,message)=>{if(!ok)throw new Error(message||'Assertion failed')};window.$shapez_registerMod=()=>{};</script><script src="engine.js"></script><script>const context=__shapezRequire(623),keys=context.keys();context.keys=()=>keys.filter(key=>key!=='./main.js');__shapezRequire(${loaderId}).MODS.exposeExports();</script><script src="scenes.js"></script>`);
if (process.argv.includes('--prepare')) process.exit(0);
const types = { '.js': 'text/javascript', '.json': 'application/json', '.png': 'image/png', '.html': 'text/html; charset=utf-8' };
const server = createServer(async (request, response) => {
    try {
        const path = new URL(request.url, 'http://localhost').pathname;
        if (request.method === 'POST' && path === '/output/scenes.json') {
            const chunks = []; let length = 0;
            for await (const chunk of request) { length += chunk.length; if (length > 1e6) throw new Error('Scene configuration exceeds limit'); chunks.push(chunk); }
            const scenes = JSON.parse(Buffer.concat(chunks).toString());
            if (!Array.isArray(scenes) || !scenes.length || scenes.some(scene => !/^[A-Za-z0-9_-]+$/.test(scene.id)) || new Set(scenes.map(scene => scene.id)).size !== scenes.length) throw new Error('Invalid scene list');
            for (const scene of scenes) await readFile(join(assets, `${scene.id}.png`));
            await writeFile(join(project, 'Twelvefold/tools/usage-scenes.json'), `${JSON.stringify(scenes, null, 2)}\n`);
            const imports = scenes.map((scene, index) => `import image${index} from './${scene.id}.png';`).join('\n');
            await writeFile(join(assets, 'index.ts'), `// 由tools/render-scenes.mjs导出；场景参数见tools/usage-scenes.json。\n${imports}\nexport const USAGE_IMAGES: Readonly<Record<string, string>> = {\n${scenes.map((scene, index) => `    ${scene.id}: image${index},`).join('\n')}\n};\n`);
            response.end('saved'); return;
        }
        if (request.method === 'GET' && path === '/scenes.json') {
            let scenes = '[]';
            try { scenes = await readFile(join(project, 'Twelvefold/tools/usage-scenes.json'), 'utf8'); } catch (error) { if (error.code !== 'ENOENT') throw error; }
            response.setHeader('Content-Type', 'application/json'); response.end(scenes); return;
        }
        if (request.method === 'POST' && /^\/output\/[A-Za-z0-9_-]+\.png$/.test(path)) {
            const chunks = []; let length = 0;
            for await (const chunk of request) { length += chunk.length; if (length > 5e6) throw new Error('PNG exceeds limit'); chunks.push(chunk); }
            const png = Buffer.concat(chunks);
            if (!png.subarray(0, 8).equals(Buffer.from([137,80,78,71,13,10,26,10]))) throw new Error('Expected PNG');
            await writeFile(join(assets, path.split('/').at(-1)), png);
            response.end('saved'); return;
        }
        if (request.method !== 'GET' || !/^\/(?:|index\.html|engine\.js|scenes\.js|atlas\.json|atlas\.png|scenes\.json)$/.test(path)) { response.writeHead(404).end(); return; }
        const name = path === '/' ? 'index.html' : path.slice(1);
        const data = await readFile(join(output, name));
        response.setHeader('Content-Type', types[name.slice(name.lastIndexOf('.'))] ?? 'application/octet-stream'); response.end(data);
    } catch (error) { console.error(error); response.writeHead(500).end(String(error)); }
});
server.listen(4319, '127.0.0.1', () => console.log('Scene renderer: http://127.0.0.1:4319'));
setTimeout(() => server.close(), 25 * 60 * 1000).unref();
