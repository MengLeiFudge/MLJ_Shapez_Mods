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

    internal static void Install(PatchBatch batch)
    {
        Type cluster = typeof(SimulationCluster);
        Type arguments = PatchGuard.RequireType(ClusterTraversal.ArgumentsType);
        MethodInfo reorder = PatchGuard.RequireMethod(cluster, "RecomputeUpdateOrder",
            new[] { arguments.MakeByRefType() }, typeof(void));
        if (!reorder.GetParameters()[0].IsOut)
            throw new MissingMethodException(cluster.FullName, "RecomputeUpdateOrder");

        batch.Patch(PatchGuard.RequireBody(reorder, "get_ClusterTime", "get_Count", "Add", "Clear"),
            transpiler: new HarmonyMethod(typeof(ClearTraversalSet), nameof(ReplaceClear)));
        MethodInfo prepare = PatchGuard.RequireMethod(typeof(SimulationGraph), "PrepareClustersConnectableToNewNodeForModification",
            new[] { typeof(SimulationNode) }, typeof(void));
        batch.Patch(PatchGuard.RequireBody(prepare, "FindConnectableNodes", "ValidateCluster", "Dispose"),
            transpiler: new HarmonyMethod(typeof(ClearTraversalSet), nameof(SkipEmptyNeighbors)));
    }

    private static IEnumerable<CodeInstruction> SkipEmptyNeighbors(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = instructions.ToList();
        MethodInfo find = PatchGuard.RequireMethod(typeof(SimulationGraph), "FindConnectableNodes",
            new[] { typeof(SimulationNode), typeof(HashSet<SimulationNode>) }, typeof(void));
        int at = body.FindIndex(op => op.Calls(find));
        if (at < 1 || at + 1 >= body.Count || at != body.FindLastIndex(op => op.Calls(find)) || !body[at - 1].IsLdloc() ||
            body[at + 1].operand is not MethodInfo get || get.DeclaringType != typeof(ScopedHashSet<SimulationCluster>) ||
            get.Name != "Get" || body[^1].opcode != OpCodes.Ret || body[^1].blocks.Count != 0)
            throw new InvalidOperationException("模拟节点邻接集合的构建顺序已改变。");

        // 没有相邻节点时省去第二个集合。leave 仍执行原版 finally，归还节点集合。
        var populated = generator.DefineLabel();
        var done = generator.DefineLabel();
        body[at + 1].labels.Add(populated);
        body[^1].labels.Add(done);
        body.InsertRange(at + 1, new[]
        {
            body[at - 1].Clone(),
            new CodeInstruction(OpCodes.Callvirt, PatchGuard.RequireProperty(typeof(HashSet<SimulationNode>), "Count", typeof(int)).GetMethod!),
            new CodeInstruction(OpCodes.Brtrue, populated),
            new CodeInstruction(OpCodes.Leave, done),
        });
        return body;
    }

    private static IEnumerable<CodeInstruction> ReplaceClear(IEnumerable<CodeInstruction> instructions,
        ILGenerator generator, MethodBase original)
    {
        var body = instructions.ToList();
        string[] args = Environment.GetCommandLineArgs();
        MethodInfo clear = PatchGuard.RequireMethod(typeof(HashSet<SimulationNode>), nameof(HashSet<SimulationNode>.Clear),
            Type.EmptyTypes, typeof(void));
        MethodInfo compact = PatchGuard.RequireMethod(typeof(ClearTraversalSet), nameof(Clear),
            new[] { typeof(HashSet<SimulationNode>) }, typeof(void));
        int index = body.FindIndex(instruction => instruction.Calls(clear));
        if (index < 0 || body.Count(instruction => instruction.Calls(clear)) != 1)
            throw new InvalidOperationException("无法确认模拟簇排序中的集合清除指令。");
        body[index].opcode = OpCodes.Call;
        body[index].operand = compact;
        if (!args.Contains(OriginalScratchDisposeArgument, StringComparer.Ordinal))
        {
            var locals = original.GetMethodBody()?.LocalVariables;
            if (locals == null || locals.Count < 3 || locals[1].LocalType != typeof(ScopedHashSet<SimulationNode>) ||
                locals[2].LocalType != typeof(ScopedHashSet<SimulationNode>))
                throw new InvalidOperationException("模拟簇排序的临时集合类型已改变。");
            MethodInfo dispose = PatchGuard.RequireMethod(typeof(IDisposable), nameof(IDisposable.Dispose),
                Type.EmptyTypes, typeof(void));
            MethodInfo disposeSparse = PatchGuard.RequireMethod(typeof(ClearTraversalSet), nameof(DisposeSparse),
                new[] { typeof(ScopedHashSet<SimulationNode>) }, typeof(void));
            int changed = 0;
            for (int i = 1; i < body.Count; i++)
            {
                if (!body[i].Calls(dispose) || (body[i - 1].opcode != OpCodes.Ldloc_1 && body[i - 1].opcode != OpCodes.Ldloc_2))
                    continue;
                body[i].opcode = OpCodes.Call;
                body[i].operand = disposeSparse;
                changed++;
            }
            if (changed != 2)
                throw new InvalidOperationException("找不到模拟簇排序的两个临时集合。");
        }
        if (!args.Contains(ClusterTraversal.DisableArgument, StringComparer.Ordinal))
            ClusterTraversal.AddFastPath(body, generator, original.GetParameters()[0].ParameterType.GetElementType()!);
        if (!args.Contains(OriginalSingleNodeArgument, StringComparer.Ordinal))
        {
            FieldInfo order = PatchGuard.RequireField(typeof(SimulationCluster), "UpdateOrder", typeof(List<SimulationNode>));
            MethodInfo valid = PatchGuard.RequireMethod(typeof(SimulationCluster), "set_HasValidUpdateOrder",
                new[] { typeof(bool) }, typeof(void));
            MethodInfo keepSingle = PatchGuard.RequireMethod(typeof(ClearTraversalSet), nameof(KeepSingleNode),
                new[] { typeof(List<SimulationNode>) }, typeof(bool));
            var argsType = original.GetParameters()[0].ParameterType.GetElementType();
            var originalBody = generator.DefineLabel();
            body[0].labels.Add(originalBody);
            body.InsertRange(0, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, order),
                new CodeInstruction(OpCodes.Call, keepSingle),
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
