using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Core.Coordinates;
using Game.Core.Rendering.Islands.Notches;
using HarmonyLib;

namespace Shapez2Performance;

internal static class NotchConnectionRemoval
{
    internal const string DisableArgument = "--mlj-perf-original-notch-connection-removal";
    private static AccessTools.FieldRef<MapNotchesCache<IslandNotchDrawer.TileDrawCache>,
        Dictionary<(GlobalChunkCoordinate, GlobalChunkCoordinate), NotchIslandConnection<IslandNotchDrawer.TileDrawCache>>> _connections = null!;

    internal static void Install(PatchBatch batch)
    {
        Type target = typeof(MapNotchesCache<IslandNotchDrawer.TileDrawCache>);
        MethodInfo remove = PatchGuard.RequireBody(PatchGuard.RequireMethod(target, nameof(MapNotchesCache<IslandNotchDrawer.TileDrawCache>.UnregisterIsland),
            new[] { typeof(IslandModel) }, typeof(void)), "Connections", "NotchDirections_L", "Remove");
        var connections = PatchGuard.RequireField(target, "Connections",
            typeof(Dictionary<(GlobalChunkCoordinate, GlobalChunkCoordinate), NotchIslandConnection<IslandNotchDrawer.TileDrawCache>>));
        _connections = AccessTools.FieldRefAccess<MapNotchesCache<IslandNotchDrawer.TileDrawCache>,
            Dictionary<(GlobalChunkCoordinate, GlobalChunkCoordinate), NotchIslandConnection<IslandNotchDrawer.TileDrawCache>>>(connections);
        batch.Patch(remove, postfix: new HarmonyMethod(typeof(NotchConnectionRemoval), nameof(RemoveReverseConnections)));
    }

    private static void RemoveReverseConnections(object __instance, IslandModel __0)
    {
        if (__instance is not MapNotchesCache<IslandNotchDrawer.TileDrawCache> cache)
            return;
        var connections = _connections(cache);
        var chunks = __0.Definition.Layout.GetChunkInformation();
        for (int i = 0; i < chunks.Count; i++)
        {
            IslandChunkData data = chunks[i];
            GlobalChunkCoordinate chunk = data.Chunk_L.ToGlobal(__0.Transform);
            foreach (ChunkDirection direction in data.NotchDirections_L)
                connections.Remove((chunk + direction.Rotate(__0.Rotation), chunk));
        }
    }
}
