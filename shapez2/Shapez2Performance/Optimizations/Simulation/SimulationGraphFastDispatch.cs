using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using Core.Collections.Scoped;
using Core.Logging;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Map.Simulation.Clustering;
using Game.Core.Simulation;
using HarmonyLib;
using Unity.Core.Profiling;

namespace Shapez2Performance;

internal static class SimulationGraphFastDispatch
{
    internal const string DisableArgument = "--mlj-perf-original-graph-fast-dispatch";
    private const int LargeClusterThreshold = 64;
    private const int SmallClusterBatchSize = 32;

    private static AccessTools.FieldRef<SimulationGraph, HashSet<SimulationCluster>> _clusters = null!;
    private static AccessTools.FieldRef<SimulationGraph, Dictionary<GlobalChunkCoordinate, ScopedHashSet<SimulationCluster>>> _byChunk = null!;
    private static AccessTools.FieldRef<SimulationGraph, Stopwatch> _prematureWatch = null!;
    private static AccessTools.FieldRef<HashSet<SimulationCluster>, int> _setVersion = null!;
    private static AccessTools.FieldRef<SimulationCluster, List<SimulationNode>> _order = null!;
    private static AccessTools.FieldRef<List<SimulationNode>, int> _orderVersion = null!;
    private static AccessTools.FieldRef<SimulationCluster, bool> _validOrder = null!;
    private static AccessTools.FieldRef<SimulationCluster, bool> _validChunks = null!;
    private static Action<SimulationCluster, Ticks> _setDelta = null!;
    private static Func<SimulationCluster, int, string> _debugInfo = null!;
    private static Action<SimulationGraph, SimulationCluster> _prepareCluster = null!;
    private static Action<SimulationGraph, int> _setNow = null!;
    private static Action<SimulationGraph, int> _setSoon = null!;
    private static Action<SimulationGraph, int> _setUpdated = null!;
    private static AccessTools.FieldRef<SimulationGraph, ILogger> _logger = null!;
    private static MethodInfo _clusterUpdate = null!;
    private static MethodInfo _processingEvaluate = null!;
    private static MethodInfo _predictionEvaluate = null!;
    private static MethodInfo _saveEvaluate = null!;

    private static AccessTools.FieldRef<ProcessingUpdateStrategy, Ticks> _procThreshold = null!;
    private static AccessTools.FieldRef<ProcessingUpdateStrategy, Ticks[]> _procByLod = null!;
    private static AccessTools.FieldRef<ProcessingUpdateStrategy, int> _procPremature = null!;
    private static AccessTools.FieldRef<PredictionUpdateStrategy, int> _predInterval = null!;
    private static AccessTools.FieldRef<PredictionUpdateStrategy, int> _predCloseInterval = null!;

    // 用无锁 ConcurrentDictionary（仅 2 个图实例：世界图与预测图），完全不使用 Mono 全局锁的 ConditionalWeakTable。
    private static readonly ConcurrentDictionary<SimulationGraph, DispatchState> States = new(ReferenceComparer.Instance);
    private static bool _enabled;

