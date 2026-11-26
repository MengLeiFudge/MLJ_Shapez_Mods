using System;
using System.Collections.Generic;
using System.Reflection;
using Core.Events;
using Core.Events.Logging;
using Core.Logging;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SignalNetworkRemoval
{
    internal const string DisableArgument = "--mlj-perf-original-signal-network-removal";
    private const int MinimumJunctions = 128;
    [ThreadStatic] private static Removal? _active;
    private delegate void Split(SignalNetworkSystem system, in SignalNetworkJunction junction);
    private static Split _split = null!;
    private static Action<SignalNetworkSystem, ConnectableSignalNetwork> _clear = null!;
    private static AccessTools.FieldRef<SignalNetworkSystem, Dictionary<GlobalTilePivot, ConnectableSignalNetwork>> _byPivot = null!;
    private static AccessTools.FieldRef<SignalNetworkSystem, HashSet<ConnectableSignalNetwork>> _networks = null!;
    private static AccessTools.FieldRef<SignalNetworkSystem, MultiRegisterEvent<IConnectableSimulation>> _destroying = null!;
    private static AccessTools.FieldRef<SignalNetworkSystem, ILogger> _logger = null!;
    private static AccessTools.FieldRef<MapModel, Map> _map = null!;

    internal static void Install(Harmony harmony)
    {
        Type system = typeof(SignalNetworkSystem);
        Type patch = typeof(SignalNetworkRemoval);
        var split = Method(system, "SplitNetwork");
        _clear = AccessTools.MethodDelegate<Action<SignalNetworkSystem, ConnectableSignalNetwork>>(Method(system, "ClearNetwork"));
        _byPivot = AccessTools.FieldRefAccess<SignalNetworkSystem, Dictionary<GlobalTilePivot, ConnectableSignalNetwork>>("NetworkByJunctionPivot");
        _networks = AccessTools.FieldRefAccess<SignalNetworkSystem, HashSet<ConnectableSignalNetwork>>("_Networks");
        _destroying = AccessTools.FieldRefAccess<SignalNetworkSystem, MultiRegisterEvent<IConnectableSimulation>>("OnBeforeSimulationDestroyed");
        _logger = AccessTools.FieldRefAccess<SignalNetworkSystem, ILogger>("Logger");
        _map = AccessTools.FieldRefAccess<MapModel, Map>("Map");
        var targets = new (MethodInfo Original, string? Prefix, string? Finalizer)[]
        {
            (split, nameof(DeferSplit), null),
            (Method(typeof(Map), nameof(Map.DeleteIsland)), nameof(BeginIsland), nameof(Finish)),
            (Method(typeof(ActionModifyBuildings), "ExecuteInternal"), nameof(BeginBuildings), nameof(Finish)),
            (Method(system, nameof(SignalNetworkSystem.TryGetTileSimulation)), nameof(BeforeLookup), null),
            (Method(system, nameof(SignalNetworkSystem.BuildingWasAdded)), nameof(BeforeAdd), null),
        };
        try
        {
            foreach (var (original, prefix, finalizer) in targets)
            {
                harmony.Patch(original,
                    prefix: prefix == null ? null : new HarmonyMethod(patch, prefix) { priority = Priority.First },
                    finalizer: finalizer == null ? null : new HarmonyMethod(patch, finalizer));
            }
            _split = AccessTools.MethodDelegate<Split>(split);
        }
        catch
        {
            foreach (var (original, prefix, finalizer) in targets)
            {
                if (prefix != null)
                    harmony.Unpatch(original, Method(patch, prefix));
                if (finalizer != null)
                    harmony.Unpatch(original, Method(patch, finalizer));
            }
            throw;
        }
    }

    private static MethodInfo Method(Type type, string name) => AccessTools.DeclaredMethod(type, name)
        ?? throw new MissingMethodException(type.FullName, name);

    private static void BeginIsland(Map __instance, in IslandId __0, out Removal? __state)
    {
        __state = _active;
        _active?.Flush();
        _active = __instance.TryGetIsland(in __0, out var island) && __instance.GetBuildingsCount(__0) >= MinimumJunctions
            ? new Removal(__instance.Layout, island.State, null) : null;
    }

    private static void BeginBuildings(ActionModifyBuildings __instance, out Removal? __state)
    {
        __state = _active;
        var data = __instance.Data;
        if (data.Place.Count != 0 || data.Delete.Count < MinimumJunctions || __instance.Map.GetType() != typeof(MapModel))
            return;
        _active?.Flush();
        var map = _map((MapModel)__instance.Map);
        var states = new HashSet<SimulationStateContainer>();
        var junctions = new Dictionary<BuildingDefinition, bool>();
        foreach (DeleteBuildingPayload payload in data.Delete)
        {
            if (!map.TryGetBuilding(in payload.BuildingId, out var building))
                continue;
            if (building.Definition is BuildingDefinition definition)
            {
                if (!junctions.TryGetValue(definition, out bool hasJunctions))
                    junctions.Add(definition, hasJunctions = definition.ConnectorData.BuildingConnectorsOfType<BuildingSignalJunction>().Count != 0);
                if (!hasJunctions)
                    continue;
            }
            states.Add(building.State);
        }
        _active = states.Count == 0 ? null : new Removal(map.Layout, null, states);
    }

    private static void Finish(Removal? __state)
    {
        try
        {
            if (!ReferenceEquals(_active, __state))
                _active?.Flush();
        }
        finally
        {
            _active = __state;
        }
    }

    private static bool DeferSplit(SignalNetworkSystem __instance, in SignalNetworkJunction __0) =>
        _active == null || !_active.TryDefer(__instance, in __0);

    private static void BeforeAdd() => _active?.Flush();

    private static void BeforeLookup(SignalNetworkSystem __instance, in GlobalTileCoordinate __0)
    {
        if (_active is not { HasPending: true } removal)
            return;
        var byPivot = _byPivot(__instance);
        foreach (GridRotation rotation in GridRotation.RotationsInClockwiseOrder)
        {
            var pivot = new GlobalTileTransform(__0, rotation).ToPivot();
            if (byPivot.TryGetValue(pivot, out var network) && removal.HasPendingFor(network))
            {
                removal.Flush();
                return;
            }
        }
    }

    private sealed class Removal
    {
        private readonly IReadOnlyMapLayout _layout;
        private readonly SimulationStateContainer? _island;
        private readonly HashSet<SimulationStateContainer>? _buildings;
        private readonly Dictionary<ConnectableSignalNetwork, List<SignalNetworkJunction>?> _pending = new();
        private SignalNetworkSystem? _system;
        private int _pendingCount;
        private bool _flushing;

        internal Removal(IReadOnlyMapLayout layout, SimulationStateContainer? island, HashSet<SimulationStateContainer>? buildings)
        {
            _layout = layout;
            _island = island;
            _buildings = buildings;
        }

        internal bool HasPending => _pendingCount != 0 && !_flushing;

        internal bool HasPendingFor(ConnectableSignalNetwork network) =>
            _pending.TryGetValue(network, out var junctions) && junctions is { Count: > 0 };

        internal bool TryDefer(SignalNetworkSystem system, in SignalNetworkJunction junction)
        {
            if (_flushing || (_system != null && !ReferenceEquals(_system, system)) ||
                !_byPivot(system).TryGetValue(junction.Pivots[0], out var network) ||
                network.Junctions.Count < MinimumJunctions || !Includes(in junction.Building))
                return false;

            if (!_pending.TryGetValue(network, out var junctions))
            {
                bool whole = true;
                foreach (SignalNetworkJunction member in network.Junctions)
                {
                    if (Includes(in member.Building))
                        continue;
                    whole = false;
                    break;
                }
                junctions = whole ? new List<SignalNetworkJunction>(network.Junctions.Count) : null;
                _pending.Add(network, junctions);
            }
            if (junctions == null)
                return false;

            _system = system;
            junctions.Add(junction);
            _pendingCount++;
            if (junctions.Count == network.Junctions.Count)
            {
                _pendingCount -= junctions.Count;
                _pending.Remove(network);
                _destroying(system).InvokeSafe(network, _logger(system));
                _clear(system, network);
                network.Dispose();
                _networks(system).Remove(network);
            }
            return true;
        }

        private bool Includes(in BuildingInstance building)
        {
            if (_buildings != null)
                return _buildings.Contains(building.State);
            var chunk = building.Transform.Position.ToChunkCoordinate();
            return _layout.TryGetIsland(in chunk, out var owner) && ReferenceEquals(owner.State, _island);
        }

        internal void Flush()
        {
            if (!HasPending || _system == null)
                return;
            _flushing = true;
            try
            {
                // Lookups and interrupted removals still see the native splits for the wires already removed.
                foreach (var junctions in _pending.Values)
                    if (junctions != null)
                        foreach (SignalNetworkJunction junction in junctions)
                            _split(_system, in junction);
            }
            finally
            {
                _pending.Clear();
                _pendingCount = 0;
                _flushing = false;
            }
        }
    }
}
