using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using Game.Core.Coordinates;
using Game.Placement.Data;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PlacementRotation
{
    internal const string DisableArgument = "--mlj-perf-original-placement-rotation";

    internal static void Install(Harmony harmony)
    {
        var runner = typeof(EntityPlacementRunner);
        var patch = typeof(PlacementRotation);
        harmony.Patch(AccessTools.DeclaredMethod(runner, nameof(EntityPlacementRunner.StartPlacement),
            new[] { typeof(IEntityPlacer), typeof(bool), typeof(GridRotation) }),
            transpiler: new HarmonyMethod(patch, nameof(KeepExplicitRotation)));
        harmony.Patch(AccessTools.DeclaredMethod(runner, nameof(EntityPlacementRunner.StartPlacement),
            new[] { typeof(IEntityPlacer) }), prefix: new HarmonyMethod(patch, nameof(StopBeforeReadingPreferences)));
        harmony.Patch(AccessTools.DeclaredMethod(runner, "SavePreferencesAfterPlacementStops"),
            prefix: new HarmonyMethod(patch, nameof(SaveWithoutPlacement)));
    }

    private static void StopBeforeReadingPreferences(EntityPlacementRunner __instance, IEntityPlacer? ___CurrentPlacer)
    {
        if (___CurrentPlacer != null)
            __instance.StopPlacement(___CurrentPlacer);
    }

    private static IEnumerable<CodeInstruction> KeepExplicitRotation(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var preferred = AccessTools.DeclaredMethod(typeof(EntityPlacementRunner), "GetPreferredRotationForPlacer");
        var stop = AccessTools.DeclaredMethod(typeof(EntityPlacementRunner), nameof(EntityPlacementRunner.StopPlacement));
        int call = body.FindIndex(op => op.Calls(preferred));
        if (call < 3 || call + 1 >= body.Count || body.Count(op => op.Calls(preferred)) != 1 ||
            !body[call - 3].Calls(stop) || !body[call - 2].IsLdarg(0) || !body[call - 1].IsLdarg(1) ||
            !body[call + 1].IsStarg(3) || body.Skip(call - 2).Take(4).Any(op => op.labels.Count != 0 || op.blocks.Count != 0))
            throw new InvalidOperationException("找不到显式放置朝向被覆盖的位置。");

        body.RemoveRange(call - 2, 4);
        return body;
    }

    private static bool SaveWithoutPlacement(IEntityPlacer __0, PlacementInputHolder __1, IPlacementData ___CurrentPlacementData,
        HashSet<IEntityPlacer> ___FlippingPreferencePerPlacer, ref GridRotation ___PreferredBuildingRotation,
        ref GridRotation ___PreferredIslandRotation)
    {
        bool blueprint = __0.PlacerData is PlacerDataBasedOnBlueprint;
        EntityType type = __0.PlacerData.Type;
        if (!blueprint && (type switch
            {
                EntityType.Building => ___CurrentPlacementData.BuildingsCount != 0,
                EntityType.Island => ___CurrentPlacementData.IslandsCount != 0,
                _ => true,
            }))
            return true;

        if (__1.TryAs<IFlippablePlacementInput>(out var flip))
        {
            if (flip.IsFlipped)
                ___FlippingPreferencePerPlacer.Add(__0);
            else
                ___FlippingPreferencePerPlacer.Remove(__0);
        }

        if (!blueprint && __1.TryAs<IPreferredPlacementRotationModifier>(out var rotation))
        {
            if (type == EntityType.Building)
                ___PreferredBuildingRotation = rotation.PreferredRotation;
            else
                ___PreferredIslandRotation = rotation.PreferredRotation;
        }
        return false;
    }
}
