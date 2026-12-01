using System;
using System.Reflection;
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

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(LargeBlueprintPreview);
        Type starter = PatchGuard.RequireType("BlueprintStarter, Game.Orchestration");
        MethodInfo start = PatchGuard.RequireMethod(starter, nameof(IBlueprintStarter.StartBlueprintPlacement),
            new[] { typeof(IAnnotatedBlueprint), typeof(GridRotation?) }, typeof(void));
        PatchGuard.RequireBody(start, "CreateBlueprintPlacer", "StartPlacement");
        MethodInfo stage = PatchGuard.RequireMethod(typeof(EntityPlacementRunner), "ModifyLayoutWithPlacementData",
            new[] { typeof(IPlacementData) }, typeof(void));
        PatchGuard.RequireBody(stage, "ComputeBuildingsToModify", "ComputeIslandsToModify");
        MethodInfo stop = PatchGuard.RequireMethod(typeof(EntityPlacementRunner), nameof(EntityPlacementRunner.StopPlacement),
            new[] { typeof(IEntityPlacer) }, typeof(void));
        PatchGuard.RequireBody(stop, "EndPlacement", "OnEndPlacement");
        batch.Patch(stage, prefix: new HarmonyMethod(patch, nameof(StagePrediction)));
        batch.Patch(stop, postfix: new HarmonyMethod(patch, nameof(ClearPlacer)));
        batch.Patch(start, postfix: new HarmonyMethod(patch, nameof(ObserveBlueprint)));
    }

    private static void ObserveBlueprint(IAnnotatedBlueprint __0, IEntityPlacementRunner ___PlacementRunner)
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