    internal static void Install(PatchBatch batch)
    {
        Type graph = typeof(SimulationGraph);
        Type cluster = typeof(SimulationCluster);
        Type patch = typeof(SimulationGraphFastDispatch);

        MethodInfo prepareCluster = PatchGuard.RequireMethod(graph, "PrepareClusterForUpdate",
            new[] { typeof(SimulationCluster) }, typeof(void));
        MethodInfo updateClusters = PatchGuard.RequireMethod(graph, "UpdateClusters", Type.EmptyTypes, typeof(void));
        MethodInfo updateGraph = PatchGuard.RequireMethod(graph, "Update", new[] { typeof(IReadOnlyList<SimulationLOD>) }, typeof(void));
        MethodInfo disposeGraph = PatchGuard.RequireMethod(graph, nameof(SimulationGraph.Dispose), Type.EmptyTypes, typeof(void));
        MethodInfo setDelta = PatchGuard.RequireMethod(cluster, "set_DeltaTime", new[] { typeof(Ticks) }, typeof(void));
        MethodInfo setNow = PatchGuard.RequireMethod(graph, "set_NumClustersThatNeedUpdateNow", new[] { typeof(int) }, typeof(void));
        MethodInfo setSoon = PatchGuard.RequireMethod(graph, "set_NumClustersThatNeedUpdateSoon", new[] { typeof(int) }, typeof(void));
        MethodInfo setUpdated = PatchGuard.RequireMethod(graph, "set_NumClustersThatHaveBeenUpdated", new[] { typeof(int) }, typeof(void));
        _clusterUpdate = PatchGuard.RequireBody(PatchGuard.RequireMethod(cluster, nameof(SimulationCluster.Update),
            new[] { typeof(Ticks) }, typeof(void)), "set_DeltaTime", "get_ClusterTime");
        Type[] evaluateArgs = { cluster, typeof(SimulationLOD), typeof(Ticks) };
        const string evaluate = nameof(ISimulationUpdateStrategy.EvaluateUpdateNeed);
        _processingEvaluate = PatchGuard.RequireMethod(typeof(ProcessingUpdateStrategy), evaluate, evaluateArgs, typeof(UpdateNeed));
        _predictionEvaluate = PatchGuard.RequireMethod(typeof(PredictionUpdateStrategy), evaluate, evaluateArgs, typeof(UpdateNeed));
        _saveEvaluate = PatchGuard.RequireMethod(typeof(ProcessingPrepareSaveStrategy), evaluate, evaluateArgs, typeof(UpdateNeed));
        _logger = AccessTools.FieldRefAccess<SimulationGraph, ILogger>(PatchGuard.RequireField(graph, "Logger", typeof(ILogger)));

        Type debugExtensions = PatchGuard.RequireType(
            "Game.Core.Map.Simulation.Clustering.SimulationClusterDebugExtensions, Game.Core.Map.Simulation");
        MethodInfo debugInfo = PatchGuard.RequireMethod(debugExtensions, "CreateDebugInfo",
            new[] { typeof(SimulationCluster), typeof(int) }, typeof(string));

        _clusters = AccessTools.FieldRefAccess<SimulationGraph, HashSet<SimulationCluster>>(
            PatchGuard.RequireField(graph, "Clusters", typeof(HashSet<SimulationCluster>)));
        _byChunk = AccessTools.FieldRefAccess<SimulationGraph, Dictionary<GlobalChunkCoordinate, ScopedHashSet<SimulationCluster>>>(
            PatchGuard.RequireField(graph, "ClustersByChunk", typeof(Dictionary<GlobalChunkCoordinate, ScopedHashSet<SimulationCluster>>)));
        _prematureWatch = AccessTools.FieldRefAccess<SimulationGraph, Stopwatch>(
            PatchGuard.RequireField(graph, "PrematureUpdateStopWatch", typeof(Stopwatch)));
        _setVersion = AccessTools.FieldRefAccess<HashSet<SimulationCluster>, int>(
            PatchGuard.RequireField(typeof(HashSet<SimulationCluster>), "_version", typeof(int)));
        _order = AccessTools.FieldRefAccess<SimulationCluster, List<SimulationNode>>(
            PatchGuard.RequireField(cluster, "UpdateOrder", typeof(List<SimulationNode>)));
        _orderVersion = AccessTools.FieldRefAccess<List<SimulationNode>, int>(
            PatchGuard.RequireField(typeof(List<SimulationNode>), "_version", typeof(int)));
        _validOrder = AccessTools.FieldRefAccess<SimulationCluster, bool>(
            PatchGuard.RequireField(cluster, "<HasValidUpdateOrder>k__BackingField", typeof(bool)));
        _validChunks = AccessTools.FieldRefAccess<SimulationCluster, bool>(
            PatchGuard.RequireField(cluster, "<HasValidChunks>k__BackingField", typeof(bool)));

        _procThreshold = AccessTools.FieldRefAccess<ProcessingUpdateStrategy, Ticks>(
            PatchGuard.RequireField(typeof(ProcessingUpdateStrategy), "UpdateRequiredThreshold", typeof(Ticks)));
        _procByLod = AccessTools.FieldRefAccess<ProcessingUpdateStrategy, Ticks[]>(
            PatchGuard.RequireField(typeof(ProcessingUpdateStrategy), "RequiredUpdateTicksByLOD", typeof(Ticks[])));
        _procPremature = AccessTools.FieldRefAccess<ProcessingUpdateStrategy, int>(
            PatchGuard.RequireField(typeof(ProcessingUpdateStrategy), "PrematureUpdateIndicator", typeof(int)));
        _predInterval = AccessTools.FieldRefAccess<PredictionUpdateStrategy, int>(
            PatchGuard.RequireField(typeof(PredictionUpdateStrategy), "_UpdateInterval", typeof(int)));
        _predCloseInterval = AccessTools.FieldRefAccess<PredictionUpdateStrategy, int>(
            PatchGuard.RequireField(typeof(PredictionUpdateStrategy), "_CloseUpdateInterval", typeof(int)));

        _prepareCluster = AccessTools.MethodDelegate<Action<SimulationGraph, SimulationCluster>>(prepareCluster);
        _setDelta = AccessTools.MethodDelegate<Action<SimulationCluster, Ticks>>(setDelta);
        _debugInfo = AccessTools.MethodDelegate<Func<SimulationCluster, int, string>>(debugInfo);
        _setNow = AccessTools.MethodDelegate<Action<SimulationGraph, int>>(setNow);
        _setSoon = AccessTools.MethodDelegate<Action<SimulationGraph, int>>(setSoon);
        _setUpdated = AccessTools.MethodDelegate<Action<SimulationGraph, int>>(setUpdated);

        PatchGuard.RequireBody(prepareCluster, "ValidateCluster", "CreateCluster");
        PatchGuard.RequireBody(updateClusters, "ClustersToUpdate", "TryTake", "Update");
        PatchGuard.RequireBody(updateGraph, "PrepareClusterForUpdateIfNecessary", "UpdateClusters");
        PatchGuard.RequireBody(disposeGraph, "Clusters", "ClusterPool");

        MethodInfo snapPrepare = PatchGuard.RequireMethod(typeof(ClusterUpdateSnapshots), "PrepareUpdates",
            new[] { typeof(SimulationGraph), typeof(IReadOnlyList<SimulationLOD>) }, typeof(void));
        PatchGuard.RequireBody(snapPrepare, "Begin", "VisitRemaining");

        batch.Patch(snapPrepare, prefix: new HarmonyMethod(patch, nameof(PrepareFlatQueues)));
        batch.Patch(updateClusters, prefix: new HarmonyMethod(patch, nameof(DrainFlatQueues)) { priority = Priority.Last });
        batch.Patch(updateGraph, finalizer: new HarmonyMethod(patch, nameof(FinalizeGraphCounts)));
        batch.Patch(disposeGraph, prefix: new HarmonyMethod(patch, nameof(ReleaseGraph)));

        batch.OnCommit(() => _enabled = true, () =>
        {
            _enabled = false;
            States.Clear();
        });
    }

