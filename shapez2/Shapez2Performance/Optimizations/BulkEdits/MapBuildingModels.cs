using System;
using System.Reflection;
using Core.Events;
using Core.Events.Logging;
using Core.Logging;
using Game.Core.Coordinates;
using HarmonyLib;

namespace Shapez2Performance;

internal static class MapBuildingModels
{
    internal const string DisableArgument = "--mlj-perf-original-map-building-models";
    private static int _mainThread;
    [ThreadStatic] private static MapModel? _owner;
    [ThreadStatic] private static GlobalChunkCoordinate _chunk;
    [ThreadStatic] private static IslandModel _island;
    [ThreadStatic] private static BuildingDefinition? _definition;
    [ThreadStatic] private static bool _definitionHasOrigin;

    internal static void Install(PatchBatch batch)
    {
        _mainThread = Environment.CurrentManagedThreadId;
        Type owner = typeof(MapModel);
        Type patch = typeof(MapBuildingModels);
        MethodInfo added = PatchGuard.RequireMethod(owner, "OnBuildingInstanceAdded",
            new[] { typeof(BuildingId), typeof(BuildingInstance) }, typeof(void));
        MethodInfo removed = PatchGuard.RequireMethod(owner, "OnBeforeBuildingInstanceRemoved",
            new[] { typeof(BuildingId), typeof(BuildingInstance) }, typeof(void));
        MethodInfo lookup = PatchGuard.RequireMethod(owner, nameof(MapModel.TryGetBuilding),
            new[] { typeof(BuildingId).MakeByRefType(), typeof(BuildingModel).MakeByRefType() }, typeof(bool));
        MethodInfo dispose = PatchGuard.RequireMethod(owner, nameof(MapModel.Dispose), Type.EmptyTypes, typeof(void));
        MethodInfo addIsland = PatchGuard.RequireMethod(typeof(MapLayout), nameof(MapLayout.AddIsland),
            new[] { typeof(IslandInstance) }, typeof(void));
        MethodInfo removeIsland = PatchGuard.RequireMethod(typeof(MapLayout), nameof(MapLayout.RemoveIsland),
            new[] { typeof(IslandInstance) }, typeof(void));
        MethodInfo clear = PatchGuard.RequireMethod(typeof(MapLayout), nameof(MapLayout.Clear), Type.EmptyTypes, typeof(void));

        MethodInfo disposeLayout = PatchGuard.RequireMethod(typeof(MapLayout), nameof(MapLayout.Dispose), Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(disposeLayout, "_OnBuildingAdded", "_OnIslandAdded", "Dispose");
        PatchGuard.RequireBody(added, "OnBuildingAdded", "CreateModel", "InvokeSafe");
        PatchGuard.RequireBody(removed, "OnBeforeBuildingRemoved", "CreateModel");
        PatchGuard.RequireBody(lookup, "TryGetBuilding");
        PatchGuard.RequireBody(dispose, "Unregister", "OnBeforeIslandRemoved");
        PatchGuard.RequireBody(addIsland, "IslandsByPosition", "_OnIslandAdded");
        PatchGuard.RequireBody(removeIsland, "IslandsByPosition", "_OnIslandRemoved");
        PatchGuard.RequireBody(clear, "BuildingsByPosition", "IslandsByPosition");

        batch.Patch(added, prefix: new HarmonyMethod(patch, nameof(BuildingAdded)));
        batch.Patch(removed, prefix: new HarmonyMethod(patch, nameof(BuildingRemoved)));
        batch.Patch(lookup, prefix: new HarmonyMethod(patch, nameof(TryLookup)));
        var invalidate = new HarmonyMethod(patch, nameof(InvalidateLayout));
        batch.Patch(addIsland, postfix: invalidate);
        batch.Patch(removeIsland, postfix: invalidate);
        batch.Patch(clear, postfix: invalidate);
        // 会话关闭会直接释放布局，未必经过 MapModel.Dispose。
        batch.Patch(disposeLayout, prefix: invalidate);
        batch.Patch(dispose, prefix: new HarmonyMethod(patch, nameof(DisposeMap)));
    }

    private static bool TryLookup(MapModel __instance, in BuildingId __0, out BuildingModel __1, Map ___Map,
        IMapLayoutModel ___LayoutModel, ref bool __result)
    {
        __1 = default;
        if (!IsStock(__instance, ___Map, ___LayoutModel))
            return true;
        if (!___Map.TryGetBuilding(in __0, out var instance))
        {
            __1 = BuildingModel.Invalid;
            __result = false;
            return false;
        }
        if (!TryCreate(__instance, ___Map, ___LayoutModel, __0, in instance, out __1))
            return true;
        __result = true;
        return false;
    }

    private static bool BuildingAdded(MapModel __instance, BuildingId __0, BuildingInstance __1, Map ___Map, IMapLayoutModel ___LayoutModel,
        MultiRegisterEvent<BuildingModel> ___OnBuildingAdded, ILogger ___Logger)
    {
        if (___OnBuildingAdded.RegisterCount == 0 && WorldLoadBatches.IsRestoring(__instance) && IsStock(__instance, ___Map, ___LayoutModel))
            return false;
        return Notify(__instance, ___Map, ___LayoutModel, __0, in __1, ___OnBuildingAdded, ___Logger);
    }

    private static bool BuildingRemoved(MapModel __instance, BuildingId __0, BuildingInstance __1, Map ___Map, IMapLayoutModel ___LayoutModel,
        MultiRegisterEvent<BuildingModel> ___OnBeforeBuildingRemoved, ILogger ___Logger) =>
        Notify(__instance, ___Map, ___LayoutModel, __0, in __1, ___OnBeforeBuildingRemoved, ___Logger);

    private static bool Notify(MapModel model, Map map, IMapLayoutModel layout, BuildingId id, in BuildingInstance instance,
        MultiRegisterEvent<BuildingModel> listeners, ILogger logger)
    {
        if (!IsStock(model, map, layout) || !TryCreate(model, map, layout, id, in instance, out var building))
            return true;
        listeners.InvokeSafe(building, logger);
        return false;
    }

    private static bool IsStock(MapModel model, Map map, IMapLayoutModel layout) =>
        ReferenceEquals(_owner, model) || (Environment.CurrentManagedThreadId == _mainThread && model.GetType() == typeof(MapModel) &&
        map.Layout.GetType() == typeof(MapLayout) && layout.GetType() == typeof(MapLayoutModel));

    private static bool TryCreate(MapModel model, Map map, IMapLayoutModel layout, BuildingId id, in BuildingInstance instance, out BuildingModel building)
    {
        building = default;
        if (instance.Definition is not BuildingDefinition definition || !HasOrigin(definition))
            return false;
        var chunk = instance.Transform.Position.ToChunkCoordinate();
        if (!ReferenceEquals(_owner, model) || _chunk != chunk)
        {
            if (!map.TryGetIsland(chunk, out var islandId, out var island))
                return false;
            _island = new IslandModel(in islandId, new IslandInstanceModel(island, layout), model);
            _owner = model;
            _chunk = chunk;
        }
        building = new BuildingModel(in id, new BuildingInstanceModel(instance, _island.Instance), _island);
        return true;
    }

    internal static bool HasOrigin(BuildingDefinition definition)
    {
        if (!ReferenceEquals(definition, _definition))
        {
            _definition = definition;
            _definitionHasOrigin = Array.IndexOf(definition.ConnectorData.Tiles, default(TileVector)) >= 0;
        }
        return _definitionHasOrigin;
    }

    private static void InvalidateLayout(MapLayout __instance)
    {
        if (ReferenceEquals(_owner?.Layout, __instance))
            Clear();
    }

    private static void DisposeMap(MapModel __instance)
    {
        if (ReferenceEquals(_owner, __instance))
            Clear();
    }

    internal static void Clear()
    {
        _owner = null;
        _island = default;
        _definition = null;
    }
}
