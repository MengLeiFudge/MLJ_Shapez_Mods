using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using Game.Core.Map.Simulation.Clustering;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PlatformClusterSplit
{
    internal const string DisableArgument = "--mlj-perf-original-platform-cluster-split";
    internal static bool Enabled { get; private set; }
    [ThreadStatic] private static bool _preparingComponents;
    private const int MinimumNodes = 128;
    private const int MinimumBatchNodes = 2048;
    private static Func<SimulationCluster, bool> _hasValidOrder = null!;
    private static AccessTools.FieldRef<SimulationCluster, List<SimulationNode>> _updateOrder = null!;
    private static Func<SimulationGraph, Ticks, SimulationCluster> _createCluster = null!;
    private static Action<SimulationGraph, SimulationCluster> _prepareCluster = null!;
    private static Action<SimulationGraph, SimulationCluster> _addToChunkLookup = null!;

    internal static void Install(Harmony harmony)
    {
        Type graph = typeof(SimulationGraph);
        Type cluster = typeof(SimulationCluster);
        _hasValidOrder = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(AccessTools.PropertyGetter(cluster, "HasValidUpdateOrder"));
        _updateOrder = AccessTools.FieldRefAccess<SimulationCluster, List<SimulationNode>>("UpdateOrder");
        _createCluster = AccessTools.MethodDelegate<Func<SimulationGraph, Ticks, SimulationCluster>>(
            AccessTools.DeclaredMethod(graph, "CreateCluster", new[] { typeof(Ticks) }));
        _prepareCluster = AccessTools.MethodDelegate<Action<SimulationGraph, SimulationCluster>>(
            AccessTools.DeclaredMethod(graph, "PrepareClusterForUpdate", new[] { cluster }));
        var addToChunkLookup = AccessTools.DeclaredMethod(graph, "AddToChunkLookup", new[] { cluster });
        _addToChunkLookup = AccessTools.MethodDelegate<Action<SimulationGraph, SimulationCluster>>(addToChunkLookup);
        Type patch = typeof(PlatformClusterSplit);
        harmony.Patch(AccessTools.DeclaredMethod(graph, "FinalizeBunchEditMode"),
            transpiler: new HarmonyMethod(patch, nameof(PrepareAtBatchCommit)));
        harmony.Patch(AccessTools.DeclaredMethod(graph, "PrepareClusterForUpdate", new[] { cluster }),
            prefix: new HarmonyMethod(patch, nameof(PrepareIfSplit)));
        Enabled = true;
    }

    private static IEnumerable<CodeInstruction> PrepareAtBatchCommit(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var add = AccessTools.DeclaredMethod(typeof(SimulationGraph), "AddToChunkLookup", new[] { typeof(SimulationCluster) });
        var calls = body.Where(op => op.Calls(add)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到模拟图批次提交时的区块登记调用。");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = AccessTools.DeclaredMethod(typeof(PlatformClusterSplit), nameof(IndexAndSplitBatch));
        return body;
    }

    private static void IndexAndSplitBatch(SimulationGraph graph, SimulationCluster cluster)
    {
        _addToChunkLookup(graph, cluster);
        // A large restore may group independent machines into one cluster until the next simulation update.
        if (_updateOrder(cluster).Count >= MinimumBatchNodes)
            TryPrepare(graph, cluster);
    }

    private static bool PrepareIfSplit(SimulationGraph __instance, SimulationCluster __0) =>
        _preparingComponents || !TryPrepare(__instance, __0);

    internal static void Prepare(SimulationGraph graph, SimulationCluster cluster) => TryPrepare(graph, cluster);

    private static bool TryPrepare(SimulationGraph graph, SimulationCluster cluster)
    {
        if (_hasValidOrder(cluster) || cluster.ClusterTime != graph.SimulationTime)
            return false;
        List<SimulationNode> order = _updateOrder(cluster);
        if (order.Count < MinimumNodes)
            return false;

        var parents = new int[order.Count];
        int components = 0;
        int firstLive = -1;
        for (int i = 0; i < order.Count; i++)
            parents[i] = i;
        for (int i = 0; i < order.Count; i++)
        {
            SimulationNode node = order[i];
            if (node == null)
                continue;
            if (node.UpdateIndex != i || node.Cluster != cluster)
                return false;
            if (firstLive < 0)
                firstLive = i;
            components++;
            foreach (SimulationNodeConnector connector in node.Connectors)
            {
                SimulationNode neighbor = connector.ConnectedNode;
                if (neighbor == null)
                    continue;
                int j = neighbor.UpdateIndex;
                if (neighbor.Cluster != cluster || (uint)j >= (uint)order.Count || order[j] != neighbor)
                    return false;
                int a = Root(parents, i);
                int b = Root(parents, j);
                if (a != b)
                {
                    parents[Math.Max(a, b)] = Math.Min(a, b);
                    components--;
                }
            }
        }
        if (components <= 1)
            return false;

        SimulationNode[] previous = order.ToArray();
        var groups = new SimulationCluster?[previous.Length];
        groups[firstLive] = cluster;
        order.Clear();
        for (int i = 0; i < previous.Length; i++)
        {
            if (previous[i] == null)
                continue;
            int root = Root(parents, i);
            SimulationCluster group = groups[root] ??= _createCluster(graph, cluster.ClusterTime);
            group.AddNodeFast(previous[i]);
        }
        // Keep the native update order and chunk indexing for each connected group.
        _preparingComponents = true;
        try
        {
            foreach (SimulationCluster? group in groups)
                if (group != null)
                    _prepareCluster(graph, group);
        }
        finally
        {
            _preparingComponents = false;
        }
        return true;
    }

    private static int Root(int[] parents, int index)
    {
        while (parents[index] != index)
        {
            parents[index] = parents[parents[index]];
            index = parents[index];
        }
        return index;
    }
}
