using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Logging;
using Game.Core.Map.Simulation.Clustering;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ClearTraversalSet
{
    internal const string DisableArgument = "--mlj-perf-original-graph";
    private const int SparseCount = 32;
    private static readonly Predicate<SimulationNode> RemoveAll = static _ => true;

    internal static void Install(Harmony harmony, ManualLogSource log)
    {
        Type cluster = typeof(SimulationCluster);
        MethodInfo? reorder = AccessTools.DeclaredMethod(cluster, "RecomputeUpdateOrder");
        if (reorder?.GetParameters() is not { Length: 1 } parameters || !parameters[0].IsOut)
            throw new MissingMethodException(cluster.FullName, "RecomputeUpdateOrder");
        harmony.Patch(reorder, transpiler: new HarmonyMethod(typeof(ClearTraversalSet), nameof(ReplaceClear)));
        log.LogInfo("[graph traversal] 已启用。模拟簇排序时逐项清除稀疏的遍历集合。");
    }

    private static IEnumerable<CodeInstruction> ReplaceClear(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo clear = AccessTools.DeclaredMethod(typeof(HashSet<SimulationNode>), nameof(HashSet<SimulationNode>.Clear));
        int index = body.FindIndex(instruction => instruction.Calls(clear));
        if (index < 0 || body.Count(instruction => instruction.Calls(clear)) != 1)
            throw new InvalidOperationException("无法确认模拟簇排序中的集合清除指令。");
        body[index].opcode = OpCodes.Call;
        body[index].operand = AccessTools.DeclaredMethod(typeof(ClearTraversalSet), nameof(Clear));
        return body;
    }

    private static void Clear(HashSet<SimulationNode> visited)
    {
        // 原版复用集合。一条长路径扩容后，短路径每次 Clear 都会扫描桶数组。
        if (visited.Count <= SparseCount)
            visited.RemoveWhere(RemoveAll);
        else
            visited.Clear();
    }
}
