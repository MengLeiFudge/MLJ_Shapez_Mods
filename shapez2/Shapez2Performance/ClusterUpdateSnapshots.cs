using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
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

    internal static void Install(Harmony harmony)
    {
        Type graph = typeof(SimulationGraph);
        var update = AccessTools.DeclaredMethod(graph, "Update", new[] { typeof(IReadOnlyList<SimulationLOD>) });
        _prepare = AccessTools.MethodDelegate<PrepareCluster>(AccessTools.DeclaredMethod(graph, "PrepareClusterForUpdateIfNecessary"));
        _validOrder = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(AccessTools.PropertyGetter(typeof(SimulationCluster), "HasValidUpdateOrder"));
        _validChunks = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(AccessTools.PropertyGetter(typeof(SimulationCluster), "HasValidChunks"));
        _clusters = AccessTools.FieldRefAccess<SimulationGraph, HashSet<SimulationCluster>>("Clusters");
        _byChunk = AccessTools.FieldRefAccess<SimulationGraph, Dictionary<GlobalChunkCoordinate, ScopedHashSet<SimulationCluster>>>("ClustersByChunk");
        _ready = AccessTools.FieldRefAccess<SimulationGraph, ConcurrentBag<SimulationCluster>>("ClustersToUpdate");
        _soon = AccessTools.FieldRefAccess<SimulationGraph, ConcurrentBag<SimulationCluster>>("ClustersToUpdateSoon");
        _version = AccessTools.FieldRefAccess<HashSet<SimulationCluster>, int>("_version");
        harmony.Patch(update, transpiler: new HarmonyMethod(typeof(ClusterUpdateSnapshots), nameof(ReuseGraphSnapshot)));
    }

    private static IEnumerable<CodeInstruction> ReuseGraphSnapshot(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var get = SymbolExtensions.GetMethodInfo(() => ScopedHashSet.Get((HashSet<SimulationCluster>)null!));
        var clusterField = AccessTools.DeclaredField(typeof(SimulationGraph), "Clusters");
        var prepare = AccessTools.DeclaredMethod(typeof(SimulationGraph), "PrepareClusterForUpdateIfNecessary");
        var setCount = AccessTools.PropertySetter(typeof(SimulationGraph), nameof(SimulationGraph.NumClustersThatNeedUpdateNow));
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
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(ClusterUpdateSnapshots), nameof(PrepareUpdates))) });
        return body;
    }

    private static void PrepareUpdates(SimulationGraph graph, IReadOnlyList<SimulationLOD> lods)
    {
        var update = graph.CurrentUpdate!.Value;
        var snapshot = Snapshots.GetValue(graph, static _ => new ClusterSnapshot());
        snapshot.Begin(_clusters(graph));
        var chunks = _byChunk(graph);
        var ready = _ready(graph);
        var soon = _soon(graph);
        using (new ScopedProfilerSample("PrepareClustersByLOD"))
        {
            for (int i = 0; i < lods.Count; i++)
            {
                SimulationLOD lod = lods[i];
                if (chunks.TryGetValue(lod.Chunk, out var chunk))
                    VisitChunk(chunk, snapshot, graph, lod, update, ready, soon);
            }
        }
        using (new ScopedProfilerSample("PrepareRemainingClusters"))
            snapshot.VisitRemaining(graph, update, ready, soon);
    }

    private static void VisitChunk(HashSet<SimulationCluster> chunk, ClusterSnapshot snapshot, SimulationGraph graph,
        SimulationLOD lod, SimulationUpdate update, ConcurrentBag<SimulationCluster> ready, ConcurrentBag<SimulationCluster> soon)
    {
        foreach (var cluster in chunk)
        {
            if (_validOrder(cluster) && _validChunks(cluster))
                continue;

            // 分裂或重索引会改变当前区块的集合，先保存原始顺序。
            using var copy = ScopedList<SimulationCluster>.Get();
            copy.AddRange(chunk);
            foreach (var item in copy)
                if (snapshot.Visit(item))
                    _prepare(graph, item, lod, update.EndTime, update.Strategy, ready, soon);
            return;
        }

        foreach (var cluster in chunk)
            if (snapshot.Visit(cluster))
                _prepare(graph, cluster, lod, update.EndTime, update.Strategy, ready, soon);
    }

    private sealed class ClusterSnapshot
    {
        private readonly Dictionary<SimulationCluster, int> _indices = new();
        private (SimulationCluster Cluster, int Visit)[] _ordered = Array.Empty<(SimulationCluster, int)>();
        private int _count;
        private int _sourceVersion;
        private int _visit;

        internal void Begin(HashSet<SimulationCluster> clusters)
        {
            int version = _version(clusters);
            if (_sourceVersion != version)
            {
                if (_ordered.Length < clusters.Count)
                    Array.Resize(ref _ordered, clusters.Count);
                else if (_count > clusters.Count)
                    Array.Clear(_ordered, clusters.Count, _count - clusters.Count);
                _indices.Clear();
                _count = 0;
                foreach (var cluster in clusters)
                {
                    _indices.Add(cluster, _count);
                    _ordered[_count++] = (cluster, 0);
                }
                _sourceVersion = version;
                _visit = 0;
            }
            if (_visit == int.MaxValue)
            {
                for (int i = 0; i < _count; i++)
                    _ordered[i].Visit = 0;
                _visit = 0;
            }
            _visit++;
        }

        internal bool Visit(SimulationCluster cluster)
        {
            if (!_indices.TryGetValue(cluster, out int index) || _ordered[index].Visit == _visit)
                return false;
            _ordered[index].Visit = _visit;
            return true;
        }

        internal void VisitRemaining(SimulationGraph graph, SimulationUpdate update,
            ConcurrentBag<SimulationCluster> ready, ConcurrentBag<SimulationCluster> soon)
        {
            SimulationLOD lowest = SimulationLOD.Lowest(default);
            for (int i = 0; i < _count; i++)
                if (_ordered[i].Visit != _visit)
                    _prepare(graph, _ordered[i].Cluster, lowest, update.EndTime, update.Strategy, ready, soon);
        }
    }
}
