using System;
using System.Reflection;
using Game.Core.BunchEditing;
using Game.Interaction.EntitiesPlacement;
using HarmonyLib;

namespace Shapez2Performance;

internal static class LazyPredictionBatches
{
    internal const string DisableArgument = "--mlj-perf-original-lazy-prediction-batches";
    private const int MinimumEntitiesForBatch = 8;

    internal static void Install(PatchBatch batch)
    {
        Type layout = typeof(LazyEventMapLayout);
        MethodInfo process = PatchGuard.RequireMethod(layout, "ProcessAdditionsAndDeletions",
            new[] { typeof(int) }, typeof(void));
        PatchGuard.RequireField(layout, "RunnerMap", typeof(MapLayout));
        PatchGuard.RequireBody(process, "TryProcessAllChanges", "IslandsToRemove", "BuildingsToRemove", "IslandsToAdd", "BuildingsToAdd");

        batch.Patch(process,
            prefix: new HarmonyMethod(typeof(LazyPredictionBatches), nameof(BeginBatch)),
            finalizer: new HarmonyMethod(typeof(LazyPredictionBatches), nameof(EndBatch)));
    }

    private static void BeginBatch(LazyEventMapLayout __instance, MapLayout ___RunnerMap, out BunchEditScope __state)
    {
        if (___RunnerMap != null && __instance.EntitiesToProcess() >= MinimumEntitiesForBatch)
            __state = ___RunnerMap.StartBunchEdit();
        else
            __state = BunchEditScope.Invalid;
    }

    private static void EndBatch(BunchEditScope __state)
    {
        if (__state != BunchEditScope.Invalid)
            __state.Dispose();
    }
}
