using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Map.Simulation.Clustering;
using Game.Core.Simulation;
using HarmonyLib;
using Unity.Core.Profiling;

namespace Shapez2Performance;

internal static class ClusterUpdateSnapshots
{
    internal const string DisableArgument = "--mlj-perf-original-cluster-update-snapshots";
    private delegate void PrepareCluster(SimulationGraph graph, SimulationCluster cluster, SimulationLOD lod, Ticks endTime,
        ISimulationUpdateStrategy strategy, ConcurrentBag<SimulationCluster> ready, ConcurrentBag<SimulationCluster> soon);
    private static PrepareCluster _prepare = null!;
    private static Func<SimulationCluster, bool> _validOrder = null!;
    private static Func<SimulationCluster, bool> _validChunks = null!;
    private static AccessTools.FieldRef<SimulationGraph, HashSet<SimulationCluster>> _clusters = null!;
    private static AccessTools.FieldRef<SimulationGraph, Dictionary<GlobalChunkCoordinate, ScopedHashSet<SimulationCluster>>> _byChunk = null!;
    private static AccessTools.FieldRef<SimulationGraph, ConcurrentBag<SimulationCluster>> _ready = null!;
    private static AccessTools.FieldRef<SimulationGraph, ConcurrentBag<SimulationCluster>> _soon = null!;
    private static AccessTools.FieldRef<HashSet<SimulationCluster>, int> _version = null!;
    private static readonly ConditionalWeakTable<SimulationGraph, ClusterSnapshot> Snapshots = new();

    internal static void Install(PatchBatch batch)
    {
        Type graph = typeof(SimulationGraph);
        Type cluster = typeof(SimulationCluster);
        MethodInfo update = PatchGuard.RequireMethod(graph, "Update", new[] { typeof(IReadOnlyList<SimulationLOD>) }, typeof(void));
        MethodInfo prepare = PatchGuard.RequireMethod(graph, "PrepareClusterForUpdateIfNecessary",
            new[] { typeof(SimulationCluster), typeof(SimulationLOD), typeof(Ticks), typeof(ISimulationUpdateStrategy),
                typeof(ConcurrentBag<SimulationCluster>), typeof(ConcurrentBag<SimulationCluster>) }, typeof(void));
        MethodInfo hasValidOrder = PatchGuard.RequireMethod(cluster, "get_HasValidUpdateOrder", Type.EmptyTypes, typeof(bool));
        MethodInfo hasValidChunks = PatchGuard.RequireMethod(cluster, "get_HasValidChunks", Type.EmptyTypes, typeof(bool));
        MethodInfo setCount = PatchGuard.RequireMethod(graph, "set_NumClustersThatNeedUpdateNow", new[] { typeof(int) }, typeof(void));
        _prepare = AccessTools.MethodDelegate<PrepareCluster>(prepare);
        _validOrder = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(hasValidOrder);
        _validChunks = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(hasValidChunks);
        _clusters = AccessTools.FieldRefAccess<SimulationGraph, HashSet<SimulationCluster>>(
            PatchGuard.RequireField(graph, "Clusters", typeof(HashSet<SimulationCluster>)));
        _byChunk = AccessTools.FieldRefAccess<SimulationGraph, Dictionary<GlobalChunkCoordinate, ScopedHashSet<SimulationCluster>>>(
            PatchGuard.RequireField(graph, "ClustersByChunk", typeof(Dictionary<GlobalChunkCoordinate, ScopedHashSet<SimulationCluster>>)));
        _ready = AccessTools.FieldRefAccess<SimulationGraph, ConcurrentBag<SimulationCluster>>(
            PatchGuard.RequireField(graph, "ClustersToUpdate", typeof(ConcurrentBag<SimulationCluster>)));
        _soon = AccessTools.FieldRefAccess<SimulationGraph, ConcurrentBag<SimulationCluster>>(
            PatchGuard.RequireField(graph, "ClustersToUpdateSoon", typeof(ConcurrentBag<SimulationCluster>)));
        _version = AccessTools.FieldRefAccess<HashSet<SimulationCluster>, int>(
            PatchGuard.RequireField(typeof(HashSet<SimulationCluster>), "_version", typeof(int)));

        batch.Patch(PatchGuard.RequireBody(update, "PrepareClusterForUpdateIfNecessary", "TryGetValue", "Remove"),
            transpiler: new HarmonyMethod(typeof(ClusterUpdateSnapshots), nameof(ReuseGraphSnapshot)));
    }

