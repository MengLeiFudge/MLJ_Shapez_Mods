using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.Map.Simulation;
using Game.Core.Map.Simulation.Clustering;
using HarmonyLib;
using SocketIndex = Core.Collections.MultiValueDictionary<Game.Core.Map.Simulation.SimulationConnectorSocket,
    Game.Core.Map.Simulation.Clustering.SimulationNodeConnector,
    System.Collections.Generic.List<Game.Core.Map.Simulation.Clustering.SimulationNodeConnector>>;

namespace Shapez2Performance;

internal static class FreeConnectorRegistration
{
    internal const string DisableArgument = "--mlj-perf-original-free-connector-registration";
    private const int MinimumCompactionSize = 4096;
    private static AccessTools.FieldRef<SimulationGraph, SocketIndex> _index = null!;
    [ThreadStatic] private static Pending? _pending;
    [ThreadStatic] internal static int Cancelled;

    internal static void Install(PatchBatch batch)
    {
        Type graph = typeof(SimulationGraph);
        Type patch = typeof(FreeConnectorRegistration);
        _index = AccessTools.FieldRefAccess<SimulationGraph, SocketIndex>(
            PatchGuard.RequireField(graph, "FreeConnectorsBySocket", typeof(SocketIndex)));
        MethodInfo disconnect = PatchGuard.RequireMethod(graph, "DisconnectNode",
            new[] { typeof(SimulationNode) }, typeof(void));
        MethodInfo find = PatchGuard.RequireMethod(graph, "FindConnectableNodes",
            new[] { typeof(SimulationNode), typeof(HashSet<SimulationNode>) }, typeof(void));
        MethodInfo connect = PatchGuard.RequireMethod(graph, "ConnectNode",
            new[] { typeof(SimulationNode) }, typeof(void));
        MethodInfo dispose = PatchGuard.RequireMethod(graph, nameof(SimulationGraph.Dispose),
            Type.EmptyTypes, typeof(void));

        PatchGuard.RequireBody(disconnect, "FreeConnectorsBySocket", "AddValue", "RemoveValue");
        PatchGuard.RequireBody(find, "FreeConnectorsBySocket");
        PatchGuard.RequireBody(connect, "FreeConnectorsBySocket");
        PatchGuard.RequireBody(dispose, "FreeConnectorsBySocket");

        batch.Patch(disconnect, transpiler: new HarmonyMethod(patch, nameof(DeferRegistration)));
        var flush = new HarmonyMethod(patch, nameof(FlushBeforeRead));
        foreach (MethodInfo reader in new[] { find, connect, dispose })
            batch.Patch(reader, prefix: flush);
    }

    private static IEnumerable<CodeInstruction> DeferRegistration(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        Replace(nameof(SocketIndex.AddValue), typeof(void), nameof(Add));
        Replace(nameof(SocketIndex.RemoveValue), typeof(bool), nameof(Remove));
        return body;

        void Replace(string name, Type returnType, string replacement)
        {
            var original = PatchGuard.RequireMethod(typeof(SocketIndex), name,
                new[] { typeof(SimulationConnectorSocket), typeof(SimulationNodeConnector) }, returnType);
            var calls = body.Where(op => op.Calls(original)).ToArray();
            if (calls.Length != 1)
                throw new InvalidOperationException($"找不到模拟节点断开时的 {name} 调用。");
            calls[0].opcode = OpCodes.Call;
            calls[0].operand = PatchGuard.RequireMethod(typeof(FreeConnectorRegistration), replacement,
                new[] { typeof(SocketIndex), typeof(SimulationConnectorSocket), typeof(SimulationNodeConnector) }, returnType);
        }
    }

    private static void Add(SocketIndex index, SimulationConnectorSocket socket, SimulationNodeConnector connector)
    {
        if (!BlueprintRemoval.IsBulkRemoval)
        {
            if (_pending != null)
                Flush();
            index.AddValue(socket, connector);
            return;
        }
        if (_pending is not { } pending || !ReferenceEquals(pending.Index, index))
        {
            Flush();
            _pending = pending = new Pending(index);
        }
        pending.Add(socket, connector);
    }

    private static bool Remove(SocketIndex index, SimulationConnectorSocket socket, SimulationNodeConnector connector)
    {
        if (_pending is not { } pending || !ReferenceEquals(pending.Index, index) || !pending.Cancel(socket, connector))
            return index.RemoveValue(socket, connector);
        Cancelled++;
        return true;
    }

    private static void FlushBeforeRead(SimulationGraph __instance)
    {
        if (_pending is { } pending && ReferenceEquals(pending.Index, _index(__instance)))
            pending.Flush();
    }

    internal static void Flush()
    {
        var pending = _pending;
        _pending = null;
        pending?.Flush();
    }

    private sealed class Pending
    {
        internal readonly SocketIndex Index;
        private readonly List<(SimulationConnectorSocket Socket, SimulationNodeConnector Connector)> _entries = new();
        private readonly Dictionary<SimulationNodeConnector, int> _offsets = new();

        internal Pending(SocketIndex index) => Index = index;

        internal void Add(SimulationConnectorSocket socket, SimulationNodeConnector connector)
        {
            if (_entries.Count >= MinimumCompactionSize && _offsets.Count <= _entries.Count / 2)
                Compact();
            if (!_offsets.TryAdd(connector, _entries.Count))
            {
                Flush();
                _offsets.Add(connector, _entries.Count);
            }
            _entries.Add((socket, connector));
        }

        internal bool Cancel(SimulationConnectorSocket socket, SimulationNodeConnector connector)
        {
            if (!_offsets.TryGetValue(connector, out int offset))
                return false;
            if (!_entries[offset].Socket.Equals(socket))
            {
                Flush();
                return false;
            }
            _offsets.Remove(connector);
            _entries[offset] = default;
            return true;
        }

        private void Compact()
        {
            int next = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry.Connector == SimulationNodeConnector.Invalid)
                    continue;
                _entries[next] = entry;
                _offsets[entry.Connector] = next++;
            }
            _entries.RemoveRange(next, _entries.Count - next);
        }

        internal void Flush()
        {
            if (_offsets.Count != 0)
            {
                // Keep registration order for sockets shared by several compatible connectors.
                foreach (var (socket, connector) in _entries)
                    if (connector != SimulationNodeConnector.Invalid)
                        Index.AddValue(socket, connector);
            }
            _entries.Clear();
            _offsets.Clear();
        }
    }
}
