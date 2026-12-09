using System;
using System.Collections.Generic;
using Game.Core.Map.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class MapDrawerCacheLifetime
{
    private static AccessTools.FieldRef<MapModel, Map> _map = null!;
    private static AccessTools.FieldRef<Map, Dictionary<IslandId, IslandInstance>> _islands = null!;
    private static AccessTools.FieldRef<Dictionary<IslandId, IslandInstance>, int> _version = null!;

    internal static void BindIslandRevision()
    {
        _map = AccessTools.FieldRefAccess<MapModel, Map>(PatchGuard.RequireField(typeof(MapModel), "Map", typeof(Map)));
        _islands = AccessTools.FieldRefAccess<Map, Dictionary<IslandId, IslandInstance>>(
            PatchGuard.RequireField(typeof(Map), "IslandsById", typeof(Dictionary<IslandId, IslandInstance>)));
        _version = AccessTools.FieldRefAccess<Dictionary<IslandId, IslandInstance>, int>(
            PatchGuard.RequireField(typeof(Dictionary<IslandId, IslandInstance>), "_version", typeof(int)));
    }

    internal static long IslandRevision(MapModel model)
    {
        var islands = _islands(_map(model));
        return ((long)_version(islands) << 32) | (uint)islands.Count;
    }

    private static readonly List<Action> ReleaseCallbacks = new();

    internal static void Register(PatchBatch batch, Action initialize, Action release)
    {
        batch.OnCommit(() =>
        {
            initialize();
            ReleaseCallbacks.Add(release);
        }, () =>
        {
            ReleaseCallbacks.Remove(release);
            release();
        });
    }

    internal static void ReleaseCaches()
    {
        for (int i = ReleaseCallbacks.Count - 1; i >= 0; i--)
            ReleaseCallbacks[i]();
        ReleaseCallbacks.Clear();
    }
}
