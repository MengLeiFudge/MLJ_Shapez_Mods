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

    internal static void Install(PatchBatch batch)
    {
        _setVersion = AccessTools.FieldRefAccess<HashSet<BuildingInstance>, int>(
            PatchGuard.RequireField(typeof(HashSet<BuildingInstance>), "_version", typeof(int)));
        _listVersion = AccessTools.FieldRefAccess<List<BuildingInstance>, int>(
            PatchGuard.RequireField(typeof(List<BuildingInstance>), "_version", typeof(int)));
        Type fluid = typeof(ConnectableFluidNetwork);
        Type conveyor = typeof(ConnectablePathSimulation<ConveyorPathSimulation, BuildingItemInput, BuildingItemOutput>);
        Type signal = typeof(ConnectableSignalNetwork);
        Type patch = typeof(NetworkOccupancy);
        MethodInfo chunks = PatchGuard.RequireMethod(fluid, "ComputeOccupiedChunks", Type.EmptyTypes, typeof(void));
        MethodInfo fluidBounds = PatchGuard.RequireMethod(fluid, "get_TileBounds", Type.EmptyTypes, typeof(GlobalTileBounds));
        MethodInfo signalBounds = PatchGuard.RequireMethod(signal, "get_TileBounds", Type.EmptyTypes, typeof(GlobalTileBounds));
        MethodInfo fluidCount = PatchGuard.RequireMethod(fluid, "get_NumOccupiedTiles", Type.EmptyTypes, typeof(int));
        MethodInfo fluidTile = PatchGuard.RequireMethod(fluid, nameof(ConnectableFluidNetwork.GetOccupiedTile),
            new[] { typeof(int) }, typeof(GlobalTileCoordinate));
        MethodInfo fluidClear = PatchGuard.RequireMethod(fluid, nameof(ConnectableFluidNetwork.Clear),
            Type.EmptyTypes, typeof(void));
        MethodInfo conveyorTile = PatchGuard.RequireMethod(conveyor, nameof(IConnectablePathSimulation.GetOccupiedTile),
            new[] { typeof(int) }, typeof(GlobalTileCoordinate));

        PatchGuard.RequireBody(chunks, "OccupiedChunks", "ToChunkCoordinate");
        PatchGuard.RequireBody(fluidBounds, "ComputeBounds");
        PatchGuard.RequireBody(signalBounds, "ComputeBounds");
        PatchGuard.RequireBody(fluidCount, "get_Tiles");
        PatchGuard.RequireBody(fluidTile, "ToGlobal");
        PatchGuard.RequireBody(fluidClear, "BuildingsByJunctionTransform");
        PatchGuard.RequireBody(conveyorTile, "CountTiles", "ToGlobal");

        var targets = new (MethodInfo Method, string Patch, bool IsPrefix)[]
        {
            (chunks, nameof(KeepChunks), false),
            (fluidBounds, nameof(KeepBounds), false),
            (signalBounds, nameof(KeepBounds), false),
            (fluidCount, nameof(CountFluidTiles), true),
            (fluidTile, nameof(ReadFluidTile), true),
            (fluidClear, nameof(ClearFluidTiles), true),
            (conveyorTile, nameof(ReadConveyorTile), true),
        };
        foreach (var (method, name, isPrefix) in targets)
        {
            var hook = new HarmonyMethod(patch, name);
            batch.Patch(method, prefix: isPrefix ? hook : null, postfix: isPrefix ? null : hook);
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
