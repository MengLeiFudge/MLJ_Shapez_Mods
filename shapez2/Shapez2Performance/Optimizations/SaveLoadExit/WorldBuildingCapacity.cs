using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Core.Coordinates;
using Game.Core.Serialization;
using HarmonyLib;

namespace Shapez2Performance;

internal static class WorldBuildingCapacity
{
    internal const string DisableArgument = "--mlj-perf-original-world-building-capacity";
    private const int MinimumReserve = 4096;
    private const int MaximumReserve = 2_700_000;
    private const int MinimumLayoutBytesPerBuilding = 5;

    private static AccessTools.FieldRef<MapModel, Map> _map = null!;
    private static AccessTools.FieldRef<Map, Dictionary<BuildingId, BuildingInstance>> _byId = null!;
    private static AccessTools.FieldRef<Map, Dictionary<BuildingInstance, BuildingId>> _ids = null!;
    private static AccessTools.FieldRef<MapLayout, Dictionary<GlobalTileCoordinate, BuildingInstance>> _byPosition = null!;

    internal static void Install(PatchBatch batch)
    {
        MethodInfo restore = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(MapSerializer), nameof(MapSerializer.Deserialize),
            new[] { typeof(SavegameBlobReader) }, typeof(void)), "Metadata", "Deserialize_NEW");
        _map = AccessTools.FieldRefAccess<MapModel, Map>(PatchGuard.RequireField(typeof(MapModel), "Map", typeof(Map)));
        _byId = AccessTools.FieldRefAccess<Map, Dictionary<BuildingId, BuildingInstance>>(
            PatchGuard.RequireField(typeof(Map), "BuildingsById", typeof(Dictionary<BuildingId, BuildingInstance>)));
        _ids = AccessTools.FieldRefAccess<Map, Dictionary<BuildingInstance, BuildingId>>(
            PatchGuard.RequireField(typeof(Map), "BuildingIds", typeof(Dictionary<BuildingInstance, BuildingId>)));
        _byPosition = AccessTools.FieldRefAccess<MapLayout, Dictionary<GlobalTileCoordinate, BuildingInstance>>(
            PatchGuard.RequireField(typeof(MapLayout), "BuildingsByPosition", typeof(Dictionary<GlobalTileCoordinate, BuildingInstance>)));
        batch.Patch(restore, prefix: new HarmonyMethod(typeof(WorldBuildingCapacity), nameof(Reserve)));
    }

    private static void Reserve(SavegameBlobReader __0, IMapModel ___Map)
    {
        if (__0.Metadata is not { } metadata || metadata.Version < GameVersion.AddOptionalEntityConfiguration ||
            __0.Blobs == null || ___Map.GetType() != typeof(MapModel))
            return;
        int count = metadata.StructureCount;
        if (count < MinimumReserve || count > MaximumReserve)
            return;

        Map map = _map((MapModel)___Map);
        if (map.BuildingCount != 0 || map.Layout.GetType() != typeof(MapLayout))
            return;
        var layout = (MapLayout)map.Layout;
        var tiles = _byPosition(layout);
        if (tiles.Count != 0)
            return;

        // Each record has at least a four-byte definition ID and the configuration flag.
        long layoutBytes = 0;
        foreach (var entry in __0.Blobs)
        {
            if (entry.Key.StartsWith("maps/main/islands/", StringComparison.Ordinal))
                layoutBytes += entry.Value.LongLength;
        }
        if (layoutBytes < (long)count * MinimumLayoutBytesPerBuilding)
            return;

        _byId(map).EnsureCapacity(count);
        _ids(map).EnsureCapacity(count);
        tiles.EnsureCapacity(count);
    }
}