    private static void ReleaseGraph(SimulationGraph __instance) => States.TryRemove(__instance, out _);

    private static bool PrepareFlatQueues(SimulationGraph __0, IReadOnlyList<SimulationLOD> __1)
    {
        if (!_enabled)
            return true;

        var update = __0.CurrentUpdate!.Value;
        DispatchState state = States.GetOrAdd(__0, static _ => new DispatchState());
        state.Begin(_clusters(__0));
        var chunks = _byChunk(__0);
        Ticks endTime = update.EndTime;
        ISimulationUpdateStrategy strategy = update.Strategy;
        // 每次图更新只查当前策略和簇入口，避免在逐簇热循环查询 Harmony。
        state.Strategy = GetFastStrategy(strategy.GetType());
        state.UseOriginalUpdate = PerformanceRuntime.HasExternalPatches(_clusterUpdate);

        using (new ScopedProfilerSample("PrepareClustersByLOD"))
        {
            int lodCount = __1.Count;
            for (int i = 0; i < lodCount; i++)
            {
                SimulationLOD lod = __1[i];
                if (chunks.TryGetValue(lod.Chunk, out var chunk))
                    VisitChunk(__0, chunk, state, lod, endTime, strategy);
            }
        }

        using (new ScopedProfilerSample("PrepareRemainingClusters"))
        {
            VisitRemaining(__0, state, endTime, strategy);
        }

        state.FinalizeForWorkers();
        return false;
    }

