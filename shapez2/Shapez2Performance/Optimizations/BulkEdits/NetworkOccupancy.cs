using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Content.BuildingPath;
using Game.Content.BuildingPath.Simulation;
using Game.Core.Coordinates;
using HarmonyLib;

namespace Shapez2Performance;

internal static class NetworkOccupancy
{
    internal const string DisableArgument = "--mlj-perf-original-network-occupancy";
    private const int MinimumBuildings = 128;
    private static AccessTools.FieldRef<HashSet<BuildingInstance>, int> _setVersion = null!;
    private static AccessTools.FieldRef<List<BuildingInstance>, int> _listVersion = null!;
    private static readonly ConditionalWeakTable<object, TileIndex> Indices = new();

    internal static void Install(Harmony harmony)
    {
        _setVersion = AccessTools.FieldRefAccess<HashSet<BuildingInstance>, int>("_version");
        _listVersion = AccessTools.FieldRefAccess<List<BuildingInstance>, int>("_version");
        Type fluid = typeof(ConnectableFluidNetwork);
        Type conveyor = typeof(ConnectableConveyorSimulation).BaseType!;
        Type signal = typeof(ConnectableSignalNetwork);
        Type patch = typeof(NetworkOccupancy);
        var targets = new (MethodInfo? Method, string Patch, bool IsPrefix)[]
        {
            (AccessTools.DeclaredMethod(fluid, "ComputeOccupiedChunks"), nameof(KeepChunks), false),
            (AccessTools.DeclaredPropertyGetter(fluid, nameof(ConnectableFluidNetwork.TileBounds)), nameof(KeepBounds), false),
            (AccessTools.DeclaredPropertyGetter(signal, nameof(ConnectableSignalNetwork.TileBounds)), nameof(KeepBounds), false),
            (AccessTools.DeclaredPropertyGetter(fluid, nameof(ConnectableFluidNetwork.NumOccupiedTiles)), nameof(CountFluidTiles), true),
            (AccessTools.DeclaredMethod(fluid, nameof(ConnectableFluidNetwork.GetOccupiedTile)), nameof(ReadFluidTile), true),
            (AccessTools.DeclaredMethod(fluid, nameof(ConnectableFluidNetwork.Clear)), nameof(ClearFluidTiles), true),
            (AccessTools.DeclaredMethod(conveyor, nameof(IConnectablePathSimulation.GetOccupiedTile)), nameof(ReadConveyorTile), true),
        };
        foreach (var target in targets)
            if (target.Method == null)
                throw new MissingMethodException($"Network occupancy target for {target.Patch}");
        try
        {
            foreach (var (method, name, isPrefix) in targets)
            {
                var hook = new HarmonyMethod(patch, name);
                harmony.Patch(method!, prefix: isPrefix ? hook : null, postfix: isPrefix ? null : hook);
            }
        }
        catch
        {
            foreach (var (method, name, _) in targets)
                harmony.Unpatch(method!, AccessTools.DeclaredMethod(patch, name));
            throw;
        }
    }

    private static void KeepChunks(ref bool ___HasValidChunks) => ___HasValidChunks = true;
    private static void KeepBounds(ref bool ___HasValidBounds) => ___HasValidBounds = true;
    private static void ClearFluidTiles(ConnectableFluidNetwork __instance) => Indices.Remove(__instance);

    private static bool CountFluidTiles(ConnectableFluidNetwork __instance, ref int __result)
    {
        var buildings = __instance.Buildings;
        if (buildings.Count < MinimumBuildings)
            return true;
        __result = GetTiles(__instance, buildings, _setVersion(buildings), buildings.Count).Count;
        return false;
    }

    private static bool ReadFluidTile(ConnectableFluidNetwork __instance, int __0, ref GlobalTileCoordinate __result)
    {
        var buildings = __instance.Buildings;
        return buildings.Count < MinimumBuildings ||
            !TryRead(GetTiles(__instance, buildings, _setVersion(buildings), buildings.Count), __0, ref __result);
    }

    private static bool ReadConveyorTile(IConnectablePathSimulation __instance, int __0, ref GlobalTileCoordinate __result) =>
        __instance.Buildings is not List<BuildingInstance> buildings || buildings.Count < MinimumBuildings ||
        !TryRead(GetTiles(__instance, buildings, _listVersion(buildings), buildings.Count), __0, ref __result);

    private static bool TryRead(List<GlobalTileCoordinate> tiles, int index, ref GlobalTileCoordinate result)
    {
        if ((uint)index >= (uint)tiles.Count)
            return false;
        result = tiles[index];
        return true;
    }

    private static List<GlobalTileCoordinate> GetTiles(object network, IEnumerable<BuildingInstance> buildings, int version, int count)
    {
        TileIndex index = Indices.GetOrCreateValue(network);
        if (index.Tiles is { } cached && index.Version == version)
            return cached;

        var tiles = new List<GlobalTileCoordinate>(count);
        foreach (var building in buildings)
        {
            foreach (var tile in building.Definition.CustomData.Get<IBuildingConnectorData>().Tiles)
                tiles.Add(tile.ToGlobal(in building.Transform));
        }
        index.Tiles = tiles;
        index.Version = version;
        return tiles;
    }

    private sealed class TileIndex
    {
        internal int Version;
        internal List<GlobalTileCoordinate>? Tiles;
    }
}
