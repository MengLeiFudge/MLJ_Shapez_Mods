using Game.Core.Serialization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Events;
using Core.Events.Logging;
using Core.Logging;
using Game.Core.Map.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SignalNetworkPlacement
{
    internal const string DisableArgument = "--mlj-perf-original-signal-network-placement";
    private const int MinimumBuildings = 128;
    [ThreadStatic] private static HashSet<ConnectableSignalNetwork>? _fresh;
    private delegate void Create(SignalNetworkSystem system, in SignalNetworkJunction junction);
    private delegate void Add(SignalNetworkSystem system, in SignalNetworkJunction junction, ConnectableSignalNetwork network);
    private static Create _create = null!;
    private static Add _add = null!;
    private static Func<SignalNetworkSystem, ConnectableSignalNetwork> _make = null!;
    private static AccessTools.FieldRef<SignalNetworkSystem, MultiRegisterEvent<IConnectableSimulation>> _created = null!;
    private static AccessTools.FieldRef<SignalNetworkSystem, ILogger> _logger = null!;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(SignalNetworkPlacement);
        Type system = typeof(SignalNetworkSystem);
        var action = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(ActionModifyBuildings), "ExecuteInternal", new[] { typeof(IInteractionMode), typeof(IPlayerAction).MakeByRefType() }, typeof(void)), "CreateReversePlacement", "TryPlaceBuilding", "ApplySerializedState");
        var restore = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(MapSerializer), "<Deserialize_NEW>b__19_0", new[] { typeof(BinaryStringLUTSerializationVisitor) }, typeof(void)), "ReadInt_4", "IslandLayoutSerializer.Deserialize");
        var building = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(SignalNetworkSystem), nameof(SignalNetworkSystem.BuildingWasAdded), new[] { typeof(BuildingInstance).MakeByRefType(), typeof(IReadOnlyMapLayout) }, typeof(void)), "TryGetJunctions", "MergeNetworks", "OnSimulationCreated");
        _create = AccessTools.MethodDelegate<Create>(PatchGuard.RequireMethod(system, "CreateNetwork", new[] { typeof(SignalNetworkJunction).MakeByRefType() }, typeof(void)));
        _add = AccessTools.MethodDelegate<Add>(PatchGuard.RequireMethod(system, "AddToNetwork", new[] { typeof(SignalNetworkJunction).MakeByRefType(), typeof(ConnectableSignalNetwork) }, typeof(void)));
        _make = AccessTools.MethodDelegate<Func<SignalNetworkSystem, ConnectableSignalNetwork>>(PatchGuard.RequireMethod(system, "CreateNetwork", Type.EmptyTypes, typeof(ConnectableSignalNetwork)));
        _created = AccessTools.FieldRefAccess<SignalNetworkSystem, MultiRegisterEvent<IConnectableSimulation>>(
            PatchGuard.RequireField(typeof(SignalNetworkSystem), "OnSimulationCreated", typeof(MultiRegisterEvent<IConnectableSimulation>)));
        _logger = AccessTools.FieldRefAccess<SignalNetworkSystem, ILogger>(
            PatchGuard.RequireField(typeof(SignalNetworkSystem), "Logger", typeof(ILogger)));
        var begin = PatchGuard.RequireOwnedHook(patch, nameof(Begin));
        var end = PatchGuard.RequireOwnedHook(patch, nameof(End));
        var merge = PatchGuard.RequireOwnedHook(patch, nameof(MergeNewNetworksBySize));
        batch.Patch(action, prefix: new HarmonyMethod(begin), finalizer: new HarmonyMethod(end));
        batch.Patch(building, transpiler: new HarmonyMethod(merge));
        batch.Patch(restore, prefix: new HarmonyMethod(patch, nameof(BeginRestore)), finalizer: new HarmonyMethod(end));
    }

    private static void Begin(ActionModifyBuildings __instance, bool ___UseBunchEditMode, out HashSet<ConnectableSignalNetwork>? __state)
    {
        __state = _fresh;
        _fresh = null;
        var data = __instance.Data;
        if (!___UseBunchEditMode || data.Delete.Count != 0 || data.Place.Count < MinimumBuildings)
            return;

        // Branching wires can repeatedly join large fragments while a dense grid is built.
        int branches = 0;
        foreach (PlaceBuildingPayload building in data.Place)
        {
            if (building.Definition is BuildingDefinition definition &&
                definition.ConnectorData.BuildingConnectorsOfType<BuildingSignalJunction>().Count >= 3 &&
                ++branches == MinimumBuildings)
            {
                _fresh = new();
                return;
            }
        }
    }

    private static void BeginRestore(out HashSet<ConnectableSignalNetwork>? __state)
    {
        __state = _fresh;
        _fresh = new();
    }

    private static void End(HashSet<ConnectableSignalNetwork>? __state) => _fresh = __state;

    private static IEnumerable<CodeInstruction> MergeNewNetworksBySize(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var create = PatchGuard.RequireMethod(typeof(SignalNetworkSystem), "CreateNetwork", new[] { typeof(SignalNetworkJunction).MakeByRefType() }, typeof(void));
        var first = SymbolExtensions.GetMethodInfo(() => Enumerable.First((IEnumerable<ConnectableSignalNetwork>)null!));
        ReplaceCall(create, nameof(CreateAndTrack));
        ReplaceCall(first, nameof(SelectNetwork));
        return body;

        void ReplaceCall(MethodInfo original, string replacement)
        {
            CodeInstruction[] calls = body.Where(op => op.Calls(original)).ToArray();
            if (calls.Length != 1)
                throw new InvalidOperationException($"找不到信号线路放置中的 {original.Name} 调用。");
            calls[0].opcode = OpCodes.Call;
            calls[0].operand = PatchGuard.RequireOwnedHook(typeof(SignalNetworkPlacement), replacement);
        }
    }

    private static void CreateAndTrack(SignalNetworkSystem system, in SignalNetworkJunction junction)
    {
        if (_fresh == null)
        {
            _create(system, in junction);
            return;
        }

        var network = _make(system);
        _add(system, in junction, network);
        _fresh.Add(network);
        _created(system).InvokeSafe(network, _logger(system));
    }

    private static ConnectableSignalNetwork SelectNetwork(HashSet<ConnectableSignalNetwork> networks)
    {
        using var candidates = networks.GetEnumerator();
        if (!candidates.MoveNext())
            throw new InvalidOperationException("找不到相邻信号线路。");
        var first = candidates.Current;
        if (_fresh == null || networks.Count == 1)
            return first;

        var largest = first;
        bool allFresh = _fresh.Contains(first);
        while (candidates.MoveNext())
        {
            var candidate = candidates.Current;
            allFresh &= _fresh.Contains(candidate);
            if (candidate.Junctions.Count > largest.Junctions.Count)
                largest = candidate;
        }
        // Once a new network connects to an existing circuit, keep the native merge order.
        if (!allFresh)
        {
            foreach (var network in networks)
                _fresh.Remove(network);
            return first;
        }
        foreach (var network in networks)
            if (!ReferenceEquals(network, largest))
                _fresh.Remove(network);
        return largest;
    }
}
