using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Logging;
using Game.Core.Coordinates;
using Game.Interaction.EntitiesPlacement;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PredictionLayoutCopy
{
    internal const string DisableArgument = "--mlj-perf-original-prediction-layout-copy";
    private static AccessTools.FieldRef<MapLayout, Dictionary<GlobalTileCoordinate, BuildingInstance>> _buildings = null!;
    private static AccessTools.FieldRef<MapLayout, Dictionary<GlobalChunkCoordinate, IslandInstance>> _islands = null!;
    private static AccessTools.FieldRef<Dictionary<GlobalTileCoordinate, BuildingInstance>, int> _buildingVersion = null!;
    private static AccessTools.FieldRef<Dictionary<GlobalChunkCoordinate, IslandInstance>, int> _islandVersion = null!;
    private static AccessTools.FieldRef<ExtendedMapLayout, IReadOnlyMapLayout> _baseLayout = null!;
    private static AccessTools.FieldRef<ExtendedMapLayout, MapLayout> _extra = null!;
    private static AccessTools.FieldRef<ExtendedMapLayout, MapLayout> _excluded = null!;

    private static AccessTools.FieldRef<LazyEventMapLayout, MapLayout>? _runner;

    internal static void Install(PatchBatch batch)
    {
        _buildings = AccessTools.FieldRefAccess<MapLayout, Dictionary<GlobalTileCoordinate, BuildingInstance>>(
            PatchGuard.RequireField(typeof(MapLayout), "BuildingsByPosition", typeof(Dictionary<GlobalTileCoordinate, BuildingInstance>)));
        _islands = AccessTools.FieldRefAccess<MapLayout, Dictionary<GlobalChunkCoordinate, IslandInstance>>(
            PatchGuard.RequireField(typeof(MapLayout), "IslandsByPosition", typeof(Dictionary<GlobalChunkCoordinate, IslandInstance>)));
        _buildingVersion = AccessTools.FieldRefAccess<Dictionary<GlobalTileCoordinate, BuildingInstance>, int>(
            PatchGuard.RequireField(typeof(Dictionary<GlobalTileCoordinate, BuildingInstance>), "_version", typeof(int)));
        _islandVersion = AccessTools.FieldRefAccess<Dictionary<GlobalChunkCoordinate, IslandInstance>, int>(
            PatchGuard.RequireField(typeof(Dictionary<GlobalChunkCoordinate, IslandInstance>), "_version", typeof(int)));
        _baseLayout = AccessTools.FieldRefAccess<ExtendedMapLayout, IReadOnlyMapLayout>(
            PatchGuard.RequireField(typeof(ExtendedMapLayout), "BaseLayout", typeof(IReadOnlyMapLayout)));
        _extra = AccessTools.FieldRefAccess<ExtendedMapLayout, MapLayout>(
            PatchGuard.RequireField(typeof(ExtendedMapLayout), "ExtraEntities", typeof(MapLayout)));
        _excluded = AccessTools.FieldRefAccess<ExtendedMapLayout, MapLayout>(
            PatchGuard.RequireField(typeof(ExtendedMapLayout), "ExcludedEntities", typeof(MapLayout)));
        var runner = AccessTools.FieldRefAccess<LazyEventMapLayout, MapLayout>(
            PatchGuard.RequireField(typeof(LazyEventMapLayout), "RunnerMap", typeof(MapLayout)));
        batch.OnCommit(() => _runner = runner, () => _runner = null);
        ConstructorInfo constructor = PatchGuard.RequireConstructor(typeof(LazyEventMapLayout), new[] { typeof(IMapLayout), typeof(ILogger) });
        batch.Patch(PatchGuard.RequireBody(constructor, "get_Islands", "get_Buildings", "AddIsland", "AddBuilding"),
            transpiler: new HarmonyMethod(typeof(PredictionLayoutCopy), nameof(CopyInitialLayout)));
    }

    private static IEnumerable<CodeInstruction> CopyInitialLayout(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var runner = PatchGuard.RequireField(typeof(LazyEventMapLayout), "RunnerMap", typeof(MapLayout));
        var buildings = PatchGuard.RequireMethod(typeof(IReadOnlyMapLayout), "get_Buildings", Type.EmptyTypes,
            typeof(IEnumerable<BuildingInstance>));
        var islands = PatchGuard.RequireMethod(typeof(IReadOnlyMapLayout), "get_Islands", Type.EmptyTypes,
            typeof(IEnumerable<IslandInstance>));
        var initialize = body.FindIndex(op => op.opcode == OpCodes.Stfld && Equals(op.operand, runner));
        int copyBuildings = body.FindIndex(op => op.Calls(buildings));
        int copyIslands = body.FindIndex(op => op.Calls(islands));
        if (initialize < 0 || copyIslands <= initialize || copyBuildings <= copyIslands ||
            body.FindLastIndex(op => op.Calls(buildings)) != copyBuildings || body.FindLastIndex(op => op.Calls(islands)) != copyIslands)
            throw new InvalidOperationException("预测地图的初始复制顺序已改变。");

        ReplaceGetter(copyBuildings, nameof(CopyBuildings));
        ReplaceGetter(copyIslands, nameof(CopyIslands));
        return body;

        void ReplaceGetter(int at, string method)
        {
            var load = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(body[at]).MoveBlocksFrom(body[at]);
            body[at].opcode = OpCodes.Call;
            body[at].operand = PatchGuard.RequireOwnedHook(typeof(PredictionLayoutCopy), method);
            body.Insert(at, new CodeInstruction(OpCodes.Ldfld, runner));
            body.Insert(at, load);
        }
    }

    internal static IEnumerable<BuildingInstance> InitialBuildings(LazyEventMapLayout layout)
    {
        if (_runner is not { } runner)
            return layout.Buildings;
        var positions = _buildings(runner(layout));
        // 只插入过的布局中，同一建筑的所有占地连续登记，按首格去重即可保持 Distinct 的顺序。
        return _buildingVersion(positions) == positions.Count ? ConsecutiveBuildings(positions) : layout.Buildings;
    }

    private static IEnumerable<BuildingInstance> ConsecutiveBuildings(Dictionary<GlobalTileCoordinate, BuildingInstance> positions)
    {
        BuildingInstance previous = default;
        foreach (var building in positions.Values)
        {
            if (building == previous)
                continue;
            previous = building;
            yield return building;
        }
    }

    private static MapLayout? FindBase(IReadOnlyMapLayout layout)
    {
        while (layout.GetType() == typeof(ExtendedMapLayout))
        {
            var extended = (ExtendedMapLayout)layout;
            var extra = _extra(extended);
            var excluded = _excluded(extended);
            if (_buildings(extra).Count != 0 || _islands(extra).Count != 0 ||
                _buildings(excluded).Count != 0 || _islands(excluded).Count != 0)
                return null;
            layout = _baseLayout(extended);
        }
        return layout.GetType() == typeof(MapLayout) ? (MapLayout)layout : null;
    }

    // The runner is new and has no listeners yet. With inserts only, the source tiles
    // are already grouped in entity order, exactly as the constructor would add them.
    // Staged placements still use the original copy path so their additions and exclusions are applied.
    private static IEnumerable<IslandInstance> CopyIslands(IReadOnlyMapLayout source, MapLayout runner)
    {
        if (FindBase(source) is not { } layout || _islands(runner).Count != 0)
            return source.Islands;
        var positions = _islands(layout);
        if (_islandVersion(positions) != positions.Count)
            return source.Islands;
        _islands(runner) = new Dictionary<GlobalChunkCoordinate, IslandInstance>(positions);
        return Array.Empty<IslandInstance>();
    }

    private static IEnumerable<BuildingInstance> CopyBuildings(IReadOnlyMapLayout source, MapLayout runner)
    {
        if (FindBase(source) is not { } layout || _buildings(runner).Count != 0)
            return source.Buildings;
        var positions = _buildings(layout);
        if (_buildingVersion(positions) != positions.Count)
            return source.Buildings;
        _buildings(runner) = new Dictionary<GlobalTileCoordinate, BuildingInstance>(positions);
        return Array.Empty<BuildingInstance>();
    }
}
