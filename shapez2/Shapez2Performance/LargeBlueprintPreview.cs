using System;
using System.Reflection;
using BepInEx.Logging;
using Game.Core.Blueprint;
using Game.Core.Coordinates;
using Game.Placement.Data;
using HarmonyLib;

namespace Shapez2Performance;

internal static class LargeBlueprintPreview
{
    internal const string Argument = "--mlj-perf-light-preview";
    private const int LargeBlueprintBuildingCount = 10000;
    private static IEntityPlacer? _largePlacer;

    internal static void Install(Harmony harmony, ManualLogSource log)
    {
        Type starter = typeof(GameSessionOrchestrator).Assembly.GetType("BlueprintStarter")
            ?? throw new TypeLoadException("BlueprintStarter");
        MethodInfo start = AccessTools.DeclaredMethod(starter, nameof(IBlueprintStarter.StartBlueprintPlacement),
            new[] { typeof(IAnnotatedBlueprint), typeof(GridRotation?) })
            ?? throw new MissingMethodException(starter.FullName, nameof(IBlueprintStarter.StartBlueprintPlacement));
        MethodInfo stage = AccessTools.DeclaredMethod(typeof(EntityPlacementRunner), "ModifyLayoutWithPlacementData",
            new[] { typeof(IPlacementData) }) ?? throw new MissingMethodException(nameof(EntityPlacementRunner), "ModifyLayoutWithPlacementData");
        MethodInfo stop = AccessTools.DeclaredMethod(typeof(EntityPlacementRunner), nameof(EntityPlacementRunner.StopPlacement),
            new[] { typeof(IEntityPlacer) }) ?? throw new MissingMethodException(nameof(EntityPlacementRunner), nameof(EntityPlacementRunner.StopPlacement));

        harmony.Patch(stage, prefix: new HarmonyMethod(typeof(LargeBlueprintPreview), nameof(StagePrediction)));
        harmony.Patch(stop, postfix: new HarmonyMethod(typeof(LargeBlueprintPreview), nameof(ClearPlacer)));
        harmony.Patch(start, postfix: new HarmonyMethod(typeof(LargeBlueprintPreview), nameof(ObserveBlueprint)));
        log.LogInfo($"[light preview] 已启用。平台蓝图达到 {LargeBlueprintBuildingCount} 座建筑时，预览期间暂停预测物品流动。");
    }

    private static void ObserveBlueprint(IAnnotatedBlueprint __0, EntityPlacementRunner ___PlacementRunner)
    {
        if (__0 is AnnotatedIslandBlueprint blueprint && blueprint.IslandBlueprint.BuildingCount >= LargeBlueprintBuildingCount &&
            ___PlacementRunner.TryGetCurrentPlacer(out IEntityPlacer placer))
            _largePlacer = placer;
    }

    private static bool StagePrediction(IEntityPlacer ___CurrentPlacer) =>
        _largePlacer == null || !ReferenceEquals(_largePlacer, ___CurrentPlacer);

    private static void ClearPlacer(IEntityPlacer __0)
    {
        if (ReferenceEquals(_largePlacer, __0))
            _largePlacer = null;
    }
}
