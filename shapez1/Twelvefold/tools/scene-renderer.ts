import { game, vector, type Engine } from '../src/game/api.ts';
import { BUILDINGS, BUILDING_BY_ID, type BuildingEntry, type RolePort } from '../src/game/catalog.ts';
import { installShapes, shapeItem } from '../src/game/shapes.ts';
import { installSignals } from '../src/game/signals.ts';
import { installMachineSystem } from '../src/game/machine-system.ts';
import { installMachines } from '../src/game/buildings.ts';
import { installLogistics } from '../src/game/logistics.ts';
import { installWorld } from '../src/game/world.ts';
import { installItemTransfer } from '../src/game/item-transfer.ts';
import { installCircuits } from '../src/game/circuits.ts';
import { installIntegration } from '../src/game/integration.ts';
import { installSmartTunnel } from '../src/game/smart-tunnel.ts';
import { installWireTunnels } from '../src/game/wire-tunnels.ts';
import { installTheme } from '../src/game/theme.ts';
import { installTranslations } from '../src/i18n/index.ts';
import { progress } from '../src/game/state.ts';
import { Shape, ring, seam } from '../src/domain/shape.ts';

type Placement = { building: string; cell: string; rotation?: number; rotationVariant?: number; signal?: string };
type Feed = { cell: string; item: string | string[]; times?: number[]; rate?: number };
type View = { x: number; y: number; size: number };
type Scene = { id: string; columns: number; rows: number; view?: View; layer?: 'regular' | 'wires'; placements: Placement[]; feeds: Feed[]; seconds: number };
const status = document.querySelector('#status')!;
const button = document.querySelector<HTMLButtonElement>('#export')!;
const settings = { disableTileGrid: false, offerHints: false, theme: 'light', soundVolume: 0, musicVolume: 0, lowQualityMapResources: false };
const app: Engine = { settings: { getAllSettings: () => settings, getLanguage: () => 'en', getSetting: (key: keyof typeof settings) => settings[key] }, restrictionMgr: { getIsStandaloneMarketingActive: () => false, getIsFullVersion: () => true }, sound: { playUiSound() {} } };
const directions = { top: [0, -1, 0], right: [1, 0, 90], bottom: [0, 1, 180], left: [-1, 0, 270] } as const;
const cell = (x: number, y: number): string => x >= 0 && x < 26 && y >= 0 ? `${String.fromCharCode(65 + x)}${y + 1}` : `${x},${y}`;
function coordinates(value: string): Engine {
    if (/^-?\d+,-?\d+$/.test(value)) { const [x, y] = value.split(',').map(Number); return vector(x!, y!) }
    if (!/^[A-Z][1-9]\d*$/.test(value)) throw new Error(`Invalid cell: ${value}`);
    return vector(value.charCodeAt(0) - 65, Number(value.slice(1)) - 1);
}
function example(index = 0): string { return ['seamed', 'blue-star', 'red-circle'][index % 3]! }
function item(root: Engine, key: string): Engine {
    if (key === 'true') return game.BOOL_TRUE_SINGLETON;
    if (key === 'false') return game.BOOL_FALSE_SINGLETON;
    if (key.startsWith('color:')) return game.COLOR_ITEM_SINGLETONS[key.slice(6)];
    if (key === 'blue-star') return shapeItem(root, ring('N', 'b'));
    if (key === 'red-circle') return shapeItem(root, ring('E', 'r'));
    if (key === 'template') return shapeItem(root, seam(ring('N'), true));
    if (key === 'raw') return shapeItem(root, ring('E'));
    if (key === 'seamed') return shapeItem(root, seam(ring('E'), true));
    return shapeItem(root, Shape.parse(key));
}
function connect(scene: Scene, port: RolePort, x: number, y: number, output: boolean, index: number): void {
    const [dx, dy, angle] = directions[port.side];
    for (let distance = 1; distance <= 2; distance++) scene.placements.push({ building: 'belt', cell: cell(x + port.x + dx * distance, y + port.y + dy * distance), rotation: output ? angle : (angle + 180) % 360 });
    if (!output) scene.feeds.push({ cell: cell(x + port.x + dx * 2, y + port.y + dy * 2), item: port.role === 'dye' ? 'color:blue' : example(index), rate: 8 });
}
function signals(scene: Scene, entry: BuildingEntry, x: number, y: number): void {
    entry.signals.forEach((port, index) => {
        const [dx, dy, angle] = directions[port.side];
        const output = entry.kind === 'circuit' && index >= entry.node!.inputs.length;
        scene.placements.push({ building: 'wire', cell: cell(x + port.x + dx, y + port.y + dy) });
        if (output) scene.placements.push({ building: 'nativeDisplay', cell: cell(x + port.x + dx * 2, y + port.y + dy * 2), rotation: angle });
        else {
            scene.placements.push({ building: 'nativeConstant', cell: cell(x + port.x + dx * 2, y + port.y + dy * 2), rotation: (angle + 180) % 360, signal: port.role === 'color' ? 'color:blue' : port.role === 'boolean' ? (index ? 'false' : 'true') : port.role === 'template' ? 'template' : example(index) });
            if (entry.kind === 'circuit') scene.placements.push({ building: 'nativeDisplay',
                cell: cell(x + port.x + dx + (port.side === 'bottom' ? -1 : 0), y + port.y + dy + (port.side === 'bottom' ? 0 : 1)),
                rotation: port.side === 'bottom' ? 270 : 180 });
        }
    });
}
function ordinary(entry: BuildingEntry): Scene {
    const scene: Scene = { id: entry.id, columns: entry.width + 4, rows: entry.height + 4, layer: entry.signals.length ? 'wires' : entry.layer, placements: [{ building: entry.id, cell: 'C3' }], feeds: [], seconds: entry.kind === 'circuit' ? 1.8 : 24 };
    entry.inputs.forEach((port, index) => connect(scene, port, 2, 2, false, index));
    entry.outputs.forEach((port, index) => connect(scene, port, 2, 2, true, index));
    signals(scene, entry, 2, 2);
    if (entry.id === 'seamCut') scene.feeds[0]!.item = 'raw';
    if (entry.id === 'geometryTemplate' || entry.id === 'maskContains') {
        const inputs = scene.placements.filter(placement => placement.building === 'nativeConstant');
        inputs[0]!.signal = 'EragdbnwEueueueueueueueu';
        inputs[1]!.signal = 'eueweueweueueueueueueueu';
    }
    if (entry.id === 'split') scene.feeds[0]!.item = [example(0), example(1), example(2)];
    return scene;
}
function scenes(): Scene[] {
    const result = BUILDINGS.filter(entry => entry.kind !== 'native').map(ordinary);
    const hyperlink: Scene = { id: 'hyperline', columns: 7, rows: 9, placements: [], feeds: [], seconds: 24 };
    for (const [id, y] of [['hyperOut', 2], ['hyperline', 4], ['hyperIn', 5]] as const) {
        const entry = BUILDING_BY_ID.get(id)!;
        hyperlink.placements.push({ building: id, cell: cell(3, y) });
        entry.inputs.forEach((port, index) => connect(hyperlink, port, 3, y, false, index));
        entry.outputs.forEach((port, index) => connect(hyperlink, port, 3, y, true, index));
    }
    for (const scene of result) if (scene.id.startsWith('hyper')) Object.assign(scene, hyperlink, { id: scene.id });
    for (const id of ['tunnel1', 'tunnel2']) result.push({ id, columns: 5, rows: 3, seconds: 24, placements: [
        { building: 'belt', cell: 'A2', rotation: 90 }, { building: id, cell: 'B2', rotation: 90, rotationVariant: 0 },
        { building: id, cell: 'D2', rotation: 90, rotationVariant: 1 }, { building: 'belt', cell: 'E2', rotation: 90 },
    ], feeds: [{ cell: 'A2', item: 'blue-star', rate: 8 }] });
    return result;
}
/** 按原版局部格旋转换算完整占地，包含多格建筑中不在原点的格子。 */
function placementTiles(placement: Placement): Engine[] {
    const entry = BUILDING_BY_ID.get(placement.building);
    if (!entry) throw new Error(`Unknown scene building: ${placement.building}`);
    const origin = coordinates(placement.cell), result: Engine[] = [];
    for (let x = 0; x < entry.width; x++) for (let y = 0; y < entry.height; y++) result.push(vector(x, y).rotateFastMultipleOf90(placement.rotation ?? 0).add(origin));
    return result;
}
/** 非传送带的设备及接线构成主体；最长边加一格，居中保留约半格边距。 */
function sceneView(scene: Scene): View {
    const tiles = scene.placements.filter(placement => placement.building !== 'belt').flatMap(placementTiles);
    const left = Math.min(...tiles.map(tile => tile.x)), top = Math.min(...tiles.map(tile => tile.y));
    const right = Math.max(...tiles.map(tile => tile.x + 1)), bottom = Math.max(...tiles.map(tile => tile.y + 1));
    const size = Math.max(right - left, bottom - top) + 1;
    return { x: (left + right - size) / 2, y: (top + bottom - size) / 2, size };
}
/** 传送带端点放在取景框外，保留真实路径和背压；延伸部分不挤占画面。 */
function extendBelts(scene: Scene): Scene {
    const placements = scene.placements.map(placement => ({ ...placement })), feeds = scene.feeds.map(feed => ({ ...feed })), view = scene.view!;
    const key = (point: Engine): string => `${point.x}/${point.y}`;
    const occupied = new Map<string, Placement>();
    for (const placement of placements.filter(placement => BUILDING_BY_ID.get(placement.building)?.layer === 'regular')) for (const tile of placementTiles(placement)) occupied.set(key(tile), placement);
    const extend = (placement: Placement, reverse: boolean): string => {
        let point = coordinates(placement.cell);
        const step = game.enumDirectionToVector[game.enumAngleToDirection[((placement.rotation ?? 0) + (reverse ? 180 : 0)) % 360]];
        while (point.x + 1 > view.x && point.x < view.x + view.size && point.y + 1 > view.y && point.y < view.y + view.size) {
            point = point.add(step);
            if (occupied.has(key(point))) throw new Error(`Blocked scene extension: ${scene.id}/${cell(point.x, point.y)}`);
            const belt = { ...placement, cell: cell(point.x, point.y) }; placements.push(belt); occupied.set(key(point), belt);
        }
        return cell(point.x, point.y);
    };
    for (const feed of feeds) {
        const inlet = occupied.get(key(coordinates(feed.cell)));
        if (inlet?.building !== 'belt') throw new Error(`Missing scene inlet: ${scene.id}/${feed.cell}`);
        feed.cell = extend(inlet, true);
    }
    for (const placement of scene.placements.filter(placement => placement.building === 'belt')) {
        const next = coordinates(placement.cell).add(game.enumDirectionToVector[game.enumAngleToDirection[placement.rotation ?? 0]]);
        if (!occupied.has(key(next))) extend(placement, false);
    }
    return { ...scene, placements, feeds };
}
async function initialize(): Promise<void> {
    game.MODS.linkApp(app);
    for (const name of ['initDrawUtils', 'initComponentRegistry', 'initItemRegistry', 'initMetaBuildingRegistry', 'initGameModeRegistry', 'initGameSpeedRegistry']) game[name]();
    game.Loader.linkAppAfterBoot(app);
    const atlas = await (await fetch('/atlas.json')).json();
    const image = new Image(); image.src = '/atlas.png'; await image.decode();
    game.Loader.internalParseAtlas({ meta: atlas.meta, sourceData: atlas.frames }, image);
    const mod = { app, metadata: { id: 'twelvefold-scene-assets', name: 'Scene exporter' }, modInterface: game.MODS.modInterface, signals: game.MOD_SIGNALS };
    for (const install of [installShapes, installSignals, installMachineSystem, installMachines, installLogistics, installWorld, installItemTransfer, installCircuits, installSmartTunnel, installWireTunnels, installTheme, installIntegration, installTranslations]) install(mod);
    // 原版用途图使用白底和#fbfbfb网格；仅隔离导出主题改色，电路仍用原版浅色主题。
    game.THEMES.twelvefoldUsage = { ...game.THEMES.light, map: { ...game.THEMES.light.map, background: '#ffffff', gridRegular: '#fbfbfb' } };
    game.initSpriteCache();
    const images = new Set<HTMLImageElement>();
    for (const sprite of game.Loader.sprites.values()) for (const link of Object.values(sprite.linksByResolution) as Engine[]) if (link.atlas instanceof HTMLImageElement) images.add(link.atlas);
    await Promise.all([...images].map(image => image.decode()));
}
function createRoot(scene: Scene): Engine {
    const root = new game.GameRoot(app);
    root.gameMode = new game.RegularGameMode(root);
    root.gameMode.hasResources = () => false;
    root.gameMode.isBuildingExcluded = () => false;
    root.hud = { parts: { buildingPlacer: { twelvefoldMirror: 0, currentMetaBuilding: { get: () => null } } }, signals: { notification: new game.Signal() }, shouldPauseGame: () => false };
    root.dynamicTickrate = { deltaSeconds: 1 / 60, currentTickRate: 60 };
    root.time = new game.GameTime(root);
    root.camera = { zoomLevel: 3, center: vector(0, 0), getIsMapOverlayActive: () => false };
    root.map = new game.MapView(root); root.map.seed = 0;
    root.logic = new game.GameLogic(root);
    root.entityMgr = new game.EntityManager(root);
    root.systemMgr = new game.GameSystemManager(root);
    root.shapeDefinitionMgr = new game.ShapeDefinitionManager(root);
    root.hubGoals = new game.HubGoals(root);
    progress(root).selectLevel(7);
    root.productionAnalytics = new game.ProductionAnalytics(root);
    root.buffers = new game.BufferMaintainer(root);
    root.currentLayer = scene.layer ?? 'regular';
    for (const placement of scene.placements) {
        const entry = BUILDING_BY_ID.get(placement.building)!;
        if (!entry) throw new Error(`Unknown building: ${placement.building}`);
        const meta = game.gMetaBuildingRegistry.findById(entry.metaId), origin = coordinates(placement.cell), rotation = placement.rotation ?? 0;
        const optimum = placement.rotationVariant !== undefined ? { rotation, rotationVariant: placement.rotationVariant } : meta.computeOptimalDirectionAndRotationVariantAtTile({ root, tile: origin, rotation, variant: entry.variant, layer: entry.layer });
        const entity = root.logic.tryPlaceBuilding({ origin, rotation: optimum.rotation, originalRotation: rotation, rotationVariant: optimum.rotationVariant, variant: entry.variant, building: meta });
        if (!entity) throw new Error(`Cannot place ${placement.building} at ${placement.cell}`);
        if (placement.signal) entity.components.ConstantSignal.signal = item(root, placement.signal);
    }
    root.entityMgr.update(); root.systemMgr.systems.belt.recomputeAllBeltPaths();
    root.gameInitialized = true; root.logicInitialized = true;
    root.signals.postLoadHook.dispatch(); root.systemMgr.refreshCaches();
    return root;
}
function render(scene: Scene): HTMLCanvasElement {
    if (!/^[A-Za-z0-9_-]+$/.test(scene.id) || !Number.isInteger(scene.columns) || scene.columns < 1 || scene.columns > 26 || !Number.isInteger(scene.rows) || scene.rows < 1 || scene.rows > 30 || !Number.isFinite(scene.seconds) || scene.seconds <= 0 || scene.seconds > 30) throw new Error(`Invalid scene bounds: ${scene.id}`);
    const view = scene.view ?? sceneView(scene);
    if (![view.x, view.y, view.size].every(Number.isFinite) || view.size <= 0 || view.size > 32) throw new Error(`Invalid scene view: ${scene.id}`);
    game.applyGameTheme(scene.layer === 'wires' ? 'light' : 'twelvefoldUsage');
    scene = extendBelts({ ...scene, view });
    const root = createRoot(scene), delivered = new Map<Feed, number>();
    for (let frame = 0; frame < Math.round(scene.seconds * 60); frame++) {
        root.time.timeSeconds = frame / 60; root.time.realtimeSeconds = frame / 60;
        for (const feed of scene.feeds) if (feed.times?.some(time => Math.round(time * 60) === frame) || (feed.rate && Math.floor((frame + 1) * feed.rate / 60) > Math.floor(frame * feed.rate / 60))) {
            const belt = root.map.getTileContent(coordinates(feed.cell), 'regular'), count = delivered.get(feed) ?? 0;
            const material = Array.isArray(feed.item) ? feed.item[count % feed.item.length]! : feed.item;
            if (belt.components.Belt.assignedPath.tryAcceptItem(item(root, material))) delivered.set(feed, count + 1);
            else if (!feed.rate) throw new Error(`Blocked scene inlet: ${scene.id}/${feed.cell}`);
        }
        root.entityMgr.update(); root.systemMgr.update();
    }
    const canvas = document.createElement('canvas'), pixels = 600, scale = pixels / (view.size * 32);
    canvas.width = canvas.height = pixels;
    const context = canvas.getContext('2d')!; context.scale(scale, scale); context.translate(-view.x * 32, -view.y * 32);
    const params = new game.DrawParameters({ context, visibleRect: new game.Rectangle(view.x * 32, view.y * 32, view.size * 32, view.size * 32), desiredAtlasScale: .75, root, zoomLevel: scale });
    root.signals.gameFrameStarted.dispatch();
    root.map.drawBackground(params); root.systemMgr.systems.belt.drawBeltItems(params); root.map.drawForeground(params);
    if (scene.layer === 'wires') {
        // 与原版GameCore.draw同序：实体层 → 原版绿色遮罩 → 电路层。
        const overlay = new game.HUDWiresOverlay(root);
        overlay.generateTilePattern(); overlay.currentAlpha = 1; overlay.draw(params);
        root.map.drawWiresForegroundLayer(params);
        // 用途图将实体显示器读数叠回电路视图，避免绿色遮罩和端子挡住信号。
        root.map.drawVisibleChunks(params, function (this: Engine, draw: Engine) { root.systemMgr.systems.display.drawChunk(draw, this) });
    }
    root.signals.aboutToDestruct.dispatch();
    return canvas;
}
async function exportScenes(): Promise<void> {
    button.disabled = true;
    const configured = new URLSearchParams(location.search).get('scene');
    const saved: Scene[] = await (await fetch('/scenes.json')).json();
    const definitions = saved.length && !new URLSearchParams(location.search).has('defaults') ? saved : scenes();
    for (const scene of definitions) scene.view = sceneView(scene);
    const list = definitions.filter(scene => !configured || scene.id === configured);
    if (!list.length) throw new Error(`Unknown scene: ${configured}`);
    for (const scene of list) {
        status.textContent = `生成 ${scene.id}`;
        const canvas = render(scene);
        const png = await new Promise<Blob>((resolve, reject) => canvas.toBlob(blob => blob ? resolve(blob) : reject(new Error('PNG export failed'))));
        const response = await fetch(`/output/${scene.id}.png`, { method: 'POST', body: png });
        if (!response.ok) throw new Error(await response.text());
        const preview = new Image(); preview.src = URL.createObjectURL(png); preview.style.width = '240px'; document.querySelector('#images')!.append(preview);
    }
    if (!configured) {
        const response = await fetch('/output/scenes.json', { method: 'POST', body: JSON.stringify(definitions) });
        if (!response.ok) throw new Error(await response.text());
    }
    status.textContent = `完成 ${list.length} 张`; button.disabled = false;
}
initialize().then(() => { status.textContent = '引擎就绪'; button.disabled = false; button.onclick = () => exportScenes().catch(showError) }).catch(showError);
function showError(error: Error): void { status.textContent = `${error.stack ?? error}`; console.error(error) }
