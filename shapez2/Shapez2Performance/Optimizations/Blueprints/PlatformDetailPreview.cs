using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Core.Blueprint;
using Game.Core.Coordinates;
using Game.Placement.Data;
using HarmonyLib;
using Unity.Mathematics;

namespace Shapez2Performance;

internal static class PlatformDetailPreview
{
    private const int CompactPlatforms = 16;
    private const int CompactBuildings = 2504;
    private const int HoverBuildings = 1000;
    private const int MaximumBuildingLod = 3;
    private const float CursorToleranceSquared = 4f;
    private static readonly long QuietTicks = Stopwatch.Frequency * 150 / 1000;
    private static readonly ConditionalWeakTable<EntityPlacementDrawer, Detail> Active = new();

    internal static void Install(PatchBatch batch)
    {
        MethodInfo draw = PatchGuard.RequireMethod(typeof(EntityPlacementDrawer), nameof(EntityPlacementDrawer.Draw),
            new[] { typeof(FrameDrawOptions), typeof(IMapModel) }, typeof(void));
        PatchGuard.RequireBody(draw, "PlacementDrawers", "IPlacementDrawer.Draw");
        batch.Patch(draw, postfix: new HarmonyMethod(typeof(PlatformDetailPreview), nameof(Draw)));
    }
    internal static bool IsCompact(IslandBlueprint blueprint) =>
        blueprint.Entries.Length <= CompactPlatforms && blueprint.BuildingCount <= CompactBuildings;

    internal static void SetPlacement(EntityPlacementDrawer drawer, IFlatPlacementData layout,
        BlueprintPlacementInput<GlobalChunkCoordinate> input, PlatformFootprintPreview.PlatformBlueprintData blueprint, int copies)
    {
        var detail = Active.GetValue(drawer, static _ => new Detail());
        detail.SetPlacement(layout, input, blueprint, copies);
    }

    internal static void ClearPlacement(EntityPlacementDrawer drawer) => Active.Remove(drawer);

    internal static PreviewSample? BenchmarkSample { get; set; }

    private static void Draw(EntityPlacementDrawer __instance, FrameDrawOptions __0, Core.Logging.ILogger ___Logger)
    {
        if (!Active.TryGetValue(__instance, out var detail))
            return;
        try
        {
            detail.Draw(__0);
        }
        catch (Exception e)
        {
            Active.Remove(__instance);
            ___Logger.Exception?.LogException(e);
        }
    }

    internal sealed class PreviewSample
    {
        internal GlobalChunkCoordinate Cursor;
        internal int DrawnBuildings;
    }

    private sealed class Detail
    {
        private readonly List<SmartBuildingBlueprintRenderer.DrawData> _drawData = new();
        private readonly List<SmartBuildingBlueprintRenderer.DrawData> _portBuildings = new();
        private readonly PlatformPreviewArrows _arrows = new();
        private (BuildingBlueprint Blueprint, GridRotation Rotation, bool MirrorPrimary, bool MirrorSecondary)? _arrowSource;
        private readonly List<IslandPlacement> _hovered = new(1);
        private IFlatPlacementData _layout = null!;
        private BlueprintPlacementInput<GlobalChunkCoordinate> _input = null!;
        private PlatformFootprintPreview.PlatformBlueprintData _blueprint = null!;
        private (GlobalChunkCoordinate Start, GlobalChunkCoordinate End, GridRotation Rotation, bool MirrorPrimary, bool MirrorSecondary) _pose;
        private long _placementCount;
        private bool _compact;
        private bool _compactArrowsReady;
        private bool _ready;
        private bool _detailsReady;
        private IslandPlacement? _hoveredIsland;
        private GlobalChunkCoordinate _lastChunk;
        private float2 _quietCursor;
        private long _quietSince;

