import { Shape, RAW_SHAPES } from "../domain/shape.ts";
import { freeplayRequirement } from "../domain/orders.ts";
import { campaign } from "../domain/campaign.ts";
import { BUILDINGS, catalogEntry } from "./catalog.ts";
import { game, patch, type Engine } from "./api.ts";
import { progress, isBuildingUnlocked, refreshGoal } from "./state.ts";
import { text } from "../i18n/index.ts";
import { fromDefinition } from "./shapes.ts";
import { WorkshopGoalsHUD, CSS, drawFreeplayHub } from "./hud.ts";
import { announceCompletion, announceSpeedChange, drawRewardRows, rewardRows } from "./rewards.ts";
export function installIntegration(mod: Engine): void {
    mod.modInterface.registerCss(CSS);
    const storedKey = (key: string): string => {
        if (key.length !== 24) return key;
        try { return Shape.parse(key).canonical } catch { return key }
    };
    for (const method of ["getShapesStored", "getShapesStoredByKey"]) patch(mod, game.HubGoals, method, function (_original, args) {
        return this.storedShapes[storedKey(method === "getShapesStored" ? args[0].getHash() : args[0])] ?? 0;
    });
    patch(mod, game.HubGoals, "deserialize", function (original, args) {
        const data = args[0], levels = { ...data.upgradeLevels }, stored: Record<string, number> = {};
        for (const category of Object.keys(levels)) levels[category] = 0;
        for (const [key, count] of Object.entries(data.storedShapes as Record<string, number>)) {
            const normalized = storedKey(key); stored[normalized] = (stored[normalized] ?? 0) + count;
        }
        return original({ ...data, upgradeLevels: levels, storedShapes: stored }, args[1]);
    });
    // 原版菜单仍绑定商店快捷键；保留空处理，隐藏入口后也不能打开研究窗口。
    patch(mod, game.HUDShop, "show", function () {});
    patch(mod, game.BufferMaintainer, "getForKey", function (original, args) {
        const options = args[0];
        if (options.key !== "hub") return original(...args);
        const state = progress(this.root), goal = state.currentGoal;
        let subKey = `${options.subKey}/${goal.shape.key}/${goal.required}/${state.completedCount}`;
        if (state.freeplay) {
            const order = state.eraseOrder;
            subKey += `/${order.key}/${order.id}/${order.delivered}/${order.required}/${state.speed}`;
        }
        return original({ ...options, subKey });
    });
    patch(mod, game.RegularGameMode, "getLevelDefinitions", function () {
        return [...campaign().map(stage => ({ shape: stage.goals[0]!.shape.key, required: stage.goals[0]!.required, reward: game.enumHubGoalRewards.no_reward, throughputOnly: false })),
            { shape: RAW_SHAPES[0].key, required: freeplayRequirement(1), reward: game.enumHubGoalRewards.no_reward, throughputOnly: false }];
    });
    patch(mod, game.RegularGameMode, "getUpgrades", function () {
        // HubGoals 构造时调用，比 HUD 初始化早。
        this.additionalHudParts.pinnedShapes = WorkshopGoalsHUD;
        for (const part of ["tutorialHints", "interactiveTutorial", "tutorialVideoOffer", "unlockNotification"]) delete this.additionalHudParts[part];
        return { belt: [], miner: [], processors: [], painting: [] };
    });
    patch(mod, game.RegularGameMode, "hasAchievements", function () { return false });
    patch(mod, game.MetaHubBuilding, "setupEntityComponents", function (original, args) {
        original(...args);
        // 中心目标由独立目标读取器输出。
        args[0].removeComponent(game.WiredPinsComponent);
    });
    // 原版 HubSystem.update 只写中心目标信号，移除端口后无需更新。
    patch(mod, game.HubSystem, "update", function () {});
    patch(mod, game.HubSystem, "redrawHubBaseTexture", function (original, args) {
        const [, context, width, height, dpi] = args, state = progress(this.root);
        if (state.freeplay && !this.root.hubGoals.isEndOfDemoReached())
            return drawFreeplayHub(this.root, this.hubSprite, context, width, height, dpi);

        const fillText = context.fillText, stageLabel = text(this.root, "ui.milestone");
        // 原版内部关号仍用于引擎进度，中心标记显示当前里程碑。
        (context as CanvasRenderingContext2D).fillText = function (label, x, y, maxWidth) {
            if (x === 64 && (y === 92 || y === 105)) return;
            const value = x === 27 && y === 32 ? String(state.campaignIndex + 1) : x === 27 && y === 22 ? stageLabel : label;
            if (maxWidth === undefined) fillText.call(this, value, x, y); else fillText.call(this, value, x, y, maxWidth);
        };
        try { original(...args) } finally { context.fillText = fillText }
        drawRewardRows(context, rewardRows(this.root, state.campaignIndex, state.completedCount), text(this.root, "ui.noUnlock"));
    });
    patch(mod, game.GameMode, "getBlueprintShapeKey", function () { return RAW_SHAPES[0].key });
    patch(mod, game.HubGoals, "computeNextGoal", function () {
        const state = progress(this.root);
        if (this.level !== state.level) state.selectLevel(this.level);
        refreshGoal(this.root, this);
    });
    patch(mod, game.HubGoals, "isFreePlay", function () { return progress(this.root).freeplay });
    patch(mod, game.HubGoals, "isRewardUnlocked", function () { return true });
    patch(mod, game.HubGoals, "getBeltBaseSpeed", function () { return progress(this.root).speed });
    patch(mod, game.HubGoals, "getUndergroundBeltBaseSpeed", function () { return this.getBeltBaseSpeed() });
    patch(mod, game.HubGoals, "getMinerBaseSpeed", function () { return this.getBeltBaseSpeed() / 5 });
    patch(mod, game.HubGoals, "getProcessorBaseSpeed", function (_original, args) {
        const type = args[0], types = game.enumItemProcessorTypes;
        if ([types.hub, types.trash, types.goal].includes(type)) return 1e9;
        // 原版平衡器按两倍带速调度，避免两路错峰来料只能共用一条带的处理额度。
        if (type === types.balancer) return 2 * this.getBeltBaseSpeed();
        return this.getBeltBaseSpeed();
    });
    patch(mod, game.HubGoals, "handleDefinitionDelivered", function (_original, args) {
        const shape = fromDefinition(args[0]), state = progress(this.root);
        if (shape ? !state.canDeliver(shape) : args[0].layers[0]?.length !== 4) return false;
        const level = state.level, step = state.step, index = state.campaignIndex, completed = state.completedCount, targets = state.targetRevision;
        const speed = state.speed;
        // 交付库存按旋转等价累计。
        const key = shape?.canonical ?? args[0].getHash();
        this.storedShapes[key] = (this.storedShapes[key] || 0) + 1;
        if (shape) state.deliver(shape);
        if (level !== state.level || step !== state.step || completed !== state.completedCount || targets !== state.targetRevision) refreshGoal(this.root);
        if (index < campaign().length && (index !== state.campaignIndex || completed !== state.completedCount)) announceCompletion(this.root, state, index, completed);
        else if (targets !== state.targetRevision) {
            if (speed !== state.speed) announceSpeedChange(this.root, speed, state.speed);
            else this.root.hud.signals.notification.dispatch(text(this.root, "campaign.freeplay"), game.enumNotificationType.info);
        }
        this.root.signals.shapeDelivered.dispatch(args[0]);
        return true;
    });
    patch(mod, game.HubGoals, "getCurrentGoalDelivered", function () { return progress(this.root).currentGoal.delivered });
    patch(mod, game.Blueprint, "getCost", function () { return 0 });
    patch(mod, game.Blueprint, "canAfford", function () { return true });
    // 原版建筑继续使用自己的解锁条件，再叠加本模组教学阶段；变体单独过滤。
    const nativeIds = new Set(BUILDINGS.filter(entry => entry.kind === "native").map(entry => entry.metaId));
    for (const id of nativeIds) {
        const meta = game.gMetaBuildingRegistry.findById(id);
        patch(mod, meta.constructor, "getIsUnlocked", function (original, args) {
            return original(...args) && BUILDINGS.some(entry => entry.metaId === id && isBuildingUnlocked(args[0], entry.id));
        });
        patch(mod, meta.constructor, "getAvailableVariants", function (original, args) {
            if (id === "miner") return ["chainable"];
            return original(...args).filter((variant: string) => {
                const entry = catalogEntry(id, variant);
                return !!entry && isBuildingUnlocked(args[0], entry.id);
            });
        });
    }
    mod.signals.gameInitialized.add((root: Engine) => root.signals.prePlacementCheck.add((entity: Engine) => {
        const component = entity.components.StaticMapEntity;
        const entry = catalogEntry(component.getMetaBuilding().getId(), component.getVariant());
        if (entry && !isBuildingUnlocked(root, entry.id)) return game.STOP_PROPAGATION;
    }));
    const excluded = [game.MetaCutterBuilding, game.MetaRotaterBuilding, game.MetaStackerBuilding, game.MetaPainterBuilding, game.MetaVirtualProcessorBuilding, game.MetaAnalyzerBuilding, game.MetaMixerBuilding];
    for (const meta of excluded) patch(mod, meta, "getIsUnlocked", function () { return false });
    mod.signals.hudElementInitialized.add((part: Engine) => {
        if (part.constructor.name === "HUDBuildingsToolbar" || part.constructor.name === "HUDWiresToolbar") {
            part.primaryBuildings = part.primaryBuildings.filter((meta: Engine) => !excluded.includes(meta));
            part.secondaryBuildings = part.secondaryBuildings.filter((meta: Engine) => !excluded.includes(meta));
        }
    });
}
