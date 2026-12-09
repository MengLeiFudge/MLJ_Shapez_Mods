using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Core.Coordinates;
using Game.Core.Rails;
using Game.Core.Simulation;
using Game.Core.Trains;
using HarmonyLib;
using Unity.Collections;

namespace Shapez2Performance;

internal static class TrainIslandEditIndex
{
    internal const string DisableArgument = "--mlj-perf-original-train-island-edit-index";

    private static ConditionalWeakTable<TrainsSimulation, ChunkTrainIndex>? _indices;
    private static Action<TrainsSimulation, TrainId> _destroyTrain = null!;
    private static Func<TrainsNavigationSimulator, TrainId, NativeArray<WagonNavigationData>.ReadOnly> _wagonsData = null!;

    internal static void Install(PatchBatch batch)
    {
        Type sim = typeof(TrainsSimulation);
        Type nav = typeof(TrainsNavigationSimulator);
        Type patch = typeof(TrainIslandEditIndex);

        MethodInfo removeAt = PatchGuard.RequireMethod(sim, "RemoveTrainsAt",
            new[] { typeof(GlobalChunkCoordinate) }, typeof(void));
        MethodInfo destroy = PatchGuard.RequireMethod(sim, "DestroyTrain",
            new[] { typeof(TrainId) }, typeof(void));
        MethodInfo update = PatchGuard.RequireMethod(sim, "Update",
            new[] { typeof(float) }, typeof(void));
        MethodInfo create = PatchGuard.RequireMethod(sim, "CreateTrain",
            new[] { typeof(WagonNavigationData), typeof(TrainMovementRequest), typeof(RailColor), typeof(IReadOnlyList<TrainWagonCargoTypeId>), typeof(WagonStateId) },
            typeof(TrainId));
        MethodInfo restore = PatchGuard.RequireMethod(sim, nameof(TrainsSimulation.RestoreTrainFromState),
            new[] { typeof(TrainState), typeof(TrainId).MakeByRefType() }, typeof(bool));
        MethodInfo clear = PatchGuard.RequireMethod(sim, nameof(TrainsSimulation.ClearContent), Type.EmptyTypes, typeof(void));
        MethodInfo dispose = PatchGuard.RequireMethod(sim, nameof(TrainsSimulation.Dispose), Type.EmptyTypes, typeof(void));
        MethodInfo wagons = PatchGuard.RequireMethod(nav, "WagonsNavigationData",
            new[] { typeof(TrainId) }, typeof(NativeArray<WagonNavigationData>.ReadOnly));

        PatchGuard.RequireField(sim, "TrainsIds", typeof(NativeHashSet<TrainId>));
        PatchGuard.RequireBody(removeAt, "TrainsIds", "WagonsNavigationData", "DestroyTrain");
        PatchGuard.RequireBody(destroy, "TrainsIds", "DeleteTrain");
        PatchGuard.RequireBody(update, "SimulateTrainProducers", "Simulate");
        PatchGuard.RequireBody(create, "TrainsIds", "AddTrain");
        PatchGuard.RequireBody(restore, "TrainsIds", "RestoreTrainNavigationFromState");
        PatchGuard.RequireBody(clear, "TrainsIds", "DestroyTrain");
        PatchGuard.RequireBody(dispose, "TrainsIds", "Dispose");
        PatchGuard.RequireBody(wagons, "Trains", "AsReadOnly");

        _destroyTrain = AccessTools.MethodDelegate<Action<TrainsSimulation, TrainId>>(destroy);
        _wagonsData = AccessTools.MethodDelegate<Func<TrainsNavigationSimulator, TrainId, NativeArray<WagonNavigationData>.ReadOnly>>(wagons);

        var invalidate = new HarmonyMethod(patch, nameof(Invalidate));
        var release = new HarmonyMethod(patch, nameof(Release));
        batch.Patch(removeAt, prefix: new HarmonyMethod(patch, nameof(RemoveTrainsFast)));
        batch.Patch(update, prefix: invalidate);
        batch.Patch(create, postfix: invalidate);
        batch.Patch(destroy, postfix: invalidate);
        batch.Patch(restore, postfix: invalidate);
        batch.Patch(clear, prefix: release);
        batch.Patch(dispose, prefix: release);

        batch.OnCommit(() => _indices = new(), () => _indices = null);
    }

    private static void Invalidate(TrainsSimulation __instance)
    {
        if (_indices != null && _indices.TryGetValue(__instance, out var index))
            index.Dirty = true;
    }

    private static void Release(TrainsSimulation __instance) => _indices?.Remove(__instance);

    private static bool RemoveTrainsFast(TrainsSimulation __instance, GlobalChunkCoordinate __0,
        NativeHashSet<TrainId> ___TrainsIds)
    {
        if (_indices == null)
            return true;
        if (___TrainsIds.Count == 0)
            return false;

        ChunkTrainIndex index = _indices.GetValue(__instance, static _ => new ChunkTrainIndex());
        if (index.Dirty)
            index.Rebuild(__instance.TrainsNavigationSimulator, ___TrainsIds);

        if (!index.ByChunk.TryGetValue(__0, out var trains) || trains.Count == 0)
            return false;

        // 拷贝待删列表，避免 DestroyTrain 触发失效时修改遍历集合。
        TrainId[] toDelete = trains.ToArray();
        for (int i = 0; i < toDelete.Length; i++)
        {
            if (___TrainsIds.Contains(toDelete[i]))
                _destroyTrain(__instance, toDelete[i]);
        }
        return false;
    }

    private sealed class ChunkTrainIndex
    {
        internal bool Dirty = true;
        internal readonly Dictionary<GlobalChunkCoordinate, List<TrainId>> ByChunk = new();

        internal void Rebuild(TrainsNavigationSimulator nav, NativeHashSet<TrainId> trainIds)
        {
            ByChunk.Clear();
            foreach (TrainId trainId in trainIds)
            {
                var wagons = _wagonsData(nav, trainId);
                for (int i = 0; i < wagons.Length; i++)
                {
                    WagonNavigationData w = wagons[i];
                    Add(w.Incoming.Position, trainId);
                    if (!w.Outgoing.Position.Equals(w.Incoming.Position))
                        Add(w.Outgoing.Position, trainId);
                }
            }
            Dirty = false;
        }

        private void Add(GlobalChunkCoordinate coord, TrainId id)
        {
            if (!ByChunk.TryGetValue(coord, out var list))
            {
                list = new List<TrainId>(2);
                ByChunk.Add(coord, list);
            }
            else if (list.Contains(id))
            {
                return;
            }
            list.Add(id);
        }
    }
}
