import { game, patch, vector, type Engine } from "./api.ts";
import { catalogEntry, oppositeBuilding, hasMirror, mirrorChangesPorts, type BuildingEntry } from "./catalog.ts";
import { text } from "../i18n/index.ts";
import { installNativeMirrors } from "./native-mirrors.ts";

function placementEntry(placer: Engine): BuildingEntry | undefined {
    const meta = placer.currentMetaBuilding?.get();
    return meta ? catalogEntry(meta.getId(), placer.currentVariant.get()) : undefined;
}
export function syncPlacementPreview(placer: Engine): void {
    const entry = placementEntry(placer), entity = placer.fakeEntity;
    if (!entry || !hasMirror(entry) || !entity?.components.StaticMapEntity) return;
    const mirror = mirrorChangesPorts(entry) ? placer.twelvefoldMirror ?? 0 : 0;
    const meta = placer.currentMetaBuilding.get(), variant = placer.currentVariant.get();
    meta.updateVariants(entity, mirror, variant);
    entity.components.StaticMapEntity.code = game.getCodeFromBuildingData(meta, variant, mirror);
    entity.components.StaticMapEntity.rotation = placer.currentBaseRotation;
}
function flip(root: Engine, vertical: boolean): Engine {
    if (!(root.gameMode instanceof game.RegularGameMode) || root.hud.hasBlockingOverlayOpen()) return;
    const placer = root.hud.parts.buildingPlacer, entry = placementEntry(placer);
    if (!entry) return; // 空闲 V 继续传给 pasteLastBlueprint；谜题 H 也不接管。
    if (entry.id === "hyperline") return game.STOP_PROPAGATION;
    const opposite = oppositeBuilding(entry);
    if (opposite) {
        // 左右操作的端口一致，只切换加工含义，不翻转放置朝向。
        const meta = game.gMetaBuildingRegistry.findById(opposite.metaId);
        placer.preferredVariants[opposite.metaId] = opposite.variant;
        root.hud.signals.buildingSelectedForPlacement.dispatch(meta);
        syncPlacementPreview(placer); return game.STOP_PROPAGATION;
    }
    if (entry.machine?.operation === "rotate") return game.STOP_PROPAGATION;
    if (hasMirror(entry) && mirrorChangesPorts(entry)) placer.twelvefoldMirror = 1 - (placer.twelvefoldMirror ?? 0);
    // 交叉的功能反射等价于旋转；染色器保留原版上下换染料口的专用镜像。
    const turn = entry.id === "crossing" ? (vertical ? 90 : 270) : vertical !== (entry.id === "seepPaint") ? 180 : 0;
    placer.currentBaseRotation = (turn - placer.currentBaseRotation + 360) % 360;
    syncPlacementPreview(placer); return game.STOP_PROPAGATION;
}
/** 原版已有的镜像使用原编号，统一放到 rotationVariant，不增加快捷栏项目。 */
function installExistingMirrors(mod: Engine, owner: Engine, variants: Record<string, string>): void {
    const baseVariant = (variant: string): string => variants[variant] ?? variant;
    const mirroredVariant = (variant: string): string => Object.keys(variants).find(key => variants[key] === variant) ?? variant;
    const supportsMirror = (variant: string): boolean => Object.values(variants).includes(variant);
    mod.modInterface.extendObject(owner, ({ $old }: Engine) => ({
        getAllVariantCombinations(): Engine[] {
            return $old.getAllVariantCombinations.call(this).map((combination: Engine) => variants[combination.variant] ? { ...combination, variant: baseVariant(combination.variant), rotationVariant: 1 } : combination);
        },
    }));
    // 编号已由原版注册；只更新镜像记录，避免严格构建的重复编号断言。
    // 资源加载后的 initSpriteCache 会使用这些记录统一构建贴图与编号反查。
    for (const combination of owner.getAllVariantCombinations()) {
        if (combination.rotationVariant !== 1 || !supportsMirror(combination.variant)) continue;
        const data = game.getBuildingDataFromCode(combination.internalId);
        if (!data || data.metaClass !== owner) throw new Error(`Twelvefold: missing native mirror variant ${combination.internalId}`);
        data.variant = combination.variant;
        data.rotationVariant = 1;
    }
    patch(mod, owner, "getAvailableVariants", function (original, args) { return original(...args).filter((variant: string) => !variants[variant]) });
    patch(mod, owner, "updateVariants", function (original, args) {
        const [entity, mirror, variant] = args;
        return original(entity, 0, mirror ? mirroredVariant(variant) : variant);
    });
    for (const method of ["getSprite", "getPreviewSprite", "getBlueprintSprite"]) patch(mod, owner, method, function (original, args) {
        const [mirror, variant] = args;
        return original(0, mirror ? mirroredVariant(variant) : variant);
    });
    patch(mod, owner, "getSpecialOverlayRenderMatrix", function (original, args) {
        const [rotation, mirror, variant, entity] = args;
        return original(rotation, 0, mirror ? mirroredVariant(variant) : variant, entity);
    });
    patch(mod, owner, "computeOptimalDirectionAndRotationVariantAtTile", function (original, args) {
        const result = original(...args), { root, variant } = args[0];
        if (supportsMirror(variant)) result.rotationVariant = root.hud.parts.buildingPlacer.twelvefoldMirror ?? 0;
        return result;
    });
}
/** 偶数边长的占格中心落在格线，吸附分界因此比原版格线提前半格。 */
function placementGridOffset(placer: Engine): Engine {
    const size = placer.currentMetaBuilding.get().getDimensions(placer.currentVariant.get()).rotateFastMultipleOf90(placer.currentBaseRotation);
    return vector(size.x % 2 === 0 ? 16 : 0, size.y % 2 === 0 ? 16 : 0);
}
/** tile 是按建筑中心吸附后的锚点；origin 是旋转后的局部第 0 格。 */
function centeredPlacement(placer: Engine, tile: Engine): Engine {
    const meta = placer.currentMetaBuilding.get(), variant = placer.currentVariant.get(), size = meta.getDimensions(variant);
    const originAt = (rotation: number): Engine => {
        const offset = vector((size.x - 1) / 2, (size.y - 1) / 2).rotateFastMultipleOf90(rotation);
        return vector(tile.x - Math.floor(offset.x), tile.y - Math.floor(offset.y));
    };
    const result = meta.computeOptimalDirectionAndRotationVariantAtTile({ root: placer.root, tile: originAt(placer.currentBaseRotation),
        rotation: placer.currentBaseRotation, variant, layer: meta.getLayer() });
    return { ...result, origin: originAt(result.rotation) };
}

