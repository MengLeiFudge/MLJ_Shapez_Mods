using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Content.Features.Signals.Conductor;
using Game.Core.Coordinates;
using Game.Core.Signals;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SignalConnectorIndex
{
    internal const string DisableArgument = "--mlj-perf-original-signal-connector-index";
    private const int MinimumPorts = 128;
    private delegate void ChangePort(ConnectableSignalNetwork network, in GlobalTilePivot pivot);
    private static ChangePort _add = null!;
    private static ChangePort _remove = null!;
    private static AccessTools.FieldRef<ConnectableSignalNetwork, List<SignalNetworkConnector>> _connectors = null!;
    private static AccessTools.FieldRef<ConnectableSignalNetwork, SignalNetworkSimulation> _simulation = null!;
    private static AccessTools.FieldRef<SignalNetworkSimulation, List<SignalConductorInput>> _receivers = null!;
    private static AccessTools.FieldRef<SignalNetworkSimulation, List<SignalConductorOutput>> _providers = null!;
    private static readonly ConditionalWeakTable<ConnectableSignalNetwork, Dictionary<GlobalTilePivot, int>> Ports = new();

    internal static void Install(Harmony harmony)
    {
        Type network = typeof(ConnectableSignalNetwork);
        Type patch = typeof(SignalConnectorIndex);
        _add = AccessTools.MethodDelegate<ChangePort>(AccessTools.DeclaredMethod(network, "AddConnectionPivot"));
        _remove = AccessTools.MethodDelegate<ChangePort>(AccessTools.DeclaredMethod(network, "RemoveConnectionPivot"));
        _connectors = AccessTools.FieldRefAccess<ConnectableSignalNetwork, List<SignalNetworkConnector>>("Connectors");
        _simulation = AccessTools.FieldRefAccess<ConnectableSignalNetwork, SignalNetworkSimulation>("NetworkSimulation");
        _receivers = AccessTools.FieldRefAccess<SignalNetworkSimulation, List<SignalConductorInput>>("ReceiverConductors");
        _providers = AccessTools.FieldRefAccess<SignalNetworkSimulation, List<SignalConductorOutput>>("ProviderConductors");
        var add = AccessTools.DeclaredMethod(network, nameof(ConnectableSignalNetwork.AddJunction));
        var remove = AccessTools.DeclaredMethod(network, nameof(ConnectableSignalNetwork.RemoveJunction));
        var clear = AccessTools.DeclaredMethod(network, nameof(ConnectableSignalNetwork.Clear));
        var dispose = AccessTools.DeclaredMethod(network, nameof(ConnectableSignalNetwork.Dispose));
        var wrap = new HarmonyMethod(patch, nameof(TrackPorts));
        var reset = new HarmonyMethod(patch, nameof(Reset));
        try
        {
            harmony.Patch(add, transpiler: wrap);
            harmony.Patch(remove, transpiler: wrap);
            harmony.Patch(clear, prefix: reset);
            harmony.Patch(dispose, prefix: reset);
        }
        catch
        {
            harmony.Unpatch(add, wrap.method);
            harmony.Unpatch(remove, wrap.method);
            harmony.Unpatch(clear, reset.method);
            harmony.Unpatch(dispose, reset.method);
            throw;
        }
    }

    private static IEnumerable<CodeInstruction> TrackPorts(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var body = instructions.ToList();
        bool adding = __originalMethod.Name == nameof(ConnectableSignalNetwork.AddJunction);
        var original = AccessTools.DeclaredMethod(typeof(ConnectableSignalNetwork), adding ? "AddConnectionPivot" : "RemoveConnectionPivot");
        var calls = body.Where(op => op.Calls(original)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到信号线路的端口更新调用。");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = AccessTools.DeclaredMethod(typeof(SignalConnectorIndex), adding ? nameof(Add) : nameof(Remove));
        return body;
    }

    private static void Reset(ConnectableSignalNetwork __instance) => Ports.Remove(__instance);

    private static void Add(ConnectableSignalNetwork network, in GlobalTilePivot pivot)
    {
        var counterpart = pivot.CounterpartConnector();
        if (!UpdatePort(network, counterpart, pivot))
            _add(network, in pivot);
    }

    private static void Remove(ConnectableSignalNetwork network, in GlobalTilePivot pivot)
    {
        if (!UpdatePort(network, pivot, pivot.CounterpartConnector()))
            _remove(network, in pivot);
    }

    private static bool UpdatePort(ConnectableSignalNetwork network, GlobalTilePivot target, GlobalTilePivot appended)
    {
        var connectors = _connectors(network);
        if (!Ports.TryGetValue(network, out var index))
        {
            if (connectors.Count < MinimumPorts)
                return false;
            index = new Dictionary<GlobalTilePivot, int>(connectors.Count);
            for (int i = 0; i < connectors.Count; i++)
                if (!index.TryAdd(connectors[i].Pivot, i))
                    return false;
            Ports.Add(network, index);
        }
        if (index.Count != connectors.Count)
        {
            Ports.Remove(network);
            return false;
        }

        var simulation = _simulation(network);
        if (index.TryGetValue(target, out int position))
        {
            int last = connectors.Count - 1;
            if ((uint)position > (uint)last || connectors[position].Pivot != target ||
                simulation.NumSignalReceivers != connectors.Count || simulation.NumSignalProviders != connectors.Count)
            {
                Ports.Remove(network);
                return false;
            }

            // Keep each connector paired with its own conductors. Signal merging is order independent.
            index.Remove(target);
            if (position != last)
            {
                var receivers = _receivers(simulation);
                var providers = _providers(simulation);
                connectors[position] = connectors[last];
                receivers[position] = receivers[last];
                providers[position] = providers[last];
                index[connectors[position].Pivot] = position;
            }
            connectors.RemoveAt(last);
            simulation.RemoveConductor(last);
            return true;
        }
        if (index.ContainsKey(appended))
        {
            Ports.Remove(network);
            return false;
        }

        int next = connectors.Count;
        simulation.AddConductor();
        connectors.Add(new SignalNetworkConnector(simulation.GetSignalReceiver(next), simulation.GetSignalProvider(next), in appended));
        index.Add(appended, next);
        return true;
    }
}
