using System;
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

    internal static void Install(Harmony harmony)
    {
        _mainThread = Environment.CurrentManagedThreadId;
        Type owner = typeof(MapModel);
        Type patch = typeof(MapBuildingModels);
        harmony.Patch(AccessTools.DeclaredMethod(owner, "OnBuildingInstanceAdded"), prefix: new HarmonyMethod(patch, nameof(BuildingAdded)));
        harmony.Patch(AccessTools.DeclaredMethod(owner, "OnBeforeBuildingInstanceRemoved"), prefix: new HarmonyMethod(patch, nameof(BuildingRemoved)));
        var lookup = AccessTools.DeclaredMethod(owner, nameof(MapModel.TryGetBuilding),
            new[] { typeof(BuildingId).MakeByRefType(), typeof(BuildingModel).MakeByRefType() });
        harmony.Patch(lookup, prefix: new HarmonyMethod(patch, nameof(TryLookup)));
        foreach (string name in new[] { nameof(MapLayout.AddIsland), nameof(MapLayout.RemoveIsland), nameof(MapLayout.Clear) })
            harmony.Patch(AccessTools.DeclaredMethod(typeof(MapLayout), name), postfix: new HarmonyMethod(patch, nameof(InvalidateLayout)));
        harmony.Patch(AccessTools.DeclaredMethod(owner, nameof(MapModel.Dispose)), prefix: new HarmonyMethod(patch, nameof(DisposeMap)));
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
        MultiRegisterEvent<BuildingModel> ___OnBuildingAdded, ILogger ___Logger) =>
        Notify(__instance, ___Map, ___LayoutModel, __0, in __1, ___OnBuildingAdded, ___Logger);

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
