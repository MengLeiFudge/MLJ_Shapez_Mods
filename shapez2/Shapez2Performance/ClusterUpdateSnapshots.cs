using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using Core.Collections.Scoped;
using Game.Core.Map.Simulation.Clustering;
using Game.Core.Map.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ClusterUpdateSnapshots
{
    internal const string DisableArgument = "--mlj-perf-original-cluster-update-snapshots";

    internal static void Install(Harmony harmony)
    {
        var update = AccessTools.DeclaredMethod(typeof(SimulationGraph), "Update", new[] { typeof(IReadOnlyList<SimulationLOD>) });
        harmony.Patch(update, transpiler: new HarmonyMethod(typeof(ClusterUpdateSnapshots), nameof(FilterChunkSnapshot)));
    }

    private static IEnumerable<CodeInstruction> FilterChunkSnapshot(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var get = SymbolExtensions.GetMethodInfo(() => ScopedHashSet.Get((HashSet<SimulationCluster>)null!));
        int[] snapshots = Enumerable.Range(0, body.Count).Where(index => body[index].Calls(get)).ToArray();
        if (snapshots.Length != 2 || snapshots[0] + 1 >= snapshots[1] ||
            !body[snapshots[0] + 1].IsStloc())
            throw new InvalidOperationException("找不到模拟更新的全图和区块快照。");

        var remaining = body[snapshots[0] + 1];
        OpCode load;
        if (remaining.opcode == OpCodes.Stloc_0) load = OpCodes.Ldloc_0;
        else if (remaining.opcode == OpCodes.Stloc_1) load = OpCodes.Ldloc_1;
        else if (remaining.opcode == OpCodes.Stloc_2) load = OpCodes.Ldloc_2;
        else if (remaining.opcode == OpCodes.Stloc_3) load = OpCodes.Ldloc_3;
        else if (remaining.opcode == OpCodes.Stloc_S) load = OpCodes.Ldloc_S;
        else load = OpCodes.Ldloc;

        var filter = body[snapshots[1]];
        var loadRemaining = new CodeInstruction(load, remaining.operand).MoveLabelsFrom(filter).MoveBlocksFrom(filter);
        filter.operand = AccessTools.DeclaredMethod(typeof(ClusterUpdateSnapshots), nameof(SnapshotRemaining));
        body.Insert(snapshots[1], loadRemaining);
        return body;
    }

    private static ScopedHashSet<SimulationCluster> SnapshotRemaining(HashSet<SimulationCluster> chunk,
        ScopedHashSet<SimulationCluster> remaining)
    {
        // Preparing a cluster can modify the chunk index. Keep a snapshot, but omit clusters already visited in this tick.
        var copy = ScopedHashSet<SimulationCluster>.Get();
        foreach (var cluster in chunk)
            if (remaining.Contains(cluster))
                copy.Add(cluster);
        return copy;
    }
}
