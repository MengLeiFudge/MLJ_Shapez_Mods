using System;
using System.Collections.Generic;
using System.Linq;
using Game.Content.BuildingPath.Simulation;
using Game.Core.Coordinates;
using HarmonyLib;

namespace Shapez2Performance;

internal sealed class BuildingRemovalTargets
{
    [ThreadStatic] private static BuildingRemovalTargets? _current;
    private static AccessTools.FieldRef<MapModel, Map> _map = null!;
    private static bool _countChunks;
    private static bool _trackBelts;
    private static bool _trackSignals;

    private readonly ActionModifyBuildings _action;
    private bool _scanned;

    internal Map Map { get; }
    internal Dictionary<GlobalChunkCoordinate, int>? ChunkCounts { get; private set; }
    internal HashSet<GlobalTileCoordinate>? ConveyorPositions { get; private set; }
    internal HashSet<SimulationStateContainer>? SignalStates { get; private set; }

    private BuildingRemovalTargets(ActionModifyBuildings action, Map map)
    {
        _action = action;
        Map = map;
    }

    internal static void Install(Harmony harmony)
    {
        string[] args = Environment.GetCommandLineArgs();
        _countChunks = !args.Contains(IslandBuildingRemoval.DisableArgument, StringComparer.Ordinal);
        _trackBelts = !args.Contains(ConveyorPathRemoval.DisableArgument, StringComparer.Ordinal);
        _trackSignals = !args.Contains(SignalNetworkRemoval.DisableArgument, StringComparer.Ordinal);
        if (!_countChunks && !_trackBelts && !_trackSignals)
            return;

        _map = AccessTools.FieldRefAccess<MapModel, Map>("Map");
        var action = AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), "ExecuteInternal");
        Type patch = typeof(BuildingRemovalTargets);
        harmony.Patch(action, prefix: new HarmonyMethod(patch, nameof(Begin)) { priority = Priority.First },
            finalizer: new HarmonyMethod(patch, nameof(End)) { priority = Priority.Last });
    }

    private static void Begin(ActionModifyBuildings __instance, out BuildingRemovalTargets? __state)
    {
        __state = _current;
        var data = __instance.Data;
        _current = data.Place.Count == 0 && data.Delete.Count >= 128 && __instance.Map.GetType() == typeof(MapModel)
            ? new BuildingRemovalTargets(__instance, _map((MapModel)__instance.Map)) : null;
    }

    private static void End(BuildingRemovalTargets? __state) => _current = __state;

    internal static BuildingRemovalTargets? For(ActionModifyBuildings action)
    {
        if (_current is not { } targets || !ReferenceEquals(targets._action, action))
            return null;
        if (!targets._scanned)
            targets.Scan();
        return targets;
    }

    private void Scan()
    {
        var chunks = _countChunks ? new Dictionary<GlobalChunkCoordinate, int>() : null;
        var belts = _trackBelts ? new HashSet<GlobalTileCoordinate>() : null;
        var signals = _trackSignals ? new HashSet<SimulationStateContainer>() : null;
        foreach (var target in _action.Data.Delete)
        {
            if (!Map.TryGetBuilding(in target.BuildingId, out var building))
            {
                // The original action validates the target and reports its error before mutation.
                _scanned = true;
                return;
            }
            if (chunks != null)
            {
                var chunk = building.Transform.Position.ToChunkCoordinate();
                chunks.TryGetValue(chunk, out int count);
                chunks[chunk] = count + 1;
            }
            if (belts != null && building.State.Is<ConveyorSimulationState>())
                belts.Add(building.Transform.Position);
            if (signals != null && NetworkBuildingObservers.HasSignalJunction(in building))
                signals.Add(building.State);
        }
        ChunkCounts = chunks;
        ConveyorPositions = belts;
        SignalStates = signals;
        _scanned = true;
    }
}
