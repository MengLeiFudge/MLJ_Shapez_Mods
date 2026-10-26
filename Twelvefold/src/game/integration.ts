import { RAW_SHAPES } from "../domain/shape.ts";
import { PAIR_REQUIRED } from "../domain/orders.ts";
import { campaign } from "../domain/campaign.ts";
import { BUILDINGS, catalogEntry } from "./catalog.ts";
import { game, patch, type Engine } from "./api.ts";
import { progress, refreshGoal, upgradeMultiplier } from "./state.ts";
import { REPLACED_BUILDINGS } from "./save-cleanup.ts";
import { text } from "../i18n/index.ts";
import { fromDefinition } from "./shapes.ts";
import { BASE_BELT_SPEED } from "./machine-system.ts";
import { PairedGoalsHUD, CSS } from "./hud.ts";
export function installIntegration(mod: Engine): void {
    mod.modInterface.registerCss(CSS);
    patch(mod, game.RegularGameMode, "getLevelDefinitions", function () {
        return [...campaign().map(stage => ({ shape: stage.goals[0]!.shape.key, required: stage.goals[0]!.required, reward: game.enumHubGoalRewards.no_reward, throughputOnly: false })),
            { shape: RAW_SHAPES[0].key, required: PAIR_REQUIRED, reward: game.enumHubGoalRewards.no_reward, throughputOnly: false }];
    });
    patch(mod, game.RegularGameMode, "getUpgrades", function (original, args) {
        // HubGoals 构造时调用，比 HUD 初始化早；保留原版商店和目标卡片。
        this.additionalHudParts.pinnedShapes = PairedGoalsHUD;
        for (const part of ["tutorialHints", "interactiveTutorial", "tutorialVideoOffer", "unlockNotification"]) delete this.additionalHudParts[part];
        return original(...args);
    });
    patch(mod, game.RegularGameMode, "hasAchievements", function () { return false });
    patch(mod, game.MetaHubBuilding, "setupEntityComponents", function (original, args) {
        original(...args);
        // 创建时移除目标信号口；旧档反序列化会跳过已不存在的组件。
        args[0].removeComponent(game.WiredPinsComponent);
    });
    // 原版 HubSystem.update 只写中心目标信号，移除端口后无需更新。
    patch(mod, game.HubSystem, "update", function () {});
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
        const category = [types.balancer, types.reader].includes(type) ? "belt"
            : [types.mixer, types.painter, types.painterDouble, types.painterQuad].includes(type) ? "painting" : "processing";
        return BASE_BELT_SPEED * upgradeMultiplier(this.root, category);
    });
    patch(mod, game.HubGoals, "handleDefinitionDelivered", function (_original, args) {
        const shape = fromDefinition(args[0]), state = progress(this.root);
        if (shape ? !state.canDeliver(shape) : args[0].layers[0]?.length !== 4) return false;
        const level = state.level;
        // 升级库存按原版短码累计；双目标数量独立，购买升级不会扣除关卡进度。
        const key = args[0].getHash();
        this.storedShapes[key] = (this.storedShapes[key] || 0) + 1;
        if (shape) state.deliver(shape);
        if (level !== state.level) {
            refreshGoal(this.root);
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
            return original(...args) && BUILDINGS.some(entry => entry.metaId === id && progress(args[0]).isBuildingUnlocked(entry.id));
        });
        patch(mod, meta.constructor, "getAvailableVariants", function (original, args) {
            return original(...args).filter((variant: string) => {
                const entry = catalogEntry(id, variant);
                return !entry || progress(args[0]).isBuildingUnlocked(entry.id);
            });
        });
    }
    mod.signals.gameInitialized.add((root: Engine) => root.signals.prePlacementCheck.add((entity: Engine) => {
        const component = entity.components.StaticMapEntity;
        const entry = catalogEntry(component.getMetaBuilding().getId(), component.getVariant());
        if (entry && !progress(root).isBuildingUnlocked(entry.id)) return game.STOP_PROPAGATION;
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
