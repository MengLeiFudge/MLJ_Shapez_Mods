import { game, metadata, type Engine } from "./api.ts";

const LOG_FILE = "twelvefold-errors.json";
const MAX_ERRORS = 32;
const MAX_MESSAGE_LENGTH = 16_384;

/** 只取错误文字和调用栈，不展开实体、存档或其他循环引用对象。 */
function errorText(value: unknown): string {
    try {
        if (value instanceof Error) return (value.stack || `${value.name}: ${value.message}`).slice(0, MAX_MESSAGE_LENGTH);
        return String(value).slice(0, MAX_MESSAGE_LENGTH);
    } catch { return "[无法读取错误内容]" }
}
function placementContext(root: Engine): unknown {
    try {
        const placer = root?.hud?.parts?.buildingPlacer, map = placer?.fakeEntity?.components?.StaticMapEntity;
        return {
            building: placer?.currentMetaBuilding?.get()?.getId(),
            variant: placer?.currentVariant?.get(),
            rotation: placer?.currentBaseRotation,
            mirror: placer?.twelvefoldMirror,
            preview: map ? { code: map.code, x: map.origin.x, y: map.origin.y, rotation: map.rotation } : undefined,
            mouse: root?.app?.mousePosition ? { x: root.app.mousePosition.x, y: root.app.mousePosition.y } : undefined,
            zoom: root?.camera?.zoomLevel,
            layer: root?.currentLayer,
        };
    } catch (error) { return { contextError: errorText(error) } }
}

/** 原版逐帧异常只进入 console.error；同时记录未捕获异常，保留原有控制台和事件行为。 */
export function installDiagnostics(mod: Engine): void {
    if (game.getPlatformName() !== "standalone") return;
    // Mod.init 早于 app.storage 的创建；与原版模组加载器一样使用独立存储实例。
    const storage = new game.StorageImplElectron(mod.app);
    const storageReady: Promise<void> = storage.initialize();

    const originalError = console.error.bind(console);
    const startedAt = new Date().toISOString();
    const errors: { time: string; source: string; message: string; placement: unknown }[] = [];
    const seen = new Set<string>();
    let root: Engine = null;
    let capturing = false, writing = false, dirty = false, disabled = false;
    let timer: ReturnType<typeof setTimeout> | undefined;

    async function flush(): Promise<void> {
        timer = undefined;
        if (writing || !dirty || disabled) return;
        writing = true;
        dirty = false;
        try {
            await storageReady;
            await storage.writeFileAsync(LOG_FILE, JSON.stringify({ version: metadata.version, startedAt, errors }, null, 2));
        } catch (error) {
            disabled = true;
            originalError("Twelvefold: 无法保存本地错误日志", error);
        } finally {
            writing = false;
            if (dirty && !disabled) schedule();
        }
    }
    function schedule(): void {
        if (timer === undefined && !writing && !disabled) timer = setTimeout(() => { void flush() }, 250);
    }
    function capture(source: string, values: unknown[]): void {
        if (capturing || disabled || errors.length >= MAX_ERRORS) return;
        capturing = true;
        try {
            const message = values.slice(0, 8).map(errorText).join("\n").slice(0, MAX_MESSAGE_LENGTH);
            const key = `${source}\n${message}`;
            if (seen.has(key)) return;
            seen.add(key);
            errors.push({ time: new Date().toISOString(), source, message, placement: placementContext(root) });
            dirty = true;
            schedule();
        } catch (error) {
            disabled = true;
            originalError("Twelvefold: 无法记录错误", error);
        } finally { capturing = false }
    }

    console.error = (...values: unknown[]): void => {
        originalError(...values);
        capture("console.error", values);
    };
    window.addEventListener("error", event => {
        capture("window.error", [event.error ?? event.message, `${event.filename}:${event.lineno}:${event.colno}`]);
    });
    window.addEventListener("unhandledrejection", event => { capture("unhandledrejection", [event.reason]) });
    void storageReady.then(() => storage.writeFileAsync("twelvefold-diagnostics.json", JSON.stringify({
        version: metadata.version, startedAt, status: "installed", errorFile: LOG_FILE,
    }, null, 2))).catch((error: unknown) => {
        disabled = true;
        originalError("Twelvefold: 无法初始化本地错误日志", error);
    });
    mod.signals.gameInitialized.add((gameRoot: Engine) => {
        root = gameRoot;
        gameRoot.signals.aboutToDestruct.add(() => { if (root === gameRoot) root = null });
    });
}
