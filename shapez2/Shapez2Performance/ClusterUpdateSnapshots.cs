using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using Core.Collections.Scoped;
using Game.Core.Map.Simulation.Clustering;
using Game.Core.Map.Simulation;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ClusterUpdateSnapshots
{
    internal const string DisableArgument = "--mlj-perf-original-cluster-update-snapshots";
    private delegate void PrepareCluster(SimulationGraph graph, SimulationCluster cluster, SimulationLOD lod, Ticks endTime,
        ISimulationUpdateStrategy strategy, ConcurrentBag<SimulationCluster> ready, ConcurrentBag<SimulationCluster> soon);
    private static PrepareCluster _prepare = null!;
    private static Func<SimulationCluster, bool> _validOrder = null!;
    private static Func<SimulationCluster, bool> _validChunks = null!;

    internal static void Install(Harmony harmony)
    {
        var update = AccessTools.DeclaredMethod(typeof(SimulationGraph), "Update", new[] { typeof(IReadOnlyList<SimulationLOD>) });
        _prepare = AccessTools.MethodDelegate<PrepareCluster>(AccessTools.DeclaredMethod(typeof(SimulationGraph), "PrepareClusterForUpdateIfNecessary"));
        _validOrder = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(AccessTools.PropertyGetter(typeof(SimulationCluster), "HasValidUpdateOrder"));
        _validChunks = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(AccessTools.PropertyGetter(typeof(SimulationCluster), "HasValidChunks"));
        harmony.Patch(update, transpiler: new HarmonyMethod(typeof(ClusterUpdateSnapshots), nameof(FilterChunkSnapshot)));
    }

    private static IEnumerable<CodeInstruction> FilterChunkSnapshot(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var get = SymbolExtensions.GetMethodInfo(() => ScopedHashSet.Get((HashSet<SimulationCluster>)null!));
        var prepare = AccessTools.DeclaredMethod(typeof(SimulationGraph), "PrepareClusterForUpdateIfNecessary");
        int[] snapshots = Enumerable.Range(0, body.Count).Where(index => body[index].Calls(get)).ToArray();
        if (snapshots.Length != 2 || !body[snapshots[0] + 1].IsStloc())
            throw new InvalidOperationException("找不到模拟更新的全图和区块快照。");

        int start = snapshots[1] - 1;
        int call = body.FindIndex(start, op => op.Calls(prepare));
        if (start < 1 || !body[start].IsLdloc() || body[start - 1].operand is not Label after ||
            (body[start - 1].opcode != OpCodes.Brfalse && body[start - 1].opcode != OpCodes.Brfalse_S) ||
            call - start < 11)
            throw new InvalidOperationException("找不到可见区块的模拟更新循环。");

        int end = body.FindIndex(call, op => op.labels.Contains(after));
        var loop = end > call ? body.GetRange(start + 1, end - start - 1) : new();
        if (loop.Count == 0 || loop.Count(op => op.opcode == OpCodes.Endfinally) != 2 ||
            loop.SelectMany(op => op.blocks).Count(block => block.blockType == ExceptionBlockType.BeginExceptionBlock) != 2 ||
            loop.SelectMany(op => op.blocks).Any(block => block.blockType != ExceptionBlockType.BeginExceptionBlock &&
                block.blockType != ExceptionBlockType.BeginFinallyBlock && block.blockType != ExceptionBlockType.EndExceptionBlock) ||
            !body[call - 9].IsLdarg(0) || !body[call - 8].IsLdloc() || !body[call - 7].IsLdloc() ||
            !body[call - 6].IsLdloc() || !body[call - 5].IsLdloc() ||
            !body[call - 4].IsLdarg(0) || body[call - 3].opcode != OpCodes.Ldfld ||
            !body[call - 2].IsLdarg(0) || body[call - 1].opcode != OpCodes.Ldfld)
            throw new InvalidOperationException("可见区块模拟更新的参数或清理结构已改变。");

        var remaining = body[snapshots[0] + 1];
        OpCode load = remaining.opcode == OpCodes.Stloc_0 ? OpCodes.Ldloc_0 :
            remaining.opcode == OpCodes.Stloc_1 ? OpCodes.Ldloc_1 : remaining.opcode == OpCodes.Stloc_2 ? OpCodes.Ldloc_2 :
            remaining.opcode == OpCodes.Stloc_3 ? OpCodes.Ldloc_3 : remaining.opcode == OpCodes.Stloc_S ? OpCodes.Ldloc_S : OpCodes.Ldloc;
        var visit = new List<CodeInstruction> { new(load, remaining.operand) };
        visit.Add(body[call - 9].Clone());
        for (int i = call - 7; i < call; i++)
            visit.Add(body[i].Clone());
        visit.Add(new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(ClusterUpdateSnapshots), nameof(VisitChunk))));
        body.RemoveRange(start + 1, loop.Count);
        body.InsertRange(start + 1, visit);
        return body;
    }

    private static void VisitChunk(HashSet<SimulationCluster> chunk, ScopedHashSet<SimulationCluster> remaining,
        SimulationGraph graph, SimulationLOD lod, Ticks endTime, ISimulationUpdateStrategy strategy,
        ConcurrentBag<SimulationCluster> ready, ConcurrentBag<SimulationCluster> soon)
    {
        foreach (var cluster in chunk)
        {
            if (_validOrder(cluster) && _validChunks(cluster))
                continue;

            // Preparing a dirty cluster can edit the chunk index while it is being visited.
            using var snapshot = ScopedList<SimulationCluster>.Get();
            snapshot.AddRange(chunk);
            foreach (var item in snapshot)
                if (remaining.Remove(item))
                    _prepare(graph, item, lod, endTime, strategy, ready, soon);
            return;
        }

        foreach (var cluster in chunk)
            if (remaining.Remove(cluster))
                _prepare(graph, cluster, lod, endTime, strategy, ready, soon);
    }
}