/** 多格悬浮预览始终以鼠标为中心；实际放置按网格吸附，一格建筑沿用原版行为。 */
function installCenteredPlacement(mod: Engine): void {
    // 仅平移交给原版放置事件的坐标，让点击、拖拽插值与预览共用半格边界。
    // 实际鼠标位置不变，右键删除仍使用原版地块坐标。
    for (const method of ["onMouseDown", "onMouseMove"]) patch(mod, game.HUDBuildingPlacerLogic, method, function (original, args) {
        const meta = this.currentMetaBuilding.get(), size = meta?.getDimensions(this.currentVariant.get());
        if (!(this.root.gameMode instanceof game.RegularGameMode) || !size || (size.x === 1 && size.y === 1)
            || (method === "onMouseDown" ? args[1] !== game.enumMouseButton.left : this.currentlyDeleting)) return original(...args);
        const offset = placementGridOffset(this).multiplyScalar(this.root.camera.zoomLevel);
        const [position, ...rest] = args;
        return original(position.sub(offset), ...rest);
    });
    patch(mod, game.HUDBuildingPlacerLogic, "tryPlaceCurrentBuildingAt", function (original, args) {
        const meta = this.currentMetaBuilding.get(), variant = this.currentVariant.get(), size = meta?.getDimensions(variant);
        if (!(this.root.gameMode instanceof game.RegularGameMode) || !size || (size.x === 1 && size.y === 1)) return original(...args);
        if (this.root.camera.getIsMapOverlayActive()) return false;
        const { origin, rotation, rotationVariant } = centeredPlacement(this, args[0]);
        const entity = this.root.logic.tryPlaceBuilding({ origin, rotation, rotationVariant, originalRotation: this.currentBaseRotation, building: meta, variant });
        if (!entity) return false;
        this.root.signals.entityManuallyPlaced.dispatch(entity);
        if (meta.getFlipOrientationAfterPlacement() && !this.root.keyMapper.getBinding(game.KEYMAPPINGS.placementModifiers.placementDisableAutoOrientation).pressed)
            this.currentBaseRotation = (this.currentBaseRotation + 180) % 360;
        if (!meta.getStayInPlacementMode() && !this.root.keyMapper.getBinding(game.KEYMAPPINGS.placementModifiers.placeMultiple).pressed && !this.root.app.settings.getAllSettings().alwaysMultiplace)
            this.currentMetaBuilding.set(null);
        return true;
    });
    patch(mod, game.HUDBuildingPlacer, "drawRegularPlacement", function (original, args) {
        const meta = this.currentMetaBuilding.get(), variant = this.currentVariant.get(), size = meta?.getDimensions(variant);
        if (!(this.root.gameMode instanceof game.RegularGameMode) || !size || (size.x === 1 && size.y === 1)) return original(...args);
        const mouse = this.root.app.mousePosition; if (!mouse) return;
        const parameters = args[0], context = parameters.context, world = this.root.camera.screenToWorld(mouse);
        const tile = world.sub(placementGridOffset(this)).toTileSpace();
        const { origin, rotation, rotationVariant } = centeredPlacement(this, tile), map = this.fakeEntity.components.StaticMapEntity;
        this.fakeEntity.layer = meta.getLayer(); map.origin = origin; map.rotation = rotation;
        meta.updateVariants(this.fakeEntity, rotationVariant, variant);
        map.code = game.getCodeFromBuildingData(meta, variant, rotationVariant);
        const valid = this.root.logic.checkCanPlaceEntity(this.fakeEntity, {}), bounds = map.getTileSpaceBounds();
        // 格框与接口标记实际占格，只有机身跟随鼠标。
        context.lineWidth = 1; context.strokeStyle = valid ? "rgba(56, 235, 111, 0.5)" : "rgba(255, 0, 0, 0.2)";
        context.beginRoundedRect(32 * bounds.x + 3, 32 * bounds.y + 3, 32 * bounds.w - 6, 32 * bounds.h - 6, 4);
        context.stroke(); context.globalAlpha = 1;
        const center = bounds.getCenter().toWorldSpace();
        context.save();
        try {
            context.translate(world.x - center.x, world.y - center.y);
            map.drawSpriteOnBoundsClipped(parameters, meta.getBlueprintSprite(rotationVariant, variant));
        } finally { context.restore() }
        if (valid) this.drawMatchingAcceptorsAndEjectors(parameters);
    });
}

