using System;
using System.Collections.Generic;
using System.Reflection;
using Core.Collections.Disposables;
using Game.Core.Coordinates;
using Game.Core.Rendering.Islands.Chunks;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PlatformRenderInvalidation
{
    internal const string DisableArgument = "--mlj-perf-original-platform-render-cache";
    private const int MinimumPlatforms = 32;
    [ThreadStatic] private static HashSet<IslandChunkStaticBuildingsDrawer>? _cleared;

    internal static void Install(Harmony harmony)
    {
        Type patch = typeof(PlatformRenderInvalidation);
        MethodInfo action = Method(typeof(ActionModifyIsland), "ExecuteInternal");
        MethodInfo nearby = Method(typeof(IslandStaticBuildingsDrawer), "ClearRendererCache");
        MethodInfo cache = Method(typeof(IslandChunkStaticBuildingsDrawer), nameof(IslandChunkStaticBuildingsDrawer.ClearCache));
        harmony.Patch(nearby, prefix: new HarmonyMethod(patch, nameof(ClearNearbyChunks)));
        harmony.Patch(cache, prefix: new HarmonyMethod(patch, nameof(ClearChunkOnce)));
        harmony.Patch(action, prefix: new HarmonyMethod(patch, nameof(Begin)), finalizer: new HarmonyMethod(patch, nameof(End)));
    }

    private static MethodInfo Method(Type type, string name) => AccessTools.DeclaredMethod(type, name)
        ?? throw new MissingMethodException(type.FullName, name);

    private static void Begin(ActionModifyIsland.Payload ___Data, out HashSet<IslandChunkStaticBuildingsDrawer>? __state)
    {
        __state = _cleared;
        _cleared = ___Data.Place.Count >= MinimumPlatforms || ___Data.Delete.Count >= MinimumPlatforms
            ? new HashSet<IslandChunkStaticBuildingsDrawer>() : null;
    }

    private static void End(HashSet<IslandChunkStaticBuildingsDrawer>? __state) => _cleared = __state;

    private static bool ClearChunkOnce(IslandChunkStaticBuildingsDrawer __instance) => _cleared == null || _cleared.Add(__instance);

    private static bool ClearNearbyChunks(BuildingModel __0,
        DisposableDictionary<GlobalChunkCoordinate, IslandChunkStaticBuildingsDrawer> ___Cache)
    {
        if (_cleared == null)
            return true;

        var transform = __0.Transform;
        foreach (TileVector tile in __0.Definition.CustomData.Get<IBuildingConnectorData>().Tiles)
        {
            GlobalTileCoordinate position = tile.ToGlobal(in transform);
            GlobalChunkCoordinate first = (position + new TileVector(-1, -1, 0)).ToChunkCoordinate();
            GlobalChunkCoordinate last = (position + new TileVector(1, 1, 0)).ToChunkCoordinate();
            // The nine neighboring tiles can touch at most four chunks on the same layer.
            for (int x = first.x; x <= last.x; x++)
            {
                for (int y = first.y; y <= last.y; y++)
                {
                    if (___Cache.TryGetValue(new GlobalChunkCoordinate(x, y, first.z), out var drawer))
                        drawer.ClearCache();
                }
            }
        }
        return false;
    }
}
