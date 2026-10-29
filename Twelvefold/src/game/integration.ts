import { Shape, RAW_SHAPES } from "../domain/shape.ts";
import { TARGET_REQUIRED } from "../domain/orders.ts";
import { researchUpgrades, researchSpeed, completedResearch, RESEARCH_SPEEDS, RESEARCH_CATEGORIES, RESEARCH_TIERS } from "../domain/research.ts";
import { campaign } from "../domain/campaign.ts";
import { BUILDINGS, BUILDING_BY_ID, catalogEntry } from "./catalog.ts";
import { game, patch, type Engine } from "./api.ts";
import { progress, refreshGoal, upgradeMultiplier } from "./state.ts";
import { REPLACED_BUILDINGS } from "./save-cleanup.ts";
import { text, buildingName } from "../i18n/index.ts";
import { fromDefinition } from "./shapes.ts";
import { BASE_BELT_SPEED } from "./machine-system.ts";
import { WorkshopGoalsHUD, CSS } from "./hud.ts";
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
        for (const category of RESEARCH_CATEGORIES) if (Number.isSafeInteger(levels[category])) levels[category] = Math.min(levels[category], RESEARCH_TIERS);
        for (const [key, count] of Object.entries(data.storedShapes as Record<string, number>)) {
            const normalized = storedKey(key); stored[normalized] = (stored[normalized] ?? 0) + count;
        }
        return original({ ...data, upgradeLevels: levels, storedShapes: stored }, args[1]);
    });
    patch(mod, game.HUDShop, "rerenderFull", function (original, args) {
        const goals = this.root.hubGoals;
        for (const category of RESEARCH_CATEGORIES) goals.upgradeLevels[category] = Math.min(goals.upgradeLevels[category] ?? 0, RESEARCH_TIERS);
        const result = original(...args), state = progress(this.root);
        const rate = researchSpeed(goals.upgradeLevels), next = RESEARCH_SPEEDS[Math.min(12, completedResearch(goals.upgradeLevels) + 1)]!;
        for (const category of RESEARCH_CATEGORIES) {
            const entry = this.upgradeToElements[category], tier = researchUpgrades()[category]![goals.upgradeLevels[category]];
            if (!entry) continue;
            const speed = text(this.root, tier ? "research.speed" : "research.finished").replace("<current>", String(rate)).replace("<next>", String(next));
            if (!tier) { entry.elemDescription.textContent = speed; continue }
            const names = tier.unlocks.map(id => id === "minerChain" ? text(this.root, "research.chainMiner") : buildingName(this.root, BUILDING_BY_ID.get(id)!));
            const prerequisite = tier.milestone < campaign().length ? text(this.root, `campaign.${campaign()[tier.milestone]!.id}.name`) : text(this.root, "campaign.freeplay");
            entry.elemDescription.textContent = `${speed}\n${text(this.root, "research.unlocks").replace("<tools>", names.join(" / "))}${state.campaignIndex < tier.milestone ? `\n${text(this.root, "research.requires").replace("<stage>", prerequisite)}` : ""}`;
        }
        return result;
    });
    patch(mod, game.HubGoals, "canUnlockUpgrade", function (original, args) {
        const category = args[0], tier = researchUpgrades()[category]?.[this.getUpgradeLevel(category)];
        return !!tier && progress(this.root).campaignIndex >= tier.milestone && original(...args);
    });
    patch(mod, game.BufferMaintainer, "getForKey", function (original, args) {
        const options = args[0];
        return options.key === "hub" ? original({ ...options, subKey: `${options.subKey}/${progress(this.root).target.key}/${progress(this.root).goals[0]!.required}` }) : original(...args);
    });
    patch(mod, game.RegularGameMode, "getLevelDefinitions", function () {
        return [...campaign().map(stage => ({ shape: stage.goals[0]!.shape.key, required: stage.goals[0]!.required, reward: game.enumHubGoalRewards.no_reward, throughputOnly: false })),
            { shape: RAW_SHAPES[0].key, required: TARGET_REQUIRED, reward: game.enumHubGoalRewards.no_reward, throughputOnly: false }];
    });
    patch(mod, game.RegularGameMode, "getUpgrades", function () {
        // HubGoals 构造时调用，比 HUD 初始化早；保留原版商店和目标卡片。
        this.additionalHudParts.pinnedShapes = WorkshopGoalsHUD;
        for (const part of ["tutorialHints", "interactiveTutorial", "tutorialVideoOffer", "unlockNotification"]) delete this.additionalHudParts[part];
        return researchUpgrades();
    });
    patch(mod, game.RegularGameMode, "hasAchievements", function () { return false });
    patch(mod, game.MetaHubBuilding, "setupEntityComponents", function (original, args) {
        original(...args);
        // 创建时移除目标信号口；旧档反序列化会跳过已不存在的组件。
        args[0].removeComponent(game.WiredPinsComponent);
    });
    // 原版 HubSystem.update 只写中心目标信号，移除端口后无需更新。
    patch(mod, game.HubSystem, "update", function () {});
    patch(mod, game.HubSystem, "redrawHubBaseTexture", function (original, args) {
        const context = args[1] as CanvasRenderingContext2D, fillText = context.fillText, state = progress(this.root);
        const stageLabel = text(this.root, state.freeplay ? "ui.level" : "ui.milestone");
        // 只改原版中心的编号与标题，内部关号仍用于引擎进度与存档。
        context.fillText = function (label, x, y, maxWidth) {
            const value = x === 27 && y === 32 ? String(state.freeplay ? state.order.id : state.campaignIndex + 1)
                : x === 27 && y === 22 ? stageLabel : label;
            if (maxWidth === undefined) fillText.call(this, value, x, y); else fillText.call(this, value, x, y, maxWidth);
        };
        try { return original(...args) } finally { context.fillText = fillText }
    });
    patch(mod, game.GameMode, "getBlueprintShapeKey", function () { return RAW_SHAPES[0].key });
    patch(mod, game.HubGoals, "computeNextGoal", function () {
        const state = progress(this.root);
        if (this.level !== state.level) state.selectLevel(this.level);
        refreshGoal(this.root, this);
    });
    patch(mod, game.HubGoals, "isFreePlay", function () { return progress(this.root).freeplay });
    patch(mod, game.HubGoals, "isRewardUnlocked", function () { return true });
    patch(mod, game.HubGoals, "getBeltBaseSpeed", function () { return BASE_BELT_SPEED * upgradeMultiplier(this.root, "belt") });
    patch(mod, game.HubGoals, "getUndergroundBeltBaseSpeed", function () { return this.getBeltBaseSpeed() });
    patch(mod, game.HubGoals, "getMinerBaseSpeed", function () { return BASE_BELT_SPEED / 4 * upgradeMultiplier(this.root, "mining") });
    patch(mod, game.HubGoals, "getProcessorBaseSpeed", function (_original, args) {
        const type = args[0], types = game.enumItemProcessorTypes;
        if ([types.hub, types.trash, types.goal].includes(type)) return 1e9;
        // 原版平衡器按两倍带速调度，避免两路错峰来料只能共用一条带的处理额度。
        if (type === types.balancer) return 2 * this.getBeltBaseSpeed();
        if (type === types.reader) return this.getBeltBaseSpeed();
        const category = [types.mixer, types.painter, types.painterDouble, types.painterQuad].includes(type) ? "painting" : "processing";
        return BASE_BELT_SPEED * upgradeMultiplier(this.root, category);
    });
    patch(mod, game.HubGoals, "handleDefinitionDelivered", function (_original, args) {
        const shape = fromDefinition(args[0]), state = progress(this.root);
        if (shape ? !state.canDeliver(shape) : args[0].layers[0]?.length !== 4) return false;
        const level = state.level, step = state.step;
        // 科研库存按旋转等价累计，消费不扣主线进度。
        const key = shape?.canonical ?? args[0].getHash();
        this.storedShapes[key] = (this.storedShapes[key] || 0) + 1;
        if (shape) state.deliver(shape);
        if (level !== state.level || step !== state.step) refreshGoal(this.root);
        if (level !== state.level) {
            this.root.hud.signals.notification.dispatch(text(this.root, state.freeplay ? "campaign.freeplay" : `campaign.${state.milestone!.id}.name`), game.enumNotificationType.info);
        }
        this.root.signals.shapeDelivered.dispatch(args[0]);
        return true;
    });
    patch(mod, game.HubGoals, "getCurrentGoalDelivered", function () { return progress(this.root).goals[0]!.delivered });
    patch(mod, game.Blueprint, "getCost", function () { return 0 });
    patch(mod, game.Blueprint, "canAfford", function () { return true });
    // 原版建筑继续使用自己的解锁条件，再叠加本模组教学阶段；变体单独过滤。
    const nativeIds = new Set(BUILDINGS.filter(entry => entry.kind === "native").map(entry => entry.metaId));
    for (const id of nativeIds) {
        const meta = game.gMetaBuildingRegistry.findById(id);
        patch(mod, meta.constructor, "getIsUnlocked", function (original, args) {
            return original(...args) && BUILDINGS.some(entry => entry.metaId === id && progress(args[0]).isBuildingUnlocked(entry.id, args[0].hubGoals.upgradeLevels));
        });
        patch(mod, meta.constructor, "getAvailableVariants", function (original, args) {
            if (id === "miner") return [progress(args[0]).isBuildingUnlocked("minerChain", args[0].hubGoals.upgradeLevels) ? "chainable" : "default"];
            return original(...args).filter((variant: string) => {
                const entry = catalogEntry(id, variant);
                return !entry || progress(args[0]).isBuildingUnlocked(entry.id, args[0].hubGoals.upgradeLevels);
            });
        });
    }
    mod.signals.gameInitialized.add((root: Engine) => root.signals.prePlacementCheck.add((entity: Engine) => {
        const component = entity.components.StaticMapEntity;
        const entry = catalogEntry(component.getMetaBuilding().getId(), component.getVariant());
        if (entry && !progress(root).isBuildingUnlocked(entry.id, root.hubGoals.upgradeLevels)) return game.STOP_PROPAGATION;
    }));
    const excluded = REPLACED_BUILDINGS;
    for (const meta of excluded) patch(mod, meta, "getIsUnlocked", function () { return false });
    mod.signals.hudElementInitialized.add((part: Engine) => {
        if (part.constructor.name === "HUDBuildingsToolbar" || part.constructor.name === "HUDWiresToolbar") {
            part.primaryBuildings = part.primaryBuildings.filter((meta: Engine) => !excluded.includes(meta));
            part.secondaryBuildings = part.secondaryBuildings.filter((meta: Engine) => !excluded.includes(meta));
        }
    });
}