        internal void SetPlacement(IFlatPlacementData layout, BlueprintPlacementInput<GlobalChunkCoordinate> input,
            PlatformFootprintPreview.PlatformBlueprintData blueprint, int copies)
        {
            var pose = (input.StartPosition, input.EndPosition, input.Rotation, input.MirroredAcrossPrimaryAxis, input.MirroredAcrossSecondaryAxis);
            if (!ReferenceEquals(_blueprint, blueprint) || !_pose.Equals(pose))
            {
                _pose = pose;
                _quietSince = Stopwatch.GetTimestamp();
                _compactArrowsReady = false;
            }
            _layout = layout;
            _input = input;
            _blueprint = blueprint;
            _placementCount = (long)blueprint.Blueprint.Entries.Length * copies;
            bool compact = copies == 1 && IsCompact(blueprint.Blueprint);
            if (_compact != compact)
            {
                _compactArrowsReady = false;
                _arrowSource = null;
                _compact = compact;
            }
            _ready = false;
        }

        internal void Draw(FrameDrawOptions options)
        {
            var sample = BenchmarkSample;
            if (sample != null)
                sample.DrawnBuildings = 0;
            long now = Stopwatch.GetTimestamp();
            if (options.LOD.BuildingLOD > MaximumBuildingLod || _input.Confirmed || _input.Cancelled)
            {
                _quietSince = now;
                return;
            }

            var viewport = options.Viewport;
            float2 cursor = sample == null ? viewport.CursorScreenPosition : default;
            if (_input.StartedDragging || math.distancesq(cursor, _quietCursor) > CursorToleranceSquared)
            {
                _quietCursor = cursor;
                _quietSince = now;
            }

            bool showArrows = options.LOD.BuildingLOD <= PlatformPreviewArrows.MaximumLod;
            bool showBuildings = _compact || now - _quietSince >= QuietTicks;
            if (!showArrows && !showBuildings)
                return;

            GlobalChunkCoordinate chunk = default;
            if (!_compact)
            {
                if (sample != null)
                    chunk = sample.Cursor;
                else if (!ScreenUtils.TryGetChunkCoordinate(viewport, in cursor, out chunk))
                    return;
            }
            if (!_ready || !_lastChunk.Equals(chunk))
            {
                _lastChunk = chunk;
                _drawData.Clear();
                _detailsReady = false;
                if (_compact)
                {
                    foreach (IslandPlacement island in _layout.Islands)
                        AddBuildings(island);
                }
                else
                {
                    _hovered.Clear();
                    _hoveredIsland = _layout.TryGetIslandPlacementsAt(chunk, _hovered) && _hovered.Count == 1
                        ? _hovered[0] : null;
                }
                _ready = true;
            }

            if (showArrows)
            {
                if (_compact)
                {
                    if (!_compactArrowsReady)
                    {
                        _arrows.Rebuild(_drawData);
                        _compactArrowsReady = true;
                    }
                    _arrows.Draw(options);
                }
                else if (_hoveredIsland is { } hovered)
                    DrawHoveredArrows(options, hovered, chunk);
            }

            if (!showBuildings)
                return;
            if (!_compact && !_detailsReady && _hoveredIsland is { } detailIsland)
            {
                AddBuildings(detailIsland, HoverBuildings);
                _detailsReady = true;
            }
            if (_drawData.Count == 0)
                return;
            SmartBuildingBlueprintRenderer.Draw(options, _drawData);
            if (sample != null)
                sample.DrawnBuildings = _drawData.Count;
        }

        private bool TryGetBuildings(IslandPlacement island, out BuildingBlueprint buildings, out int offset)
        {
            int index = island.PlacementIndex;
            var entries = _blueprint.Blueprint.Entries;
            if (index >= 0 && index < _placementCount)
            {
                index %= entries.Length;
                if (entries[index].BuildingBlueprint is { } found)
                {
                    buildings = found;
                    offset = _blueprint.BuildingOffsets[index];
                    return true;
                }
            }
            buildings = null!;
            offset = 0;
            return false;
        }