    private static FastStrategy GetFastStrategy(Type strategy)
    {
        if (strategy == typeof(ProcessingUpdateStrategy) && !PerformanceRuntime.HasExternalPatches(_processingEvaluate))
            return FastStrategy.Processing;
        if (strategy == typeof(PredictionUpdateStrategy) && !PerformanceRuntime.HasExternalPatches(_predictionEvaluate))
            return FastStrategy.Prediction;
        if (strategy == typeof(ProcessingPrepareSaveStrategy) && !PerformanceRuntime.HasExternalPatches(_saveEvaluate))
            return FastStrategy.PrepareSave;
        return FastStrategy.None;
    }

    private static void VisitChunk(SimulationGraph graph, HashSet<SimulationCluster> chunk, DispatchState state,
        SimulationLOD lod, Ticks endTime, ISimulationUpdateStrategy strategy)
    {
        foreach (var cluster in chunk)
        {
            if (_validOrder(cluster) && _validChunks(cluster))
                continue;

            using var copy = ScopedList<SimulationCluster>.Get();
            copy.AddRange(chunk);
            for (int i = 0; i < copy.Count; i++)
            {
                SimulationCluster item = copy[i];
                if (state.TryMarkVisited(item, out int entryIndex))
                    EvaluateAndEnqueue(graph, item, entryIndex, lod, endTime, strategy, state);
            }
            return;
        }

        foreach (var cluster in chunk)
        {
            if (state.TryMarkVisited(cluster, out int entryIndex))
                EvaluateAndEnqueue(graph, cluster, entryIndex, lod, endTime, strategy, state);
        }
    }

    private static void VisitRemaining(SimulationGraph graph, DispatchState state, Ticks endTime, ISimulationUpdateStrategy strategy)
    {
        int count = state.Count;
        int visit = state.VisitToken;
        var entries = state.Entries;

        if (state.Strategy == FastStrategy.Processing)
        {
            var proc = (ProcessingUpdateStrategy)strategy;
            Ticks[] byLod = _procByLod(proc);
            Ticks threshold = Ticks.Min(_procThreshold(proc), byLod[byLod.Length - 1]);
            long thresholdVal = threshold.Value;
            long endVal = endTime.Value;
            ref int premature = ref _procPremature(proc);

            for (int i = 0; i < count; i++)
            {
                if (entries[i].Visit == visit)
                    continue;
                SimulationCluster c = entries[i].Cluster;
                long delta = endVal - c.ClusterTime.Value;
                if (delta <= 0)
                    continue;
                if (delta >= thresholdVal)
                {
                    if (!_validOrder(c) || !_validChunks(c))
                        _prepareCluster(graph, c);
                    state.AddReady(i, c);
                }
                else if (delta * 5 >= 4 * thresholdVal)
                {
                    if (++premature % 2 == 0)
                    {
                        if (!_validOrder(c) || !_validChunks(c))
                            _prepareCluster(graph, c);
                        state.AddSoon(i);
                    }
                }
            }
            return;
        }

        if (state.Strategy == FastStrategy.Prediction)
        {
            var pred = (PredictionUpdateStrategy)strategy;
            int interval = _predInterval(pred);
            if (interval < 4)
            {
                for (int i = 0; i < count; i++)
                {
                    if (entries[i].Visit == visit)
                        continue;
                    SimulationCluster c = entries[i].Cluster;
                    if (!_validOrder(c) || !_validChunks(c))
                        _prepareCluster(graph, c);
                    state.AddSoon(i);
                }
                return;
            }

            int bucket = pred.CurrentFrame % interval;
            var bucketList = state.GetPredictionBucket(interval, bucket);
            int bCount = bucketList.Count;
            for (int i = 0; i < bCount; i++)
            {
                int entryIdx = bucketList[i];
                if (entries[entryIdx].Visit == visit)
                    continue;
                SimulationCluster c = entries[entryIdx].Cluster;
                if (!_validOrder(c) || !_validChunks(c))
                    _prepareCluster(graph, c);
                state.AddReady(entryIdx, c);
            }
            return;
        }

        if (state.Strategy == FastStrategy.PrepareSave)
        {
            long endVal = endTime.Value;
            for (int i = 0; i < count; i++)
            {
                if (entries[i].Visit == visit)
                    continue;
                SimulationCluster c = entries[i].Cluster;
                if (endVal > c.ClusterTime.Value)
                {
                    if (!_validOrder(c) || !_validChunks(c))
                        _prepareCluster(graph, c);
                    state.AddReady(i, c);
                }
            }
            return;
        }

        SimulationLOD lowest = SimulationLOD.Lowest(default);
        for (int i = 0; i < count; i++)
        {
            if (entries[i].Visit != visit)
                EvaluateAndEnqueue(graph, entries[i].Cluster, i, lowest, endTime, strategy, state);
        }
    }

