using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Core.Collections.Scoped;
using Game.Core.Map.Simulation.Clustering;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal sealed class ClusterTraversal
{
    internal const string DisableArgument = "--mlj-perf-original-graph-traversal";
    internal const string ArgumentsType = "Game.Core.Map.Simulation.Clustering.ClusterCreationArguments, Game.Core.Map.Simulation";
    private const byte Visiting = 1;
    private const byte Finished = 2;
    [ThreadStatic] private static ClusterTraversal? _scratch;

    private int[] _stack = new int[32];
    private int[] _outgoing = new int[8];
    private int[] _visiting = Array.Empty<int>();
    private byte[] _states = Array.Empty<byte>();
    private SimulationNode[] _result = Array.Empty<SimulationNode>();
    private int _stackCount;
    private int _resultCount;
    private bool _inUse;
    private bool NeedsSplit { get; set; }

    internal static void AddFastPath(List<CodeInstruction> body, ILGenerator generator, Type arguments)
    {
        Type patch = typeof(ClusterTraversal);
        Type cluster = typeof(SimulationCluster);
        FieldInfo order = PatchGuard.RequireField(cluster, "UpdateOrder", typeof(List<SimulationNode>));
        FieldInfo remaining = PatchGuard.RequireField(arguments, "Nodes", typeof(ScopedHashSet<SimulationNode>));
        ConstructorInfo constructor = PatchGuard.RequireConstructor(arguments, new[] { typeof(Ticks) });
        MethodInfo clusterTime = PatchGuard.RequireMethod(cluster, "get_ClusterTime", Type.EmptyTypes, typeof(Ticks));
        MethodInfo prepare = PatchGuard.RequireMethod(patch, nameof(Prepare), new[] { typeof(List<SimulationNode>) }, patch);
        MethodInfo needsSplit = PatchGuard.RequireMethod(patch, "get_NeedsSplit", Type.EmptyTypes, typeof(bool));
        MethodInfo commit = PatchGuard.RequireMethod(patch, nameof(Commit),
            new[] { typeof(List<SimulationNode>), typeof(ScopedHashSet<SimulationNode>) }, typeof(void));
        MethodInfo invalidChunks = PatchGuard.RequireMethod(cluster, "set_HasValidChunks", new[] { typeof(bool) }, typeof(void));
        MethodInfo validOrder = PatchGuard.RequireMethod(cluster, "set_HasValidUpdateOrder", new[] { typeof(bool) }, typeof(void));
        var traversal = generator.DeclareLocal(patch);
        var original = generator.DefineLabel();
        var commitPath = generator.DefineLabel();
        body[0].labels.Add(original);
        body.InsertRange(0, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldfld, order),
            new CodeInstruction(OpCodes.Call, prepare),
            new CodeInstruction(OpCodes.Stloc, traversal),
            new CodeInstruction(OpCodes.Ldloc, traversal),
            new CodeInstruction(OpCodes.Brfalse, original),
            new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Initobj, arguments),
            new CodeInstruction(OpCodes.Ldloc, traversal),
            new CodeInstruction(OpCodes.Call, needsSplit),
            new CodeInstruction(OpCodes.Brfalse, commitPath),
            new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Call, clusterTime),
            new CodeInstruction(OpCodes.Call, constructor),
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldc_I4_0),
            new CodeInstruction(OpCodes.Call, invalidChunks),
            new CodeInstruction(OpCodes.Ldloc, traversal).WithLabels(commitPath),
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldfld, order),
            new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Ldfld, remaining),
            new CodeInstruction(OpCodes.Call, commit),
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldc_I4_1),
            new CodeInstruction(OpCodes.Call, validOrder),
            new CodeInstruction(OpCodes.Ret),
        });
    }

    private static ClusterTraversal? Prepare(List<SimulationNode> order)
    {
        var scratch = _scratch ??= new ClusterTraversal();
        if (scratch._inUse)
            return null;

        int first = -1;
        int live = 0;
        for (int i = 0; i < order.Count; i++)
        {
            if (order[i] is not { } node)
                continue;
            // Keep the original indices stable until commit. Irregular or duplicate entries use the native traversal.
            if (node.UpdateIndex != i)
                return null;
            if (first < 0)
                first = i;
            live++;
        }

        scratch._inUse = true;
        bool ready = false;
        try
        {
            scratch._resultCount = 0;
            if (first >= 0 && !scratch.Traverse(order, first))
                return null;
            scratch.NeedsSplit = scratch._resultCount != live;
            ready = true;
            return scratch;
        }
        finally
        {
            scratch._inUse = false;
            if (!ready)
                Array.Clear(scratch._result, 0, scratch._resultCount);
        }
    }

    private bool Traverse(List<SimulationNode> order, int first)
    {
        int length = order.Count;
        if (_states.Length < length)
        {
            int size = Math.Max(length, Math.Max(32, _states.Length * 2));
            _states = new byte[size];
            _visiting = new int[size];
            _result = new SimulationNode[size];
        }
        else
            Array.Clear(_states, 0, length);
        int visitingCount = 0;
        _stackCount = 0;
        Push(first);
        while (_stackCount != 0)
        {
            int index = _stack[_stackCount - 1];
            if (_states[index] == Finished)
            {
                _stackCount--;
                continue;
            }
            SimulationNode node = order[index];
            var connectors = node.Connectors;
            if (_outgoing.Length < connectors.Count)
                _outgoing = new int[Math.Max(connectors.Count, _outgoing.Length * 2)];
            int outgoingCount = 0;
            bool blocked = false;
            for (int i = 0; i < connectors.Count; i++)
            {
                var edge = connectors[i];
                if (edge == SimulationNodeConnector.Invalid)
                    continue;
                var neighbor = edge.ConnectedNode;
                int target = neighbor.UpdateIndex;
                if ((uint)target >= (uint)length || !ReferenceEquals(order[target], neighbor))
                    return false;
                if (node.Simulation.GetConnector(i).UpdatePriority >= edge.ConnectedConnector.UpdatePriority)
                    _outgoing[outgoingCount++] = target;
                else if (_states[target] == 0)
                {
                    blocked = true;
                    Push(target);
                }
            }
            if (blocked)
            {
                if (_states[index] == 0)
                {
                    _states[index] = Visiting;
                    _visiting[visitingCount++] = index;
                }
                continue;
            }

            _stackCount--;
            _states[index] = Finished;
            _result[_resultCount++] = node;
            // Push unseen edges first, then visiting edges, exactly as the two native passes do.
            for (int i = 0; i < outgoingCount; i++)
                if (_states[_outgoing[i]] == 0)
                    Push(_outgoing[i]);
            if (visitingCount != 0)
            {
                for (int i = 0; i < outgoingCount; i++)
                    if (_states[_outgoing[i]] == Visiting)
                        Push(_outgoing[i]);
                for (int i = 0; i < visitingCount; i++)
                    if (_states[_visiting[i]] == Visiting)
                        _states[_visiting[i]] = 0;
                visitingCount = 0;
            }
        }
        return true;
    }

    private void Push(int index)
    {
        if (_stackCount == _stack.Length)
            Array.Resize(ref _stack, _stack.Length * 2);
        _stack[_stackCount++] = index;
    }

    private void Commit(List<SimulationNode> order, ScopedHashSet<SimulationNode>? remaining)
    {
        try
        {
            if (remaining != null)
                for (int i = 0; i < order.Count; i++)
                    if (_states[i] != Finished && order[i] is { } node)
                        remaining.Add(node);

            order.Clear();
            for (int i = 0; i < _resultCount; i++)
            {
                SimulationNode node = _result[i];
                node.UpdateIndex = i;
                order.Add(node);
            }
        }
        finally
        {
            Array.Clear(_result, 0, _resultCount);
        }
    }
}
