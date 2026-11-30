using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using UnityEngine;

namespace Shapez2Performance;

internal static partial class BuildingSelectionRendering
{
    private static readonly ConditionalWeakTable<HashSet<BuildingModel>, AreaSelection> AreaSelections = new();

    internal static bool CanCacheArea => _selectionVersion != null;

    internal static void DiscardArea(HashSet<BuildingModel> source) => AreaSelections.Remove(source);

    internal static void CacheArea(HashSet<BuildingModel> source, MapModel map, IBuildingDefinition[] definitions, List<AreaSlice> slices)
    {
        AreaSelections.Remove(source);
        AreaSelections.Add(source, new AreaSelection(_selectionVersion(source), map, definitions, slices));
    }

    internal readonly struct AreaSlice
    {
        internal readonly Bounds Bounds;
        internal readonly List<BuildingModel> Buildings;
        internal readonly int FirstIndex;

        internal AreaSlice(GlobalChunkCoordinate chunk, List<BuildingModel> buildings, int firstIndex, bool includesCrossings)
        {
            Bounds bounds = GlobalChunkBounds.From(chunk).ToWorldBounds();
            if (includesCrossings)
                foreach (var building in buildings)
                    bounds.Encapsulate(building.Tile_G.ToCenter_W());
            Bounds = bounds;
            Buildings = buildings;
            FirstIndex = firstIndex;
        }
    }

    private sealed class AreaSelection
    {
        internal readonly int Version;
        internal readonly MapModel Map;
        internal readonly IBuildingDefinition[] Definitions;
        internal readonly List<AreaSlice> Slices;

        internal AreaSelection(int version, MapModel map, IBuildingDefinition[] definitions, List<AreaSlice> slices)
        {
            Version = version;
            Map = map;
            Definitions = definitions;
            Slices = slices;
        }
    }

    private sealed class SpatialIndex<T>
    {
        internal readonly List<T> Entries = new();
        private readonly Dictionary<GlobalChunkCoordinate, List<int>> _buckets = new();
        private readonly List<List<int>> _bucketLists = new();
        private readonly HashSet<IBuildingDefinition> _definitions = new();
        internal readonly List<int> Visible = new();
        internal readonly List<int> Indicators = new();
        private VisibleRegion? _region;
        private bool _showIndicators;
        private readonly HashSet<GlobalTileCoordinate> _occupied = new(new GlobalTileCoordinate.EqualityComparer());
        private bool _hasOccupiedTiles;
        private int? _version;
        private Func<T, (IBuildingDefinition Definition, GlobalTileTransform Transform)> _geometry = null!;

        internal void Refresh(IReadOnlyCollection<T> source, int version, Func<T, (IBuildingDefinition, GlobalTileTransform)> geometry)
        {
            if (_version == version)
                return;
            _version = null;
            _geometry = geometry;
            _hasOccupiedTiles = false;
            _region = null;
            _definitions.Clear();
            _buckets.Clear();
            Entries.Clear();
            if (Entries.Capacity < source.Count)
                Entries.Capacity = source.Count;
            foreach (T entry in source)
            {
                var (definition, transform) = geometry(entry);
                _definitions.Add(definition);
                var chunk = transform.Position.ToChunkCoordinate();
                if (!_buckets.TryGetValue(chunk, out var bucket))
                {
                    if (_bucketLists.Count == _buckets.Count)
                        _bucketLists.Add(new());
                    bucket = _bucketLists[_buckets.Count];
                    bucket.Clear();
                    _buckets.Add(chunk, bucket);
                }
                bucket.Add(Entries.Count);
                Entries.Add(entry);
            }
            _version = version;
        }

        internal int VisibilityRevision { get; private set; }

        internal void PrepareVisible(VisibleRegion region, bool indicators)
        {
            if (_region != null && _showIndicators == indicators && SamePlanes(_region.Planes, region.Planes) &&
                region.HasSameRadii(_region, _definitions))
                return;

            Visible.Clear();
            Indicators.Clear();
            float margin = region.GetMaxRadius(_definitions) + (indicators ? IndicatorMargin : 0f);
            using var candidates = ScopedList<int>.Get();
            foreach (var (chunk, bucket) in _buckets)
                if (region.IncludesChunk(GlobalChunkBounds.From(chunk).ToWorldBounds(), margin))
                    candidates.AddRange(bucket);
            // 保留原版绘制顺序及指示器使用的全选区索引。
            candidates.Sort();
            foreach (int order in candidates)
            {
                var (definition, transform) = _geometry(Entries[order]);
                float distance = region.DistanceToEdge(definition, transform.Position);
                if (distance >= 0f)
                    Visible.Add(order);
                if (indicators && distance >= -IndicatorMargin)
                    Indicators.Add(order);
            }
            _region = region;
            _showIndicators = indicators;
            VisibilityRevision++;
        }

        private static bool SamePlanes(Plane[] a, Plane[] b)
        {
            for (int i = 0; i < a.Length; i++)
                if (!a[i].normal.Equals(b[i].normal) || a[i].distance != b[i].distance)
                    return false;
            return true;
        }

        internal HashSet<GlobalTileCoordinate> GetOccupiedTiles()
        {
            if (_hasOccupiedTiles)
                return _occupied;
            _occupied.Clear();
            // 镜头外的占格也会挡住镜头边缘的接口帽。
            foreach (T entry in Entries)
            {
                var (definition, transform) = _geometry(entry);
                foreach (TileVector tile in definition.CustomData.Get<IBuildingConnectorData>().Tiles)
                    _occupied.Add(tile.ToGlobal(in transform));
            }
            _hasOccupiedTiles = true;
            return _occupied;
        }
    }
}