    private static IEnumerable<CodeInstruction> ReuseGraphSnapshot(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo get = SymbolExtensions.GetMethodInfo(() => ScopedHashSet.Get((HashSet<SimulationCluster>)null!));
        FieldInfo clusterField = PatchGuard.RequireField(typeof(SimulationGraph), "Clusters", typeof(HashSet<SimulationCluster>));
        MethodInfo prepare = PatchGuard.RequireMethod(typeof(SimulationGraph), "PrepareClusterForUpdateIfNecessary",
            new[] { typeof(SimulationCluster), typeof(SimulationLOD), typeof(Ticks), typeof(ISimulationUpdateStrategy),
                typeof(ConcurrentBag<SimulationCluster>), typeof(ConcurrentBag<SimulationCluster>) }, typeof(void));
        MethodInfo setCount = PatchGuard.RequireMethod(typeof(SimulationGraph), "set_NumClustersThatNeedUpdateNow",
            new[] { typeof(int) }, typeof(void));
        MethodInfo prepareUpdates = PatchGuard.RequireMethod(typeof(ClusterUpdateSnapshots), nameof(PrepareUpdates),
            new[] { typeof(SimulationGraph), typeof(IReadOnlyList<SimulationLOD>) }, typeof(void));
        int[] snapshots = Enumerable.Range(0, body.Count).Where(i => body[i].Calls(get)).ToArray();
        int start = snapshots.Length == 2 ? snapshots[0] - 2 : -1;
        int end = body.FindIndex(op => op.Calls(setCount)) - 4;
        if (start < 0 || end <= snapshots[1] || !body[start].IsLdarg(0) || !body[start + 1].LoadsField(clusterField) ||
            !body[start + 3].IsStloc() || !body[end].IsLdarg(0) ||
            !Equals(body[start + 4].operand, "PrepareClustersByLOD") || body[start + 4].blocks.Count != 1 ||
            body[start + 4].blocks[0].blockType != ExceptionBlockType.BeginExceptionBlock)
            throw new InvalidOperationException("找不到模拟簇准备阶段。");

        var replaced = body.GetRange(start + 4, end - start - 4);
        if (replaced.Count(op => op.Calls(prepare)) != 2 || replaced.Count(op => op.opcode == OpCodes.Endfinally) != 5 ||
            !replaced.Any(op => Equals(op.operand, "PrepareRemainingClusters")) ||
            replaced.SelectMany(op => op.blocks).Any(block => block.blockType is not (ExceptionBlockType.BeginExceptionBlock or
                ExceptionBlockType.BeginFinallyBlock or ExceptionBlockType.EndExceptionBlock)))
            throw new InvalidOperationException("模拟簇准备阶段的控制流已改变。");

        var labels = new HashSet<Label>(body.Skip(start + 1).Take(end - start - 1).SelectMany(op => op.labels));
        if (body.Take(start).Concat(body.Skip(end)).Any(op => op.operand is Label label ? labels.Contains(label) :
            op.operand is Label[] targets && targets.Any(labels.Contains)))
            throw new InvalidOperationException("模拟簇准备阶段有外部跳转。");

        // 原版外层 finally 对 null 不做处理，后半段的任务分发与计数保持原样。
        var initialize = new CodeInstruction(OpCodes.Ldnull);
        initialize.labels.AddRange(body[start].labels);
        var assign = body[start + 3].Clone();
        var loadGraph = new CodeInstruction(OpCodes.Ldarg_0);
        loadGraph.blocks.AddRange(body[start + 4].blocks);
        body.RemoveRange(start, end - start);
        body.InsertRange(start, new[] { initialize, assign, loadGraph, new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Call, prepareUpdates) });
        return body;
    }

    private static void PrepareUpdates(SimulationGraph graph, IReadOnlyList<SimulationLOD> lods)
    {
        var snapshot = SimulationGraphFastDispatch.GetSnapshot(graph) ?? Snapshots.GetValue(graph, static _ => new ClusterSnapshot());
        var update = graph.CurrentUpdate!.Value;
        snapshot.Begin(_clusters(graph), update.Strategy);
        var chunks = _byChunk(graph);
        using (new ScopedProfilerSample("PrepareClustersByLOD"))
        {
            for (int i = 0; i < lods.Count; i++)
            {
                SimulationLOD lod = lods[i];
                if (chunks.TryGetValue(lod.Chunk, out var chunk))
                    snapshot.VisitChunk(chunk, graph, lod, update);
            }
        }
        using (new ScopedProfilerSample("PrepareRemainingClusters"))
            snapshot.VisitRemaining(graph, update);
    }

    internal struct ClusterEntry
    {
        internal SimulationCluster Cluster;
        internal int Visit;
        internal int FlatVersion;
        internal IUpdatableSimulation[]? Updatables;
        internal int[]? OriginalIndices;
    }

    internal class ClusterSnapshot
    {
        private readonly Dictionary<SimulationCluster, int> _indices = new();
        private ClusterEntry[] _spare = Array.Empty<ClusterEntry>();
        private int _sourceVersion = int.MinValue;
        internal ClusterEntry[] Entries = Array.Empty<ClusterEntry>();
        internal int Count;
        internal int VisitToken;

        internal virtual bool Begin(HashSet<SimulationCluster> clusters, ISimulationUpdateStrategy strategy)
        {
            int version = _version(clusters);
            bool changed = _sourceVersion != version;
            if (changed)
            {
                // 新索引沿用游戏的枚举顺序。旧索引在复制完成前保持可查，防止删除或复用槽位后串簇。
                if (_spare.Length < clusters.Count)
                    _spare = new ClusterEntry[Math.Max(clusters.Count, _spare.Length * 2)];
                int next = 0;
                foreach (var cluster in clusters)
                {
                    ref var entry = ref _spare[next];
                    if (next < Count && ReferenceEquals(Entries[next].Cluster, cluster))
                        entry = Entries[next];
                    else if (_indices.TryGetValue(cluster, out int old) && ReferenceEquals(Entries[old].Cluster, cluster))
                        entry = Entries[old];
                    else
                        entry = new ClusterEntry { Cluster = cluster };
                    entry.Visit = 0;
                    next++;
                }
                Array.Clear(Entries, 0, Count);
                (_spare, Entries) = (Entries, _spare);
                Count = next;
                _indices.Clear();
                for (int i = 0; i < Count; i++)
                    _indices.Add(Entries[i].Cluster, i);
                _sourceVersion = version;
                VisitToken = 0;
            }
            if (VisitToken == int.MaxValue)
            {
                for (int i = 0; i < Count; i++)
                    Entries[i].Visit = 0;
                VisitToken = 0;
            }
            VisitToken++;
            return changed;
        }

        internal void VisitChunk(HashSet<SimulationCluster> chunk, SimulationGraph graph, SimulationLOD lod, SimulationUpdate update)
        {
            foreach (var cluster in chunk)
            {
                if (_validOrder(cluster) && _validChunks(cluster))
                    continue;
                // 分裂或重索引会改变当前区块的集合，先保存原始顺序。
                using var copy = ScopedList<SimulationCluster>.Get();
                copy.AddRange(chunk);
                foreach (var item in copy)
                    Visit(item);
                return;
            }
            foreach (var cluster in chunk)
                Visit(cluster);

            void Visit(SimulationCluster cluster)
            {
                if (!_indices.TryGetValue(cluster, out int index) || Entries[index].Visit == VisitToken)
                    return;
                Entries[index].Visit = VisitToken;
                Prepare(graph, index, lod, update);
            }
        }

        protected virtual void Prepare(SimulationGraph graph, int index, SimulationLOD lod, in SimulationUpdate update) =>
            _prepare(graph, Entries[index].Cluster, lod, update.EndTime, update.Strategy, _ready(graph), _soon(graph));

        internal virtual void VisitRemaining(SimulationGraph graph, SimulationUpdate update)
        {
            SimulationLOD lowest = SimulationLOD.Lowest(default);
            for (int i = 0; i < Count; i++)
                if (Entries[i].Visit != VisitToken)
                    Prepare(graph, i, lowest, update);
        }
    }
}