    private static void EvaluateAndEnqueue(SimulationGraph graph, SimulationCluster cluster, int entryIndex, SimulationLOD lod,
        Ticks endTime, ISimulationUpdateStrategy strategy, DispatchState state)
    {
        UpdateNeed need;
        if (state.Strategy == FastStrategy.Processing)
        {
            var proc = (ProcessingUpdateStrategy)strategy;
            long delta = endTime.Value - cluster.ClusterTime.Value;
            if (delta <= 0)
                return;
            Ticks[] byLod = _procByLod(proc);
            Ticks b = byLod[Math.Min(lod.LOD, byLod.Length - 1)];
            long thresholdVal = Ticks.Min(_procThreshold(proc), b).Value;
            if (delta >= thresholdVal)
                need = UpdateNeed.Mandatory;
            else if (delta * 5 >= 4 * thresholdVal && ++_procPremature(proc) % 2 == 0)
                need = UpdateNeed.Optional;
            else
                return;
        }
        else if (state.Strategy == FastStrategy.Prediction)
        {
            var pred = (PredictionUpdateStrategy)strategy;
            int interval = _predInterval(pred);
            if (interval < 4)
                need = lod.LOD != 0 ? UpdateNeed.Optional : UpdateNeed.Mandatory;
            else
            {
                int mod = lod.LOD > 0 ? interval : _predCloseInterval(pred);
                if (pred.CurrentFrame % mod == cluster.Id.Id % mod)
                    need = UpdateNeed.Mandatory;
                else if (lod.LOD == 0)
                    need = UpdateNeed.Optional;
                else
                    return;
            }
        }
        else
        {
            try
            {
                need = strategy.EvaluateUpdateNeed(cluster, lod, endTime);
            }
            catch (Exception error)
            {
                _logger(graph).Exception?.LogException(error);
                return;
            }
        }

        if (need == UpdateNeed.Not)
            return;
        if (need != UpdateNeed.Mandatory && need != UpdateNeed.Optional)
            throw new ArgumentOutOfRangeException();
        if (state.Strategy == FastStrategy.None || !_validOrder(cluster) || !_validChunks(cluster))
            _prepareCluster(graph, cluster);
        if (need == UpdateNeed.Mandatory)
            state.AddReady(entryIndex, cluster);
        else
            state.AddSoon(entryIndex);
    }

    private static bool DrainFlatQueues(SimulationGraph __instance)
    {
        if (!_enabled || !States.TryGetValue(__instance, out var state) || !state.HasActiveWork)
            return true;

        var current = __instance.CurrentUpdate!.Value;
        Ticks endTime = current.EndTime;
        AggregateException? ex = null;
        int updatedHere = 0;
        var entries = state.Entries;
        bool useOriginalUpdate = state.UseOriginalUpdate;

        // 1. 重簇段逐个无锁领取（按节点数降序 LPT 优先启动，减少长尾等待）。
        var large = state.ReadyLarge;
        int largeCount = large.Count;
        while (true)
        {
            int idx = Interlocked.Increment(ref state.NextLarge) - 1;
            if (idx >= largeCount)
                break;
            int entryIdx = large[idx];
            try
            {
                UpdateClusterFast(ref entries[entryIdx], endTime, useOriginalUpdate);
                updatedHere++;
            }
            catch (Exception err)
            {
                ex = new AggregateException(ex ?? err);
            }
        }

        // 2. 小簇段按批量无锁领取，彻底消除 ConcurrentBag 跨线程窃取锁竞争。
        var small = state.ReadySmall;
        int smallCount = small.Count;
        while (true)
        {
            int start = Interlocked.Add(ref state.NextSmall, SmallClusterBatchSize) - SmallClusterBatchSize;
            if (start >= smallCount)
                break;
            int end = Math.Min(start + SmallClusterBatchSize, smallCount);
            for (int i = start; i < end; i++)
            {
                int entryIdx = small[i];
                try
                {
                    UpdateClusterFast(ref entries[entryIdx], endTime, useOriginalUpdate);
                    updatedHere++;
                }
                catch (Exception err)
                {
                    ex = new AggregateException(ex ?? err);
                }
            }
        }

        // 3. 可选提前更新队列。
        var soon = state.Soon;
        int soonCount = soon.Count;
        TimeSpan prematureBudget = current.Config.TimeForPrematureUpdates;
        if (soonCount > 0 && prematureBudget > TimeSpan.Zero)
        {
            Stopwatch sw = _prematureWatch(__instance);
            if (!sw.IsRunning)
            {
                lock (sw)
                    sw.Start();
            }
            while (sw.Elapsed < prematureBudget)
            {
                int start = Interlocked.Add(ref state.NextSoon, SmallClusterBatchSize) - SmallClusterBatchSize;
                if (start >= soonCount)
                    break;
                int end = Math.Min(start + SmallClusterBatchSize, soonCount);
                for (int i = start; i < end; i++)
                {
                    if (sw.Elapsed >= prematureBudget)
                        break;
                    int entryIdx = soon[i];
                    try
                    {
                        UpdateClusterFast(ref entries[entryIdx], endTime, useOriginalUpdate);
                        updatedHere++;
                    }
                    catch (Exception err)
                    {
                        ex = new AggregateException(ex ?? err);
                    }
                }
            }
        }

        if (updatedHere != 0)
            Interlocked.Add(ref state.UpdatedCount, updatedHere);
        if (ex != null)
            throw ex.Flatten();
        return false;
    }