        private void DrawHoveredArrows(FrameDrawOptions options, IslandPlacement island, GlobalChunkCoordinate chunk)
        {
            if (!TryGetBuildings(island, out var buildings, out int offset))
                return;
            var source = (Blueprint: buildings, _input.Rotation, MirrorPrimary: _input.MirroredAcrossPrimaryAxis,
                MirrorSecondary: _input.MirroredAcrossSecondaryAxis);
            bool byChunk = buildings.BuildingCount > HoverBuildings;
            if (_arrowSource is not { } previous || !ReferenceEquals(previous.Blueprint, buildings) ||
                previous.Rotation != source.Rotation || previous.MirrorPrimary != source.MirrorPrimary ||
                previous.MirrorSecondary != source.MirrorSecondary)
            {
                // Cache port geometry relative to the platform, so moving the same preview just translates it.
                _portBuildings.Clear();
                TransformBuildings(buildings, offset, GlobalTileCoordinate.Origin, invalid: false, _portBuildings);
                _arrows.Rebuild(_portBuildings, byChunk);
                _portBuildings.Clear();
                _arrowSource = source;
            }

            var origin = island.Descriptor.Transform.Position;
            var relativeChunk = byChunk ? GlobalChunkCoordinate.Origin + (chunk - origin) : (GlobalChunkCoordinate?)null;
            _arrows.Draw(options, origin.ToOrigin_G() - GlobalTileCoordinate.Origin, relativeChunk);
        }

        private void AddBuildings(IslandPlacement island, int limit = CompactBuildings)
        {
            if (!TryGetBuildings(island, out var buildings, out int offset) || buildings.BuildingCount > limit)
                return;
            bool invalid = !_layout.CanAfford || !island.PlacementAllowability.WillBePlaced();
            TransformBuildings(buildings, offset, island.Descriptor.Transform.Position.ToOrigin_G(), invalid, _drawData);
        }

        private void TransformBuildings(BuildingBlueprint buildings, int buildingIndex, GlobalTileCoordinate origin, bool invalid,
            List<SmartBuildingBlueprintRenderer.DrawData> result)
        {
            GridRotation rotation = _input.Rotation;
            bool mirrorPrimary = _input.MirroredAcrossPrimaryAxis;
            bool mirrorSecondary = _input.MirroredAcrossSecondaryAxis;
            // Keep the tile origin aligned with the game's rotation and mirroring of the platform footprint.
            const int chunkLastTile = 19;
            if (rotation == GridRotation.RotateCW || rotation == GridRotation.Rotate180)
                origin += new TileVector(chunkLastTile, 0, 0);
            if (rotation == GridRotation.RotateCCW || rotation == GridRotation.Rotate180)
                origin += new TileVector(0, chunkLastTile, 0);
            if (mirrorPrimary)
                origin += new TileVector(0, chunkLastTile, 0).Rotate(rotation);
            if (mirrorSecondary)
                origin += new TileVector(chunkLastTile, 0, 0).Rotate(rotation);

            var transform = new GlobalTileTransform(origin, rotation);
            foreach (BuildingBlueprint.Entry entry in buildings.Entries)
            {
                var definition = entry.Definition;
                var tile = entry.Tile_L;
                var direction = entry.Rotation;
                if (mirrorPrimary)
                    BuildingBlueprintProcessor.MirrorBuildingPrimaryAxis(ref definition, ref tile, ref direction);
                if (mirrorSecondary)
                    BuildingBlueprintProcessor.MirrorBuildingSecondaryAxis(ref definition, ref tile, ref direction);
                var world = new LocalTileTransform(tile, direction).ToGlobal(in transform);
                var allowability = invalid ? PlacementAllowability.InvalidPlacement : _blueprint.BuildingAllowability[buildingIndex];
                result.Add(new SmartBuildingBlueprintRenderer.DrawData(definition, in world, allowability));
                buildingIndex++;
            }
        }
    }
}
