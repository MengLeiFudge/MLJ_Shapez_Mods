using System;
using System.Collections.Generic;
using System.Reflection;
using Core.Collections.Disposables;
using Game.Core.Coordinates;
using Game.Core.Rendering;
using Game.Core.Rendering.Islands.Chunks;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PlatformRenderInvalidation
{
    internal const string DisableArgument = "--mlj-perf-original-platform-render-cache";
    private static AccessTools.FieldRef<List<IMapSubDrawer>, int> _drawerVersion = null!;
    [ThreadStatic] private static IMapModel? _initializing;
    [ThreadStatic] private static Invalidation? _cleared;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(PlatformRenderInvalidation);
        MethodInfo action = PatchGuard.RequireMethod(typeof(ActionModifyIsland), "ExecuteInternal",
            new[] { typeof(IInteractionMode), typeof(IPlayerAction).MakeByRefType() }, typeof(void));
        MethodInfo buildings = PatchGuard.RequireMethod(typeof(ActionModifyBuildings), "ExecuteInternal",
            new[] { typeof(IInteractionMode), typeof(IPlayerAction).MakeByRefType() }, typeof(void));
        MethodInfo notify = PatchGuard.RequireMethod(typeof(MapDrawer), "UnregisterBuilding",
            new[] { typeof(BuildingModel) }, typeof(void));
        MethodInfo nearby = PatchGuard.RequireMethod(typeof(IslandStaticBuildingsDrawer), "ClearRendererCache",
            new[] { typeof(BuildingModel) }, typeof(void));
        MethodInfo cache = PatchGuard.RequireMethod(typeof(IslandChunkStaticBuildingsDrawer),
            nameof(IslandChunkStaticBuildingsDrawer.ClearCache), Type.EmptyTypes, typeof(void));
        ConstructorInfo initialize = PatchGuard.RequireConstructor(typeof(MapDrawer), new[]
        {
            typeof(IMapModel), typeof(IEnumerable<IMapSubDrawer>),
            typeof(Game.Core.Rendering.Culling.IMapCuller), typeof(Core.Logging.ILogger),
        });

        _drawerVersion = AccessTools.FieldRefAccess<List<IMapSubDrawer>, int>(
            PatchGuard.RequireField(typeof(List<IMapSubDrawer>), "_version", typeof(int)));
        PatchGuard.RequireField(typeof(MapDrawer), "SubDrawers", typeof(List<IMapSubDrawer>));
        PatchGuard.RequireField(typeof(IslandStaticBuildingsDrawer), "Cache",
            typeof(DisposableDictionary<GlobalChunkCoordinate, IslandChunkStaticBuildingsDrawer>));

        PatchGuard.RequireBody(action, "ExecuteDelete", "ExecutePlace");
        PatchGuard.RequireBody(buildings, "CreateReversePlacement", "TryPlaceBuilding");
        PatchGuard.RequireBody(notify, "SubDrawers");
        PatchGuard.RequireBody(initialize, "SubDrawers", "Map");
        PatchGuard.RequireBody(nearby, "Cache", "ClearCache");
        PatchGuard.RequireBody(cache, "CachedStaticContentsLODMesh");

        batch.Patch(nearby, prefix: new HarmonyMethod(patch, nameof(ClearNearbyChunks)));
        batch.Patch(cache, prefix: new HarmonyMethod(patch, nameof(ClearChunkOnce)));
        batch.Patch(action, prefix: new HarmonyMethod(patch, nameof(Begin)),
            finalizer: new HarmonyMethod(patch, nameof(End)));
        batch.Patch(buildings, prefix: new HarmonyMethod(patch, nameof(BeginBuildings)),
            finalizer: new HarmonyMethod(patch, nameof(End)));
        batch.Patch(initialize, prefix: new HarmonyMethod(patch, nameof(BeginInitialization)),
            finalizer: new HarmonyMethod(patch, nameof(EndInitialization)));
        batch.Patch(notify, prefix: new HarmonyMethod(patch, nameof(NotifyBuildingListeners)) { priority = Priority.Last });
    }

    private static void Begin(ActionModifyIsland __instance, ActionModifyIsland.Payload ___Data, out Invalidation? __state)
    {
        __state = _cleared;
        if (_cleared == null && (BulkMapEdits.IsLargePlacement(___Data) || BulkMapEdits.IsLargeDeletion(__instance.Map, ___Data)))
            _cleared = new();
    }

    private static void BeginBuildings(ModifyBuildingsPayload ___Data, out Invalidation? __state)
    {
        __state = _cleared;
        if (_cleared == null && (long)___Data.Place.Count + ___Data.Delete.Count >= BulkMapEdits.MinimumBuildings)
            _cleared = new();
    }

    private static void BeginInitialization(IMapModel __0, out IMapModel? __state)
    {
        __state = _initializing;
        _initializing = __0;
    }

    private static void EndInitialization(IMapModel? __state) => _initializing = __state;

    private static void End(Invalidation? __state) => _cleared = __state;

    private static bool NotifyBuildingListeners(BuildingModel __0, List<IMapSubDrawer> ___SubDrawers)
    {
        if (_cleared is not { } batch)
            return true;

        int version = _drawerVersion(___SubDrawers);
        var listeners = batch.GetBuildingListeners(___SubDrawers, version);
        foreach (var listener in listeners)
        {
            listener.UnregisterBuilding(__0);
            if (_drawerVersion(___SubDrawers) != version)
                throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
        }
        return false;
    }

    private static bool ClearChunkOnce(IslandChunkStaticBuildingsDrawer __instance, IMapModel ___Map) =>
        !ReferenceEquals(_initializing, ___Map) && (_cleared == null || _cleared.Drawers.Add(__instance));

    private static bool ClearNearbyChunks(BuildingModel __0, IMapModel ___Map,
        DisposableDictionary<GlobalChunkCoordinate, IslandChunkStaticBuildingsDrawer> ___Cache)
    {
        if (ReferenceEquals(_initializing, ___Map))
            return false;
        if (_cleared is not { } batch)
            return true;

        if (!batch.Coordinates.TryGetValue(___Cache, out var chunks))
            batch.Coordinates.Add(___Cache, chunks = new());
        var transform = __0.Transform;
        var connectors = __0.Definition is BuildingDefinition definition ? definition.ConnectorData : __0.Definition.CustomData.Get<IBuildingConnectorData>();
        foreach (TileVector tile in connectors.Tiles)
        {
            GlobalTileCoordinate position = tile.ToGlobal(in transform);
            GlobalChunkCoordinate first = (position + new TileVector(-1, -1, 0)).ToChunkCoordinate();
            GlobalChunkCoordinate last = (position + new TileVector(1, 1, 0)).ToChunkCoordinate();
            // The nine neighboring tiles can touch at most four chunks on the same layer.
            for (int x = first.x; x <= last.x; x++)
            {
                for (int y = first.y; y <= last.y; y++)
                {
                    var chunk = new GlobalChunkCoordinate(x, y, first.z);
                    if (chunks.Add(chunk) && ___Cache.TryGetValue(chunk, out var drawer))
                        drawer.ClearCache();
                }
            }
        }
        return false;
    }

    private sealed class Invalidation
    {
        internal readonly HashSet<IslandChunkStaticBuildingsDrawer> Drawers = new();
        private List<IMapSubDrawer>? _sourceDrawers;
        private int _sourceVersion;
        private List<IMapSubDrawerBuildingEventListener> _buildingListeners = new();

        internal List<IMapSubDrawerBuildingEventListener> GetBuildingListeners(List<IMapSubDrawer> source, int version)
        {
            if (ReferenceEquals(_sourceDrawers, source) && _sourceVersion == version)
                return _buildingListeners;

            // 保留原版的回调顺序，包括重复注册的监听者。
            var listeners = new List<IMapSubDrawerBuildingEventListener>();
            foreach (var drawer in source)
                if (drawer is IMapSubDrawerBuildingEventListener listener)
                    listeners.Add(listener);
            _sourceDrawers = source;
            _sourceVersion = version;
            return _buildingListeners = listeners;
        }
        internal readonly Dictionary<DisposableDictionary<GlobalChunkCoordinate, IslandChunkStaticBuildingsDrawer>, HashSet<GlobalChunkCoordinate>> Coordinates = new();
    }
}