    private static void UpdateClusterFast(ref ClusterEntry entry, Ticks endTime, bool useOriginalUpdate)
    {
        SimulationCluster cluster = entry.Cluster;
        Ticks start = cluster.ClusterTime;
        Ticks delta = endTime - start;
        if (useOriginalUpdate)
        {
            cluster.Update(delta);
            return;
        }
        List<SimulationNode> order = _order(cluster);
        int count = order.Count;

        // 巨型簇直接走 SimulationCluster.Update，交由 MegaClusterParallel 多核拆分执行。
        if (count >= MegaClusterPlan.MinimumNodes || !_validOrder(cluster))
        {
            cluster.Update(delta);
            return;
        }

        int version = _orderVersion(order);
        if (entry.FlatVersion != version)
        {
            if (!RebuildFlat(ref entry, order, version))
            {
                cluster.Update(delta);
                return;
            }
        }

        IUpdatableSimulation[] updatables = entry.Updatables!;
        int uCount = updatables.Length;
        try
        {
            _setDelta(cluster, delta);
            for (int i = 0; i < uCount; i++)
            {
                try
                {
                    updatables[i].Update(start, delta);
                }
                catch (Exception inner)
                {
                    throw new AggregateException(_debugInfo(cluster, entry.OriginalIndices![i]), inner);
                }
            }
        }
        finally
        {
            cluster.ClusterTime = start + delta;
            _setDelta(cluster, Ticks.Zero);
        }
    }

    private static bool RebuildFlat(ref ClusterEntry entry, List<SimulationNode> order, int version)
    {
        int count = order.Count;
        int nonNull = 0;
        for (int i = 0; i < count; i++)
        {
            SimulationNode node = order[i];
            if (node == null)
                return false;
            if (node.Updatable != null)
                nonNull++;
        }

        if (nonNull == 0)
        {
            entry.Updatables = Array.Empty<IUpdatableSimulation>();
            entry.OriginalIndices = Array.Empty<int>();
            entry.FlatVersion = version;
            return true;
        }

        var items = new IUpdatableSimulation[nonNull];
        var indices = new int[nonNull];
        int k = 0;
        for (int i = 0; i < count; i++)
        {
            IUpdatableSimulation? updatable = order[i].Updatable;
            if (updatable != null)
            {
                items[k] = updatable;
                indices[k] = i;
                k++;
            }
        }
        entry.Updatables = items;
        entry.OriginalIndices = indices;
        entry.FlatVersion = version;
        return true;
    }

    private static void FinalizeGraphCounts(SimulationGraph __instance)
    {
        if (!_enabled || !States.TryGetValue(__instance, out var state) || !state.HasActiveWork)
            return;
        _setNow(__instance, state.ReadyLarge.Count + state.ReadySmall.Count);
        _setSoon(__instance, state.Soon.Count);
        _setUpdated(__instance, state.UpdatedCount);
        state.ResetActiveWork();
    }

