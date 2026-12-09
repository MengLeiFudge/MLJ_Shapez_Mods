using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Core.Trains;
using HarmonyLib;
using Unity.Collections;

namespace Shapez2Performance;

internal static class TrainWagonIndex
{
    internal const string DisableArgument = "--mlj-perf-original-train-wagon-index";

    private static ConditionalWeakTable<TrainsSimulation, Dictionary<TrainId, TrainWagonId[]>>? _cache;
    private static Func<TrainsSimulation, TrainId, TrainWagonId[]?>? _buildWagons;

    internal static void Install(PatchBatch batch)
    {
        Type sim = typeof(TrainsSimulation);
        Type patch = typeof(TrainWagonIndex);
        Type locatorType = PatchGuard.RequireType("Game.Core.Trains.TrainWagonLocator, Game.Content");
        FieldInfo wagonIdField = PatchGuard.RequireField(locatorType, "WagonId", typeof(TrainWagonId));
        FieldInfo wagonIdxField = PatchGuard.RequireField(locatorType, "WagonIndexInTrain", typeof(int));
        Type mapType = typeof(NativeParallelMultiHashMap<,>).MakeGenericType(typeof(TrainId), locatorType);
        FieldInfo mapField = PatchGuard.RequireField(sim, "TrainWagonMap", mapType);

        MethodInfo find = PatchGuard.RequireMethod(sim, nameof(TrainsSimulation.FindTrainWagonByIndex_Slow),
            new[] { typeof(TrainId), typeof(int) }, typeof(TrainWagonId));
        MethodInfo destroy = PatchGuard.RequireMethod(sim, "DestroyTrain", new[] { typeof(TrainId) }, typeof(void));
        MethodInfo clear = PatchGuard.RequireMethod(sim, nameof(TrainsSimulation.ClearContent), Type.EmptyTypes, typeof(void));
        MethodInfo dispose = PatchGuard.RequireMethod(sim, nameof(TrainsSimulation.Dispose), Type.EmptyTypes, typeof(void));

        PatchGuard.RequireBody(find, "TrainWagonMap", "GetValuesForKey", "WagonIndexInTrain", "WagonId");
        PatchGuard.RequireBody(destroy, "TrainWagonMap", "Remove");
        PatchGuard.RequireBody(clear, "TrainWagonMap", "Clear");
        PatchGuard.RequireBody(dispose, "TrainWagonMap", "Dispose");

        Type helper = typeof(TypedBuilder<>).MakeGenericType(locatorType);
        var builder = (Func<TrainsSimulation, TrainId, TrainWagonId[]?>)helper
            .GetMethod("Bind", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { mapField, wagonIdField, wagonIdxField })!;

        batch.Patch(find, prefix: new HarmonyMethod(patch, nameof(FindFast)));
        batch.Patch(destroy, postfix: new HarmonyMethod(patch, nameof(RemoveTrain)));
        var release = new HarmonyMethod(patch, nameof(ReleaseWorld));
        batch.Patch(clear, prefix: release);
        batch.Patch(dispose, prefix: release);

        batch.OnCommit(() =>
        {
            _buildWagons = builder;
            _cache = new();
        }, () =>
        {
            _cache = null;
            _buildWagons = null;
        });
    }

    private static void RemoveTrain(TrainsSimulation __instance, TrainId __0)
    {
        if (_cache != null && _cache.TryGetValue(__instance, out var map))
            map.Remove(__0);
    }

    private static void ReleaseWorld(TrainsSimulation __instance) => _cache?.Remove(__instance);

    private static bool FindFast(TrainsSimulation __instance, TrainId __0, int __1, ref TrainWagonId __result)
    {
        var cache = _cache;
        var build = _buildWagons;
        if (cache == null || build == null || __1 < 0)
            return true;

        var map = cache.GetValue(__instance, static _ => new Dictionary<TrainId, TrainWagonId[]>());
        if (!map.TryGetValue(__0, out var wagons))
        {
            wagons = build(__instance, __0);
            if (wagons == null)
                return true;
            map[__0] = wagons;
        }

        if ((uint)__1 >= (uint)wagons.Length)
            return true;
        TrainWagonId id = wagons[__1];
        if (id == TrainWagonId.Invalid)
            return true;

        __result = id;
        return false;
    }

    private static class TypedBuilder<TLocator> where TLocator : unmanaged
    {
        private static AccessTools.FieldRef<TrainsSimulation, NativeParallelMultiHashMap<TrainId, TLocator>> _map = null!;
        private static FieldInfo _wagonId = null!;
        private static FieldInfo _wagonIdx = null!;

        internal static Func<TrainsSimulation, TrainId, TrainWagonId[]?> Bind(FieldInfo mapField, FieldInfo wagonId, FieldInfo wagonIdx)
        {
            _map = AccessTools.FieldRefAccess<TrainsSimulation, NativeParallelMultiHashMap<TrainId, TLocator>>(mapField);
            _wagonId = wagonId;
            _wagonIdx = wagonIdx;
            return Build;
        }

        private static TrainWagonId[]? Build(TrainsSimulation sim, TrainId trainId)
        {
            var map = _map(sim);
            int maxIndex = -1;
            foreach (TLocator loc in map.GetValuesForKey(trainId))
            {
                int idx = (int)_wagonIdx.GetValue(loc);
                if (idx > maxIndex)
                    maxIndex = idx;
            }
            if (maxIndex < 0)
                return null;

            var wagons = new TrainWagonId[maxIndex + 1];
            for (int i = 0; i < wagons.Length; i++)
                wagons[i] = TrainWagonId.Invalid;
            foreach (TLocator loc in map.GetValuesForKey(trainId))
            {
                int idx = (int)_wagonIdx.GetValue(loc);
                if (idx >= 0)
                    wagons[idx] = (TrainWagonId)_wagonId.GetValue(loc);
            }
            return wagons;
        }
    }
}
