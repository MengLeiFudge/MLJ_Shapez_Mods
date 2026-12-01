using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Collections.Scoped;
using Game.Core.Map.Simulation.Clustering;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ClearTraversalSet
{
    internal const string DisableArgument = "--mlj-perf-original-graph";
    internal const string OriginalScratchDisposeArgument = "--mlj-perf-original-graph-scratch-disposal";
    internal const string OriginalSingleNodeArgument = "--mlj-perf-original-graph-single-node";
    private const int SparseCount = 32;
    private static readonly Predicate<SimulationNode> RemoveAll = static _ => true;

    internal static void Install(Harmony harmony, PerformanceLog log)
    {
        Type cluster = typeof(SimulationCluster);
        MethodInfo? reorder = AccessTools.DeclaredMethod(cluster, "RecomputeUpdateOrder");
        if (reorder?.GetParameters() is not { Length: 1 } parameters || !parameters[0].IsOut)
            throw new MissingMethodException(cluster.FullName, "RecomputeUpdateOrder");
        harmony.Patch(reorder, transpiler: new HarmonyMethod(typeof(ClearTraversalSet), nameof(ReplaceClear)));
        log.LogInfo("[graph traversal] 已启用模拟簇排序优化。");
    }

    private static IEnumerable<CodeInstruction> ReplaceClear(IEnumerable<CodeInstruction> instructions,
        ILGenerator generator, MethodBase original)
    {
        var body = instructions.ToList();
        string[] args = Environment.GetCommandLineArgs();
        MethodInfo clear = AccessTools.DeclaredMethod(typeof(HashSet<SimulationNode>), nameof(HashSet<SimulationNode>.Clear));
        int index = body.FindIndex(instruction => instruction.Calls(clear));
        if (index < 0 || body.Count(instruction => instruction.Calls(clear)) != 1)
            throw new InvalidOperationException("无法确认模拟簇排序中的集合清除指令。");
        body[index].opcode = OpCodes.Call;
        body[index].operand = AccessTools.DeclaredMethod(typeof(ClearTraversalSet), nameof(Clear));
        if (!args.Contains(OriginalScratchDisposeArgument, StringComparer.Ordinal))
        {
            var locals = original.GetMethodBody()?.LocalVariables;
            if (locals == null || locals.Count < 3 || locals[1].LocalType != typeof(ScopedHashSet<SimulationNode>) ||
                locals[2].LocalType != typeof(ScopedHashSet<SimulationNode>))
                throw new InvalidOperationException("模拟簇排序的临时集合类型已改变。");
            var dispose = AccessTools.DeclaredMethod(typeof(IDisposable), nameof(IDisposable.Dispose));
            int changed = 0;
            for (int i = 1; i < body.Count; i++)
            {
                if (!body[i].Calls(dispose) || (body[i - 1].opcode != OpCodes.Ldloc_1 && body[i - 1].opcode != OpCodes.Ldloc_2))
                    continue;
                body[i].opcode = OpCodes.Call;
                body[i].operand = AccessTools.DeclaredMethod(typeof(ClearTraversalSet), nameof(DisposeSparse));
                changed++;
            }
            if (changed != 2)
                throw new InvalidOperationException("找不到模拟簇排序的两个临时集合。");
        }
        if (!args.Contains(ClusterTraversal.DisableArgument, StringComparer.Ordinal))
            ClusterTraversal.AddFastPath(body, generator, original.GetParameters()[0].ParameterType.GetElementType()!);
        if (!args.Contains(OriginalSingleNodeArgument, StringComparer.Ordinal))
        {
            var order = AccessTools.DeclaredField(typeof(SimulationCluster), "UpdateOrder");
            var valid = AccessTools.PropertySetter(typeof(SimulationCluster), "HasValidUpdateOrder");
            var argsType = original.GetParameters()[0].ParameterType.GetElementType();
            var originalBody = generator.DefineLabel();
            body[0].labels.Add(originalBody);
            body.InsertRange(0, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, order),
                CodeInstruction.Call(typeof(ClearTraversalSet), nameof(KeepSingleNode)),
                new CodeInstruction(OpCodes.Brfalse, originalBody),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldc_I4_1),
                new CodeInstruction(OpCodes.Call, valid),
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Initobj, argsType),
                new CodeInstruction(OpCodes.Ret),
            });
        }
        return body;
    }

    private static bool KeepSingleNode(List<SimulationNode> order)
    {
        if (order.Count != 1 || order[0] is not { NumConnections: 0 } node)
            return false;
        // Keep the native index and list version updates for a one-node traversal.
        node.UpdateIndex = 0;
        order.Clear();
        order.Add(node);
        return true;
    }

    private static void DisposeSparse(ScopedHashSet<SimulationNode> visited)
    {
        if (visited.Count <= SparseCount)
            visited.RemoveWhere(RemoveAll);
        visited.Dispose();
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