export function installPlacement(mod: Engine): void {
    installCenteredPlacement(mod);
    installExistingMirrors(mod, game.MetaTransistorBuilding, { mirrored: "default" });
    installNativeMirrors(mod);
    for (const [suffix, code, vertical, key] of [["h", 72, false, "horizontal"], ["v", 86, true, "vertical"]] as const) {
        mod.modInterface.registerIngameKeybinding({ id: `twelvefold_flip_${suffix}`, keyCode: code, translation: text(null, `toolbar.${key}`), handler: (root: Engine) => flip(root, vertical) });
    }
    patch(mod, game.HUDBuildingPlacerLogic, "onSelectedMetaBuildingChanged", function (original, args) {
        const result = original(...args); syncPlacementPreview(this); return result;
    });
    patch(mod, game.HUDBuildingPlacerLogic, "startPipette", function (original, args) {
        const root = this.root, position = root.app.mousePosition;
        if (!(root.gameMode instanceof game.RegularGameMode) || !position || root.camera.getIsMapOverlayActive()) return original(...args);
        const tile = root.camera.screenToWorld(position).toTileSpace(), entity = root.map.getTileContent(tile, root.currentLayer);
        const data = entity?.components.StaticMapEntity ? game.getBuildingDataFromCode(entity.components.StaticMapEntity.code) : null;
        const source = data ? catalogEntry(data.metaInstance.getId(), data.variant) : undefined;
        if (source?.id === "hyperline") {
            const result = original(...args);
            // 邻接弯角以铺设时的基准朝向计算，吸管沿用同一个基准。
            if (this.currentMetaBuilding.get() === data.metaInstance) this.currentBaseRotation = entity.components.StaticMapEntity.originalRotation;
            return result;
        }
        // 已放置的反向比较器等价于另一种比较；吸管保留实际运算。
        const entry = source && ["compareGreater", "compareLess"].includes(source.id) && data.rotationVariant === 1 ? oppositeBuilding(source) : source;
        if (!entry || !hasMirror(entry)) return original(...args);
        const mirror = mirrorChangesPorts(entry) ? data.rotationVariant ?? 0 : 0;
        if (this.currentMetaBuilding.get()?.getId() === entry.metaId && this.currentVariant.get() === entry.variant && (mirrorChangesPorts(entry) ? this.twelvefoldMirror ?? 0 : 0) === mirror) { this.abortPlacement(); return }
        this.twelvefoldMirror = mirror;
        this.preferredVariants[entry.metaId] = entry.variant;
        root.hud.signals.buildingSelectedForPlacement.dispatch(game.gMetaBuildingRegistry.findById(entry.metaId));
        // 交叉的反射态等价于本体转270°，吸管按等价朝向保留两路流向。
        const turn = entry.id === "crossing" && data.rotationVariant === 1 ? 270 : 0;
        this.currentVariant.set(entry.variant); this.currentBaseRotation = (entity.components.StaticMapEntity.rotation + turn) % 360;
        syncPlacementPreview(this);
    });
}
