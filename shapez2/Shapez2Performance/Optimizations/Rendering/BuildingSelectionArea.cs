using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BuildingSelectionArea
{
    internal const string DisableArgument = "--mlj-perf-original-building-selection-area";
    internal const string OriginalInvalidationArgument = "--mlj-perf-original-building-selection-invalidation";
    private static bool _trackEdits;
    private static readonly ConditionalWeakTable<MapModel, AreaCache> Areas = new();
    private static Func<HUDPart, Player> _player = null!;
    private static AccessTools.FieldRef<HUDBuildingMassSelection, IInteractionMode> _interaction = null!;
    private static AccessTools.FieldRef<MapModel, Map> _map = null!;
    private static AccessTools.FieldRef<Map, Dictionary<BuildingId, BuildingInstance>> _buildings = null!;
    private static AccessTools.FieldRef<Dictionary<BuildingId, BuildingInstance>, int> _version = null!;

    internal static void Install(PatchBatch batch)
    {
        Type type = typeof(HUDBuildingMassSelection);
        Type patch = typeof(BuildingSelectionArea);
        PropertyInfo player = PatchGuard.RequireProperty(typeof(HUDPart), "Player", typeof(Player));
        MethodInfo getter = player.GetGetMethod(nonPublic: true) ??
            throw new MissingMethodException(typeof(HUDPart).FullName, "get_Player");
        MethodInfo compute = PatchGuard.RequireMethod(type, "ComputeEntriesInArea", new[]
        {
            typeof(GlobalTileCoordinate), typeof(GlobalTileCoordinate), typeof(HashSet<BuildingModel>),
        }, typeof(void));
        PatchGuard.RequireBody(compute, "GetChunkBuildings", "TryGetBuilding");
        MethodInfo dispose = PatchGuard.RequireMethod(typeof(MapModel), nameof(MapModel.Dispose), Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(dispose, "OnBuildingAdded", "OnBeforeIslandRemoved");
        _player = AccessTools.MethodDelegate<Func<HUDPart, Player>>(getter);
        _interaction = AccessTools.FieldRefAccess<HUDBuildingMassSelection, IInteractionMode>(
            PatchGuard.RequireField(typeof(HUDBuildingMassSelection), "InteractionMode", typeof(IInteractionMode)));
        _map = AccessTools.FieldRefAccess<MapModel, Map>(
            PatchGuard.RequireField(typeof(MapModel), "Map", typeof(Map)));
        _buildings = AccessTools.FieldRefAccess<Map, Dictionary<BuildingId, BuildingInstance>>(
            PatchGuard.RequireField(typeof(Map), "BuildingsById", typeof(Dictionary<BuildingId, BuildingInstance>)));
        _version = AccessTools.FieldRefAccess<Dictionary<BuildingId, BuildingInstance>, int>(
            PatchGuard.RequireField(typeof(Dictionary<BuildingId, BuildingInstance>), "_version", typeof(int)));
        batch.Patch(compute, prefix: new HarmonyMethod(patch, nameof(Compute)));
        _trackEdits = Array.IndexOf(Environment.GetCommandLineArgs(), OriginalInvalidationArgument) < 0;
        if (_trackEdits)
            batch.Patch(dispose, prefix: new HarmonyMethod(patch, nameof(DisposeArea)));
    }

    private static void DisposeArea(MapModel __instance)
    {
        if (Areas.TryGetValue(__instance, out var cache))
        {
            cache.Unsubscribe();
            Areas.Remove(__instance);
        }
    }

    private static bool Compute(HUDBuildingMassSelection __instance, GlobalTileCoordinate __0, GlobalTileCoordinate __1, HashSet<BuildingModel> __2)
    {
        Player player = _player(__instance);
        IInteractionMode interaction = _interaction(__instance);
        if (player.CurrentMap is not MapModel model || model.GetType() != typeof(MapModel) || model.Layout.GetType() != typeof(MapLayout) ||
            interaction.GetType() != typeof(BaseMapInteractionMode))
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
        var cache = Areas.GetValue(model, static model => new AreaCache(model));
        var slices = cache.Begin(__2);
        cache.Refresh(buildings, _version(buildings), interaction, player);
        var fullChunkSize = new TileDimensions(20, 20, model.MaxBuildingLayer + 1);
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
            var entries = cache.GetChunk(chunk, island);
            // 完整区块走原版锚点顺序，其余区块走首次命中的格子顺序。
            bool full = chunks.Min.x < x && chunks.Min.y < y && intersection.Dimensions == fullChunkSize;
            var matches = full ? entries.Anchored : cache.GetHits(chunk, entries, intersection);
            if (matches.Count == 0)
                continue;
            int order = __2.Count;
            if (slices == null)
            {
                __2.UnionWith(matches);
                continue;
            }
            if (cache.HasOutgoing(chunk) || (!full && entries.Incoming != null))
            {
                // 跨块建筑可能已经由其他区块首次加入选区。
                List<BuildingModel>? unique = null;
                for (int i = 0; i < matches.Count; i++)
                {
                    var building = matches[i];
                    if (__2.Add(building))
                    {
                        unique?.Add(building);
                    }
                    else if (unique == null)
                    {
                        unique = new List<BuildingModel>(matches.Count - 1);
                        for (int j = 0; j < i; j++)
                            unique.Add(matches[j]);
                    }
                }
                var added = unique ?? matches;
                if (added.Count != 0)
                    slices.Add(new BuildingSelectionRendering.AreaSlice(chunk, added, order, includesCrossings: !full && entries.Incoming != null));
            }
            else
            {
                __2.UnionWith(matches);
                slices.Add(new BuildingSelectionRendering.AreaSlice(chunk, matches, order, includesCrossings: false));
            }
        }
        if (slices != null)
            cache.Publish(__2);
        return false;
    }

    private sealed class AreaCache
    {
        private readonly MapModel _model;
        private const int MaximumTrackedEdits = 256;
        private readonly List<(BuildingInstance Building, bool Added)> _edits = new();
        private bool _tooManyEdits;
        private readonly Dictionary<GlobalChunkCoordinate, ChunkEntries> _chunks = new();
        private readonly Dictionary<(IBuildingDefinition, IslandDefinitionId), bool> _selectable = new();
        private readonly HashSet<IBuildingDefinition> _definitions = new();
        private Dictionary<GlobalChunkCoordinate, List<GlobalTileCoordinate>>? _crossings;
        private readonly Dictionary<GlobalChunkCoordinate, int> _outgoing = new();
        private Dictionary<BuildingId, BuildingInstance> _buildings = null!;
        private IInteractionMode _interaction = null!;
        private Player _player = null!;
        private int? _version;

        internal AreaCache(MapModel model)
        {
            _model = model;
            if (_trackEdits)
            {
                var map = _map(model);
                map.OnBuildingAdded.Register(OnAdded);
                map.OnBeforeBuildingRemoved.Register(OnRemoving);
            }
        }

        internal void Unsubscribe()
        {
            var map = _map(_model);
            map.OnBuildingAdded.Unregister(OnAdded);
            map.OnBeforeBuildingRemoved.Unregister(OnRemoving);
        }

        private void OnAdded(BuildingId id, BuildingInstance building) => Track(building, added: true);
        private void OnRemoving(BuildingId id, BuildingInstance building) => Track(building, added: false);

        private void Track(BuildingInstance building, bool added)
        {
            if (!_version.HasValue || _tooManyEdits)
                return;
            if (_edits.Count == MaximumTrackedEdits)
            {
                _edits.Clear();
                _tooManyEdits = true;
                return;
            }
            _edits.Add((building, added));
        }

        private readonly List<BuildingSelectionRendering.AreaSlice> _slices = new();
        private HashSet<BuildingModel>? _publishedSelection;

        internal List<BuildingSelectionRendering.AreaSlice>? Begin(HashSet<BuildingModel> selection)
        {
            // 绘制只借用最近一次框选的区块列表。下一次计算前解除借用，边界命中列表可以直接复用。
            if (_publishedSelection != null)
                BuildingSelectionRendering.DiscardArea(_publishedSelection);
            _publishedSelection = null;
            _slices.Clear();
            return BuildingSelectionRendering.CanCacheArea && selection.Count == 0 ? _slices : null;
        }

        internal void Publish(HashSet<BuildingModel> selection)
        {
            BuildingSelectionRendering.CacheArea(selection, _model, GetDefinitions(), _slices);
            _publishedSelection = selection;
        }

        internal void Refresh(Dictionary<BuildingId, BuildingInstance> buildings, int version, IInteractionMode interaction, Player player)
        {
            if (_version != version || !ReferenceEquals(_buildings, buildings))
            {
                bool tracked = _version.HasValue && ReferenceEquals(_buildings, buildings) && !_tooManyEdits &&
                    unchecked(version - _version.Value) == _edits.Count && _edits.Count != 0;
                if (!tracked || !ApplyEdits())
                {
                    _crossings = null;
                    _outgoing.Clear();
                    _chunks.Clear();
                }
                _tooManyEdits = false;
                _edits.Clear();
            }
            if (!ReferenceEquals(_interaction, interaction) || !ReferenceEquals(_player, player))
            {
                _selectable.Clear();
                _definitions.Clear();
                _chunks.Clear();
            }
            _buildings = buildings;
            _interaction = interaction;
            _player = player;
            _version = version;
        }

        internal ChunkEntries GetChunk(GlobalChunkCoordinate chunk, IslandModel island)
        {
            if (_chunks.TryGetValue(chunk, out var entries) && entries.IslandId == island.Id)
                return entries;
            var ids = island.GetChunkBuildings(chunk);
            var anchored = new List<BuildingModel>(ids is ICollection<BuildingId> collection ? collection.Count : 0);
            var islandDefinition = island.Definition.Id;
            foreach (BuildingId id in ids)
            {
                BuildingInstance building = _buildings[id];
                if (CanSelect(building.Definition, islandDefinition))
                    anchored.Add(new BuildingModel(in id, new BuildingInstanceModel(building, island.Instance), island));
            }
            return _chunks[chunk] = new ChunkEntries(island.Id, anchored);
        }

        internal List<BuildingModel> GetHits(GlobalChunkCoordinate chunk, ChunkEntries entries, GlobalTileBounds area)
        {
            if (entries.Tiles == null)
            {
                var tiles = new List<(GlobalTileCoordinate Position, int Index)>(entries.Anchored.Count);
                for (int i = 0; i < entries.Anchored.Count; i++)
                {
                    var building = entries.Anchored[i];
                    var transform = building.Transform;
                    var offsets = building.Definition.CustomData.Get<IBuildingConnectorData>().Tiles;
                    if (offsets.Length == 1 && offsets[0].Equals(default(TileVector)))
                    {
                        tiles.Add((transform.Position, i));
                        continue;
                    }
                    foreach (var offset in offsets)
                    {
                        var tile = offset.ToGlobal(in transform);
                        if (tile.ToChunkCoordinate().Equals(chunk))
                            tiles.Add((tile, i));
                    }
                }
                var crossings = _crossings ??= FindCrossings();
                if (crossings.TryGetValue(chunk, out var neighbors))
                {
                    var incoming = new List<BuildingModel>(neighbors.Count);
                    foreach (var tile in neighbors)
                    {
                        if (!_model.TryGetBuilding(tile, out var building) || !CanSelect(building.Definition, building.Island.Definition.Id))
                            continue;
                        tiles.Add((tile, entries.Anchored.Count + incoming.Count));
                        incoming.Add(building);
                    }
                    entries.Incoming = incoming;
                }
                tiles.Sort(static (a, b) => Compare(a.Position, b.Position));
                entries.Tiles = tiles;
            }
            return entries.GetHits(area);
        }

        internal bool HasOutgoing(GlobalChunkCoordinate chunk)
        {
            _crossings ??= FindCrossings();
            return _outgoing.ContainsKey(chunk);
        }

        internal IBuildingDefinition[] GetDefinitions()
        {
            var definitions = new IBuildingDefinition[_definitions.Count];
            _definitions.CopyTo(definitions);
            return definitions;
        }

        private bool CanSelect(IBuildingDefinition definition, IslandDefinitionId island)
        {
            var key = (definition, island);
            if (!_selectable.TryGetValue(key, out bool selectable))
            {
                selectable = _interaction.IsBuildingSelectable(_player, definition.CustomData.Get<IBuildingDefinitionGroup>().Id, island) &&
                    (!definition.CustomData.TryGet<IEntityInteractionConfig>(out var config) || config.Removable);
                _selectable.Add(key, selectable);
                if (selectable)
                    _definitions.Add(definition);
            }
            return selectable;
        }

        private bool ApplyEdits()
        {
            foreach (var (building, added) in _edits)
            {
                _chunks.Remove(building.Transform.Position.ToChunkCoordinate());
                if (_crossings != null && !UpdateCrossings(_crossings, building, added, invalidate: true))
                    return false;
            }
            return true;
        }

        private Dictionary<GlobalChunkCoordinate, List<GlobalTileCoordinate>> FindCrossings()
        {
            var crossings = new Dictionary<GlobalChunkCoordinate, List<GlobalTileCoordinate>>();
            foreach (var building in _buildings.Values)
                UpdateCrossings(crossings, building, added: true, invalidate: false);
            return crossings;
        }

        private bool UpdateCrossings(Dictionary<GlobalChunkCoordinate, List<GlobalTileCoordinate>> crossings,
            BuildingInstance building, bool added, bool invalidate)
        {
            var offsets = building.Definition.CustomData.Get<IBuildingConnectorData>().Tiles;
            if (offsets.Length == 1 && offsets[0].Equals(default(TileVector)))
                return true;
            var anchor = building.Transform.Position.ToChunkCoordinate();
            foreach (var offset in offsets)
            {
                var tile = offset.ToGlobal(in building.Transform);
                var chunk = tile.ToChunkCoordinate();
                if (chunk.Equals(anchor))
                    continue;
                if (invalidate)
                    _chunks.Remove(chunk);
                _outgoing.TryGetValue(anchor, out int count);
                if (added)
                {
                    if (!crossings.TryGetValue(chunk, out var tiles))
                        crossings.Add(chunk, tiles = new());
                    tiles.Add(tile);
                    _outgoing[anchor] = count + 1;
                }
                else
                {
                    if (count == 0 || !crossings.TryGetValue(chunk, out var tiles) || !tiles.Remove(tile))
                        return false;
                    if (tiles.Count == 0)
                        crossings.Remove(chunk);
                    if (count == 1)
                        _outgoing.Remove(anchor);
                    else
                        _outgoing[anchor] = count - 1;
                }
            }
            return true;
        }
    }

    private sealed class ChunkEntries
    {
        internal readonly IslandId IslandId;
        internal readonly List<BuildingModel> Anchored;
        internal List<(GlobalTileCoordinate Position, int Index)>? Tiles;
        internal List<BuildingModel>? Incoming;
        private readonly List<BuildingModel> _hits = new();
        private GlobalTileBounds? _area;

        internal ChunkEntries(IslandId islandId, List<BuildingModel> anchored)
        {
            IslandId = islandId;
            Anchored = anchored;
        }

        internal List<BuildingModel> GetHits(GlobalTileBounds area)
        {
            if (_area.HasValue && _area.Value.Equals(area))
                return _hits;
            using var seen = ScopedHashSet<BuildingId>.Get();
            _hits.Clear();
            foreach (var (tile, index) in Tiles!)
            {
                if (!area.Includes(tile))
                    continue;
                var building = index < Anchored.Count ? Anchored[index] : Incoming![index - Anchored.Count];
                if (seen.Add(building.Id))
                    _hits.Add(building);
            }
            _area = area;
            return _hits;
        }
    }

    private static int Compare(GlobalTileCoordinate a, GlobalTileCoordinate b)
    {
        int x = a.x.CompareTo(b.x);
        if (x != 0)
            return x;
        int y = a.y.CompareTo(b.y);
        return y != 0 ? y : a.z.CompareTo(b.z);
        }
}