    private sealed class ReferenceComparer : IEqualityComparer<SimulationGraph>
    {
        internal static readonly ReferenceComparer Instance = new();
        public bool Equals(SimulationGraph? x, SimulationGraph? y) => ReferenceEquals(x, y);
        public int GetHashCode(SimulationGraph obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }

    private struct ClusterEntry
    {
        internal SimulationCluster Cluster;
        internal int Visit;
        internal int FlatVersion;
        internal IUpdatableSimulation[]? Updatables;
        internal int[]? OriginalIndices;
    }

    private enum FastStrategy
    {
        None,
        Processing,
        Prediction,
        PrepareSave
    }

    private sealed class DispatchState
    {
        private readonly Dictionary<SimulationCluster, int> _indices = new();
        internal ClusterEntry[] Entries = Array.Empty<ClusterEntry>();
        internal int Count;
        private int _sourceVersion = int.MinValue;
        internal int VisitToken;

        private int _predBucketInterval;
        private List<int>[]? _predBuckets;

        internal readonly List<int> ReadyLarge = new();
        internal readonly List<int> ReadySmall = new();
        internal readonly List<int> Soon = new();

        internal int NextLarge;
        internal int NextSmall;
        internal int NextSoon;
        internal int UpdatedCount;
        internal bool HasActiveWork;
        internal FastStrategy Strategy;
        internal bool UseOriginalUpdate;

        internal void Begin(HashSet<SimulationCluster> clusters)
        {
            int version = _setVersion(clusters);
            if (_sourceVersion != version)
            {
                int needed = clusters.Count;
                if (Entries.Length < needed)
                    Array.Resize(ref Entries, needed);
                else if (Count > needed)
                    Array.Clear(Entries, needed, Count - needed);

                _indices.Clear();
                Count = 0;
                foreach (var c in clusters)
                {
                    _indices.Add(c, Count);
                    Entries[Count++] = new ClusterEntry { Cluster = c, Visit = 0, FlatVersion = int.MinValue };
                }
                _sourceVersion = version;
                VisitToken = 0;
                _predBucketInterval = 0;
            }

            if (VisitToken == int.MaxValue)
            {
                for (int i = 0; i < Count; i++)
                    Entries[i].Visit = 0;
                VisitToken = 0;
            }
            VisitToken++;

            ReadyLarge.Clear();
            ReadySmall.Clear();
            Soon.Clear();
            NextLarge = 0;
            NextSmall = 0;
            NextSoon = 0;
            UpdatedCount = 0;
            HasActiveWork = true;
        }

        internal bool TryMarkVisited(SimulationCluster cluster, out int entryIndex)
        {
            if (!_indices.TryGetValue(cluster, out entryIndex) || Entries[entryIndex].Visit == VisitToken)
                return false;
            Entries[entryIndex].Visit = VisitToken;
            return true;
        }

        internal void AddReady(int entryIndex, SimulationCluster cluster)
        {
            if (_order(cluster).Count >= LargeClusterThreshold)
                ReadyLarge.Add(entryIndex);
            else
                ReadySmall.Add(entryIndex);
        }

        internal void AddSoon(int entryIndex) => Soon.Add(entryIndex);

        internal void FinalizeForWorkers()
        {
            if (ReadyLarge.Count > 1)
            {
                var entries = Entries;
                ReadyLarge.Sort((a, b) => _order(entries[b].Cluster).Count.CompareTo(_order(entries[a].Cluster).Count));
            }
        }

        internal void ResetActiveWork()
        {
            HasActiveWork = false;
            ReadyLarge.Clear();
            ReadySmall.Clear();
            Soon.Clear();
        }

        internal List<int> GetPredictionBucket(int interval, int bucket)
        {
            if (_predBucketInterval != interval || _predBuckets == null)
            {
                _predBuckets = new List<int>[interval];
                for (int i = 0; i < interval; i++)
                    _predBuckets[i] = new List<int>();
                for (int i = 0; i < Count; i++)
                {
                    int mod = Entries[i].Cluster.Id.Id % interval;
                    if (mod < 0)
                        mod += interval;
                    _predBuckets[mod].Add(i);
                }
                _predBucketInterval = interval;
            }
            return _predBuckets[bucket];
        }
    }
}
