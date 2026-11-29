using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BuildingSelectionArea
{
    internal const string DisableArgument = "--mlj-perf-original-building-selection-area";
    private static readonly ConditionalWeakTable<Map, CrossChunkBuildings> Crossings = new();
    private static Func<HUDPart, Player> _player = null!;
    private static Action<HUDBuildingMassSelection, BuildingModel, HashSet<BuildingModel>> _tryAdd = null!;
    private static AccessTools.FieldRef<MapModel, Map> _map = null!;
    private static AccessTools.FieldRef<Map, Dictionary<BuildingId, BuildingInstance>> _buildings = null!;
    private static AccessTools.FieldRef<Dictionary<BuildingId, BuildingInstance>, int> _version = null!;

    internal static void Install(Harmony harmony)
    {
        var type = typeof(HUDBuildingMassSelection);
        _player = AccessTools.MethodDelegate<Func<HUDPart, Player>>(AccessTools.PropertyGetter(typeof(HUDPart), "Player"));
        _tryAdd = AccessTools.MethodDelegate<Action<HUDBuildingMassSelection, BuildingModel, HashSet<BuildingModel>>>(
            AccessTools.DeclaredMethod(type, "TryAddBuildingToAreaSelection"));
        _map = AccessTools.FieldRefAccess<MapModel, Map>("Map");
        _buildings = AccessTools.FieldRefAccess<Map, Dictionary<BuildingId, BuildingInstance>>("BuildingsById");
        _version = AccessTools.FieldRefAccess<Dictionary<BuildingId, BuildingInstance>, int>("_version");
        harmony.Patch(AccessTools.DeclaredMethod(type, "ComputeEntriesInArea", new[] { typeof(GlobalTileCoordinate), typeof(GlobalTileCoordinate), typeof(HashSet<BuildingModel>) }),
            prefix: new HarmonyMethod(typeof(BuildingSelectionArea), nameof(Compute)));
    }

    private static bool Compute(HUDBuildingMassSelection __instance, GlobalTileCoordinate __0, GlobalTileCoordinate __1, HashSet<BuildingModel> __2)
    {
        if (_player(__instance).CurrentMap is not MapModel model || model.GetType() != typeof(MapModel) || model.Layout.GetType() != typeof(MapLayout))
            return true;
        GlobalTileBounds area = GlobalTileBounds.From(__0, __1);
        GlobalChunkBounds chunks = area.ToChunkBounds();
        // 跨平台层和负高度沿用原版逐格扫描，保留原版高度上界的舍入。
        long columns = ((long)chunks.Max.x - chunks.Min.x + 1) * ((long)chunks.Max.y - chunks.Min.y + 1);
        short z = chunks.Min.z;
        if (columns < 16 || z < 0 || z != chunks.Max.z)
            return true;

        Map map = _map(model);
        var buildings = _buildings(map);
        var crossings = Crossings.GetValue(map, static _ => new CrossChunkBuildings());
        crossings.Refresh(buildings, _version(buildings));
        var fullChunkSize = new TileDimensions(20, 20, model.MaxBuildingLayer + 1);
        using var hits = ScopedList<(GlobalTileCoordinate Tile, BuildingId Id, BuildingInstance Instance, bool Anchored)>.Get();
        for (int x = chunks.Min.x; x <= chunks.Max.x; x++)
        for (int y = chunks.Min.y; y <= chunks.Max.y; y++)
        {
            var chunk = new GlobalChunkCoordinate(x, y, z);
            if (!model.TryGetIsland(chunk, out var island))
                continue;
            var local = chunk.ToLocal(island.Transform);
#pragma warning disable CS0618
            bool buildable = island.LayoutQuery.ChunkLookup.GetChunk_IC(in local) is { IsBuildable: true };
#pragma warning restore CS0618
            if (!buildable ||
                !GlobalChunkBounds.From(chunk).ToTileBounds().TryIntersect(area, out var intersection))
                continue;
            GlobalTileCoordinate max = intersection.Max;
            max.z = (short)(max.z / 20 * 20 + Math.Min(intersection.Max.BuildingLayer(), model.MaxBuildingLayer));
            intersection = intersection.WithMax(max);
            var anchored = island.GetChunkBuildings(chunk);
            // 原版完整区块分支以锚点列表为准，并沿用列表次序。
            if (chunks.Min.x < x && chunks.Min.y < y && intersection.Dimensions == fullChunkSize)
            {
                foreach (BuildingId id in anchored)
                    AddAnchored(id, buildings[id], island);
                continue;
            }

            foreach (BuildingId id in anchored)
                AddHit(id, intersection, anchored: true);
            if (crossings.ByChunk.TryGetValue(chunk, out var neighbors))
                foreach (BuildingId id in neighbors)
                    AddHit(id, intersection, anchored: false);
            // 边界和单层原版按 x、y、z 扫格，保留第一次命中的顺序。
            hits.Sort(static (a, b) => Compare(a.Tile, b.Tile));
            foreach (var hit in hits)
            {
                if (hit.Anchored)
                    AddAnchored(hit.Id, hit.Instance, island);
                else if (model.TryGetBuilding(hit.Tile, out var building))
                    _tryAdd(__instance, building, __2);
            }
            hits.Clear();
        }
        return false;

        void AddAnchored(BuildingId id, BuildingInstance instance, IslandModel island)
        {
            var building = new BuildingModel(in id, new BuildingInstanceModel(instance, island.Instance), island);
            _tryAdd(__instance, building, __2);
        }

        void AddHit(BuildingId id, GlobalTileBounds intersection, bool anchored)
        {
            BuildingInstance building = buildings[id];
            GlobalTileCoordinate? first = null;
            foreach (TileVector offset in building.Definition.CustomData.Get<IBuildingConnectorData>().Tiles)
            {
                GlobalTileCoordinate tile = offset.ToGlobal(in building.Transform);
                if (intersection.Includes(tile) && (!first.HasValue || Compare(tile, first.Value) < 0))
                    first = tile;
            }
            if (first.HasValue)
                hits.Add((first.Value, id, building, anchored));
        }
    }

    private static int Compare(GlobalTileCoordinate a, GlobalTileCoordinate b)
    {
        int x = a.x.CompareTo(b.x);
        if (x != 0) return x;
        int y = a.y.CompareTo(b.y);
        return y != 0 ? y : a.z.CompareTo(b.z);
    }

    private sealed class CrossChunkBuildings
    {
        internal readonly Dictionary<GlobalChunkCoordinate, List<BuildingId>> ByChunk = new();
        private int? _version;

        internal void Refresh(Dictionary<BuildingId, BuildingInstance> buildings, int version)
        {
            if (_version == version)
                return;
            ByChunk.Clear();
            foreach (var (id, building) in buildings)
            {
                var offsets = building.Definition.CustomData.Get<IBuildingConnectorData>().Tiles;
                if (offsets.Length == 1 && offsets[0].Equals(default(TileVector)))
                    continue;
                var anchor = building.Transform.Position.ToChunkCoordinate();
                foreach (TileVector offset in offsets)
                {
                    var chunk = offset.ToGlobal(in building.Transform).ToChunkCoordinate();
                    if (chunk == anchor)
                        continue;
                    if (!ByChunk.TryGetValue(chunk, out var entries))
                        ByChunk.Add(chunk, entries = new List<BuildingId>());
                    if (entries.Count == 0 || !entries[^1].Equals(id))
                        entries.Add(id);
                }
            }
            _version = version;
        }
    }
}
