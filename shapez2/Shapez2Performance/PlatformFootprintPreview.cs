using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Core.Blueprint;
using Game.Core.Blueprints;
using Game.Core.Coordinates;
using Game.Core.Mode;
using Game.Interaction.EntitiesPlacement;
using Game.Interaction.EntitiesPlacement.BlueprintPlacement;
using Game.Placement.Data;
using Game.Placement.Processing;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PlatformFootprintPreview
{
    internal const string Argument = "--mlj-perf-platform-preview";
    private const int MinimumBuildings = 10000;
    internal static bool Enabled { get; private set; }
    [ThreadStatic] private static bool _footprintsOnly;
    [ThreadStatic] private static EntityPlacementRunner? _confirmedRunner;
    private static readonly ConditionalWeakTable<PlacementAllowability[], BuildingCount> CachedCounts = new();

    internal static void Install(Harmony harmony)
    {
        Type starter = typeof(GameSessionOrchestrator).Assembly.GetType("BlueprintStarter")
            ?? throw new TypeLoadException("BlueprintStarter");
        MethodInfo create = AccessTools.DeclaredMethod(starter, "CreateBlueprintPlacer", new[] { typeof(IAnnotatedBlueprint) })
            ?? throw new MissingMethodException(starter.FullName, "CreateBlueprintPlacer");
        Type processor = typeof(IslandBlueprintProcessor);
        MethodInfo build = processor.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(method => method.Name == "AddIslandBlueprintToPlacementData" && method.GetParameters().Length == 10);
        harmony.Patch(build, transpiler: new HarmonyMethod(typeof(PlatformFootprintPreview), nameof(DelayBuildings)));
        harmony.Patch(AccessTools.DeclaredMethod(processor, nameof(IslandBlueprintProcessor.Process)),
            prefix: new HarmonyMethod(typeof(PlatformFootprintPreview), nameof(Begin)),
            finalizer: new HarmonyMethod(typeof(PlatformFootprintPreview), nameof(End)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(BlueprintCostPlacementProcessor), nameof(BlueprintCostPlacementProcessor.Process)),
            prefix: new HarmonyMethod(typeof(PlatformFootprintPreview), nameof(UseCachedCost)));
        harmony.Patch(create, postfix: new HarmonyMethod(typeof(PlatformFootprintPreview), nameof(DelayReplacementRules)));
        Type runner = typeof(EntityPlacementRunner);
        harmony.Patch(AccessTools.DeclaredMethod(runner, "ExecutePlacementAction"),
            postfix: new HarmonyMethod(typeof(PlatformFootprintPreview), nameof(MarkScheduledPlacement)));
        harmony.Patch(AccessTools.DeclaredMethod(runner, "ModifyLayoutWithPlacementData"),
            prefix: new HarmonyMethod(typeof(PlatformFootprintPreview), nameof(SkipCommittedPreview)));
        harmony.Patch(AccessTools.DeclaredMethod(runner, nameof(EntityPlacementRunner.Update)),
            finalizer: new HarmonyMethod(typeof(PlatformFootprintPreview), nameof(ClearScheduledPlacement)));
        Enabled = true;
    }

    private static void MarkScheduledPlacement(EntityPlacementRunner __instance, IPlayerAction? __result,
        PlayerActionManager ___PlayerActions, IPlacementData ___CurrentPlacementData)
    {
        if (__result is ActionModifyIsland { Data.Delete.Count: 0 } &&
            ___CurrentPlacementData is IFlatPlacementData data && data.Buildings.Count >= MinimumBuildings &&
            ___PlayerActions.IsActionScheduled(__result))
            _confirmedRunner = __instance;
    }

    private static bool SkipCommittedPreview(EntityPlacementRunner __instance) => !ReferenceEquals(_confirmedRunner, __instance);

    private static void ClearScheduledPlacement(EntityPlacementRunner __instance)
    {
        if (ReferenceEquals(_confirmedRunner, __instance))
            _confirmedRunner = null;
    }

    private static bool IsPreview(PlacementInputHolder input) =>
        input.TryAs<BlueprintPlacementInput<GlobalChunkCoordinate>>(out var blueprintInput) &&
        !blueprintInput.Confirmed && !blueprintInput.UseForce && blueprintInput.StartPosition.Equals(blueprintInput.EndPosition);

    private static void Begin(PlacementInputHolder __1, AnnotatedIslandBlueprint ___Blueprint, out bool __state)
    {
        __state = _footprintsOnly;
        _footprintsOnly = ___Blueprint.IslandBlueprint.BuildingCount >= MinimumBuildings && IsPreview(__1);
    }

    private static void End(bool __state) => _footprintsOnly = __state;

    private static IEnumerable<CodeInstruction> DelayBuildings(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        FieldInfo buildings = AccessTools.DeclaredField(typeof(IslandBlueprint.Entry), nameof(IslandBlueprint.Entry.BuildingBlueprint));
        int index = body.FindIndex(op => op.LoadsField(buildings));
        if (index < 0 || body.Count(op => op.LoadsField(buildings)) != 2 ||
            (body[index + 1].opcode != OpCodes.Brfalse && body[index + 1].opcode != OpCodes.Brfalse_S))
            throw new InvalidOperationException("找不到平台预览展开建筑的分支。");
        body.Insert(index + 1, new CodeInstruction(OpCodes.Call,
            AccessTools.DeclaredMethod(typeof(PlatformFootprintPreview), nameof(IncludeBuildings))));
        return body;
    }

    private static bool IncludeBuildings(BuildingBlueprint? buildings) => buildings != null && !_footprintsOnly;

    private static bool UseCachedCost(IPlacementData __0, PlacementInputHolder __1, DifficultyGameParameters ___GameDifficulty,
        BlueprintCurrencyManager ___BlueprintCurrencyManager)
    {
        if (!IsPreview(__1) || !__0.AdditionalData.TryGetUniqueDataAttached<ICachedBuildingBlueprintData<PlacementAllowability>>(
            MultipleAdditionalDataOutcome.ReturnFirst, out var cached) || cached.Data.Length < MinimumBuildings)
            return true;

        int count = CachedCounts.GetValue(cached.Data, static values => new BuildingCount(values)).Value;
        __0.CostBlueprintPoints = true;
        __0.BlueprintCost = BuildingBlueprintCostExtensions.ComputeCost(count, ___GameDifficulty);
        __0.CanAffordBlueprintCost = ___BlueprintCurrencyManager.BlueprintCurrency >= __0.BlueprintCost;
        return false;
    }

    private static void DelayReplacementRules(IAnnotatedBlueprint __0, IEntityPlacer __result)
    {
        if (__0 is AnnotatedIslandBlueprint blueprint && blueprint.IslandBlueprint.BuildingCount >= MinimumBuildings &&
            __result is ModularEntityPlacer<FlatPlacementData> placer &&
            placer.PlacementProcessors.FirstOrDefault(processor => processor is IReplacementRulesProcessor) is { } replacement)
            placer.ReplaceProcessor<IReplacementRulesProcessor>(new ReplacementOnConfirm(replacement));
    }

    private sealed class ReplacementOnConfirm : IPlacementProcessor, IReplacementRulesProcessor
    {
        private readonly IPlacementProcessor _replacement;

        internal ReplacementOnConfirm(IPlacementProcessor replacement) => _replacement = replacement;

        public void Process(IPlacementData placementData, PlacementInputHolder placementInput, IMapModel realMap,
            IReadOnlyMapLayoutModel virtualMap, IPlacementErrors placementErrors)
        {
            if (!IsPreview(placementInput))
                _replacement.Process(placementData, placementInput, realMap, virtualMap, placementErrors);
        }
    }

    private sealed class BuildingCount
    {
        internal readonly int Value;

        internal BuildingCount(PlacementAllowability[] values)
        {
            foreach (PlacementAllowability allowable in values)
            {
                if (allowable.WillBePlaced())
                    Value++;
            }
        }
    }
}
