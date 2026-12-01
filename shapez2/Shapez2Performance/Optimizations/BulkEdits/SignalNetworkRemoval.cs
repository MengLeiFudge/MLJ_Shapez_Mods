using System;
using System.Collections.Generic;
using System.Reflection;
using Core.Events;
using Core.Events.Logging;
using Core.Logging;
using Game.Core.BunchEditing;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SignalNetworkRemoval
{
    internal const string DisableArgument = "--mlj-perf-original-signal-network-removal";
    private const int MinimumJunctions = 2;
    private const int MinimumUnbatchedJunctions = 128;
    private static AccessTools.FieldRef<MapLayout, HashSet<BunchEditScope>> _editHandles = null!;
    [ThreadStatic] private static Removal? _active;
    private delegate void Split(SignalNetworkSystem system, in SignalNetworkJunction junction);
    private static Split _split = null!;
    private static Action<SignalNetworkSystem, ConnectableSignalNetwork> _clear = null!;
    private static AccessTools.FieldRef<SignalNetworkSystem, Dictionary<GlobalTilePivot, ConnectableSignalNetwork>> _byPivot = null!;
    private static AccessTools.FieldRef<SignalNetworkSystem, HashSet<ConnectableSignalNetwork>> _networks = null!;
    private static AccessTools.FieldRef<SignalNetworkSystem, MultiRegisterEvent<IConnectableSimulation>> _destroying = null!;
    private static AccessTools.FieldRef<SignalNetworkSystem, ILogger> _logger = null!;

    internal static void Install(PatchBatch batch)
    {
        Type system = typeof(SignalNetworkSystem);
        Type patch = typeof(SignalNetworkRemoval);
        var split = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(SignalNetworkSystem), "SplitNetwork", new[] { typeof(SignalNetworkJunction).MakeByRefType() }, typeof(void)), "NetworkByJunctionPivot", "RemoveFromNetwork", "FindNetworkParts");
        _clear = AccessTools.MethodDelegate<Action<SignalNetworkSystem, ConnectableSignalNetwork>>(PatchGuard.RequireMethod(system, "ClearNetwork", new[] { typeof(ConnectableSignalNetwork) }, typeof(void)));
        _byPivot = AccessTools.FieldRefAccess<SignalNetworkSystem, Dictionary<GlobalTilePivot, ConnectableSignalNetwork>>(
            PatchGuard.RequireField(typeof(SignalNetworkSystem), "NetworkByJunctionPivot", typeof(Dictionary<GlobalTilePivot, ConnectableSignalNetwork>)));
        _networks = AccessTools.FieldRefAccess<SignalNetworkSystem, HashSet<ConnectableSignalNetwork>>(
            PatchGuard.RequireField(typeof(SignalNetworkSystem), "_Networks", typeof(HashSet<ConnectableSignalNetwork>)));
        _destroying = AccessTools.FieldRefAccess<SignalNetworkSystem, MultiRegisterEvent<IConnectableSimulation>>(
            PatchGuard.RequireField(typeof(SignalNetworkSystem), "OnBeforeSimulationDestroyed", typeof(MultiRegisterEvent<IConnectableSimulation>)));
        _logger = AccessTools.FieldRefAccess<SignalNetworkSystem, ILogger>(
            PatchGuard.RequireField(typeof(SignalNetworkSystem), "Logger", typeof(ILogger)));
        _editHandles = AccessTools.FieldRefAccess<MapLayout, HashSet<BunchEditScope>>(
            PatchGuard.RequireField(typeof(MapLayout), "BunchEditHandles", typeof(HashSet<BunchEditScope>)));
        var targets = new (MethodInfo Original, string? Prefix, string? Finalizer)[]
        {
            (split, nameof(DeferSplit), null),
            (PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(Map), nameof(Map.DeleteIsland), new[] { typeof(IslandId).MakeByRefType() }, typeof(void)), "GetIslandBuildings", "DeleteBuilding", "IMapLayout.RemoveIsland"), nameof(BeginIsland), nameof(Finish)),
            (PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(ActionModifyBuildings), "ExecuteInternal", new[] { typeof(IInteractionMode), typeof(IPlayerAction).MakeByRefType() }, typeof(void)), "CreateReversePlacement", "TryPlaceBuilding", "ApplySerializedState"), nameof(BeginBuildings), nameof(Finish)),
            (PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(MapLayout), nameof(MapLayout.FinishBunchEdit), new[] { typeof(BunchEditScope) }, typeof(void)), "BunchEditHandles", "_OnBunchEditFinished"), nameof(BeforeEndEdit), null),
            (PatchGuard.RequireBody(PatchGuard.RequireMethod(system, nameof(SignalNetworkSystem.TryGetTileSimulation), new[] { typeof(GlobalTileCoordinate).MakeByRefType(), typeof(ILocalizedTileSimulation).MakeByRefType() }, typeof(bool)), "NetworkByJunctionPivot", "ToPivot", "TryGetValue"), nameof(BeforeLookup), null),
            (PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(SignalNetworkSystem), nameof(SignalNetworkSystem.BuildingWasAdded), new[] { typeof(BuildingInstance).MakeByRefType(), typeof(IReadOnlyMapLayout) }, typeof(void)), "TryGetJunctions", "MergeNetworks", "OnSimulationCreated"), nameof(BeforeAdd), null),
        };
        foreach (var (original, prefix, finalizer) in targets)
        {
            batch.Patch(original,
                prefix: prefix == null ? null : new HarmonyMethod(patch, prefix) { priority = prefix == nameof(BeginBuildings) ? Priority.VeryHigh : Priority.First },
                finalizer: finalizer == null ? null : new HarmonyMethod(patch, finalizer));
        }
        _split = AccessTools.MethodDelegate<Split>(split);
    }

    private static void BeginIsland(Map __instance, in IslandId __0, out Removal? __state)
    {
        __state = _active;
        _active?.Flush();
        var layout = __instance.Layout;
        int minimum = IsBatching(layout) ? MinimumJunctions : MinimumUnbatchedJunctions;
        _active = __instance.TryGetIsland(in __0, out var island) && __instance.GetBuildingsCount(__0) >= minimum
            ? new Removal(layout, island.State, null, allowSmallNetworks: true) : null;
    }

    private static void BeginBuildings(ActionModifyBuildings __instance, out Removal? __state)
    {
        __state = _active;
        if (BuildingRemovalTargets.For(__instance) is not { SignalStates: { } states } targets)
            return;
        _active?.Flush();
        _active = states.Count == 0 ? null : new Removal(targets.Map.Layout, null, states, allowSmallNetworks: __instance.Data.Place.Count == 0);
    }

    private static bool IsBatching(IReadOnlyMapLayout layout) => layout is MapLayout map && _editHandles(map).Count != 0;

    private static void BeforeEndEdit(MapLayout __instance, BunchEditScope __0)
    {
        if (_active is not { HasPending: true } removal || !ReferenceEquals(removal.Layout, __instance))
            return;
        var handles = _editHandles(__instance);
        if (handles.Count == 1 && handles.Contains(__0))
            removal.Flush();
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

    internal static bool HasPending => _active is { HasPending: true };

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
        internal readonly IReadOnlyMapLayout Layout;
        private readonly bool _allowSmallNetworks;
        private readonly SimulationStateContainer? _island;
        private readonly HashSet<SimulationStateContainer>? _buildings;
        private readonly Dictionary<ConnectableSignalNetwork, List<SignalNetworkJunction>?> _pending = new();
        private SignalNetworkSystem? _system;
        private int _pendingCount;
        private bool _flushing;

        internal Removal(IReadOnlyMapLayout layout, SimulationStateContainer? island, HashSet<SimulationStateContainer>? buildings,
            bool allowSmallNetworks)
        {
            Layout = layout;
            _allowSmallNetworks = allowSmallNetworks;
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
                network.Junctions.Count < MinimumJunctions ||
                (network.Junctions.Count < MinimumUnbatchedJunctions && (!_allowSmallNetworks || !IsBatching(Layout))) ||
                !Includes(in junction.Building))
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
                // 局部拆网保留原版逐次断开与重接的顺序。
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
            return Layout.TryGetIsland(in chunk, out var owner) && ReferenceEquals(owner.State, _island);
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
